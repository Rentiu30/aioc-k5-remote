// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using AiocK5Remote.Core.Mirror;
using AiocK5Remote.Core.Radios;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Radios.Quansheng.Mirror;
using AiocK5Remote.Server.Aioc;
using AiocK5Remote.Server.Auth;
using AiocK5Remote.Server.Memory;
using AiocK5Remote.Server.Radio;
using AiocK5Remote.Server.Tx;

namespace AiocK5Remote.Server.Realtime;

/// <summary>
/// Serves one <c>/ws/control</c> socket (one browser page): <c>hello</c>, then a <c>snapshot</c>, then coalesced deltas
/// (at most one per 50 ms, only the changed rows and sections). Commands: keypad keys, TX arm/disarm, PTT
/// down/heartbeat/up (through <see cref="TxCoordinator"/> and the TX guard), one-click radio functions and direct controls
/// (verified on the display, refused while a page transmits). A key this socket holds is released and its transmission
/// unkeyed when the socket closes. There is no register, XVFO, EEPROM, PTT-key or VOX command.
/// </summary>
internal sealed class ControlSocketHandler
{
    /// <summary>The minimum time between two deltas.</summary>
    public static readonly TimeSpan DeltaInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>How often the TX guard health is re-read when nothing else changes.</summary>
    public static readonly TimeSpan HealthPollInterval = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan ReleaseTimeout = TimeSpan.FromSeconds(2);

    private readonly WebSocket _socket;
    private readonly RadioHost _radio;
    private readonly TxGuard _txGuard;
    private readonly TxCoordinator _tx;
    private readonly AiocAlertMonitor? _aiocAlert;
    private readonly RadioMemoryChannels? _memory;
    private readonly SessionRegistry _sessions;
    private readonly string _sessionId;
    private readonly TxConnection _connection;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly Channel<bool> _dirty = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly Queue<DateTimeOffset> _recent = new();
    private readonly Lock _functionGate = new();
    private Task _function = Task.CompletedTask;
    private bool _holding;

    /// <summary>Create a handler for an accepted socket.</summary>
    /// <param name="socket">The accepted WebSocket.</param>
    /// <param name="radio">The radio host.</param>
    /// <param name="txGuard">The TX guard (for the alert).</param>
    /// <param name="tx">The TX coordinator (arm state and PTT).</param>
    /// <param name="sessions">The session registry (the open page keeps its session alive).</param>
    /// <param name="sessionId">The operator's session.</param>
    /// <param name="username">The operator.</param>
    /// <param name="time">Clock for coalescing and rate limiting.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="aiocAlert">The AIOC alert (shown in the TX alert banner), or <see langword="null"/>.</param>
    /// <param name="memory">The last memory read (joined into the screen section), or <see langword="null"/>.</param>
    public ControlSocketHandler(
        WebSocket socket,
        RadioHost radio,
        TxGuard txGuard,
        TxCoordinator tx,
        SessionRegistry sessions,
        string sessionId,
        string username,
        TimeProvider time,
        ILogger logger,
        AiocAlertMonitor? aiocAlert = null,
        RadioMemoryChannels? memory = null)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(radio);
        ArgumentNullException.ThrowIfNull(txGuard);
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        ArgumentException.ThrowIfNullOrEmpty(username);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _socket = socket;
        _radio = radio;
        _txGuard = txGuard;
        _tx = tx;
        _sessions = sessions;
        _sessionId = sessionId;
        _connection = tx.RegisterConnection(sessionId, username);
        _time = time;
        _logger = logger;
        _aiocAlert = aiocAlert;
        _memory = memory;
    }

    /// <summary>Gets the connection id sent in <c>hello</c>.</summary>
    public string ConnectionId => _connection.Id;

    /// <summary>Build the TX alert text from the guard health.</summary>
    /// <param name="health">The guard health.</param>
    /// <returns>The alert, or <see langword="null"/> when the guard is healthy.</returns>
    internal static string? TxAlert(TxGuardHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);
        if (health.LastEscalation is { } escalation)
        {
            return $"The radio could not be unkeyed on {escalation.TxPathId} after {escalation.Attempts} attempts. Check the radio now.";
        }

        return health.UnkeyFailureLatched
            ? "An unkey failed. Transmitting stays blocked until the radio is confirmed safe."
            : null;
    }

    /// <summary>Join the TX guard alert and the AIOC alert into the one banner text.</summary>
    /// <param name="guard">The TX guard alert, or <see langword="null"/>.</param>
    /// <param name="aioc">The AIOC alert, or <see langword="null"/>.</param>
    /// <returns>The banner text, or <see langword="null"/> when there is no alert.</returns>
    internal static string? CombineAlerts(string? guard, string? aioc) =>
        guard is null ? aioc : aioc is null ? guard : $"{guard} {aioc}";

    /// <summary>Run the socket until it closes, the server stops or the operator's session ends.</summary>
    /// <param name="stopping">The server shutdown token.</param>
    /// <param name="session">Cancelled when the session ends (logout) or expires; the socket is then closed.</param>
    /// <returns>A task that completes when the socket is done.</returns>
    public async Task RunAsync(CancellationToken stopping, CancellationToken session = default)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping, session);
        var token = cancellation.Token;
        var mirror = _radio.Mirror;
        if (mirror is not null)
        {
            mirror.StateChanged += OnChanged;
        }

        _txGuard.Escalated += OnEscalated;
        _tx.Changed += OnChanged;
        var driver = _radio.QuanshengDriver;
        if (driver is not null)
        {
            driver.ControlRunningChanged += OnChanged;
            driver.Eeprom.Changed += OnChanged;
        }

        if (_memory is not null)
        {
            _memory.Changed += OnChanged;
        }

        Task updates = Task.CompletedTask;
        try
        {
            await SendAsync(ControlSerializer.Serialize(CreateHello()), token).ConfigureAwait(false);
            var view = CurrentView();
            await SendAsync(ControlSerializer.Serialize(StateDiff.Snapshot(view)), token).ConfigureAwait(false);
            updates = SendUpdatesAsync(view, token);
            await ReceiveAsync(token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or InvalidOperationException)
        {
            // The peer went away or the server stops.
        }
        finally
        {
            if (mirror is not null)
            {
                mirror.StateChanged -= OnChanged;
            }

            _txGuard.Escalated -= OnEscalated;
            _tx.Changed -= OnChanged;
            if (driver is not null)
            {
                driver.ControlRunningChanged -= OnChanged;
                driver.Eeprom.Changed -= OnChanged;
            }

            if (_memory is not null)
            {
                _memory.Changed -= OnChanged;
            }

            await cancellation.CancelAsync().ConfigureAwait(false);
            try
            {
                await updates.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or InvalidOperationException)
            {
                // The socket is closing.
            }

            // Unkey first (ClientDisconnected, or Logout when the session ended), then release a held keypad key.
            if (session.IsCancellationRequested)
            {
                await _tx.OnSessionEndedAsync(_sessionId).ConfigureAwait(false);
            }

            await _tx.OnConnectionClosedAsync(_connection).ConfigureAwait(false);
            await AwaitFunctionAsync().ConfigureAwait(false);
            await ReleaseIfHoldingAsync().ConfigureAwait(false);
            if (session.IsCancellationRequested && !stopping.IsCancellationRequested)
            {
                _logger.LogInformation("Control socket closed: the session ended.");
                await SessionEndedCloseAsync(_socket, _time).ConfigureAwait(false);
            }

            _sendLock.Dispose();
        }
    }

    /// <summary>
    /// Send a policy-violation close frame after the session ended, best effort. Nothing else sends on the socket
    /// any more; a socket whose cancelled receive aborted it is left to the caller's dispose.
    /// </summary>
    /// <param name="socket">The socket.</param>
    /// <param name="time">Clock for the close timeout.</param>
    /// <returns>A task that completes when the close frame is sent or skipped.</returns>
    internal static async Task SessionEndedCloseAsync(WebSocket socket, TimeProvider time)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived))
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(ReleaseTimeout, time);
            await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "Session ended.", timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or InvalidOperationException)
        {
            // The socket is gone; disposing it closes the connection.
        }
    }

    private HelloMessage CreateHello()
    {
        var driver = _radio.Driver;
        var profile = _radio.Profile;
        var keys = _radio.Keypad?.KeyIds ?? [];
        var capabilities = driver?.Capabilities ?? profile.Capabilities;
        return new HelloMessage(
            "hello",
            ControlProtocol.Version,
            _connection.Id,
            [.. keys],
            new HelloCapabilities(capabilities.HasDisplayMirror, Spectrum: false, Xvfo: "disabled"),
            new HelloRadio(
                profile.Id,
                profile.Name,
                UiProfile.Panels(profile, driver),
                [.. UiProfile.FunctionList(profile, driver).Select(f => new HelloFunction(f.Id, f.Label, f.Description))]),
            new HelloTx(_tx.ServerEnabled, _tx.Reason, TxCoordinator.TxPathId));
    }

    private MirrorView CurrentView()
    {
        var state = _radio.Mirror?.CurrentState
            ?? new MirrorState(0, RadioConnectionState.Disconnected, null, null, false, DisplaySnapshot.Empty, null, null);
        var screen = _memory is null ? null : RadioScreenView.For(_radio, _memory);
        return new MirrorView(state, CombineAlerts(TxAlert(_txGuard.Health), _aiocAlert?.AlertText), _tx.ViewFor(_connection), screen);
    }

    private void OnChanged(object? sender, EventArgs e) => _dirty.Writer.TryWrite(true);

    private void OnEscalated(object? sender, TxEscalation e) => _dirty.Writer.TryWrite(true);

    private async Task SendUpdatesAsync(MirrorView sent, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            // Wake on a change, or after the poll interval to pick up a TX guard latch (it has no event).
            using (var poll = new CancellationTokenSource(HealthPollInterval, _time))
            using (var wait = CancellationTokenSource.CreateLinkedTokenSource(token, poll.Token))
            {
                try
                {
                    await _dirty.Reader.WaitToReadAsync(wait.Token).ConfigureAwait(false);
                    _dirty.Reader.TryRead(out _);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    // Poll interval elapsed.
                }
            }

            // An open page keeps its session alive (Touch throttles the writes itself).
            _sessions.Touch(_sessionId);
            var current = CurrentView();
            if (StateDiff.Compute(sent, current) is { } delta)
            {
                await SendAsync(ControlSerializer.Serialize(delta), token).ConfigureAwait(false);
                sent = current;
                await Task.Delay(DeltaInterval, _time, token).ConfigureAwait(false);
            }
        }
    }

    private async Task ReceiveAsync(CancellationToken token)
    {
        var buffer = new byte[ControlProtocol.MaxMessageBytes];
        while (true)
        {
            var length = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                if (length == buffer.Length)
                {
                    await CloseAsync(WebSocketCloseStatus.MessageTooBig, "Messages are limited to 4 KiB.", token).ConfigureAwait(false);
                    return;
                }

                result = await _socket.ReceiveAsync(buffer.AsMemory(length), token).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await CloseAsync(WebSocketCloseStatus.NormalClosure, null, token).ConfigureAwait(false);
                    return;
                }

                length += result.Count;
            }
            while (!result.EndOfMessage);

            if (!WithinRate())
            {
                _logger.LogWarning("Control socket closed: more than {Limit} messages per second.", ControlProtocol.MaxMessagesPerSecond);
                await CloseAsync(WebSocketCloseStatus.PolicyViolation, "Too many messages.", token).ConfigureAwait(false);
                return;
            }

            if (result.MessageType != WebSocketMessageType.Text)
            {
                await AckAsync(null, ControlProtocol.InvalidMessage, token).ConfigureAwait(false);
                continue;
            }

            await HandleAsync(buffer.AsMemory(0, length), token).ConfigureAwait(false);
        }
    }

    private bool WithinRate()
    {
        var now = _time.GetUtcNow();
        while (_recent.Count > 0 && now - _recent.Peek() >= TimeSpan.FromSeconds(1))
        {
            _recent.Dequeue();
        }

        _recent.Enqueue(now);
        return _recent.Count <= ControlProtocol.MaxMessagesPerSecond;
    }

    private async Task HandleAsync(ReadOnlyMemory<byte> utf8, CancellationToken token)
    {
        var message = ControlSerializer.TryParseClient(utf8.Span);
        if (message is null)
        {
            await AckAsync(null, ControlProtocol.InvalidMessage, token).ConfigureAwait(false);
            return;
        }

        var id = message.Id is { ValueKind: JsonValueKind.String or JsonValueKind.Number } value ? value : (JsonElement?)null;
        switch (message.Type)
        {
            case "key":
                await HandleKeyAsync(message, id, token).ConfigureAwait(false);
                break;
            case "tx":
                await HandleTxAsync(message, id, token).ConfigureAwait(false);
                break;
            case "ptt":
                await HandlePttAsync(message, id, token).ConfigureAwait(false);
                break;
            case "function":
                await HandleFunctionAsync(message, id, token).ConfigureAwait(false);
                break;
            case "control":
                await HandleControlAsync(message, id, token).ConfigureAwait(false);
                break;
            default:
                await AckAsync(id, ControlProtocol.UnknownCommand, token).ConfigureAwait(false);
                break;
        }
    }

    private async Task HandleTxAsync(ClientMessage message, JsonElement? id, CancellationToken token)
    {
        string? error = message.Action switch
        {
            "arm" => await _tx.SetArmedAsync(_connection, armed: true).ConfigureAwait(false),
            "disarm" => await _tx.SetArmedAsync(_connection, armed: false).ConfigureAwait(false),
            _ => ControlProtocol.UnknownCommand,
        };
        await AckAsync(id, error, token).ConfigureAwait(false);
    }

    private async Task HandlePttAsync(ClientMessage message, JsonElement? id, CancellationToken token)
    {
        string? error = message.Action switch
        {
            "down" => await _tx.PttDownAsync(_connection, token).ConfigureAwait(false),
            "heartbeat" => await _tx.HeartbeatAsync(_connection).ConfigureAwait(false),
            "up" => await _tx.PttUpAsync(_connection).ConfigureAwait(false),

            // The page refused a press itself (not armed, TX disabled, radio not connected): audit only, never keys.
            "blocked" => _tx.RecordBlockedPtt(_connection),
            _ => ControlProtocol.UnknownCommand,
        };
        await AckAsync(id, error, token).ConfigureAwait(false);
    }

    // A macro takes about half a second: it runs beside the receive loop, so PTT up and heartbeats are never delayed.
    private async Task HandleFunctionAsync(ClientMessage message, JsonElement? id, CancellationToken token)
    {
        var functions = _radio.Functions;
        var known = message.Function is { } name
            && UiProfile.FunctionList(_radio.Profile, _radio.Driver).Any(f => string.Equals(f.Id, name, StringComparison.Ordinal));
        if (!known)
        {
            await AckAsync(id, ControlProtocol.UnknownFunction, token).ConfigureAwait(false);
            return;
        }

        if (functions is null || _radio.Driver?.State != RadioConnectionState.Connected)
        {
            await AckAsync(id, ControlProtocol.NotConnected, token).ConfigureAwait(false);
            return;
        }

        lock (_functionGate)
        {
            _function = _function.IsCompleted
                ? RunFunctionAsync(functions, message.Function!, id, token)
                : Task.WhenAll(_function, RunFunctionAsync(functions, message.Function!, id, token));
        }
    }

    private async Task RunFunctionAsync(IRadioFunctions functions, string function, JsonElement? id, CancellationToken token)
    {
        string? error = null;
        try
        {
            await functions.ExecuteFunctionAsync(function, token).ConfigureAwait(false);
        }
        catch (QuanshengEepromException)
        {
            error = ControlProtocol.MemoryBusy;
        }
        catch (ArgumentException)
        {
            error = ControlProtocol.UnknownFunction;
        }
        catch (InvalidOperationException)
        {
            error = ControlProtocol.NotConnected;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Radio function {Function} failed.", function);
            error = ControlProtocol.Failed;
        }

        try
        {
            await AckAsync(id, error, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or InvalidOperationException or ObjectDisposedException)
        {
            // The socket is closing.
        }
    }

    // A direct control takes up to a few seconds (verify, retries): it runs beside the receive loop like a function, so PTT
    // up and heartbeats are never delayed; it is refused at once while a page transmits or the radio memory is busy.
    private async Task HandleControlAsync(ClientMessage message, JsonElement? id, CancellationToken token)
    {
        if (!QuanshengControlRequest.IsKnown(message.Control))
        {
            await AckAsync(id, ControlProtocol.UnknownControl, token).ConfigureAwait(false);
            return;
        }

        var driver = _radio.QuanshengDriver;
        if (driver is null || driver.State != RadioConnectionState.Connected)
        {
            await AckAsync(id, ControlProtocol.NotConnected, token).ConfigureAwait(false);
            return;
        }

        if (!message.TryGetSlot(out int? requestedSlot)
            || !QuanshengControlRequest.TryParse(message.Control, requestedSlot, message.ValueText(), out var request, out var invalid))
        {
            await AckAsync(id, ControlProtocol.InvalidValue, token, $"The slot or value of the control {message.Control} is not valid.").ConfigureAwait(false);
            return;
        }

        if (_tx.IsTransmitting)
        {
            await AckAsync(id, ControlProtocol.Transmitting, token, "A page is transmitting; radio controls are locked until PTT is released.").ConfigureAwait(false);
            return;
        }

        if (_radio.Memory?.IsBusy == true)
        {
            await AckAsync(id, ControlProtocol.MemoryBusy, token, "The radio memory is being read or written; try again when it has finished.").ConfigureAwait(false);
            return;
        }

        if (request.Kind == QuanshengControlKind.SetFrequency && (request.Slot ?? driver.MainScreen?.MainSlot) is int slot)
        {
            // The radio rounds a typed frequency to the step of the VFO of the new band: take it from the last memory read.
            request = request with { Step10Hz = RadioScreenView.VfoStep10Hz(_memory?.Current, slot, long.Parse(request.Value!, CultureInfo.InvariantCulture)) };
        }

        lock (_functionGate)
        {
            _function = _function.IsCompleted
                ? RunControlAsync(driver, request, message.Control!, id, token)
                : Task.WhenAll(_function, RunControlAsync(driver, request, message.Control!, id, token));
        }
    }

    private async Task RunControlAsync(QuanshengMirrorDriver driver, QuanshengControlRequest request, string control, JsonElement? id, CancellationToken token)
    {
        string? error;
        string? detail;
        try
        {
            var result = await driver.ExecuteControlAsync(request, token).ConfigureAwait(false);
            error = result.Ok ? null : result.Error;
            detail = result.Message;
            if (!result.Ok)
            {
                _logger.LogWarning("Radio control {Control} failed: {Error} ({Detail}).", control, result.Error, result.Message);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Radio control {Control} failed.", control);
            error = ControlProtocol.Failed;
            detail = null;
        }

        try
        {
            await AckAsync(id, error, token, detail).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or InvalidOperationException or ObjectDisposedException)
        {
            // The socket is closing.
        }
    }

    private async Task AwaitFunctionAsync()
    {
        Task function;
        lock (_functionGate)
        {
            function = _function;
        }

        try
        {
            await function.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or InvalidOperationException)
        {
            // Already reported or the socket is closing.
        }
    }

    private async Task HandleKeyAsync(ClientMessage message, JsonElement? id, CancellationToken token)
    {
        var action = message.Action;
        if (action is not ("hold" or "press" or "release"))
        {
            await AckAsync(id, ControlProtocol.UnknownCommand, token).ConfigureAwait(false);
            return;
        }

        var keypad = _radio.Keypad;
        var keyKnown = message.Key is { } key && (keypad?.KeyIds.Contains(key, StringComparer.Ordinal) ?? false);
        if ((action != "release" || message.Key is not null) && !keyKnown)
        {
            await AckAsync(id, ControlProtocol.UnknownKey, token).ConfigureAwait(false);
            return;
        }

        if (keypad is null || _radio.Driver?.State != RadioConnectionState.Connected)
        {
            await AckAsync(id, ControlProtocol.NotConnected, token).ConfigureAwait(false);
            return;
        }

        string? error = null;
        try
        {
            switch (action)
            {
                case "hold":
                    await keypad.HoldAsync(message.Key!, token).ConfigureAwait(false);
                    _holding = true;
                    break;
                case "press":
                    await keypad.ClickAsync(message.Key!, token).ConfigureAwait(false);
                    break;
                default:
                    await keypad.ReleaseAsync(token).ConfigureAwait(false);
                    _holding = false;
                    break;
            }
        }
        catch (QuanshengEepromException)
        {
            // The radio memory is being read or written: a key event could make the firmware rewrite its settings.
            error = ControlProtocol.MemoryBusy;
        }
        catch (ArgumentException)
        {
            error = ControlProtocol.UnknownKey;
        }
        catch (InvalidOperationException)
        {
            error = ControlProtocol.NotConnected;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Keypad command {Action} {Key} failed.", action, message.Key);
            error = ControlProtocol.Failed;
        }

        await AckAsync(id, error, token).ConfigureAwait(false);
    }

    private Task AckAsync(JsonElement? id, string? error, CancellationToken token, string? detail = null) =>
        SendAsync(ControlSerializer.Serialize(new AckMessage("ack", id, error is null, error, detail)), token);

    private async Task SendAsync(byte[] utf8, CancellationToken token)
    {
        await _sendLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await _socket.SendAsync(utf8, WebSocketMessageType.Text, endOfMessage: true, token).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task CloseAsync(WebSocketCloseStatus status, string? reason, CancellationToken token)
    {
        await _sendLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await _socket.CloseOutputAsync(status, reason, token).ConfigureAwait(false);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task ReleaseIfHoldingAsync()
    {
        if (!_holding || _radio.Keypad is not { } keypad)
        {
            return;
        }

        _holding = false;
        try
        {
            using var timeout = new CancellationTokenSource(ReleaseTimeout, _time);
            await keypad.ReleaseAsync(timeout.Token).ConfigureAwait(false);
            _logger.LogInformation("Released the key held by a closed control socket.");
        }
        catch (Exception ex)
        {
            // Not connected any more: the radio dropped the key with the link.
            _logger.LogWarning(ex, "Releasing the key held by a closed control socket failed.");
        }
    }
}
