// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Core.Safety;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AiocK5Remote.Server.Safety;

/// <summary>
/// Reports the TX guard on <c>/healthz</c>: Unhealthy after a latched unkey failure or an escalation, Degraded when
/// audit events were lost (guard or file sink), otherwise Healthy. <c>/healthz</c> shows only the status text.
/// </summary>
internal sealed class TxGuardHealthCheck : IHealthCheck
{
    private readonly TxGuard _guard;
    private readonly FileTxAuditSink _sink;

    /// <summary>Create the check.</summary>
    /// <param name="guard">The TX guard.</param>
    /// <param name="sink">The audit sink.</param>
    public TxGuardHealthCheck(TxGuard guard, FileTxAuditSink sink)
    {
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(sink);
        _guard = guard;
        _sink = sink;
    }

    /// <inheritdoc />
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var health = _guard.Health;
        if (health.LastEscalation is { } escalation)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy(
                $"TX path {escalation.TxPathId} could not be unkeyed after {escalation.Attempts} attempts."));
        }

        if (health.UnkeyFailureLatched)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("An unkey failed; key requests are refused."));
        }

        if (health.AuditFailureCount > 0 || _sink.WriteFailures > 0 || _sink.Dropped > 0)
        {
            return Task.FromResult(HealthCheckResult.Degraded(
                $"TX audit events were lost (guard {health.AuditFailureCount}, write failures {_sink.WriteFailures}, dropped {_sink.Dropped})."));
        }

        return Task.FromResult(HealthCheckResult.Healthy());
    }
}
