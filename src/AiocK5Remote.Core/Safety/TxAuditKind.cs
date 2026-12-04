// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>Kind of a <see cref="TxAuditEvent"/>.</summary>
public enum TxAuditKind
{
    /// <summary>A key request was refused (including a failed key attempt).</summary>
    KeyRefused,

    /// <summary>The transmitter was keyed.</summary>
    Keyed,

    /// <summary>An active transmission was unkeyed.</summary>
    Unkeyed,

    /// <summary>Unkeying failed; the transmitter state is unknown.</summary>
    UnkeyFailed,

    /// <summary>A path was unkeyed unconditionally (server start, server stop, unkey all).</summary>
    ForcedUnkey,

    /// <summary>A transmit-capable interface setting (for example an AIOC PTT source) was changed.</summary>
    SettingChanged,

    /// <summary>A transmit-capable interface setting change was refused.</summary>
    SettingRefused,

    /// <summary>A granted transmit-capable interface setting change failed on the device; its state is unknown.</summary>
    SettingFailed,
    /// <summary>
    /// The interface reported a state that can key the radio outside the TX guard (for example an AIOC PTT source the
    /// radio profile refuses, or a PTT output active while the profile never keys through it). Recorded once per detection.
    /// </summary>
    SettingAlert,

    /// <summary>The radio memory (EEPROM) was read and backed up; the holder id names who, the detail the backup and radio.</summary>
    MemoryBackup,

    /// <summary>Radio memory (settings or channels) was written and verified; the detail lists the regions and the result.</summary>
    MemoryWritten,

    /// <summary>A radio memory write was refused before anything was written; the detail gives the reason.</summary>
    MemoryWriteRefused,

    /// <summary>A radio memory write failed or its read-back did not match; the detail names the offset and the bytes.</summary>
    MemoryWriteFailed,

    /// <summary>A backup (or uploaded image) was restored to the radio memory and verified; the detail lists the regions.</summary>
    MemoryRestored,

    /// <summary>The radio refused a granted key (it did not transmit); the detail says what the display showed.</summary>
    RadioRefused,

    /// <summary>An operator deleted a stored radio memory backup; the detail names it.</summary>
    MemoryBackupDeleted,
}
