// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Radios;

/// <summary>Describes what a connected radio can do.</summary>
/// <param name="HasCatControl">The radio can be controlled by computer commands (CAT).</param>
/// <param name="HasDisplayMirror">The radio streams its display contents to the computer.</param>
/// <param name="HasSpectrumSweep">The radio can run a spectrum sweep on request.</param>
/// <param name="ReportsTxFrequency">The radio reports the frequency it would transmit on.</param>
/// <param name="TxPaths">The transmit paths the radio offers; empty for a receive-only radio.</param>
public sealed record RadioCapabilities(
    bool HasCatControl,
    bool HasDisplayMirror,
    bool HasSpectrumSweep,
    bool ReportsTxFrequency,
    IReadOnlyList<TxPath> TxPaths);
