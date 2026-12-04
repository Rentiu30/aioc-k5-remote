// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Mirror;
using AiocK5Remote.Core.Radios;
using AiocK5Remote.Radios.Quansheng.Mirror;

namespace AiocK5Remote.Server.Radio;

/// <summary>Computes which browser panels to show from the radio profile and the running driver's capabilities.</summary>
internal static class UiProfile
{
    /// <summary>The LCD mirror panel.</summary>
    public const string Lcd = "lcd";

    /// <summary>The S-meter panel.</summary>
    public const string SMeter = "smeter";

    /// <summary>The keypad panel.</summary>
    public const string Keypad = "keypad";

    /// <summary>The function buttons panel.</summary>
    public const string Functions = "functions";

    /// <summary>The TX frequency line.</summary>
    public const string Frequency = "frequency";

    /// <summary>The TX/PTT panel.</summary>
    public const string Tx = "tx";

    /// <summary>The receive audio panel.</summary>
    public const string RxAudio = "rx-audio";

    /// <summary>The AIOC settings view.</summary>
    public const string AiocSettings = "aioc-settings";

    /// <summary>The radio settings view (EEPROM settings; needs a driver with an EEPROM engine).</summary>
    public const string RadioSettings = "radio-settings";

    /// <summary>The memory view (channels, scan lists, scan activity; needs a driver with an EEPROM engine).</summary>
    public const string Memory = "memory";

    /// <summary>The slot cards and direct controls of the Operate view (the <c>screen</c> section and <c>control</c> messages).</summary>
    public const string Slots = "slots";

    /// <summary>List the panels, in display order.</summary>
    /// <param name="profile">The configured profile.</param>
    /// <param name="driver">The running driver, or <see langword="null"/> (<c>Radio:Transport=none</c>): then the profile's static capabilities apply.</param>
    /// <returns>Panel identifiers.</returns>
    public static IReadOnlyList<string> Panels(RadioProfile profile, IRadioDriver? driver)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var capabilities = driver?.Capabilities ?? profile.Capabilities;
        var keypad = driver is null ? profile.HasKeypad : driver is IKeypad;
        var functions = FunctionList(profile, driver).Count > 0;
        var panels = new List<string>();
        if (capabilities.HasDisplayMirror)
        {
            panels.Add(Lcd);
            panels.Add(SMeter);
        }

        if (keypad)
        {
            panels.Add(Keypad);
        }

        if (functions)
        {
            panels.Add(Functions);
        }

        if (capabilities.ReportsTxFrequency)
        {
            panels.Add(Frequency);
        }

        if (capabilities.TxPaths.Count > 0)
        {
            panels.Add(Tx);
        }

        panels.Add(RxAudio);
        if (driver is QuanshengMirrorDriver)
        {
            // The simulator and serial transports: the driver reads both slots and has an EEPROM engine. Absent for
            // Transport=none.
            panels.Add(Slots);
            panels.Add(RadioSettings);
            panels.Add(Memory);
        }

        panels.Add(AiocSettings);
        return panels;
    }

    /// <summary>List the one-click functions to show.</summary>
    /// <param name="profile">The configured profile.</param>
    /// <param name="driver">The running driver, or <see langword="null"/>: then the profile's functions apply.</param>
    /// <returns>The functions in display order.</returns>
    public static IReadOnlyList<RadioFunction> FunctionList(RadioProfile profile, IRadioDriver? driver)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return driver is null ? profile.Functions : driver is IRadioFunctions functions ? functions.Functions : [];
    }
}
