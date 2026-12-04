// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Core.Mirror;
using AiocK5Remote.Core.Ptt;
using AiocK5Remote.Core.Radios;
using AiocK5Remote.Core.Transport;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Radios.Quansheng.Protocol;
using AiocK5Remote.Radios.Quansheng.Protocol.Replies;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>
/// Mirror-mode driver for a UV-K5 running the QuanshengDock firmware: mirrors the radio's display and drives its
/// keypad over the dock protocol, and reconnects by itself when the link is lost.
/// </summary>
/// <remarks>
/// <para>
/// Connect sequence on every new transport: KeyPress EXIT, <see cref="QuanshengMirrorOptions.RedrawKeyGap"/>,
/// KeyRelease (forces a full redraw), then the dock Hello (version check; it also enables the UI stream). The
/// state becomes <see cref="RadioConnectionState.Connected"/> on the version reply or on the first UI element.
/// </para>
/// <para>
/// A silence watchdog re-sends the dock Hello when the UI stream stops (for example because another tool sent
/// its own Hello). When the link is lost the state becomes <see cref="RadioConnectionState.Faulted"/>, the
/// display is cleared, and the transport is reopened with a doubling back-off.
/// </para>
/// <para>
/// <see cref="QuanshengMirrorOptions.ConnectReportDelay"/> after the connect sequence's Hello the driver raises one
/// <see cref="LinkReported"/> summary of what the radio sent. When the link is connected and the UI stream active
/// but no display content arrived (the radio may have swallowed the redraw, for example when its first key press only
/// woke the backlight), the driver makes up to <see cref="QuanshengMirrorOptions.MaxRedrawRecoveryAttempts"/> redraw
/// recovery attempts, <see cref="QuanshengMirrorOptions.RedrawRecoveryDelay"/> apart. An attempt is one EXIT click
/// (the firmware releases a click by itself). It is decided inside the writer lock and skipped (but counted) while
/// the mirror PTT is keyed or a key request is in flight, a keypad key is held, or a function macro runs. The
/// recovery never sends PTT, Hello or any other key.
/// </para>
/// <para>
/// The driver only ever sends KeyPress, KeyRelease, Hello, (through the TX guard) the mirror PTT key and, only from a
/// session of its <see cref="Eeprom"/> engine, EEPROM read and write frames (0x051B, 0x051D) one at a time. EEPROM
/// replies (0x051C, 0x051E) complete the session's single pending request; a lost link fails it. It never sends
/// XVFO, spectrum, register or GPIO commands. Exceptions thrown by event handlers are ignored.
/// </para>
/// </remarks>
public sealed partial class QuanshengMirrorDriver : IRadioDriver, IDisplayMirror, IKeypad, ITxFrequencySource, IRadioFunctions
{
    /// <summary>The driver identifier.</summary>
    public const string Id = "quansheng.uvk5-dock";

    /// <summary>The warning set when UI elements arrive but the radio does not answer the dock Hello.</summary>
    public const string NoVersionReplyWarning = "No version reply from the radio.";

    private readonly Func<CancellationToken, ValueTask<IByteTransport>> _transportFactory;
    private readonly QuanshengMirrorOptions _options;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly SemaphoreSlim _macroLock = new(1, 1);
    private readonly QuanshengLcdModel _lcd = new();
    private readonly QuanshengMirrorPttController _mirrorPtt;
    private readonly RefusingPttController _xvfoPtt = new();
    private readonly QuanshengEepromEngine _eeprom;

    // Guarded by _gate.
    private RadioConnectionState _connection = RadioConnectionState.Disconnected;
    private FirmwareInfo? _firmware;
    private QuanshengVersionInfo? _versionInfo;
    private EepromReplySlot? _eepromSlot;
    private int _unmatchedEepromReplies;
    private string? _warning;
    private bool _uiActive;
    private long _sequence;
    private MirrorState _state;
    private MirrorLink? _link;
    private long _linkCounter;
    private DateTimeOffset _lastUiAt;
    private DateTimeOffset _lastHelloAt;
    private Task? _supervisor;
    private CancellationTokenSource? _stop;
    private ITimer? _watchdog;
    // One-shot: closes a full redraw once the UI stream has been quiet for FrameQuietTime.
    private ITimer? _frameTimer;
    private TaskCompletionSource? _connected;
    private Exception? _lastError;
    private bool _keyHeld;
    private bool _disposed;
    private long _pttPressMark;
    private bool _pttPressed;

    /// <summary>Create a driver.</summary>
    /// <param name="transportFactory">
    /// Opens a new transport to the radio; called again after every link loss (for example
    /// <c>SerialTransportFactory.Create</c>).
    /// </param>
    /// <param name="options">Timing settings; <see langword="null"/> for the defaults.</param>
    /// <param name="time">Clock for every delay and timer; <see langword="null"/> for <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="transportFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A setting in <paramref name="options"/> is out of range.</exception>
    public QuanshengMirrorDriver(
        Func<CancellationToken, ValueTask<IByteTransport>> transportFactory,
        QuanshengMirrorOptions? options = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(transportFactory);
        _transportFactory = transportFactory;
        _options = options ?? new QuanshengMirrorOptions();
        _options.Validate();
        _time = time ?? TimeProvider.System;
        _mirrorPtt = new QuanshengMirrorPttController(this);
        _eeprom = new QuanshengEepromEngine(this);
        _state = new MirrorState(0, RadioConnectionState.Disconnected, null, null, false, DisplaySnapshot.Empty, null, null);
    }

    /// <summary>Occurs when <see cref="State"/> changes; the argument is the new state.</summary>
    public event EventHandler<RadioConnectionState>? StateChanged;

    /// <summary>Occurs when <see cref="CurrentState"/> is replaced (also exposed as <see cref="IDisplayMirror.StateChanged"/>).</summary>
    public event EventHandler? MirrorStateChanged;

    /// <summary>
    /// Occurs with a diagnostic report about the current link: the connect summary, a redraw recovery attempt, or the
    /// end of the recovery. Raised from the watchdog or the recovery task, never under a lock.
    /// </summary>
    public event EventHandler<QuanshengLinkReport>? LinkReported;

    event EventHandler? IDisplayMirror.StateChanged
    {
        add => MirrorStateChanged += value;
        remove => MirrorStateChanged -= value;
    }

    /// <inheritdoc />
    public string DriverId => Id;

    /// <inheritdoc />
    public RadioCapabilities Capabilities => QuanshengCapabilities.Uvk5DockMirror;

    /// <inheritdoc />
    public RadioConnectionState State
    {
        get
        {
            lock (_gate)
            {
                return _connection;
            }
        }
    }

    /// <inheritdoc />
    public MirrorState CurrentState
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>Gets the most recent link error (open failure, read or write failure), or <see langword="null"/>.</summary>
    public Exception? LastError
    {
        get
        {
            lock (_gate)
            {
                return _lastError;
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> KeyIds => QuanshengKeyMap.KeyIds;

    /// <summary>
    /// Gets the frequency the radio would transmit on, as shown on the mirrored display (see
    /// <see cref="QuanshengLcdModel.ActiveVfo"/>), or <see langword="null"/> when the radio is not connected, the UI
    /// stream is not active, or the display does not show it.
    /// </summary>
    /// <remarks>
    /// A VFO gives its displayed frequency. A memory channel gives its displayed frequency only while the radio shows
    /// that it transmits (the display then shows the TX frequency, <c>ui/main.c:533-536</c>); before TX the displayed
    /// value is the RX frequency, so the value is <see langword="null"/>.
    /// </remarks>
    public long? TxFrequencyHz
    {
        get
        {
            lock (_gate)
            {
                if (_connection != RadioConnectionState.Connected || !_uiActive || _lcd.ActiveVfo is not { } vfo)
                {
                    return null;
                }

                return vfo.IsMemoryChannel ? (vfo.Transmitting ? vfo.FrequencyHz : null) : vfo.FrequencyHz;
            }
        }
    }

    /// <summary>
    /// Gets the structured readout of the main VFO (see <see cref="QuanshengLcdModel.ActiveVfo"/>), or
    /// <see langword="null"/> when the radio is not connected, the UI stream is not active, or there is no main VFO.
    /// </summary>
    public QuanshengVfoReadout? ActiveVfo
    {
        get
        {
            lock (_gate)
            {
                return _connection == RadioConnectionState.Connected && _uiActive ? _lcd.ActiveVfo : null;
            }
        }
    }

    /// <summary>
    /// Gets the structured readout of the whole display (see <see cref="QuanshengLcdModel.Screen"/>): the screen kind,
    /// both VFO slots and the status-bar flags; <see langword="null"/> when the radio is not connected or the UI stream is
    /// not active.
    /// </summary>
    public QuanshengMainScreen? MainScreen
    {
        get
        {
            lock (_gate)
            {
                return _connection == RadioConnectionState.Connected && _uiActive ? _lcd.Screen : null;
            }
        }
    }

    /// <summary>
    /// Gets the display readout to show to a viewer (see <see cref="QuanshengLcdModel.FrameScreen"/>): like
    /// <see cref="MainScreen"/>, but a redraw in progress is not shown until it is complete, so the page never sees one
    /// slot missing or the main screen briefly turning into another screen (for example on every scan step).
    /// <see langword="null"/> when the radio is not connected or the UI stream is not active.
    /// </summary>
    public QuanshengMainScreen? DisplayedScreen
    {
        get
        {
            lock (_gate)
            {
                return _connection == RadioConnectionState.Connected && _uiActive ? _lcd.FrameScreen : null;
            }
        }
    }

    /// <summary>
    /// Gets what the display showed since the last PTT key frame (see <see cref="QuanshengLcdModel.TxIndicationSince"/>),
    /// or <see langword="null"/> when the radio is not connected or no PTT key was sent on this driver.
    /// </summary>
    public QuanshengTxIndication? TxIndicationSinceLastPress
    {
        get
        {
            lock (_gate)
            {
                return _connection == RadioConnectionState.Connected && _pttPressed
                    ? _lcd.TxIndicationSince(_pttPressMark)
                    : null;
            }
        }
    }

    /// <summary>
    /// Gets the text label on the active VFO's row of the mirrored display (see
    /// <see cref="QuanshengLcdModel.ActiveLabel"/>, for example a memory channel name), or <see langword="null"/> when
    /// the radio is not connected, the UI stream is not active, or the row shows no label.
    /// </summary>
    public string? ActiveDisplayLabel
    {
        get
        {
            lock (_gate)
            {
                return _connection == RadioConnectionState.Connected && _uiActive ? _lcd.ActiveLabel : null;
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<RadioFunction> Functions => QuanshengFunctionMacros.Functions;

    /// <summary>Gets the EEPROM engine: exclusive memory sessions that never overlap with the mirror PTT.</summary>
    public QuanshengEepromEngine Eeprom => _eeprom;

    /// <summary>
    /// Gets the last version reply received on the current link, or <see langword="null"/> when none arrived yet (it is
    /// cleared when the link goes down).
    /// </summary>
    public QuanshengVersionInfo? VersionInfo
    {
        get
        {
            lock (_gate)
            {
                return _versionInfo;
            }
        }
    }

    /// <summary>Gets the lock that guards the driver state; the EEPROM engine and the mirror PTT synchronise on it.</summary>
    internal Lock Gate => _gate;

    /// <summary>Gets the clock of every delay and timer.</summary>
    internal TimeProvider Time => _time;

    /// <summary>Gets the timing settings.</summary>
    internal QuanshengMirrorOptions Options => _options;

    /// <summary>Gets the mirror PTT controller.</summary>
    internal QuanshengMirrorPttController MirrorPtt => _mirrorPtt;

    /// <summary>Gets the link when the radio is connected and the link is up, otherwise <see langword="null"/>. The caller holds <see cref="Gate"/>.</summary>
    internal MirrorLink? ConnectedLinkLocked =>
        _connection == RadioConnectionState.Connected && _link is { IsLost: false } link ? link : null;

    /// <summary>
    /// Gets a value indicating whether a mirrored keypad key is held or a function macro runs. The caller holds
    /// <see cref="Gate"/>.
    /// </summary>
    internal bool KeypadActiveLocked => _keyHeld || _macroLock.CurrentCount == 0;

    /// <summary>Gets the last version reply of the current link. The caller holds <see cref="Gate"/>.</summary>
    internal QuanshengVersionInfo? VersionInfoLocked => _versionInfo;

    /// <summary>Gets the number of EEPROM replies that matched no pending request.</summary>
    internal int UnmatchedEepromReplies
    {
        get
        {
            lock (_gate)
            {
                return _unmatchedEepromReplies;
            }
        }
    }

    /// <summary>Gets a value indicating whether a transport is open and not lost.</summary>
    internal bool IsLinkUp
    {
        get
        {
            lock (_gate)
            {
                return _link is { IsLost: false };
            }
        }
    }

    /// <summary>
    /// Start the connection supervisor (once) and wait until the radio is connected. The supervisor keeps
    /// reconnecting until <see cref="DisconnectAsync"/>.
    /// </summary>
    /// <param name="cancellationToken">Cancels waiting; the supervisor keeps running.</param>
    /// <returns>A task that completes when the state first becomes <see cref="RadioConnectionState.Connected"/>.</returns>
    /// <exception cref="ObjectDisposedException">The driver was disposed.</exception>
    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        Task connected;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_supervisor is null)
            {
                _stop = new CancellationTokenSource();
                _connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var stop = _stop.Token;
                _supervisor = Task.Run(() => SuperviseAsync(stop), CancellationToken.None);
                _watchdog = _time.CreateTimer(OnWatchdog, null, _options.WatchdogPeriod, _options.WatchdogPeriod);
            }

            connected = _connected!.Task;
        }

        await connected.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Stop the supervisor and the watchdog, release any held key (KeyRelease, best effort, when the link is up),
    /// close the transport and set <see cref="RadioConnectionState.Disconnected"/>. The release is the last frame
    /// written: it goes out after the supervisor and every other writer have stopped, so a stop during the connect
    /// sequence cannot leave EXIT held.
    /// </summary>
    /// <param name="cancellationToken">Not used: the release write is bounded by <see cref="QuanshengMirrorOptions.WriteTimeout"/> and the driver always stops.</param>
    /// <returns>A task that completes when the driver has stopped.</returns>
    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        Task? supervisor;
        CancellationTokenSource? stop;
        ITimer? watchdog;
        TaskCompletionSource? connected;
        lock (_gate)
        {
            supervisor = _supervisor;
            stop = _stop;
            watchdog = _watchdog;
            connected = _connected;
            _supervisor = null;
            _stop = null;
            _watchdog = null;
            _connected = null;
        }

        if (supervisor is null || stop is null)
        {
            return;
        }

        watchdog?.Dispose();

        // Cancel first, release last: the link tear-down writes the release once the supervisor has stopped.
        await stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await supervisor.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected when the supervisor stops.
        }

        stop.Dispose();
        connected?.TrySetCanceled(CancellationToken.None);
        Update(() => SetConnectionLocked(RadioConnectionState.Disconnected));

        // No element arrives any more (the supervisor stopped): the frame timer is not needed until the next connect.
        ITimer? frameTimer;
        lock (_gate)
        {
            frameTimer = _frameTimer;
            _frameTimer = null;
        }

        frameTimer?.Dispose();
    }

    /// <inheritdoc />
    public IPttController GetPttController(string txPathId) => txPathId switch
    {
        QuanshengCapabilities.MirrorPttPathId => _mirrorPtt,
        QuanshengCapabilities.XvfoPttPathId => _xvfoPtt,
        _ => throw new ArgumentException($"The Quansheng mirror driver has no transmit path '{txPathId}'.", nameof(txPathId)),
    };

    /// <summary>Press and hold a key until <see cref="ReleaseAsync"/>.</summary>
    /// <param name="keyId">Identifier from <see cref="KeyIds"/>.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the frame is written.</returns>
    /// <exception cref="ArgumentException"><paramref name="keyId"/> is unknown (including <c>ptt</c>).</exception>
    /// <exception cref="InvalidOperationException">The radio is not connected.</exception>
    /// <exception cref="QuanshengEepromException">An EEPROM session runs (<see cref="QuanshengEepromRefusal.Busy"/>); nothing was sent.</exception>
    public Task HoldAsync(string keyId, CancellationToken cancellationToken)
    {
        var key = ResolveKey(keyId);
        EnsureConnected();
        return SendAsync(
            () =>
            {
                var frame = QuanshengCommands.KeyPress(key);

                // Recorded before the write (a half-written press may hold the key): the redraw recovery stays away.
                // Checked together with the session start, so a press and a session never overlap.
                lock (_gate)
                {
                    ThrowIfMemoryBusyLocked();
                    _keyHeld = true;
                }

                return frame;
            },
            cancellationToken);
    }

    /// <summary>Click a key (press without hold).</summary>
    /// <param name="keyId">Identifier from <see cref="KeyIds"/>.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the frame is written.</returns>
    /// <exception cref="ArgumentException"><paramref name="keyId"/> is unknown (including <c>ptt</c>).</exception>
    /// <exception cref="InvalidOperationException">The radio is not connected.</exception>
    /// <exception cref="QuanshengEepromException">An EEPROM session runs (<see cref="QuanshengEepromRefusal.Busy"/>); nothing was sent.</exception>
    public Task ClickAsync(string keyId, CancellationToken cancellationToken)
    {
        var key = ResolveKey(keyId);
        EnsureConnected();
        return SendAsync(
            () =>
            {
                lock (_gate)
                {
                    ThrowIfMemoryBusyLocked();
                }

                return QuanshengCommands.KeyPress(key, click: true);
            },
            cancellationToken);
    }

    /// <summary>Release the held key.</summary>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>A task that completes when the frame is written.</returns>
    /// <exception cref="InvalidOperationException">The radio is not connected.</exception>
    public Task ReleaseAsync(CancellationToken cancellationToken)
    {
        EnsureConnected();
        return ReleaseHeldKeyAsync(cancellationToken);
    }

    /// <summary>
    /// Run a function macro (<see cref="QuanshengFunctionMacros"/>): every key is held for
    /// <see cref="QuanshengMirrorOptions.KeyPressDuration"/> (or <see cref="QuanshengMirrorOptions.LongPressDuration"/>)
    /// and released, with <see cref="QuanshengMirrorOptions.FunctionKeyGap"/> between two keys. Macros run one at a
    /// time. If anything fails after a key press was written, a release is still attempted.
    /// </summary>
    /// <param name="id">A function identifier from <see cref="Functions"/>.</param>
    /// <param name="cancellationToken">Cancels the macro; a held key is released first.</param>
    /// <returns>A task that completes when the last release has been written.</returns>
    /// <exception cref="ArgumentException"><paramref name="id"/> is not a known function.</exception>
    /// <exception cref="InvalidOperationException">The radio is not connected.</exception>
    /// <exception cref="QuanshengEepromException">An EEPROM session runs (<see cref="QuanshengEepromRefusal.Busy"/>); the press was not sent.</exception>
    public async Task ExecuteFunctionAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (!QuanshengFunctionMacros.TryGet(id, out var macro))
        {
            throw new ArgumentException($"Unknown function '{id}'.", nameof(id));
        }

        EnsureConnected();
        await _macroLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        RaiseControlRunningChanged();
        try
        {
            for (int i = 0; i < macro.Steps.Count; i++)
            {
                if (i > 0)
                {
                    await Task.Delay(_options.FunctionKeyGap, _time, cancellationToken).ConfigureAwait(false);
                }

                var step = macro.Steps[i];
                try
                {
                    await SendAsync(
                        () =>
                        {
                            lock (_gate)
                            {
                                ThrowIfMemoryBusyLocked();
                            }

                            return QuanshengCommands.KeyPress(step.Key);
                        },
                        cancellationToken).ConfigureAwait(false);
                    var hold = step.LongPress ? _options.LongPressDuration : _options.KeyPressDuration;
                    await Task.Delay(hold, _time, cancellationToken).ConfigureAwait(false);
                }
                catch (QuanshengEepromException)
                {
                    // Refused in the encoder: this press was never written (an earlier one was released already).
                    throw;
                }
                catch (Exception)
                {
                    // The press may have reached the radio (even a failed write can be half-written): release it.
                    await TryReleaseAsync().ConfigureAwait(false);
                    throw;
                }

                await SendAsync(QuanshengCommands.KeyRelease, CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            _macroLock.Release();
            RaiseControlRunningChanged();
        }
    }

    /// <summary>Disconnect (releasing any held key) and release resources.</summary>
    /// <returns>A task that completes when the driver has stopped.</returns>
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

        await DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        _eeprom.StopTimer();
    }

    /// <summary>
    /// Register the single pending EEPROM request before its frame is written, so a fast reply cannot be missed.
    /// </summary>
    /// <param name="kind">The reply kind expected.</param>
    /// <param name="offset">EEPROM offset of the request.</param>
    /// <param name="size">Bytes requested (reads) or sent (writes).</param>
    /// <returns>The slot the reader completes with the matching reply.</returns>
    /// <exception cref="InvalidOperationException">Another EEPROM request is pending.</exception>
    internal EepromReplySlot ExpectEepromReply(EepromReplyKind kind, ushort offset, byte size)
    {
        lock (_gate)
        {
            if (_eepromSlot is not null)
            {
                throw new InvalidOperationException("Another EEPROM request is pending.");
            }

            _eepromSlot = new EepromReplySlot(kind, offset, size);
            return _eepromSlot;
        }
    }

    /// <summary>
    /// Mark the display element count just before a PTT key frame is written, so
    /// <see cref="TxIndicationSinceLastPress"/> reports only what the radio showed in answer to it.
    /// </summary>
    internal void MarkPttPress()
    {
        lock (_gate)
        {
            _pttPressMark = _lcd.ElementCount;
            _pttPressed = true;
        }
    }

    /// <summary>Remove a pending EEPROM request (answered, timed out or failed).</summary>
    /// <param name="slot">The slot returned by <see cref="ExpectEepromReply"/>.</param>
    internal void ClearEepromReply(EepromReplySlot slot)
    {
        lock (_gate)
        {
            if (_eepromSlot == slot)
            {
                _eepromSlot = null;
            }
        }
    }

    /// <summary>Write one frame on the current link. The frame is encoded inside the writer lock.</summary>
    /// <param name="encode">Builds the frame immediately before the write; it may throw to abort the write.</param>
    /// <param name="cancellationToken">Cancels waiting for the lock or the write.</param>
    /// <returns>A task that completes when the frame is written.</returns>
    /// <exception cref="InvalidOperationException">No link is up.</exception>
    internal Task SendAsync(Func<QuanshengOutboundFrame> encode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(encode);
        return SendAsync(_ => encode(), cancellationToken);
    }

    /// <summary>Write one frame on the current link, telling the encoder which link it is written to.</summary>
    /// <param name="encode">Builds the frame inside the writer lock, immediately before the write.</param>
    /// <param name="cancellationToken">Cancels waiting for the lock or the write.</param>
    /// <returns>The link the frame was written to.</returns>
    /// <exception cref="InvalidOperationException">No link is up.</exception>
    /// <exception cref="TimeoutException">The write missed <see cref="QuanshengMirrorOptions.WriteTimeout"/>; the link is lost.</exception>
    internal async Task<MirrorLink> SendAsync(Func<MirrorLink, QuanshengOutboundFrame> encode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(encode);
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            MirrorLink link;
            lock (_gate)
            {
                link = _link is { IsLost: false } up ? up : throw new InvalidOperationException("The radio link is not up.");
            }

            var frame = encode(link);
            bool isHello = frame.Id == QuanshengCommandId.Hello;
            using var deadline = new CancellationTokenSource(_options.WriteTimeout, _time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token, link.Token);
            try
            {
                await link.Transport.WriteAsync(frame.Bytes, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex) when (deadline.IsCancellationRequested)
            {
                var timeout = new TimeoutException("The write to the radio missed its deadline.", ex);
                LoseLink(link, timeout);
                throw timeout;
            }
            catch (Exception ex)
            {
                LoseLink(link, ex);
                throw;
            }

            if (isHello)
            {
                lock (_gate)
                {
                    _lastHelloAt = _time.GetUtcNow();
                }
            }

            return link;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static QuanshengKey ResolveKey(string keyId)
    {
        ArgumentNullException.ThrowIfNull(keyId);
        if (!QuanshengKeyMap.TryParse(keyId, out var key))
        {
            throw new ArgumentException($"Unknown key '{keyId}'.", nameof(keyId));
        }

        return key;
    }

    private static async ValueTask DisposeQuietlyAsync(IByteTransport transport)
    {
        try
        {
            await transport.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The link is gone either way.
        }
    }

    private async Task TryReleaseAsync()
    {
        try
        {
            await SendAsync(QuanshengCommands.KeyRelease, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Best effort: a lost link is released by the next connect sequence.
            RecordError(ex);
        }
    }

    private void EnsureConnected()
    {
        lock (_gate)
        {
            if (_connection != RadioConnectionState.Connected || _link is not { IsLost: false })
            {
                throw new InvalidOperationException("The radio is not connected.");
            }
        }
    }

    private async Task SuperviseAsync(CancellationToken stop)
    {
        var delay = _options.ReconnectInitialDelay;
        while (!stop.IsCancellationRequested)
        {
            bool reachedConnected = await RunLinkAsync(stop).ConfigureAwait(false);
            if (stop.IsCancellationRequested)
            {
                break;
            }

            Update(() => SetConnectionLocked(RadioConnectionState.Faulted));
            if (reachedConnected)
            {
                delay = _options.ReconnectInitialDelay;
            }

            try
            {
                await Task.Delay(delay, _time, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, _options.ReconnectMaxDelay.Ticks));
        }
    }

    private async Task<bool> RunLinkAsync(CancellationToken stop)
    {
        MirrorLink? link = null;
        Task? reader = null;
        try
        {
            Update(() =>
            {
                bool changed = SetConnectionLocked(RadioConnectionState.Connecting);
                changed |= _firmware is not null || _warning is not null;
                _firmware = null;
                _warning = null;
                _versionInfo = null;
                return changed;
            });

            var transport = await _transportFactory(stop).ConfigureAwait(false);
            lock (_gate)
            {
                var now = _time.GetUtcNow();
                link = new MirrorLink(++_linkCounter, transport, stop);
                _link = link;
                _lastUiAt = now;
                _lastHelloAt = now;
            }

            reader = ReadLoopAsync(link);
            await SendAsync(() => QuanshengCommands.KeyPress(QuanshengKey.Exit), stop).ConfigureAwait(false);
            await Task.Delay(_options.RedrawKeyGap, _time, link.Token).ConfigureAwait(false);
            await SendAsync(QuanshengCommands.KeyRelease, stop).ConfigureAwait(false);
            await SendAsync(_ => QuanshengCommands.Hello(), stop).ConfigureAwait(false);
            lock (_gate)
            {
                link.HelloSentAt = _time.GetUtcNow();
            }

            await reader.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested || link is { IsLost: true })
        {
            // Stopping, or the link failed while the connect sequence waited.
        }
        catch (Exception ex)
        {
            if (link is null)
            {
                RecordError(ex);
            }
            else
            {
                LoseLink(link, ex);
            }
        }
        finally
        {
            if (link is not null)
            {
                await TearDownAsync(link, reader).ConfigureAwait(false);
            }
        }

        if (link is null)
        {
            return false;
        }

        lock (_gate)
        {
            return link.ReachedConnected;
        }
    }

    private async Task TearDownAsync(MirrorLink link, Task? reader)
    {
        link.Cancel();
        if (reader is not null)
        {
            await reader.ConfigureAwait(false);
        }

        Update(() =>
        {
            if (_link == link)
            {
                _link = null;
            }

            _uiActive = false;
            _keyHeld = false;
            _versionInfo = null;
            _lcd.Reset();
            return true;
        });
        FaultEepromReply("The radio link was closed during the memory session.");

        // Wait for a write still using this link to finish before its token source is disposed.
        await _writeLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (!link.IsLost)
            {
                // Clean stop: the last frame on the link is a release, written after the connect sequence and every
                // other writer have finished, so no key (EXIT of an interrupted connect sequence, or PTT) stays held.
                await WriteFinalReleaseAsync(link).ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }

        await DisposeQuietlyAsync(link.Transport).ConfigureAwait(false);
        link.Dispose();
    }

    /// <summary>Write KeyRelease on a link whose token is already cancelled. The caller holds the writer lock.</summary>
    private async Task WriteFinalReleaseAsync(MirrorLink link)
    {
        try
        {
            using var deadline = new CancellationTokenSource(_options.WriteTimeout, _time);
            await link.Transport.WriteAsync(QuanshengCommands.KeyRelease().Bytes, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Best effort: the transport is closed next either way.
            RecordError(ex);
        }
    }

    private async Task ReadLoopAsync(MirrorLink link)
    {
        var parser = new QuanshengStreamParser();
        var buffer = new byte[512];
        while (true)
        {
            int read;
            try
            {
                read = await link.Transport.ReadAsync(buffer, link.Token).ConfigureAwait(false);
            }
            catch (Exception) when (link.Token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                LoseLink(link, ex);
                return;
            }

            if (read == 0)
            {
                if (!link.Token.IsCancellationRequested)
                {
                    LoseLink(link, new IOException("The radio link was closed."));
                }

                return;
            }

            lock (_gate)
            {
                link.BytesReceived += read;
            }

            foreach (var inbound in parser.Feed(buffer.AsSpan(0, read)))
            {
                Handle(link, inbound);
            }
        }
    }

    /// <summary>The UI stream went quiet: the redraw in progress is complete, publish it.</summary>
    private void OnFrameQuiet()
    {
        Update(() =>
        {
            if (!_lcd.FrameOpen)
            {
                return false;
            }

            // An element that raced with the timer re-armed it: wait for the rest of the quiet time.
            var remaining = _options.FrameQuietTime - (_time.GetUtcNow() - _lastUiAt);
            if (remaining > TimeSpan.Zero)
            {
                _frameTimer?.Change(remaining, Timeout.InfiniteTimeSpan);
                return false;
            }

            _lcd.CloseFrame();
            return true;
        });
    }

    private void Handle(MirrorLink link, QuanshengInbound inbound)
    {
        switch (inbound)
        {
            case InboundUiElement ui:
                Update(() =>
                {
                    if (_link != link)
                    {
                        return false;
                    }

                    _lastUiAt = _time.GetUtcNow();
                    link.UiSeen = true;
                    var type = ui.Element.Type;
                    link.ElementCounts[type] = link.ElementCounts.GetValueOrDefault(type) + 1;
                    bool changed = _lcd.Apply(ui.Element);
                    if (_lcd.FrameOpen)
                    {
                        // Re-armed by every element: it fires once the redraw has stopped.
                        _frameTimer ??= _time.CreateTimer(_ => OnFrameQuiet(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                        _frameTimer.Change(_options.FrameQuietTime, Timeout.InfiniteTimeSpan);
                    }

                    if (!link.ContentSeen && IsDisplayContent(type))
                    {
                        // Published as MirrorState.DisplayReady.
                        link.ContentSeen = true;
                        changed = true;
                    }

                    if (!_uiActive)
                    {
                        _uiActive = true;
                        changed = true;
                    }

                    return MarkConnectedLocked(link) | changed;
                });
                break;
            case InboundFrame frame when QuanshengVersionInfo.TryParse(frame, out var version):
                Update(() =>
                {
                    if (_link != link)
                    {
                        return false;
                    }

                    link.FramesReceived++;
                    link.VersionSeen = true;
                    var firmware = new FirmwareInfo(version.Version, version.IsSupportedFirmware);
                    string? warning = firmware.Supported
                        ? null
                        : $"Firmware '{version.Version}' is not QuanshengDock {QuanshengProtocol.SupportedFirmwareSuffix}; the mirror may not work.";
                    bool changed = firmware != _firmware || !string.Equals(warning, _warning, StringComparison.Ordinal);
                    _firmware = firmware;
                    _warning = warning;
                    _versionInfo = version;
                    return MarkConnectedLocked(link) | changed;
                });
                break;
            case InboundFrame frame when EepromDataReply.TryParse(frame, out var data):
                OnEepromReply(link, data);
                break;
            case InboundFrame frame when EepromWriteReply.TryParse(frame, out var written):
                OnEepromReply(link, written);
                break;
            case InboundFrame:
                // Other replies do not affect the mirror; they are only counted for the connect summary.
                lock (_gate)
                {
                    link.FramesReceived++;
                }

                break;
            case DiscardedBytes discarded:
                lock (_gate)
                {
                    link.DiscardedBytes += discarded.Count;
                }

                break;
            default:
                break;
        }
    }

    /// <summary>Gets a value indicating whether an element type is display content (not status bar, S-meter, small text or clear lines alone).</summary>
    private static bool IsDisplayContent(QuanshengUiElementType type) =>
        type is QuanshengUiElementType.Frequency or QuanshengUiElementType.VfoMarker
            or QuanshengUiElementType.BigText or QuanshengUiElementType.SmallBoldText;

    private void OnWatchdog(object? state)
    {
        bool sendHello = false;
        MirrorLink? recover = null;
        var reports = new List<QuanshengLinkReport>();
        Update(() =>
        {
            var link = _link;
            if (link is not { IsLost: false } || _connection is not (RadioConnectionState.Connected or RadioConnectionState.Connecting))
            {
                return false;
            }

            var now = _time.GetUtcNow();
            bool changed = false;
            if (link.HelloSentAt is DateTimeOffset sentAt)
            {
                if (!link.SummaryReported && now - sentAt >= _options.ConnectReportDelay)
                {
                    link.SummaryReported = true;
                    reports.Add(ReportLocked(link, QuanshengLinkReportKind.ConnectSummary, now, null));
                }

                if (_connection == RadioConnectionState.Connected && _uiActive && !link.ContentSeen
                    && now - (link.LastRedrawAt ?? sentAt) >= _options.RedrawRecoveryDelay)
                {
                    if (link.RedrawAttempts < _options.MaxRedrawRecoveryAttempts)
                    {
                        // Counted now, so the next tick cannot start a second attempt while this one waits for the writer.
                        link.RedrawAttempts++;
                        link.LastRedrawAt = now;
                        recover = link;
                    }
                    else if (!link.GaveUpReported)
                    {
                        link.GaveUpReported = true;
                        reports.Add(ReportLocked(link, QuanshengLinkReportKind.RedrawGaveUp, now, null));
                    }
                }
            }

            if (!link.VersionSeen && link.UiSeen && _warning is null
                && link.HelloSentAt is DateTimeOffset helloAt && now - helloAt >= _options.VersionReplyTimeout)
            {
                _warning = NoVersionReplyWarning;
                changed = true;
            }

            if (now - _lastUiAt > _options.UiSilenceTimeout && now - _lastHelloAt >= _options.HelloRetryMinInterval)
            {
                if (_uiActive)
                {
                    _uiActive = false;
                    changed = true;
                }

                // Reserve the slot now so the next tick does not send a second Hello while this one is queued.
                _lastHelloAt = now;
                sendHello = true;
            }

            return changed;
        });

        foreach (var report in reports)
        {
            RaiseReport(report);
        }

        if (sendHello)
        {
            _ = ResendHelloAsync();
        }

        if (recover is not null)
        {
            _ = RecoverRedrawAsync(recover);
        }
    }

    /// <summary>
    /// One redraw recovery attempt: an EXIT click on <paramref name="link"/>, decided inside the writer lock. Skipped
    /// while the mirror PTT is keyed or a key request is in flight, a keypad key is held, or a macro runs.
    /// </summary>
    private async Task RecoverRedrawAsync(MirrorLink link)
    {
        string? skipped = null;
        try
        {
            await SendAsync(
                current =>
                {
                    // Every key frame also clears a held simulated key in the firmware, so never while keyed or held.
                    skipped = current != link ? "link replaced"
                        : _mirrorPtt.IsKeyed ? "transmitting"
                        : _macroLock.CurrentCount == 0 ? "function macro running"
                        : _eeprom.IsBusy ? "radio memory busy"
                        : IsKeyHeld() ? "key held"
                        : HasContent(link) ? "display content arrived"
                        : null;
                    return skipped is null
                        ? QuanshengCommands.KeyPress(QuanshengKey.Exit, click: true)
                        : throw new RedrawSkippedException();
                },
                link.Token).ConfigureAwait(false);
        }
        catch (RedrawSkippedException)
        {
            // Counted as an attempt; reported below.
        }
        catch (OperationCanceledException)
        {
            // The link or the driver stopped.
            return;
        }
        catch (Exception ex)
        {
            // A failed write already marked the link as lost; the supervisor reconnects.
            RecordError(ex);
            return;
        }

        QuanshengLinkReport report;
        lock (_gate)
        {
            report = ReportLocked(link, QuanshengLinkReportKind.RedrawRetry, _time.GetUtcNow(), skipped);
        }

        RaiseReport(report);
    }

    /// <summary>Refuse a keypad or macro press while an EEPROM session runs. The caller holds the driver lock.</summary>
    private void ThrowIfMemoryBusyLocked()
    {
        if (_eeprom.IsBusyLocked)
        {
            throw new QuanshengEepromException(
                QuanshengEepromRefusal.Busy,
                "The radio memory is being read or written; keypad and function input is refused until it has ended.");
        }
    }

    private bool IsKeyHeld()
    {
        lock (_gate)
        {
            return _keyHeld;
        }
    }

    private bool HasContent(MirrorLink link)
    {
        lock (_gate)
        {
            return link.ContentSeen;
        }
    }

    private async Task ReleaseHeldKeyAsync(CancellationToken cancellationToken)
    {
        await SendAsync(QuanshengCommands.KeyRelease, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _keyHeld = false;
        }
    }

    /// <summary>Build a report about a link. The caller holds the driver lock.</summary>
    private QuanshengLinkReport ReportLocked(MirrorLink link, QuanshengLinkReportKind kind, DateTimeOffset now, string? skipped) => new(
        link.Id,
        kind,
        link.HelloSentAt is DateTimeOffset sentAt ? now - sentAt : TimeSpan.Zero,
        link.BytesReceived,
        link.FramesReceived,
        link.VersionSeen,
        new Dictionary<QuanshengUiElementType, int>(link.ElementCounts),
        link.DiscardedBytes,
        link.ContentSeen,
        _link == link && _connection == RadioConnectionState.Connected && _uiActive ? _lcd.ActiveFrequencyHz : null,
        link.RedrawAttempts,
        _options.MaxRedrawRecoveryAttempts,
        skipped);

    private void RaiseReport(QuanshengLinkReport report) => Raise(() => LinkReported?.Invoke(this, report));

    private async Task ResendHelloAsync()
    {
        try
        {
            await SendAsync(_ => QuanshengCommands.Hello(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // A failed write already marked the link as lost; the supervisor reconnects.
            RecordError(ex);
        }
    }

    private void LoseLink(MirrorLink link, Exception error)
    {
        if (link.MarkLost())
        {
            RecordError(error);
        }

        FaultEepromReply("The radio link was lost during the memory session.", error);
    }

    /// <summary>Complete the pending EEPROM request when the reply matches it; otherwise only count the reply.</summary>
    private void OnEepromReply(MirrorLink link, object reply)
    {
        lock (_gate)
        {
            if (_link != link)
            {
                return;
            }

            link.FramesReceived++;
            if (_eepromSlot is { } slot && slot.Matches(reply))
            {
                // The slot's continuations run asynchronously, never under this lock.
                _eepromSlot = null;
                slot.Complete(reply);
            }
            else
            {
                _unmatchedEepromReplies++;
            }
        }
    }

    /// <summary>Fail the pending EEPROM request, if any, with <see cref="QuanshengEepromRefusal.LinkLost"/>.</summary>
    private void FaultEepromReply(string message, Exception? cause = null)
    {
        EepromReplySlot? slot;
        lock (_gate)
        {
            slot = _eepromSlot;
            _eepromSlot = null;
        }

        slot?.Fault(new QuanshengEepromException(QuanshengEepromRefusal.LinkLost, message, cause));
    }

    private void RecordError(Exception error)
    {
        lock (_gate)
        {
            _lastError = error;
        }
    }

    private bool MarkConnectedLocked(MirrorLink link)
    {
        link.ReachedConnected = true;
        return SetConnectionLocked(RadioConnectionState.Connected);
    }

    private bool SetConnectionLocked(RadioConnectionState state)
    {
        if (_connection == state)
        {
            return false;
        }

        _connection = state;
        return true;
    }

    /// <summary>Run a mutation under the lock; when it reports a change, publish a new state and raise the events.</summary>
    private void Update(Func<bool> mutate)
    {
        MirrorState? published = null;
        RadioConnectionState? connectionChanged = null;
        TaskCompletionSource? connected = null;
        lock (_gate)
        {
            var before = _connection;
            if (mutate())
            {
                _state = new MirrorState(
                    ++_sequence,
                    _connection,
                    _firmware,
                    _warning,
                    _uiActive,
                    _lcd.FrameSnapshot(),
                    _lcd.Status,
                    _lcd.Signal,
                    _link is { ContentSeen: true });
                published = _state;
            }

            if (_connection != before)
            {
                connectionChanged = _connection;
                if (_connection == RadioConnectionState.Connected)
                {
                    connected = _connected;
                }
            }
        }

        if (connectionChanged is RadioConnectionState now)
        {
            Raise(() => StateChanged?.Invoke(this, now));
        }

        if (published is not null)
        {
            Raise(() => MirrorStateChanged?.Invoke(this, EventArgs.Empty));
        }

        connected?.TrySetResult();
    }

    private static void Raise(Action raise)
    {
        try
        {
            raise();
        }
        catch (Exception)
        {
            // A subscriber must not break the link or the supervisor.
        }
    }

    /// <summary>Thrown by the recovery encoder to abort the write without touching the link.</summary>
    private sealed class RedrawSkippedException : Exception
    {
    }
}
