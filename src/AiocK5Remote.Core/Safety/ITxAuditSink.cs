// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>Receives every transmit audit event produced by <see cref="TxGuard"/>.</summary>
public interface ITxAuditSink
{
    /// <summary>
    /// Record an audit event. Must not block for long; it is called under the guard's lock. An exception thrown
    /// here is caught and counted by <see cref="TxGuard"/> and never stops an unkey; the event is then lost.
    /// </summary>
    /// <param name="auditEvent">The event to record.</param>
    void Record(TxAuditEvent auditEvent);
}
