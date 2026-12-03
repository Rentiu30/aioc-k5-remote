// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using System.Text;
using AiocK5Remote.Radios.Quansheng.Eeprom;

namespace AiocK5Remote.Radios.Quansheng.Simulator;

/// <summary>
/// A deterministic 8 KiB EEPROM image for the simulator, built only from facts of the QuanshengDock firmware 0.32.21q
/// source (layout in <c>settings.c</c>, channel bytes in <c>settings.c:613-632</c> and <c>radio.c</c>
/// <c>RADIO_ConfigureChannel</c>). It holds plausible settings, six memory channels and a seeded calibration area,
/// so two seeds model two different physical radios.
/// </summary>
public static class QuanshengEepromFixture
{
    /// <summary>Channel index (0-based, shown as CH1) of the 2 m calling channel 145.500 MHz FM, wide, high power, scan list 1.</summary>
    public const int Call2mChannel = 0;

    /// <summary>Channel index (CH2) of the 70 cm calling channel 433.500 MHz FM, scan lists 1 and 2.</summary>
    public const int Call70cmChannel = 1;

    /// <summary>Channel index (CH3) of the 2 m repeater: RX 145.600 MHz, offset -0.6 MHz, TX CTCSS 88.5 Hz.</summary>
    public const int Repeater2mChannel = 2;

    /// <summary>Channel index (CH4) of the airband channel 118.100 MHz AM (outside the TX bands).</summary>
    public const int AirbandChannel = 3;

    /// <summary>Channel index (CH5) of PMR 1: 446.00625 MHz FM, narrow, low power (outside the TX bands).</summary>
    public const int PmrChannel = 4;

    /// <summary>Channel index (CH200) of the DCS test channel 434.000 MHz with DCS 023N both ways.</summary>
    public const int DcsChannel = 199;

    /// <summary>Gets the indices of every non-empty channel of the fixture.</summary>
    public static IReadOnlyList<int> UsedChannels { get; } =
        [Call2mChannel, Call70cmChannel, Repeater2mChannel, AirbandChannel, PmrChannel, DcsChannel];

    /// <summary>RX frequency of <see cref="Call2mChannel"/> in 10 Hz units.</summary>
    public const uint Call2mFrequency10Hz = 14_550_000;

    /// <summary>RX frequency of <see cref="Call70cmChannel"/> in 10 Hz units.</summary>
    public const uint Call70cmFrequency10Hz = 43_350_000;

    /// <summary>RX frequency of <see cref="Repeater2mChannel"/> in 10 Hz units.</summary>
    public const uint Repeater2mFrequency10Hz = 14_560_000;

    /// <summary>TX offset of <see cref="Repeater2mChannel"/> in 10 Hz units (0.6 MHz, direction minus).</summary>
    public const uint Repeater2mOffset10Hz = 60_000;

    /// <summary>RX frequency of <see cref="AirbandChannel"/> in 10 Hz units.</summary>
    public const uint AirbandFrequency10Hz = 11_810_000;

    /// <summary>RX frequency of <see cref="PmrChannel"/> in 10 Hz units.</summary>
    public const uint PmrFrequency10Hz = 44_600_625;

    /// <summary>RX frequency of <see cref="DcsChannel"/> in 10 Hz units.</summary>
    public const uint DcsFrequency10Hz = 43_400_000;

    /// <summary>Index of 88.5 Hz in <c>CTCSS_Options</c> (<c>dcs.c:24-30</c>).</summary>
    public const byte Ctcss885Index = 8;

    /// <summary>Index of DCS 023 (0x13) in <c>DCS_Options</c> (<c>dcs.c:32-33</c>).</summary>
    public const byte Dcs023Index = 0;

    /// <summary>Name of <see cref="Call2mChannel"/>.</summary>
    public const string Call2mName = "CALL 2M";

    /// <summary>Name of <see cref="Call70cmChannel"/>.</summary>
    public const string Call70cmName = "CALL 70";

    /// <summary>Name of <see cref="Repeater2mChannel"/>.</summary>
    public const string Repeater2mName = "RPT 2M";

    /// <summary>Name of <see cref="AirbandChannel"/>.</summary>
    public const string AirbandName = "AIR TWR";

    /// <summary>Name of <see cref="PmrChannel"/>.</summary>
    public const string PmrName = "PMR 1";

    /// <summary>Name of <see cref="DcsChannel"/>.</summary>
    public const string DcsName = "DCS TEST";

    /// <summary>Squelch level stored at 0x0E71.</summary>
    public const byte SquelchLevel = 3;

    /// <summary>TX timeout index stored at 0x0E72 (1 = 1 min).</summary>
    public const byte TxTimeoutIndex = 1;

    /// <summary>First welcome line at 0x0EB0.</summary>
    public const string WelcomeLine1 = "AIOC-K5-REMOTE";

    /// <summary>Second welcome line at 0x0EC0.</summary>
    public const string WelcomeLine2 = "SIMULATOR";

    // Enum values from the firmware headers.
    private const byte ModulationFm = 0; // radio.h:59
    private const byte ModulationAm = 1; // radio.h:60
    private const byte OffsetOff = 0;
    private const byte OffsetMinus = 2;
    private const byte CodeTypeOff = 0; // dcs.h:24
    private const byte CodeTypeCtcss = 1; // dcs.h:25
    private const byte CodeTypeDcs = 2; // dcs.h:26
    private const byte PowerLow = 0; // settings.h:73
    private const byte PowerHigh = 2; // settings.h:75
    private const byte Step6_25kHz = 2; // frequencies.c:70
    private const byte Step12_5kHz = 4; // frequencies.c:72
    private const byte Step25kHz = 5; // frequencies.c:73
    private const byte Band108MHz = 1; // frequencies.h:35
    private const byte Band137MHz = 2; // frequencies.h:36
    private const byte Band400MHz = 5; // frequencies.h:39
    private const byte ScanList1 = 0x80; // misc.h:189 (bit 7)
    private const byte ScanList2 = 0x40; // misc.h:188 (bit 6)

    /// <summary>Build the image.</summary>
    /// <param name="calibrationSeed">Seed of the calibration area; two seeds give two radio fingerprints.</param>
    /// <param name="customAesKey">Store a custom AES key at 0x0F30 (the radio then locks reads and writes).</param>
    /// <returns>A new 8 KiB image.</returns>
    public static byte[] CreateImage(byte calibrationSeed = 1, bool customAesKey = false)
    {
        var image = new byte[QuanshengEepromMap.Size];

        // Erased EEPROM; channels, VFOs (0x0C80-0x0D5F), FM presets (0x0E40-0x0E67) and DTMF contacts stay 0xFF
        // like the firmware factory state (settings.c:382-400).
        image.AsSpan().Fill(0xFF);

        WriteSettings(image);
        WriteChannels(image);
        WriteCalibration(image, calibrationSeed);

        if (customAesKey)
        {
            // settings.c:269-278: any u32 other than 0xFFFFFFFF makes bHasCustomAesKey true.
            for (int i = 0; i < 16; i++)
            {
                image[QuanshengEepromMap.AesKey + i] = (byte)(0x10 + i);
            }
        }

        return image;
    }

    private static void WriteSettings(byte[] image)
    {
        // settings.c:44-56 (0x0E70): CHAN_1_CALL 0, squelch, TX timeout, NOAA auto scan 0, key lock 0,
        // VOX switch 0, VOX level 0, mic sensitivity 2.
        Put(image, 0x0E70, 0, SquelchLevel, TxTimeoutIndex, 0, 0, 0, 0, 2);

        // settings.c:59-71 (0x0E78): backlight max 8 / min 0, channel display 2, cross band 0, battery save 4,
        // dual watch 0, backlight time 3, tail tone elimination 0, VFO open 1.
        Put(image, 0x0E78, 0x08, 2, 0, 4, 0, 3, 0, 1);

        // settings.c:74-84 (0x0E80): screen/MR/VFO channel of A (0, 0, VFO 202 = 137 MHz band) and B
        // (1, 1, VFO 205 = 400 MHz band); NOAA channels unused (0xFF).
        Put(image, 0x0E80, 0, 0, 202, 1, 1, 205, 0xFF, 0xFF);

        // settings.c:88-105 (0x0E88): FM radio 96.0 MHz (960 LE), channel 0, not in MR mode; padding 0xFF.
        Put(image, 0x0E88, 0xC0, 0x03, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF);

        // settings.c:115-123 (0x0E90): beep 1 with M-long action NONE (0 << 1 | 1), F1 short MONITOR (3),
        // F1 long NONE, F2 short SCAN (4), F2 long NONE, scan resume 1, auto lock 0, power-on display 2.
        Put(image, 0x0E90, 0x01, 3, 0, 4, 0, 1, 0, 2);

        // settings.c:126-127 (0x0E98): power-on password unused (PWRON_PASSWORD=0), left erased.
        // settings.c:130-143 (0x0EA0): voice prompt and RSSI bar levels, left erased (firmware defaults).

        // settings.c:146-153 (0x0EA8): alarm 0, roger 0, repeater tail tone 0, TX VFO 0, battery type 0.
        Put(image, 0x0EA8, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF);

        // ui/welcome.c:77-78 (0x0EB0, 0x0EC0): welcome strings, 16 bytes each, zero padded.
        PutText(image, 0x0EB0, WelcomeLine1, 16, 0x00);
        PutText(image, 0x0EC0, WelcomeLine2, 16, 0x00);

        // settings.c:156-167 (0x0ED0): DTMF side tone 1, separator '*', group call '#', decode response 0,
        // auto reset ("hold") 10 s, preload 30 (x10 ms), first code persist 10, hash code persist 10.
        Put(image, 0x0ED0, 1, (byte)'*', (byte)'#', 0, 10, 30, 10, 10);

        // settings.c:170-174 (0x0ED8): code persist 10, code interval 10, permit remote kill 0.
        Put(image, 0x0ED8, 10, 10, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF);

        // settings.c:178-200 (0x0EE0, 0x0EE8, 0x0EF0): ANI ID, kill code, revive code, 8 bytes each.
        PutText(image, 0x0EE0, "123", 8, 0x00);
        PutText(image, QuanshengEepromMap.KillCode, "ABCD9", 8, 0x00);
        PutText(image, QuanshengEepromMap.ReviveCode, "9DCBA", 8, 0x00);

        // settings.c:204-217 (0x0EF8, 0x0F08): DTMF up and down codes, 16 bytes each.
        PutText(image, 0x0EF8, "12345", 16, 0x00);
        PutText(image, 0x0F08, "54321", 16, 0x00);

        // settings.c:220-228 (0x0F18): default scan list 0; list 1 enabled, priority channels none (0xFF);
        // list 2 enabled, priority channels none.
        Put(image, 0x0F18, 0, 1, 0xFF, 0xFF, 1, 0xFF, 0xFF, 0xFF);

        // settings.c:231-250 (0x0F40): F_LOCK 0 (DEF), 350TX 0, KILLED 0, 200TX 0, 500TX 0, 350EN 1,
        // ScrambleEnable 1, byte 7 = battery text 2 (bits 2-3) | AM fix (bit 5).
        Put(image, QuanshengEepromMap.FLockBlock, 0, 0, 0, 0, 0, 1, 1, (2 << 2) | (1 << 5));
    }

    private static void WriteChannels(byte[] image)
    {
        WriteChannel(image, Call2mChannel, Call2mFrequency10Hz, 0, 0, 0, CodeTypeOff, CodeTypeOff, ModulationFm, OffsetOff, PowerHigh, narrow: false, Step12_5kHz, Band137MHz | ScanList1, Call2mName);
        WriteChannel(image, Call70cmChannel, Call70cmFrequency10Hz, 0, 0, 0, CodeTypeOff, CodeTypeOff, ModulationFm, OffsetOff, PowerHigh, narrow: false, Step12_5kHz, Band400MHz | ScanList1 | ScanList2, Call70cmName);
        WriteChannel(image, Repeater2mChannel, Repeater2mFrequency10Hz, Repeater2mOffset10Hz, 0, Ctcss885Index, CodeTypeOff, CodeTypeCtcss, ModulationFm, OffsetMinus, PowerHigh, narrow: false, Step12_5kHz, Band137MHz, Repeater2mName);
        WriteChannel(image, AirbandChannel, AirbandFrequency10Hz, 0, 0, 0, CodeTypeOff, CodeTypeOff, ModulationAm, OffsetOff, PowerLow, narrow: false, Step25kHz, Band108MHz, AirbandName);
        WriteChannel(image, PmrChannel, PmrFrequency10Hz, 0, 0, 0, CodeTypeOff, CodeTypeOff, ModulationFm, OffsetOff, PowerLow, narrow: true, Step6_25kHz, Band400MHz, PmrName);
        WriteChannel(image, DcsChannel, DcsFrequency10Hz, 0, Dcs023Index, Dcs023Index, CodeTypeDcs, CodeTypeDcs, ModulationFm, OffsetOff, PowerHigh, narrow: false, Step12_5kHz, Band400MHz, DcsName);
    }

    /// <summary>One MR channel: data (settings.c:613-633), attribute byte (misc.h:183-192) and name (settings.c:661-668).</summary>
    private static void WriteChannel(
        byte[] image, int channel, uint rx10Hz, uint offset10Hz, byte rxCode, byte txCode, byte rxCodeType,
        byte txCodeType, byte modulation, byte offsetDirection, byte power, bool narrow, byte step, int attributes,
        string name)
    {
        var data = image.AsSpan(QuanshengEepromMap.ChannelDataStart + (channel * QuanshengEepromMap.ChannelDataSize), 16);

        // Bytes 0-7: RX frequency and TX offset, u32 LE in 10 Hz units.
        BinaryPrimitives.WriteUInt32LittleEndian(data, rx10Hz);
        BinaryPrimitives.WriteUInt32LittleEndian(data[4..], offset10Hz);

        // Bytes 8-10: RX code, TX code, (TX code type << 4) | RX code type.
        data[8] = rxCode;
        data[9] = txCode;
        data[10] = (byte)((txCodeType << 4) | rxCodeType);

        // Byte 11: (modulation << 4) | offset direction.
        data[11] = (byte)((modulation << 4) | offsetDirection);

        // Byte 12: (busy channel lock << 4) | (power << 2) | (bandwidth << 1) | reverse; BCL and reverse off.
        data[12] = (byte)((power << 2) | ((narrow ? 1 : 0) << 1));

        // Byte 13: ((PTT ID & 7) << 1) | DTMF decode, both off.
        data[13] = 0;

        // Bytes 14-15: step index (frequencies.c:66-93), scrambler off.
        data[14] = step;
        data[15] = 0;

        image[QuanshengEepromMap.ChannelAttributesStart + channel] = (byte)attributes;
        PutText(image, QuanshengEepromMap.ChannelNamesStart + (channel * QuanshengEepromMap.ChannelNameSize), name, 16, 0x00);
    }

    private static void WriteCalibration(byte[] image, byte seed)
    {
        // Seeded filler for the whole calibration area 0x1E00-0x1FFF, then the fields the firmware reads.
        for (int i = QuanshengEepromMap.CalibrationStart; i < QuanshengEepromMap.Size; i++)
        {
            image[i] = (byte)((((i - QuanshengEepromMap.CalibrationStart) * 31) + (seed * 97) + 0x11) & 0x7F);
        }

        // settings.c:285 (0x1EC0) and 290 (0x1EC8): RSSI calibration, four u16 per band group.
        PutU16(image, 0x1EC0, (ushort)(70 + seed), (ushort)(90 + seed), (ushort)(110 + seed), (ushort)(130 + seed));
        PutU16(image, 0x1EC8, (ushort)(72 + seed), (ushort)(92 + seed), (ushort)(112 + seed), (ushort)(132 + seed));

        // settings.c:294-300 (0x1F40): battery calibration, six u16 (values below 5000 are used as stored).
        PutU16(image, 0x1F40, (ushort)(1900 + seed), (ushort)(2000 + seed), 2100, 2200, 2250, 2300);

        // settings.c:321-323 (0x1F88): "radio 1 .. 04 00 46 00 50 00 2C 0E", "radio 2 .. 05 00 ...":
        // crystal correction 3 + seed, 0x1F8A 0x46, 0x1F8C 0x50, volume gain 0x2C, DAC gain 0x0E.
        Put(image, 0x1F88, (byte)(3 + seed), 0x00, 0x46, 0x00, 0x50, 0x00, 0x2C, 0x0E);

        // settings.c:710-757 (0x1FF0): build options of the Makefile flags: FMRADIO | VOX | DTMF_CALLING,
        // FLASHLIGHT | WIDE_RX | BYP_RAW_DEMODULATORS | AM_FIX.
        Put(image, 0x1FF0, 0x89, 0x17, 0, 0, 0, 0, 0, 0);
    }

    private static void Put(byte[] image, int offset, params ReadOnlySpan<byte> bytes) => bytes.CopyTo(image.AsSpan(offset));

    private static void PutU16(byte[] image, int offset, params ReadOnlySpan<ushort> values)
    {
        for (int i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset + (2 * i)), values[i]);
        }
    }

    private static void PutText(byte[] image, int offset, string text, int length, byte padding)
    {
        var field = image.AsSpan(offset, length);
        field.Fill(padding);
        Encoding.ASCII.GetBytes(text, field);
    }
}
