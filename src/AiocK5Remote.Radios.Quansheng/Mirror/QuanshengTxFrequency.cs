// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;
using AiocK5Remote.Radios.Quansheng.Eeprom;

namespace AiocK5Remote.Radios.Quansheng.Mirror;

/// <summary>Result of the key-time TX frequency check (<see cref="QuanshengTxFrequency.Check"/>).</summary>
public enum QuanshengTxCheck
{
    /// <summary>The check passed; the frequency (possibly unknown) goes to the TX guard for the band allow-list.</summary>
    Ok = 0,

    /// <summary>The VFO or channel is not FM; the firmware transmits only in FM.</summary>
    NotFm,

    /// <summary>A memory channel is shown but its number cannot be read from the display.</summary>
    ChannelNotIdentified,

    /// <summary>A memory channel is shown by name or number only, so the memory read cannot be proven fresh.</summary>
    ChannelFrequencyNotShown,

    /// <summary>A memory channel is shown but there is no memory read to take its TX frequency from.</summary>
    MemoryNotRead,

    /// <summary>The memory channel on the radio does not match the memory read (empty slot or different frequency).</summary>
    MemoryMismatch,
}

/// <summary>Outcome of the key-time TX frequency check.</summary>
/// <param name="Result">The result.</param>
/// <param name="FrequencyHz">
/// The TX frequency in Hz for <see cref="QuanshengTxCheck.Ok"/> (null when unknown, so the guard refuses); on a failure
/// the best known value for the audit (the memory TX frequency when the channel was found, else the displayed one).
/// </param>
/// <param name="Detail">A short English description of the facts behind a failure, or <see langword="null"/>.</param>
public sealed record QuanshengTxFrequencyCheck(QuanshengTxCheck Result, long? FrequencyHz, string? Detail);

/// <summary>
/// Decides, at key time, the frequency the radio would transmit on, from the display readout of the main VFO and the
/// channels of the last memory read. Pure: no state, no I/O.
/// </summary>
/// <remarks>
/// <para>
/// Before TX the radio shows the RX frequency of the VFO; only while transmitting does it show the TX frequency
/// (<c>ui/main.c:502, 533-536</c>). A VFO keeps the displayed frequency (a VFO with a duplex offset is checked on its RX
/// frequency; the band watch while keyed sees the TX frequency the radio then shows). A memory channel takes its TX
/// frequency from the memory read: RX +/- offset clamped to the band table (<c>radio.c:505-526</c>), with reverse
/// swapping RX and TX (<c>radio.c:363-372</c>); the displayed RX frequency must match the read, as proof that the read
/// is not stale.
/// </para>
/// <para>
/// The firmware is built without <c>ENABLE_TX_WHEN_AM</c> (<c>Makefile:25</c>), so <c>RADIO_PrepareTX</c> refuses every
/// modulation other than FM (<c>radio.c:983-987</c>); FM shows its code type ("", CT, DCS, DCR) as the modulation text,
/// other modes their name (<c>ui/main.c:680-696</c>).
/// </para>
/// </remarks>
public static class QuanshengTxFrequency
{
    /// <summary>Check the key-time TX frequency.</summary>
    /// <param name="vfo">The main VFO readout, or <see langword="null"/> when the display is unknown.</param>
    /// <param name="channels">The channels of the last memory read, or <see langword="null"/> when there is none.</param>
    /// <returns>The outcome; rules are applied in a fixed order and the first match wins.</returns>
    public static QuanshengTxFrequencyCheck Check(QuanshengVfoReadout? vfo, IReadOnlyList<QuanshengChannel>? channels)
    {
        // 1. Nothing recognisable: the guard refuses an unknown frequency.
        if (vfo is null || vfo.Display == QuanshengVfoDisplay.Unknown)
        {
            return Ok(null);
        }

        // 2. The radio already transmits: the displayed frequency is the TX frequency (ui/main.c:533-536).
        if (vfo.Transmitting)
        {
            return Ok(vfo.FrequencyHz);
        }

        // 3. The display shows a modulation other than FM.
        if (vfo.Modulation is { } shown && shown != QuanshengModulation.Fm)
        {
            return new(QuanshengTxCheck.NotFm, vfo.FrequencyHz, $"the display shows {vfo.ModulationText}");
        }

        // 4. A VFO: the displayed frequency (null for a state text).
        if (!vfo.IsMemoryChannel)
        {
            return Ok(vfo.FrequencyHz);
        }

        // 5. A memory channel whose number cannot be read.
        if (vfo.Channel is not { } number)
        {
            return new(QuanshengTxCheck.ChannelNotIdentified, vfo.FrequencyHz, "the channel number is not shown");
        }

        string label = string.Create(CultureInfo.InvariantCulture, $"M{number}");

        // 6. A state text instead of the frequency: unknown.
        if (vfo.Display == QuanshengVfoDisplay.State)
        {
            return Ok(null);
        }

        // 7. No frequency on screen: the memory read cannot be proven fresh.
        if (vfo.Display is QuanshengVfoDisplay.ChannelName or QuanshengVfoDisplay.ChannelNumber || vfo.FrequencyHz is null)
        {
            string how = vfo.Display == QuanshengVfoDisplay.ChannelName ? "by name only" : "by number only";
            return new(QuanshengTxCheck.ChannelFrequencyNotShown, null, $"{label} shown {how}");
        }

        long displayedHz = vfo.FrequencyHz.Value;

        // 8. No memory read.
        if (channels is null)
        {
            return new(QuanshengTxCheck.MemoryNotRead, displayedHz, $"{label}: no memory read");
        }

        // 9. Empty (or missing) slot in the read.
        QuanshengChannel? channel = Find(channels, number - 1);
        if (channel is null || channel.IsEmpty)
        {
            return new(QuanshengTxCheck.MemoryMismatch, displayedHz, $"{label} is empty in the memory read");
        }

        long rxHz = channel.RxFrequency10Hz * 10L;
        long txConfigHz = channel.TxFrequency10Hz * 10L;
        long txHz = channel.Reverse ? rxHz : txConfigHz;

        // 10. The read says the channel is not FM.
        if (channel.Modulation != QuanshengModulation.Fm)
        {
            return new(
                QuanshengTxCheck.NotFm,
                txHz,
                $"{label} is {channel.Modulation.ToString().ToUpperInvariant()} in the memory read");
        }

        // 11. The displayed RX frequency must match the read (reverse shows the TX configuration, radio.c:363-372).
        long expectedHz = channel.Reverse ? txConfigHz : rxHz;
        bool match = vfo.FrequencyExact ? displayedHz == expectedHz : displayedHz / 1000 == expectedHz / 1000;
        if (!match)
        {
            return new(
                QuanshengTxCheck.MemoryMismatch,
                txHz,
                $"{label}: the radio shows {FormatDisplayed(displayedHz, vfo.FrequencyExact)} MHz, the memory read has RX {QuanshengBands.FormatMHz(expectedHz / 10)} MHz");
        }

        // The offset and reverse symbols on the line below (ui/main.c:705-714) must match the read too, when drawn.
        if (vfo.ModulationText is not null)
        {
            char? expectedSign = txConfigHz == rxHz
                ? null
                : channel.OffsetDirection switch
                {
                    QuanshengOffsetDirection.Plus => '+',
                    QuanshengOffsetDirection.Minus => '-',
                    _ => null,
                };
            if (vfo.OffsetSign != expectedSign || vfo.Reverse != channel.Reverse)
            {
                return new(
                    QuanshengTxCheck.MemoryMismatch,
                    txHz,
                    $"{label}: the radio shows offset '{Symbol(vfo.OffsetSign)}'{(vfo.Reverse ? " reverse" : string.Empty)}, the memory read has offset '{Symbol(expectedSign)}'{(channel.Reverse ? " reverse" : string.Empty)}");
            }
        }

        // 12. The TX frequency of the channel; the guard applies the band allow-list.
        return Ok(txHz);
    }

    private static QuanshengTxFrequencyCheck Ok(long? hz) => new(QuanshengTxCheck.Ok, hz, null);

    private static QuanshengChannel? Find(IReadOnlyList<QuanshengChannel> channels, int index)
    {
        if (index >= 0 && index < channels.Count && channels[index].Number == index)
        {
            return channels[index];
        }

        foreach (var channel in channels)
        {
            if (channel.Number == index)
            {
                return channel;
            }
        }

        return null;
    }

    private static string FormatDisplayed(long hz, bool exact) =>
        exact
            ? QuanshengBands.FormatMHz(hz / 10)
            : (hz / 1000 / 1000m).ToString("0.000", CultureInfo.InvariantCulture);

    private static string Symbol(char? sign) => sign is { } c ? c.ToString() : "none";
}
