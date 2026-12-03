// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Core.Ptt;
using AiocK5Remote.Core.Safety;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>Controller registered for the XVFO path, which stays disabled: it refuses every key request before any I/O.</summary>
internal sealed class RefusingPttController : IPttController
{
    public PttKind Kind => PttKind.RadioSoftware;

    public Task KeyAsync(TxPermit permit, CancellationToken cancellationToken) =>
        throw new NotSupportedException("XVFO transmit is disabled.");

    public Task UnkeyAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
