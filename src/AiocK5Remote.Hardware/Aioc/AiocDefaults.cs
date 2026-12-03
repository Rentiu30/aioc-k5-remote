// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from the AIOC firmware (https://github.com/skuep/AIOC, commit 159895a,
// stm32/aioc-fw/Src/settings.h: SETTINGS_REG_*_DEFAULT), Copyright (c) 2022 Simon Kueppers, under the MIT license:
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
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: default macros evaluated into a register table.

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>The register values the AIOC firmware loads on <see cref="AiocCommand.Defaults"/>.</summary>
public static class AiocDefaults
{
    /// <summary>Default USB vendor id (pid.codes).</summary>
    public const ushort UsbVid = 0x1209;

    /// <summary>Default USB product id of the AIOC.</summary>
    public const ushort UsbPid = 0x7388;

    /// <summary>Gets the default value of every writable register in <see cref="AiocRegisters.All"/>.</summary>
    public static IReadOnlyDictionary<AiocRegister, uint> Registers { get; } = new Dictionary<AiocRegister, uint>
    {
        [AiocRegister.Magic] = AiocRegisters.MagicValue,
        [AiocRegister.UsbId] = ((uint)UsbPid << 16) | UsbVid,
        [AiocRegister.AiocIomux0] = (uint)(AiocPttSource.Cm108Gpio3 | AiocPttSource.SerialDtrNRts),
        [AiocRegister.AiocIomux1] = (uint)AiocPttSource.Cm108Gpio4,
        [AiocRegister.Cm108Iomux0] = (uint)AiocButtonSource.In2,
        [AiocRegister.Cm108Iomux1] = (uint)AiocButtonSource.Vcos,
        [AiocRegister.Cm108Iomux2] = 0,
        [AiocRegister.Cm108Iomux3] = 0,
        [AiocRegister.SerialCtrl] = 0x00010100,
        [AiocRegister.SerialIomux0] = (uint)AiocButtonSource.Vcos,
        [AiocRegister.SerialIomux1] = 0,
        [AiocRegister.SerialIomux2] = 0,
        [AiocRegister.SerialIomux3] = 0,
        [AiocRegister.AudioRx] = 0,
        [AiocRegister.AudioTx] = 0,
        [AiocRegister.VpttLvlCtrl] = 16,
        [AiocRegister.VpttTimCtrl] = 20 << 4,
        [AiocRegister.VcosLvlCtrl] = 256,
        [AiocRegister.VcosTimCtrl] = 200 << 4,
        [AiocRegister.FoxhuntCtrl] = (32768u << 16) | (20u << 8),
        [AiocRegister.FoxhuntMsg0] = 0,
        [AiocRegister.FoxhuntMsg1] = 0,
        [AiocRegister.FoxhuntMsg2] = 0,
        [AiocRegister.FoxhuntMsg3] = 0,
    };

    /// <summary>Apply the defaults to a register set, keeping the read-only registers.</summary>
    /// <param name="current">The current registers.</param>
    /// <returns>The registers after <see cref="AiocCommand.Defaults"/>.</returns>
    public static IReadOnlyDictionary<AiocRegister, uint> ApplyTo(IReadOnlyDictionary<AiocRegister, uint> current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var result = new Dictionary<AiocRegister, uint>(current);
        foreach (var (register, value) in Registers)
        {
            result[register] = value;
        }

        return result;
    }
}
