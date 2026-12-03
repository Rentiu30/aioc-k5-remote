// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Hardware.Alsa;

/// <summary>Linux errno values libasound returns (negated) that the endpoints tell apart.</summary>
internal static class AlsaErrors
{
    /// <summary>I/O error (device failed).</summary>
    public const int EIO = 5;

    /// <summary>No such device (unplugged).</summary>
    public const int ENODEV = 19;

    /// <summary>Broken pipe: capture overrun or playback underrun.</summary>
    public const int EPIPE = 32;

    /// <summary>File descriptor in bad state (device gone).</summary>
    public const int EBADFD = 77;

    /// <summary>Stream suspended.</summary>
    public const int ESTRPIPE = 86;

    /// <summary>Gets a value indicating whether <paramref name="error"/> is an xrun or suspend that <c>snd_pcm_recover</c> handles in place.</summary>
    public static bool IsRecoverable(int error) => error == -EPIPE || error == -ESTRPIPE;
}
