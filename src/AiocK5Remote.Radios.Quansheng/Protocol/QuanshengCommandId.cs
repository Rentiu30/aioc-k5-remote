// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from QuanshengDock by nicsure ("code by -nicsure- 2024"),
// https://github.com/nicsure/QuanshengDock, commit 103acd3, file QuanshengDock/Serial/Packet.cs, GPL-2.0.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-11-29: constants turned into an allow-list enum of PC->radio commands; reset, jet scan and unused IDs removed, XVFO 0x0873-0x0876 added.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: EEPROM write (0x051D) added back, now allow-listed by region (QuanshengEepromMap.WritableRanges).

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>
/// The PC-to-radio commands aioc-k5-remote may send. This is an allow-list: reset (<c>0x05DD</c>) and jet scan
/// (<c>0x0888</c>) are deliberately absent and cannot be encoded. EEPROM writes (<c>0x051D</c>) are limited to the
/// regions in <see cref="Eeprom.QuanshengEepromMap.WritableRanges"/>.
/// </summary>
public enum QuanshengCommandId : ushort
{
    /// <summary>Session start; the radio answers with its version (<see cref="QuanshengReplyId.Version"/>).</summary>
    Hello = 0x0514,

    /// <summary>Read up to 128 EEPROM bytes.</summary>
    ReadEeprom = 0x051B,

    /// <summary>
    /// Write 8-byte EEPROM blocks; only <see cref="QuanshengCommands.WriteEeprom"/> can encode it and only inside
    /// <see cref="Eeprom.QuanshengEepromMap.WritableRanges"/>.
    /// </summary>
    WriteEeprom = 0x051D,

    /// <summary>Simulate a key press, hold or release.</summary>
    KeyPress = 0x0801,

    /// <summary>Start a blocking spectrum sweep.</summary>
    SpectrumStart = 0x0808,

    /// <summary>Re-tune or end a running spectrum sweep.</summary>
    SpectrumAdjust = 0x0809,

    /// <summary>Write BK4819 registers.</summary>
    WriteRegisters = 0x0850,

    /// <summary>Read BK4819 registers.</summary>
    ReadRegisters = 0x0851,

    /// <summary>Set or clear GPIO bits.</summary>
    WriteGpio = 0x0860,

    /// <summary>Read GPIO bits.</summary>
    ReadGpio = 0x0861,

    /// <summary>Enter XVFO (hardware control) mode.</summary>
    XvfoEnter = 0x0870,

    /// <summary>Leave XVFO mode.</summary>
    XvfoExit = 0x0871,

    /// <summary>Set the XVFO demodulation.</summary>
    XvfoSetModulation = 0x0872,

    /// <summary>Turn the backlight on (XVFO only).</summary>
    XvfoBacklightOn = 0x0873,

    /// <summary>Turn the backlight off (XVFO only).</summary>
    XvfoBacklightOff = 0x0874,

    /// <summary>Turn AM transmit emulation on (XVFO only).</summary>
    XvfoAmTxEmulationOn = 0x0875,

    /// <summary>Turn AM transmit emulation off (XVFO only).</summary>
    XvfoAmTxEmulationOff = 0x0876,
}
