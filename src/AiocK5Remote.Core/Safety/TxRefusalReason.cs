// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>Why <see cref="TxGuard"/> refused a key request.</summary>
/// <remarks>The numeric values are stable (they may be logged or sent to clients); new values are appended.</remarks>
public enum TxRefusalReason
{
    /// <summary>Not refused.</summary>
    None = 0,

    /// <summary><see cref="TxGuardOptions.TxEnabled"/> is off.</summary>
    TxDisabled = 1,

    /// <summary>No transmit path with that identifier is registered.</summary>
    UnknownTxPath = 2,

    /// <summary>The path requires an explicit enable and is not listed in <see cref="TxGuardOptions.EnabledGatedTxPaths"/>.</summary>
    TxPathNotEnabled = 3,

    /// <summary>The band allow-list is on and the transmit frequency is unknown.</summary>
    FrequencyUnknown = 4,

    /// <summary>The transmit frequency is outside every allowed range.</summary>
    OutsideBandAllowList = 5,

    /// <summary>The cool-down after a time-out has not elapsed yet.</summary>
    CoolDownActive = 6,

    /// <summary>Another operator holds the transmitter.</summary>
    LeaseHeldByOther = 7,

    /// <summary>
    /// The requesting operator already transmits on a different path. Only one transmission runs at a time;
    /// unkey the active path first.
    /// </summary>
    LeaseHeldOnOtherPath = 8,

    /// <summary>The server is shutting down.</summary>
    ServerStopping = 9,

    /// <summary>An earlier unkey failed; the transmitter state is unknown until all paths are unkeyed successfully.</summary>
    UnkeyFailedPreviously = 10,

    /// <summary>The PTT controller failed to key (it threw, missed its deadline, or the request was cancelled).</summary>
    KeyFailed = 11,

    /// <summary>A PTT controller is being unkeyed right now; try again once it has finished.</summary>
    UnkeyInProgress = 12,

    /// <summary>The operator's page has not armed TX (the second enable stage); refused before the guard.</summary>
    NotArmed = 13,
    /// <summary>
    /// The active radio profile never allows this interface setting (for example an AIOC PTT source that would key the
    /// radio at once outside the TX guard); refused before the guard, whatever the TX enable stages say.
    /// </summary>
    RefusedByProfile = 14,

    /// <summary>
    /// A radio memory (EEPROM) operation runs or the radio is still in its 6 s serial-configuration window (in which the
    /// firmware refuses TX by itself); refused before the guard.
    /// </summary>
    RadioMemoryBusy = 15,

    /// <summary>
    /// The active VFO or memory channel is not FM; the radio firmware transmits only in FM, so the key is refused before
    /// the guard. The operator switches the channel to FM.
    /// </summary>
    ModulationNotFm = 16,

    /// <summary>
    /// The radio shows a memory channel whose number cannot be read from the display (for example while a channel number
    /// is being typed); refused before the guard. The operator finishes selecting the channel.
    /// </summary>
    ChannelNotIdentified = 17,

    /// <summary>
    /// The radio shows a memory channel by name or number only, so its frequency cannot be checked against the memory
    /// read; refused before the guard. The operator sets the channel display to name and frequency, or frequency.
    /// </summary>
    ChannelFrequencyNotShown = 18,

    /// <summary>
    /// The radio shows a memory channel but the server holds no memory read to take its TX frequency from; refused
    /// before the guard. The operator reads the radio memory.
    /// </summary>
    MemoryNotRead = 19,

    /// <summary>
    /// The memory channel on the radio does not match the last memory read (empty slot or a different frequency, so the
    /// read is stale); refused before the guard. The operator reads the radio memory again.
    /// </summary>
    MemoryMismatch = 20,

    /// <summary>
    /// A direct control or a function macro is pressing keys on the radio (a PTT key frame would replace its key and leave
    /// the radio in a half-changed state); refused before the guard. The operator waits until the setting has changed.
    /// </summary>
    RadioControlBusy = 21,
}
