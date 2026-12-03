// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Server.Security;

/// <summary>
/// Requires a signed-in operator for everything except the login page and its assets, the favicon, the health
/// endpoint and <c>POST /api/login</c>. Anonymous HTML requests are redirected to <c>/login</c>; every other
/// anonymous request gets 401.
/// </summary>
internal sealed class AuthGateMiddleware
{
    private static readonly string[] AnonymousPaths =
        ["/login", "/login.html", "/js/login.js", "/js/login.js.map", "/favicon.ico", "/healthz"];

    private readonly RequestDelegate _next;

    /// <summary>Create the middleware.</summary>
    /// <param name="next">The next middleware.</param>
    public AuthGateMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        _next = next;
    }

    /// <summary>Handle a request.</summary>
    /// <param name="context">The request context.</param>
    /// <returns>A task that completes when the request is handled.</returns>
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.User.Identity?.IsAuthenticated == true || IsAnonymousAllowed(context.Request))
        {
            return _next(context);
        }

        if (IsHtmlRequest(context.Request))
        {
            context.Response.Redirect("/login");
        }
        else
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        }

        return Task.CompletedTask;
    }

    /// <summary>Check whether a request may proceed without a signed-in operator.</summary>
    /// <param name="request">The request.</param>
    /// <returns><see langword="true"/> for the anonymous allow list.</returns>
    internal static bool IsAnonymousAllowed(HttpRequest request)
    {
        var path = request.Path.Value ?? string.Empty;
        if (path.Contains("..", StringComparison.Ordinal) || path.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        if (AnonymousPaths.Any(p => string.Equals(path, p, StringComparison.OrdinalIgnoreCase))
            || path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return HttpMethods.IsPost(request.Method) && string.Equals(path, "/api/login", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Decide whether an anonymous request should be redirected to the login page instead of getting 401.</summary>
    /// <param name="request">The request.</param>
    /// <returns><see langword="true"/> for page requests outside <c>/api</c> and <c>/ws</c>.</returns>
    internal static bool IsHtmlRequest(HttpRequest request)
    {
        if (request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments("/ws", StringComparison.OrdinalIgnoreCase)
            || !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)))
        {
            return false;
        }

        var path = request.Path.Value ?? "/";
        return path == "/"
            || path.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
            || request.Headers.Accept.Any(a => a?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true);
    }
}
