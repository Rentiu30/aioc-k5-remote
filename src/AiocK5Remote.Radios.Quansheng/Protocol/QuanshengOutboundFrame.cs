// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>A complete, obfuscated PC-to-radio frame. Only <see cref="QuanshengCommands"/> creates one.</summary>
public readonly record struct QuanshengOutboundFrame
{
    internal QuanshengOutboundFrame(QuanshengCommandId id, ReadOnlyMemory<byte> bytes)
    {
        Id = id;
        Bytes = bytes;
    }

    /// <summary>Gets the command the frame carries.</summary>
    public QuanshengCommandId Id { get; }

    /// <summary>Gets the bytes to write to the serial line.</summary>
    public ReadOnlyMemory<byte> Bytes { get; }
}
