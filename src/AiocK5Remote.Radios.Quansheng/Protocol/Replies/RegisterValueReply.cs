// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace AiocK5Remote.Radios.Quansheng.Protocol.Replies;

/// <summary>Register value reply (0x0951), one per register requested with <see cref="QuanshengCommands.ReadRegisters"/>.</summary>
/// <param name="Register">Register address.</param>
/// <param name="Value">Register value.</param>
public sealed record RegisterValueReply(ushort Register, ushort Value)
{
    /// <summary>Parse a register value reply.</summary>
    /// <param name="frame">Frame from <see cref="QuanshengStreamParser"/>.</param>
    /// <param name="reply">The parsed reply on success.</param>
    /// <returns><see langword="true"/> if the frame is a complete register value reply.</returns>
    public static bool TryParse(InboundFrame frame, [NotNullWhen(true)] out RegisterValueReply? reply)
    {
        ArgumentNullException.ThrowIfNull(frame);
        reply = null;
        var p = frame.Payload.Span;
        if (frame.RawId != (ushort)QuanshengReplyId.RegisterValue || p.Length < 8)
        {
            return false;
        }

        reply = new RegisterValueReply(
            BinaryPrimitives.ReadUInt16LittleEndian(p[4..]),
            BinaryPrimitives.ReadUInt16LittleEndian(p[6..]));
        return true;
    }
}
