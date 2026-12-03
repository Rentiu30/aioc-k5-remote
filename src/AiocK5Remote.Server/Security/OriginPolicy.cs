// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Server.Configuration;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server.Security;

/// <summary>
/// Cross-site request protection for state-changing requests and WebSockets: the <c>Origin</c> header must be
/// present and equal the request's own origin (<c>{scheme}://{host}</c>, ordinal case-insensitive) or one of
/// <c>AiocK5Remote:Http:AllowedOrigins</c>.
/// </summary>
internal sealed class OriginPolicy
{
    private readonly string[] _allowed;

    /// <summary>Create the policy.</summary>
    /// <param name="options">Server settings (<c>Http:AllowedOrigins</c>).</param>
    public OriginPolicy(IOptions<AiocK5RemoteOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _allowed = [.. options.Value.Http.AllowedOrigins.Select(o => o.Trim().TrimEnd('/'))];
    }

    /// <summary>Check the request's <c>Origin</c> header.</summary>
    /// <param name="request">The request.</param>
    /// <returns><see langword="true"/> when the origin is present and allowed.</returns>
    public bool IsAllowed(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var origins = request.Headers.Origin;
        if (origins.Count != 1 || string.IsNullOrEmpty(origins[0]))
        {
            return false;
        }

        var origin = origins[0]!;
        if (string.Equals(origin, $"{request.Scheme}://{request.Host.Value}", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return _allowed.Any(allowed => string.Equals(origin, allowed, StringComparison.OrdinalIgnoreCase));
    }
}
