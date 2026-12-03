// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Server.Configuration;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server.Auth;

/// <summary>
/// Runs first at start-up. Seeds the operator account from <c>AiocK5Remote:Auth:InitialPassword</c> when no account
/// exists, and otherwise reports what is configured. There is never a default password.
/// </summary>
internal sealed class InitialPasswordSeeder : IHostedService
{
    private readonly UserStore _store;
    private readonly IPasswordHasher<OperatorAccount> _hasher;
    private readonly AuthSettings _settings;
    private readonly ILogger<InitialPasswordSeeder> _logger;

    /// <summary>Create the seeder.</summary>
    /// <param name="store">The account store.</param>
    /// <param name="hasher">The password hasher.</param>
    /// <param name="options">Server settings.</param>
    /// <param name="logger">Logger.</param>
    public InitialPasswordSeeder(
        UserStore store, IPasswordHasher<OperatorAccount> hasher, IOptions<AiocK5RemoteOptions> options, ILogger<InitialPasswordSeeder> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _store = store;
        _hasher = hasher;
        _settings = options.Value.Auth;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var configured = !string.IsNullOrEmpty(_settings.InitialPassword);
        if (_store.Load() is not null)
        {
            if (configured)
            {
                _logger.LogWarning("AiocK5Remote:Auth:InitialPassword is ignored because an operator account exists; remove the setting.");
            }

            return Task.CompletedTask;
        }

        if (!configured)
        {
            _logger.LogError(
                "No operator account is configured, so nobody can log in. Run 'AiocK5Remote.Server set-password' to create one.");
            return Task.CompletedTask;
        }

        if (PasswordPolicy.Validate(_settings.InitialPassword) is { } problem)
        {
            _logger.LogError("AiocK5Remote:Auth:InitialPassword is rejected: {Problem} No operator account was created.", problem);
            return Task.CompletedTask;
        }

        var account = new OperatorAccount { Username = _settings.Username, PasswordHash = string.Empty, SecurityStamp = OperatorAccount.NewSecurityStamp() };
        account.PasswordHash = _hasher.HashPassword(account, _settings.InitialPassword!);
        _store.Save(account);
        _logger.LogWarning(
            "Created the operator account '{Username}' from AiocK5Remote:Auth:InitialPassword. Remove the setting from the configuration now.",
            account.Username);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
