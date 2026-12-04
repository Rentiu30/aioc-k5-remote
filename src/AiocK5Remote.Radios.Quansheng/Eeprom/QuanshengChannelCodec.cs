// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using AiocK5Remote.Radios.Quansheng.Mirror;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>
/// Encode and decode memory channels in an EEPROM image exactly like the QuanshengDock firmware 0.32.21q:
/// decode follows <c>RADIO_ConfigureChannel</c> (<c>radio.c:125-384</c>) and <c>SETTINGS_FetchChannelName</c>
/// (<c>settings.c:349-372</c>); encode follows <c>SETTINGS_SaveChannel</c>, <c>SETTINGS_SaveChannelName</c> and
/// <c>SETTINGS_UpdateChannel</c> (<c>settings.c:596-705</c>). Pure: no I/O, the image is never resized.
/// </summary>
public static class QuanshengChannelCodec
{
    /// <summary>Attribute byte of a deleted channel: band 0xF, no compander, no scan lists (<c>settings.c:677-682</c>).</summary>
    public const byte DeletedAttribute = 0x0F;

    /// <summary>Largest offset the firmware keeps (<c>_1GHz_in_KHz</c>, <c>radio.c:329-330</c>); larger ones become 10 MHz.</summary>
    public const uint OffsetLimit10Hz = 100_000_000;

    /// <summary>Offset the firmware uses instead of an offset at or above <see cref="OffsetLimit10Hz"/>.</summary>
    public const uint OffsetFallback10Hz = OffsetLimit10Hz / 100;

    private const int HighestValidBand = 6; // BAND7_470MHz

    /// <summary>First VFO record (band 0, VFO A), <c>radio.c:208</c>.</summary>
    private const int VfoDataStart = 0x0C80;

    /// <summary>Decode every memory channel.</summary>
    /// <param name="image">The 8 KiB EEPROM image.</param>
    /// <returns>200 channels, index = channel number.</returns>
    public static IReadOnlyList<QuanshengChannel> DecodeAll(ReadOnlySpan<byte> image)
    {
        var channels = new QuanshengChannel[QuanshengEepromMap.ChannelCount];
        for (int i = 0; i < channels.Length; i++)
        {
            channels[i] = Decode(image, i);
        }

        return channels;
    }

    /// <summary>Decode one memory channel with the firmware's fallbacks for out-of-range bytes.</summary>
    /// <param name="image">The 8 KiB EEPROM image.</param>
    /// <param name="number">0-based channel index 0..199.</param>
    /// <returns>The channel; <see cref="QuanshengChannel.IsEmpty"/> when the attribute band is above 6.</returns>
    /// <exception cref="ArgumentException">The image is not 8 KiB.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="number"/> is outside 0..199.</exception>
    public static QuanshengChannel Decode(ReadOnlySpan<byte> image, int number)
    {
        CheckImage(image.Length);
        ArgumentOutOfRangeException.ThrowIfNegative(number);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(number, QuanshengEepromMap.ChannelCount);

        // settings.c:258-266: an erased attribute (0xFF) reads as band 0xF; radio.c:59-67: band > 6 = no channel.
        byte attr = image[QuanshengEepromMap.ChannelAttributesStart + number];
        int attrBand = attr & 0x0F;
        if (attr == 0xFF || attrBand > HighestValidBand)
        {
            return QuanshengChannel.Empty(number);
        }

        var record = DecodeRecord(image.Slice(DataOffset(number), QuanshengEepromMap.ChannelDataSize), attrBand, vfo: false);
        return record with
        {
            Number = number,
            Name = DecodeName(image.Slice(NameOffset(number), QuanshengEepromMap.ChannelNameLength)),

            // radio.c:381 and misc.h:183-192: compander bits 4-5, scan list 2 bit 6, scan list 1 bit 7.
            Compander = (QuanshengCompander)((attr >> 4) & 0x03),
            ScanList2 = (attr & 0x40) != 0,
            ScanList1 = (attr & 0x80) != 0,
        };
    }

    /// <summary>
    /// Decode the frequency-mode (VFO) record of one band and one VFO slot: the 16 bytes at
    /// <c>0x0C80 + band * 32 + vfo * 16</c> (<c>radio.c:206-208</c>, <c>settings.c:600-604</c>), with the channel record
    /// decoder and the fallbacks of <c>RADIO_ConfigureChannel</c> (<c>radio.c:217-349</c>).
    /// </summary>
    /// <param name="image">The 8 KiB EEPROM image.</param>
    /// <param name="band">Band index 0..6 (<c>F1</c>..<c>F7</c> on the display).</param>
    /// <param name="vfo">VFO slot 0 (A) or 1 (B).</param>
    /// <returns>
    /// The record as a channel: <see cref="QuanshengChannel.Number"/> is the firmware channel index of the band's VFO
    /// (<c>FREQ_CHANNEL_FIRST + band</c> = 200 + band); no name, no compander, no scan lists. An erased frequency reads
    /// as the lower limit of the band; like the firmware, a frequency inside its band is rounded to the record's step and
    /// so is the offset (<c>radio.c:338-348</c>).
    /// </returns>
    /// <exception cref="ArgumentException">The image is not 8 KiB.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="band"/> is outside 0..6 or <paramref name="vfo"/> outside 0..1.</exception>
    public static QuanshengChannel DecodeVfo(ReadOnlySpan<byte> image, int band, int vfo)
    {
        CheckImage(image.Length);
        ArgumentOutOfRangeException.ThrowIfNegative(band);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(band, HighestValidBand);
        ArgumentOutOfRangeException.ThrowIfNegative(vfo);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(vfo, 1);
        var record = DecodeRecord(image.Slice(VfoDataOffset(band, vfo), QuanshengEepromMap.ChannelDataSize), band, vfo: true);
        return record with { Number = QuanshengEepromMap.ChannelCount + band };
    }

    /// <summary>Offset of the 16-byte VFO record of a band and VFO slot (<c>radio.c:206-208</c>, <c>settings.c:600-604</c>).</summary>
    /// <param name="band">Band index 0..6.</param>
    /// <param name="vfo">VFO slot 0 (A) or 1 (B).</param>
    /// <returns>The EEPROM offset.</returns>
    public static int VfoDataOffset(int band, int vfo) => VfoDataStart + (band * 32) + (vfo * QuanshengEepromMap.ChannelDataSize);

    /// <summary>The 16-byte record decoder shared by memory channels and VFO records (<c>radio.c:217-349</c>).</summary>
    private static QuanshengChannel DecodeRecord(ReadOnlySpan<byte> d, int band, bool vfo)
    {
        // radio.c:219-226: offset direction above SUB -> OFF; modulation >= MODULATION_UKNOWN -> FM.
        int direction = d[11] & 0x0F;
        if (direction > (int)QuanshengOffsetDirection.Minus)
        {
            direction = 0;
        }

        int modulation = d[11] >> 4;
        if (modulation > (int)QuanshengModulation.Raw)
        {
            modulation = 0;
        }

        // radio.c:228-238: step >= STEP_N_ELEM -> 12.5 kHz; scrambler above 10 -> off.
        int step = d[14] < QuanshengChannelOptions.StepCount ? d[14] : QuanshengChannelOptions.DefaultStepIndex;
        int scrambler = d[15] <= QuanshengChannelOptions.MaxScrambler ? d[15] : 0;

        // radio.c:240-282: unknown code type -> off with code 0; code beyond the table -> code 0.
        var rxTone = DecodeTone(d[10] & 0x0F, d[8]);
        var txTone = DecodeTone(d[10] >> 4, d[9]);

        // radio.c:286-299: 0xFF = reverse off, wide, low power, BCL off.
        bool reverse = false;
        bool narrow = false;
        int power = 0;
        bool busyLock = false;
        if (d[12] != 0xFF)
        {
            reverse = (d[12] & 0x01) != 0;
            narrow = (d[12] & 0x02) != 0;
            power = (d[12] >> 2) & 0x03;
            busyLock = (d[12] & 0x10) != 0;
        }

        // radio.c:298: the firmware keeps power 3 as is (no table entry); aioc-k5-remote shows it as High.
        if (power > (int)QuanshengPower.High)
        {
            power = (int)QuanshengPower.High;
        }

        // radio.c:302-315: 0xFF = DTMF decode off, PTT ID off.
        bool dtmf = false;
        int pttId = 0;
        if (d[13] != 0xFF)
        {
            dtmf = (d[13] & 0x01) != 0;
            pttId = (d[13] >> 1) & 0x07;
        }

        // PTT ID 5..7: the firmware keeps the raw value (radio.c:314). DTMF_Reply skips only Off, TX_DOWN and Apollo
        // and sends the up code for every other value (app/dtmf.c:464-470); DTMF_SendEndOfTransmission acts only on
        // TX_DOWN, BOTH and Apollo (app/dtmf.c:83-87). So 5..7 behave exactly like Up.
        if (pttId > (int)QuanshengPttId.Apollo)
        {
            pttId = (int)QuanshengPttId.Up;
        }

        // radio.c:320-332: erased frequency -> lower limit of the attribute band; offset >= 1 GHz -> 10 MHz.
        uint frequency = BinaryPrimitives.ReadUInt32LittleEndian(d);
        if (frequency == 0xFFFFFFFF)
        {
            frequency = QuanshengBands.Lower10Hz[band];
        }

        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(d[4..]);
        if (offset >= OffsetLimit10Hz)
        {
            offset = OffsetFallback10Hz;
        }

        // radio.c:338-346: clamp into the band the frequency belongs to; only a VFO is rounded to its step, and so is
        // its offset (radio.c:347-348). MR channels are not rounded.
        int frequencyBand = QuanshengBands.GetBand(frequency);
        uint lower = QuanshengBands.Lower10Hz[frequencyBand];
        uint upper = QuanshengBands.Upper10Hz[frequencyBand];
        if (frequency < lower)
        {
            frequency = lower;
        }
        else if (frequency > upper)
        {
            frequency = upper;
        }
        else if (vfo)
        {
            frequency = QuanshengFrequencyEntry.RoundToStep(frequency, QuanshengChannelOptions.Steps10Hz[step]);
        }

        if (vfo)
        {
            offset = QuanshengFrequencyEntry.RoundToStep(offset, QuanshengChannelOptions.Steps10Hz[step]);
        }

        return new QuanshengChannel
        {
            IsEmpty = false,
            RxFrequency10Hz = frequency,
            OffsetDirection = (QuanshengOffsetDirection)direction,
            Offset10Hz = offset,
            RxTone = rxTone,
            TxTone = txTone,
            Modulation = (QuanshengModulation)modulation,
            Bandwidth = narrow ? QuanshengBandwidth.Narrow : QuanshengBandwidth.Wide,
            Power = (QuanshengPower)power,
            BusyLock = busyLock,
            Reverse = reverse,
            PttId = (QuanshengPttId)pttId,
            DtmfDecode = dtmf,
            StepIndex = step,
            Scrambler = scrambler,
        };
    }

    /// <summary>Encode a non-empty channel into its 16 data bytes, 16 name bytes and attribute byte.</summary>
    /// <param name="channel">The channel; must pass <see cref="Validate"/>.</param>
    /// <returns>The bytes as the firmware writes them.</returns>
    /// <exception cref="ArgumentException">The channel is empty or invalid.</exception>
    public static QuanshengEncodedChannel Encode(QuanshengChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (channel.IsEmpty)
        {
            throw new ArgumentException("An empty channel has no data bytes; use Write to delete it.", nameof(channel));
        }

        var problems = Validate(channel);
        if (problems.Count > 0)
        {
            throw new ArgumentException($"Channel {channel.Number + 1} is invalid: {string.Join("; ", problems)}", nameof(channel));
        }

        var data = new byte[QuanshengEepromMap.ChannelDataSize];

        // settings.c:613-615: RX frequency and TX offset, u32 little endian.
        BinaryPrimitives.WriteUInt32LittleEndian(data, channel.RxFrequency10Hz);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), channel.Offset10Hz);

        // settings.c:617-620: codes, (TX code type << 4) | RX code type, (modulation << 4) | offset direction.
        data[8] = ToneCode(channel.RxTone);
        data[9] = ToneCode(channel.TxTone);
        data[10] = (byte)(((int)channel.TxTone.Type << 4) | (int)channel.RxTone.Type);
        data[11] = (byte)(((int)channel.Modulation << 4) | (int)channel.OffsetDirection);

        // settings.c:621-625: (BCL << 4) | (power << 2) | (bandwidth << 1) | reverse; unused bits 0.
        data[12] = (byte)(
            ((channel.BusyLock ? 1 : 0) << 4)
            | ((int)channel.Power << 2)
            | ((int)channel.Bandwidth << 1)
            | (channel.Reverse ? 1 : 0));

        // settings.c:626-630: ((PTT ID & 7) << 1) | DTMF decode.
        data[13] = (byte)((((int)channel.PttId & 7) << 1) | (channel.DtmfDecode ? 1 : 0));

        // settings.c:631-632: step index, scrambler.
        data[14] = (byte)channel.StepIndex;
        data[15] = (byte)channel.Scrambler;

        // settings.c:661-668: at most 10 characters, zero padded to 16 bytes.
        var name = new byte[QuanshengEepromMap.ChannelNameSize];
        for (int i = 0; i < channel.Name.Length && i < QuanshengEepromMap.ChannelNameLength; i++)
        {
            name[i] = (byte)channel.Name[i];
        }

        // settings.c:677-699 with misc.h:183-192; band = FREQUENCY_GetBand(rx) like SETTINGS_FactoryReset (settings.c:414).
        byte attribute = (byte)(
            QuanshengBands.GetBand(channel.RxFrequency10Hz)
            | ((int)channel.Compander << 4)
            | ((channel.ScanList2 ? 1 : 0) << 6)
            | ((channel.ScanList1 ? 1 : 0) << 7));

        return new QuanshengEncodedChannel(data, name, attribute);
    }

    /// <summary>
    /// Write a channel into an image. A non-empty channel replaces its data, name and attribute; an empty one is
    /// deleted like the radio's ChDele menu: attribute 0x0F and the name zeroed, the data bytes left untouched
    /// (<c>app/menu.c</c> <c>MENU_DEL_CH</c> -> <c>SETTINGS_UpdateChannel(ch, NULL, false)</c>, <c>settings.c:670-705</c>).
    /// </summary>
    /// <param name="image">The 8 KiB image to change in place.</param>
    /// <param name="channel">The channel to write.</param>
    /// <exception cref="ArgumentException">The image is not 8 KiB, or the channel is invalid.</exception>
    public static void Write(Span<byte> image, QuanshengChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        CheckImage(image.Length);
        ArgumentOutOfRangeException.ThrowIfNegative(channel.Number);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel.Number, QuanshengEepromMap.ChannelCount);

        var name = image.Slice(NameOffset(channel.Number), QuanshengEepromMap.ChannelNameSize);
        if (channel.IsEmpty)
        {
            image[QuanshengEepromMap.ChannelAttributesStart + channel.Number] = DeletedAttribute;
            name.Clear();
            return;
        }

        var encoded = Encode(channel);
        encoded.Data.CopyTo(image.Slice(DataOffset(channel.Number), QuanshengEepromMap.ChannelDataSize));
        encoded.Name.CopyTo(name);
        image[QuanshengEepromMap.ChannelAttributesStart + channel.Number] = encoded.Attribute;
    }

    /// <summary>Check a channel against the firmware's limits. Never throws.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>Human-readable problems; empty when the channel can be written.</returns>
    public static IReadOnlyList<string> Validate(QuanshengChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var problems = new List<string>();
        if (channel.Number is < 0 or >= QuanshengEepromMap.ChannelCount)
        {
            problems.Add($"channel number must be 1..{QuanshengEepromMap.ChannelCount}");
        }

        if (channel.IsEmpty)
        {
            return problems;
        }

        // frequencies.c:239-250 RX_freq_check: inside 18-1300 MHz and not in the BK4819 gap 630-840 MHz.
        if (!QuanshengBands.IsTunable(channel.RxFrequency10Hz))
        {
            problems.Add($"RX frequency {QuanshengBands.FormatMHz(channel.RxFrequency10Hz)} MHz is outside the radio's range (18-630 MHz, 840-1300 MHz)");
        }

        if (!Enum.IsDefined(channel.OffsetDirection))
        {
            problems.Add("unknown offset direction");
        }
        else if (channel.OffsetDirection != QuanshengOffsetDirection.Off)
        {
            long tx = channel.OffsetDirection == QuanshengOffsetDirection.Plus
                ? (long)channel.RxFrequency10Hz + channel.Offset10Hz
                : (long)channel.RxFrequency10Hz - channel.Offset10Hz;
            if (!QuanshengBands.IsTunable(tx))
            {
                problems.Add($"TX frequency {QuanshengBands.FormatMHz(tx)} MHz is outside the radio's range (18-630 MHz, 840-1300 MHz)");
            }
        }

        if (channel.Offset10Hz >= OffsetLimit10Hz)
        {
            problems.Add("offset must be below 1000 MHz");
        }

        if (channel.Name.Length > QuanshengEepromMap.ChannelNameLength)
        {
            problems.Add($"name is longer than {QuanshengEepromMap.ChannelNameLength} characters");
        }

        if (channel.Name.Any(c => c is < ' ' or > '~'))
        {
            problems.Add("name may only contain printable ASCII characters");
        }

        ValidateTone(channel.RxTone, "RX", problems);
        ValidateTone(channel.TxTone, "TX", problems);

        if (!Enum.IsDefined(channel.Modulation))
        {
            problems.Add("unknown modulation");
        }

        if (!Enum.IsDefined(channel.Bandwidth))
        {
            problems.Add("unknown bandwidth");
        }

        if (!Enum.IsDefined(channel.Power))
        {
            problems.Add("unknown power");
        }

        if (!Enum.IsDefined(channel.PttId))
        {
            problems.Add("unknown PTT ID");
        }

        if (!Enum.IsDefined(channel.Compander))
        {
            problems.Add("unknown compander mode");
        }

        if (channel.StepIndex is < 0 or >= QuanshengChannelOptions.StepCount)
        {
            problems.Add($"step index must be 0..{QuanshengChannelOptions.StepCount - 1}");
        }

        if (channel.Scrambler is < 0 or > QuanshengChannelOptions.MaxScrambler)
        {
            problems.Add($"scrambler must be 0..{QuanshengChannelOptions.MaxScrambler}");
        }

        return problems;
    }

    /// <summary>Offset of a channel's 16 data bytes (<c>settings.c:600</c>).</summary>
    /// <param name="number">0-based channel index.</param>
    /// <returns>The EEPROM offset.</returns>
    public static int DataOffset(int number) => QuanshengEepromMap.ChannelDataStart + (number * QuanshengEepromMap.ChannelDataSize);

    /// <summary>Offset of a channel's 16 name bytes (<c>settings.c:664</c>).</summary>
    /// <param name="number">0-based channel index.</param>
    /// <returns>The EEPROM offset.</returns>
    public static int NameOffset(int number) => QuanshengEepromMap.ChannelNamesStart + (number * QuanshengEepromMap.ChannelNameSize);

    /// <summary>Offset of a channel's attribute byte (<c>settings.c:684</c>).</summary>
    /// <param name="number">0-based channel index.</param>
    /// <returns>The EEPROM offset.</returns>
    public static int AttributeOffset(int number) => QuanshengEepromMap.ChannelAttributesStart + number;

    /// <summary>Check whether any byte of a channel (data, name or attribute) differs between two images.</summary>
    /// <param name="a">First image.</param>
    /// <param name="b">Second image.</param>
    /// <param name="number">0-based channel index.</param>
    /// <returns><see langword="true"/> when the channel bytes differ.</returns>
    public static bool ChannelBytesDiffer(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, int number) =>
        a[AttributeOffset(number)] != b[AttributeOffset(number)]
        || !a.Slice(DataOffset(number), QuanshengEepromMap.ChannelDataSize).SequenceEqual(b.Slice(DataOffset(number), QuanshengEepromMap.ChannelDataSize))
        || !a.Slice(NameOffset(number), QuanshengEepromMap.ChannelNameSize).SequenceEqual(b.Slice(NameOffset(number), QuanshengEepromMap.ChannelNameSize));

    /// <summary>Copy a channel's data, name and attribute bytes from one image to another.</summary>
    /// <param name="source">Image to copy from.</param>
    /// <param name="target">Image to copy to.</param>
    /// <param name="number">0-based channel index.</param>
    public static void CopyChannelBytes(ReadOnlySpan<byte> source, Span<byte> target, int number)
    {
        source.Slice(DataOffset(number), QuanshengEepromMap.ChannelDataSize).CopyTo(target.Slice(DataOffset(number), QuanshengEepromMap.ChannelDataSize));
        source.Slice(NameOffset(number), QuanshengEepromMap.ChannelNameSize).CopyTo(target.Slice(NameOffset(number), QuanshengEepromMap.ChannelNameSize));
        target[AttributeOffset(number)] = source[AttributeOffset(number)];
    }

    private static QuanshengTone DecodeTone(int type, byte code) => type switch
    {
        (int)QuanshengToneType.Ctcss => new(QuanshengToneType.Ctcss, code < QuanshengChannelOptions.CtcssCount ? code : 0),
        (int)QuanshengToneType.Dcs => new(QuanshengToneType.Dcs, code < QuanshengChannelOptions.DcsCount ? code : 0),
        (int)QuanshengToneType.DcsInverted => new(QuanshengToneType.DcsInverted, code < QuanshengChannelOptions.DcsCount ? code : 0),
        _ => QuanshengTone.Off,
    };

    private static byte ToneCode(QuanshengTone tone) => tone.Type == QuanshengToneType.Off ? (byte)0 : (byte)tone.CodeIndex;

    private static void ValidateTone(QuanshengTone tone, string which, List<string> problems)
    {
        switch (tone.Type)
        {
            case QuanshengToneType.Off:
                break;
            case QuanshengToneType.Ctcss when tone.CodeIndex is < 0 or >= QuanshengChannelOptions.CtcssCount:
                problems.Add($"{which} CTCSS index must be 0..{QuanshengChannelOptions.CtcssCount - 1}");
                break;
            case QuanshengToneType.Dcs or QuanshengToneType.DcsInverted when tone.CodeIndex is < 0 or >= QuanshengChannelOptions.DcsCount:
                problems.Add($"{which} DCS index must be 0..{QuanshengChannelOptions.DcsCount - 1}");
                break;
            case QuanshengToneType.Ctcss or QuanshengToneType.Dcs or QuanshengToneType.DcsInverted:
                break;
            default:
                problems.Add($"unknown {which} tone type");
                break;
        }
    }

    /// <summary>settings.c:362-371: read 10 bytes, stop at the first byte below 32 or above 127, trim trailing spaces.</summary>
    private static string DecodeName(ReadOnlySpan<byte> bytes)
    {
        int length = 0;
        while (length < bytes.Length && bytes[length] is >= 32 and <= 127)
        {
            length++;
        }

        while (length > 0 && bytes[length - 1] == (byte)' ')
        {
            length--;
        }

        var chars = new char[length];
        for (int i = 0; i < length; i++)
        {
            chars[i] = (char)bytes[i];
        }

        return new string(chars);
    }

    private static void CheckImage(int length)
    {
        if (length != QuanshengEepromMap.Size)
        {
            throw new ArgumentException($"The EEPROM image must be {QuanshengEepromMap.Size} bytes, not {length}.", "image");
        }
    }
}

/// <summary>The bytes of one encoded channel.</summary>
/// <param name="Data">16 data bytes at <c>channel * 16</c>.</param>
/// <param name="Name">16 name bytes at <c>0x0F50 + channel * 16</c>.</param>
/// <param name="Attribute">Attribute byte at <c>0x0D60 + channel</c>.</param>
public sealed record QuanshengEncodedChannel(byte[] Data, byte[] Name, byte Attribute);
