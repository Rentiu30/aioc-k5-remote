// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Safety;
using AiocK5Remote.Server.Configuration;

namespace AiocK5Remote.Server.Safety;

/// <summary>Builds the server's single <see cref="TxGuard"/>.</summary>
internal static class TxGuardFactory
{
    /// <summary>The warning logged when the configuration enables TX.</summary>
    public const string TxEnabledWarning = "TX is enabled by configuration (AiocK5Remote:Tx:Enabled=true); PTT still needs Arm TX on the page.";

    /// <summary>
    /// Create the guard: TX is allowed only when <c>AiocK5Remote:Tx:Enabled</c> is <see langword="true"/>; every other safety
    /// setting keeps the <see cref="TxGuardOptions"/> defaults (dead-man 750 ms, time-out 120 s, cool-down 10 s, band
    /// allow-list 144-146 / 430-440 MHz). Escalations are logged at Critical.
    /// </summary>
    /// <param name="options">Server settings.</param>
    /// <param name="sink">The audit sink.</param>
    /// <param name="time">Clock and timers.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="tuning">Shorter timings for tests; never registered in production.</param>
    /// <returns>The guard.</returns>
    public static TxGuard Create(AiocK5RemoteOptions options, ITxAuditSink sink, TimeProvider time, ILogger logger, TxGuardTuning? tuning = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        if (options.Tx.Enabled)
        {
            logger.LogWarning(TxEnabledWarning);
        }

        var defaults = new TxGuardOptions();
        var guardOptions = new TxGuardOptions
        {
            TxEnabled = options.Tx.Enabled,
            DeadManTimeout = tuning?.DeadManTimeout ?? defaults.DeadManTimeout,
            MaxTransmissionDuration = tuning?.MaxTransmissionDuration ?? defaults.MaxTransmissionDuration,
            TimeoutCoolDown = tuning?.TimeoutCoolDown ?? defaults.TimeoutCoolDown,
        };
        var guard = new TxGuard(guardOptions, sink, time);
        guard.Escalated += (_, escalation) => logger.LogCritical(
            "TX path {TxPath} could not be unkeyed after {Attempts} attempts ({Reason}): {Detail}. Check the radio now.",
            escalation.TxPathId, escalation.Attempts, escalation.Reason, escalation.Detail);
        return guard;
    }
}
