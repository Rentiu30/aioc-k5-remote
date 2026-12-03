// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>One event decoded from the radio-to-PC byte stream.</summary>
public abstract record QuanshengInbound
{
    private protected QuanshengInbound()
    {
    }
}

/// <summary>A framed reply from the radio.</summary>
/// <param name="RawId">Reply ID from the de-obfuscated payload.</param>
/// <param name="Id">The reply ID if it is one aioc-k5-remote understands; otherwise <see langword="null"/>.</param>
/// <param name="Payload">De-obfuscated payload including the reply ID and the inner size field.</param>
public sealed record InboundFrame(ushort RawId, QuanshengReplyId? Id, ReadOnlyMemory<byte> Payload) : QuanshengInbound;

/// <summary>A UI element from the display stream.</summary>
/// <param name="Element">The element.</param>
public sealed record InboundUiElement(QuanshengUiElement Element) : QuanshengInbound;

/// <summary>Bytes that belonged to neither a frame nor a UI element and were dropped.</summary>
/// <param name="Count">Number of bytes dropped.</param>
public sealed record DiscardedBytes(int Count) : QuanshengInbound;
