// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Server.Safety;

/// <summary>
/// Shorter TX guard timings for tests (registered in DI by a test only; there is no configuration key). A
/// <see langword="null"/> value keeps the default.
/// </summary>
/// <param name="DeadManTimeout">The dead-man timeout.</param>
/// <param name="MaxTransmissionDuration">The hard transmission time-out.</param>
/// <param name="TimeoutCoolDown">The cool-down after a time-out.</param>
/// <param name="RadioConfirmTimeout">How long the TX coordinator waits for the radio to show it transmits (the guard ignores it).</param>
internal sealed record TxGuardTuning(TimeSpan? DeadManTimeout = null, TimeSpan? MaxTransmissionDuration = null, TimeSpan? TimeoutCoolDown = null, TimeSpan? RadioConfirmTimeout = null);
