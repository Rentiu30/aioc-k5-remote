// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from QuanshengDock by nicsure ("code by -nicsure- 2024"),
// https://github.com/nicsure/QuanshengDock, commit 103acd3, file QuanshengDock/Serial/Comms.cs, GPL-2.0.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-11-29: UiPacket() case 6 reduced to WPF-free flag decoding; bit names corrected per firmware ui/status.c, battery clamp removed.

using System.Diagnostics.CodeAnalysis;

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>Decoded status bar (UI element type 6).</summary>
/// <param name="V1">Raw first flag byte.</param>
/// <param name="V2">Raw second flag byte.</param>
/// <param name="ScanIndicator">Scan indicator character (<c>1</c>, <c>2</c>, <c>*</c> or <c>S</c>), or <see langword="null"/> when not scanning.</param>
/// <param name="BatteryVolts">Battery voltage in volts (length byte × 0.04 V).</param>
public sealed record QuanshengStatusBar(byte V1, byte V2, char? ScanIndicator, double BatteryVolts)
{
    /// <summary>Gets a value indicating whether the radio transmits (V1 bit 0).</summary>
    public bool Tx => (V1 & 0x01) != 0;

    /// <summary>Gets a value indicating whether the radio receives (V1 bit 1).</summary>
    public bool Rx => (V1 & 0x02) != 0;

    /// <summary>Gets a value indicating whether the radio is in power save (V1 bit 2).</summary>
    public bool PowerSave => (V1 & 0x04) != 0;

    /// <summary>Gets a value indicating NOAA mode (V1 bit 3; only in builds with NOAA support).</summary>
    public bool Noaa => (V1 & 0x08) != 0;

    /// <summary>Gets the DTMF indicator (V1 bit 4; the firmware sets it when the radio was killed by DTMF).</summary>
    public bool Dtmf => (V1 & 0x10) != 0;

    /// <summary>Gets a value indicating whether the FM broadcast radio is on (V1 bit 5).</summary>
    public bool FmRadio => (V1 & 0x20) != 0;

    /// <summary>Gets the voice prompt indicator (V1 bit 6; only in builds with voice support).</summary>
    public bool VoicePrompt => (V1 & 0x40) != 0;

    /// <summary>Gets the dual-watch indicator "TDR1", dual watch active (V1 bit 7).</summary>
    public bool DualWatch1 => (V1 & 0x80) != 0;

    /// <summary>Gets the dual-watch indicator "TDR2", dual watch enabled but not active (V2 bit 0).</summary>
    public bool DualWatch2 => (V2 & 0x01) != 0;

    /// <summary>Gets a value indicating cross-band operation (V2 bit 1).</summary>
    public bool CrossBand => (V2 & 0x02) != 0;

    /// <summary>Gets a value indicating whether VOX is on (V2 bit 2).</summary>
    public bool Vox => (V2 & 0x04) != 0;

    /// <summary>Gets a value indicating whether the keypad is locked (V2 bit 3).</summary>
    public bool KeyLock => (V2 & 0x08) != 0;

    /// <summary>Gets a value indicating whether the F key is active (V2 bit 4).</summary>
    public bool FKey => (V2 & 0x10) != 0;

    /// <summary>Gets a value indicating whether the radio charges over USB-C (V2 bit 5).</summary>
    public bool UsbCharging => (V2 & 0x20) != 0;

    /// <summary>Decode status bar values.</summary>
    /// <param name="v1">First flag byte.</param>
    /// <param name="v2">Second flag byte.</param>
    /// <param name="v3">Scan indicator character, 0 when none.</param>
    /// <param name="length">Length byte (battery voltage in 10 mV units shifted right by 2).</param>
    /// <returns>The decoded status bar.</returns>
    public static QuanshengStatusBar Decode(byte v1, byte v2, byte v3, byte length) =>
        new(v1, v2, v3 == 0 ? null : (char)v3, length * 0.04);

    /// <summary>Decode a status bar element.</summary>
    /// <param name="element">A UI element.</param>
    /// <param name="statusBar">The decoded status bar when <paramref name="element"/> is a status bar.</param>
    /// <returns><see langword="true"/> if <paramref name="element"/> is a status bar.</returns>
    public static bool TryDecode(QuanshengUiElement element, [NotNullWhen(true)] out QuanshengStatusBar? statusBar)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Type != QuanshengUiElementType.StatusBar)
        {
            statusBar = null;
            return false;
        }

        statusBar = Decode(element.V1, element.V2, element.V3, element.Length);
        return true;
    }
}
