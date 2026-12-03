// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Server.Audio;

/// <summary>One 20 ms receive audio frame: 320 samples of 16 kHz mono PCM, signed 16-bit little-endian.</summary>
/// <param name="Sequence">Frame counter of the current capture run (wraps at 2^32).</param>
/// <param name="Pcm">The 640 PCM bytes.</param>
internal readonly record struct AudioFrame(uint Sequence, byte[] Pcm)
{
    /// <summary>The samples per frame.</summary>
    public const int Samples = 320;

    /// <summary>The bytes per frame.</summary>
    public const int Bytes = Samples * 2;
}
