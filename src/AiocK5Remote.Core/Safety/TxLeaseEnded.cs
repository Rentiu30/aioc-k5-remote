// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>Raised by <see cref="TxGuard.LeaseEnded"/> once a granted lease has ended.</summary>
/// <param name="Lease">The lease that ended.</param>
/// <param name="Reason">Why it ended.</param>
public sealed record TxLeaseEnded(TxLease Lease, UnkeyReason Reason);
