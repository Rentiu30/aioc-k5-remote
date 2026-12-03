// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>Demodulation modes for <see cref="QuanshengCommandId.XvfoSetModulation"/>.</summary>
public enum XvfoModulation : ushort
{
    /// <summary>Frequency modulation.</summary>
    Fm = 0,

    /// <summary>Amplitude modulation.</summary>
    Am = 1,

    /// <summary>Upper side band.</summary>
    Usb = 2,

    /// <summary>Bypass demodulator.</summary>
    Byp = 3,

    /// <summary>Raw demodulator.</summary>
    Raw = 4,
}
