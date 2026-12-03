// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Radios;

namespace AiocK5Remote.Core.Mirror;

/// <summary>Immutable snapshot of everything an <see cref="IDisplayMirror"/> knows about the radio.</summary>
/// <param name="Sequence">Increases with every published change, so consumers can drop stale snapshots.</param>
/// <param name="Connection">Connection state of the radio link.</param>
/// <param name="Firmware">Firmware identification, or <see langword="null"/> while not known.</param>
/// <param name="Warning">A human-readable warning (for example unsupported firmware), or <see langword="null"/>.</param>
/// <param name="UiStreamActive">Whether the radio is currently streaming its display.</param>
/// <param name="Display">The current display content.</param>
/// <param name="Status">The latest status-bar information, or <see langword="null"/> while not known.</param>
/// <param name="Signal">The latest signal reading, or <see langword="null"/> while not known.</param>
/// <param name="DisplayReady">
/// Whether the radio has drawn display content (not just a status bar or S-meter) on the current link; while it is
/// <see langword="false"/> a viewer shows a "waiting for the radio display" state instead of a blank screen.
/// </param>
public sealed record MirrorState(
    long Sequence,
    RadioConnectionState Connection,
    FirmwareInfo? Firmware,
    string? Warning,
    bool UiStreamActive,
    DisplaySnapshot Display,
    RadioStatus? Status,
    SignalReading? Signal,
    bool DisplayReady = false);
