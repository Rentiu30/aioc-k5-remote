// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Mirror;

/// <summary>Status-bar information reported by a mirrored radio.</summary>
/// <remarks>
/// Indicator identifiers: <c>power-save</c>, <c>noaa</c>, <c>dtmf-killed</c>, <c>fm-radio</c>, <c>voice</c>,
/// <c>dual-watch</c>, <c>dual-watch-standby</c>, <c>cross-band</c>, <c>vox</c>, <c>key-lock</c>, <c>f-key</c>,
/// <c>charging</c>, and <c>scan:&lt;c&gt;</c> where <c>&lt;c&gt;</c> is the scan-list character shown by the radio.
/// </remarks>
/// <param name="Transmitting">The radio reports that it is transmitting.</param>
/// <param name="Receiving">The radio reports that it is receiving a signal.</param>
/// <param name="BatteryVolts">Battery voltage, or <see langword="null"/> when not reported.</param>
/// <param name="Indicators">The active status indicators (see the remarks for the identifiers).</param>
public sealed record RadioStatus(
    bool Transmitting,
    bool Receiving,
    double? BatteryVolts,
    IReadOnlyList<string> Indicators);
