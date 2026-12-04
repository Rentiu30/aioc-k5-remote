// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Net.WebSockets;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Server.Aioc;
using AiocK5Remote.Server.Audio;
using AiocK5Remote.Server.Auth;
using AiocK5Remote.Server.Memory;
using AiocK5Remote.Server.Radio;
using AiocK5Remote.Server.Security;
using AiocK5Remote.Server.Tx;

namespace AiocK5Remote.Server.Realtime;

/// <summary>Maps <c>/ws/control</c> and <c>/ws/audio</c>.</summary>
internal static class WebSocketEndpoints
{
    /// <summary>The WebSocket keep-alive interval.</summary>
    public static readonly TimeSpan KeepAliveInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Map the endpoints. Checks run before the upgrade: 401 without a signed-in operator, then 403 for a missing or
    /// foreign origin. An accepted socket is closed (1008) when its session ends: logout, password change or the idle
    /// limit. An open control socket keeps its session alive, so an open page never times out.
    /// </summary>
    /// <param name="app">The route builder.</param>
    public static void MapRealtimeEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Map("/ws/control", ControlAsync);
        app.Map("/ws/audio", AudioAsync);
    }

    private static async Task ControlAsync(
        HttpContext context,
        OriginPolicy origins,
        SessionRegistry sessions,
        RadioHost radio,
        TxGuard txGuard,
        TxCoordinator tx,
        TimeProvider time,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggers,
        AiocAlertMonitor aiocAlert,
        RadioMemoryChannels memory)
    {
        if (!Admit(context, origins) || SessionRegistry.SessionIdOf(context.User) is not { } sessionId)
        {
            return;
        }

        var ended = sessions.EndToken(context.User);
        using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        var handler = new ControlSocketHandler(
            socket, radio, txGuard, tx, sessions, sessionId, context.User.Identity!.Name!, time, loggers.CreateLogger<ControlSocketHandler>(), aiocAlert, memory);
        await handler.RunAsync(lifetime.ApplicationStopping, ended).ConfigureAwait(false);
    }

    private static async Task AudioAsync(
        HttpContext context,
        OriginPolicy origins,
        SessionRegistry sessions,
        AudioHub hub,
        TxCoordinator tx,
        TxAudioSink txAudio,
        TimeProvider time,
        IHostApplicationLifetime lifetime)
    {
        if (!Admit(context, origins) || SessionRegistry.SessionIdOf(context.User) is not { } sessionId)
        {
            return;
        }

        var ended = sessions.EndToken(context.User);
        string? txConnection = context.Request.Query["tx"];
        if (txConnection is null)
        {
            using var rx = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            await new AudioSocketHandler(rx, hub).RunAsync(lifetime.ApplicationStopping, ended).ConfigureAwait(false);
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        if (!tx.BelongsTo(txConnection, sessionId))
        {
            // Not a page of this session: refuse after the upgrade so the browser sees a close code.
            await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "Unknown TX connection.", lifetime.ApplicationStopping).ConfigureAwait(false);
            return;
        }

        await new TxAudioSocketHandler(socket, txAudio, txConnection, time).RunAsync(lifetime.ApplicationStopping, ended).ConfigureAwait(false);
    }

    private static bool Admit(HttpContext context, OriginPolicy origins)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return false;
        }

        if (!origins.IsAllowed(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return false;
        }

        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return false;
        }

        return true;
    }
}
