// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Runtime.InteropServices;

namespace AiocK5Remote.Hardware.Alsa;

/// <summary><see cref="IAlsaPcm"/> over libasound2. Used by one worker thread at a time.</summary>
internal sealed unsafe class NativeAlsaPcm : IAlsaPcm
{
    private nint _handle;
    private int _bytesPerFrame;
    private bool _isCapture;

    public int Open(AlsaOpenRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Close();
        var rc = AlsaNative.PcmOpen(out var handle, request.Device, (int)request.Direction, 0);
        if (rc < 0)
        {
            return rc;
        }

        rc = AlsaNative.PcmSetParams(
            handle,
            request.Format,
            AlsaNative.AccessRwInterleaved,
            (uint)request.Channels,
            (uint)request.SampleRate,
            softResample: 1,
            (uint)request.LatencyMicroseconds);
        if (rc < 0)
        {
            AlsaNative.PcmClose(handle);
            return rc;
        }

        _isCapture = (int)request.Direction == AlsaNative.StreamCapture;
        if (_isCapture)
        {
            // Without an explicit start the capture stream stays PREPARED and snd_pcm_wait never reports data.
            rc = AlsaNative.PcmStart(handle);
            if (rc < 0)
            {
                AlsaNative.PcmClose(handle);
                return rc;
            }
        }

        _handle = handle;
        _bytesPerFrame = request.Channels * 2;
        return 0;
    }

    public int Wait(int timeoutMilliseconds) =>
        _handle == 0 ? -AlsaErrors.EBADFD : AlsaNative.PcmWait(_handle, timeoutMilliseconds);

    public int Read(Span<byte> buffer, int frames)
    {
        if (_handle == 0)
        {
            return -AlsaErrors.EBADFD;
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(frames * _bytesPerFrame, buffer.Length, nameof(frames));
        fixed (byte* p = buffer)
        {
            return (int)AlsaNative.PcmReadI(_handle, p, (nuint)frames);
        }
    }

    public int Write(ReadOnlySpan<byte> buffer, int frames)
    {
        if (_handle == 0)
        {
            return -AlsaErrors.EBADFD;
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(frames * _bytesPerFrame, buffer.Length, nameof(frames));
        fixed (byte* p = buffer)
        {
            return (int)AlsaNative.PcmWriteI(_handle, p, (nuint)frames);
        }
    }

    public int Recover(int error)
    {
        if (_handle == 0)
        {
            return -AlsaErrors.EBADFD;
        }

        var rc = AlsaNative.PcmRecover(_handle, error, silent: 1);

        // snd_pcm_recover leaves the stream PREPARED; a capture stream must be started again.
        return rc >= 0 && _isCapture ? AlsaNative.PcmStart(_handle) : rc;
    }

    public void Close()
    {
        if (_handle == 0)
        {
            return;
        }

        var handle = _handle;
        _handle = 0;
        AlsaNative.PcmDrop(handle);
        AlsaNative.PcmClose(handle);
    }

    public string DescribeError(int error)
    {
        try
        {
            var text = Marshal.PtrToStringUTF8(AlsaNative.StrError(error));
            return string.IsNullOrEmpty(text) ? $"ALSA error {error}" : $"{text} ({error})";
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return $"ALSA error {error}";
        }
    }
}
