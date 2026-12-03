// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Hardware.Alsa;

/// <summary>Direction of an ALSA PCM.</summary>
internal enum AlsaDirection
{
    /// <summary>Playback (<c>SND_PCM_STREAM_PLAYBACK</c>).</summary>
    Playback = AlsaNative.StreamPlayback,

    /// <summary>Capture (<c>SND_PCM_STREAM_CAPTURE</c>).</summary>
    Capture = AlsaNative.StreamCapture,
}

/// <summary>Parameters of one PCM open.</summary>
/// <param name="Device">ALSA device name, for example <c>plughw:CARD=AllInOneCable,DEV=0</c>.</param>
/// <param name="Direction">Capture or playback.</param>
/// <param name="Format">ALSA sample format (<see cref="AlsaNative.FormatS16Le"/>).</param>
/// <param name="SampleRate">Frames per second.</param>
/// <param name="Channels">Interleaved channels.</param>
/// <param name="LatencyMicroseconds">Requested buffer latency.</param>
internal sealed record AlsaOpenRequest(
    string Device, AlsaDirection Direction, int Format, int SampleRate, int Channels, int LatencyMicroseconds);

/// <summary>
/// Seam over one ALSA PCM handle so the endpoints can be tested without libasound. Errors are negative errno values,
/// as returned by libasound. One instance is opened, used and closed repeatedly by one worker thread.
/// </summary>
internal interface IAlsaPcm
{
    /// <summary>Open the device and set its parameters (interleaved access, software resampling allowed).</summary>
    /// <returns>0 on success, a negative errno otherwise.</returns>
    /// <exception cref="DllNotFoundException">libasound is not installed.</exception>
    int Open(AlsaOpenRequest request);

    /// <summary>Wait until the device is ready for I/O.</summary>
    /// <returns>1 when ready, 0 on timeout, a negative errno on error.</returns>
    int Wait(int timeoutMilliseconds);

    /// <summary>Read interleaved frames into <paramref name="buffer"/>.</summary>
    /// <returns>Frames read, or a negative errno.</returns>
    int Read(Span<byte> buffer, int frames);

    /// <summary>Write interleaved frames from <paramref name="buffer"/>.</summary>
    /// <returns>Frames written, or a negative errno.</returns>
    int Write(ReadOnlySpan<byte> buffer, int frames);

    /// <summary>Recover from an xrun or suspend (<c>-EPIPE</c>, <c>-ESTRPIPE</c>).</summary>
    /// <returns>0 on success, a negative errno otherwise.</returns>
    int Recover(int error);

    /// <summary>Close the handle if it is open.</summary>
    void Close();

    /// <summary>Describe an error code.</summary>
    string DescribeError(int error);
}
