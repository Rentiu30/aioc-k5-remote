// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>GPIO operations for <see cref="QuanshengCommandId.WriteGpio"/>.</summary>
public enum GpioWriteOp : byte
{
    /// <summary>Set a bit of port A.</summary>
    SetA = 0,

    /// <summary>Set a bit of port B.</summary>
    SetB = 1,

    /// <summary>Set a bit of port C.</summary>
    SetC = 2,

    /// <summary>Clear a bit of port A.</summary>
    ClearA = 3,

    /// <summary>Clear a bit of port B.</summary>
    ClearB = 4,

    /// <summary>Clear a bit of port C.</summary>
    ClearC = 5,
}
