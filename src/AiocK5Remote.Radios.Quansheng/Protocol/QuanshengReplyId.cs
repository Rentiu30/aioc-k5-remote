// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from QuanshengDock by nicsure ("code by -nicsure- 2024"),
// https://github.com/nicsure/QuanshengDock, commit 103acd3, file QuanshengDock/Serial/Packet.cs, GPL-2.0.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-11-30: reply constants (ImHere, ReadEepromReply, ScanReply, RegisterInfo, GPIOInfo) turned into an enum of radio->PC reply IDs and renamed; RssiInfo not included.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: WriteEepromReply now included as EepromWritten.

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>Radio-to-PC reply IDs understood by aioc-k5-remote.</summary>
public enum QuanshengReplyId : ushort
{
    /// <summary>Version information, answer to <see cref="QuanshengCommandId.Hello"/>.</summary>
    Version = 0x0515,

    /// <summary>EEPROM data, answer to <see cref="QuanshengCommandId.ReadEeprom"/>.</summary>
    EepromData = 0x051C,

    /// <summary>
    /// EEPROM write acknowledgement, answer to <see cref="QuanshengCommandId.WriteEeprom"/>. The firmware always sends
    /// it, also when it skipped the write, so only a read-back proves that the bytes were stored.
    /// </summary>
    EepromWritten = 0x051E,

    /// <summary>One block of spectrum sweep signal levels.</summary>
    SpectrumData = 0x0908,

    /// <summary>One register value, answer to <see cref="QuanshengCommandId.ReadRegisters"/>.</summary>
    RegisterValue = 0x0951,

    /// <summary>One GPIO bit state, answer to <see cref="QuanshengCommandId.ReadGpio"/>.</summary>
    GpioValue = 0x0961,
}
