// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;
using System.Text;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>A problem found while importing a channel file.</summary>
/// <param name="Row">1-based CSV line of the record (header = 1), or the 1-based channel number for <c>.chan</c> files; 0 for the whole file.</param>
/// <param name="Message">What is wrong.</param>
public sealed record QuanshengImportProblem(int Row, string Message);

/// <summary>The result of a channel import. The image is never touched; the caller writes the channels.</summary>
/// <param name="Channels">The channels read (an empty channel means "delete this slot").</param>
/// <param name="Problems">Rows or channels that were skipped, and why.</param>
public sealed record QuanshengChannelImport(IReadOnlyList<QuanshengChannel> Channels, IReadOnlyList<QuanshengImportProblem> Problems);

/// <summary>
/// Channel import/export: a documented CSV format and the QuanshengDock <c>.chan</c> file. The <c>.chan</c> layout
/// (6600 bytes: 3200 data bytes, 3200 name bytes, 200 attribute bytes, the radio's own byte format) is taken from
/// QuanshengDock by nicsure (<c>Channels/ChannelStatics.cs</c> <c>LoadFromDisk</c>/<c>SaveToDisk</c>, GPL-2.0); only the
/// file layout is used, no code is ported.
/// </summary>
public static class QuanshengChannelFiles
{
    /// <summary>The CSV header, in column order.</summary>
    public const string CsvHeader = "Channel,Name,RxMHz,Duplex,OffsetMHz,Modulation,Bandwidth,Power,RxTone,TxTone,StepKHz,ScanList1,ScanList2,Compander,BusyLock,Reverse,PttId,DtmfDecode,Scrambler";

    /// <summary>Size of a QuanshengDock <c>.chan</c> file.</summary>
    public const int ChanFileSize = (QuanshengEepromMap.ChannelCount * 16 * 2) + QuanshengEepromMap.ChannelCount;

    private const int ChanNamesStart = QuanshengEepromMap.ChannelCount * 16;
    private const int ChanAttributesStart = ChanNamesStart * 2;

    private static readonly string[] Columns = CsvHeader.Split(',');

    /// <summary>Export channels as CSV (CRLF, RFC 4180 quoting, cells starting with <c>= + - @</c> prefixed with an apostrophe).</summary>
    /// <param name="channels">The channels to export; an empty one is written with only its channel number.</param>
    /// <returns>The CSV text including the header.</returns>
    public static string ExportCsv(IEnumerable<QuanshengChannel> channels)
    {
        ArgumentNullException.ThrowIfNull(channels);
        var sb = new StringBuilder();
        sb.Append(CsvHeader).Append("\r\n");
        foreach (var ch in channels)
        {
            var cells = ch.IsEmpty ? EmptyCells(ch) : Cells(ch);
            sb.AppendJoin(',', cells.Select(Quote)).Append("\r\n");
        }

        return sb.ToString();
    }

    /// <summary>Import CSV text. Rows are matched to columns by the header; unknown columns are ignored.</summary>
    /// <param name="text">The CSV text.</param>
    /// <returns>The channels of the valid rows and a problem for every refused row.</returns>
    public static QuanshengChannelImport ImportCsv(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var problems = new List<QuanshengImportProblem>();
        var channels = new List<QuanshengChannel>();
        var records = ParseCsv(text.TrimStart('\uFEFF'));
        if (records.Count == 0)
        {
            problems.Add(new(0, "the file is empty"));
            return new(channels, problems);
        }

        var header = records[0].Cells.Select(c => c.Trim()).ToArray();
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < header.Length; i++)
        {
            index.TryAdd(header[i], i);
        }

        if (!index.ContainsKey("Channel"))
        {
            problems.Add(new(records[0].Line, "the header has no Channel column"));
            return new(channels, problems);
        }

        var seen = new HashSet<int>();
        foreach (var record in records.Skip(1))
        {
            if (record.Cells.All(c => c.Length == 0))
            {
                continue;
            }

            string Cell(string column) =>
                index.TryGetValue(column, out int i) && i < record.Cells.Count ? Unguard(record.Cells[i]).Trim() : string.Empty;

            var rowProblems = new List<string>();
            var channel = ParseRow(Cell, rowProblems);
            if (channel is not null && !seen.Add(channel.Number))
            {
                rowProblems.Add($"channel {channel.Number + 1} appears more than once");
            }

            if (channel is not null && rowProblems.Count == 0)
            {
                rowProblems.AddRange(QuanshengChannelCodec.Validate(channel));
            }

            if (rowProblems.Count > 0 || channel is null)
            {
                problems.Add(new(record.Line, string.Join("; ", rowProblems)));
                continue;
            }

            channels.Add(channel);
        }

        return new(channels, problems);
    }

    /// <summary>Export the channels of an image as a QuanshengDock <c>.chan</c> file (the radio's own bytes).</summary>
    /// <param name="image">The 8 KiB EEPROM image.</param>
    /// <returns>6600 bytes: channel data, names, attributes.</returns>
    /// <exception cref="ArgumentException">The image is not 8 KiB.</exception>
    public static byte[] ExportChan(ReadOnlySpan<byte> image)
    {
        if (image.Length != QuanshengEepromMap.Size)
        {
            throw new ArgumentException($"The EEPROM image must be {QuanshengEepromMap.Size} bytes, not {image.Length}.", nameof(image));
        }

        var file = new byte[ChanFileSize];
        image.Slice(QuanshengEepromMap.ChannelDataStart, ChanNamesStart).CopyTo(file);
        image.Slice(QuanshengEepromMap.ChannelNamesStart, ChanNamesStart).CopyTo(file.AsSpan(ChanNamesStart));
        image.Slice(QuanshengEepromMap.ChannelAttributesStart, QuanshengEepromMap.ChannelCount).CopyTo(file.AsSpan(ChanAttributesStart));
        return file;
    }

    /// <summary>
    /// Import a QuanshengDock <c>.chan</c> file. Channels are decoded with the firmware rules; QuanshengDock's cleared
    /// slots (attribute 15, zero data) and slots with RX frequency 0 are empty.
    /// </summary>
    /// <param name="file">The file bytes; must be 6600 bytes.</param>
    /// <returns>All 200 channels (invalid ones skipped with a problem), or a size problem.</returns>
    public static QuanshengChannelImport ImportChan(ReadOnlySpan<byte> file)
    {
        var problems = new List<QuanshengImportProblem>();
        var channels = new List<QuanshengChannel>();
        if (file.Length != ChanFileSize)
        {
            problems.Add(new(0, $"a .chan file must be {ChanFileSize} bytes, not {file.Length}"));
            return new(channels, problems);
        }

        var image = new byte[QuanshengEepromMap.Size];
        image.AsSpan().Fill(0xFF);
        file[..ChanNamesStart].CopyTo(image.AsSpan(QuanshengEepromMap.ChannelDataStart));
        file.Slice(ChanNamesStart, ChanNamesStart).CopyTo(image.AsSpan(QuanshengEepromMap.ChannelNamesStart));
        file.Slice(ChanAttributesStart, QuanshengEepromMap.ChannelCount).CopyTo(image.AsSpan(QuanshengEepromMap.ChannelAttributesStart));

        for (int n = 0; n < QuanshengEepromMap.ChannelCount; n++)
        {
            var channel = QuanshengChannelCodec.Decode(image, n);
            if (!channel.IsEmpty && BitConverterU32(file.Slice(n * 16, 4)) == 0)
            {
                channel = QuanshengChannel.Empty(n);
            }

            var issues = QuanshengChannelCodec.Validate(channel);
            if (issues.Count > 0)
            {
                problems.Add(new(n + 1, string.Join("; ", issues)));
                continue;
            }

            channels.Add(channel);
        }

        return new(channels, problems);
    }

    private static uint BitConverterU32(ReadOnlySpan<byte> bytes) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes);

    private static string[] EmptyCells(QuanshengChannel ch)
    {
        var cells = new string[Columns.Length];
        Array.Fill(cells, string.Empty);
        cells[0] = Number(ch.Number + 1);
        return cells;
    }

    private static string[] Cells(QuanshengChannel ch) =>
    [
        Number(ch.Number + 1),
        ch.Name,
        QuanshengBands.FormatMHz(ch.RxFrequency10Hz),
        ch.OffsetDirection switch { QuanshengOffsetDirection.Plus => "+", QuanshengOffsetDirection.Minus => "-", _ => string.Empty },
        QuanshengBands.FormatMHz(ch.Offset10Hz),
        ch.Modulation.ToString().ToUpperInvariant(),
        ch.Bandwidth.ToString(),
        ch.Power.ToString(),
        ch.RxTone.ToString(),
        ch.TxTone.ToString(),
        QuanshengChannelOptions.StepKHzText(ch.StepIndex),
        YesNo(ch.ScanList1),
        YesNo(ch.ScanList2),
        CompanderText(ch.Compander),
        YesNo(ch.BusyLock),
        YesNo(ch.Reverse),
        ch.PttId.ToString(),
        YesNo(ch.DtmfDecode),
        ch.Scrambler == 0 ? "Off" : QuanshengChannelOptions.ScramblerLabels[ch.Scrambler],
    ];

    private static QuanshengChannel? ParseRow(Func<string, string> cell, List<string> problems)
    {
        string channelText = cell("Channel");
        if (!int.TryParse(channelText, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            || number < 1 || number > QuanshengEepromMap.ChannelCount)
        {
            problems.Add($"Channel must be 1..{QuanshengEepromMap.ChannelCount}, not '{channelText}'");
            return null;
        }

        int n = number - 1;
        string rx = cell("RxMHz");
        if (rx.Length == 0)
        {
            return QuanshengChannel.Empty(n);
        }

        var ch = new QuanshengChannel { Number = n, Name = cell("Name") };
        if (TryMHz(rx, out uint rx10Hz))
        {
            ch = ch with { RxFrequency10Hz = rx10Hz };
        }
        else
        {
            problems.Add($"RxMHz '{rx}' is not a frequency in MHz with at most 5 decimals");
        }

        string duplex = cell("Duplex");
        switch (duplex)
        {
            case "" or "off" or "Off" or "OFF":
                break;
            case "+":
                ch = ch with { OffsetDirection = QuanshengOffsetDirection.Plus };
                break;
            case "-":
                ch = ch with { OffsetDirection = QuanshengOffsetDirection.Minus };
                break;
            default:
                problems.Add($"Duplex '{duplex}' must be empty, + or -");
                break;
        }

        string offset = cell("OffsetMHz");
        if (offset.Length > 0)
        {
            if (TryMHz(offset, out uint offset10Hz))
            {
                ch = ch with { Offset10Hz = offset10Hz };
            }
            else
            {
                problems.Add($"OffsetMHz '{offset}' is not a frequency in MHz with at most 5 decimals");
            }
        }

        ch = ch with
        {
            Modulation = ParseEnum(cell("Modulation"), "Modulation", QuanshengModulation.Fm, problems),
            Bandwidth = ParseEnum(cell("Bandwidth"), "Bandwidth", QuanshengBandwidth.Wide, problems),
            Power = ParseEnum(cell("Power"), "Power", QuanshengPower.Low, problems),
            PttId = ParseEnum(cell("PttId"), "PttId", QuanshengPttId.Off, problems),
            RxTone = ParseTone(cell("RxTone"), "RxTone", problems),
            TxTone = ParseTone(cell("TxTone"), "TxTone", problems),
            ScanList1 = ParseBool(cell("ScanList1"), "ScanList1", problems),
            ScanList2 = ParseBool(cell("ScanList2"), "ScanList2", problems),
            BusyLock = ParseBool(cell("BusyLock"), "BusyLock", problems),
            Reverse = ParseBool(cell("Reverse"), "Reverse", problems),
            DtmfDecode = ParseBool(cell("DtmfDecode"), "DtmfDecode", problems),
            Compander = ParseCompander(cell("Compander"), problems),
            Scrambler = ParseScrambler(cell("Scrambler"), problems),
        };

        string step = cell("StepKHz");
        if (step.Length > 0)
        {
            int stepIndex = decimal.TryParse(step, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal kHz)
                ? QuanshengChannelOptions.StepIndexOfKHz(kHz)
                : -1;
            if (stepIndex < 0)
            {
                problems.Add($"StepKHz '{step}' is not a step of the radio");
            }
            else
            {
                ch = ch with { StepIndex = stepIndex };
            }
        }

        return ch;
    }

    private static bool TryMHz(string text, out uint value10Hz)
    {
        value10Hz = 0;
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal mhz))
        {
            return false;
        }

        decimal units = mhz * 100_000m;
        if (units != decimal.Truncate(units) || units > uint.MaxValue)
        {
            return false;
        }

        value10Hz = (uint)units;
        return true;
    }

    private static T ParseEnum<T>(string text, string column, T fallback, List<string> problems)
        where T : struct, Enum
    {
        if (text.Length == 0)
        {
            return fallback;
        }

        if (!int.TryParse(text, out _) && Enum.TryParse<T>(text, ignoreCase: true, out var value) && Enum.IsDefined(value))
        {
            return value;
        }

        problems.Add($"{column} '{text}' must be one of {string.Join(", ", Enum.GetNames<T>())}");
        return fallback;
    }

    private static QuanshengTone ParseTone(string text, string column, List<string> problems)
    {
        if (QuanshengTone.TryParse(text, out var tone))
        {
            return tone;
        }

        problems.Add($"{column} '{text}' must be empty, a CTCSS tone like 88.5 or a DCS code like D023N / D023I");
        return QuanshengTone.Off;
    }

    private static bool ParseBool(string text, string column, List<string> problems)
    {
        switch (text.ToUpperInvariant())
        {
            case "" or "NO" or "0" or "FALSE":
                return false;
            case "YES" or "1" or "TRUE":
                return true;
            default:
                problems.Add($"{column} '{text}' must be yes or no");
                return false;
        }
    }

    private static QuanshengCompander ParseCompander(string text, List<string> problems)
    {
        switch (text.ToUpperInvariant())
        {
            case "" or "OFF":
                return QuanshengCompander.Off;
            case "TX":
                return QuanshengCompander.Tx;
            case "RX":
                return QuanshengCompander.Rx;
            case "TX/RX" or "TXRX":
                return QuanshengCompander.TxRx;
            default:
                problems.Add($"Compander '{text}' must be Off, TX, RX or TX/RX");
                return QuanshengCompander.Off;
        }
    }

    private static int ParseScrambler(string text, List<string> problems)
    {
        if (text.Length == 0 || text.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v <= QuanshengChannelOptions.MaxScrambler)
        {
            return v;
        }

        for (int i = 1; i <= QuanshengChannelOptions.MaxScrambler; i++)
        {
            if (QuanshengChannelOptions.ScramblerLabels[i].Equals(text, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        problems.Add($"Scrambler '{text}' must be Off, 2600Hz..3500Hz or 0..10");
        return 0;
    }

    private static string CompanderText(QuanshengCompander c) => c switch
    {
        QuanshengCompander.Tx => "TX",
        QuanshengCompander.Rx => "RX",
        QuanshengCompander.TxRx => "TX/RX",
        _ => "Off",
    };

    private static string YesNo(bool value) => value ? "yes" : "no";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Formula guard (cells starting with = + - @ get a leading apostrophe), then RFC 4180 quoting.</summary>
    private static string Quote(string cell)
    {
        if (cell.Length > 0 && cell[0] is '=' or '+' or '-' or '@')
        {
            cell = "'" + cell;
        }

        return cell.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + cell.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : cell;
    }

    /// <summary>Undo the export formula guard: an apostrophe followed by = + - @ is dropped.</summary>
    private static string Unguard(string cell) =>
        cell.Length > 1 && cell[0] == '\'' && cell[1] is '=' or '+' or '-' or '@' ? cell[1..] : cell;

    /// <summary>Parse RFC 4180 CSV (quoted fields may contain commas, quotes and line breaks; CRLF or LF).</summary>
    private static List<(int Line, List<string> Cells)> ParseCsv(string text)
    {
        var records = new List<(int Line, List<string> Cells)>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        int line = 1;
        int recordLine = 1;
        bool any = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    if (c == '\n')
                    {
                        line++;
                    }

                    cell.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"' when cell.Length == 0:
                    quoted = true;
                    any = true;
                    break;
                case ',':
                    cells.Add(cell.ToString());
                    cell.Clear();
                    any = true;
                    break;
                case '\r':
                    break;
                case '\n':
                    cells.Add(cell.ToString());
                    cell.Clear();
                    records.Add((recordLine, cells));
                    cells = [];
                    any = false;
                    line++;
                    recordLine = line;
                    break;
                default:
                    cell.Append(c);
                    any = true;
                    break;
            }
        }

        if (any || cell.Length > 0)
        {
            cells.Add(cell.ToString());
            records.Add((recordLine, cells));
        }

        return records;
    }
}
