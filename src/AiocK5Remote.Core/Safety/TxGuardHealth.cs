// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>Snapshot of the safety-relevant state of a <see cref="TxGuard"/>, for health reporting.</summary>
/// <param name="UnkeyFailureLatched">
/// An unkey failed and key requests are refused with <see cref="TxRefusalReason.UnkeyFailedPreviously"/>.
/// </param>
/// <param name="AuditFailureCount">How many audit events the sink failed to record.</param>
/// <param name="PendingUnkeyRetries">Number of transmit paths with a background unkey retry still scheduled or running.</param>
/// <param name="LastEscalation">The most recent escalation, or <see langword="null"/> if there was none.</param>
public sealed record TxGuardHealth(
    bool UnkeyFailureLatched,
    long AuditFailureCount,
    int PendingUnkeyRetries,
    TxEscalation? LastEscalation);
