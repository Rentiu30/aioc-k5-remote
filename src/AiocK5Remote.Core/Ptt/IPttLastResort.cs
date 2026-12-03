// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Safety;

namespace AiocK5Remote.Core.Ptt;

/// <summary>
/// Optional capability of an <see cref="IPttController"/> that can force the hardware line off by other means
/// than a normal unkey, for example by closing the device. <see cref="TxGuard"/> calls it once when a path
/// could not be unkeyed after every retry.
/// </summary>
public interface IPttLastResort
{
    /// <summary>Force the transmitter into a safe (unkeyed) state, whatever it costs (the device may become unusable).</summary>
    /// <param name="cancellationToken">Token that is cancelled when the guard's call deadline expires.</param>
    /// <returns>A task that completes when the safe state has been forced.</returns>
    Task ForceSafeStateAsync(CancellationToken cancellationToken);
}
