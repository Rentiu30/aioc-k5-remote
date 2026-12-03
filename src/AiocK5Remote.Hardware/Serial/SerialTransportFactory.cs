// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Core.Transport;

namespace AiocK5Remote.Hardware.Serial;

/// <summary>Creates the transport factory a radio driver's reconnect supervisor calls to (re)open the serial port.</summary>
public static class SerialTransportFactory
{
    /// <summary>Create a factory that opens a new <see cref="SerialByteTransport"/> on each call.</summary>
    /// <param name="options">Port settings.</param>
    /// <param name="timeProvider">Time source for write pacing; <see langword="null"/> uses the system clock.</param>
    /// <returns>A function that opens the port; it throws <see cref="IOException"/> when the port cannot be opened.</returns>
    public static Func<CancellationToken, ValueTask<IByteTransport>> Create(
        SerialTransportOptions options, TimeProvider? timeProvider = null) =>
        Create(options, timeProvider, static o => new SystemSerialPortAdapter(o));

    internal static Func<CancellationToken, ValueTask<IByteTransport>> Create(
        SerialTransportOptions options,
        TimeProvider? timeProvider,
        Func<SerialTransportOptions, ISerialPortAdapter> adapterFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(adapterFactory);
        options.Validate();
        return async cancellationToken => await SerialByteTransport
            .OpenAsync(options, timeProvider, adapterFactory, cancellationToken)
            .ConfigureAwait(false);
    }
}
