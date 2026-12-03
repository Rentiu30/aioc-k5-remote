// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Core.Mirror;
using AiocK5Remote.Core.Radios;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Hardware.Serial;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Radios.Quansheng.Mirror;
using AiocK5Remote.Server.Configuration;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server.Radio;

/// <summary>
/// Owns the radio driver chosen by <c>AiocK5Remote:Radio:Transport</c> (serial, simulator or none), registers its transmit
/// paths with the TX guard, forces them off at start-up and connects in the background.
/// </summary>
/// <remarks>
/// The XVFO path is registered with the driver's refusing controller, which refuses every key request before any I/O.
/// </remarks>
internal sealed class RadioHost : IHostedService, IAsyncDisposable
{
    private readonly TxGuard _txGuard;
    private readonly ILogger<RadioHost> _logger;
    private readonly QuanshengMirrorDriver? _driver;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _gate = new();
    private Task _connect = Task.CompletedTask;
    private Task? _stop;
    private bool _pathsRegistered;
    private bool _disposed;

    /// <summary>Create the host and its driver (not yet connected).</summary>
    /// <param name="options">Server settings.</param>
    /// <param name="txGuard">The TX guard.</param>
    /// <param name="time">Clock for the driver and the simulator.</param>
    /// <param name="simulatorOptions">Simulator screen timing.</param>
    /// <param name="driverOptions">Mirror driver timing (connect summary, redraw recovery).</param>
    /// <param name="logger">Logger.</param>
    public RadioHost(
        IOptions<AiocK5RemoteOptions> options,
        TxGuard txGuard,
        TimeProvider time,
        SimulatedRadioOptions simulatorOptions,
        QuanshengMirrorOptions driverOptions,
        ILogger<RadioHost> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(txGuard);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(driverOptions);
        ArgumentNullException.ThrowIfNull(logger);
        _txGuard = txGuard;
        _logger = logger;
        var radio = options.Value.Radio;
        Profile = RadioProfiles.Resolve(radio.Profile);
        switch (radio.Transport)
        {
            case RadioTransport.Serial:
                _driver = new QuanshengMirrorDriver(
                    SerialTransportFactory.Create(new SerialTransportOptions { DevicePath = radio.SerialDevice }, time), driverOptions, time);
                break;
            case RadioTransport.Simulator:
                Simulator = new SimulatedRadio(time, simulatorOptions);
                _driver = new QuanshengMirrorDriver(Simulator.OpenAsync, driverOptions, time);
                break;
            default:
                break;
        }

        if (_driver is not null)
        {
            _driver.StateChanged += OnStateChanged;
            _driver.LinkReported += OnLinkReported;
        }
    }

    /// <summary>Format the UI element counts of a link report, for example <c>StatusBar 3, SMeter 10</c>.</summary>
    /// <param name="report">The report.</param>
    /// <returns>The counts in element type order, or <c>none</c>.</returns>
    internal static string FormatElements(QuanshengLinkReport report)
    {
        var counts = report.Elements.Where(e => e.Value > 0).OrderBy(e => e.Key).Select(e => $"{e.Key} {e.Value}").ToList();
        return counts.Count == 0 ? "none" : string.Join(", ", counts);
    }

    /// <summary>Gets the radio driver, or <see langword="null"/> for <c>Radio:Transport=none</c>.</summary>
    public IRadioDriver? Driver => _driver;

    /// <summary>Gets the display mirror, or <see langword="null"/> without a radio.</summary>
    public IDisplayMirror? Mirror => _driver;

    /// <summary>Gets the keypad, or <see langword="null"/> without a radio.</summary>
    public IKeypad? Keypad => _driver;

    /// <summary>Gets the one-click functions, or <see langword="null"/> without a radio.</summary>
    public IRadioFunctions? Functions => _driver;

    /// <summary>Gets the TX frequency source, or <see langword="null"/> without a radio.</summary>
    public ITxFrequencySource? FrequencySource => _driver;

    /// <summary>Gets the Quansheng mirror driver, or <see langword="null"/> for <c>Radio:Transport=none</c>.</summary>
    internal QuanshengMirrorDriver? QuanshengDriver => _driver;

    /// <summary>Gets the driver's EEPROM engine (radio memory sessions), or <see langword="null"/> without a radio.</summary>
    internal QuanshengEepromEngine? Memory => _driver?.Eeprom;

    /// <summary>Gets the configured radio profile.</summary>
    public RadioProfile Profile { get; }

    /// <summary>Gets the simulated radio for <c>Radio:Transport=simulator</c> (tests reach its model through it).</summary>
    internal SimulatedRadio? Simulator { get; }

    /// <summary>Register the transmit paths, force them off, then start connecting without waiting for the radio.</summary>
    /// <param name="cancellationToken">Not used: start-up never waits for the radio.</param>
    /// <returns>A task that completes when every path was forced off.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_driver is not null && !_pathsRegistered)
        {
            foreach (var path in _driver.Capabilities.TxPaths)
            {
                _txGuard.RegisterTxPath(path, _driver.GetPttController(path.Id));
            }

            _pathsRegistered = true;
        }

        await _txGuard.OnServerStartingAsync().ConfigureAwait(false);
        if (_driver is null)
        {
            _logger.LogWarning("No radio is configured (AiocK5Remote:Radio:Transport=none).");
            return;
        }

        _connect = ConnectAsync(_driver, _stopping.Token);
    }

    /// <summary>
    /// Force every transmit path off, then disconnect (which releases any held key). Concurrent and repeated calls
    /// share one stop: the host may be stopped by its own run loop and by its owner at the same time.
    /// </summary>
    /// <param name="cancellationToken">Not used: the release write is bounded by the driver's write time-out.</param>
    /// <returns>A task that completes when the driver has stopped.</returns>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _stop ??= StopCoreAsync();
        }
    }

    /// <summary>Stop (if not done yet), then dispose the driver and the simulator.</summary>
    /// <returns>A task that completes when both have stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        if (_driver is not null)
        {
            _driver.StateChanged -= OnStateChanged;
            _driver.LinkReported -= OnLinkReported;
            await _driver.DisposeAsync().ConfigureAwait(false);
        }

        if (Simulator is not null)
        {
            await Simulator.DisposeAsync().ConfigureAwait(false);
        }

        _stopping.Dispose();
    }

    private async Task StopCoreAsync()
    {
        await _txGuard.OnServerStoppingAsync().ConfigureAwait(false);
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _connect.ConfigureAwait(false);
        if (_driver is not null)
        {
            await _driver.DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task ConnectAsync(QuanshengMirrorDriver driver, CancellationToken cancellationToken)
    {
        // Leave the start-up path at once: the radio may never answer.
        await Task.Yield();
        try
        {
            await driver.ConnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The server stops before the radio answered.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Starting the radio connection failed.");
        }
    }

    private void OnStateChanged(object? sender, RadioConnectionState state)
    {
        var error = _driver?.LastError;
        if (state == RadioConnectionState.Faulted && error is not null)
        {
            _logger.LogWarning("Radio connection: {State} ({Error}).", state, error.Message);
        }
        else
        {
            _logger.LogInformation("Radio connection: {State}.", state);
        }
    }

    private void OnLinkReported(object? sender, QuanshengLinkReport report)
    {
        switch (report.Kind)
        {
            case QuanshengLinkReportKind.ConnectSummary:
                _logger.LogInformation(
                    "Radio link {Link}: first {Seconds:0.0} s after Hello: {Bytes} bytes, {Frames} frames, version reply {Version}, "
                    + "{Count} UI elements ({Elements}), {Discarded} bytes discarded, display content {Content}, frequency {Frequency}.",
                    report.LinkId,
                    report.SinceHello.TotalSeconds,
                    report.BytesReceived,
                    report.Frames,
                    report.VersionSeen ? "yes" : "no",
                    report.ElementCount,
                    FormatElements(report),
                    report.DiscardedBytes,
                    report.ContentSeen ? "yes" : "no",
                    report.FrequencyHz is long hz ? $"{hz} Hz" : "unknown");
                break;
            case QuanshengLinkReportKind.RedrawRetry when report.SkippedReason is null:
                _logger.LogWarning(
                    "Radio link {Link}: no display content {Seconds:0.0} s after Hello ({Count} UI elements: {Elements}); sent EXIT click {Attempt}/{Max} to force a redraw.",
                    report.LinkId,
                    report.SinceHello.TotalSeconds,
                    report.ElementCount,
                    FormatElements(report),
                    report.Attempt,
                    report.MaxAttempts);
                break;
            case QuanshengLinkReportKind.RedrawRetry:
                _logger.LogWarning(
                    "Radio link {Link}: no display content {Seconds:0.0} s after Hello; redraw attempt {Attempt}/{Max} skipped: {Reason}.",
                    report.LinkId,
                    report.SinceHello.TotalSeconds,
                    report.Attempt,
                    report.MaxAttempts,
                    report.SkippedReason);
                break;
            case QuanshengLinkReportKind.RedrawGaveUp:
                _logger.LogWarning(
                    "Radio link {Link}: still no display content {Seconds:0.0} s after Hello ({Count} UI elements: {Elements}) after {Attempt} redraw attempt(s); "
                    + "the frequency is unknown and PTT is refused until the radio redraws. Press a key on the radio (for example EXIT).",
                    report.LinkId,
                    report.SinceHello.TotalSeconds,
                    report.ElementCount,
                    FormatElements(report),
                    report.Attempt);
                break;
            default:
                break;
        }
    }
}
