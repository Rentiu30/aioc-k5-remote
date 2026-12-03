// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Collections.ObjectModel;
using System.Globalization;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>
/// The firmware option tables a channel refers to by index, re-typed as facts from the QuanshengDock firmware
/// 0.32.21q source: CTCSS and DCS codes (<c>dcs.c:24-46</c>), steps (<c>frequencies.c:66-93</c>) and scrambler labels
/// (<c>ui/menu.c:327-340</c>).
/// </summary>
public static class QuanshengChannelOptions
{
    /// <summary>Number of CTCSS tones (<c>CTCSS_Options[50]</c>).</summary>
    public const int CtcssCount = 50;

    /// <summary>Number of DCS codes (<c>DCS_Options[104]</c>).</summary>
    public const int DcsCount = 104;

    /// <summary>Number of steps (<c>STEP_N_ELEM</c>, <c>frequencies.h</c>).</summary>
    public const int StepCount = 24;

    /// <summary>Step index the firmware falls back to (<c>STEP_12_5kHz</c>, <c>radio.c:229-230</c>).</summary>
    public const int DefaultStepIndex = 4;

    /// <summary>Highest scrambler value (<c>ARRAY_SIZE(gSubMenu_SCRAMBLER) - 1</c>, <c>radio.c:235</c>).</summary>
    public const int MaxScrambler = 10;

    /// <summary>Gets the CTCSS tones in 0.1 Hz units, in firmware index order (<c>dcs.c:24-30</c>).</summary>
    public static IReadOnlyList<int> CtcssTenthsHz { get; } = new ReadOnlyCollection<int>(
    [
        670, 693, 719, 744, 770, 797, 825, 854, 885, 915,
        948, 974, 1000, 1035, 1072, 1109, 1148, 1188, 1230, 1273,
        1318, 1365, 1413, 1462, 1514, 1567, 1598, 1622, 1655, 1679,
        1713, 1738, 1773, 1799, 1835, 1862, 1899, 1928, 1966, 1995,
        2035, 2065, 2107, 2181, 2257, 2291, 2336, 2418, 2503, 2541,
    ]);

    /// <summary>Gets the DCS codes as binary values, in firmware index order (<c>dcs.c:32-46</c>); written in octal as D023 etc.</summary>
    public static IReadOnlyList<int> DcsCodes { get; } = new ReadOnlyCollection<int>(
    [
        0x013, 0x015, 0x016, 0x019, 0x01A, 0x01E, 0x023, 0x027,
        0x029, 0x02B, 0x02C, 0x035, 0x039, 0x03A, 0x03B, 0x03C,
        0x04C, 0x04D, 0x04E, 0x052, 0x055, 0x059, 0x05A, 0x05C,
        0x063, 0x065, 0x06A, 0x06D, 0x06E, 0x072, 0x075, 0x07A,
        0x07C, 0x085, 0x08A, 0x093, 0x095, 0x096, 0x0A3, 0x0A4,
        0x0A5, 0x0A6, 0x0A9, 0x0AA, 0x0AD, 0x0B1, 0x0B3, 0x0B5,
        0x0B6, 0x0B9, 0x0BC, 0x0C6, 0x0C9, 0x0CD, 0x0D5, 0x0D9,
        0x0DA, 0x0E3, 0x0E6, 0x0E9, 0x0EE, 0x0F4, 0x0F5, 0x0F9,
        0x109, 0x10A, 0x10B, 0x113, 0x119, 0x11A, 0x125, 0x126,
        0x12A, 0x12C, 0x12D, 0x132, 0x134, 0x135, 0x136, 0x143,
        0x146, 0x14E, 0x153, 0x156, 0x15A, 0x166, 0x175, 0x186,
        0x18A, 0x194, 0x197, 0x199, 0x19A, 0x1AC, 0x1B2, 0x1B4,
        0x1C3, 0x1CA, 0x1D3, 0x1D9, 0x1DA, 0x1DC, 0x1E3, 0x1EC,
    ]);

    /// <summary>Gets the step sizes in 10 Hz units, in firmware index order (<c>gStepFrequencyTable</c>, <c>frequencies.c:66-93</c>).</summary>
    public static IReadOnlyList<int> Steps10Hz { get; } = new ReadOnlyCollection<int>(
    [
        250, 500, 625, 1000, 1250, 2500, 833,
        1, 5, 10, 25, 50, 100, 125, 900, 1500, 2000, 3000, 5000, 10000, 12500, 20000, 25000, 50000,
    ]);

    /// <summary>Gets the step indices sorted by size, the order of the radio's Step menu (<c>StepSortedIndexes</c>, <c>frequencies.c:96-100</c>).</summary>
    public static IReadOnlyList<int> StepIndicesBySize { get; } = new ReadOnlyCollection<int>(
        [7, 8, 9, 10, 11, 12, 13, 0, 1, 2, 6, 14, 3, 4, 15, 16, 5, 17, 18, 19, 20, 21, 22, 23]);

    /// <summary>Gets the scrambler labels by value (<c>gSubMenu_SCRAMBLER</c>, <c>ui/menu.c:327-340</c>).</summary>
    public static IReadOnlyList<string> ScramblerLabels { get; } = new ReadOnlyCollection<string>(
        ["OFF", "2600Hz", "2700Hz", "2800Hz", "2900Hz", "3000Hz", "3100Hz", "3200Hz", "3300Hz", "3400Hz", "3500Hz"]);

    /// <summary>Format a CTCSS tone like the CSV files, for example <c>88.5</c>.</summary>
    /// <param name="index">Index 0..49.</param>
    /// <returns>The tone in Hz with one decimal.</returns>
    public static string CtcssLabel(int index)
    {
        int t = CtcssTenthsHz[index];
        return string.Create(CultureInfo.InvariantCulture, $"{t / 10}.{t % 10}");
    }

    /// <summary>Find the index of a CTCSS tone.</summary>
    /// <param name="tenthsHz">Tone in 0.1 Hz units.</param>
    /// <returns>The index, or -1.</returns>
    public static int CtcssIndexOf(int tenthsHz)
    {
        for (int i = 0; i < CtcssCount; i++)
        {
            if (CtcssTenthsHz[i] == tenthsHz)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Format a DCS code as its three octal digits, for example <c>023</c> (<c>ui/menu.c</c> <c>"D%03oN"</c>).</summary>
    /// <param name="index">Index 0..103.</param>
    /// <returns>The octal text.</returns>
    public static string DcsOctalText(int index) => Convert.ToString(DcsCodes[index], 8).PadLeft(3, '0');

    /// <summary>Find the index of a DCS code given as three octal digits.</summary>
    /// <param name="octal">Octal digits, for example <c>023</c>.</param>
    /// <returns>The index, or -1.</returns>
    public static int DcsIndexOfOctalText(string octal)
    {
        for (int i = 0; i < DcsCount; i++)
        {
            if (string.Equals(DcsOctalText(i), octal, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Format a step as kHz without trailing zeros, for example <c>12.5</c> or <c>8.33</c>.</summary>
    /// <param name="index">Step index 0..23.</param>
    /// <returns>The step in kHz.</returns>
    public static string StepKHzText(int index) =>
        (Steps10Hz[index] / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Find the step index for a step given in kHz.</summary>
    /// <param name="kHz">Step in kHz, for example 12.5.</param>
    /// <returns>The index, or -1.</returns>
    public static int StepIndexOfKHz(decimal kHz)
    {
        for (int i = 0; i < StepCount; i++)
        {
            if (Steps10Hz[i] == kHz * 100)
            {
                return i;
            }
        }

        return -1;
    }
}

/// <summary>
/// The RX band table of the firmware built with <c>ENABLE_WIDE_RX</c> (<c>frequencies.c:30-46</c>) and its frequency
/// checks, in 10 Hz units.
/// </summary>
public static class QuanshengBands
{
    /// <summary>Number of bands (<c>BAND_N_ELEM</c>).</summary>
    public const int Count = 7;

    /// <summary>Lowest frequency of the band table (band 1 lower = <c>BX4819_band1_lower</c>, 18 MHz).</summary>
    public const uint Lowest10Hz = 1_800_000;

    /// <summary>Highest frequency of the band table (band 7 upper, 1300 MHz).</summary>
    public const uint Highest10Hz = 130_000_000;

    /// <summary>First frequency of the BK4819 gap (<c>BX4819_band1.upper</c>, 630 MHz).</summary>
    public const uint GapStart10Hz = 63_000_000;

    /// <summary>First frequency after the BK4819 gap (<c>BX4819_band2.lower</c>, 840 MHz).</summary>
    public const uint GapEnd10Hz = 84_000_000;

    /// <summary>Gets the lower limit of each band (<c>frequencyBandTable[].lower</c>).</summary>
    public static IReadOnlyList<uint> Lower10Hz { get; } = new ReadOnlyCollection<uint>(
        [1_800_000, 10_800_000, 13_700_000, 17_400_000, 35_000_000, 40_000_000, 47_000_000]);

    /// <summary>Gets the upper limit of each band (<c>frequencyBandTable[].upper</c>).</summary>
    public static IReadOnlyList<uint> Upper10Hz { get; } = new ReadOnlyCollection<uint>(
        [10_800_000, 13_700_000, 17_400_000, 35_000_000, 40_000_000, 47_000_000, 130_000_000]);

    /// <summary>The band of a frequency: the highest band whose lower limit it reaches (<c>FREQUENCY_GetBand</c>, <c>frequencies.c:118-125</c>).</summary>
    /// <param name="frequency10Hz">Frequency in 10 Hz units.</param>
    /// <returns>Band index 0..6.</returns>
    public static int GetBand(uint frequency10Hz)
    {
        for (int band = Count - 1; band >= 0; band--)
        {
            if (frequency10Hz >= Lower10Hz[band])
            {
                return band;
            }
        }

        return 0;
    }

    /// <summary>Check a frequency like <c>RX_freq_check</c> (<c>frequencies.c:239-250</c>): inside the table and not in the BK4819 gap.</summary>
    /// <param name="frequency10Hz">Frequency in 10 Hz units.</param>
    /// <returns><see langword="true"/> when the radio can tune it.</returns>
    public static bool IsTunable(long frequency10Hz) =>
        frequency10Hz >= Lowest10Hz && frequency10Hz <= Highest10Hz
        && !(frequency10Hz >= GapStart10Hz && frequency10Hz < GapEnd10Hz);

    /// <summary>Format a frequency as MHz with five decimals, for example <c>145.50000</c>.</summary>
    /// <param name="frequency10Hz">Frequency in 10 Hz units.</param>
    /// <returns>The text.</returns>
    public static string FormatMHz(long frequency10Hz) =>
        (frequency10Hz / 100_000m).ToString("0.00000", CultureInfo.InvariantCulture);
}
