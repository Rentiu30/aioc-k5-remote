// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Mirror;

/// <summary>A radio driver that mirrors the radio's display and status.</summary>
public interface IDisplayMirror
{
    /// <summary>Gets the latest state. Never <see langword="null"/>; safe to read from any thread.</summary>
    MirrorState CurrentState { get; }

    /// <summary>
    /// Raised after <see cref="CurrentState"/> changed. Handlers should read <see cref="CurrentState"/> and return
    /// quickly; they may run on a background thread.
    /// </summary>
    event EventHandler? StateChanged;
}
