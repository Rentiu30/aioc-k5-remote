// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>Why a transmitter was unkeyed.</summary>
public enum UnkeyReason
{
    /// <summary>The operator released PTT.</summary>
    Operator,

    /// <summary>No heartbeat arrived within <see cref="TxGuardOptions.DeadManTimeout"/>.</summary>
    DeadMan,

    /// <summary>The transmission reached <see cref="TxGuardOptions.MaxTransmissionDuration"/>.</summary>
    Timeout,

    /// <summary>The holder's client disconnected.</summary>
    ClientDisconnected,

    /// <summary>The holder logged out.</summary>
    Logout,

    /// <summary>The server is starting and forces every path off.</summary>
    ServerStarting,

    /// <summary>The server is shutting down.</summary>
    ServerStopping,

    /// <summary>Keying failed and the path is unkeyed as a precaution.</summary>
    KeyFailed,

    /// <summary>The radio's transmit frequency left the band allow-list while keyed.</summary>
    BandViolation,

    /// <summary>
    /// The radio did not transmit after the PTT key: it showed a refusal such as TX DISABLE, or no TX indicator arrived
    /// in time.
    /// </summary>
    RadioRefused,
}
