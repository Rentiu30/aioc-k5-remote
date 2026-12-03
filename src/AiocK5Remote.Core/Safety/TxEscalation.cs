// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>
/// Raised by <see cref="TxGuard"/> when a transmit path could not be unkeyed even after every background retry:
/// the transmitter may still be on and needs attention.
/// </summary>
/// <param name="TxPathId">The transmit path that failed to unkey.</param>
/// <param name="Reason">Why the path was being unkeyed when the first attempt failed.</param>
/// <param name="Attempts">Number of unkey attempts made: the first one plus every retry.</param>
/// <param name="Detail">Description of the last failure.</param>
/// <param name="At">Time the retries were given up.</param>
public sealed record TxEscalation(string TxPathId, UnkeyReason Reason, int Attempts, string Detail, DateTimeOffset At);
