// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Server.Auth;

/// <summary>The operator password rules.</summary>
internal static class PasswordPolicy
{
    /// <summary>The minimum password length.</summary>
    public const int MinimumLength = 12;

    /// <summary>Check a new password.</summary>
    /// <param name="password">The candidate password.</param>
    /// <returns><see langword="null"/> when acceptable, else the reason.</returns>
    public static string? Validate(string? password) =>
        password is null || password.Length < MinimumLength
            ? $"The password must have at least {MinimumLength} characters."
            : null;
}
