// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Ptt;
using AiocK5Remote.Core.Radios;

namespace AiocK5Remote.Radios.Quansheng;

/// <summary>Capabilities and transmit paths of a Quansheng UV-K5 running the QuanshengDock firmware.</summary>
public static class QuanshengCapabilities
{
    /// <summary>Identifier of the mirror-mode PTT path (simulated key 16, firmware time-out applies).</summary>
    public const string MirrorPttPathId = "quansheng.mirror-ptt";

    /// <summary>Identifier of the XVFO PTT path (register writes, no firmware time-out).</summary>
    public const string XvfoPttPathId = "quansheng.xvfo-ptt";

    /// <summary>
    /// Gets the mirror-mode PTT path: the radio firmware keys the transmitter and enforces its own time-out.
    /// </summary>
    public static TxPath Mirror { get; } = new(
        MirrorPttPathId,
        "Quansheng mirror-mode PTT",
        PttKind.RadioSoftware,
        RequiresExplicitEnable: false,
        RadioEnforcesTimeout: true);

    /// <summary>
    /// Gets the XVFO PTT path: the host drives the BK4819 directly and the firmware has no watchdog, so the path
    /// must be enabled explicitly.
    /// </summary>
    public static TxPath Xvfo { get; } = new(
        XvfoPttPathId,
        "Quansheng XVFO PTT",
        PttKind.RadioSoftware,
        RequiresExplicitEnable: true,
        RadioEnforcesTimeout: false);

    /// <summary>Gets the capabilities of a UV-K5 with the QuanshengDock firmware 0.32.21q.</summary>
    public static RadioCapabilities Uvk5Dock { get; } = new(
        HasCatControl: true,
        HasDisplayMirror: true,
        HasSpectrumSweep: true,
        ReportsTxFrequency: false,
        TxPaths: [Mirror, Xvfo]);

    /// <summary>
    /// Gets the capabilities reported by the mirror-mode driver
    /// (<see cref="Mirror.QuanshengMirrorDriver"/>): display mirror and keypad over the dock protocol, and the TX frequency read from the mirrored display of the active VFO.
    /// </summary>
    /// <remarks>
    /// The spectrum sweep is not implemented yet, so <see cref="RadioCapabilities.HasSpectrumSweep"/> is
    /// <see langword="false"/>. The XVFO path is listed but stays disabled: its controller refuses every key request before any I/O.
    /// </remarks>
    public static RadioCapabilities Uvk5DockMirror { get; } = new(
        HasCatControl: true,
        HasDisplayMirror: true,
        HasSpectrumSweep: false,
        ReportsTxFrequency: true,
        TxPaths: [Mirror, Xvfo]);
}
