// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Safety;

namespace AiocK5Remote.Core.Ptt;

/// <summary>
/// Keys and unkeys one transmit path. Only <see cref="TxGuard"/> should call it.
/// </summary>
/// <remarks>
/// Every implementation must check the permit itself: <see cref="KeyAsync"/> must refuse (throw, without
/// touching the hardware) a <see langword="null"/> permit, a permit whose <see cref="TxPermit.IsValid"/> is
/// <see langword="false"/>, and a permit whose <see cref="TxPermit.TxPathId"/> is not the path this controller
/// keys. It must check <see cref="TxPermit.IsValid"/> immediately before the keying write and must not cache
/// a keying command for later use.
/// </remarks>
public interface IPttController
{
    /// <summary>Gets the mechanism this controller uses.</summary>
    PttKind Kind { get; }

    /// <summary>Key the transmitter, after checking the permit (see the remarks on <see cref="IPttController"/>).</summary>
    /// <param name="permit">Permit minted by <see cref="TxGuard"/> for this transmission and this controller's path.</param>
    /// <param name="cancellationToken">Token that cancels the key request.</param>
    /// <returns>A task that completes when the transmitter is keyed.</returns>
    Task KeyAsync(TxPermit permit, CancellationToken cancellationToken);

    /// <summary>Unkey the transmitter. Idempotent and safe to call when not keyed.</summary>
    /// <param name="cancellationToken">Token that cancels the unkey request.</param>
    /// <returns>A task that completes when the transmitter is unkeyed.</returns>
    Task UnkeyAsync(CancellationToken cancellationToken);
}
