// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Radios.Quansheng.Eeprom;

namespace AiocK5Remote.Radios.Quansheng.Simulator;

/// <summary>How the radio shows a memory channel (<c>CHANNEL_DISPLAY_MODE</c>, in the order of <c>settings.h:119-124</c>).</summary>
public enum QuanshengChannelDisplayMode
{
    /// <summary>The frequency in the big digits (<c>MDF_FREQUENCY</c>).</summary>
    Frequency = 0,

    /// <summary>The channel number <c>CH-nnn</c> (<c>MDF_CHANNEL</c>).</summary>
    ChannelNumber = 1,

    /// <summary>The channel name only (<c>MDF_NAME</c>).</summary>
    Name = 2,

    /// <summary>The name, and the frequency in small text below it (<c>MDF_NAME_FREQ</c>).</summary>
    NameFrequency = 3,
}

/// <summary>
/// The main VFO the simulated radio shows (see <see cref="QuanshengFirmwareModel.ShowMainVfo"/>): a frequency-mode VFO
/// or a memory channel, with what decides whether a PTT press transmits.
/// </summary>
public sealed record QuanshengSimulatedVfo
{
    /// <summary>Gets the 0-based memory channel, or <see langword="null"/> for a VFO in frequency mode.</summary>
    public int? Channel { get; init; }

    /// <summary>Gets the stored RX frequency in 10 Hz units.</summary>
    public uint RxFrequency10Hz { get; init; } = 14_550_000;

    /// <summary>Gets the duplex offset direction.</summary>
    public QuanshengOffsetDirection OffsetDirection { get; init; }

    /// <summary>Gets the duplex offset in 10 Hz units.</summary>
    public uint Offset10Hz { get; init; }

    /// <summary>Gets a value indicating whether RX and TX are swapped.</summary>
    public bool Reverse { get; init; }

    /// <summary>Gets the modulation; the firmware transmits only in FM.</summary>
    public QuanshengModulation Modulation { get; init; } = QuanshengModulation.Fm;

    /// <summary>Gets the TX code type, printed as the FM modulation text ("", CT, DCS, DCR).</summary>
    public QuanshengToneType TxTone { get; init; }

    /// <summary>Gets the TX power.</summary>
    public QuanshengPower Power { get; init; } = QuanshengPower.Low;

    /// <summary>Gets a value indicating whether the channel is narrow.</summary>
    public bool Narrow { get; init; }

    /// <summary>Gets the channel name (empty: the firmware shows <c>CH-nnn</c> instead).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the channel display mode, used for memory channels only.</summary>
    public QuanshengChannelDisplayMode DisplayMode { get; init; } = QuanshengChannelDisplayMode.NameFrequency;

    /// <summary>Gets a value indicating whether the radio refuses this TX frequency (<c>TX_freq_check</c>, <c>radio.c:963-969</c>).</summary>
    public bool TxLocked { get; init; }

    /// <summary>Gets a value indicating whether a scan runs; a PTT press then stops it and does not transmit (<c>app/generic.c:150-160</c>).</summary>
    public bool Scanning { get; init; }

    /// <summary>Gets a replacement for the channel label (for example <c>M2-</c> while a number is typed), or <see langword="null"/>.</summary>
    public string? ChannelLabelOverride { get; init; }

    /// <summary>Gets the frequency of the TX configuration: RX +/- offset clamped to the band table (<c>radio.c:505-526</c>).</summary>
    public uint TxConfig10Hz => new QuanshengChannel
    {
        RxFrequency10Hz = RxFrequency10Hz,
        OffsetDirection = OffsetDirection,
        Offset10Hz = Offset10Hz,
    }.TxFrequency10Hz;

    /// <summary>The frequency the display shows: RX before TX, TX while transmitting; reverse swaps them (<c>radio.c:363-372</c>).</summary>
    /// <param name="transmitting">Whether the radio transmits.</param>
    /// <returns>The frequency in 10 Hz units.</returns>
    public uint Shown10Hz(bool transmitting) =>
        transmitting
            ? (Reverse ? RxFrequency10Hz : TxConfig10Hz)
            : (Reverse ? TxConfig10Hz : RxFrequency10Hz);

    /// <summary>Show a stored memory channel.</summary>
    /// <param name="channel">The channel (for example from <see cref="QuanshengChannelCodec.Decode"/>).</param>
    /// <param name="mode">The channel display mode.</param>
    /// <returns>The VFO.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="channel"/> is <see langword="null"/>.</exception>
    public static QuanshengSimulatedVfo FromChannel(QuanshengChannel channel, QuanshengChannelDisplayMode mode)
    {
        ArgumentNullException.ThrowIfNull(channel);
        return new QuanshengSimulatedVfo
        {
            Channel = channel.Number,
            RxFrequency10Hz = channel.RxFrequency10Hz,
            OffsetDirection = channel.OffsetDirection,
            Offset10Hz = channel.Offset10Hz,
            Reverse = channel.Reverse,
            Modulation = channel.Modulation,
            TxTone = channel.TxTone.Type,
            Power = channel.Power,
            Narrow = channel.Bandwidth == QuanshengBandwidth.Narrow,
            Name = channel.Name,
            DisplayMode = mode,
        };
    }
}
