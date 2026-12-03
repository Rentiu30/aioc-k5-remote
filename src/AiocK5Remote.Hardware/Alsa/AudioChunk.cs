// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Buffers;

namespace AiocK5Remote.Hardware.Alsa;

/// <summary>A pooled PCM buffer queued between an endpoint's worker thread and its caller.</summary>
/// <param name="Buffer">Rented buffer; return it with <see cref="Return"/> once consumed or dropped.</param>
/// <param name="Length">Number of valid bytes.</param>
internal readonly record struct AudioChunk(byte[] Buffer, int Length)
{
    /// <summary>Return the buffer to the shared pool.</summary>
    public void Return() => ArrayPool<byte>.Shared.Return(Buffer);
}
