// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from aioc-util (https://github.com/hrafnkelle/aioc-util, commit e9f50d8, aioc-util.py),
// Copyright (c) 2025 Hrafnkell Eiríksson, and from the AIOC firmware (https://github.com/skuep/AIOC, commit 159895a,
// stm32/aioc-fw/Src/settings.h), Copyright (c) 2022 Simon Kueppers, both under the MIT license:
//
//   Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
//   documentation files (the "Software"), to deal in the Software without restriction, including without limitation
//   the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and
//   to permit persons to whom the Software is furnished to do so, subject to the following conditions:
//
//   The above copyright notice and this permission notice shall be included in all copies or substantial portions
//   of the Software.
//
//   THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO
//   THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
//   AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
//   CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
//   IN THE SOFTWARE.
//
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: PTTSource flags translated to a C# enum; upstream names kept for display.

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>
/// Signals that can drive an AIOC PTT output (registers <see cref="AiocRegister.AiocIomux0"/> and
/// <see cref="AiocRegister.AiocIomux1"/>). Several sources can be combined; any active one keys the output.
/// </summary>
[Flags]
public enum AiocPttSource : uint
{
    /// <summary>No source: the output never keys.</summary>
    None = 0x00000000,

    /// <summary>CM108-compatible HID GPIO 1.</summary>
    Cm108Gpio1 = 0x00000001,

    /// <summary>CM108-compatible HID GPIO 2.</summary>
    Cm108Gpio2 = 0x00000002,

    /// <summary>CM108-compatible HID GPIO 3.</summary>
    Cm108Gpio3 = 0x00000004,

    /// <summary>CM108-compatible HID GPIO 4.</summary>
    Cm108Gpio4 = 0x00000008,

    /// <summary>Serial DTR asserted.</summary>
    SerialDtr = 0x00000100,

    /// <summary>Serial RTS asserted.</summary>
    SerialRts = 0x00000200,

    /// <summary>Serial DTR asserted and RTS not asserted.</summary>
    SerialDtrNRts = 0x00000400,

    /// <summary>Serial DTR not asserted and RTS asserted.</summary>
    SerialNDtrRts = 0x00000800,

    /// <summary>Virtual PTT: keys on audio played to the AIOC (it transmits on its own).</summary>
    Vptt = 0x00001000,
}

/// <summary>Names and parsing of <see cref="AiocPttSource"/> and <see cref="AiocButtonSource"/> in the aioc-util style.</summary>
public static class AiocSourceNames
{
    private static readonly (AiocPttSource Flag, string Name)[] PttNames =
    [
        (AiocPttSource.Cm108Gpio1, "CM108GPIO1"),
        (AiocPttSource.Cm108Gpio2, "CM108GPIO2"),
        (AiocPttSource.Cm108Gpio3, "CM108GPIO3"),
        (AiocPttSource.Cm108Gpio4, "CM108GPIO4"),
        (AiocPttSource.SerialDtr, "SERIALDTR"),
        (AiocPttSource.SerialRts, "SERIALRTS"),
        (AiocPttSource.SerialDtrNRts, "SERIALDTRNRTS"),
        (AiocPttSource.SerialNDtrRts, "SERIALNDTRRTS"),
        (AiocPttSource.Vptt, "VPTT"),
    ];

    private static readonly (AiocButtonSource Flag, string Name)[] ButtonNames =
    [
        (AiocButtonSource.In1, "IN1"),
        (AiocButtonSource.In2, "IN2"),
        (AiocButtonSource.Vcos, "VCOS"),
    ];

    /// <summary>Gets the defined PTT source bits with their upstream names, in bit order.</summary>
    public static IReadOnlyList<(AiocPttSource Flag, string Name)> PttSources => PttNames;

    /// <summary>Gets the defined button source bits with their upstream names, in bit order.</summary>
    public static IReadOnlyList<(AiocButtonSource Flag, string Name)> ButtonSources => ButtonNames;

    /// <summary>Format a PTT source set like aioc-util (<c>CM108GPIO3|SERIALDTRNRTS</c>, <c>NONE</c>).</summary>
    /// <param name="source">The set of sources; undefined bits are shown in hex.</param>
    /// <returns>The names joined by <c>|</c>.</returns>
    public static string Format(AiocPttSource source) => Format((uint)source, PttNames.Select(n => ((uint)n.Flag, n.Name)));

    /// <summary>Format a button source set like aioc-util (<c>IN2</c>, <c>VCOS</c>, <c>NONE</c>).</summary>
    /// <param name="source">The set of sources; undefined bits are shown in hex.</param>
    /// <returns>The names joined by <c>|</c>.</returns>
    public static string Format(AiocButtonSource source) => Format((uint)source, ButtonNames.Select(n => ((uint)n.Flag, n.Name)));

    /// <summary>Parse a PTT source set written like aioc-util (<c>CM108GPIO3|SERIALDTRNRTS</c>, <c>NONE</c>; case-insensitive).</summary>
    /// <param name="text">The names joined by <c>|</c>.</param>
    /// <param name="source">The parsed set.</param>
    /// <returns><see langword="false"/> when a name is unknown.</returns>
    public static bool TryParse(string? text, out AiocPttSource source)
    {
        var ok = TryParse(text, PttNames.Select(n => ((uint)n.Flag, n.Name)), out var value);
        source = (AiocPttSource)value;
        return ok;
    }

    /// <summary>Parse a button source set written like aioc-util (<c>IN2</c>, <c>VCOS</c>, <c>NONE</c>; case-insensitive).</summary>
    /// <param name="text">The names joined by <c>|</c>.</param>
    /// <param name="source">The parsed set.</param>
    /// <returns><see langword="false"/> when a name is unknown.</returns>
    public static bool TryParse(string? text, out AiocButtonSource source)
    {
        var ok = TryParse(text, ButtonNames.Select(n => ((uint)n.Flag, n.Name)), out var value);
        source = (AiocButtonSource)value;
        return ok;
    }

    private static bool TryParse(string? text, IEnumerable<(uint Flag, string Name)> names, out uint value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var known = names.ToList();
        foreach (var part in text.Split('|', StringSplitOptions.TrimEntries))
        {
            if (string.Equals(part, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var match = known.FindIndex(n => string.Equals(n.Name, part, StringComparison.OrdinalIgnoreCase));
            if (match < 0)
            {
                value = 0;
                return false;
            }

            value |= known[match].Flag;
        }

        return true;
    }

    private static string Format(uint value, IEnumerable<(uint Flag, string Name)> names)
    {
        if (value == 0)
        {
            return "NONE";
        }

        var parts = new List<string>();
        uint known = 0;
        foreach (var (flag, name) in names)
        {
            known |= flag;
            if ((value & flag) != 0)
            {
                parts.Add(name);
            }
        }

        if ((value & ~known) != 0)
        {
            parts.Add($"0x{value & ~known:X8}");
        }

        return string.Join('|', parts);
    }
}
