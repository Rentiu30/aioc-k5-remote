// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Diagnostics.CodeAnalysis;
using AiocK5Remote.Radios.Quansheng.Protocol;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>
/// Maps the keypad identifiers used by the web UI to UV-K5 key codes. PTT has no identifier: it can only be keyed
/// through the TX guard and <see cref="QuanshengCommands.PttPress"/>.
/// </summary>
public static class QuanshengKeyMap
{
    private static readonly (string Id, QuanshengKey Key)[] Keys =
    [
        ("menu", QuanshengKey.Menu),
        ("up", QuanshengKey.Up),
        ("down", QuanshengKey.Down),
        ("exit", QuanshengKey.Exit),
        ("1", QuanshengKey.Key1),
        ("2", QuanshengKey.Key2),
        ("3", QuanshengKey.Key3),
        ("star", QuanshengKey.Star),
        ("4", QuanshengKey.Key4),
        ("5", QuanshengKey.Key5),
        ("6", QuanshengKey.Key6),
        ("0", QuanshengKey.Key0),
        ("7", QuanshengKey.Key7),
        ("8", QuanshengKey.Key8),
        ("9", QuanshengKey.Key9),
        ("f", QuanshengKey.F),
        ("side1", QuanshengKey.Side1),
        ("side2", QuanshengKey.Side2),
    ];

    private static readonly Dictionary<string, QuanshengKey> ById =
        Keys.ToDictionary(k => k.Id, k => k.Key, StringComparer.Ordinal);

    /// <summary>
    /// Gets the 18 key identifiers in UV-K5 keypad order (row by row: menu, up, down, exit; 1, 2, 3, star;
    /// 4, 5, 6, 0; 7, 8, 9, f), followed by the two side keys.
    /// </summary>
    public static IReadOnlyList<string> KeyIds { get; } = Array.AsReadOnly(Keys.Select(k => k.Id).ToArray());

    /// <summary>Look up a key identifier (case-sensitive).</summary>
    /// <param name="keyId">Identifier from <see cref="KeyIds"/>.</param>
    /// <param name="key">The key code when found.</param>
    /// <returns><see langword="true"/> when <paramref name="keyId"/> is a known identifier.</returns>
    public static bool TryParse([NotNullWhen(true)] string? keyId, out QuanshengKey key)
    {
        if (keyId is not null && ById.TryGetValue(keyId, out key))
        {
            return true;
        }

        key = default;
        return false;
    }
}
