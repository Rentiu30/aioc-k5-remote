// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Diagnostics.CodeAnalysis;

namespace AiocK5Remote.Radios.Quansheng.Protocol.Replies;

/// <summary>One block of spectrum sweep levels (0x0908); a sweep pass is split into blocks of up to 100 steps.</summary>
/// <param name="Length">Number of valid signal levels.</param>
/// <param name="Sync">Block number within the pass, starting at 0.</param>
/// <param name="Signals">Signal levels (RSSI clamped to 255).</param>
public sealed record SpectrumDataReply(byte Length, byte Sync, ReadOnlyMemory<byte> Signals)
{
    /// <summary>Parse a spectrum data reply.</summary>
    /// <param name="frame">Frame from <see cref="QuanshengStreamParser"/>.</param>
    /// <param name="reply">The parsed reply on success.</param>
    /// <returns><see langword="true"/> if the frame is a complete spectrum data reply.</returns>
    public static bool TryParse(InboundFrame frame, [NotNullWhen(true)] out SpectrumDataReply? reply)
    {
        ArgumentNullException.ThrowIfNull(frame);
        reply = null;
        var p = frame.Payload;
        if (frame.RawId != (ushort)QuanshengReplyId.SpectrumData || p.Length < 6)
        {
            return false;
        }

        byte length = p.Span[4];
        if (p.Length < 6 + length)
        {
            return false;
        }

        reply = new SpectrumDataReply(length, p.Span[5], p.Slice(6, length));
        return true;
    }
}
