// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Security.Claims;
using System.Text.Json;
using AiocK5Remote.Server.Security;
using AiocK5Remote.Server.Tx;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace AiocK5Remote.Server.Auth;

/// <summary>The login API: <c>POST /api/login</c>, <c>POST /api/logout</c> and <c>GET /api/session</c>.</summary>
internal static class AuthEndpoints
{
    /// <summary>The rate-limiter policy applied to the login endpoint.</summary>
    public const string LoginRateLimitPolicy = "login";

    /// <summary>The authentication cookie name (the <c>__Host-</c> prefix pins it to this host, path / and HTTPS).</summary>
    public const string CookieName = "__Host-aiock5remote";

    private const string InvalidCredentials = "Invalid user name or password.";

    // Verified when the user is unknown, so the response time does not reveal whether the user exists.
    private static readonly Lazy<(OperatorAccount Account, string Hash)> DummyAccount = new(() =>
    {
        var account = new OperatorAccount { Username = "nobody", PasswordHash = string.Empty };
        return (account, new PasswordHasher<OperatorAccount>().HashPassword(account, Guid.NewGuid().ToString("N")));
    });

    /// <summary>Map the endpoints.</summary>
    /// <param name="app">The route builder.</param>
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPost("/api/login", LoginAsync).RequireRateLimiting(LoginRateLimitPolicy);
        app.MapPost("/api/logout", LogoutAsync);
        app.MapGet("/api/session", Session);
    }

    private static async Task<IResult> LoginAsync(
        HttpContext context, OriginPolicy origins, UserStore store, IPasswordHasher<OperatorAccount> hasher, SessionRegistry sessions, ILoggerFactory loggers)
    {
        var logger = loggers.CreateLogger(typeof(AuthEndpoints));
        if (!origins.IsAllowed(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!context.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        LoginRequest? request;
        try
        {
            request = await context.Request.ReadFromJsonAsync(AuthJsonContext.Default.LoginRequest, context.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return Results.BadRequest(new ErrorResponse("The request body is not valid JSON."));
        }

        var username = request?.Username ?? string.Empty;
        var password = request?.Password ?? string.Empty;
        var account = store.Load();
        if (account is null || !string.Equals(account.Username, username, StringComparison.Ordinal))
        {
            var dummy = DummyAccount.Value;
            hasher.VerifyHashedPassword(dummy.Account, dummy.Hash, password);
            logger.LogWarning("Failed login for an unknown user from {Remote}.", context.Connection.RemoteIpAddress);
            return Unauthorized();
        }

        var verdict = hasher.VerifyHashedPassword(account, account.PasswordHash, password);
        if (verdict == PasswordVerificationResult.Failed)
        {
            logger.LogWarning("Failed login for '{Username}' from {Remote}.", account.Username, context.Connection.RemoteIpAddress);
            return Unauthorized();
        }

        var changed = false;
        if (verdict == PasswordVerificationResult.SuccessRehashNeeded)
        {
            account.PasswordHash = hasher.HashPassword(account, password);
            changed = true;
        }

        if (string.IsNullOrEmpty(account.SecurityStamp))
        {
            // An account file written before security stamps existed.
            account.SecurityStamp = OperatorAccount.NewSecurityStamp();
            changed = true;
        }

        if (changed)
        {
            store.Save(account);
        }

        var sessionId = sessions.Start(account.Username, account.SecurityStamp);
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.Name, account.Username),
                new Claim(SessionRegistry.SessionClaim, sessionId),
                new Claim(SessionRegistry.StampClaim, account.SecurityStamp),
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);

        // Persistent: the cookie survives a browser restart; it slides with the session idle limit.
        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = true }).ConfigureAwait(false);
        logger.LogInformation("'{Username}' logged in from {Remote}.", account.Username, context.Connection.RemoteIpAddress);
        return Results.Json(new SessionResponse(account.Username, sessionId), AuthJsonContext.Default.SessionResponse);
    }

    private static async Task<IResult> LogoutAsync(HttpContext context, OriginPolicy origins, SessionRegistry sessions, TxCoordinator tx)
    {
        if (!origins.IsAllowed(context.Request))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var sessionId = SessionRegistry.SessionIdOf(context.User);
        sessions.End(context.User);
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
        if (sessionId is not null)
        {
            // Unkey (Logout) and disarm every page of the session before answering.
            await tx.OnSessionEndedAsync(sessionId).ConfigureAwait(false);
        }

        return Results.NoContent();
    }

    private static IResult Session(HttpContext context) =>
        context.User.Identity is { IsAuthenticated: true, Name: { } name }
            ? Results.Json(new SessionResponse(name, SessionRegistry.SessionIdOf(context.User)), AuthJsonContext.Default.SessionResponse)
            : Results.StatusCode(StatusCodes.Status401Unauthorized);

    private static IResult Unauthorized() =>
        Results.Json(new ErrorResponse(InvalidCredentials), AuthJsonContext.Default.ErrorResponse, statusCode: StatusCodes.Status401Unauthorized);
}
