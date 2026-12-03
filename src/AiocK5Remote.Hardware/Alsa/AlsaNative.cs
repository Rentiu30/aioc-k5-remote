// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Runtime.InteropServices;

namespace AiocK5Remote.Hardware.Alsa;

/// <summary>
/// P/Invoke declarations for the parts of libasound2 (LGPL-2.1, linked dynamically) the endpoints use. All functions
/// return 0 or a positive count on success and a negative errno on failure.
/// </summary>
internal static unsafe partial class AlsaNative
{
    /// <summary>Library name of libasound2 (Debian 13: package <c>libasound2t64</c>).</summary>
    public const string Library = "libasound.so.2";

    /// <summary><c>SND_PCM_STREAM_PLAYBACK</c>.</summary>
    public const int StreamPlayback = 0;

    /// <summary><c>SND_PCM_STREAM_CAPTURE</c>.</summary>
    public const int StreamCapture = 1;

    /// <summary><c>SND_PCM_FORMAT_S16_LE</c>.</summary>
    public const int FormatS16Le = 2;

    /// <summary><c>SND_PCM_ACCESS_RW_INTERLEAVED</c>.</summary>
    public const int AccessRwInterleaved = 3;

    [LibraryImport(Library, EntryPoint = "snd_pcm_open", StringMarshalling = StringMarshalling.Utf8)]
    public static partial int PcmOpen(out nint pcm, string name, int stream, int mode);

    [LibraryImport(Library, EntryPoint = "snd_pcm_set_params")]
    public static partial int PcmSetParams(
        nint pcm, int format, int access, uint channels, uint rate, int softResample, uint latencyMicroseconds);

    [LibraryImport(Library, EntryPoint = "snd_pcm_wait")]
    public static partial int PcmWait(nint pcm, int timeoutMilliseconds);

    [LibraryImport(Library, EntryPoint = "snd_pcm_readi")]
    public static partial nint PcmReadI(nint pcm, byte* buffer, nuint frames);

    [LibraryImport(Library, EntryPoint = "snd_pcm_writei")]
    public static partial nint PcmWriteI(nint pcm, byte* buffer, nuint frames);

    [LibraryImport(Library, EntryPoint = "snd_pcm_recover")]
    public static partial int PcmRecover(nint pcm, int error, int silent);

    [LibraryImport(Library, EntryPoint = "snd_pcm_prepare")]
    public static partial int PcmPrepare(nint pcm);

    /// <summary>
    /// <c>snd_pcm_start</c>. A capture stream left in the PREPARED state never becomes ready for
    /// <c>snd_pcm_wait</c>, so capture must be started explicitly after open and after an xrun recovery.
    /// </summary>
    [LibraryImport(Library, EntryPoint = "snd_pcm_start")]
    public static partial int PcmStart(nint pcm);

    [LibraryImport(Library, EntryPoint = "snd_pcm_drop")]
    public static partial int PcmDrop(nint pcm);

    [LibraryImport(Library, EntryPoint = "snd_pcm_close")]
    public static partial int PcmClose(nint pcm);

    [LibraryImport(Library, EntryPoint = "snd_strerror")]
    public static partial nint StrError(int error);
}
