// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>GPIO ports of the radio's MCU that can be read.</summary>
public enum GpioPort : byte
{
    /// <summary>Port A.</summary>
    A = 0,

    /// <summary>Port B.</summary>
    B = 1,

    /// <summary>Port C.</summary>
    C = 2,
}
