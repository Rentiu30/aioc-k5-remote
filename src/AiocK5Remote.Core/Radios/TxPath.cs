// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Ptt;

namespace AiocK5Remote.Core.Radios;

/// <summary>One way of putting a radio into transmit.</summary>
/// <param name="Id">Stable identifier of the path (for example <c>generic.aioc-cm108</c>).</param>
/// <param name="DisplayName">Human-readable name shown to operators.</param>
/// <param name="Kind">Mechanism that keys the transmitter.</param>
/// <param name="RequiresExplicitEnable">
/// The path is refused until it is listed in <see cref="Safety.TxGuardOptions.EnabledGatedTxPaths"/>.
/// </param>
/// <param name="RadioEnforcesTimeout">The radio itself ends a transmission after its own time-out.</param>
public sealed record TxPath(
    string Id,
    string DisplayName,
    PttKind Kind,
    bool RequiresExplicitEnable,
    bool RadioEnforcesTimeout);
