// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Diagnostics.CodeAnalysis;

namespace AiocK5Remote.Radios.Quansheng.Protocol.Replies;

/// <summary>
/// GPIO value reply (0x0961), one per pair requested with <see cref="QuanshengCommands.ReadGpio"/>. The firmware
/// encodes the state in the port field: <c>port + (set ? 0 : 3)</c>.
/// </summary>
/// <param name="Port">GPIO port.</param>
/// <param name="Bit">Bit number.</param>
/// <param name="IsSet">The bit is set.</param>
public sealed record GpioValueReply(GpioPort Port, byte Bit, bool IsSet)
{
    /// <summary>Parse a GPIO value reply.</summary>
    /// <param name="frame">Frame from <see cref="QuanshengStreamParser"/>.</param>
    /// <param name="reply">The parsed reply on success.</param>
    /// <returns><see langword="true"/> if the frame is a complete GPIO value reply with a port field 0..5.</returns>
    public static bool TryParse(InboundFrame frame, [NotNullWhen(true)] out GpioValueReply? reply)
    {
        ArgumentNullException.ThrowIfNull(frame);
        reply = null;
        var p = frame.Payload.Span;
        if (frame.RawId != (ushort)QuanshengReplyId.GpioValue || p.Length < 6 || p[4] > 5)
        {
            return false;
        }

        bool isSet = p[4] < 3;
        reply = new GpioValueReply((GpioPort)(isSet ? p[4] : p[4] - 3), p[5], isSet);
        return true;
    }
}
