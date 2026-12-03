// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Radios.Quansheng.Eeprom;

namespace AiocK5Remote.Server.Memory;

/// <summary>Converts memory channels between the codec model and the API shape.</summary>
internal static class MemoryChannelMapper
{
    /// <summary>Gets the option tables of the channel fields.</summary>
    public static MemoryChannelOptionsDto Options { get; } = new(
        [
            new(nameof(QuanshengModulation.Fm), "FM"),
            new(nameof(QuanshengModulation.Am), "AM"),
            new(nameof(QuanshengModulation.Usb), "USB"),
            new(nameof(QuanshengModulation.Byp), "BYP"),
            new(nameof(QuanshengModulation.Raw), "RAW"),
        ],
        [new(nameof(QuanshengBandwidth.Wide), "Wide"), new(nameof(QuanshengBandwidth.Narrow), "Narrow")],
        [new(nameof(QuanshengPower.Low), "Low"), new(nameof(QuanshengPower.Mid), "Mid"), new(nameof(QuanshengPower.High), "High")],
        [
            new(nameof(QuanshengCompander.Off), "Off"),
            new(nameof(QuanshengCompander.Tx), "TX"),
            new(nameof(QuanshengCompander.Rx), "RX"),
            new(nameof(QuanshengCompander.TxRx), "TX/RX"),
        ],
        [
            new(nameof(QuanshengPttId.Off), "Off"),
            new(nameof(QuanshengPttId.Up), "Up (BOT)"),
            new(nameof(QuanshengPttId.Down), "Down (EOT)"),
            new(nameof(QuanshengPttId.UpDown), "Up and down"),
            new(nameof(QuanshengPttId.Apollo), "Apollo"),
        ],
        [new(string.Empty, "Simplex"), new("+", "+"), new("-", "-")],
        [.. QuanshengChannelOptions.StepIndicesBySize.Select(i => new MemoryOptionDto(
            i.ToString(CultureInfo.InvariantCulture), QuanshengChannelOptions.StepKHzText(i) + " kHz"))],
        [.. QuanshengChannelOptions.ScramblerLabels.Select((label, i) => new MemoryOptionDto(i.ToString(CultureInfo.InvariantCulture), label))],
        [.. Enumerable.Range(0, QuanshengChannelOptions.CtcssCount).Select(i => new MemoryOptionDto(
            QuanshengChannelOptions.CtcssLabel(i), QuanshengChannelOptions.CtcssLabel(i) + " Hz"))],
        [.. Enumerable.Range(0, QuanshengChannelOptions.DcsCount).Select(i => new MemoryOptionDto(
            "D" + QuanshengChannelOptions.DcsOctalText(i) + "N", "D" + QuanshengChannelOptions.DcsOctalText(i) + "N"))]);

    /// <summary>Convert a decoded channel.</summary>
    /// <param name="channel">The channel.</param>
    /// <param name="txRanges">The TX band allow-list, for the warnings; <see langword="null"/> for none.</param>
    /// <returns>The DTO.</returns>
    public static MemoryChannelDto ToDto(QuanshengChannel channel, IReadOnlyList<FrequencyRange>? txRanges = null)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (channel.IsEmpty)
        {
            return new MemoryChannelDto { Number = channel.Number + 1, Empty = true };
        }

        List<string>? warnings = null;
        if (txRanges is not null && InBand(channel.RxFrequency10Hz, txRanges) != InBand(channel.TxFrequency10Hz, txRanges))
        {
            warnings = [$"RX {QuanshengBands.FormatMHz(channel.RxFrequency10Hz)} MHz and TX {QuanshengBands.FormatMHz(channel.TxFrequency10Hz)} MHz "
                + "straddle the TX band allow-list: aioc-k5-remote refuses to write this channel unless both are inside or both outside"];
        }

        return new MemoryChannelDto
        {
            Number = channel.Number + 1,
            Empty = false,
            Name = channel.Name,
            RxHz = channel.RxFrequency10Hz * 10L,
            Duplex = channel.OffsetDirection switch
            {
                QuanshengOffsetDirection.Plus => "+",
                QuanshengOffsetDirection.Minus => "-",
                _ => string.Empty,
            },
            OffsetHz = channel.Offset10Hz * 10L,
            TxHz = channel.TxFrequency10Hz * 10L,
            RxTone = channel.RxTone.ToString(),
            TxTone = channel.TxTone.ToString(),
            Modulation = channel.Modulation.ToString(),
            Bandwidth = channel.Bandwidth.ToString(),
            Power = channel.Power.ToString(),
            StepIndex = channel.StepIndex,
            Scrambler = channel.Scrambler,
            Compander = channel.Compander.ToString(),
            PttId = channel.PttId.ToString(),
            BusyLock = channel.BusyLock,
            Reverse = channel.Reverse,
            DtmfDecode = channel.DtmfDecode,
            ScanList1 = channel.ScanList1,
            ScanList2 = channel.ScanList2,
            Warnings = warnings,
        };
    }

    /// <summary>Convert an API channel; never throws.</summary>
    /// <param name="dto">The DTO.</param>
    /// <param name="problems">Receives the problems (field and message).</param>
    /// <returns>The channel, or <see langword="null"/> when a value cannot be converted.</returns>
    public static QuanshengChannel? FromDto(MemoryChannelDto dto, List<MemoryProblemDto> problems)
    {
        ArgumentNullException.ThrowIfNull(dto);
        ArgumentNullException.ThrowIfNull(problems);
        int before = problems.Count;
        int number = dto.Number;
        void Problem(string field, string message) => problems.Add(new(field, message, number));

        if (number is < 1 or > QuanshengEepromMap.ChannelCount)
        {
            Problem("number", $"the channel number must be 1..{QuanshengEepromMap.ChannelCount}");
            return null;
        }

        if (dto.Empty)
        {
            return QuanshengChannel.Empty(number - 1);
        }

        uint rx = Hz10(dto.RxHz, "rxHz", Problem);
        uint offset = Hz10(dto.OffsetHz, "offsetHz", Problem);
        var direction = dto.Duplex switch
        {
            "" or null => QuanshengOffsetDirection.Off,
            "+" => QuanshengOffsetDirection.Plus,
            "-" => QuanshengOffsetDirection.Minus,
            _ => (QuanshengOffsetDirection?)null,
        };
        if (direction is null)
        {
            Problem("duplex", "the duplex must be empty, + or -");
        }

        var rxTone = Tone(dto.RxTone, "rxTone", Problem);
        var txTone = Tone(dto.TxTone, "txTone", Problem);
        var modulation = Parse<QuanshengModulation>(dto.Modulation, "modulation", Problem);
        var bandwidth = Parse<QuanshengBandwidth>(dto.Bandwidth, "bandwidth", Problem);
        var power = Parse<QuanshengPower>(dto.Power, "power", Problem);
        var compander = Parse<QuanshengCompander>(dto.Compander, "compander", Problem);
        var pttId = Parse<QuanshengPttId>(dto.PttId, "pttId", Problem);
        if (problems.Count > before)
        {
            return null;
        }

        var channel = new QuanshengChannel
        {
            Number = number - 1,
            IsEmpty = false,
            Name = (dto.Name ?? string.Empty).TrimEnd(),
            RxFrequency10Hz = rx,
            OffsetDirection = direction!.Value,
            Offset10Hz = offset,
            RxTone = rxTone,
            TxTone = txTone,
            Modulation = modulation,
            Bandwidth = bandwidth,
            Power = power,
            BusyLock = dto.BusyLock,
            Reverse = dto.Reverse,
            PttId = pttId,
            DtmfDecode = dto.DtmfDecode,
            StepIndex = dto.StepIndex,
            Scrambler = dto.Scrambler,
            Compander = compander,
            ScanList1 = dto.ScanList1,
            ScanList2 = dto.ScanList2,
        };
        foreach (var problem in QuanshengChannelCodec.Validate(channel))
        {
            Problem("channel", problem);
        }

        return problems.Count > before ? null : channel;
    }

    /// <summary>Describe the field changes between two channel DTOs (output fields only).</summary>
    /// <param name="before">The current channel.</param>
    /// <param name="after">The proposed channel.</param>
    /// <returns>The changed fields with display values.</returns>
    public static IReadOnlyList<MemoryFieldChangeDto> Diff(MemoryChannelDto before, MemoryChannelDto after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var changes = new List<MemoryFieldChangeDto>();
        void Field(string name, string from, string to)
        {
            if (!string.Equals(from, to, StringComparison.Ordinal))
            {
                changes.Add(new(name, from, to));
            }
        }

        string Mhz(MemoryChannelDto c, long hz) => c.Empty ? string.Empty : QuanshengBands.FormatMHz(hz / 10);
        string Text(MemoryChannelDto c, string value) => c.Empty ? string.Empty : value;
        string Flag(MemoryChannelDto c, bool value) => c.Empty ? string.Empty : value ? "on" : "off";

        Field("name", Text(before, before.Name), Text(after, after.Name));
        Field("rx", Mhz(before, before.RxHz), Mhz(after, after.RxHz));
        Field("duplex", Text(before, before.Duplex), Text(after, after.Duplex));
        Field("offset", Mhz(before, before.OffsetHz), Mhz(after, after.OffsetHz));
        Field("tx", Mhz(before, before.TxHz), Mhz(after, after.TxHz));
        Field("rxTone", Text(before, before.RxTone), Text(after, after.RxTone));
        Field("txTone", Text(before, before.TxTone), Text(after, after.TxTone));
        Field("modulation", Text(before, before.Modulation), Text(after, after.Modulation));
        Field("bandwidth", Text(before, before.Bandwidth), Text(after, after.Bandwidth));
        Field("power", Text(before, before.Power), Text(after, after.Power));
        Field("step", Step(before), Step(after));
        Field("scrambler", Text(before, before.Scrambler.ToString(CultureInfo.InvariantCulture)), Text(after, after.Scrambler.ToString(CultureInfo.InvariantCulture)));
        Field("compander", Text(before, before.Compander), Text(after, after.Compander));
        Field("pttId", Text(before, before.PttId), Text(after, after.PttId));
        Field("busyLock", Flag(before, before.BusyLock), Flag(after, after.BusyLock));
        Field("reverse", Flag(before, before.Reverse), Flag(after, after.Reverse));
        Field("dtmfDecode", Flag(before, before.DtmfDecode), Flag(after, after.DtmfDecode));
        Field("scanList1", Flag(before, before.ScanList1), Flag(after, after.ScanList1));
        Field("scanList2", Flag(before, before.ScanList2), Flag(after, after.ScanList2));
        return changes;
    }

    private static string Step(MemoryChannelDto c) =>
        c.Empty || c.StepIndex is < 0 or >= QuanshengChannelOptions.StepCount ? string.Empty : QuanshengChannelOptions.StepKHzText(c.StepIndex) + " kHz";

    private static bool InBand(uint frequency10Hz, IReadOnlyList<FrequencyRange> ranges) =>
        ranges.Any(r => r.Contains(frequency10Hz * 10L));

    private static uint Hz10(long hz, string field, Action<string, string> problem)
    {
        if (hz < 0 || hz % 10 != 0 || hz / 10 > uint.MaxValue)
        {
            problem(field, "the frequency must be a non-negative multiple of 10 Hz");
            return 0;
        }

        return (uint)(hz / 10);
    }

    private static QuanshengTone Tone(string? text, string field, Action<string, string> problem)
    {
        if (QuanshengTone.TryParse(text, out var tone))
        {
            return tone;
        }

        problem(field, $"unknown tone '{text}' (use 88.5, D023N or D023I)");
        return QuanshengTone.Off;
    }

    private static T Parse<T>(string? text, string field, Action<string, string> problem)
        where T : struct, Enum
    {
        if (text is not null && !int.TryParse(text, out _) && Enum.TryParse<T>(text, ignoreCase: true, out var value) && Enum.IsDefined(value))
        {
            return value;
        }

        problem(field, $"unknown value '{text}' (use one of {string.Join(", ", Enum.GetNames<T>())})");
        return default;
    }
}
