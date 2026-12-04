// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Radios.Quansheng.Eeprom;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>What the main VFO line of the radio display shows (firmware <c>ui/main.c:504-631</c>).</summary>
public enum QuanshengVfoDisplay
{
    /// <summary>Nothing recognisable (a menu, a cleared row, or no main VFO marker yet).</summary>
    Unknown = 0,

    /// <summary>A VFO (frequency mode) with its frequency in the big digits.</summary>
    Frequency,

    /// <summary>A memory channel in the FREQ channel display mode: the frequency in the big digits.</summary>
    ChannelFrequency,

    /// <summary>A memory channel in the NAME + FREQ display mode: the name, and the frequency in small text below it.</summary>
    ChannelNameFrequency,

    /// <summary>A memory channel in the NAME display mode: only the name, no frequency.</summary>
    ChannelName,

    /// <summary>A memory channel in the CHANNEL display mode (<c>CH-nnn</c>): no frequency.</summary>
    ChannelNumber,

    /// <summary>A VFO state text instead of the frequency (BUSY, BAT LOW, TX DISABLE, TIMEOUT, ALARM, VOLT HIGH).</summary>
    State,
}

/// <summary>A structured readout of the main (active) VFO of the radio display.</summary>
/// <param name="Display">What the VFO line shows.</param>
/// <param name="IsMemoryChannel">Whether the channel label is a memory channel (<c>M…</c>) or the display is a channel name or number.</param>
/// <param name="Channel">The 1-based memory channel number as displayed (<c>M22</c> = 22), or <see langword="null"/> when unknown.</param>
/// <param name="FrequencyHz">
/// The displayed frequency in Hz (before TX the RX frequency, while transmitting the TX frequency), or
/// <see langword="null"/> when the display shows none.
/// </param>
/// <param name="FrequencyExact">
/// Whether <paramref name="FrequencyHz"/> has the full 10 Hz resolution; otherwise it is the upper bound of the displayed
/// kHz (+990 Hz).
/// </param>
/// <param name="Name">The channel name, or <see langword="null"/> when none is shown.</param>
/// <param name="Modulation">
/// The modulation read from the modulation text (an empty text, CT, DCS or DCR is FM), or <see langword="null"/> when the
/// text is absent or not recognised.
/// </param>
/// <param name="ModulationText">The raw modulation text, trimmed, or <see langword="null"/> when absent.</param>
/// <param name="OffsetSign">The duplex offset sign (<c>+</c> or <c>-</c>) shown on the line below, or <see langword="null"/>.</param>
/// <param name="Reverse">Whether the reverse symbol (<c>R</c>) is shown.</param>
/// <param name="State">The VFO state text when <paramref name="Display"/> is <see cref="QuanshengVfoDisplay.State"/>.</param>
/// <param name="Transmitting">
/// Whether the radio shows that it transmits on this slot: for the main slot the status-bar TX flag or the <c>TX</c>
/// label, for the other slot the <c>TX</c> label on its own row.
/// </param>
/// <param name="Power">
/// The TX power letter <c>L</c>, <c>M</c> or <c>H</c> (SmallText at x 46 on the third row of the slot, drawn only while the
/// slot shows no state text, <c>ui/main.c:698-703</c>), or <see langword="null"/> when not shown.
/// </param>
/// <param name="Narrow">Whether the narrow-band symbol <c>N</c> is shown (x 70 on the third row, <c>ui/main.c:716-717</c>).</param>
/// <param name="ScanList1">
/// Whether the scan list 1 mark <c>I</c> is shown (SmallText at x 113 on the slot row, memory channels only,
/// <c>ui/main.c:548-553</c>).
/// </param>
/// <param name="ScanList2">Whether the scan list 2 mark <c>II</c> is shown (x 117 on the slot row, <c>ui/main.c:548-553</c>).</param>
/// <param name="Compander">Whether the compander mark <c>C</c> is shown (x 123 on the slot row, <c>ui/main.c:561-564, 641-644</c>).</param>
/// <param name="Receiving">Whether the <c>RX</c> label is shown (SmallBold at x 14 on the slot row, <c>ui/main.c:451-455</c>).</param>
/// <param name="VfoBand">
/// The band index 0..6 of a VFO from its label <c>F1</c>..<c>F7</c> (<c>F7+</c> from 1 GHz; the label is
/// <c>1 + ScreenChannel - FREQ_CHANNEL_FIRST</c>, <c>ui/main.c:473</c>), or <see langword="null"/> for a memory channel
/// or when no VFO label is shown.
/// </param>
public sealed record QuanshengVfoReadout(
    QuanshengVfoDisplay Display,
    bool IsMemoryChannel,
    int? Channel,
    long? FrequencyHz,
    bool FrequencyExact,
    string? Name,
    QuanshengModulation? Modulation,
    string? ModulationText,
    char? OffsetSign,
    bool Reverse,
    string? State,
    bool Transmitting,
    char? Power = null,
    bool Narrow = false,
    bool ScanList1 = false,
    bool ScanList2 = false,
    bool Compander = false,
    bool Receiving = false,
    int? VfoBand = null);

/// <summary>What the radio display showed after a mark (see <see cref="QuanshengLcdModel.TxIndicationSince"/>).</summary>
/// <param name="Transmitting">Whether a TX indicator (status-bar TX flag or the <c>TX</c> label on the main VFO) arrived after the mark.</param>
/// <param name="Refusal">The refusal state text (for example <c>TX DISABLE</c>) drawn on the main VFO after the mark, or <see langword="null"/>.</param>
public readonly record struct QuanshengTxIndication(bool Transmitting, string? Refusal);
