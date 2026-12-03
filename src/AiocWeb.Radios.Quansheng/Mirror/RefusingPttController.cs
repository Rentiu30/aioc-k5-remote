// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocWeb.Core.Ptt;
using AiocWeb.Core.Safety;

namespace AiocWeb.Radios.Quansheng.Mirror;

/// <summary>Controller registered for the XVFO path, which stays disabled: it refuses every key request before any I/O.</summary>
internal sealed class RefusingPttController : IPttController
{
    public PttKind Kind => PttKind.RadioSoftware;

    public Task KeyAsync(TxPermit permit, CancellationToken cancellationToken) =>
        throw new NotSupportedException("XVFO transmit is disabled.");

    public Task UnkeyAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
