// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>A frequency range in hertz, inclusive at both ends.</summary>
public readonly record struct FrequencyRange
{
    /// <summary>Create a range.</summary>
    /// <param name="lowHz">Lowest frequency in Hz (inclusive, not negative).</param>
    /// <param name="highHz">Highest frequency in Hz (inclusive, not below <paramref name="lowHz"/>).</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="lowHz"/> is negative or <paramref name="highHz"/> is below <paramref name="lowHz"/>.
    /// </exception>
    public FrequencyRange(long lowHz, long highHz)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lowHz);
        ArgumentOutOfRangeException.ThrowIfLessThan(highHz, lowHz);
        LowHz = lowHz;
        HighHz = highHz;
    }

    /// <summary>Gets the lowest frequency in Hz (inclusive).</summary>
    public long LowHz { get; }

    /// <summary>Gets the highest frequency in Hz (inclusive).</summary>
    public long HighHz { get; }

    /// <summary>Check whether a frequency lies inside the range.</summary>
    /// <param name="hz">Frequency in Hz.</param>
    /// <returns><see langword="true"/> when <c>LowHz &lt;= hz &lt;= HighHz</c>.</returns>
    public bool Contains(long hz) => hz >= LowHz && hz <= HighHz;
}
