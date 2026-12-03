// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Core.Transport;
using AiocK5Remote.Radios.Quansheng.Simulator;

namespace AiocK5Remote.Server.Radio;

/// <summary>Timing of the simulated radio's screen output.</summary>
internal sealed class SimulatedRadioOptions
{
    /// <summary>Gets the status-bar period (keeps the UI stream alive). Default: 500 ms.</summary>
    public TimeSpan StatusBarInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Gets the home-screen period; <see cref="Timeout.InfiniteTimeSpan"/> disables it. Default: 2 s.</summary>
    public TimeSpan HomeScreenInterval { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets the firmware model's start-up state; <see langword="null"/> (the default) uses
    /// <see cref="QuanshengEepromFixture.CreateImage"/> as EEPROM and the model defaults otherwise.
    /// </summary>
    public QuanshengSimulatorOptions? Firmware { get; init; }
}

/// <summary>
/// The development and test radio: a <see cref="QuanshengFirmwareModel"/> served over a fresh
/// <see cref="LoopbackTransport"/> pair per connect. It has no RF path. While a link is open a timer emits a status bar
/// (RX flag, 8.40 V) and the home screen periodically.
/// </summary>
internal sealed class SimulatedRadio : IAsyncDisposable
{
    private readonly SimulatedRadioOptions _options;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly ITimer _statusTimer;
    private readonly ITimer _homeTimer;
    private Link? _link;
    private bool _disposed;

    /// <summary>Create the simulated radio.</summary>
    /// <param name="time">Clock for the screen timers.</param>
    /// <param name="options">Screen timing; <see langword="null"/> for the defaults.</param>
    public SimulatedRadio(TimeProvider time, SimulatedRadioOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        _options = options ?? new SimulatedRadioOptions();
        Model = new QuanshengFirmwareModel(
            _options.Firmware ?? new QuanshengSimulatorOptions { EepromImage = QuanshengEepromFixture.CreateImage() });
        _statusTimer = time.CreateTimer(_ => Emit(m => m.EmitStatusBar(2, 0, 0, 840)), null, _options.StatusBarInterval, _options.StatusBarInterval);
        _homeTimer = time.CreateTimer(_ => Emit(m => m.EmitHomeScreen()), null, _options.HomeScreenInterval, _options.HomeScreenInterval);
    }

    /// <summary>Gets the firmware model. Access it only through <see cref="Host"/> while a link is open.</summary>
    internal QuanshengFirmwareModel Model { get; }

    /// <summary>Gets the host serving the current link, or <see langword="null"/> before the first connect.</summary>
    internal QuanshengSimulatorHost? Host
    {
        get
        {
            lock (_gate)
            {
                return _link?.Host;
            }
        }
    }

    /// <summary>Open a new link: the transport factory handed to the mirror driver.</summary>
    /// <param name="cancellationToken">Cancels the open.</param>
    /// <returns>The PC end of the new link.</returns>
    /// <exception cref="ObjectDisposedException">The radio was disposed.</exception>
    public async ValueTask<IByteTransport> OpenAsync(CancellationToken cancellationToken)
    {
        Link? previous;
        Link next;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            previous = _link;
            var (pc, radio) = LoopbackTransport.CreatePair();
            var host = new QuanshengSimulatorHost(Model, radio);
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            next = new Link(pc, radio, host, cancellation, host.RunAsync(cancellation.Token));
            _link = next;
        }

        if (previous is not null)
        {
            await previous.StopAsync().ConfigureAwait(false);
        }

        return next.PcEnd;
    }

    /// <summary>Stop the timers and the current link.</summary>
    /// <returns>A task that completes when the link has stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        Link? link;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            link = _link;
            _link = null;
        }

        await _statusTimer.DisposeAsync().ConfigureAwait(false);
        await _homeTimer.DisposeAsync().ConfigureAwait(false);
        await _stop.CancelAsync().ConfigureAwait(false);
        if (link is not null)
        {
            await link.StopAsync().ConfigureAwait(false);
        }

        _stop.Dispose();
    }

    private void Emit(Func<QuanshengFirmwareModel, byte[]> emit)
    {
        var host = Host;
        if (host is null)
        {
            return;
        }

        _ = host.SendAsync(emit, _stop.Token).ContinueWith(
            static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    private sealed class Link(IByteTransport pcEnd, IByteTransport radioEnd, QuanshengSimulatorHost host, CancellationTokenSource cancellation, Task run)
    {
        public IByteTransport PcEnd { get; } = pcEnd;

        public QuanshengSimulatorHost Host { get; } = host;

        public async Task StopAsync()
        {
            await cancellation.CancelAsync().ConfigureAwait(false);
            try
            {
                await run.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Expected when the link stops (cancelled) or its PC end was already closed.
            }

            await radioEnd.DisposeAsync().ConfigureAwait(false);
            cancellation.Dispose();
        }
    }
}
