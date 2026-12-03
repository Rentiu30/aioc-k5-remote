// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Security.Cryptography;
using AiocK5Remote.Core.Radios;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Radios.Quansheng;
using AiocK5Remote.Server.Configuration;
using AiocK5Remote.Server.Radio;
using AiocK5Remote.Server.Realtime;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server.Tx;

/// <summary>One open control socket (one browser page) as seen by <see cref="TxCoordinator"/>.</summary>
internal sealed class TxConnection
{
    internal TxConnection(string sessionId, string username)
    {
        Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        SessionId = sessionId;
        Username = username;
    }

    /// <summary>Gets the connection id (16 hex characters), sent to the page in <c>hello</c>.</summary>
    public string Id { get; }

    /// <summary>Gets the session the page belongs to.</summary>
    public string SessionId { get; }

    /// <summary>Gets the operator.</summary>
    public string Username { get; }

    /// <summary>Gets the TX guard holder id: <c>{sessionId}/{connectionId}</c>.</summary>
    public string HolderId => $"{SessionId}/{Id}";

    // The fields below are guarded by TxCoordinator._gate.
    internal bool Armed { get; set; }

    internal bool Closed { get; set; }

    internal TxLease? Lease { get; set; }

    internal UnkeyReason? LastEnd { get; set; }

    /// <summary>Gets or sets when a blocked PTT press of this page was last audited.</summary>
    internal DateTimeOffset? LastBlockedAudit { get; set; }
}

/// <summary>
/// The second TX enable stage and the PTT state machine of the server. A page must be armed (refused unless
/// <c>AiocK5Remote:Tx:Enabled</c>) before its PTT reaches the <see cref="TxGuard"/>; the frequency comes from the radio's
/// active VFO; while keyed every heartbeat re-checks the band; a closed page, a disarm, a logout or a password change
/// unkeys.
/// </summary>
/// <remarks>Never holds its lock across a guard or controller call.</remarks>
internal sealed class TxCoordinator : IDisposable
{
    /// <summary>The transmit path the coordinator keys (Quansheng mirror-mode PTT; XVFO stays disabled).</summary>
    public const string TxPathId = QuanshengCapabilities.MirrorPttPathId;

    /// <summary>The <c>hello.tx.reason</c> when TX is disabled in the configuration.</summary>
    public const string DisabledReason = "TX is disabled in the server configuration (Tx.Enabled=false).";

    /// <summary>The <c>hello.tx.reason</c> when TX is enabled.</summary>
    public const string EnabledReason = "Arm TX on this page to enable PTT.";

    /// <summary>The audit detail of a PTT press the page blocked (<see cref="RecordBlockedPtt"/>).</summary>
    public const string BlockedPttDetail = "PTT pressed on the page while not allowed";

    /// <summary>The shortest time between two audited blocked PTT presses of one page.</summary>
    public static readonly TimeSpan BlockedPttAuditInterval = TimeSpan.FromSeconds(1);

    private static readonly IReadOnlyList<FrequencyRange> AllowedRanges = new TxGuardOptions().AllowedTxRanges;

    private readonly TxGuard _guard;
    private readonly RadioHost _radio;
    private readonly ITxAuditSink _audit;
    private readonly TimeProvider _time;
    private readonly ILogger<TxCoordinator> _logger;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, TxConnection> _connections = new(StringComparer.Ordinal);
    private TxConnection? _keyed;
    private int _keyRequests;

    /// <summary>Create the coordinator.</summary>
    /// <param name="guard">The TX guard.</param>
    /// <param name="radio">The radio host (driver, frequency source).</param>
    /// <param name="options">Server settings.</param>
    /// <param name="audit">The audit sink (refusals before the guard).</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    public TxCoordinator(TxGuard guard, RadioHost radio, IOptions<AiocK5RemoteOptions> options, ITxAuditSink audit, TimeProvider time, ILogger<TxCoordinator> logger)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(radio);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _guard = guard;
        _radio = radio;
        _audit = audit;
        _time = time;
        _logger = logger;
        ServerEnabled = options.Value.Tx.Enabled;
        _guard.LeaseEnded += OnLeaseEnded;
    }

    /// <summary>Raised when the TX state of any connection changed (arm, key, unkey); handlers must be short.</summary>
    public event EventHandler? Changed;

    /// <summary>Gets a value indicating whether the configuration allows TX (the first stage).</summary>
    public bool ServerEnabled { get; }

    /// <summary>Gets the <c>hello.tx.reason</c>.</summary>
    public string Reason => ServerEnabled ? EnabledReason : DisabledReason;

    /// <summary>
    /// Gets a value indicating whether a page transmits: it holds an active lease, or a key request is in flight. The
    /// radio memory service refuses EEPROM operations while this is <see langword="true"/>.
    /// </summary>
    public bool IsTransmitting
    {
        get
        {
            if (Volatile.Read(ref _keyRequests) > 0)
            {
                return true;
            }

            List<TxLease> leases;
            lock (_gate)
            {
                leases = [.. _connections.Values.Select(c => c.Lease).OfType<TxLease>()];
            }

            return leases.Any(_guard.IsActive);
        }
    }

    /// <summary>Tell whether a frequency is inside the band allow-list.</summary>
    /// <param name="hz">The frequency.</param>
    /// <returns><see langword="true"/> inside 144-146 or 430-440 MHz (inclusive).</returns>
    public static bool InBand(long hz) => AllowedRanges.Any(range => range.Contains(hz));

    /// <summary>Map a refusal to its protocol error code.</summary>
    /// <param name="reason">The refusal.</param>
    /// <returns>The kebab-case code.</returns>
    public static string ErrorCode(TxRefusalReason reason) => reason switch
    {
        TxRefusalReason.TxDisabled => ControlProtocol.TxDisabled,
        TxRefusalReason.NotArmed => ControlProtocol.NotArmed,
        TxRefusalReason.RefusedByProfile => "refused-by-profile",
        TxRefusalReason.FrequencyUnknown => "frequency-unknown",
        TxRefusalReason.OutsideBandAllowList => ControlProtocol.OutsideBand,
        TxRefusalReason.CoolDownActive => "cool-down",
        TxRefusalReason.LeaseHeldByOther or TxRefusalReason.LeaseHeldOnOtherPath => "lease-held",
        TxRefusalReason.UnkeyFailedPreviously => "unkey-failed-previously",
        TxRefusalReason.UnkeyInProgress => "unkey-in-progress",
        TxRefusalReason.KeyFailed => "key-failed",
        TxRefusalReason.ServerStopping => "server-stopping",
        TxRefusalReason.RadioMemoryBusy => ControlProtocol.MemoryBusy,
        _ => ControlProtocol.Failed,
    };

    /// <summary>Map an unkey reason to its protocol name.</summary>
    /// <param name="reason">The reason.</param>
    /// <returns>The kebab-case name.</returns>
    public static string ReasonName(UnkeyReason reason) => reason switch
    {
        UnkeyReason.Operator => "operator",
        UnkeyReason.DeadMan => "dead-man",
        UnkeyReason.Timeout => "timeout",
        UnkeyReason.ClientDisconnected => "client-disconnected",
        UnkeyReason.Logout => "logout",
        UnkeyReason.ServerStarting => "server-starting",
        UnkeyReason.ServerStopping => "server-stopping",
        UnkeyReason.KeyFailed => "key-failed",
        UnkeyReason.BandViolation => "band-violation",
        _ => "unknown",
    };

    /// <summary>Register a newly opened control socket, disarmed.</summary>
    /// <param name="sessionId">The operator's session.</param>
    /// <param name="username">The operator.</param>
    /// <returns>The connection.</returns>
    public TxConnection RegisterConnection(string sessionId, string username)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        ArgumentException.ThrowIfNullOrEmpty(username);
        var connection = new TxConnection(sessionId, username);
        lock (_gate)
        {
            _connections[connection.Id] = connection;
        }

        return connection;
    }

    /// <summary>Arm or disarm a page. Disarming while keyed unkeys (<see cref="UnkeyReason.Operator"/>).</summary>
    /// <param name="connection">The page.</param>
    /// <param name="armed">The new state.</param>
    /// <returns>An error code, or <see langword="null"/> on success.</returns>
    public async Task<string?> SetArmedAsync(TxConnection connection, bool armed)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (armed && !ServerEnabled)
        {
            return ControlProtocol.TxDisabled;
        }

        TxLease? lease;
        lock (_gate)
        {
            if (connection.Closed)
            {
                return ControlProtocol.Failed;
            }

            connection.Armed = armed;
            lease = armed ? null : connection.Lease;
        }

        _logger.LogInformation("TX {State} by '{Username}' (page {Connection}).", armed ? "armed" : "disarmed", connection.Username, connection.Id);
        if (lease is not null)
        {
            await _guard.UnkeyAsync(lease, UnkeyReason.Operator).ConfigureAwait(false);
        }

        RaiseChanged();
        return null;
    }

    /// <summary>Key the transmitter for a page (PTT down).</summary>
    /// <param name="connection">The page.</param>
    /// <param name="cancellationToken">Cancels the key request (treated as a failed key by the guard).</param>
    /// <returns>An error code, or <see langword="null"/> when keyed.</returns>
    public async Task<string?> PttDownAsync(TxConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        bool armed;
        lock (_gate)
        {
            armed = connection.Armed && !connection.Closed;
        }

        long? frequency = _radio.FrequencySource?.TxFrequencyHz;
        if (ServerEnabled && !armed)
        {
            Audit(TxAuditKind.KeyRefused, connection.HolderId, frequency, TxRefusalReason.NotArmed);
            return ControlProtocol.NotArmed;
        }

        if (ServerEnabled && _radio.Driver?.State != RadioConnectionState.Connected)
        {
            return ControlProtocol.NotConnected;
        }

        // An EEPROM session runs, or the radio is still in its serial-configuration window (it would refuse TX by
        // itself and end an active TX). The mirror PTT controller refuses as well (the backstop under the driver lock).
        if (_radio.Memory?.BlocksPtt == true)
        {
            Audit(TxAuditKind.KeyRefused, connection.HolderId, frequency, TxRefusalReason.RadioMemoryBusy);
            return ControlProtocol.MemoryBusy;
        }

        // With TX disabled the guard refuses (TxDisabled) and audits it.
        TxKeyResult result;
        Interlocked.Increment(ref _keyRequests);
        try
        {
            result = await _guard.KeyAsync(connection.HolderId, TxPathId, frequency, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _keyRequests);
        }

        if (!result.Granted)
        {
            RaiseChanged();

            // A session that started while the key request was in flight: the controller refused (the backstop).
            return result.Refusal == TxRefusalReason.KeyFailed && _radio.Memory?.BlocksPtt == true
                ? ControlProtocol.MemoryBusy
                : ErrorCode(result.Refusal);
        }

        var lease = result.Lease!;
        UnkeyReason? undo = null;
        lock (_gate)
        {
            if (connection.Closed)
            {
                undo = UnkeyReason.ClientDisconnected;
            }
            else if (!connection.Armed)
            {
                undo = UnkeyReason.Operator;
            }
            else if (_guard.IsActive(lease))
            {
                connection.Lease = lease;
                connection.LastEnd = null;
                _keyed = connection;
            }
        }

        if (undo is { } reason)
        {
            // Closed or disarmed while the key request was in flight.
            await _guard.UnkeyAsync(lease, reason).ConfigureAwait(false);
            RaiseChanged();
            return ControlProtocol.NotArmed;
        }

        RaiseChanged();
        return _guard.IsActive(lease) ? null : ControlProtocol.NotKeyed;
    }

    /// <summary>
    /// Record a PTT press the page blocked itself (TX not allowed on the page: not armed, TX disabled, radio not
    /// connected). Never keys and never reaches the guard: it only audits a <see cref="TxAuditKind.KeyRefused"/>, with
    /// the refusal the server sees, at most once per page per <see cref="BlockedPttAuditInterval"/>.
    /// </summary>
    /// <param name="connection">The page.</param>
    /// <returns>The error code for the ack (<c>tx-disabled</c>, <c>not-armed</c>, <c>not-connected</c>), or <see langword="null"/>.</returns>
    public string? RecordBlockedPtt(TxConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var now = _time.GetUtcNow();
        bool armed;
        bool audit;
        lock (_gate)
        {
            armed = connection.Armed && !connection.Closed;
            audit = connection.LastBlockedAudit is not { } last || now - last >= BlockedPttAuditInterval;
            if (audit)
            {
                connection.LastBlockedAudit = now;
            }
        }

        bool connected = _radio.Driver?.State == RadioConnectionState.Connected;
        var (refusal, error) = !ServerEnabled ? (TxRefusalReason.TxDisabled, ControlProtocol.TxDisabled)
            : !armed ? (TxRefusalReason.NotArmed, ControlProtocol.NotArmed)
            : !connected ? (TxRefusalReason.None, ControlProtocol.NotConnected)
            : (TxRefusalReason.None, (string?)null);
        if (audit)
        {
            string detail = refusal == TxRefusalReason.None
                ? $"{BlockedPttDetail} ({(connected ? "the page saw TX as not allowed" : "radio not connected")})"
                : BlockedPttDetail;
            Audit(TxAuditKind.KeyRefused, connection.HolderId, _radio.FrequencySource?.TxFrequencyHz, refusal, detail);
        }

        return error;
    }

    /// <summary>Keep the page's transmission alive and re-check the band (it unkeys on a band violation).</summary>
    /// <param name="connection">The page.</param>
    /// <returns>An error code, or <see langword="null"/> while keyed.</returns>
    public async Task<string?> HeartbeatAsync(TxConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        TxLease? lease;
        lock (_gate)
        {
            lease = connection.Lease;
        }

        if (lease is null || !_guard.Heartbeat(lease))
        {
            return ControlProtocol.NotKeyed;
        }

        // The radio shows its TX frequency while transmitting (for example a repeater offset).
        if (_radio.FrequencySource?.TxFrequencyHz is { } hz && !InBand(hz))
        {
            _logger.LogWarning("TX frequency {Frequency} Hz left the band allow-list while keyed; unkeying.", hz);
            await _guard.UnkeyAsync(lease, UnkeyReason.BandViolation).ConfigureAwait(false);
            return ControlProtocol.OutsideBand;
        }

        return null;
    }

    /// <summary>Unkey the page's transmission (PTT up).</summary>
    /// <param name="connection">The page.</param>
    /// <returns>An error code, or <see langword="null"/> when unkeyed.</returns>
    public async Task<string?> PttUpAsync(TxConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        TxLease? lease;
        lock (_gate)
        {
            lease = connection.Lease;
        }

        if (lease is null)
        {
            // A key request may still be in flight for this page: make sure it ends too.
            await _guard.OnHolderDisconnectedAsync(connection.HolderId).ConfigureAwait(false);
            return ControlProtocol.NotKeyed;
        }

        await _guard.UnkeyAsync(lease, UnkeyReason.Operator).ConfigureAwait(false);
        return null;
    }

    /// <summary>Forget a closed page: disarm it and unkey it (<see cref="UnkeyReason.ClientDisconnected"/>).</summary>
    /// <param name="connection">The page.</param>
    /// <returns>A task that completes when any unkey has finished.</returns>
    public async Task OnConnectionClosedAsync(TxConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        lock (_gate)
        {
            connection.Closed = true;
            connection.Armed = false;
            _connections.Remove(connection.Id);
        }

        // Also covers a key request still in flight (the guard's active lease has the page's holder id).
        await _guard.OnHolderDisconnectedAsync(connection.HolderId).ConfigureAwait(false);
        RaiseChanged();
    }

    /// <summary>A session ended (logout, password change, idle limit): disarm its pages and unkey (<see cref="UnkeyReason.Logout"/>).</summary>
    /// <param name="sessionId">The session.</param>
    /// <returns>A task that completes when any unkey has finished.</returns>
    public async Task OnSessionEndedAsync(string sessionId)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        List<TxConnection> pages;
        lock (_gate)
        {
            pages = [.. _connections.Values.Where(c => string.Equals(c.SessionId, sessionId, StringComparison.Ordinal))];
            foreach (var page in pages)
            {
                page.Armed = false;
            }
        }

        foreach (var page in pages)
        {
            await _guard.OnHolderLoggedOutAsync(page.HolderId).ConfigureAwait(false);
        }

        if (pages.Count > 0)
        {
            RaiseChanged();
        }
    }

    /// <summary>Tell whether a page of the given session is armed (and TX is enabled).</summary>
    /// <param name="connectionId">The connection id sent in <c>hello</c>.</param>
    /// <param name="sessionId">The caller's session; a page of another session counts as not armed.</param>
    /// <returns><see langword="true"/> when both TX stages are on.</returns>
    public bool IsArmed(string? connectionId, string? sessionId)
    {
        if (!ServerEnabled || connectionId is null || sessionId is null)
        {
            return false;
        }

        lock (_gate)
        {
            return _connections.TryGetValue(connectionId, out var connection)
                && string.Equals(connection.SessionId, sessionId, StringComparison.Ordinal)
                && connection.Armed
                && !connection.Closed;
        }
    }

    /// <summary>Tell whether a connection belongs to a session.</summary>
    /// <param name="connectionId">The connection id.</param>
    /// <param name="sessionId">The session id.</param>
    /// <returns><see langword="true"/> when the connection is open and belongs to the session.</returns>
    public bool BelongsTo(string connectionId, string sessionId)
    {
        lock (_gate)
        {
            return _connections.TryGetValue(connectionId, out var connection)
                && string.Equals(connection.SessionId, sessionId, StringComparison.Ordinal);
        }
    }

    /// <summary>Tell whether a page holds the active TX lease right now (the TX audio gate).</summary>
    /// <param name="connectionId">The connection id.</param>
    /// <param name="lease">The active lease of that page.</param>
    /// <returns><see langword="true"/> while the page's lease is active in the guard.</returns>
    public bool HoldsActiveLease(string connectionId, out TxLease? lease)
    {
        lock (_gate)
        {
            lease = _connections.TryGetValue(connectionId, out var connection) ? connection.Lease : null;
        }

        if (lease is not null && _guard.IsActive(lease))
        {
            return true;
        }

        lease = null;
        return false;
    }

    /// <summary>Get the TX view of a page.</summary>
    /// <param name="connection">The page.</param>
    /// <returns>The view sent in the <c>tx</c> section.</returns>
    public TxView ViewFor(TxConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        long? frequency = _radio.FrequencySource?.TxFrequencyHz;
        lock (_gate)
        {
            bool selfKeyed = connection.Lease is { } lease && _guard.IsActive(lease);
            bool otherKeyed = !selfKeyed && _keyed is { Lease: { } other } && !ReferenceEquals(_keyed, connection) && _guard.IsActive(other);
            return new TxView(
                ServerEnabled,
                connection.Armed,
                selfKeyed ? "keyed" : "idle",
                selfKeyed ? "self" : otherKeyed ? "other" : null,
                frequency,
                frequency is { } hz ? InBand(hz) : null,
                connection.LastEnd is { } end ? new TxLastEnd(ReasonName(end)) : null);
        }
    }

    /// <summary>Stop observing the guard.</summary>
    public void Dispose() => _guard.LeaseEnded -= OnLeaseEnded;

    private void OnLeaseEnded(object? sender, TxLeaseEnded ended)
    {
        bool changed = false;
        lock (_gate)
        {
            foreach (var connection in _connections.Values)
            {
                if (connection.Lease is { } lease && lease.Id == ended.Lease.Id)
                {
                    connection.Lease = null;
                    connection.LastEnd = ended.Reason;
                    changed = true;
                }
            }

            if (_keyed is { Lease: null } || (_keyed?.Lease is { } keyed && keyed.Id == ended.Lease.Id))
            {
                _keyed = null;
            }
        }

        if (changed)
        {
            RaiseChanged();
        }
    }

    private void Audit(TxAuditKind kind, string holderId, long? frequency, TxRefusalReason refusal, string? detail = null)
    {
        try
        {
            _audit.Record(new TxAuditEvent(_time.GetUtcNow(), kind, holderId, TxPathId, frequency, refusal, null, null, detail));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The TX audit event could not be recorded.");
        }
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "A TX state subscriber failed.");
        }
    }
}

/// <summary>The <c>tx</c> section of a snapshot or delta, per page.</summary>
/// <param name="ServerEnabled">The configuration allows TX.</param>
/// <param name="Armed">This page armed TX.</param>
/// <param name="State"><c>idle</c> or <c>keyed</c> (this page).</param>
/// <param name="Holder"><c>self</c>, <c>other</c> (another page transmits) or <see langword="null"/>.</param>
/// <param name="FrequencyHz">The radio's TX frequency, or <see langword="null"/> when unknown.</param>
/// <param name="InBand">Whether the frequency is in the band allow-list, or <see langword="null"/> when unknown.</param>
/// <param name="LastEnd">Why this page's last transmission ended.</param>
internal sealed record TxView(bool ServerEnabled, bool Armed, string State, string? Holder, long? FrequencyHz, bool? InBand, TxLastEnd? LastEnd);

/// <summary>Why a transmission ended.</summary>
/// <param name="Reason">The kebab-case <see cref="UnkeyReason"/>.</param>
internal sealed record TxLastEnd(string Reason);
