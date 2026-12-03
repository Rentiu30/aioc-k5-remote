// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>Transmit safety settings enforced by <see cref="TxGuard"/>. The defaults are receive-only.</summary>
public sealed class TxGuardOptions
{
    /// <summary>Gets a value indicating whether transmitting is allowed at all. Default: <see langword="false"/>.</summary>
    public bool TxEnabled { get; init; }

    /// <summary>Gets the time after the last heartbeat at which the transmitter is unkeyed. Default: 750 ms.</summary>
    public TimeSpan DeadManTimeout { get; init; } = TimeSpan.FromMilliseconds(750);

    /// <summary>Gets the hard time-out of a single transmission. Default: 120 s.</summary>
    public TimeSpan MaxTransmissionDuration { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>
    /// Gets the period after a transmission ended by <see cref="MaxTransmissionDuration"/> during which keying
    /// is refused. Default: 10 s.
    /// </summary>
    public TimeSpan TimeoutCoolDown { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets a value indicating whether the transmit frequency must lie in <see cref="AllowedTxRanges"/>. Default: <see langword="true"/>.</summary>
    public bool BandAllowListEnabled { get; init; } = true;

    /// <summary>Gets the frequency ranges transmitting is allowed in. Default: 144–146 MHz and 430–440 MHz.</summary>
    public IReadOnlyList<FrequencyRange> AllowedTxRanges { get; init; } =
    [
        new FrequencyRange(144_000_000, 146_000_000),
        new FrequencyRange(430_000_000, 440_000_000),
    ];

    /// <summary>
    /// Gets the identifiers of transmit paths with <see cref="Radios.TxPath.RequiresExplicitEnable"/> that are
    /// allowed. Default: empty.
    /// </summary>
    public IReadOnlySet<string> EnabledGatedTxPaths { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Gets the deadline of a single PTT controller call (waiting for the path's previous call plus the call itself
    /// each get this much). A call that misses it counts as failed. Default: 2 s.
    /// </summary>
    public TimeSpan ControllerCallTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets how many times a failed unkey is retried in the background before the guard escalates
    /// (see <see cref="TxGuard.Escalated"/>). Zero escalates right after the first failure. Default: 3.
    /// </summary>
    public int UnkeyRetryCount { get; init; } = 3;

    /// <summary>Gets the delay before the first unkey retry; it doubles for every further retry. Default: 250 ms.</summary>
    public TimeSpan UnkeyRetryInitialDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Gets the upper bound of the doubling unkey retry delay. Default: 2 s.</summary>
    public TimeSpan UnkeyRetryMaxDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Check the settings for consistency.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A duration is zero or negative, <see cref="DeadManTimeout"/> is not shorter than
    /// <see cref="MaxTransmissionDuration"/>, <see cref="UnkeyRetryCount"/> is negative, or
    /// <see cref="UnkeyRetryInitialDelay"/> is longer than <see cref="UnkeyRetryMaxDelay"/>.
    /// </exception>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(DeadManTimeout, TimeSpan.Zero, nameof(DeadManTimeout));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(MaxTransmissionDuration, TimeSpan.Zero, nameof(MaxTransmissionDuration));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(TimeoutCoolDown, TimeSpan.Zero, nameof(TimeoutCoolDown));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(DeadManTimeout, MaxTransmissionDuration, nameof(DeadManTimeout));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ControllerCallTimeout, TimeSpan.Zero, nameof(ControllerCallTimeout));
        ArgumentOutOfRangeException.ThrowIfNegative(UnkeyRetryCount, nameof(UnkeyRetryCount));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(UnkeyRetryInitialDelay, TimeSpan.Zero, nameof(UnkeyRetryInitialDelay));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(UnkeyRetryMaxDelay, TimeSpan.Zero, nameof(UnkeyRetryMaxDelay));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(UnkeyRetryInitialDelay, UnkeyRetryMaxDelay, nameof(UnkeyRetryInitialDelay));
    }
}
