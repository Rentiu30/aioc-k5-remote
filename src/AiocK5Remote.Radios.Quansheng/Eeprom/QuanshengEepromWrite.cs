// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>
/// One contiguous run of bytes to write: 8-byte aligned, a multiple of 8 bytes long and inside one of
/// <see cref="QuanshengEepromMap.WritableRanges"/>. It may be longer than one frame; the session splits it.
/// </summary>
/// <param name="Offset">EEPROM offset of the first byte.</param>
/// <param name="Data">The bytes to write.</param>
public sealed record QuanshengEepromWrite(int Offset, ReadOnlyMemory<byte> Data);

/// <summary>Outcome of <see cref="QuanshengEepromSession.WriteAsync"/>.</summary>
/// <param name="Verified">Every chunk was written, read back and found equal.</param>
/// <param name="VerifiedChunks">The chunks read back equal, in write order (named after their writable region).</param>
/// <param name="FailedOffset">Start of the chunk that failed (mismatch or read-back failure), or <see langword="null"/>.</param>
/// <param name="Expected">The bytes sent for the failed chunk, or <see langword="null"/>.</param>
/// <param name="Actual">The bytes read back for the failed chunk, or <see langword="null"/> when the read failed.</param>
/// <param name="Error">Why the write stopped, or <see langword="null"/> when verified.</param>
public sealed record QuanshengEepromWriteResult(
    bool Verified,
    IReadOnlyList<EepromRange> VerifiedChunks,
    int? FailedOffset,
    byte[]? Expected,
    byte[]? Actual,
    string? Error);
