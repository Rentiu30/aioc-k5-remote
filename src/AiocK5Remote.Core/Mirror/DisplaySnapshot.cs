// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Mirror;

/// <summary>The complete content of a mirrored display at one moment, split into rows (text lines).</summary>
/// <param name="Width">Width of the virtual canvas the primitives are positioned in.</param>
/// <param name="Height">Height of the virtual canvas the primitives are positioned in.</param>
/// <param name="Rows">The display rows, top to bottom.</param>
public sealed record DisplaySnapshot(int Width, int Height, IReadOnlyList<DisplayRow> Rows)
{
    /// <summary>Gets a blank display: a 1024 × 512 virtual canvas with 8 empty rows.</summary>
    public static DisplaySnapshot Empty { get; } =
        new(1024, 512, [.. Enumerable.Range(0, 8).Select(index => new DisplayRow(index, []))]);
}

/// <summary>One row (text line) of a mirrored display.</summary>
/// <param name="Index">Zero-based row number, top to bottom.</param>
/// <param name="Items">What is drawn in the row, in drawing order.</param>
public sealed record DisplayRow(int Index, IReadOnlyList<DisplayPrimitive> Items);
