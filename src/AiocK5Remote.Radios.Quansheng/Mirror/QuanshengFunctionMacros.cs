// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Radios;
using AiocK5Remote.Radios.Quansheng.Protocol;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>One key of a <see cref="QuanshengFunctionMacro"/>: held, then released.</summary>
/// <param name="Key">The key to hold.</param>
/// <param name="LongPress">
/// Hold for <see cref="QuanshengMirrorOptions.LongPressDuration"/> instead of
/// <see cref="QuanshengMirrorOptions.KeyPressDuration"/>.
/// </param>
public sealed record QuanshengMacroStep(QuanshengKey Key, bool LongPress = false);

/// <summary>A UV-K5 function reached by a key sequence (for example F then 1 for BAND).</summary>
/// <param name="Function">Identifier, label and description.</param>
/// <param name="Steps">The keys, in order; <see cref="QuanshengMirrorOptions.FunctionKeyGap"/> passes between two steps.</param>
public sealed record QuanshengFunctionMacro(RadioFunction Function, IReadOnlyList<QuanshengMacroStep> Steps);

/// <summary>
/// The one-click F-functions of the UV-K5 (QuanshengDock firmware), in display order.
/// </summary>
/// <remarks>
/// F+7 (VOX) is deliberately absent: radio-side VOX keys the transmitter on audio without passing the TX guard, so
/// aioc-k5-remote never switches it on. F+5 is absent too: QuanshengDock 0.32.21q is built with NOAA and the spectrum
/// view compiled out (<c>ENABLE_NOAA=0</c>, <c>ENABLE_SPECTRUM=0</c>), so F then 5 only beeps (a long press of 5
/// toggles the scan list, which is not an F-function). No macro presses <see cref="QuanshengKey.Key5"/>,
/// <see cref="QuanshengKey.Key7"/> or <see cref="QuanshengKey.Ptt"/>. The scan is the long press of * without F
/// (<c>ACTION_Scan</c>, <c>app/main.c:598-607</c>): a channel scan in MR, a frequency scan in VFO; F then * is the
/// CTCSS/DCS code scanner (<c>app/main.c:639-655</c>).
/// </remarks>
public static class QuanshengFunctionMacros
{
    /// <summary>Gets every macro, in display order.</summary>
    public static IReadOnlyList<QuanshengFunctionMacro> All { get; } =
    [
        FPlus("band", "BAND", "F+1: switch the band of the active VFO.", QuanshengKey.Key1),
        FPlus("ab", "A/B", "F+2: swap the main VFO (A/B).", QuanshengKey.Key2),
        FPlus("vfo-mr", "VFO/MR", "F+3: toggle VFO and memory mode.", QuanshengKey.Key3),
        FPlus("fc", "FC", "F+4: frequency counter (scan the frequency of a nearby transmitter).", QuanshengKey.Key4),
        FPlus("power", "H/M/L", "F+6: cycle the transmit power (high, medium, low).", QuanshengKey.Key6),
        FPlus("reverse", "REV", "F+8: reverse the repeater offset.", QuanshengKey.Key8),
        FPlus("call", "CALL", "F+9: recall the call channel.", QuanshengKey.Key9),
        FPlus("fm", "FM", "F+0: FM broadcast radio.", QuanshengKey.Key0),
        new(
            new RadioFunction("scan", "SCAN", "Long press *: start the scan (channels in MR, frequencies in VFO); EXIT stops it."),
            [new QuanshengMacroStep(QuanshengKey.Star, LongPress: true)]),
        FPlus("code-scan", "CODE SCAN", "F+*: CTCSS/DCS code scanner; EXIT leaves it.", QuanshengKey.Star),
        new(
            new RadioFunction("lock", "LOCK", "Long press F: lock or unlock the keypad."),
            [new QuanshengMacroStep(QuanshengKey.F, LongPress: true)]),
    ];

    /// <summary>Gets the functions of <see cref="All"/>, in display order.</summary>
    public static IReadOnlyList<RadioFunction> Functions { get; } = [.. All.Select(macro => macro.Function)];

    /// <summary>Find a macro by its function identifier.</summary>
    /// <param name="id">The function identifier.</param>
    /// <param name="macro">The macro, when found.</param>
    /// <returns><see langword="true"/> if a macro with that identifier exists.</returns>
    public static bool TryGet(string id, out QuanshengFunctionMacro macro)
    {
        ArgumentNullException.ThrowIfNull(id);
        foreach (var candidate in All)
        {
            if (string.Equals(candidate.Function.Id, id, StringComparison.Ordinal))
            {
                macro = candidate;
                return true;
            }
        }

        macro = null!;
        return false;
    }

    private static QuanshengFunctionMacro FPlus(string id, string label, string description, QuanshengKey key) =>
        new(new RadioFunction(id, label, description), [new QuanshengMacroStep(QuanshengKey.F), new QuanshengMacroStep(key)]);
}
