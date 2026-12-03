// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Net.WebSockets;
using AiocK5Remote.Server.Audio;

namespace AiocK5Remote.Server.Realtime;

/// <summary>
/// Serves one upstream <c>/ws/audio?tx=&lt;connectionId&gt;</c> socket: binary messages of exactly 644 bytes (a 4-byte
/// little-endian sequence number and 320 samples of 16 kHz mono s16le), the same format as the receive direction.
/// Every frame goes through <see cref="TxAudioSink"/>, which forwards it only while the page holds the TX lease.
/// Other sizes are dropped; a message over 4 KiB closes the socket (1009). This socket does not receive RX audio.
/// </summary>
internal sealed class TxAudioSocketHandler
{
    /// <summary>The largest accepted message.</summary>
    public const int MaxMessageBytes = 4096;

    private readonly WebSocket _socket;
    private readonly TxAudioSink _sink;
    private readonly string _connectionId;
    private readonly TimeProvider _time;

    /// <summary>Create a handler.</summary>
    /// <param name="socket">The accepted socket.</param>
    /// <param name="sink">The TX audio gate.</param>
    /// <param name="connectionId">The control connection (page) the audio belongs to.</param>
    /// <param name="time">Clock for the close timeout.</param>
    public TxAudioSocketHandler(WebSocket socket, TxAudioSink sink, string connectionId, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentException.ThrowIfNullOrEmpty(connectionId);
        ArgumentNullException.ThrowIfNull(time);
        _socket = socket;
        _sink = sink;
        _connectionId = connectionId;
        _time = time;
    }

    /// <summary>Gets how many messages of a wrong size were dropped.</summary>
    internal long DroppedMessages { get; private set; }

    /// <summary>Run until the socket closes, the server stops or the session ends.</summary>
    /// <param name="stopping">The server shutdown token.</param>
    /// <param name="session">Cancelled when the session ends; the socket is then closed with 1008.</param>
    /// <returns>A task that completes when the socket is done.</returns>
    public async Task RunAsync(CancellationToken stopping, CancellationToken session)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping, session);
        var token = cancellation.Token;
        var buffer = new byte[MaxMessageBytes];
        try
        {
            while (true)
            {
                int length = 0;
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

                if (result.MessageType != WebSocketMessageType.Binary || length != AudioSocketHandler.MessageBytes)
                {
                    DroppedMessages++;
                    continue;
                }

                await _sink.AcceptAsync(_connectionId, buffer.AsMemory(4, AudioFrame.Bytes), token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or InvalidOperationException)
        {
            // The peer went away, the server stops or the session ended.
        }

        if (session.IsCancellationRequested && !stopping.IsCancellationRequested)
        {
            await ControlSocketHandler.SessionEndedCloseAsync(_socket, _time).ConfigureAwait(false);
        }
    }

    private async Task CloseAsync(WebSocketCloseStatus status, string? reason, CancellationToken token)
    {
        if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            await _socket.CloseOutputAsync(status, reason, token).ConfigureAwait(false);
        }
    }
}
