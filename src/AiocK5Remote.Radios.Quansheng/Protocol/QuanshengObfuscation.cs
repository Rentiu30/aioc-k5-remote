// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from QuanshengDock by nicsure ("code by -nicsure- 2024"),
// https://github.com/nicsure/QuanshengDock, commit 103acd3, file QuanshengDock/Serial/Comms.cs, GPL-2.0.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-11-29: xor_array and Crypt() extracted into a span-based XOR helper with an explicit key offset.

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>The fixed 16-byte XOR obfuscation used on framed packets in both directions.</summary>
public static class QuanshengObfuscation
{
    private static readonly byte[] KeyBytes =
    [
        0x16, 0x6C, 0x14, 0xE6, 0x2E, 0x91, 0x0D, 0x40, 0x21, 0x35, 0xD5, 0x40, 0x13, 0x03, 0xE9, 0x80,
    ];

    /// <summary>Gets the 16-byte obfuscation key.</summary>
    public static ReadOnlySpan<byte> Key => KeyBytes;

    /// <summary>XOR <paramref name="data"/> in place with the key; byte <c>i</c> uses key index <c>(keyOffset + i) % 16</c>.</summary>
    /// <param name="data">Bytes to obfuscate or de-obfuscate (the operation is its own inverse).</param>
    /// <param name="keyOffset">Key index used for the first byte; must not be negative.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="keyOffset"/> is negative.</exception>
    public static void Apply(Span<byte> data, int keyOffset)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(keyOffset);
        for (int i = 0; i < data.Length; i++)
        {
            data[i] ^= KeyBytes[(keyOffset + i) & 15];
        }
    }
}
