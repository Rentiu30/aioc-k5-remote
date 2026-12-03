// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Globalization;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>TX offset direction of a channel (<c>settings.h:66-70</c>).</summary>
public enum QuanshengOffsetDirection
{
    /// <summary>Simplex: TX on the RX frequency.</summary>
    Off = 0,

    /// <summary>TX = RX + offset.</summary>
    Plus = 1,

    /// <summary>TX = RX - offset.</summary>
    Minus = 2,
}

/// <summary>Sub-audio code type (<c>dcs.h</c> <c>DCS_CodeType_t</c>).</summary>
public enum QuanshengToneType
{
    /// <summary>No sub-audio code.</summary>
    Off = 0,

    /// <summary>CTCSS tone; the code index points into <see cref="QuanshengChannelOptions.CtcssTenthsHz"/>.</summary>
    Ctcss = 1,

    /// <summary>DCS code, normal polarity; the code index points into <see cref="QuanshengChannelOptions.DcsCodes"/>.</summary>
    Dcs = 2,

    /// <summary>DCS code, inverted polarity; the code index points into <see cref="QuanshengChannelOptions.DcsCodes"/>.</summary>
    DcsInverted = 3,
}

/// <summary>Demodulator of a channel (<c>radio.h:58-68</c>, with <c>ENABLE_BYP_RAW_DEMODULATORS</c>).</summary>
public enum QuanshengModulation
{
    /// <summary>FM.</summary>
    Fm = 0,

    /// <summary>AM.</summary>
    Am = 1,

    /// <summary>USB.</summary>
    Usb = 2,

    /// <summary>Bypass demodulator.</summary>
    Byp = 3,

    /// <summary>Raw demodulator.</summary>
    Raw = 4,
}

/// <summary>Channel bandwidth (<c>radio.h</c> <c>BANDWIDTH_WIDE</c>/<c>BANDWIDTH_NARROW</c>).</summary>
public enum QuanshengBandwidth
{
    /// <summary>Wide (25 kHz).</summary>
    Wide = 0,

    /// <summary>Narrow (12.5 kHz).</summary>
    Narrow = 1,
}

/// <summary>TX output power (<c>settings.h:72-76</c>).</summary>
public enum QuanshengPower
{
    /// <summary>Low power.</summary>
    Low = 0,

    /// <summary>Mid power.</summary>
    Mid = 1,

    /// <summary>High power.</summary>
    High = 2,
}

/// <summary>DTMF PTT ID mode (<c>radio.h</c> <c>PTT_ID_t</c>).</summary>
public enum QuanshengPttId
{
    /// <summary>No PTT ID.</summary>
    Off = 0,

    /// <summary>Send the up code at the begin of TX.</summary>
    Up = 1,

    /// <summary>Send the down code at the end of TX.</summary>
    Down = 2,

    /// <summary>Send both codes.</summary>
    UpDown = 3,

    /// <summary>Apollo quindar tones.</summary>
    Apollo = 4,
}

/// <summary>Compander mode, attribute bits 4-5 (<c>misc.h</c> <c>ChannelAttributes_t</c>, labels <c>gSubMenu_RX_TX</c>).</summary>
public enum QuanshengCompander
{
    /// <summary>Off.</summary>
    Off = 0,

    /// <summary>On TX only.</summary>
    Tx = 1,

    /// <summary>On RX only.</summary>
    Rx = 2,

    /// <summary>On TX and RX.</summary>
    TxRx = 3,
}

/// <summary>A sub-audio setting: code type and the index into the firmware code table.</summary>
/// <param name="Type">Code type.</param>
/// <param name="CodeIndex">Index into <c>CTCSS_Options</c> (0..49) or <c>DCS_Options</c> (0..103); 0 when off.</param>
public readonly record struct QuanshengTone(QuanshengToneType Type, int CodeIndex)
{
    /// <summary>Gets the "no tone" setting.</summary>
    public static QuanshengTone Off { get; } = new(QuanshengToneType.Off, 0);

    /// <summary>Create a CTCSS tone from its frequency.</summary>
    /// <param name="tenthsHz">Tone frequency in 0.1 Hz units, for example 885 for 88.5 Hz.</param>
    /// <returns>The tone.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The frequency is not in <c>CTCSS_Options</c>.</exception>
    public static QuanshengTone Ctcss(int tenthsHz)
    {
        int index = QuanshengChannelOptions.CtcssIndexOf(tenthsHz);
        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tenthsHz), tenthsHz, "Not a CTCSS tone of the firmware.");
        }

        return new(QuanshengToneType.Ctcss, index);
    }

    /// <summary>Create a DCS code from its octal number.</summary>
    /// <param name="octal">The code as written, for example 23 for D023.</param>
    /// <param name="inverted">Inverted polarity (D023I).</param>
    /// <returns>The tone.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The code is not in <c>DCS_Options</c>.</exception>
    public static QuanshengTone Dcs(int octal, bool inverted = false)
    {
        int index = QuanshengChannelOptions.DcsIndexOfOctalText(octal.ToString("D3", CultureInfo.InvariantCulture));
        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(octal), octal, "Not a DCS code of the firmware.");
        }

        return new(inverted ? QuanshengToneType.DcsInverted : QuanshengToneType.Dcs, index);
    }

    /// <summary>Parse the text form used by the CSV files: empty, <c>88.5</c>, <c>D023N</c> or <c>D023I</c>.</summary>
    /// <param name="text">The text (case-insensitive, surrounding spaces ignored; <c>off</c> is accepted as empty).</param>
    /// <param name="tone">The parsed tone.</param>
    /// <returns><see langword="true"/> when the text names a tone of the firmware tables.</returns>
    public static bool TryParse(string? text, out QuanshengTone tone)
    {
        tone = Off;
        string t = (text ?? string.Empty).Trim();
        if (t.Length == 0 || t.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (t[0] is 'D' or 'd')
        {
            if (t.Length != 5 || t[4] is not ('N' or 'n' or 'I' or 'i'))
            {
                return false;
            }

            int dcs = QuanshengChannelOptions.DcsIndexOfOctalText(t.Substring(1, 3));
            if (dcs < 0)
            {
                return false;
            }

            tone = new(t[4] is 'I' or 'i' ? QuanshengToneType.DcsInverted : QuanshengToneType.Dcs, dcs);
            return true;
        }

        if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal hz)
            || decimal.Round(hz, 1) != hz)
        {
            return false;
        }

        int ctcss = QuanshengChannelOptions.CtcssIndexOf((int)(hz * 10));
        if (ctcss < 0)
        {
            return false;
        }

        tone = new(QuanshengToneType.Ctcss, ctcss);
        return true;
    }

    /// <summary>Format the tone like the CSV files: empty, <c>88.5</c>, <c>D023N</c> or <c>D023I</c>.</summary>
    /// <returns>The text; <c>?</c> for an index outside the firmware tables.</returns>
    public override string ToString() => Type switch
    {
        QuanshengToneType.Off => string.Empty,
        QuanshengToneType.Ctcss when CodeIndex is >= 0 and < QuanshengChannelOptions.CtcssCount =>
            QuanshengChannelOptions.CtcssLabel(CodeIndex),
        QuanshengToneType.Dcs when CodeIndex is >= 0 and < QuanshengChannelOptions.DcsCount =>
            "D" + QuanshengChannelOptions.DcsOctalText(CodeIndex) + "N",
        QuanshengToneType.DcsInverted when CodeIndex is >= 0 and < QuanshengChannelOptions.DcsCount =>
            "D" + QuanshengChannelOptions.DcsOctalText(CodeIndex) + "I",
        _ => "?",
    };
}

/// <summary>
/// One memory (MR) channel as the firmware sees it. Built by <see cref="QuanshengChannelCodec.Decode"/>, written by
/// <see cref="QuanshengChannelCodec.Write"/>. Frequencies are in the firmware's 10 Hz units.
/// </summary>
public sealed record QuanshengChannel
{
    /// <summary>Gets the 0-based channel index 0..199 (the radio and the UI show 1..200).</summary>
    public int Number { get; init; }

    /// <summary>Gets a value indicating whether the slot is empty (attribute band above 6, <c>radio.c:67</c>).</summary>
    public bool IsEmpty { get; init; }

    /// <summary>Gets the name: up to 10 printable ASCII characters, trailing spaces trimmed (<c>settings.c:349-372</c>).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the RX frequency in 10 Hz units (bytes 0-3).</summary>
    public uint RxFrequency10Hz { get; init; }

    /// <summary>Gets the offset direction (byte 11, low nibble).</summary>
    public QuanshengOffsetDirection OffsetDirection { get; init; }

    /// <summary>Gets the TX offset in 10 Hz units (bytes 4-7).</summary>
    public uint Offset10Hz { get; init; }

    /// <summary>Gets the RX sub-audio code (bytes 8 and 10).</summary>
    public QuanshengTone RxTone { get; init; } = QuanshengTone.Off;

    /// <summary>Gets the TX sub-audio code (bytes 9 and 10).</summary>
    public QuanshengTone TxTone { get; init; } = QuanshengTone.Off;

    /// <summary>Gets the demodulator (byte 11, high nibble).</summary>
    public QuanshengModulation Modulation { get; init; }

    /// <summary>Gets the bandwidth (byte 12, bit 1).</summary>
    public QuanshengBandwidth Bandwidth { get; init; }

    /// <summary>Gets the TX power (byte 12, bits 2-3).</summary>
    public QuanshengPower Power { get; init; }

    /// <summary>Gets a value indicating whether busy channel lock-out is on (byte 12, bit 4).</summary>
    public bool BusyLock { get; init; }

    /// <summary>Gets a value indicating whether RX and TX frequencies are swapped (byte 12, bit 0).</summary>
    public bool Reverse { get; init; }

    /// <summary>Gets the DTMF PTT ID mode (byte 13, bits 1-3).</summary>
    public QuanshengPttId PttId { get; init; }

    /// <summary>Gets a value indicating whether DTMF decoding is on (byte 13, bit 0).</summary>
    public bool DtmfDecode { get; init; }

    /// <summary>Gets the step index into <c>gStepFrequencyTable</c> (byte 14; default 4 = 12.5 kHz).</summary>
    public int StepIndex { get; init; } = QuanshengChannelOptions.DefaultStepIndex;

    /// <summary>Gets the scrambler 0 (off) .. 10 (byte 15, labels <c>gSubMenu_SCRAMBLER</c>).</summary>
    public int Scrambler { get; init; }

    /// <summary>Gets the compander mode (attribute bits 4-5).</summary>
    public QuanshengCompander Compander { get; init; }

    /// <summary>Gets a value indicating whether the channel is in scan list 1 (attribute bit 7).</summary>
    public bool ScanList1 { get; init; }

    /// <summary>Gets a value indicating whether the channel is in scan list 2 (attribute bit 6).</summary>
    public bool ScanList2 { get; init; }

    /// <summary>Gets the band index 0..6 of the RX frequency (<c>FREQUENCY_GetBand</c>, <c>frequencies.c:118-125</c>).</summary>
    public int Band => QuanshengBands.GetBand(RxFrequency10Hz);

    /// <summary>
    /// Gets the frequency of the firmware's TX configuration: RX +/- offset, clamped to the band table like
    /// <c>RADIO_ApplyOffset</c> (<c>radio.c:505-526</c>). With <see cref="Reverse"/> on the radio receives on this
    /// frequency and transmits on <see cref="RxFrequency10Hz"/>.
    /// </summary>
    public uint TxFrequency10Hz
    {
        get
        {
            long tx = OffsetDirection switch
            {
                QuanshengOffsetDirection.Plus => (long)RxFrequency10Hz + Offset10Hz,
                QuanshengOffsetDirection.Minus => (long)RxFrequency10Hz - Offset10Hz,
                _ => RxFrequency10Hz,
            };

            return (uint)Math.Clamp(tx, QuanshengBands.Lowest10Hz, QuanshengBands.Highest10Hz);
        }
    }

    /// <summary>Create an empty slot.</summary>
    /// <param name="number">0-based channel index.</param>
    /// <returns>The empty channel.</returns>
    public static QuanshengChannel Empty(int number) => new() { Number = number, IsEmpty = true };
}
