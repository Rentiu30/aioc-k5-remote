// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace AiocK5Remote.Radios.Quansheng.Protocol.Replies;

/// <summary>
/// EEPROM write acknowledgement (0x051E) to <see cref="QuanshengCommands.WriteEeprom"/>. The firmware sends it for
/// every write with a matching session timestamp, also when it skipped the write (AES lock), so it does not prove that
/// the bytes were stored.
/// </summary>
/// <param name="Offset">EEPROM offset of the write being acknowledged.</param>
public sealed record EepromWriteReply(ushort Offset)
{
    /// <summary>Parse an EEPROM write acknowledgement.</summary>
    /// <param name="frame">Frame from <see cref="QuanshengStreamParser"/>.</param>
    /// <param name="reply">The parsed reply on success.</param>
    /// <returns><see langword="true"/> if the frame is a complete EEPROM write acknowledgement.</returns>
    public static bool TryParse(InboundFrame frame, [NotNullWhen(true)] out EepromWriteReply? reply)
    {
        ArgumentNullException.ThrowIfNull(frame);
        reply = null;
        var p = frame.Payload;
        if (frame.RawId != (ushort)QuanshengReplyId.EepromWritten || p.Length < 6)
        {
            return false;
        }

        reply = new EepromWriteReply(BinaryPrimitives.ReadUInt16LittleEndian(p.Span[4..]));
        return true;
    }
}
