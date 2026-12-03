// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Radios;

/// <summary>Connection state of an <see cref="IRadioDriver"/>.</summary>
public enum RadioConnectionState
{
    /// <summary>No connection to the radio.</summary>
    Disconnected,

    /// <summary>A connection attempt is in progress.</summary>
    Connecting,

    /// <summary>The radio is connected and responding.</summary>
    Connected,

    /// <summary>The connection failed or was lost unexpectedly.</summary>
    Faulted,
}
