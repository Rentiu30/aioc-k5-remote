// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AiocK5Remote.Server.Auth;

/// <summary>The single operator account stored in <c>users.json</c>. Only the password hash is stored.</summary>
internal sealed class OperatorAccount
{
    /// <summary>Gets or sets the user name.</summary>
    public required string Username { get; set; }

    /// <summary>Gets or sets the ASP.NET Core Identity password hash (PBKDF2).</summary>
    public required string PasswordHash { get; set; }

    /// <summary>
    /// Gets or sets the security stamp: 32 random hex characters, replaced on every password change, so the sessions
    /// issued before the change are rejected. <see langword="null"/> in an account file written before security stamps existed.
    /// </summary>
    public string? SecurityStamp { get; set; }

    /// <summary>Create a new random security stamp.</summary>
    /// <returns>32 hex characters.</returns>
    public static string NewSecurityStamp() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
}

/// <summary>The JSON request body of <c>POST /api/login</c>.</summary>
/// <param name="Username">The user name.</param>
/// <param name="Password">The password.</param>
internal sealed record LoginRequest(string? Username, string? Password);

/// <summary>The JSON response of the session endpoints.</summary>
/// <param name="Username">The signed-in user.</param>
/// <param name="SessionId">The session id (not needed by the browser; used by tests).</param>
internal sealed record SessionResponse(string Username, string? SessionId);

/// <summary>A JSON error response.</summary>
/// <param name="Error">A generic message.</param>
internal sealed record ErrorResponse(string Error);

/// <summary>Source-generated JSON metadata for the account file and the auth endpoints (camelCase).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true)]
[JsonSerializable(typeof(OperatorAccount))]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(SessionResponse))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(SessionFile))]
internal sealed partial class AuthJsonContext : JsonSerializerContext;
