// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>One entry of the transmit audit trail.</summary>
/// <param name="Timestamp">Time of the event.</param>
/// <param name="Kind">What happened.</param>
/// <param name="HolderId">The operator involved, if any.</param>
/// <param name="TxPathId">The transmit path involved, if any.</param>
/// <param name="FrequencyHz">The transmit frequency in Hz, if known.</param>
/// <param name="Refusal">Refusal reason for <see cref="TxAuditKind.KeyRefused"/>; otherwise <see cref="TxRefusalReason.None"/>.</param>
/// <param name="UnkeyReason">Why the path was unkeyed, for unkey events.</param>
/// <param name="Duration">Length of the transmission, for <see cref="TxAuditKind.Unkeyed"/>.</param>
/// <param name="Detail">Free text, such as an exception message.</param>
public sealed record TxAuditEvent(
    DateTimeOffset Timestamp,
    TxAuditKind Kind,
    string? HolderId,
    string? TxPathId,
    long? FrequencyHz,
    TxRefusalReason Refusal,
    UnkeyReason? UnkeyReason,
    TimeSpan? Duration,
    string? Detail);
