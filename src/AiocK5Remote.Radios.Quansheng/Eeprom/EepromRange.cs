// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>A named byte range of the radio EEPROM.</summary>
/// <param name="Start">First byte offset.</param>
/// <param name="End">Offset after the last byte (exclusive).</param>
/// <param name="Name">Human-readable name used in error messages.</param>
public readonly record struct EepromRange(int Start, int End, string Name)
{
    /// <summary>Gets the number of bytes in the range.</summary>
    public int Length => End - Start;

    /// <summary>Check whether a byte offset lies inside the range.</summary>
    /// <param name="offset">Byte offset.</param>
    /// <returns><see langword="true"/> if <c>Start &lt;= offset &lt; End</c>.</returns>
    public bool Contains(int offset) => offset >= Start && offset < End;

    /// <summary>Check whether a whole span lies inside the range.</summary>
    /// <param name="offset">First byte of the span.</param>
    /// <param name="length">Length of the span; must be positive.</param>
    /// <returns><see langword="true"/> if <c>[offset, offset + length)</c> is inside the range.</returns>
    public bool Contains(int offset, int length) => length > 0 && offset >= Start && (long)offset + length <= End;

    /// <summary>Check whether a span shares at least one byte with the range.</summary>
    /// <param name="offset">First byte of the span.</param>
    /// <param name="length">Length of the span; must be positive.</param>
    /// <returns><see langword="true"/> if <c>[offset, offset + length)</c> overlaps the range.</returns>
    public bool Overlaps(int offset, int length) => length > 0 && offset < End && (long)offset + length > Start;

    /// <summary>Format the range as <c>Name [0xSSSS-0xEEEE]</c> (inclusive end).</summary>
    /// <returns>The text.</returns>
    public override string ToString() => $"{Name} [0x{Start:X4}-0x{End - 1:X4}]";
}
