// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Radios;
using AiocK5Remote.Hardware.Aioc;
using AiocK5Remote.Radios.Quansheng;
using AiocK5Remote.Radios.Quansheng.Mirror;

namespace AiocK5Remote.Server.Radio;

/// <summary>
/// A radio profile chosen in the server configuration (<c>AiocK5Remote:Radio:Profile</c>): the AIOC cannot detect which
/// radio is attached, so the profile says what the radio can do and which AIOC PTT sources it keys through.
/// </summary>
/// <param name="Id">Stable identifier.</param>
/// <param name="Name">Display name.</param>
/// <param name="Capabilities">The radio's capabilities (used as-is when no driver runs, <c>Radio:Transport=none</c>).</param>
/// <param name="HasKeypad">The driver offers a remote keypad.</param>
/// <param name="Functions">The one-click functions of the profile (empty for none).</param>
/// <param name="AiocPttSourcesUsed">
/// The AIOC PTT sources the profile keys through. Enabling any other source in the AIOC settings is transmit-capable.
/// </param>
/// <param name="AiocPttSourcesRefused">
/// The AIOC PTT sources the profile never allows on PTT1 or PTT2 (refused whatever the TX enable stages say, and an
/// alert while one is set). A later driver that keys through AIOC hardware PTT can allow them deliberately.
/// </param>
/// <param name="AiocRefusalReason">Why the refused sources are refused (shown in the UI, the API and the alert).</param>
internal sealed record RadioProfile(
    string Id,
    string Name,
    RadioCapabilities Capabilities,
    bool HasKeypad,
    IReadOnlyList<RadioFunction> Functions,
    AiocPttSource AiocPttSourcesUsed,
    AiocPttSource AiocPttSourcesRefused = AiocPttSource.None,
    string AiocRefusalReason = "");

/// <summary>The known radio profiles.</summary>
internal static class RadioProfiles
{
    /// <summary>Identifier of the Quansheng UV-K5 profile.</summary>
    public const string QuanshengUvk5DockId = "quansheng.uvk5-dock";

    /// <summary>
    /// Gets the Quansheng UV-K5 with the QuanshengDock firmware: display mirror, keypad, function buttons and the
    /// mirror-mode PTT over the radio's UART (key 16), so no AIOC PTT source is used. The serial transport holds RTS
    /// asserted and DTR off for the radio's UART, so the AIOC sources SERIALRTS and SERIALNDTRRTS would key the radio
    /// at once and keep it keyed outside the TX guard, and SERIALDTR keys it briefly at every serial-port open (Linux
    /// raises DTR on open before it can be cleared): all three are refused.
    /// </summary>
    public static RadioProfile QuanshengUvk5Dock { get; } = new(
        QuanshengUvk5DockId,
        "Quansheng UV-K5 (QuanshengDock 0.32.21q)",
        QuanshengCapabilities.Uvk5DockMirror,
        HasKeypad: true,
        QuanshengFunctionMacros.Functions,
        AiocPttSource.None,
        AiocPttSource.SerialDtr | AiocPttSource.SerialRts | AiocPttSource.SerialNDtrRts,
        "aioc-k5-remote holds the AIOC serial line RTS asserted and DTR off for the radio's UART, so SERIALRTS and "
        + "SERIALNDTRRTS would key the radio at once and keep it keyed outside the TX guard (no dead-man, time-out or "
        + "band check), and SERIALDTR keys it briefly at every serial-port open.");

    /// <summary>Find a profile.</summary>
    /// <param name="id">The configured identifier.</param>
    /// <returns>The profile.</returns>
    /// <exception cref="ArgumentException">Unknown profile (the options validator rejects it at start-up).</exception>
    public static RadioProfile Resolve(string id) =>
        string.Equals(id, QuanshengUvk5DockId, StringComparison.Ordinal)
            ? QuanshengUvk5Dock
            : throw new ArgumentException($"Unknown radio profile '{id}'.", nameof(id));
}
