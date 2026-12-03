// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Mirror;

/// <summary>
/// A ready-to-draw item of a mirrored radio display, in the coordinates of the virtual canvas of its
/// <see cref="DisplaySnapshot"/> (origin top left, y grows downwards).
/// </summary>
public abstract record DisplayPrimitive;

/// <summary>A run of text.</summary>
/// <param name="X">Left edge of the text in virtual canvas units.</param>
/// <param name="Y">Top edge of the text in virtual canvas units.</param>
/// <param name="FontSize">Em size of the font in virtual canvas units.</param>
/// <param name="ScaleX">Horizontal stretch factor applied to the glyphs (1 = unscaled).</param>
/// <param name="ScaleY">Vertical stretch factor applied to the glyphs (1 = unscaled).</param>
/// <param name="Bold">Whether the text is drawn bold.</param>
/// <param name="Text">The characters to draw.</param>
public sealed record DisplayText(
    double X,
    double Y,
    double FontSize,
    double ScaleX,
    double ScaleY,
    bool Bold,
    string Text) : DisplayPrimitive;

/// <summary>A filled rectangle, for example one bar of a signal meter.</summary>
/// <param name="X">Left edge in virtual canvas units.</param>
/// <param name="Y">Top edge in virtual canvas units.</param>
/// <param name="Width">Width in virtual canvas units.</param>
/// <param name="Height">Height in virtual canvas units.</param>
public sealed record DisplayRect(double X, double Y, double Width, double Height) : DisplayPrimitive;
