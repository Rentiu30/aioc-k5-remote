// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Audio;
using AiocK5Remote.Hardware.Alsa;
using AiocK5Remote.Server.Configuration;
using Microsoft.Extensions.Options;

namespace AiocK5Remote.Server.Audio;

/// <summary>
/// Creates the TX audio sink. Only <see cref="TxAudioSink"/> calls it, once per keyed transmission, so the playback
/// device is open only while a TX lease is held. No <see cref="IAudioPlaybackEndpoint"/> is ever registered in DI.
/// </summary>
internal interface IPlaybackEndpointFactory
{
    /// <summary>Create a playback endpoint (48 kHz mono 16-bit); the device opens on the first write.</summary>
    /// <returns>The endpoint; the caller disposes it.</returns>
    IAudioPlaybackEndpoint Create();
}

/// <summary>Creates the playback endpoint chosen by <c>AiocK5Remote:Audio:Backend</c>.</summary>
internal sealed class PlaybackEndpointFactory : IPlaybackEndpointFactory
{
    private readonly AudioSettings _settings;
    private readonly TimeProvider _time;

    /// <summary>Create the factory.</summary>
    /// <param name="options">Server settings.</param>
    /// <param name="time">Clock for the device reopen back-off.</param>
    public PlaybackEndpointFactory(IOptions<AiocK5RemoteOptions> options, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        _settings = options.Value.Audio;
        _time = time;
    }

    /// <inheritdoc />
    public IAudioPlaybackEndpoint Create() => _settings.Backend switch
    {
        AudioBackend.Alsa => new AlsaPlaybackEndpoint(new AlsaDeviceOptions { PlaybackDevice = _settings.PlaybackDevice }, _time),
        AudioBackend.Silence or AudioBackend.Tone => new DiscardingPlaybackEndpoint(),
        _ => throw new InvalidOperationException($"Unknown audio backend {_settings.Backend}."),
    };
}
