// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from aioc-util (https://github.com/hrafnkelle/aioc-util, commit e9f50d8, aioc-util.py),
// Copyright (c) 2025 Hrafnkell Eiríksson, and from the AIOC firmware (https://github.com/skuep/AIOC, commit 159895a,
// stm32/aioc-fw/Src/usb_hid.c), Copyright (c) 2022 Simon Kueppers, both under the MIT license:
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
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: Command flags translated to a C# enum.

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>
/// Control bits of an AIOC set-feature report. The firmware applies them in the order Defaults, Recall, WriteStrobe,
/// Store, Reboot, then latches the address for the next get-feature report.
/// </summary>
[Flags]
public enum AiocCommand : byte
{
    /// <summary>Only latch the address (a register read).</summary>
    None = 0x00,

    /// <summary>Write the value to the register.</summary>
    WriteStrobe = 0x01,

    /// <summary>Load the firmware defaults into the registers (not into flash).</summary>
    Defaults = 0x10,

    /// <summary>Reboot the AIOC. Defined for completeness; aioc-k5-remote never sends it.</summary>
    Reboot = 0x20,

    /// <summary>Reload the registers from flash. Defined for completeness; aioc-k5-remote never sends it.</summary>
    Recall = 0x40,

    /// <summary>Store the registers to flash.</summary>
    Store = 0x80,
}
