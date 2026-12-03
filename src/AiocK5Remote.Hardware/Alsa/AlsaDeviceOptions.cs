// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Hardware.Alsa;

/// <summary>Settings of the AIOC sound card used by <see cref="AlsaCaptureEndpoint"/> and <see cref="AlsaPlaybackEndpoint"/>.</summary>
public sealed class AlsaDeviceOptions
{
    /// <summary>The AIOC's ALSA device addressed by card name, so a changing card index does not matter.</summary>
    public const string AiocDevice = "plughw:CARD=AllInOneCable,DEV=0";

    /// <summary>Gets the ALSA capture device name. Default: <see cref="AiocDevice"/>.</summary>
    public string CaptureDevice { get; init; } = AiocDevice;

    /// <summary>Gets the ALSA playback device name. Default: <see cref="AiocDevice"/>.</summary>
    public string PlaybackDevice { get; init; } = AiocDevice;

    /// <summary>Gets the sample rate in frames per second. Default: 48000.</summary>
    public int SampleRate { get; init; } = 48000;

    /// <summary>Gets the number of interleaved 16-bit channels. Default: 1 (mono).</summary>
    public int Channels { get; init; } = 1;

    /// <summary>Gets the frames moved per read or write. Default: 960 (20 ms at 48 kHz).</summary>
    public int PeriodFrames { get; init; } = 960;

    /// <summary>Gets the requested device buffer latency in microseconds. Default: 100000 (100 ms).</summary>
    public int LatencyMicroseconds { get; init; } = 100_000;

    /// <summary>Gets the delay before the first reopen after the device failed or could not be opened. Default: 1 s.</summary>
    public TimeSpan ReopenInitialDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets the upper bound of the doubling reopen delay. Default: 10 s.</summary>
    public TimeSpan ReopenMaxDelay { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets the number of periods the endpoint buffers before dropping the oldest. Default: 50 (1 s).</summary>
    public int QueueCapacity { get; init; } = 50;

    /// <summary>Gets the bytes of one frame (all channels, 16-bit samples).</summary>
    internal int BytesPerFrame => Channels * 2;

    /// <summary>Check the settings.</summary>
    /// <exception cref="ArgumentException">A setting is out of range.</exception>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(CaptureDevice) || string.IsNullOrWhiteSpace(PlaybackDevice))
        {
            throw new ArgumentException("The ALSA device names must not be empty.", nameof(CaptureDevice));
        }

        if (SampleRate <= 0 || Channels <= 0 || PeriodFrames <= 0 || LatencyMicroseconds <= 0 || QueueCapacity <= 0)
        {
            throw new ArgumentException(
                "The sample rate, channels, period, latency and queue capacity must be positive.", nameof(SampleRate));
        }

        if (ReopenInitialDelay <= TimeSpan.Zero || ReopenMaxDelay < ReopenInitialDelay)
        {
            throw new ArgumentException(
                "The reopen delays must be positive and the initial delay must not exceed the maximum.",
                nameof(ReopenInitialDelay));
        }
    }
}
