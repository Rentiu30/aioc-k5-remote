// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using AiocK5Remote.Server.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server.Auth;

/// <summary>
/// The operator's sessions, persisted in <c>&lt;data&gt;/sessions.json</c> so they survive a server restart. A cookie is
/// accepted only while its session id is listed, belongs to the same user, carries the account's current security
/// stamp and the session was seen within <see cref="AuthSettings.SessionLifetime"/>. A session therefore ends only on
/// logout, a password change (new stamp) or after the idle limit.
/// </summary>
/// <remarks>
/// Each session has an end token that open WebSockets observe, so an ended session closes them. A sweep runs every
/// <see cref="SweepInterval"/> and ends idle sessions and sessions whose stamp no longer matches (for example after
/// <c>set-password</c> from another process). <see cref="Touch"/> updates the last-seen time in memory and writes it to
/// the file at most every <see cref="PersistInterval"/>.
/// </remarks>
internal sealed class SessionRegistry : IDisposable
{
    /// <summary>The claim that carries the session id.</summary>
    public const string SessionClaim = "aiock5remote:sid";

    /// <summary>The claim that carries the security stamp of the account at login.</summary>
    public const string StampClaim = "aiock5remote:stamp";

    /// <summary>How often idle and stale sessions are swept.</summary>
    public static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(30);

    /// <summary>The longest time a touched last-seen value stays only in memory.</summary>
    public static readonly TimeSpan PersistInterval = TimeSpan.FromMinutes(5);

    /// <summary>A cookie issued longer ago than this is re-issued on the next validated request.</summary>
    public static readonly TimeSpan RenewAfter = TimeSpan.FromHours(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly string _path;
    private readonly UserStore _users;
    private readonly TimeProvider _time;
    private readonly TimeSpan _lifetime;
    private readonly ILogger<SessionRegistry> _logger;
    private readonly ITimer _sweep;
    private bool _disposed;

    /// <summary>Load the persisted sessions and start the sweep.</summary>
    /// <param name="data">The data directory.</param>
    /// <param name="users">The account store (for the current security stamp).</param>
    /// <param name="time">Clock.</param>
    /// <param name="options">Server settings (the idle limit).</param>
    /// <param name="logger">Logger.</param>
    public SessionRegistry(DataDirectory data, UserStore users, TimeProvider time, IOptions<AiocK5RemoteOptions> options, ILogger<SessionRegistry> logger)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _path = data.SessionsFile;
        _users = users;
        _time = time;
        _lifetime = options.Value.Auth.SessionLifetime;
        _logger = logger;
        Load();
        _sweep = time.CreateTimer(_ => Sweep(), null, SweepInterval, SweepInterval);
    }

    /// <summary>Gets the idle limit.</summary>
    public TimeSpan Lifetime => _lifetime;

    /// <summary>Get the session id of a principal.</summary>
    /// <param name="principal">The principal from the cookie.</param>
    /// <returns>The session id, or <see langword="null"/>.</returns>
    public static string? SessionIdOf(ClaimsPrincipal? principal) => principal?.FindFirstValue(SessionClaim);

    /// <summary>Start a session and persist it.</summary>
    /// <param name="username">The signed-in user.</param>
    /// <param name="securityStamp">The account's current security stamp.</param>
    /// <returns>The new session id.</returns>
    public string Start(string username, string securityStamp)
    {
        ArgumentException.ThrowIfNullOrEmpty(username);
        ArgumentException.ThrowIfNullOrEmpty(securityStamp);
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            _sessions[id] = new Session(id, username, securityStamp, now, now) { PersistedLastSeen = now };
            SaveLocked();
        }

        return id;
    }

    /// <summary>End the session of a principal (logout).</summary>
    /// <param name="principal">The signed-in user.</param>
    public void End(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (SessionIdOf(principal) is { } id)
        {
            End(id);
        }
    }

    /// <summary>End a session: remove it from the file and signal its end token (open WebSockets close).</summary>
    /// <param name="sessionId">The session id.</param>
    public void End(string sessionId)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        Session? ended;
        lock (_gate)
        {
            if (!_sessions.Remove(sessionId, out ended))
            {
                return;
            }

            SaveLocked();
        }

        // The source is not disposed: sockets may still link to its (now cancelled) token.
        ended.Ended.Cancel();
    }

    /// <summary>Check that a cookie belongs to a live session.</summary>
    /// <param name="principal">The principal from the cookie.</param>
    /// <returns><see langword="true"/> when the session is live, belongs to the same user and has the current stamp.</returns>
    public bool IsActive(ClaimsPrincipal? principal) => Find(principal) is not null;

    /// <summary>Record activity of a session (an open page). Persisted at most every <see cref="PersistInterval"/>.</summary>
    /// <param name="sessionId">The session id.</param>
    public void Touch(string sessionId)
    {
        ArgumentNullException.ThrowIfNull(sessionId);
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            if (!_sessions.TryGetValue(sessionId, out var session))
            {
                return;
            }

            session.LastSeen = now;
            if (now - session.PersistedLastSeen >= PersistInterval)
            {
                SaveLocked();
            }
        }
    }

    /// <summary>Get a token that is cancelled when the session of a principal ends.</summary>
    /// <param name="principal">The principal from the cookie.</param>
    /// <returns>The end token; already cancelled when the session is not live.</returns>
    public CancellationToken EndToken(ClaimsPrincipal? principal) =>
        Find(principal)?.Ended.Token ?? new CancellationToken(canceled: true);

    /// <summary>End every session that is idle past the limit or whose stamp no longer matches the account.</summary>
    public void Sweep()
    {
        var stamp = CurrentStamp();
        var now = _time.GetUtcNow();
        List<Session> ended;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            ended = [.. _sessions.Values.Where(s => !IsLiveLocked(s, s.Username, stamp, now))];
            foreach (var session in ended)
            {
                _sessions.Remove(session.Id);
            }

            if (ended.Count > 0)
            {
                SaveLocked();
            }
        }

        foreach (var session in ended)
        {
            _logger.LogInformation("Session of '{Username}' ended: idle limit reached or password changed.", session.Username);
            session.Ended.Cancel();
        }
    }

    /// <summary>The cookie validation hook: reject cookies of ended sessions, record activity, renew old cookies.</summary>
    /// <param name="context">The validation context.</param>
    /// <returns>A task that completes when validated.</returns>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var registry = context.HttpContext.RequestServices.GetRequiredService<SessionRegistry>();
        if (registry.Find(context.Principal) is not { } session)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
            return;
        }

        registry.Touch(session.Id);
        if (context.Properties.IssuedUtc is { } issued && registry._time.GetUtcNow() - issued >= RenewAfter)
        {
            context.ShouldRenew = true;
        }
    }

    /// <summary>Stop the sweep and write the last-seen times.</summary>
    public void Dispose()
    {
        _sweep.Dispose();
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            SaveLocked();
        }
    }

    private Session? Find(ClaimsPrincipal? principal)
    {
        if (SessionIdOf(principal) is not { } id || principal!.Identity?.Name is not { } name)
        {
            return null;
        }

        var claimStamp = principal.FindFirstValue(StampClaim);
        var stamp = CurrentStamp();
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            return _sessions.TryGetValue(id, out var session)
                && string.Equals(claimStamp, session.SecurityStamp, StringComparison.Ordinal)
                && IsLiveLocked(session, name, stamp, now)
                    ? session
                    : null;
        }
    }

    private bool IsLiveLocked(Session session, string username, string? accountStamp, DateTimeOffset now) =>
        string.Equals(session.Username, username, StringComparison.Ordinal)
        && accountStamp is not null
        && string.Equals(session.SecurityStamp, accountStamp, StringComparison.Ordinal)
        && session.LastSeen + _lifetime >= now;

    private string? CurrentStamp()
    {
        try
        {
            return _users.LoadCached()?.SecurityStamp;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The account file cannot be read; every session is rejected.");
            return null;
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }

            var file = JsonSerializer.Deserialize(File.ReadAllBytes(_path), AuthJsonContext.Default.SessionFile);
            foreach (var entry in file?.Sessions ?? [])
            {
                if (entry is { Id.Length: > 0, Username.Length: > 0, SecurityStamp.Length: > 0 })
                {
                    _sessions[entry.Id] = new Session(entry.Id, entry.Username, entry.SecurityStamp, entry.CreatedUtc, entry.LastSeenUtc)
                    {
                        PersistedLastSeen = entry.LastSeenUtc,
                    };
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The session file {Path} cannot be read; every operator has to log in again.", _path);
            _sessions.Clear();
        }
    }

    // Caller holds _gate.
    private void SaveLocked()
    {
        var file = new SessionFile([.. _sessions.Values.Select(s => new SessionEntry(s.Id, s.Username, s.SecurityStamp, s.CreatedUtc, s.LastSeen))]);
        try
        {
            DataDirectory.WriteFileAtomically(_path, JsonSerializer.SerializeToUtf8Bytes(file, AuthJsonContext.Default.SessionFile));
            foreach (var session in _sessions.Values)
            {
                session.PersistedLastSeen = session.LastSeen;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sessions keep working in memory; they would only not survive a restart.
            _logger.LogWarning(ex, "The session file {Path} cannot be written.", _path);
        }
    }

    private sealed class Session(string id, string username, string securityStamp, DateTimeOffset createdUtc, DateTimeOffset lastSeen)
    {
        public string Id { get; } = id;

        public string Username { get; } = username;

        public string SecurityStamp { get; } = securityStamp;

        public DateTimeOffset CreatedUtc { get; } = createdUtc;

        public DateTimeOffset LastSeen { get; set; } = lastSeen;

        public DateTimeOffset PersistedLastSeen { get; set; }

        public CancellationTokenSource Ended { get; } = new();
    }
}

/// <summary>The content of <c>sessions.json</c>.</summary>
/// <param name="Sessions">The live sessions.</param>
internal sealed record SessionFile(IReadOnlyList<SessionEntry> Sessions);

/// <summary>One persisted session.</summary>
/// <param name="Id">The session id (cookie claim).</param>
/// <param name="Username">The user.</param>
/// <param name="SecurityStamp">The account's security stamp at login.</param>
/// <param name="CreatedUtc">Login time.</param>
/// <param name="LastSeenUtc">Last activity.</param>
internal sealed record SessionEntry(string Id, string Username, string SecurityStamp, DateTimeOffset CreatedUtc, DateTimeOffset LastSeenUtc);
