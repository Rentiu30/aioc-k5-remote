// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>A granted transmission, held by one operator until it is unkeyed.</summary>
public sealed class TxLease
{
    internal TxLease(Guid id, string holderId, string txPathId, long? frequencyHz, DateTimeOffset keyedAt)
    {
        Id = id;
        HolderId = holderId;
        TxPathId = txPathId;
        FrequencyHz = frequencyHz;
        KeyedAt = keyedAt;
    }

    /// <summary>Gets the unique identifier of the lease.</summary>
    public Guid Id { get; }

    /// <summary>Gets the identifier of the operator (or session) holding the lease.</summary>
    public string HolderId { get; }

    /// <summary>Gets the identifier of the keyed transmit path.</summary>
    public string TxPathId { get; }

    /// <summary>Gets the transmit frequency in Hz, or <see langword="null"/> when unknown.</summary>
    public long? FrequencyHz { get; }

    /// <summary>Gets the time the transmitter was keyed.</summary>
    public DateTimeOffset KeyedAt { get; }
}
