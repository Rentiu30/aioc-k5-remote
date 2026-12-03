// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Buffers.Binary;
using System.Net.WebSockets;
using AiocK5Remote.Server.Audio;

namespace AiocK5Remote.Server.Realtime;

/// <summary>
/// Serves one <c>/ws/audio</c> socket: binary messages of a 4-byte little-endian sequence number followed by 640 bytes
/// of 16 kHz mono PCM (s16le). Messages from the browser on this receive socket are read and discarded; TX audio uses a separate upstream socket (<see cref="TxAudioSocketHandler"/>).
/// </summary>
internal sealed class AudioSocketHandler
{
    /// <summary>The size of one audio message.</summary>
    public const int MessageBytes = 4 + AudioFrame.Bytes;

    private readonly WebSocket _socket;
    private readonly AudioHub _hub;

    /// <summary>Create a handler for an accepted socket.</summary>
    /// <param name="socket">The accepted WebSocket.</param>
    /// <param name="hub">The receive audio hub.</param>
    public AudioSocketHandler(WebSocket socket, AudioHub hub)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(hub);
        _socket = socket;
        _hub = hub;
    }

    /// <summary>Run the socket until it closes, the server stops or the operator's session ends.</summary>
    /// <param name="stopping">The server shutdown token.</param>
    /// <param name="session">Cancelled when the session ends (logout) or expires; the socket is then closed.</param>
    /// <returns>A task that completes when the socket is done.</returns>
    public async Task RunAsync(CancellationToken stopping, CancellationToken session = default)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping, session);
        var token = cancellation.Token;
        var subscription = _hub.Subscribe();
        await using (subscription.ConfigureAwait(false))
        {
            var send = SendAsync(subscription, token);
            try
            {
                await DiscardIncomingAsync(token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or InvalidOperationException)
            {
                // The peer went away or the server stops.
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(false);
                try
                {
                    await send.ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or InvalidOperationException)
                {
                    // The socket is closing.
                }
            }
        }

        // Sending has stopped, so the close frame is the last frame on this socket.
        if (session.IsCancellationRequested && !stopping.IsCancellationRequested)
        {
            await ControlSocketHandler.SessionEndedCloseAsync(_socket, TimeProvider.System).ConfigureAwait(false);
        }
        else if (_socket.State == WebSocketState.CloseReceived && !stopping.IsCancellationRequested)
        {
            try
            {
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, stopping).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or InvalidOperationException)
            {
                // The peer did not wait for the close handshake.
            }
        }
    }

    private async Task SendAsync(AudioHub.Subscription subscription, CancellationToken token)
    {
        var message = new byte[MessageBytes];
        await foreach (var frame in subscription.Reader.ReadAllAsync(token).ConfigureAwait(false))
        {
            BinaryPrimitives.WriteUInt32LittleEndian(message, frame.Sequence);
            frame.Pcm.CopyTo(message.AsSpan(4));
            await _socket.SendAsync(message, WebSocketMessageType.Binary, endOfMessage: true, token).ConfigureAwait(false);
        }
    }

    private async Task DiscardIncomingAsync(CancellationToken token)
    {
        var buffer = new byte[1024];
        while (true)
        {
            var result = await _socket.ReceiveAsync(buffer, token).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }
        }
    }
}
