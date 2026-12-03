// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocWeb.Core.Audio;
using AiocWeb.Hardware.Alsa;
using AiocWeb.Server.Configuration;
using Microsoft.Extensions.Options;

namespace AiocWeb.Server.Audio;

/// <summary>Creates the receive audio source (TX audio uses <see cref="IPlaybackEndpointFactory"/>).</summary>
internal interface ICaptureEndpointFactory
{
    /// <summary>Create (and start) a capture endpoint.</summary>
    /// <returns>48 kHz mono 16-bit capture.</returns>
    IAudioCaptureEndpoint Create();
}

/// <summary>Creates the capture endpoint chosen by <c>AiocWeb:Audio:Backend</c>.</summary>
internal sealed class CaptureEndpointFactory : ICaptureEndpointFactory
{
    private readonly AudioSettings _settings;
    private readonly TimeProvider _time;

    /// <summary>Create the factory.</summary>
    /// <param name="options">Server settings.</param>
    /// <param name="time">Clock for pacing and device reopen back-off.</param>
    public CaptureEndpointFactory(IOptions<AiocWebOptions> options, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        _settings = options.Value.Audio;
        _time = time;
    }

    /// <inheritdoc />
    public IAudioCaptureEndpoint Create() => _settings.Backend switch
    {
        AudioBackend.Alsa => new AlsaCaptureEndpoint(new AlsaDeviceOptions { CaptureDevice = _settings.CaptureDevice }, _time),
        AudioBackend.Silence => new SilenceCaptureEndpoint(_time),
        AudioBackend.Tone => new ToneCaptureEndpoint(_time),
        _ => throw new InvalidOperationException($"Unknown audio backend {_settings.Backend}."),
    };
}
