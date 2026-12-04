// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;
using System.Text.Json;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Radios.Quansheng.Mirror;
using AiocK5Remote.Server.Memory;

namespace AiocK5Remote.Server.Radio;

/// <summary>The <c>screen</c> section of <c>/ws/control</c>: what the radio display shows, joined with the last memory read.</summary>
/// <param name="Kind"><c>unknown</c>, <c>main</c>, <c>menu</c>, <c>scanner</c>, <c>fm-radio</c>, <c>locked</c> or <c>other</c>.</param>
/// <param name="ActiveSlot">The main (transmit) slot: 0 = A, 1 = B, or <see langword="null"/>.</param>
/// <param name="Scan">The scan state.</param>
/// <param name="FmRadio">Whether the FM broadcast radio is on.</param>
/// <param name="KeyLock">Whether the keypad is locked.</param>
/// <param name="ControlBusy">Whether a direct control or a function macro presses keys right now.</param>
/// <param name="MemoryBusy">Whether a radio memory (EEPROM) session runs.</param>
/// <param name="MemoryReadUtc">When the memory was last read (ISO 8601), or <see langword="null"/>.</param>
/// <param name="Slots">Slot A and slot B, in this order.</param>
internal sealed record ScreenDto(
    string Kind,
    int? ActiveSlot,
    ScanDto Scan,
    bool FmRadio,
    bool KeyLock,
    bool ControlBusy,
    bool MemoryBusy,
    string? MemoryReadUtc,
    IReadOnlyList<SlotDto> Slots);

/// <summary>The scan state of the screen section.</summary>
/// <param name="Running">Whether a channel or frequency scan runs (not the code scanner or the frequency counter).</param>
/// <param name="Kind"><c>channels</c> or <c>frequency</c>, or <see langword="null"/>.</param>
/// <param name="List">The scan list of a channel scan: <c>1</c>, <c>2</c> or <c>all</c>, or <see langword="null"/>.</param>
internal sealed record ScanDto(bool Running, string? Kind, string? List);

/// <summary>One VFO slot of the screen section (see <see cref="QuanshengVfoReadout"/>).</summary>
/// <param name="Present">Whether the display shows the slot (its VFO marker is drawn).</param>
/// <param name="Active">Whether it is the main (transmit) slot.</param>
/// <param name="Display">What the slot line shows (<see cref="QuanshengVfoDisplay"/> in camelCase).</param>
/// <param name="Memory">Whether it shows a memory channel.</param>
/// <param name="Channel">The memory channel number 1..200, or <see langword="null"/>.</param>
/// <param name="Name">The channel name (display, else the memory read), or <see langword="null"/>.</param>
/// <param name="FrequencyHz">The displayed frequency, or <see langword="null"/>.</param>
/// <param name="Exact">Whether the displayed frequency has the 10 Hz digits.</param>
/// <param name="Modulation"><c>fm</c>, <c>am</c>, <c>usb</c>, <c>byp</c> or <c>raw</c>, or <see langword="null"/> (read-only).</param>
/// <param name="ModulationText">The raw modulation text (for example <c>CT</c>), or <see langword="null"/>.</param>
/// <param name="Power"><c>L</c>, <c>M</c> or <c>H</c>, or <see langword="null"/>.</param>
/// <param name="Narrow">Whether the narrow-band mark is shown (read-only).</param>
/// <param name="OffsetSign"><c>+</c> or <c>-</c>, or <see langword="null"/>.</param>
/// <param name="Reverse">Whether the reverse mark is shown.</param>
/// <param name="ScanList1">Whether the scan list 1 mark is shown.</param>
/// <param name="ScanList2">Whether the scan list 2 mark is shown.</param>
/// <param name="State">A VFO state text (for example <c>TX DISABLE</c>), or <see langword="null"/>.</param>
/// <param name="Transmitting">Whether the radio shows that it transmits on this slot.</param>
/// <param name="Receiving">Whether the <c>RX</c> label is shown.</param>
/// <param name="RxOnly">Whether the modulation is known and not FM (the firmware transmits only in FM).</param>
/// <param name="Band">The band index 0..6 (VFO label, else the displayed frequency), or <see langword="null"/>.</param>
/// <param name="StepHz">The step in Hz from the memory read (VFO record of the band, or the channel), or <see langword="null"/>.</param>
/// <param name="ChannelInfo">The memory channel from the last read, or <see langword="null"/>.</param>
/// <param name="MemoryMatch">
/// For a memory channel with a memory read: whether the displayed RX frequency matches the read; <see langword="null"/>
/// when it cannot be compared.
/// </param>
internal sealed record SlotDto(
    bool Present,
    bool Active,
    string Display,
    bool Memory,
    int? Channel,
    string? Name,
    long? FrequencyHz,
    bool Exact,
    string? Modulation,
    string? ModulationText,
    string? Power,
    bool Narrow,
    string? OffsetSign,
    bool Reverse,
    bool ScanList1,
    bool ScanList2,
    string? State,
    bool Transmitting,
    bool Receiving,
    bool RxOnly,
    int? Band,
    int? StepHz,
    ChannelInfoDto? ChannelInfo,
    bool? MemoryMatch);

/// <summary>A memory channel of the last read, as the radio uses it now (with the displayed reverse applied).</summary>
/// <param name="Name">The stored name.</param>
/// <param name="RxHz">The frequency the radio receives on.</param>
/// <param name="TxHz">The frequency the radio transmits on (with reverse: the stored RX frequency).</param>
/// <param name="OffsetHz">The stored offset.</param>
/// <param name="Duplex"><c>+</c>, <c>-</c> or empty.</param>
/// <param name="RxTone">The receive tone (empty, <c>88.5</c>, <c>D023N</c>, <c>D023I</c>).</param>
/// <param name="TxTone">The transmit tone.</param>
/// <param name="Bandwidth"><c>Wide</c> or <c>Narrow</c>.</param>
/// <param name="Power"><c>Low</c>, <c>Mid</c> or <c>High</c> (as stored; the display shows the current power).</param>
/// <param name="ScanList1">Whether the channel is in scan list 1.</param>
/// <param name="ScanList2">Whether the channel is in scan list 2.</param>
internal sealed record ChannelInfoDto(
    string Name,
    long RxHz,
    long TxHz,
    long OffsetHz,
    string Duplex,
    string RxTone,
    string TxTone,
    string Bandwidth,
    string Power,
    bool ScanList1,
    bool ScanList2);

/// <summary>Builds the <c>screen</c> section (pure mapping) and looks up VFO steps in the last memory read.</summary>
internal static class RadioScreenView
{
    /// <summary>The highest error of a frequency shown without the 10 Hz digits (the upper bound of the shown kHz).</summary>
    private const long InexactWindowHz = 990;

    private static readonly SlotDto[] NoSlots = [];

    /// <summary>Build the screen section of a radio.</summary>
    /// <param name="radio">The radio host.</param>
    /// <param name="memory">The last memory read.</param>
    /// <returns>The section, or <see langword="null"/> when the radio is not the Quansheng mirror driver.</returns>
    public static ScreenDto? For(RadioHost radio, RadioMemoryChannels memory)
    {
        ArgumentNullException.ThrowIfNull(radio);
        ArgumentNullException.ThrowIfNull(memory);
        return radio.QuanshengDriver is { } driver
            // The displayed readout: a redraw in progress (every scan step) never reaches the page half drawn.
            ? Build(driver.DisplayedScreen, memory.Current, driver.IsControlRunning, driver.Eeprom.IsBusy)
            : null;
    }

    /// <summary>Map a display readout and a memory read to the screen section.</summary>
    /// <param name="screen">The display readout, or <see langword="null"/> when the radio is not connected.</param>
    /// <param name="read">The last memory read, or <see langword="null"/>.</param>
    /// <param name="controlBusy">Whether a direct control or a function macro runs.</param>
    /// <param name="memoryBusy">Whether an EEPROM session runs.</param>
    /// <returns>The section.</returns>
    public static ScreenDto Build(QuanshengMainScreen? screen, MemoryChannelRead? read, bool controlBusy, bool memoryBusy)
    {
        var kind = screen?.Kind ?? QuanshengScreenKind.Unknown;
        char? indicator = kind == QuanshengScreenKind.Scanner ? null : screen?.ScanIndicator;
        var scan = new ScanDto(
            indicator is not null,
            indicator switch
            {
                null => null,
                'S' => "frequency",
                _ => "channels",
            },
            indicator switch
            {
                '1' => "1",
                '2' => "2",
                '*' => "all",
                _ => null,
            });
        return new ScreenDto(
            KindName(kind),
            screen?.MainSlot,
            scan,
            screen?.FmRadio ?? false,
            screen?.KeyLock ?? false,
            controlBusy,
            memoryBusy,
            read?.ReadUtc.ToString("o", CultureInfo.InvariantCulture),
            [Slot(screen, 0, read), Slot(screen, 1, read)]);
    }

    /// <summary>The step of a VFO from the last memory read, for typing a frequency.</summary>
    /// <param name="read">The last memory read, or <see langword="null"/>.</param>
    /// <param name="slot">0 = A, 1 = B.</param>
    /// <param name="frequencyHz">The frequency to be typed (its band selects the VFO record).</param>
    /// <returns>The step in 10 Hz units, or <see langword="null"/> when unknown.</returns>
    public static int? VfoStep10Hz(MemoryChannelRead? read, int slot, long frequencyHz)
    {
        if (frequencyHz is < QuanshengFrequencyEntry.LowestHz or > QuanshengFrequencyEntry.HighestHz)
        {
            return null;
        }

        int band = QuanshengFrequencyEntry.BandOf((uint)(frequencyHz / 10));
        return read?.Vfo(slot, band) is { } vfo ? QuanshengChannelOptions.Steps10Hz[vfo.StepIndex] : null;
    }

    /// <summary>Compare two sections by value (the slot list compares by reference otherwise).</summary>
    /// <param name="a">First section.</param>
    /// <param name="b">Second section.</param>
    /// <returns><see langword="true"/> when both carry the same values.</returns>
    public static bool Same(ScreenDto? a, ScreenDto? b) =>
        a is null || b is null
            ? a is null && b is null
            : a with { Slots = NoSlots } == b with { Slots = NoSlots } && a.Slots.SequenceEqual(b.Slots);

    private static string KindName(QuanshengScreenKind kind) => kind switch
    {
        QuanshengScreenKind.Main => "main",
        QuanshengScreenKind.Menu => "menu",
        QuanshengScreenKind.Scanner => "scanner",
        QuanshengScreenKind.FmRadio => "fm-radio",
        QuanshengScreenKind.Locked => "locked",
        QuanshengScreenKind.Other => "other",
        _ => "unknown",
    };

    private static SlotDto Slot(QuanshengMainScreen? screen, int index, MemoryChannelRead? read)
    {
        var r = index == 0 ? screen?.SlotA : screen?.SlotB;
        if (r is null)
        {
            return new SlotDto(
                false, false, "unknown", false, null, null, null, false, null, null, null, false, null, false, false, false,
                null, false, false, false, null, null, null, null);
        }

        int? band = r.VfoBand ?? (r.FrequencyHz is { } hz && hz is >= QuanshengFrequencyEntry.LowestHz and <= QuanshengFrequencyEntry.HighestHz
            ? QuanshengFrequencyEntry.BandOf((uint)(hz / 10))
            : null);
        QuanshengChannel? channel = r.IsMemoryChannel && r.Channel is int number && read is not null && number <= read.Channels.Count
            ? read.Channels[number - 1]
            : null;
        int? stepIndex = r.IsMemoryChannel
            ? channel is { IsEmpty: false } c ? c.StepIndex : null
            : band is int b ? read?.Vfo(index, b)?.StepIndex : null;
        return new SlotDto(
            true,
            screen!.MainSlot == index,
            JsonNamingPolicy.CamelCase.ConvertName(r.Display.ToString()),
            r.IsMemoryChannel,
            r.Channel,
            r.Name ?? (channel is { IsEmpty: false, Name.Length: > 0 } named ? named.Name : null),
            r.FrequencyHz,
            r.FrequencyExact,
            r.Modulation?.ToString().ToLowerInvariant(),
            r.ModulationText,
            r.Power?.ToString(),
            r.Narrow,
            r.OffsetSign?.ToString(),
            r.Reverse,
            r.ScanList1,
            r.ScanList2,
            r.State,
            r.Transmitting,
            r.Receiving,
            r.Modulation is { } modulation && modulation != QuanshengModulation.Fm,
            band,
            stepIndex is int s ? QuanshengFrequencyEntry.StepHz(s) : null,
            channel is { IsEmpty: false } info ? Info(info, r.Reverse) : null,
            channel is null ? null : Match(r, channel));
    }

    private static ChannelInfoDto Info(QuanshengChannel channel, bool reverse)
    {
        long rx = channel.RxFrequency10Hz * 10L;
        long txConfig = channel.TxFrequency10Hz * 10L;
        return new ChannelInfoDto(
            channel.Name,
            reverse ? txConfig : rx,
            reverse ? rx : txConfig,
            channel.Offset10Hz * 10L,
            channel.OffsetDirection switch
            {
                QuanshengOffsetDirection.Plus => "+",
                QuanshengOffsetDirection.Minus => "-",
                _ => string.Empty,
            },
            (reverse ? channel.TxTone : channel.RxTone).ToString(),
            (reverse ? channel.RxTone : channel.TxTone).ToString(),
            channel.Bandwidth.ToString(),
            channel.Power.ToString(),
            channel.ScanList1,
            channel.ScanList2);
    }

    /// <summary>The displayed RX frequency against the read; <see langword="null"/> when the display shows none or TX.</summary>
    private static bool? Match(QuanshengVfoReadout r, QuanshengChannel channel)
    {
        if (channel.IsEmpty)
        {
            return false;
        }

        if (r.FrequencyHz is not long shown || r.Transmitting)
        {
            return null;
        }

        long expected = (r.Reverse ? channel.TxFrequency10Hz : channel.RxFrequency10Hz) * 10L;
        return r.FrequencyExact ? shown == expected : expected <= shown && shown - expected <= InexactWindowHz;
    }
}
