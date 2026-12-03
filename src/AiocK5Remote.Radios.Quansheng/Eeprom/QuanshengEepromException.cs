// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>Why an EEPROM session or operation was refused or stopped.</summary>
public enum QuanshengEepromRefusal
{
    /// <summary>The radio is not connected or the link is down.</summary>
    NotConnected,

    /// <summary>Another EEPROM session is running.</summary>
    Busy,

    /// <summary>The mirror PTT is keyed or a key request is in flight.</summary>
    Transmitting,

    /// <summary>The radio has not answered the dock Hello on this link, so its lock state is unknown.</summary>
    NoVersionReply,

    /// <summary>
    /// The radio has a custom AES key or shows its lock screen: the firmware answers reads with zeros and silently
    /// skips writes (<c>app/uart.c:361-367</c>, <c>app/uart.c:396-417</c>).
    /// </summary>
    Locked,

    /// <summary>The firmware is not QuanshengDock 0.32.21q, the only version whose EEPROM layout was verified.</summary>
    UnsupportedFirmware,

    /// <summary>A write touches a region outside <see cref="QuanshengEepromMap.WritableRanges"/>; nothing was written.</summary>
    ForbiddenRegion,

    /// <summary>The radio did not answer an EEPROM frame, also after the retries.</summary>
    NoReply,

    /// <summary>The radio link was lost or replaced during the session.</summary>
    LinkLost,

    /// <summary>
    /// A mirrored keypad key is held or a function macro runs: a key event can make the firmware write its settings back
    /// from RAM (<c>app/app.c:1566-1576</c>, <c>app/app.c:1846-1851</c>), so no session starts until it ends.
    /// </summary>
    KeypadActive,
}

/// <summary>An EEPROM session or operation was refused or stopped; <see cref="Refusal"/> tells why.</summary>
public sealed class QuanshengEepromException : Exception
{
    /// <summary>Create the exception.</summary>
    /// <param name="refusal">Why the session or operation was refused or stopped.</param>
    /// <param name="message">Human-readable description.</param>
    public QuanshengEepromException(QuanshengEepromRefusal refusal, string message)
        : base(message)
    {
        Refusal = refusal;
    }

    /// <summary>Create the exception with the error that caused it.</summary>
    /// <param name="refusal">Why the session or operation was refused or stopped.</param>
    /// <param name="message">Human-readable description.</param>
    /// <param name="innerException">The underlying error.</param>
    public QuanshengEepromException(QuanshengEepromRefusal refusal, string message, Exception? innerException)
        : base(message, innerException)
    {
        Refusal = refusal;
    }

    /// <summary>Gets why the session or operation was refused or stopped.</summary>
    public QuanshengEepromRefusal Refusal { get; }
}
