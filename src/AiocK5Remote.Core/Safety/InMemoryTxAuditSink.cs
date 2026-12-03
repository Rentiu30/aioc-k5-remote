// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>Thread-safe audit sink that keeps all events in memory.</summary>
public sealed class InMemoryTxAuditSink : ITxAuditSink
{
    private readonly Lock _lock = new();
    private readonly List<TxAuditEvent> _events = [];

    /// <summary>Gets a snapshot of the recorded events, oldest first.</summary>
    public IReadOnlyList<TxAuditEvent> Events
    {
        get
        {
            lock (_lock)
            {
                return _events.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public void Record(TxAuditEvent auditEvent)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        lock (_lock)
        {
            _events.Add(auditEvent);
        }
    }
}
