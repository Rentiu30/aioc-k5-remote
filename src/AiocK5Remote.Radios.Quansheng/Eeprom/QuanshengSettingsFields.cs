// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Globalization;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>A decoded setting value.</summary>
/// <param name="Value">The value as the radio uses it.</param>
/// <param name="Valid">The stored bytes are valid; otherwise <paramref name="Value"/> is the firmware fallback.</param>
internal readonly record struct QuanshengDecodedSetting(string Value, bool Valid);

/// <summary>Describes one setting: where it lives, how the firmware decodes it and how aioc-k5-remote may change it.</summary>
internal sealed class QuanshengSettingDescriptor
{
    /// <summary>Gets the camelCase id.</summary>
    public required string Id { get; init; }

    /// <summary>Gets the group id.</summary>
    public required string Group { get; init; }

    /// <summary>Gets the radio menu name, or <see langword="null"/>.</summary>
    public string? Menu { get; init; }

    /// <summary>Gets the label.</summary>
    public required string Label { get; init; }

    /// <summary>Gets the edit kind.</summary>
    public required QuanshengSettingKind Kind { get; init; }

    /// <summary>Gets the static options of a select.</summary>
    public IReadOnlyList<QuanshengSettingOption> Options { get; init; } = [];

    /// <summary>Gets the options that depend on the image (channel lists, options enabled only when already set).</summary>
    public Func<byte[], IReadOnlyList<QuanshengSettingOption>>? OptionsFor { get; init; }

    /// <summary>Gets the smallest number.</summary>
    public int? Min { get; init; }

    /// <summary>Gets the largest number.</summary>
    public int? Max { get; init; }

    /// <summary>Gets the shortest text.</summary>
    public int? MinLength { get; init; }

    /// <summary>Gets the longest text.</summary>
    public int? MaxLength { get; init; }

    /// <summary>Gets the allowed characters of a text, or <see langword="null"/> for printable ASCII.</summary>
    public string? AllowedChars { get; init; }

    /// <summary>Gets a value indicating whether text input is upper-cased before validation.</summary>
    public bool UpperCase { get; init; }

    /// <summary>Gets the unit of a number.</summary>
    public string? Unit { get; init; }

    /// <summary>Gets the firmware fallback value.</summary>
    public required string Default { get; init; }

    /// <summary>Gets the reason the setting is read-only, or <see langword="null"/>.</summary>
    public string? ReadOnlyReason { get; init; }

    /// <summary>Gets the help text.</summary>
    public string? Help { get; init; }

    /// <summary>Gets the decoder (firmware semantics of <c>SETTINGS_InitEEPROM</c>).</summary>
    public required Func<byte[], QuanshengDecodedSetting> Decode { get; init; }

    /// <summary>
    /// Gets the encoder: (current image, target image, normalised value) -> problem or <see langword="null"/>.
    /// It patches only this setting's bytes/bits of the target. <see langword="null"/> for read-only settings.
    /// </summary>
    public Func<byte[], byte[], string, string?>? Encode { get; init; }
}

/// <summary>
/// The settings table. Offsets, bit positions, validity rules and fallbacks are facts from the QuanshengDock firmware
/// 0.32.21q: <c>SETTINGS_InitEEPROM</c> (<c>settings.c:40-279</c>) and <c>SETTINGS_SaveSettings</c>
/// (<c>settings.c:466-591</c>); menu ranges from <c>MENU_GetLimits</c> (<c>app/menu.c:114-374</c>); labels from
/// <c>ui/menu.c:42-370</c>.
/// </summary>
internal static class QuanshengSettingsFields
{
    /// <summary>Id of BLMin.</summary>
    internal const string BacklightMinId = "backlightMin";

    /// <summary>Id of BLMax.</summary>
    internal const string BacklightMaxId = "backlightMax";

    /// <summary>Byte holding BLMin (high nibble) and BLMax (low nibble) (<c>settings.c:60-61</c>).</summary>
    internal const int BacklightOffset = 0x0E78;

    /// <summary>Cross band byte (<c>settings.c:66</c>).</summary>
    internal const int CrossBandOffset = 0x0E7A;

    /// <summary>Dual watch byte (<c>settings.c:68</c>).</summary>
    internal const int DualWatchOffset = 0x0E7C;

    /// <summary>TX VFO byte (<c>settings.c:152</c>).</summary>
    internal const int TxVfoOffset = 0x0EAB;

    /// <summary>VOX switch byte (<c>settings.c:53</c>).</summary>
    internal const int VoxSwitchOffset = 0x0E75;

    /// <summary>VOX level byte (<c>settings.c:54</c>).</summary>
    internal const int VoxLevelOffset = 0x0E76;

    /// <summary>Repeater tail tone elimination byte (<c>settings.c:151</c>).</summary>
    internal const int RpSteOffset = 0x0EAA;

    /// <summary>DTMF decode response byte (<c>settings.c:162</c>).</summary>
    internal const int DtmfResponseOffset = 0x0ED3;

    /// <summary>Permit remote kill byte (<c>settings.c:174</c>).</summary>
    internal const int PermitRemoteKillOffset = 0x0EDA;

    /// <summary>Roger beep byte: 0 off, 1 ROGER, 2 MDC (<c>settings.c:150</c>).</summary>
    internal const int RogerOffset = 0x0EA9;

    /// <summary>
    /// The DTMF settings that make up the PTT ID tails (<c>app/dtmf.c:81-114</c> end of TX, <c>app/dtmf.c:466-503</c>
    /// start of TX, <c>driver/bk4819.c:1279-1302</c>): preload, the four persist/interval times and the up and down
    /// codes. Id, offset and size.
    /// </summary>
    internal static readonly ReadOnlyCollection<(string Id, int Offset, int Size)> DtmfTailFields = new(
    [
        ("preloadTime", 0x0ED5, 1),
        ("firstCodePersist", 0x0ED6, 1),
        ("hashCodePersist", 0x0ED7, 1),
        ("codePersist", 0x0ED8, 1),
        ("codeInterval", 0x0ED9, 1),
        ("upCode", 0x0EF8, 16),
        ("downCode", 0x0F08, 16),
    ]);

    /// <summary>Why the per-channel PTT ID can only be turned off or kept (shown in the Memory tab).</summary>
    internal const string PttIdReason =
        "a PTT ID makes the radio send DTMF codes or a tone on its own, at key-up after aioc-k5-remote unkeys (Down, Apollo) or delaying the unkey (Up); it can only be turned off or kept";

    /// <summary>Byte with beep (bit 0) and the M long-press action (bits 1-7) (<c>settings.c:115-116</c>).</summary>
    internal const int BeepMLongOffset = 0x0E90;

    /// <summary><c>ACTION_OPT_VOX</c> (<c>settings.h:84</c>).</summary>
    internal const int ActionVox = 5;

    /// <summary><c>ACTION_OPT_LEN</c> (<c>settings.h:93</c>): stored actions below it are kept by the firmware.</summary>
    internal const int ActionCount = 14;

    /// <summary>The side keys: id, offset, bit shift, firmware fallback (<c>settings.c:116-120</c>).</summary>
    internal static readonly ReadOnlyCollection<(string Id, int Offset, int Shift, int Fallback)> SideKeys = new(
    [
        ("f1Short", 0x0E91, 0, 3),
        ("f1Long", 0x0E92, 0, 0),
        ("f2Short", 0x0E93, 0, 4),
        ("f2Long", 0x0E94, 0, 0),
        ("mLong", BeepMLongOffset, 1, 0),
    ]);

    private const string DtmfChars = "0123456789ABCD*#";

    private const string VoxReason = "radio VOX keys the transmitter outside aioc-k5-remote's TX guard";
    private const string RpSteReason = "the radio keeps transmitting up to 1 s after aioc-k5-remote unkeys";
    private const string DtmfResponseReason = "REPLY and BOTH make the radio transmit on its own when it receives a DTMF call";
    private const string RemoteKillReason = "a DTMF kill call could disable the radio remotely; aioc-k5-remote never changes the kill settings";
    private const string KillCodeReason = "the kill and revive codes are never written and their values are not shown";
    private const string FlagBlockReason = "stored in the F-Lock/TX-unlock block 0x0F40, which aioc-k5-remote never writes";
    private const string CalibrationReason = "stored in the calibration area, which aioc-k5-remote never writes";
    private const string ContactsReason = "the DTMF contacts (0x1C00) are outside the write allow-list";
    private const string RogerReason = "the radio transmits the roger beep or the MDC burst on its own after aioc-k5-remote unkeys; it can only be turned off";
    private const string DtmfTailReason = "these DTMF codes and times set how long the radio keeps transmitting on its own for a channel's PTT ID (up to about 30 s), outside aioc-k5-remote's TX guard";
    private const string CrossBandReason = "with cross band the radio transmits on the other VFO, not the one aioc-k5-remote's TX guard checked; it can only be turned off";

    /// <summary>Gets every setting in schema order.</summary>
    internal static IReadOnlyList<QuanshengSettingDescriptor> All { get; } = Build();

    /// <summary>Gets every setting by id.</summary>
    internal static IReadOnlyDictionary<string, QuanshengSettingDescriptor> ById { get; } =
        All.ToDictionary(d => d.Id, StringComparer.Ordinal);

    /// <summary>Throw unless the image is 8 KiB.</summary>
    /// <param name="image">The image.</param>
    internal static void CheckImage(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length != QuanshengEepromMap.Size)
        {
            throw new ArgumentException($"The EEPROM image must be {QuanshengEepromMap.Size} bytes, not {image.Length}.", nameof(image));
        }
    }

    /// <summary>Normalise a change value: toggles to <c>true</c>/<c>false</c>, integers to invariant text.</summary>
    /// <param name="d">The setting.</param>
    /// <param name="raw">The value as sent.</param>
    /// <returns>The normalised value (unchanged when it cannot be parsed).</returns>
    internal static string Normalize(QuanshengSettingDescriptor d, string raw)
    {
        switch (d.Kind)
        {
            case QuanshengSettingKind.Toggle:
                return raw.Trim().ToUpperInvariant() switch
                {
                    "TRUE" or "1" or "ON" or "YES" => "true",
                    "FALSE" or "0" or "OFF" or "NO" => "false",
                    var other => other,
                };
            case QuanshengSettingKind.Number:
            case QuanshengSettingKind.Select:
                string t = raw.Trim();
                return int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v)
                    ? v.ToString(CultureInfo.InvariantCulture)
                    : t;
            default:
                return d.UpperCase ? raw.ToUpperInvariant() : raw;
        }
    }

    /// <summary>Check BLMin &lt; BLMax as the firmware decodes them (<c>settings.c:60-61</c>, <c>app/menu.c:529-537</c>).</summary>
    /// <param name="image">The image.</param>
    /// <returns><see langword="true"/> when the stored BLMin is below the effective BLMax.</returns>
    internal static bool BacklightOrderValid(byte[] image)
    {
        byte b = image[BacklightOffset];
        return (b >> 4) < EffectiveBacklightMax(b);
    }

    /// <summary>Effective cross band value (<c>settings.c:66</c>).</summary>
    /// <param name="raw">Stored byte.</param>
    /// <returns>0 (off), 1 or 2.</returns>
    internal static int EffectiveCrossBand(byte raw) => raw < 3 ? raw : 0;

    /// <summary>Effective VOX switch (<c>settings.c:53</c>).</summary>
    /// <param name="raw">Stored byte.</param>
    /// <returns>0 or 1.</returns>
    internal static int EffectiveVoxSwitch(byte raw) => raw < 2 ? raw : 0;

    /// <summary>Effective repeater tail tone elimination (<c>settings.c:151</c>).</summary>
    /// <param name="raw">Stored byte.</param>
    /// <returns>0..10.</returns>
    internal static int EffectiveRpSte(byte raw) => raw < 11 ? raw : 0;

    /// <summary>Effective DTMF decode response (<c>settings.c:162</c>).</summary>
    /// <param name="raw">Stored byte.</param>
    /// <returns>0 (do nothing), 1 (ring), 2 (reply) or 3 (both).</returns>
    internal static int EffectiveDtmfResponse(byte raw) => raw < 4 ? raw : 0;

    /// <summary>Effective roger beep (<c>settings.c:150</c>).</summary>
    /// <param name="raw">Stored byte.</param>
    /// <returns>0 (off), 1 (ROGER) or 2 (MDC).</returns>
    internal static int EffectiveRoger(byte raw) => raw < 3 ? raw : 0;

    /// <summary>Effective permit remote kill (<c>settings.c:174</c>).</summary>
    /// <param name="raw">Stored byte.</param>
    /// <returns>0 or 1 (an erased byte permits).</returns>
    internal static int EffectivePermitRemoteKill(byte raw) => raw < 2 ? raw : 1;

    /// <summary>Effective side-key action (<c>settings.c:116-120</c>).</summary>
    /// <param name="image">The image.</param>
    /// <param name="key">Index into <see cref="SideKeys"/>.</param>
    /// <returns>The <c>ACTION_OPT_*</c> value the radio uses.</returns>
    internal static int EffectiveSideKey(ReadOnlySpan<byte> image, int key)
    {
        var (_, offset, shift, fallback) = SideKeys[key];
        int raw = image[offset] >> shift;
        return raw < ActionCount ? raw : fallback;
    }

    private static int EffectiveBacklightMax(byte b) => (b & 0x0F) <= 10 ? b & 0x0F : 10;

    private static List<QuanshengSettingDescriptor> Build()
    {
        var sideFunctions = new (int Id, string Label)[]
        {
            // ui/menu.c:342-370 compiled with FLASHLIGHT=1, VOX=1, ALARM=0, FMRADIO=1, TX1750=0, BLMIN_TMP_OFF=0;
            // ids from settings.h:78-93.
            (0, "NONE"), (1, "FLASH LIGHT"), (2, "POWER"), (3, "MONITOR"), (4, "SCAN"), (ActionVox, "VOX"),
            (7, "FM RADIO"), (9, "LOCK KEYPAD"), (10, "SWITCH VFO"), (11, "VFO/MR"), (12, "SWITCH DEMODUL"),
        };
        var notCompiled = new Dictionary<int, string> { [6] = "ALARM", [8] = "1750HZ", [13] = "BLMIN TMP OFF" };

        var list = new List<QuanshengSettingDescriptor>
        {
            // ---------------------------------------------------------------- Receive
            NumberByte("sql", "receive", "Sql", "Squelch level", 0x0E71, 0, 9, fallback: 1, valid: r => r < 10), // settings.c:46
            ToggleByte("ste", "receive", "STE", "Squelch tail elimination", 0x0E7E, fallback: false), // settings.c:70
            RxMode(),
            ChannelSelect("call1", "receive", "1 Call", "One-key call channel", 0x0E70, allowNone: false, fallback: 0), // settings.c:44
            SelectByte("scanResume", "receive", "ScnRev", "Scan resume mode", 0x0E95, fallback: 1, Labels("TIMEOUT", "CARRIER", "STOP")), // settings.c:121

            // ---------------------------------------------------------------- Transmit
            SelectByte(
                "txTimeout", "transmit", "TxTOut", "Radio TX timeout", 0x0E72, fallback: 1, // settings.c:47
                Labels("30 sec", "1 min", "2 min", "3 min", "4 min", "5 min", "6 min", "7 min", "8 min", "9 min", "15 min"), // ui/menu.c:187-200
                help: "The radio's own TX time limit. aioc-k5-remote's own 120 s limit stays the hard cap."),
            SelectByte(
                "mic", "transmit", "Mic", "Microphone gain", 0x0E77, fallback: 4, // settings.c:56
                Labels("+1.5 dB", "+4.0 dB", "+8.0 dB", "+12.0 dB", "+15.5 dB")), // misc.c:80 gMicGain_dB2 {3,8,16,24,31} half-dB
            Roger(),
            SelectByte(
                "rpSte", "transmit", "RP STE", "Repeater tail tone elimination", RpSteOffset, fallback: 0, // settings.c:151
                Labels("OFF", "100 ms", "200 ms", "300 ms", "400 ms", "500 ms", "600 ms", "700 ms", "800 ms", "900 ms", "1000 ms"),
                readOnly: RpSteReason),
            Vox(),
            SelectByte("batterySave", "transmit", "BatSav", "Battery save", 0x0E7B, fallback: 4, Labels("OFF", "1:1", "1:2", "1:3", "1:4")), // settings.c:67

            // ---------------------------------------------------------------- Keys (settings.c:115-122)
            SideKey(0, "F1Shrt", "Side key 1 short press", sideFunctions, notCompiled),
            SideKey(1, "F1Long", "Side key 1 long press", sideFunctions, notCompiled),
            SideKey(2, "F2Shrt", "Side key 2 short press", sideFunctions, notCompiled),
            SideKey(3, "F2Long", "Side key 2 long press", sideFunctions, notCompiled),
            SideKey(4, "M Long", "M key long press", sideFunctions, notCompiled),
            ToggleByte("autoKeyLock", "keys", "KeyLck", "Automatic keypad lock", 0x0E96, fallback: false), // settings.c:122

            // ---------------------------------------------------------------- Display
            SelectByte("channelDisplay", "display", "ChDisp", "Channel display mode", 0x0E79, fallback: 0, Labels("FREQ", "CHANNEL NUMBER", "NAME", "NAME + FREQ")), // settings.c:65
            SelectByte("powerOnDisplay", "display", "POnMsg", "Power-on display", 0x0E97, fallback: 2, Labels("FULL", "MESSAGE", "VOLTAGE", "NONE")), // settings.c:123
            WelcomeLine("welcomeLine1", "Welcome line 1", 0x0EB0), // ui/welcome.c:77
            WelcomeLine("welcomeLine2", "Welcome line 2", 0x0EC0), // ui/welcome.c:78
            SelectByte("backlight", "display", "BackLt", "Backlight time", 0x0E7D, fallback: 3, Labels("OFF", "5 sec", "10 sec", "20 sec", "1 min", "2 min", "4 min", "ON")), // settings.c:69
            BacklightMin(),
            BacklightMax(),
            BitToggle("beep", "display", "Beep", "Key beep", BeepMLongOffset, bit: 0, readOnly: null), // settings.c:115
            new()
            {
                // settings.c:243: battery text, bits 2-3 of 0x0F47, values above 2 -> 2.
                Id = "batteryText", Group = "display", Menu = "BatTxt", Label = "Battery text", Kind = QuanshengSettingKind.Select,
                Options = Labels("NONE", "VOLTAGE", "PERCENT"), Default = "2", ReadOnlyReason = FlagBlockReason,
                Decode = img =>
                {
                    int raw = (img[0x0F47] >> 2) & 3;
                    return raw <= 2 ? new(Text(raw), true) : new("2", false);
                },
            },
            BitToggle("micBar", "display", "MicBar", "Microphone bar", 0x0F47, bit: 4, readOnly: FlagBlockReason), // settings.c:245
            new()
            {
                // settings.c:250: backlight on TX/RX, bits 6-7 of 0x0F47.
                Id = "backlightTxRx", Group = "display", Menu = "BltTRX", Label = "Backlight on TX/RX", Kind = QuanshengSettingKind.Select,
                Options = Labels("OFF", "TX", "RX", "TX/RX"), Default = "0", ReadOnlyReason = FlagBlockReason,
                Decode = img => new(Text((img[0x0F47] >> 6) & 3), true),
            },
            BitToggle("amFix", "display", "AM Fix", "AM fix", 0x0F47, bit: 5, readOnly: FlagBlockReason), // settings.c:248
            BitToggle("liveDtmf", "display", "D Live", "Live DTMF decoder", 0x0F47, bit: 1, readOnly: FlagBlockReason), // settings.c:242

            // ---------------------------------------------------------------- Scan (settings.c:219-228)
            SelectByte("scanListDefault", "scan", "SList", "Scan list", 0x0F18, fallback: 0, Labels("LIST1", "LIST2", "ALL")),
            ToggleByte("scanList1Enabled", "scan", null, "Scan list 1 enabled", 0x0F19, fallback: false),
            ChannelSelect("scanList1Priority1", "scan", null, "Scan list 1 priority channel 1", 0x0F1A, allowNone: true, fallback: -1),
            ChannelSelect("scanList1Priority2", "scan", null, "Scan list 1 priority channel 2", 0x0F1B, allowNone: true, fallback: -1),
            ToggleByte("scanList2Enabled", "scan", null, "Scan list 2 enabled", 0x0F1C, fallback: false),
            ChannelSelect("scanList2Priority1", "scan", null, "Scan list 2 priority channel 1", 0x0F1D, allowNone: true, fallback: -1),
            ChannelSelect("scanList2Priority2", "scan", null, "Scan list 2 priority channel 2", 0x0F1E, allowNone: true, fallback: -1),

            // ---------------------------------------------------------------- DTMF (settings.c:155-217)
            ToggleByte("sideTone", "dtmf", "D ST", "DTMF side tone", 0x0ED0, fallback: true),
            DtmfChar("separateCode", "Separate code", 0x0ED1, '*'),
            DtmfChar("groupCode", "Group call code", 0x0ED2, '#'),
            SelectByte("dtmfResponse", "dtmf", "D Resp", "DTMF decode response", DtmfResponseOffset, fallback: 0, Labels("DO NOTHING", "RING", "REPLY", "BOTH"), readOnly: DtmfResponseReason),
            new()
            {
                // settings.c:163: the firmware keeps every stored value (both branches of the fallback yield Data[4]);
                // the menu range is 5..60 s (app/menu.c:327-330).
                Id = "autoResetTime", Group = "dtmf", Menu = "D Hold", Label = "DTMF auto reset time", Kind = QuanshengSettingKind.Number,
                Min = 5, Max = 60, Unit = "s", Default = "10",
                Decode = img => new(Text(img[0x0ED4]), img[0x0ED4] is >= 5 and <= 60),
                Encode = (_, target, value) => PatchNumber(target, 0x0ED4, 0, 0xFF, value, 5, 60),
            },
            NumberByte("preloadTime", "dtmf", "D Prel", "DTMF preload time", 0x0ED5, 3, 99, fallback: 30, valid: r => r < 101, unit: "x10 ms", readOnly: DtmfTailReason), // settings.c:165
            NumberByte("firstCodePersist", "dtmf", null, "DTMF first code persist time", 0x0ED6, 0, 100, fallback: 10, valid: r => r < 101, unit: "x10 ms", readOnly: DtmfTailReason), // settings.c:166
            NumberByte("hashCodePersist", "dtmf", null, "DTMF # code persist time", 0x0ED7, 0, 100, fallback: 10, valid: r => r < 101, unit: "x10 ms", readOnly: DtmfTailReason), // settings.c:167
            NumberByte("codePersist", "dtmf", null, "DTMF code persist time", 0x0ED8, 0, 100, fallback: 10, valid: r => r < 101, unit: "x10 ms", readOnly: DtmfTailReason), // settings.c:171
            NumberByte("codeInterval", "dtmf", null, "DTMF code interval", 0x0ED9, 0, 100, fallback: 10, valid: r => r < 101, unit: "x10 ms", readOnly: DtmfTailReason), // settings.c:172
            ToggleByte("permitRemoteKill", "dtmf", null, "Permit remote kill", PermitRemoteKillOffset, fallback: true, readOnly: RemoteKillReason),
            DtmfText("aniId", "ANI ID", "ANI ID", 0x0EE0, size: 8, minLength: 3, maxLength: 7, fallback: "123"), // settings.c:178-183
            DtmfText("upCode", "UPCode", "DTMF up code", 0x0EF8, size: 16, minLength: 1, maxLength: 16, fallback: "12345", readOnly: DtmfTailReason), // settings.c:203-209
            DtmfText("downCode", "DWCode", "DTMF down code", 0x0F08, size: 16, minLength: 1, maxLength: 16, fallback: "54321", readOnly: DtmfTailReason), // settings.c:211-217
            SecretCode("killCode", "DTMF kill code", QuanshengEepromMap.KillCode),
            SecretCode("reviveCode", "DTMF revive code", QuanshengEepromMap.ReviveCode),
            new()
            {
                Id = "dtmfContacts", Group = "dtmf", Menu = "D List", Label = "DTMF contacts", Kind = QuanshengSettingKind.Text,
                Default = string.Empty, ReadOnlyReason = ContactsReason, Decode = _ => new(string.Empty, true),
            },

            // ---------------------------------------------------------------- Battery
            SelectByte("batteryType", "battery", "BatTyp", "Battery type", 0x0EAC, fallback: 0, Labels("1600mAh", "2200mAh")), // settings.c:153
            new()
            {
                // settings.c:294 reads 0x1F40; app/menu.c BatCal edits gBatteryCalibration[3] (0x1F46), range 1600..2200.
                Id = "batteryCalibration", Group = "battery", Menu = "BatCal", Label = "Battery calibration", Kind = QuanshengSettingKind.Number,
                Min = 1600, Max = 2200, Default = "2200", ReadOnlyReason = CalibrationReason,
                Decode = img => new(Text(BinaryPrimitives.ReadUInt16LittleEndian(img.AsSpan(0x1F46))), true),
            },

            // ---------------------------------------------------------------- Hidden menu (settings.c:231-240, 0x0F40)
            SelectByte(
                "fLock", "hidden", "F Lock", "TX frequency lock", QuanshengEepromMap.FLockBlock, fallback: 0,
                Labels("DEFAULT+ 137-174 400-470", "FCC HAM 144-148 420-450", "CE HAM 144-146 430-440", "GB HAM 144-148 430-440", "137-174 400-430", "137-174 400-438", "DISABLE ALL", "UNLOCK ALL"), // ui/menu.c:282-291
                readOnly: FlagBlockReason),
            ToggleByte("tx200", "hidden", "Tx 200", "TX 174-350 MHz", 0x0F43, fallback: false, readOnly: FlagBlockReason),
            ToggleByte("tx350", "hidden", "Tx 350", "TX 350-400 MHz", 0x0F41, fallback: false, readOnly: FlagBlockReason),
            ToggleByte("tx500", "hidden", "Tx 500", "TX 470-600 MHz", 0x0F44, fallback: false, readOnly: FlagBlockReason),
            ToggleByte("enable350", "hidden", "350 En", "350 MHz band enabled", 0x0F45, fallback: true, readOnly: FlagBlockReason),
            ToggleByte("scrambleEnable", "hidden", "ScraEn", "Scrambler enabled", 0x0F46, fallback: true, readOnly: FlagBlockReason),
            ToggleByte("killed", "hidden", null, "Killed by DTMF", 0x0F42, fallback: false, readOnly: FlagBlockReason),
        };

        return list;
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static ReadOnlyCollection<QuanshengSettingOption> Labels(params string[] labels) =>
        new(labels.Select((l, i) => new QuanshengSettingOption(Text(i), l)).ToArray());

    private static void Patch(byte[] target, int offset, int shift, int mask, int value) =>
        target[offset] = (byte)((target[offset] & ~(mask << shift)) | ((value & mask) << shift));

    private static string? PatchNumber(byte[] target, int offset, int shift, int mask, string value, int min, int max)
    {
        if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) || v < min || v > max)
        {
            return $"must be a number {min}..{max}";
        }

        Patch(target, offset, shift, mask, v);
        return null;
    }

    private static QuanshengSettingDescriptor NumberByte(
        string id, string group, string? menu, string label, int offset, int min, int max, int fallback, Func<int, bool> valid,
        string? unit = null, string? readOnly = null)
    {
        return new()
        {
            Id = id, Group = group, Menu = menu, Label = label, Kind = QuanshengSettingKind.Number,
            Min = min, Max = max, Unit = unit, Default = Text(fallback), ReadOnlyReason = readOnly,
            Decode = img => valid(img[offset]) ? new(Text(img[offset]), true) : new(Text(fallback), false),
            Encode = readOnly is not null ? null : (_, target, value) => PatchNumber(target, offset, 0, 0xFF, value, min, max),
        };
    }

    private static QuanshengSettingDescriptor Roger()
    {
        // settings.c:150; ui/menu.c labels OFF/ROGER/MDC; driver/bk4819.c:1776-1783 plays it at the end of every TX.
        var options = Labels("OFF", "ROGER", "MDC");
        return new()
        {
            Id = "roger", Group = "transmit", Menu = "Roger", Label = "Roger beep", Kind = QuanshengSettingKind.Select,
            Options = options, Default = "0",
            Help = "Roger and MDC can only be turned off: " + RogerReason + ".",
            OptionsFor = img =>
            {
                int current = EffectiveRoger(img[RogerOffset]);
                return options
                    .Select(o => o.Value != "0" && o.Value != Text(current) ? o with { Disabled = true, DisabledReason = RogerReason } : o)
                    .ToArray();
            },
            Decode = img => img[RogerOffset] < 3 ? new(Text(img[RogerOffset]), true) : new("0", false),
            Encode = (current, target, value) =>
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int v) || v > 2)
                {
                    return "not one of the radio's options (0, 1, 2)";
                }

                if (v != 0 && v != EffectiveRoger(current[RogerOffset]))
                {
                    return "the roger beep cannot be turned on: " + RogerReason;
                }

                target[RogerOffset] = (byte)v;
                return null;
            },
        };
    }

    private static QuanshengSettingDescriptor SelectByte(
        string id, string group, string? menu, string label, int offset, int fallback, IReadOnlyList<QuanshengSettingOption> options,
        string? readOnly = null, string? help = null)
    {
        return new()
        {
            Id = id, Group = group, Menu = menu, Label = label, Kind = QuanshengSettingKind.Select,
            Options = options, Default = Text(fallback), ReadOnlyReason = readOnly, Help = help,
            Decode = img => img[offset] < options.Count ? new(Text(img[offset]), true) : new(Text(fallback), false),
            Encode = readOnly is not null ? null : (_, target, value) => EncodeSelect(target, offset, 0, 0xFF, value, options),
        };
    }

    private static string? EncodeSelect(byte[] target, int offset, int shift, int mask, string value, IReadOnlyList<QuanshengSettingOption> options)
    {
        var option = options.FirstOrDefault(o => o.Value == value);
        if (option is null)
        {
            return $"not one of the radio's options ({string.Join(", ", options.Where(o => !o.Disabled).Select(o => o.Value))})";
        }

        if (option.Disabled)
        {
            return $"{option.Label} cannot be selected: {option.DisabledReason}";
        }

        Patch(target, offset, shift, mask, int.Parse(option.Value, CultureInfo.InvariantCulture));
        return null;
    }

    private static QuanshengSettingDescriptor ToggleByte(
        string id, string group, string? menu, string label, int offset, bool fallback, string? readOnly = null)
    {
        string fb = fallback ? "true" : "false";
        return new()
        {
            Id = id, Group = group, Menu = menu, Label = label, Kind = QuanshengSettingKind.Toggle,
            Default = fb, ReadOnlyReason = readOnly,
            Decode = img => img[offset] < 2 ? new(img[offset] == 1 ? "true" : "false", true) : new(fb, false),
            Encode = readOnly is not null ? null : (_, target, value) => EncodeToggle(value, on => target[offset] = (byte)(on ? 1 : 0)),
        };
    }

    private static QuanshengSettingDescriptor BitToggle(string id, string group, string menu, string label, int offset, int bit, string? readOnly)
    {
        return new()
        {
            Id = id, Group = group, Menu = menu, Label = label, Kind = QuanshengSettingKind.Toggle,
            Default = "false", ReadOnlyReason = readOnly,
            Decode = img => new(((img[offset] >> bit) & 1) == 1 ? "true" : "false", true),
            Encode = readOnly is not null ? null : (_, target, value) => EncodeToggle(value, on => Patch(target, offset, bit, 1, on ? 1 : 0)),
        };
    }

    private static string? EncodeToggle(string value, Action<bool> write)
    {
        switch (value)
        {
            case "true":
                write(true);
                return null;
            case "false":
                write(false);
                return null;
            default:
                return "must be true or false";
        }
    }

    private static QuanshengSettingDescriptor RxMode()
    {
        // ui/menu.c:202-208 labels; app/menu.c:960 decode; app/menu.c:543-549 encode with TX_VFO.
        var options = Labels("MAIN ONLY", "DUAL RX RESPOND", "CROSS BAND", "MAIN TX DUAL RX");
        return new()
        {
            Id = "rxMode", Group = "receive", Menu = "RxMode", Label = "RX mode (dual watch / cross band)", Kind = QuanshengSettingKind.Select,
            Options = options, Default = "1",
            Help = "Cross band options can only be turned off: " + CrossBandReason + ".",
            OptionsFor = img =>
            {
                bool crossBandOn = EffectiveCrossBand(img[CrossBandOffset]) != 0;
                return options
                    .Select(o => (int.Parse(o.Value, CultureInfo.InvariantCulture) & 2) != 0 && !crossBandOn
                        ? o with { Disabled = true, DisabledReason = CrossBandReason }
                        : o)
                    .ToArray();
            },
            Decode = img =>
            {
                byte dwRaw = img[DualWatchOffset];
                byte xbRaw = img[CrossBandOffset];
                int dw = dwRaw < 3 ? dwRaw : 1; // DUAL_WATCH_CHAN_A
                int xb = EffectiveCrossBand(xbRaw);
                return new(Text((dw != 0 ? 1 : 0) + (xb != 0 ? 2 : 0)), dwRaw < 3 && xbRaw < 3);
            },
            Encode = (_, target, value) =>
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int v) || v > 3)
                {
                    return "not one of the radio's options (0, 1)";
                }

                if ((v & 2) != 0)
                {
                    return "cross band cannot be turned on: " + CrossBandReason;
                }

                int txVfo = target[TxVfoOffset] < 2 ? target[TxVfoOffset] : 0; // settings.c:152
                target[DualWatchOffset] = (byte)((txVfo + 1) * (v & 1));
                target[CrossBandOffset] = 0;
                return null;
            },
        };
    }

    private static QuanshengSettingDescriptor Vox()
    {
        // settings.c:53-54; ui/menu.c MENU_VOX shows OFF or the level 1..10 (app/menu.c MENU_ShowCurrentSetting).
        var options = new ReadOnlyCollection<QuanshengSettingOption>(
            Enumerable.Range(0, 11).Select(i => new QuanshengSettingOption(Text(i), i == 0 ? "OFF" : Text(i))).ToArray());
        return new()
        {
            Id = "vox", Group = "transmit", Menu = "VOX", Label = "VOX", Kind = QuanshengSettingKind.Select,
            Options = options, Default = "0", ReadOnlyReason = VoxReason,
            Decode = img =>
            {
                byte sw = img[VoxSwitchOffset];
                byte level = img[VoxLevelOffset];
                int on = EffectiveVoxSwitch(sw);
                int lvl = level < 10 ? level : 1;
                return new(Text(on != 0 ? lvl + 1 : 0), sw < 2 && level < 10);
            },
        };
    }

    private static QuanshengSettingDescriptor SideKey(
        int key, string menu, string label, (int Id, string Label)[] functions, Dictionary<int, string> notCompiled)
    {
        var (id, offset, shift, fallback) = SideKeys[key];
        int mask = shift == 0 ? 0xFF : 0x7F;
        const string voxReason = VoxReason;
        return new()
        {
            Id = id, Group = "keys", Menu = menu, Label = label, Kind = QuanshengSettingKind.Select,
            Options = functions.Select(f => new QuanshengSettingOption(Text(f.Id), f.Label)).ToArray(),
            Default = Text(fallback),
            OptionsFor = img =>
            {
                int current = EffectiveSideKey(img, key);
                var options = functions
                    .Select(f => f.Id == ActionVox && current != ActionVox
                        ? new QuanshengSettingOption(Text(f.Id), f.Label, true, voxReason)
                        : new QuanshengSettingOption(Text(f.Id), f.Label))
                    .ToList();
                if (notCompiled.TryGetValue(current, out var name))
                {
                    options.Add(new(Text(current), name + " (not in this firmware build)", true, "not compiled into firmware 0.32.21q"));
                }

                return options;
            },
            Decode = img =>
            {
                int raw = img[offset] >> shift;
                return raw < ActionCount ? new(Text(raw), true) : new(Text(fallback), false);
            },
            Encode = (current, target, value) =>
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int v) || functions.All(f => f.Id != v))
                {
                    return $"not one of the radio's options ({string.Join(", ", functions.Where(f => f.Id != ActionVox).Select(f => f.Id))})";
                }

                if (v == ActionVox && EffectiveSideKey(current, key) != ActionVox)
                {
                    return "VOX cannot be selected: " + voxReason;
                }

                Patch(target, offset, shift, mask, v);
                return null;
            },
        };
    }

    private static QuanshengSettingDescriptor ChannelSelect(string id, string group, string? menu, string label, int offset, bool allowNone, int fallback)
    {
        // Values are 1-based channel numbers, "" = none (stored as 0xFF). IS_MR_CHANNEL(x) = x <= 199 (misc.h:39).
        string fb = fallback < 0 ? string.Empty : Text(fallback + 1);
        return new()
        {
            Id = id, Group = group, Menu = menu, Label = label, Kind = QuanshengSettingKind.Select,
            Default = fb,
            OptionsFor = img => ChannelOptions(img, allowNone),
            Decode = img =>
            {
                byte raw = img[offset];
                if (raw < QuanshengEepromMap.ChannelCount)
                {
                    return new(Text(raw + 1), true);
                }

                return new(fb, allowNone && raw == 0xFF);
            },
            Encode = (_, target, value) =>
            {
                if (value.Length == 0 && allowNone)
                {
                    target[offset] = 0xFF;
                    return null;
                }

                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1 || n > QuanshengEepromMap.ChannelCount)
                {
                    return allowNone ? "must be a channel 1..200 or empty" : "must be a channel 1..200";
                }

                target[offset] = (byte)(n - 1);
                return null;
            },
        };
    }

    private static List<QuanshengSettingOption> ChannelOptions(byte[] image, bool allowNone)
    {
        var options = new List<QuanshengSettingOption>(QuanshengEepromMap.ChannelCount + 1);
        if (allowNone)
        {
            options.Add(new(string.Empty, "NONE"));
        }

        foreach (var ch in QuanshengChannelCodec.DecodeAll(image))
        {
            string text = ch.IsEmpty
                ? "(empty)"
                : ch.Name.Length > 0 ? ch.Name : QuanshengBands.FormatMHz(ch.RxFrequency10Hz);
            options.Add(new(Text(ch.Number + 1), string.Create(CultureInfo.InvariantCulture, $"CH-{ch.Number + 1:000} {text}")));
        }

        return options;
    }

    private static QuanshengSettingDescriptor BacklightMin() => new()
    {
        // settings.c:61: BLMin is the high nibble, used only when below the effective BLMax, else 0.
        Id = BacklightMinId, Group = "display", Menu = "BLMin", Label = "Backlight minimum brightness", Kind = QuanshengSettingKind.Number,
        Min = 0, Max = 9, Default = "0", Help = "Must stay below BLMax.",
        Decode = img =>
        {
            byte b = img[BacklightOffset];
            int min = b >> 4;
            return min < EffectiveBacklightMax(b) ? new(Text(min), true) : new("0", false);
        },
        Encode = (_, target, value) => PatchNumber(target, BacklightOffset, 4, 0x0F, value, 0, 9),
    };

    private static QuanshengSettingDescriptor BacklightMax() => new()
    {
        // settings.c:60: BLMax is the low nibble, values above 10 -> 10; menu range 1..10 (app/menu.c:138-141).
        Id = BacklightMaxId, Group = "display", Menu = "BLMax", Label = "Backlight maximum brightness", Kind = QuanshengSettingKind.Number,
        Min = 1, Max = 10, Default = "10", Help = "Must stay above BLMin.",
        Decode = img =>
        {
            int max = img[BacklightOffset] & 0x0F;
            return max <= 10 ? new(Text(max), true) : new("10", false);
        },
        Encode = (_, target, value) => PatchNumber(target, BacklightOffset, 0, 0x0F, value, 1, 10),
    };

    private static QuanshengSettingDescriptor WelcomeLine(string id, string label, int offset) => new()
    {
        // ui/welcome.c:51-52, 77-78: 16 bytes read into char[16] and printed with strlen, so at most 15 characters
        // keep the terminator inside the buffer; 10 px per character on a 128 px display shows about 12.
        Id = id, Group = "display", Menu = null, Label = label, Kind = QuanshengSettingKind.Text,
        MinLength = 0, MaxLength = 15, Default = string.Empty,
        Help = "Shown at power-on when POnMsg is MESSAGE; the display fits about 12 characters.",
        Decode = img => new(PrintableAscii(img.AsSpan(offset, 16)), true),
        Encode = (_, target, value) =>
        {
            if (value.Length > 15 || value.Any(c => c is < ' ' or > '~'))
            {
                return "must be at most 15 printable ASCII characters";
            }

            WriteText(target.AsSpan(offset, 16), value);
            return null;
        },
    };

    private static QuanshengSettingDescriptor DtmfChar(string id, string label, int offset, char fallback) => new()
    {
        // settings.c:160-161: DTMF_ValidateCodes(Data + n, 1) or the default character.
        Id = id, Group = "dtmf", Menu = null, Label = label, Kind = QuanshengSettingKind.Text,
        MinLength = 1, MaxLength = 1, AllowedChars = DtmfChars, UpperCase = true, Default = fallback.ToString(),
        Decode = img => IsDtmf(img[offset]) ? new(((char)img[offset]).ToString(), true) : new(fallback.ToString(), false),
        Encode = (_, target, value) =>
        {
            if (value.Length != 1 || !IsDtmf((byte)value[0]))
            {
                return "must be one DTMF character (0-9, A-D, *, #)";
            }

            target[offset] = (byte)value[0];
            return null;
        },
    };

    private static QuanshengSettingDescriptor DtmfText(
        string id, string menu, string label, int offset, int size, int minLength, int maxLength, string fallback, string? readOnly = null) => new()
    {
        // settings.c:178-217 with DTMF_ValidateCodes (app/dtmf.c:116-136).
        Id = id, Group = "dtmf", Menu = menu, Label = label, Kind = QuanshengSettingKind.Text,
        MinLength = minLength, MaxLength = maxLength, AllowedChars = DtmfChars, UpperCase = true, Default = fallback, ReadOnlyReason = readOnly,
        Decode = img => TryDtmfCode(img.AsSpan(offset, size), out var code) ? new(code, true) : new(fallback, false),
        Encode = readOnly is not null ? null : (_, target, value) =>
        {
            if (value.Length < minLength || value.Length > maxLength || value.Any(c => c > 0x7F || !IsDtmf((byte)c)))
            {
                return $"must be {minLength}..{maxLength} DTMF characters (0-9, A-D, *, #)";
            }

            WriteText(target.AsSpan(offset, size), value);
            return null;
        },
    };

    private static QuanshengSettingDescriptor SecretCode(string id, string label, int offset) => new()
    {
        // settings.c:186-200: the value never leaves the server; only whether a valid code is stored.
        Id = id, Group = "dtmf", Menu = null, Label = label, Kind = QuanshengSettingKind.Text,
        Default = "default", ReadOnlyReason = KillCodeReason,
        Decode = img => new(TryDtmfCode(img.AsSpan(offset, 8), out _) ? "set" : "default", true),
    };

    /// <summary>Check a byte is a DTMF character (<c>app/dtmf.c:131</c>).</summary>
    private static bool IsDtmf(byte b) => b is (>= (byte)'0' and <= (byte)'9') or (>= (byte)'A' and <= (byte)'D') or (byte)'*' or (byte)'#';

    /// <summary><c>DTMF_ValidateCodes</c> (<c>app/dtmf.c:116-136</c>): first byte must not be 0/0xFF; stop at 0/0xFF; only DTMF characters.</summary>
    private static bool TryDtmfCode(ReadOnlySpan<byte> bytes, out string code)
    {
        code = string.Empty;
        if (bytes[0] is 0x00 or 0xFF)
        {
            return false;
        }

        int length = 0;
        for (; length < bytes.Length; length++)
        {
            if (bytes[length] is 0x00 or 0xFF)
            {
                break;
            }

            if (!IsDtmf(bytes[length]))
            {
                return false;
            }
        }

        code = System.Text.Encoding.ASCII.GetString(bytes[..length]);
        return true;
    }

    private static string PrintableAscii(ReadOnlySpan<byte> bytes)
    {
        int length = 0;
        while (length < bytes.Length && bytes[length] is >= 0x20 and <= 0x7E)
        {
            length++;
        }

        return System.Text.Encoding.ASCII.GetString(bytes[..length]);
    }

    private static void WriteText(Span<byte> field, string value)
    {
        field.Clear();
        for (int i = 0; i < value.Length; i++)
        {
            field[i] = (byte)value[i];
        }
    }
}
