// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Collections.ObjectModel;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>Turn the difference between two EEPROM images into the write runs <see cref="QuanshengEepromSession.WriteAsync"/> takes.</summary>
public static class QuanshengImageDiff
{
    /// <summary>
    /// Gets the writable ranges in write order: channel data, channel names, channel attributes, then settings. A write
    /// that stops half-way therefore leaves a new channel without its attribute byte, i.e. still empty (invalid) on the
    /// radio, instead of half-valid.
    /// </summary>
    public static IReadOnlyList<EepromRange> WriteOrder { get; } = new ReadOnlyCollection<EepromRange>(
        QuanshengEepromMap.WritableRanges.OrderBy(Rank).ThenBy(r => r.Start).ToArray());

    /// <summary>
    /// Compute the runs: only 8-byte blocks that differ, merged when contiguous, never crossing a writable-range
    /// boundary and at most 128 bytes long, in <see cref="WriteOrder"/>.
    /// </summary>
    /// <param name="current">The image on the radio.</param>
    /// <param name="proposed">The image to write.</param>
    /// <returns>The runs; empty when nothing changed.</returns>
    /// <exception cref="ArgumentException">An image is not 8 KiB, or a byte outside the writable ranges differs.</exception>
    public static IReadOnlyList<QuanshengEepromWrite> Runs(byte[] current, byte[] proposed)
    {
        QuanshengSettingsFields.CheckImage(current);
        QuanshengSettingsFields.CheckImage(proposed);

        for (int i = 0; i < QuanshengEepromMap.Size; i++)
        {
            if (current[i] != proposed[i] && !QuanshengEepromMap.WritableRanges.Any(r => r.Contains(i)))
            {
                throw new ArgumentException($"Byte 0x{i:X4} differs but is not writable: {QuanshengEepromMap.DescribeRange(i)}.", nameof(proposed));
            }
        }

        var runs = new List<QuanshengEepromWrite>();
        foreach (var range in WriteOrder)
        {
            int runStart = -1;
            for (int block = range.Start; block <= range.End; block += QuanshengEepromMap.BlockSize)
            {
                bool changed = block < range.End
                    && !current.AsSpan(block, QuanshengEepromMap.BlockSize).SequenceEqual(proposed.AsSpan(block, QuanshengEepromMap.BlockSize));

                if (runStart >= 0 && (!changed || block - runStart == QuanshengEepromMap.MaxTransferSize))
                {
                    runs.Add(new(runStart, proposed.AsSpan(runStart, block - runStart).ToArray()));
                    runStart = -1;
                }

                if (changed && runStart < 0)
                {
                    runStart = block;
                }
            }
        }

        return runs;
    }

    private static int Rank(EepromRange range) => range.Start switch
    {
        QuanshengEepromMap.ChannelDataStart => 0,
        QuanshengEepromMap.ChannelNamesStart => 1,
        QuanshengEepromMap.ChannelAttributesStart => 2,
        _ => 3,
    };
}
