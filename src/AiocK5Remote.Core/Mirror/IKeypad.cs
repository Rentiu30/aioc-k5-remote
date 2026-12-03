// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Mirror;

/// <summary>Presses the radio's keys remotely, by key identifier.</summary>
public interface IKeypad
{
    /// <summary>Gets the identifiers of the keys this keypad accepts.</summary>
    IReadOnlyList<string> KeyIds { get; }

    /// <summary>Press and hold a key until <see cref="ReleaseAsync"/>.</summary>
    /// <param name="keyId">One of <see cref="KeyIds"/>.</param>
    /// <param name="cancellationToken">Token that cancels the request.</param>
    /// <returns>A task that completes when the press has been sent.</returns>
    /// <exception cref="ArgumentException"><paramref name="keyId"/> is not one of <see cref="KeyIds"/>.</exception>
    /// <exception cref="InvalidOperationException">The radio is not connected.</exception>
    Task HoldAsync(string keyId, CancellationToken cancellationToken);

    /// <summary>Press and release a key.</summary>
    /// <param name="keyId">One of <see cref="KeyIds"/>.</param>
    /// <param name="cancellationToken">Token that cancels the request.</param>
    /// <returns>A task that completes when the press and the release have been sent.</returns>
    /// <exception cref="ArgumentException"><paramref name="keyId"/> is not one of <see cref="KeyIds"/>.</exception>
    /// <exception cref="InvalidOperationException">The radio is not connected.</exception>
    Task ClickAsync(string keyId, CancellationToken cancellationToken);

    /// <summary>Release the held key, if any.</summary>
    /// <param name="cancellationToken">Token that cancels the request.</param>
    /// <returns>A task that completes when the release has been sent.</returns>
    /// <exception cref="InvalidOperationException">The radio is not connected.</exception>
    Task ReleaseAsync(CancellationToken cancellationToken);
}
