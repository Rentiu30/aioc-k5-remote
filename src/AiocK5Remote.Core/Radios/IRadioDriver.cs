// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Ptt;

namespace AiocK5Remote.Core.Radios;

/// <summary>
/// A pluggable driver for one radio model connected through an AIOC (or a compatible interface).
/// </summary>
public interface IRadioDriver : IAsyncDisposable
{
    /// <summary>Gets the stable identifier of the driver (for example <c>quansheng.uvk5-dock</c>).</summary>
    string DriverId { get; }

    /// <summary>Gets what the connected radio can do, including its transmit paths.</summary>
    RadioCapabilities Capabilities { get; }

    /// <summary>Gets the current connection state.</summary>
    RadioConnectionState State { get; }

    /// <summary>Occurs when <see cref="State"/> changes; the argument is the new state.</summary>
    event EventHandler<RadioConnectionState>? StateChanged;

    /// <summary>Open the connection to the radio.</summary>
    /// <param name="cancellationToken">Token that cancels the connection attempt.</param>
    /// <returns>A task that completes when the radio is connected.</returns>
    Task ConnectAsync(CancellationToken cancellationToken);

    /// <summary>Close the connection to the radio.</summary>
    /// <param name="cancellationToken">Token that cancels the disconnect.</param>
    /// <returns>A task that completes when the radio is disconnected.</returns>
    Task DisconnectAsync(CancellationToken cancellationToken);

    /// <summary>Get the PTT controller that keys the given transmit path.</summary>
    /// <param name="txPathId">Identifier of a path listed in <see cref="RadioCapabilities.TxPaths"/>.</param>
    /// <returns>The controller for that path.</returns>
    /// <exception cref="ArgumentException">The radio has no transmit path with that identifier.</exception>
    IPttController GetPttController(string txPathId);
}
