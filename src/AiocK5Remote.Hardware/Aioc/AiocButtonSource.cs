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
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: CM108ButtonSource flags translated to a C# enum.

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>
/// Signals that can drive an emulated CM108 button (registers <see cref="AiocRegister.Cm108Iomux0"/> to
/// <see cref="AiocRegister.Cm108Iomux3"/>), for example as a squelch (COS) indication to the host.
/// </summary>
[Flags]
public enum AiocButtonSource : uint
{
    /// <summary>No source.</summary>
    None = 0x00000000,

    /// <summary>The AIOC's IN1 input.</summary>
    In1 = 0x00010000,

    /// <summary>The AIOC's IN2 input.</summary>
    In2 = 0x00020000,

    /// <summary>Virtual COS: active while audio from the radio exceeds the VCOS threshold.</summary>
    Vcos = 0x01000000,
}
