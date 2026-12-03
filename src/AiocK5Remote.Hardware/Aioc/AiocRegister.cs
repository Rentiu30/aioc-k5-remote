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
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: register map translated from Python/C to a C# enum, INFO_AIOC0 added.

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>Addresses of the AIOC settings registers (firmware 1.3 and later), read and written over USB HID.</summary>
/// <remarks>Addresses at and above <see cref="AiocRegisters.ReadOnlyStart"/> are read-only status registers.</remarks>
public enum AiocRegister : byte
{
    /// <summary>Magic number <c>"AIOC"</c> (little-endian <c>0x434F4941</c>); marks valid settings.</summary>
    Magic = 0x00,

    /// <summary>USB vendor id (bits 0..15) and product id (bits 16..31).</summary>
    UsbId = 0x08,

    /// <summary>Sources of the PTT1 output (<see cref="AiocPttSource"/>).</summary>
    AiocIomux0 = 0x24,

    /// <summary>Sources of the PTT2 output (<see cref="AiocPttSource"/>).</summary>
    AiocIomux1 = 0x25,

    /// <summary>Source of CM108 button 1, volume up (<see cref="AiocButtonSource"/>).</summary>
    Cm108Iomux0 = 0x44,

    /// <summary>Source of CM108 button 2, volume down (<see cref="AiocButtonSource"/>).</summary>
    Cm108Iomux1 = 0x45,

    /// <summary>Source of CM108 button 3, playback mute (<see cref="AiocButtonSource"/>).</summary>
    Cm108Iomux2 = 0x46,

    /// <summary>Source of CM108 button 4, record mute (<see cref="AiocButtonSource"/>).</summary>
    Cm108Iomux3 = 0x47,

    /// <summary>Serial control: PTT forced off while sending (bits 8..11), RX ignored while keyed (bits 16..19).</summary>
    SerialCtrl = 0x60,

    /// <summary>Source of the serial DCD signal.</summary>
    SerialIomux0 = 0x64,

    /// <summary>Source of the serial DSR signal.</summary>
    SerialIomux1 = 0x65,

    /// <summary>Source of the serial RI signal.</summary>
    SerialIomux2 = 0x66,

    /// <summary>Source of the serial BREAK signal.</summary>
    SerialIomux3 = 0x67,

    /// <summary>Audio RX settings: RX gain in bits 16..19 (hardware 1.2 and later).</summary>
    AudioRx = 0x72,

    /// <summary>Audio TX settings: TX boost (line level) in bit 8 (hardware 1.2 and later).</summary>
    AudioTx = 0x78,

    /// <summary>Virtual PTT threshold level (bits 0..15).</summary>
    VpttLvlCtrl = 0x82,

    /// <summary>Virtual PTT trailing time-out in milliseconds, 12.4 fixed point.</summary>
    VpttTimCtrl = 0x84,

    /// <summary>Virtual COS threshold level (bits 0..15).</summary>
    VcosLvlCtrl = 0x92,

    /// <summary>Virtual COS trailing time-out in milliseconds, 12.4 fixed point (bits 0..15).</summary>
    VcosTimCtrl = 0x94,

    /// <summary>Fox hunt: interval in seconds (bits 0..7, 0 = off), Morse speed in WPM (8..15), volume (16..31).</summary>
    FoxhuntCtrl = 0xA0,

    /// <summary>Fox hunt message characters 0..3.</summary>
    FoxhuntMsg0 = 0xA2,

    /// <summary>Fox hunt message characters 4..7.</summary>
    FoxhuntMsg1 = 0xA3,

    /// <summary>Fox hunt message characters 8..11.</summary>
    FoxhuntMsg2 = 0xA4,

    /// <summary>Fox hunt message characters 12..15.</summary>
    FoxhuntMsg3 = 0xA5,

    /// <summary>Read-only status: PTT1 state (bit 16), PTT2 state (bit 17), VPTT state (bit 24), VCOS state (bit 28).</summary>
    InfoAioc0 = 0xC0,
}

/// <summary>Helpers for <see cref="AiocRegister"/>.</summary>
public static class AiocRegisters
{
    /// <summary>The first read-only address (<c>SETTINGS_REGMAP_READONLYADDR</c>).</summary>
    public const byte ReadOnlyStart = 0xC0;

    /// <summary>The <see cref="AiocRegister.Magic"/> value of valid settings: ASCII <c>"AIOC"</c>, little-endian.</summary>
    public const uint MagicValue = 0x434F4941;

    /// <summary>Gets every known register, in address order.</summary>
    public static IReadOnlyList<AiocRegister> All { get; } = [.. Enum.GetValues<AiocRegister>().Order()];

    /// <summary>Tell whether a register can be written.</summary>
    /// <param name="register">The register.</param>
    /// <returns><see langword="true"/> below <see cref="ReadOnlyStart"/>.</returns>
    public static bool IsWritable(AiocRegister register) => (byte)register < ReadOnlyStart;
}
