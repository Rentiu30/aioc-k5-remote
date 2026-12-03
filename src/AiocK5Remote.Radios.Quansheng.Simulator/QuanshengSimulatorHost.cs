// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Transport;

namespace AiocK5Remote.Radios.Quansheng.Simulator;

/// <summary>
/// Runs a <see cref="QuanshengFirmwareModel"/> on the radio end of an <see cref="IByteTransport"/>: received bytes
/// are fed to the model and its replies written back; while a sweep runs, one pass is streamed every
/// <see cref="SweepPassInterval"/>. One lock serialises every model access and the write that follows it, so
/// output keeps the order in which the model produced it.
/// </summary>
public sealed class QuanshengSimulatorHost
{
    private readonly QuanshengFirmwareModel _model;
    private readonly IByteTransport _transport;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Create a host.</summary>
    /// <param name="model">The firmware model; the host owns all access to it while running.</param>
    /// <param name="radioEnd">The transport end that plays the radio's serial port.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public QuanshengSimulatorHost(QuanshengFirmwareModel model, IByteTransport radioEnd)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(radioEnd);
        _model = model;
        _transport = radioEnd;
    }

    /// <summary>Gets the time between two sweep passes. Defaults to 20 ms.</summary>
    public TimeSpan SweepPassInterval { get; init; } = TimeSpan.FromMilliseconds(20);

    /// <summary>Serve the transport until the peer closes it (a read returns 0) or the token is cancelled.</summary>
    /// <param name="cancellationToken">Stops the host.</param>
    /// <returns>A task that completes when the peer has closed the transport.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pump = PumpLoopAsync(stop.Token);
        try
        {
            var buffer = new byte[512];
            while (true)
            {
                int read = await _transport.ReadAsync(buffer, stop.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                await WithModelAsync(m => m.Receive(buffer.AsSpan(0, read)), stop.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            try
            {
                await pump.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when the host stops.
            }
        }
    }

    /// <summary>Run <paramref name="emit"/> on the model under the lock and send the bytes it returns.</summary>
    /// <param name="emit">Callback that produces radio output, for example <see cref="QuanshengFirmwareModel.EmitHomeScreen"/>.</param>
    /// <param name="cancellationToken">Cancels waiting for the lock or the write.</param>
    /// <returns>A task that completes when the bytes are written.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="emit"/> is <see langword="null"/>.</exception>
    public Task SendAsync(Func<QuanshengFirmwareModel, byte[]> emit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(emit);
        return WithModelAsync(emit, cancellationToken);
    }

    private async Task PumpLoopAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await Task.Delay(SweepPassInterval, cancellationToken).ConfigureAwait(false);
            await WithModelAsync(m => m.PumpSweep(1), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task WithModelAsync(Func<QuanshengFirmwareModel, byte[]> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] output = action(_model);
            if (output.Length > 0)
            {
                await _transport.WriteAsync(output, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
