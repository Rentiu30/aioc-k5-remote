// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>
/// Radio key codes for <see cref="QuanshengCommandId.KeyPress"/>. The release code 19 is
/// <see cref="QuanshengProtocol.KeyReleaseCode"/>, not a member.
/// </summary>
public enum QuanshengKey : byte
{
    /// <summary>Digit 0.</summary>
    Key0 = 0,

    /// <summary>Digit 1.</summary>
    Key1 = 1,

    /// <summary>Digit 2.</summary>
    Key2 = 2,

    /// <summary>Digit 3.</summary>
    Key3 = 3,

    /// <summary>Digit 4.</summary>
    Key4 = 4,

    /// <summary>Digit 5.</summary>
    Key5 = 5,

    /// <summary>Digit 6.</summary>
    Key6 = 6,

    /// <summary>Digit 7.</summary>
    Key7 = 7,

    /// <summary>Digit 8.</summary>
    Key8 = 8,

    /// <summary>Digit 9.</summary>
    Key9 = 9,

    /// <summary>MENU key.</summary>
    Menu = 10,

    /// <summary>UP key.</summary>
    Up = 11,

    /// <summary>DOWN key.</summary>
    Down = 12,

    /// <summary>EXIT key.</summary>
    Exit = 13,

    /// <summary>STAR (*) key.</summary>
    Star = 14,

    /// <summary>F (#) key.</summary>
    F = 15,

    /// <summary>PTT. Only <see cref="QuanshengCommands.PttPress"/> may send it, with a valid transmit permit.</summary>
    Ptt = 16,

    /// <summary>Lower side key.</summary>
    Side2 = 17,

    /// <summary>Upper side key.</summary>
    Side1 = 18,
}
