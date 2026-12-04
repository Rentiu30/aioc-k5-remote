// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Mirror;

/// <summary>A received-signal-strength reading as shown by the radio's S-meter.</summary>
/// <param name="Level">S-unit level (0 = no signal, 9 = S9).</param>
/// <param name="OverS9">Amount above S9 as reported by the radio (0 when the level is S9 or lower).</param>
/// <param name="Dbm">The RSSI in dBm the radio prints next to the bar, or <see langword="null"/> when it is not shown.</param>
public sealed record SignalReading(int Level, int OverS9, int? Dbm = null);
