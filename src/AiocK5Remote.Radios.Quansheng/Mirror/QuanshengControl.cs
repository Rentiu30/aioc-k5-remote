// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>A direct control of <see cref="QuanshengMirrorDriver.ExecuteControlAsync"/>: a goal reached with key presses.</summary>
public enum QuanshengControlKind
{
    /// <summary>Make a slot (A or B) the main slot (F then 2 when it is not).</summary>
    SelectSlot = 0,

    /// <summary>Switch a slot to VFO or memory mode (F then 3).</summary>
    SetMode,

    /// <summary>Set the TX power of a slot to L, M or H (F then 6, once or twice).</summary>
    SetPower,

    /// <summary>Switch the VFO of a slot to a band 0..6 (F then 1 until the band is shown).</summary>
    SetBand,

    /// <summary>Type a VFO frequency (six or seven kHz digits).</summary>
    SetFrequency,

    /// <summary>Type a memory channel number (three digits).</summary>
    SelectChannel,

    /// <summary>One step up or down (UP or DOWN).</summary>
    Step,

    /// <summary>Toggle the reverse of the repeater offset (F then 8).</summary>
    ToggleReverse,

    /// <summary>Start the channel scan (MR) or frequency scan (VFO): a long press of * without F.</summary>
    StartScan,

    /// <summary>Stop the running scan (EXIT).</summary>
    StopScan,

    /// <summary>Open the CTCSS/DCS code scanner (F then *).</summary>
    CodeScan,

    /// <summary>Open the frequency counter (F then 4).</summary>
    FrequencyCounter,

    /// <summary>Leave the code scanner or the frequency counter (EXIT).</summary>
    LeaveScanner,

    /// <summary>Toggle the FM broadcast radio (F then 0).</summary>
    FmRadio,

    /// <summary>Recall the call channel (F then 9).</summary>
    CallChannel,

    /// <summary>Toggle the keypad lock (a long press of F).</summary>
    ToggleLock,

    /// <summary>Open the radio menu (MENU).</summary>
    OpenMenu,

    /// <summary>Go back to the main screen (EXIT, up to three times).</summary>
    LeaveScreen,
}

/// <summary>A direct control request, as parsed from the control protocol.</summary>
/// <param name="Kind">The control.</param>
/// <param name="Slot">The slot it acts on (0 = A, 1 = B), or <see langword="null"/> for the main slot or a control without a slot.</param>
/// <param name="Value">
/// The value: <c>vfo</c>/<c>mr</c> (<see cref="QuanshengControlKind.SetMode"/>), <c>L</c>/<c>M</c>/<c>H</c>
/// (<see cref="QuanshengControlKind.SetPower"/>), a band 0..6, a frequency in Hz, a channel 1..200 or <c>up</c>/<c>down</c>;
/// <see langword="null"/> for the controls without a value.
/// </param>
public sealed record QuanshengControlRequest(QuanshengControlKind Kind, int? Slot, string? Value)
{
    private static readonly Dictionary<string, QuanshengControlKind> Ids = new(StringComparer.Ordinal)
    {
        ["select-slot"] = QuanshengControlKind.SelectSlot,
        ["set-mode"] = QuanshengControlKind.SetMode,
        ["set-power"] = QuanshengControlKind.SetPower,
        ["set-band"] = QuanshengControlKind.SetBand,
        ["set-frequency"] = QuanshengControlKind.SetFrequency,
        ["select-channel"] = QuanshengControlKind.SelectChannel,
        ["step"] = QuanshengControlKind.Step,
        ["reverse"] = QuanshengControlKind.ToggleReverse,
        ["scan-start"] = QuanshengControlKind.StartScan,
        ["scan-stop"] = QuanshengControlKind.StopScan,
        ["code-scan"] = QuanshengControlKind.CodeScan,
        ["fc"] = QuanshengControlKind.FrequencyCounter,
        ["scanner-stop"] = QuanshengControlKind.LeaveScanner,
        ["fm"] = QuanshengControlKind.FmRadio,
        ["call"] = QuanshengControlKind.CallChannel,
        ["lock"] = QuanshengControlKind.ToggleLock,
        ["menu"] = QuanshengControlKind.OpenMenu,
        ["leave"] = QuanshengControlKind.LeaveScreen,
    };

    /// <summary>Gets every wire id of a control, in the order of <see cref="QuanshengControlKind"/>.</summary>
    public static IReadOnlyCollection<string> WireIds => Ids.Keys;

    /// <summary>
    /// Gets the step of the target band's VFO in 10 Hz units for <see cref="QuanshengControlKind.SetFrequency"/> (from
    /// the last memory read), or <see langword="null"/> when unknown: the digits are then the nearest kHz and the display
    /// decides.
    /// </summary>
    public int? Step10Hz { get; init; }

    /// <summary>Gets a value indicating whether the control acts on a VFO slot (it needs the main screen).</summary>
    public bool IsSlotControl => Kind is QuanshengControlKind.SelectSlot or QuanshengControlKind.SetMode
        or QuanshengControlKind.SetPower or QuanshengControlKind.SetBand or QuanshengControlKind.SetFrequency
        or QuanshengControlKind.SelectChannel or QuanshengControlKind.Step or QuanshengControlKind.ToggleReverse;

    /// <summary>Tell whether a wire id names a control.</summary>
    /// <param name="id">The id, for example <c>set-power</c>.</param>
    /// <returns><see langword="true"/> for a known id.</returns>
    public static bool IsKnown(string? id) => id is not null && Ids.ContainsKey(id);

    /// <summary>Parse a control from its wire id, slot and value.</summary>
    /// <param name="id">The wire id (<c>select-slot</c>, <c>set-mode</c>, <c>set-power</c>, ...).</param>
    /// <param name="slot">The slot 0 or 1, or <see langword="null"/>.</param>
    /// <param name="value">The value, or <see langword="null"/>.</param>
    /// <param name="request">The request, when valid.</param>
    /// <param name="error">
    /// <c>unknown-control</c> for an unknown id, <c>invalid-value</c> for a missing or wrong slot or value; otherwise
    /// <see langword="null"/>.
    /// </param>
    /// <returns><see langword="true"/> when the request is valid.</returns>
    public static bool TryParse(string? id, int? slot, string? value, out QuanshengControlRequest request, out string? error)
    {
        request = null!;
        if (id is null || !Ids.TryGetValue(id, out var kind))
        {
            error = QuanshengControlResult.UnknownControl;
            return false;
        }

        error = QuanshengControlResult.InvalidValue;
        if (slot is not (null or 0 or 1) || (kind == QuanshengControlKind.SelectSlot && slot is null))
        {
            return false;
        }

        string? v = value?.Trim();
        bool valid = kind switch
        {
            QuanshengControlKind.SetMode => v is "vfo" or "mr",
            QuanshengControlKind.SetPower => v is "L" or "M" or "H",
            QuanshengControlKind.SetBand => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int band) && band is >= 0 and <= 6,
            QuanshengControlKind.SetFrequency => long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out long hz) && hz > 0,
            QuanshengControlKind.SelectChannel => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int channel) && channel is >= 1 and <= 200,
            QuanshengControlKind.Step => v is "up" or "down",
            _ => true,
        };
        if (!valid)
        {
            return false;
        }

        error = null;
        request = new QuanshengControlRequest(kind, slot, v);
        return true;
    }
}

/// <summary>The outcome of a direct control.</summary>
/// <param name="Ok">Whether the display shows the goal.</param>
/// <param name="Error">
/// <see langword="null"/> when <paramref name="Ok"/>, otherwise one of the error ids of this type (for example
/// <see cref="GaveUp"/>).
/// </param>
/// <param name="Message">What happened, for the operator (for example <c>Power H.</c> or what the display shows on a give-up).</param>
/// <param name="KeysSent">How many key presses were sent (never a PTT key).</param>
public sealed record QuanshengControlResult(bool Ok, string? Error, string Message, int KeysSent)
{
    /// <summary>The radio is not connected or its display is not mirrored.</summary>
    public const string NotConnected = "not-connected";

    /// <summary>The radio memory (EEPROM) is read or written.</summary>
    public const string MemoryBusy = "memory-busy";

    /// <summary>The radio transmits or a PTT key request is in flight; nothing (more) was sent.</summary>
    public const string Transmitting = "transmitting";

    /// <summary>Another direct control or a function macro runs.</summary>
    public const string Busy = "busy";

    /// <summary>The radio does not show the main screen this control needs (or the keypad is locked, or a scan runs).</summary>
    public const string NotMainScreen = "not-main-screen";

    /// <summary>The value cannot be entered on the radio (for example a frequency outside its range); nothing was sent.</summary>
    public const string InvalidValue = "invalid-value";

    /// <summary>The control needs the slot in VFO mode.</summary>
    public const string VfoOnly = "vfo-only";

    /// <summary>The control needs the slot in memory mode.</summary>
    public const string MrOnly = "mr-only";

    /// <summary>The display did not show the goal after the bounded retries.</summary>
    public const string GaveUp = "gave-up";

    /// <summary>The control id is unknown.</summary>
    public const string UnknownControl = "unknown-control";

    /// <summary>A successful result.</summary>
    /// <param name="message">What the display shows.</param>
    /// <param name="keysSent">The key presses sent.</param>
    /// <returns>The result.</returns>
    public static QuanshengControlResult Success(string message, int keysSent) => new(true, null, message, keysSent);

    /// <summary>A failed result.</summary>
    /// <param name="error">The error id.</param>
    /// <param name="message">Why, for the operator.</param>
    /// <param name="keysSent">The key presses sent.</param>
    /// <returns>The result.</returns>
    public static QuanshengControlResult Failure(string error, string message, int keysSent) => new(false, error, message, keysSent);
}
