// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>Types of the unframed UI elements (<c>B5 type v1 v2 v3 len data</c>) the radio streams in mirror mode.</summary>
public enum QuanshengUiElementType : byte
{
    /// <summary>Big text: V1 = x, V2 = line, V3 = character width, data = ASCII.</summary>
    BigText = 0,

    /// <summary>Small text: V1 = x, V2 = line, V3 = character width, data = ASCII.</summary>
    SmallText = 1,

    /// <summary>Small bold text: V1 = x, V2 = line, V3 = character width, data = ASCII.</summary>
    SmallBoldText = 2,

    /// <summary>Big frequency digits: V1 = x, V2 = line, V3 = centre flag, data = ASCII.</summary>
    Frequency = 3,

    /// <summary>Line: V1 = x1, V2 = x2 (low bytes only; y coordinates are lost), no data.</summary>
    Line = 4,

    /// <summary>Clear lines V1..V2, no data.</summary>
    ClearLines = 5,

    /// <summary>Status bar flags (V1, V2), scan character (V3); the length is the battery voltage / 40 mV.</summary>
    StatusBar = 6,

    /// <summary>VFO marker: V1 = line, V2 = main VFO flag.</summary>
    VfoMarker = 7,

    /// <summary>S-meter: V1 = level, V2 = bars over S9.</summary>
    SMeter = 8,

    /// <summary>8 bytes of the BK4819 FSK FIFO (XVFO only).</summary>
    FskFifo = 9,

    /// <summary>Received DTMF digit 0..15 in V1 (XVFO only).</summary>
    DtmfDigit = 10,
}
