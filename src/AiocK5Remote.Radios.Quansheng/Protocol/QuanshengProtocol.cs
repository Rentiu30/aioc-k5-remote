// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>Fixed parameters of the QuanshengDock serial protocol (firmware 0.32.21q).</summary>
public static class QuanshengProtocol
{
    /// <summary>Serial speed of the radio's UART (8N1).</summary>
    public const int BaudRate = 38400;

    /// <summary>Session timestamp that also enables the remote UI element stream in the firmware.</summary>
    public const uint DockSessionTimestamp = 0x12345678;

    /// <summary>
    /// Largest frame payload (ID, inner size and parameters) the firmware accepts: it rejects frames with
    /// <c>Size + 8 &gt; 256</c>.
    /// </summary>
    public const int MaxPayloadLength = 248;

    /// <summary>Suffix of the version string reported by the supported firmware.</summary>
    public const string SupportedFirmwareSuffix = "0_32_21q";

    /// <summary>Key code sent with <see cref="QuanshengCommandId.KeyPress"/> to release a held key.</summary>
    public const byte KeyReleaseCode = 19;

    /// <summary>Flag added to a key code to request a click (press without hold).</summary>
    public const byte KeyClickFlag = 0x20;
}
