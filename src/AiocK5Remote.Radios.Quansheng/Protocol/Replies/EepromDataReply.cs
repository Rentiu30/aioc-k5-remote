// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace AiocK5Remote.Radios.Quansheng.Protocol.Replies;

/// <summary>EEPROM data reply (0x051C) to <see cref="QuanshengCommands.ReadEeprom"/>.</summary>
/// <param name="Offset">EEPROM offset of the block.</param>
/// <param name="Size">Number of data bytes.</param>
/// <param name="Data">The EEPROM bytes.</param>
public sealed record EepromDataReply(ushort Offset, byte Size, ReadOnlyMemory<byte> Data)
{
    /// <summary>Parse an EEPROM data reply.</summary>
    /// <param name="frame">Frame from <see cref="QuanshengStreamParser"/>.</param>
    /// <param name="reply">The parsed reply on success.</param>
    /// <returns><see langword="true"/> if the frame is a complete EEPROM data reply.</returns>
    public static bool TryParse(InboundFrame frame, [NotNullWhen(true)] out EepromDataReply? reply)
    {
        ArgumentNullException.ThrowIfNull(frame);
        reply = null;
        var p = frame.Payload;
        if (frame.RawId != (ushort)QuanshengReplyId.EepromData || p.Length < 8)
        {
            return false;
        }

        byte size = p.Span[6];
        if (p.Length < 8 + size)
        {
            return false;
        }

        reply = new EepromDataReply(BinaryPrimitives.ReadUInt16LittleEndian(p.Span[4..]), size, p.Slice(8, size));
        return true;
    }
}
