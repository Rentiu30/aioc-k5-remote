// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Safety;

/// <summary>
/// Proof that <see cref="TxGuard"/> granted a transmission. Only the guard can create one, and it is revoked
/// when the transmission ends, so a permit cannot be reused.
/// </summary>
public sealed class TxPermit
{
    private volatile bool _isValid = true;

    internal TxPermit(Guid leaseId, string txPathId)
    {
        LeaseId = leaseId;
        TxPathId = txPathId;
    }

    /// <summary>Gets the identifier of the lease the permit belongs to.</summary>
    public Guid LeaseId { get; }

    /// <summary>Gets the identifier of the transmit path the permit is valid for.</summary>
    public string TxPathId { get; }

    /// <summary>Gets a value indicating whether the transmission is still granted.</summary>
    public bool IsValid => _isValid;

    internal void Revoke() => _isValid = false;
}
