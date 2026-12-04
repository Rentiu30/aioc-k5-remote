// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;
using AiocK5Remote.Radios.Quansheng.Eeprom;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>
/// The arithmetic the QuanshengDock firmware 0.32.21q applies to a frequency typed on the keypad or stepped with UP/DOWN,
/// in its 10 Hz units. Pure: no state, no I/O.
/// </summary>
public static class QuanshengFrequencyEntry
{
    /// <summary>The 8.33 kHz aviation step in 10 Hz units (<c>STEP_8_33kHz</c>, <c>frequencies.c:74</c>).</summary>
    public const int AviationStep10Hz = 833;

    /// <summary>The lowest frequency the radio tunes, in Hz (18 MHz, <c>BX4819_band1.lower</c>).</summary>
    public const long LowestHz = QuanshengBands.Lowest10Hz * 10L;

    /// <summary>The highest frequency the radio tunes, in Hz (1300 MHz).</summary>
    public const long HighestHz = QuanshengBands.Highest10Hz * 10L;

    /// <summary>1 GHz in Hz: from here the radio takes seven kHz digits instead of six (<c>app/main.c:359-372</c>).</summary>
    public const long OneGHz = 1_000_000_000;

    // The middle of the BK4819 gap, (BX4819_band1.upper + BX4819_band2.lower) / 2 (app/main.c:382).
    private const uint GapCentre10Hz = (QuanshengBands.GapStart10Hz + QuanshengBands.GapEnd10Hz) / 2;

    /// <summary>Round a frequency to a step exactly like <c>FREQUENCY_RoundToStep</c> (<c>frequencies.c:147-160</c>).</summary>
    /// <param name="frequency10Hz">The frequency in 10 Hz units.</param>
    /// <param name="step10Hz">The step in 10 Hz units (a value of <see cref="QuanshengChannelOptions.Steps10Hz"/>).</param>
    /// <returns>The rounded frequency.</returns>
    /// <remarks>
    /// Firmware quirks kept on purpose: a step of 10 Hz (1) returns the frequency unchanged; a step of 10 kHz or more
    /// (1000 and up) rounds to half the step, so 12.5 kHz rounds to 6.25 kHz; 8.33 kHz converts the aviation channel
    /// numbering (every 7 kHz inside a 25 kHz block is one 8.33 kHz channel, the third one gets +10 Hz).
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="step10Hz"/> is not positive.</exception>
    public static uint RoundToStep(uint frequency10Hz, int step10Hz)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step10Hz);
        if (step10Hz == AviationStep10Hz)
        {
            uint block = frequency10Hz / 2500 * 2500;
            uint channel = (frequency10Hz - block) / 700;
            return block + (channel * AviationStep10Hz) + (channel == 3 ? 1u : 0u);
        }

        if (step10Hz == 1)
        {
            return frequency10Hz;
        }

        uint step = (uint)step10Hz;
        if (step >= 1000)
        {
            step /= 2;
        }

        return (frequency10Hz + ((step + 1) / 2)) / step * step;
    }

    /// <summary>The band of a frequency (<c>FREQUENCY_GetBand</c>, <c>frequencies.c:118-125</c>).</summary>
    /// <param name="frequency10Hz">The frequency in 10 Hz units.</param>
    /// <returns>The band index 0..6 (the radio shows 1..7, for example <c>F3</c> for 137-174 MHz).</returns>
    public static int BandOf(uint frequency10Hz) => QuanshengBands.GetBand(frequency10Hz);

    /// <summary>Check a receive frequency like <c>RX_freq_check</c> (<c>frequencies.c:239-250</c>).</summary>
    /// <param name="frequency10Hz">The frequency in 10 Hz units.</param>
    /// <returns><see langword="true"/> inside 18-1300 MHz and outside the BK4819 gap 630-840 MHz.</returns>
    public static bool IsValidRx(long frequency10Hz) => QuanshengBands.IsTunable(frequency10Hz);

    /// <summary>
    /// Clamp a typed frequency before rounding, like the digit entry of the main screen (<c>app/main.c:374-389</c>): below
    /// 18 MHz to 18 MHz, inside the BK4819 gap to its nearer edge (630 or 840 MHz), above 1300 MHz to 1300 MHz.
    /// </summary>
    /// <param name="frequency10Hz">The typed frequency in 10 Hz units (the kHz digits times 100).</param>
    /// <returns>The clamped frequency.</returns>
    public static uint ClampEntered(uint frequency10Hz)
    {
        if (frequency10Hz < QuanshengBands.Lowest10Hz)
        {
            return QuanshengBands.Lowest10Hz;
        }

        if (frequency10Hz >= QuanshengBands.GapStart10Hz && frequency10Hz < QuanshengBands.GapEnd10Hz)
        {
            return frequency10Hz < GapCentre10Hz ? QuanshengBands.GapStart10Hz : QuanshengBands.GapEnd10Hz;
        }

        return Math.Min(frequency10Hz, QuanshengBands.Highest10Hz);
    }

    /// <summary>
    /// Clamp a rounded frequency out of the BK4819 gap, like the digit entry after <see cref="RoundToStep"/>
    /// (<c>app/main.c:404-410</c>): below the gap centre to 630 MHz minus one step, above it to 840 MHz.
    /// </summary>
    /// <param name="frequency10Hz">The rounded frequency in 10 Hz units.</param>
    /// <param name="step10Hz">The VFO step in 10 Hz units.</param>
    /// <returns>The frequency, unchanged outside the gap.</returns>
    public static uint ClampRounded(uint frequency10Hz, int step10Hz)
    {
        if (frequency10Hz >= QuanshengBands.GapStart10Hz && frequency10Hz < QuanshengBands.GapEnd10Hz)
        {
            return frequency10Hz < GapCentre10Hz ? QuanshengBands.GapStart10Hz - (uint)step10Hz : QuanshengBands.GapEnd10Hz;
        }

        return frequency10Hz;
    }

    /// <summary>
    /// The frequency one step up or down inside the VFO band, like <c>APP_SetFreqByStepAndLimits</c>
    /// (<c>app/app.c</c>): rounded to the step; at or above the band's upper limit it wraps to the lower limit, below the
    /// lower limit to the last step under the upper limit.
    /// </summary>
    /// <param name="frequency10Hz">The current RX frequency in 10 Hz units.</param>
    /// <param name="direction">+1 for UP, -1 for DOWN.</param>
    /// <param name="step10Hz">The VFO step in 10 Hz units.</param>
    /// <param name="band">The VFO band index 0..6.</param>
    /// <returns>The new frequency; the radio rejects it when <see cref="IsValidRx"/> fails (<c>app/main.c:707-713</c>).</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="band"/> is outside 0..6.</exception>
    public static uint Step(uint frequency10Hz, int direction, int step10Hz, int band)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(band);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(band, QuanshengBands.Count);
        uint lower = QuanshengBands.Lower10Hz[band];
        uint upper = QuanshengBands.Upper10Hz[band];
        long next = (long)frequency10Hz + ((long)direction * step10Hz);
        uint frequency = RoundToStep((uint)Math.Max(next, 0), step10Hz);
        if (frequency >= upper)
        {
            return lower;
        }

        return frequency < lower ? RoundToStep(upper - (uint)step10Hz, step10Hz) : frequency;
    }

    /// <summary>
    /// Parse a frequency typed on the PC keyboard: <c>145.5</c>, <c>145,5</c> or <c>145.50625</c> are MHz (up to five
    /// decimals, the radio's 10 Hz resolution); 4 to 7 digits without a separator and a value of at least 1000 are kHz
    /// (<c>145500</c>); 1 to 3 digits are MHz (<c>433</c>).
    /// </summary>
    /// <param name="text">The text; surrounding spaces are ignored.</param>
    /// <returns>The frequency in Hz, or <see langword="null"/> when the text is none of the forms above.</returns>
    public static long? Parse(string? text)
    {
        string t = (text ?? string.Empty).Trim().Replace(',', '.');
        if (t.Length == 0 || t.Any(c => c is not (>= '0' and <= '9' or '.')))
        {
            return null;
        }

        int dot = t.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0)
        {
            string whole = t[..dot];
            string fraction = t[(dot + 1)..];
            if (whole.Length is < 1 or > 4 || fraction.Length is < 1 or > 5 || fraction.Contains('.', StringComparison.Ordinal))
            {
                return null;
            }

            return (long.Parse(whole, CultureInfo.InvariantCulture) * 1_000_000)
                + long.Parse(fraction.PadRight(6, '0'), CultureInfo.InvariantCulture);
        }

        long value = long.Parse(t, CultureInfo.InvariantCulture);
        if (t.Length <= 3)
        {
            return value * 1_000_000;
        }

        return t.Length <= 7 && value >= 1000 ? value * 1000 : null;
    }

    /// <summary>
    /// Check whether a frequency can be typed on the slot's keypad (<c>app/main.c:359-416</c>, <c>RX_freq_check</c>).
    /// </summary>
    /// <param name="hz">The wanted frequency in Hz.</param>
    /// <param name="currentHz">
    /// The frequency the slot shows now, or <see langword="null"/> when unknown; it decides how many digits the radio
    /// takes (seven from 1 GHz).
    /// </param>
    /// <returns><see langword="null"/> when the frequency can be typed, otherwise the reason as text.</returns>
    public static string? Validate(long hz, long? currentHz)
    {
        if (hz % 10 != 0)
        {
            return "the radio tunes in steps of 10 Hz";
        }

        if (hz < LowestHz || hz > HighestHz)
        {
            return "the radio tunes 18 to 1300 MHz";
        }

        if (hz >= QuanshengBands.GapStart10Hz * 10L && hz < QuanshengBands.GapEnd10Hz * 10L)
        {
            return "the radio cannot tune 630 to 840 MHz";
        }

        if (hz >= OneGHz && (currentHz ?? 0) < OneGHz)
        {
            return "1 GHz and more can be typed only while the slot already shows 1 GHz or more (the radio takes six digits below)";
        }

        return null;
    }

    /// <summary>
    /// The keypad digits that make the slot show a frequency (<c>app/main.c:359-416</c>): six kHz digits, or seven while
    /// the slot shows 1 GHz or more. The radio clamps the value and rounds it to the step of the VFO of the new band
    /// (<see cref="RoundToStep"/>), so with a known step the kHz value is chosen (rounded down or up) whose rounded result is
    /// the target.
    /// </summary>
    /// <param name="targetHz">The wanted frequency in Hz (checked with <see cref="Validate"/> first).</param>
    /// <param name="currentHz">The frequency the slot shows now, or <see langword="null"/> when unknown.</param>
    /// <param name="step10Hz">The step of the target band's VFO in 10 Hz units, or <see langword="null"/> when unknown.</param>
    /// <returns>The digits and the frequency the radio will show.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="targetHz"/> is not a valid entry, or the step is not positive.</exception>
    public static QuanshengDigitEntry Digits(long targetHz, long? currentHz, int? step10Hz)
    {
        if (Validate(targetHz, currentHz) is { } reason)
        {
            throw new ArgumentOutOfRangeException(nameof(targetHz), targetHz, reason);
        }

        if (step10Hz is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(step10Hz), step10Hz, "The step must be positive.");
        }

        int width = (currentHz ?? 0) >= OneGHz ? 7 : 6;
        uint target10 = (uint)(targetHz / 10);
        uint floor = target10 / 100;
        uint ceil = (target10 + 99) / 100;
        if (step10Hz is not { } step)
        {
            // Unknown step: the nearest kHz; the display decides.
            uint nearest = (target10 + 50) / 100;
            return new QuanshengDigitEntry(Format(nearest, width), null, true);
        }

        uint floorResult = Result(floor, step);
        uint ceilResult = Result(ceil, step);
        if (floorResult == target10)
        {
            return new QuanshengDigitEntry(Format(floor, width), floorResult * 10L, true);
        }

        if (ceilResult == target10)
        {
            return new QuanshengDigitEntry(Format(ceil, width), ceilResult * 10L, true);
        }

        bool useFloor = Math.Abs((long)floorResult - target10) <= Math.Abs((long)ceilResult - target10);
        uint kHz = useFloor ? floor : ceil;
        return new QuanshengDigitEntry(Format(kHz, width), (useFloor ? floorResult : ceilResult) * 10L, false);

        static uint Result(uint kHz, int step) =>
            ClampRounded(RoundToStep(ClampEntered(kHz * 100), step), step);

        static string Format(uint kHz, int width) => kHz.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
    }

    /// <summary>The size of a step in Hz (<see cref="QuanshengChannelOptions.Steps10Hz"/>).</summary>
    /// <param name="stepIndex">The step index 0..23 of a channel or VFO record.</param>
    /// <returns>The step in Hz, for example 12500 or 8330.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stepIndex"/> is outside 0..23.</exception>
    public static int StepHz(int stepIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stepIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(stepIndex, QuanshengChannelOptions.StepCount);
        return QuanshengChannelOptions.Steps10Hz[stepIndex] * 10;
    }
}

/// <summary>The keypad digits of a frequency entry (see <see cref="QuanshengFrequencyEntry.Digits"/>).</summary>
/// <param name="Digits">The kHz digits to type, six or seven characters.</param>
/// <param name="PredictedHz">
/// The frequency the radio will show after the last digit, or <see langword="null"/> when the step is unknown.
/// </param>
/// <param name="Exact">
/// Whether the radio will show the wanted frequency; <see langword="false"/> when no kHz value reaches it with this step
/// (<see cref="PredictedHz"/> is then the nearest one it can show).
/// </param>
public sealed record QuanshengDigitEntry(string Digits, long? PredictedHz, bool Exact);
