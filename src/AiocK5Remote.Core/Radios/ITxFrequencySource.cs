// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Radios;

/// <summary>A radio driver that knows the frequency the radio would transmit on.</summary>
public interface ITxFrequencySource
{
    /// <summary>
    /// Gets the transmit frequency of the active VFO in Hz, or <see langword="null"/> when it cannot be determined
    /// (not connected, a memory channel shown by name, a menu on screen). A value that is only known as a range is
    /// reported as its upper bound, so a band check can only refuse, never wrongly accept. For a memory channel shown
    /// before TX the radio's TX frequency is not on screen, so the value is <see langword="null"/> until it transmits.
    /// </summary>
    long? TxFrequencyHz { get; }
}
