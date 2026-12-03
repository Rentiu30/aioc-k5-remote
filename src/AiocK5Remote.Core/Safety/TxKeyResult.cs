// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>Outcome of <see cref="TxGuard.KeyAsync"/>.</summary>
/// <param name="Granted">The transmitter is keyed for the caller.</param>
/// <param name="Lease">The active lease when granted; otherwise <see langword="null"/>.</param>
/// <param name="Refusal">Why the request was refused; <see cref="TxRefusalReason.None"/> when granted.</param>
public readonly record struct TxKeyResult(bool Granted, TxLease? Lease, TxRefusalReason Refusal);
