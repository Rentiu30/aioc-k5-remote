// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from QuanshengDock by nicsure ("code by -nicsure- 2024"),
// https://github.com/nicsure/QuanshengDock, commit 103acd3, file QuanshengDock/Serial/Comms.cs, GPL-2.0.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-11-29: per-byte Crc16() turned into a span-based ushort computation.

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>CRC-16-CCITT as used by the radio: polynomial 0x1021, initial value 0, MSB first, no final XOR (CRC-16/XMODEM).</summary>
public static class Crc16Ccitt
{
    /// <summary>Compute the CRC of <paramref name="data"/>.</summary>
    /// <param name="data">Bytes to checksum.</param>
    /// <returns>The 16-bit CRC.</returns>
    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        int crc = 0;
        foreach (byte b in data)
        {
            crc ^= b << 8;
            for (int i = 0; i < 8; i++)
            {
                crc <<= 1;
                if (crc > 0xFFFF)
                {
                    crc ^= 0x1021;
                    crc &= 0xFFFF;
                }
            }
        }

        return (ushort)crc;
    }
}
