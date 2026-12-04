// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>Which screen the mirrored radio display shows (see <see cref="QuanshengLcdModel.Screen"/>).</summary>
public enum QuanshengScreenKind
{
    /// <summary>Nothing is drawn yet (or everything was cleared).</summary>
    Unknown = 0,

    /// <summary>The main screen with both VFO slots (a VFO marker on rows 1 and 5, <c>ui/main.c:416-431</c>).</summary>
    Main,

    /// <summary>The radio menu (the cursor <c>NN.MM</c> at x 2 on row 7, <c>ui/menu.c:470-472</c>).</summary>
    Menu,

    /// <summary>The CTCSS/DCS code scanner or the frequency counter (<c>FREQ:</c> at x 2 on row 2, <c>ui/scanner.c:39-46</c>).</summary>
    Scanner,

    /// <summary>The FM broadcast radio (the status-bar FM flag and none of the screens above, <c>ui/fmradio.c:34-87</c>).</summary>
    FmRadio,

    /// <summary>The keypad lock hint <c>Long press #</c> (<c>ui/main.c:337-343</c>).</summary>
    Locked,

    /// <summary>Something else (for example a popup or a screen this model does not classify).</summary>
    Other,
}

/// <summary>A structured readout of the whole display: the screen kind, both VFO slots and the status-bar flags.</summary>
/// <param name="Kind">The screen the display shows.</param>
/// <param name="MainSlot">
/// The main (transmit) slot: 0 for slot A (marker on row 1), 1 for slot B (marker on row 5), or <see langword="null"/> when
/// no main marker is drawn.
/// </param>
/// <param name="SlotA">Slot A (firmware line 0, model row 1), or <see langword="null"/> when its marker is not drawn.</param>
/// <param name="SlotB">Slot B (firmware line 4, model row 5), or <see langword="null"/> when its marker is not drawn.</param>
/// <param name="ScanIndicator">
/// The status-bar scan indicator (<c>ui/status.c:112-131</c>): <c>1</c>, <c>2</c> or <c>*</c> for a channel scan of
/// scan list LIST1, LIST2 or ALL (<c>SList</c>), <c>S</c> for a frequency scan or the code scanner/frequency counter;
/// <see langword="null"/> when nothing scans.
/// </param>
/// <param name="FmRadio">Whether the status bar shows the FM broadcast radio flag.</param>
/// <param name="KeyLock">Whether the status bar shows the keypad lock flag.</param>
/// <param name="Transmitting">Whether the status bar shows the TX flag.</param>
public sealed record QuanshengMainScreen(
    QuanshengScreenKind Kind,
    int? MainSlot,
    QuanshengVfoReadout? SlotA,
    QuanshengVfoReadout? SlotB,
    char? ScanIndicator,
    bool FmRadio,
    bool KeyLock,
    bool Transmitting);
