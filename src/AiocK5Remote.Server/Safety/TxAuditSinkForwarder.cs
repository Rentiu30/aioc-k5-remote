// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Core.Safety;

namespace AiocK5Remote.Server.Safety;

/// <summary>
/// The <see cref="ITxAuditSink"/> service: forwards to the <see cref="FileTxAuditSink"/> singleton and is not
/// disposable itself.
/// </summary>
/// <remarks>
/// Registering the file sink a second time through a factory would make the container dispose it as soon as that
/// registration's turn comes. That registration is first resolved after the TX guard, so the sink closed before the
/// guard's dispose-time unkeys and their audit records were dropped ("queue full or closed"). With this forwarder
/// the container disposes the sink only through its own registration, which the guard depends on: after the guard.
/// </remarks>
/// <param name="sink">The file sink.</param>
internal sealed class TxAuditSinkForwarder(FileTxAuditSink sink) : ITxAuditSink
{
    /// <inheritdoc />
    public void Record(TxAuditEvent auditEvent) => sink.Record(auditEvent);
}
