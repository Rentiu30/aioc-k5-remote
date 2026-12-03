// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>One UI element from the radio's display stream.</summary>
/// <param name="Type">Element type.</param>
/// <param name="V1">First value (low byte of the firmware value).</param>
/// <param name="V2">Second value.</param>
/// <param name="V3">Third value.</param>
/// <param name="Length">Length byte from the element header.</param>
/// <param name="Data">
/// Element data (<paramref name="Length"/> bytes); empty for <see cref="QuanshengUiElementType.StatusBar"/>.
/// </param>
/// <param name="SkippedTrailingBytes">
/// Bytes after the header that were skipped as meaningless: for a status bar the firmware sends
/// <paramref name="Length"/> bytes read from address 0; 0 for every other type.
/// </param>
public sealed record QuanshengUiElement(
    QuanshengUiElementType Type,
    byte V1,
    byte V2,
    byte V3,
    byte Length,
    ReadOnlyMemory<byte> Data,
    int SkippedTrailingBytes);
