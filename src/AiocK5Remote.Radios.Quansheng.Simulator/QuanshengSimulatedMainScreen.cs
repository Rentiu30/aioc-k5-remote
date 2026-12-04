// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Radios.Quansheng.Mirror;
using AiocK5Remote.Radios.Quansheng.Protocol;

namespace AiocK5Remote.Radios.Quansheng.Simulator;

/// <summary>Whether a slot of the interactive main screen shows a VFO (frequency mode) or a memory channel.</summary>
public enum QuanshengSimulatedSlotMode
{
    /// <summary>Frequency mode (<c>F1</c>..<c>F7</c>).</summary>
    Vfo = 0,

    /// <summary>Memory channel mode (<c>M1</c>..<c>M200</c>).</summary>
    Memory,
}

/// <summary>The channel or frequency scan of the interactive main screen (<c>gScanStateDir</c>).</summary>
public enum QuanshengSimulatedScan
{
    /// <summary>No scan.</summary>
    None = 0,

    /// <summary>A memory channel scan of the scan list <c>SList</c> (status indicator <c>1</c>, <c>2</c> or <c>*</c>).</summary>
    Channels,

    /// <summary>A frequency scan of the VFO band (status indicator <c>S</c>).</summary>
    Frequency,
}

/// <summary>The scanner screen of the interactive main screen (<c>DISPLAY_SCANNER</c>, <c>app/scanner.c</c>).</summary>
public enum QuanshengSimulatedScanner
{
    /// <summary>No scanner screen.</summary>
    None = 0,

    /// <summary>The CTCSS/DCS code scanner on the VFO frequency (F + *, <c>SCANNER_Start(true)</c>).</summary>
    CodeScan,

    /// <summary>The frequency counter (F + 4, <c>SCANNER_Start(false)</c>).</summary>
    FrequencyCounter,
}

/// <summary>One VFO slot (A or B) of the interactive main screen.</summary>
public sealed class QuanshengSimulatedSlot
{
    private readonly QuanshengChannel[] _vfo;

    internal QuanshengSimulatedSlot(QuanshengChannel[] vfo, bool[] vfoCompander)
    {
        _vfo = vfo;
        VfoCompander = vfoCompander;
        Current = vfo[0];
    }

    /// <summary>Gets whether the slot shows a VFO or a memory channel.</summary>
    public QuanshengSimulatedSlotMode Mode { get; internal set; }

    /// <summary>Gets the 0-based memory channel the slot shows or returns to (<c>gEeprom.MrChannel</c>).</summary>
    public int MrChannel { get; internal set; }

    /// <summary>Gets the band index 0..6 of the slot's VFO (<c>gEeprom.FreqChannel</c> - 200).</summary>
    public int Band { get; internal set; }

    /// <summary>
    /// Gets what the slot is configured with (<c>gEeprom.VfoInfo</c>): the memory channel in MR mode, the VFO record of
    /// <see cref="Band"/> in VFO mode, with the power and reverse changes made by the keys.
    /// </summary>
    public QuanshengChannel Current { get; internal set; }

    /// <summary>Gets the RX frequency of the slot in 10 Hz units.</summary>
    public uint RxFrequency10Hz => Current.RxFrequency10Hz;

    internal bool[] VfoCompander { get; }

    /// <summary>Get the stored VFO frequency of a band (as the keys left it).</summary>
    /// <param name="band">Band index 0..6.</param>
    /// <returns>The frequency in 10 Hz units.</returns>
    public uint VfoFrequency10Hz(int band) => _vfo[band].RxFrequency10Hz;

    internal QuanshengChannel VfoRecord(int band) => _vfo[band];

    internal void SetVfoRecord(int band, QuanshengChannel record) => _vfo[band] = record;
}

/// <summary>
/// The interactive main screen of the simulated radio (<see cref="QuanshengSimulatorOptions.InteractiveMainScreen"/>): the
/// two VFO slots initialised from the EEPROM image, the key behaviour of the QuanshengDock firmware 0.32.21q main, menu,
/// scanner and FM screens, and the drawing of those screens at the firmware positions. Synchronous and not thread-safe;
/// <see cref="QuanshengFirmwareModel"/> owns it.
/// </summary>
/// <remarks>
/// Modelled: digit entry (VFO frequency, MR channel number), UP/DOWN, the F functions 0, 1, 2, 3, 4, 6, 8, 9 and *, the
/// long press of * (channel or frequency scan), EXIT, MENU (a menu screen with its cursor), the long press of F (keypad
/// lock) and the lock hint. Not modelled: DTMF entry (short *), the menu items themselves, side keys, VOX (F + 7), the
/// scan-list toggle (F + 5), dual watch, the input time-outs and the scan moving between channels.
/// </remarks>
public sealed class QuanshengSimulatedMainScreen
{
    /// <summary>A key held at least this long is a long press (<c>key_repeat_delay_10ms</c>, <c>misc.c:41</c>).</summary>
    public static readonly TimeSpan LongPress = TimeSpan.FromMilliseconds(400);

    /// <summary>Interval of the UP/DOWN repeats while held (<c>key_repeat_10ms</c>, <c>misc.c:42</c>).</summary>
    public static readonly TimeSpan RepeatInterval = TimeSpan.FromMilliseconds(80);

    // The visible menu items of this build (ui/menu.c:42-130 with ENABLE_FMRADIO, DTMF_CALLING, AUDIO_BAR, AM_FIX, VOX and
    // DOCK on, NOAA, VOICE and ALARM off); the hidden items after "Sql" are not listed.
    private static readonly string[] MenuNames =
    [
        "Step", "TxPwr", "RxDCS", "RxCTCS", "TxDCS", "TxCTCS", "TxODir", "TxOffs", "W/N", "Scramb", "BusyCL", "Compnd",
        "Demodu", "ScAdd1", "ScAdd2", "ChSave", "ChDele", "ChName", "SList", "SList1", "SList2", "ScnRev", "F1Shrt",
        "F1Long", "F2Shrt", "F2Long", "M Long", "KeyLck", "TxTOut", "BatSav", "Mic", "MicBar", "ChDisp", "POnMsg",
        "BatTxt", "BackLt", "BLMin", "BLMax", "BltTRX", "Beep", "Roger", "STE", "RP STE", "1 Call", "ANI ID", "UPCode",
        "DWCode", "PTT ID", "D ST", "D Resp", "D Hold", "D Prel", "D Decd", "D List", "D Live", "AM Fix", "VOX", "BatVol",
        "RxMode", "Remote", "Sql",
    ];

    private const byte UiMagic = 0xB5;
    private const int Band350 = 4; // BAND5_350MHz
    private const int Band470 = 6; // BAND7_470MHz
    private const uint OneGHz10Hz = 100_000_000; // _1GHz_in_KHz
    private const int VfoInputDigits = 6;
    private const int ChannelInputDigits = 3;

    private readonly TimeProvider _time;
    private readonly IReadOnlyList<QuanshengChannel> _channels;
    private readonly QuanshengSimulatedSlot[] _slots;
    private readonly StringBuilder _input = new();
    private readonly Settings _settings;
    private DateTimeOffset _lockHintUntil = DateTimeOffset.MinValue;
    private int _lastMenuCursor;

    /// <summary>Initialise the screen from an EEPROM image.</summary>
    /// <param name="eeprom">The 8 KiB image.</param>
    /// <param name="time">The clock for the lock hint.</param>
    /// <remarks>
    /// Slot A shows memory channel 1, or the first valid channel after it (<c>RADIO_FindNextChannel</c>), and falls back
    /// to its VFO when no channel exists; slot B shows its VFO, 433.500 MHz when the stored 70 cm record is erased. The
    /// main (transmit) slot is B, so a PTT press on the start screen transmits on a VFO without a memory read. The VFO
    /// bands come from <c>0x0E80</c> (<c>settings.c:74-80</c>).
    /// </remarks>
    internal QuanshengSimulatedMainScreen(byte[] eeprom, TimeProvider time)
    {
        _time = time;
        _channels = QuanshengChannelCodec.DecodeAll(eeprom);
        _settings = Settings.Read(eeprom);
        ScanList = eeprom[0x0F18] < 3 ? eeprom[0x0F18] : 0; // settings.c:220-221
        _slots = new QuanshengSimulatedSlot[2];
        for (int vfo = 0; vfo < 2; vfo++)
        {
            var records = new QuanshengChannel[QuanshengBands.Count];
            var compander = new bool[QuanshengBands.Count];
            for (int band = 0; band < QuanshengBands.Count; band++)
            {
                records[band] = QuanshengChannelCodec.DecodeVfo(eeprom, band, vfo);
                byte attr = eeprom[QuanshengEepromMap.ChannelAttributesStart + QuanshengEepromMap.ChannelCount + band];
                compander[band] = attr != 0xFF && ((attr >> 4) & 0x03) != 0; // settings.c:258-266
            }

            // settings.c:77-80: MrChannel at 0x0E81/0x0E84, FreqChannel at 0x0E82/0x0E85 (default band 6, 400 MHz).
            byte mr = eeprom[0x0E81 + (vfo * 3)];
            byte freq = eeprom[0x0E82 + (vfo * 3)];
            int vfoBand = freq is >= 200 and <= 206 ? freq - 200 : 5;
            if (vfoBand == Band350 && !_settings.Enable350)
            {
                vfoBand = Band350 + 1; // radio.c:125-130
            }

            _slots[vfo] = new QuanshengSimulatedSlot(records, compander)
            {
                MrChannel = mr < QuanshengEepromMap.ChannelCount ? mr : 0,
                Band = vfoBand,
            };
        }

        // Slot B: the 70 cm VFO, 433.500 MHz unless a frequency is stored there.
        const int band70cm = 5;
        var b = _slots[1];
        if (BinaryPrimitives.ReadUInt32LittleEndian(eeprom.AsSpan(QuanshengChannelCodec.VfoDataOffset(band70cm, 1))) == 0xFFFFFFFF)
        {
            b.SetVfoRecord(band70cm, b.VfoRecord(band70cm) with { RxFrequency10Hz = QuanshengEepromFixture.Call70cmFrequency10Hz });
        }

        b.Band = band70cm;
        SelectVfo(b);

        var a = _slots[0];
        int first = FindNextChannel(0, 1);
        if (first >= 0)
        {
            a.MrChannel = first;
            SelectChannel(a, first);
        }
        else
        {
            SelectVfo(a);
        }

        TxVfo = 1;
    }

    /// <summary>Gets the two slots: index 0 = A (firmware line 0), 1 = B (line 4).</summary>
    public IReadOnlyList<QuanshengSimulatedSlot> Slots => _slots;

    /// <summary>Gets the main (transmit) slot, 0 = A or 1 = B (<c>gEeprom.TX_VFO</c>).</summary>
    public int TxVfo { get; private set; }

    /// <summary>Gets a value indicating whether the F key is pending (<c>gWasFKeyPressed</c>, status-bar F flag).</summary>
    public bool FPending { get; private set; }

    /// <summary>Gets the digits typed so far (<c>gInputBox</c>), empty when nothing is being entered.</summary>
    public string Input => _input.ToString();

    /// <summary>Gets the running channel or frequency scan.</summary>
    public QuanshengSimulatedScan Scan { get; private set; }

    /// <summary>Gets the scanner screen, or <see cref="QuanshengSimulatedScanner.None"/>.</summary>
    public QuanshengSimulatedScanner Scanner { get; private set; }

    /// <summary>Gets the scan list a channel scan uses: 0 = LIST1, 1 = LIST2, 2 = ALL (<c>SCAN_LIST_DEFAULT</c>, 0x0F18).</summary>
    public int ScanList { get; private set; }

    /// <summary>Gets a value indicating whether the FM broadcast radio is on (<c>gFmRadioMode</c>).</summary>
    public bool FmRadio { get; private set; }

    /// <summary>Gets a value indicating whether the keypad is locked (<c>gEeprom.KEY_LOCK</c>).</summary>
    public bool KeyLock { get; private set; }

    /// <summary>Gets the 0-based menu cursor while the menu screen is shown, or <see langword="null"/>.</summary>
    public int? MenuCursor { get; private set; }

    /// <summary>Gets the number of visible menu items (<c>gMenuListCount</c> of this build).</summary>
    public static int MenuItemCount => MenuNames.Length;

    /// <summary>Gets a value indicating whether a channel or frequency scan or a scanner screen runs.</summary>
    public bool IsScanning => Scan != QuanshengSimulatedScan.None || Scanner != QuanshengSimulatedScanner.None;

    private QuanshengSimulatedSlot Main => _slots[TxVfo];

    /// <summary>The status-bar scan character (<c>ui/status.c:101-131</c>): FM radio hides it.</summary>
    internal byte ScanCharacter =>
        FmRadio ? (byte)0
        : Scanner != QuanshengSimulatedScanner.None || Scan == QuanshengSimulatedScan.Frequency ? (byte)'S'
        : Scan == QuanshengSimulatedScan.Channels ? (byte)(ScanList switch { 0 => '1', 1 => '2', _ => '*' })
        : (byte)0;

    /// <summary>The status-bar flag bits that are not TX/RX: FM (v1 bit 5), key lock (v2 bit 3), F (v2 bit 4).</summary>
    internal (byte V1, byte V2) StatusFlags =>
        ((byte)(FmRadio ? 0x20 : 0), (byte)((KeyLock ? 0x08 : 0) | (FPending ? 0x10 : 0)));

    /// <summary>The main slot as the model's PTT logic sees it (<c>RADIO_PrepareTX</c>, <c>radio.c:939-1021</c>).</summary>
    internal QuanshengSimulatedVfo MainAsVfo()
    {
        var slot = Main;
        var c = slot.Current;
        var vfo = new QuanshengSimulatedVfo
        {
            Channel = slot.Mode == QuanshengSimulatedSlotMode.Memory ? slot.MrChannel : null,
            RxFrequency10Hz = c.RxFrequency10Hz,
            OffsetDirection = c.OffsetDirection,
            Offset10Hz = c.Offset10Hz,
            Reverse = c.Reverse,
            Modulation = c.Modulation,
            TxTone = c.TxTone.Type,
            Power = c.Power,
            Narrow = c.Bandwidth == QuanshengBandwidth.Narrow,
            Name = c.Name,
            DisplayMode = _settings.DisplayMode,
            Scanning = IsScanning,
        };

        // RADIO_PrepareTX refuses a TX frequency TX_freq_check does not allow (radio.c:963-969).
        return vfo with { TxLocked = !_settings.TxAllowed(vfo.Shown10Hz(transmitting: true)) };
    }

    /// <summary>A PTT press stopped the scan or the scanner (<c>app/generic.c:149-159</c>).</summary>
    internal void StopScanForPtt()
    {
        Scan = QuanshengSimulatedScan.None;
        Scanner = QuanshengSimulatedScanner.None;
        _input.Clear();
    }

    /// <summary>A PTT press clears the input box (<c>app/generic.c:110</c>).</summary>
    internal void ClearInputForPtt() => _input.Clear();

    /// <summary>Handle one key from press to release, like <c>ProcessKey</c> (<c>app/app.c:1549-1830</c>).</summary>
    /// <param name="key">The key (never PTT: the model handles PTT itself).</param>
    /// <param name="held">How long the key was held.</param>
    internal void HandleKey(QuanshengKey key, TimeSpan held)
    {
        bool longPress = held >= LongPress;

        // app/app.c:1653-1694: a locked keypad passes only PTT, the side keys and the long press of F (unlock).
        if (KeyLock)
        {
            if (key == QuanshengKey.F && longPress)
            {
                ToggleKeyLock();
            }
            else if (key is not (QuanshengKey.Side1 or QuanshengKey.Side2))
            {
                _lockHintUntil = _time.GetUtcNow() + TimeSpan.FromSeconds(2); // gKeypadLocked = 4 (500 ms units)
            }

            return;
        }

        // app/app.c:1696-1704: digits and F are refused while a channel/frequency scan runs.
        if (Scan != QuanshengSimulatedScan.None && (key <= QuanshengKey.Key9 || key == QuanshengKey.F))
        {
            return;
        }

        // app/app.c:1730-1734: EXIT and the side keys cancel a pending F.
        if (FPending && key is QuanshengKey.Exit or QuanshengKey.Side1 or QuanshengKey.Side2)
        {
            FPending = false;
        }

        if (Scanner != QuanshengSimulatedScanner.None)
        {
            ScannerKey(key);
        }
        else if (MenuCursor is not null)
        {
            MenuKey(key, longPress, held);
        }
        else if (FmRadio)
        {
            FmKey(key, longPress);
        }
        else
        {
            MainKey(key, longPress, held);
        }
    }

    /// <summary>Append the current screen (ClearLines 1..7 and the screen elements, no status bar).</summary>
    /// <param name="output">The output.</param>
    /// <param name="transmitting">Whether the radio transmits on the main slot.</param>
    /// <param name="mainState">The VFO state text of the main slot (for example <c>TX DISABLE</c>), or <see langword="null"/>.</param>
    internal void AppendScreen(List<byte> output, bool transmitting, string? mainState)
    {
        Element(output, QuanshengUiElementType.ClearLines, 1, 7, 0, string.Empty);
        if (KeyLock && _time.GetUtcNow() < _lockHintUntil)
        {
            // ui/main.c:337-343: UI_PrintString(.., 0, LCD_WIDTH, line, 8) centres the text in 128 px.
            Element(output, QuanshengUiElementType.BigText, Centre("Long press #", 8, 128), 1, 8, "Long press #");
            Element(output, QuanshengUiElementType.BigText, Centre("to unlock", 8, 128), 3, 8, "to unlock");
        }
        else if (Scanner != QuanshengSimulatedScanner.None)
        {
            AppendScanner(output);
        }
        else if (MenuCursor is { } cursor)
        {
            AppendMenu(output, cursor);
        }
        else if (FmRadio)
        {
            AppendFm(output);
        }
        else
        {
            for (int vfo = 0; vfo < 2; vfo++)
            {
                AppendSlot(output, vfo, transmitting && vfo == TxVfo, vfo == TxVfo ? mainState : null);
            }

            Element(output, QuanshengUiElementType.SMeter, 5, 0, 0, string.Empty);
        }
    }

    private void MainKey(QuanshengKey key, bool longPress, TimeSpan held)
    {
        switch (key)
        {
            case <= QuanshengKey.Key9:
                DigitKey(key, longPress);
                break;
            case QuanshengKey.Menu:
                // app/main.c:529-584: the long press runs the M-long action (none here); the release opens the menu,
                // clears the input or stops a scan.
                if (longPress)
                {
                    _input.Clear();
                }
                else if (_input.Length > 0)
                {
                    _input.Clear();
                }
                else if (Scan != QuanshengSimulatedScan.None)
                {
                    Scan = QuanshengSimulatedScan.None;
                }
                else
                {
                    MenuCursor = _lastMenuCursor;
                }

                break;
            case QuanshengKey.Up or QuanshengKey.Down:
                UpDown(key == QuanshengKey.Up ? 1 : -1, held);
                break;
            case QuanshengKey.Exit:
                // app/main.c:460-527 and app/app.c:1611-1630: a short press removes the last digit or stops a scan; the
                // long press also cancels the whole input.
                if (Scan != QuanshengSimulatedScan.None)
                {
                    Scan = QuanshengSimulatedScan.None;
                }
                else if (_input.Length > 0)
                {
                    _input.Length--;
                }

                if (longPress)
                {
                    _input.Clear();
                }

                break;
            case QuanshengKey.Star:
                StarKey(longPress);
                break;
            case QuanshengKey.F:
                FKey(longPress, fmScreen: false);
                break;
        }
    }

    private void DigitKey(QuanshengKey key, bool longPress)
    {
        // app/main.c:280-458: a long press runs the F function directly; with F pending the release runs it.
        if (longPress)
        {
            _input.Clear();
            FPending = false;
            FFunction(key);
            return;
        }

        if (FPending)
        {
            FPending = false;
            FFunction(key);
            return;
        }

        var slot = Main;
        _input.Append((char)('0' + (int)key));
        if (slot.Mode == QuanshengSimulatedSlotMode.Memory)
        {
            // app/main.c:322-354: three digits pick a channel; an empty or invalid one changes nothing.
            if (_input.Length < ChannelInputDigits)
            {
                return;
            }

            int channel = int.Parse(Input, CultureInfo.InvariantCulture) - 1;
            _input.Clear();
            if (IsValidChannel(channel))
            {
                slot.MrChannel = channel;
                SelectChannel(slot, channel);
            }

            return;
        }

        // app/main.c:359-416: six kHz digits (seven at 1 GHz or more), applied on the last one.
        bool giga = slot.Current.RxFrequency10Hz >= OneGHz10Hz;
        if (_input.Length < VfoInputDigits + (giga ? 1 : 0))
        {
            return;
        }

        uint frequency = QuanshengFrequencyEntry.ClampEntered(uint.Parse(Input, CultureInfo.InvariantCulture) * 100);
        _input.Clear();
        int band = QuanshengFrequencyEntry.BandOf(frequency);
        if (band != slot.Band)
        {
            // app/main.c:393-402: the band changes and its VFO record is loaded first (RADIO_ConfigureChannel RELOAD).
            slot.Band = band;
            SelectVfo(slot);
        }

        int step = Step10Hz(slot.Current);
        frequency = QuanshengFrequencyEntry.ClampRounded(QuanshengFrequencyEntry.RoundToStep(frequency, step), step);
        StoreVfo(slot, slot.Current with { RxFrequency10Hz = frequency });
    }

    private void FFunction(QuanshengKey key)
    {
        // app/main.c:74-278 processFKeyFunction.
        var slot = Main;
        switch (key)
        {
            case QuanshengKey.Key0:
                ToggleFm();
                break;
            case QuanshengKey.Key1:
                if (slot.Mode == QuanshengSimulatedSlotMode.Memory)
                {
                    // ENABLE_COPY_CHAN_TO_VFO (app/main.c:108-142): the channel is copied to the VFO of its band, not saved.
                    if (_settings.VfoOpen && Scan == QuanshengSimulatedScan.None)
                    {
                        slot.Band = slot.Current.Band;
                        slot.Mode = QuanshengSimulatedSlotMode.Vfo;
                        StoreVfo(slot, slot.Current with { Name = string.Empty, ScanList1 = false, ScanList2 = false, Compander = QuanshengCompander.Off });
                    }

                    break;
                }

                if (slot.Band == Band470 && slot.Current.RxFrequency10Hz < OneGHz10Hz)
                {
                    // app/main.c:146-151 (ENABLE_WIDE_RX): the top band first jumps to 1 GHz.
                    StoreVfo(slot, slot.Current with { RxFrequency10Hz = OneGHz10Hz });
                    break;
                }

                // app/main.c:153-167: next band, the 350 MHz band skipped unless 350EN, wrap after band 7.
                int band = slot.Band + 1;
                if (band == Band350 && !_settings.Enable350)
                {
                    band++;
                }
                else if (band >= QuanshengBands.Count)
                {
                    band = 0;
                }

                slot.Band = band;
                SelectVfo(slot);
                break;
            case QuanshengKey.Key2:
                TxVfo ^= 1; // COMMON_SwitchVFOs (app/common.c)
                break;
            case QuanshengKey.Key3:
                SwitchVfoMode(slot);
                break;
            case QuanshengKey.Key4:
                Scanner = QuanshengSimulatedScanner.FrequencyCounter; // app/main.c:191-202
                break;
            case QuanshengKey.Key6:
                // ACTION_Power (app/action.c:107-120): L -> M -> H -> L.
                var power = slot.Current.Power >= QuanshengPower.High ? QuanshengPower.Low : slot.Current.Power + 1;
                Change(slot, slot.Current with { Power = power });
                break;
            case QuanshengKey.Key8:
                Change(slot, slot.Current with { Reverse = !slot.Current.Reverse }); // app/main.c:246-249
                break;
            case QuanshengKey.Key9:
                // app/main.c:251-268: the one-key call channel, when valid.
                if (IsValidChannel(_settings.CallChannel))
                {
                    slot.MrChannel = _settings.CallChannel;
                    SelectChannel(slot, _settings.CallChannel);
                }

                break;
        }
    }

    private void StarKey(bool longPress)
    {
        // app/main.c:586-659.
        if (_input.Length > 0)
        {
            return;
        }

        if (FPending)
        {
            // F + * (also held): the CTCSS/DCS code scanner (app/main.c:639-655).
            FPending = false;
            Scanner = QuanshengSimulatedScanner.CodeScan;
            return;
        }

        if (longPress)
        {
            ActionScan();
        }

        // A short * starts DTMF entry: not modelled.
    }

    private void ActionScan()
    {
        // ACTION_Scan (app/action.c:162-231).
        if (FmRadio || Scanner != QuanshengSimulatedScanner.None)
        {
            return;
        }

        if (Scan == QuanshengSimulatedScan.Channels)
        {
            // A channel scan keeps scanning and moves to the next scan list.
            ScanList = (ScanList + 1) % 3;
            return;
        }

        if (Scan == QuanshengSimulatedScan.Frequency)
        {
            Scan = QuanshengSimulatedScan.None;
            return;
        }

        Scan = Main.Mode == QuanshengSimulatedSlotMode.Memory ? QuanshengSimulatedScan.Channels : QuanshengSimulatedScan.Frequency;
    }

    private void FKey(bool longPress, bool fmScreen)
    {
        // GENERIC_Key_F (app/generic.c:40-106): the long press toggles the keypad lock, the release toggles F.
        if (_input.Length > 0)
        {
            return;
        }

        if (longPress)
        {
            ToggleKeyLock();
            return;
        }

        if (fmScreen || (MenuCursor is null && Scanner == QuanshengSimulatedScanner.None))
        {
            FPending = !FPending;
        }
    }

    private void ToggleKeyLock()
    {
        // COMMON_KeypadLockToggle (app/common.c): not in the menu.
        if (MenuCursor is null)
        {
            KeyLock = !KeyLock;
            _lockHintUntil = DateTimeOffset.MinValue;
        }
    }

    private void ToggleFm()
    {
        // ACTION_FM (app/action.c:319-345); the model calls it only while not transmitting.
        FmRadio = !FmRadio;
        _input.Clear();
    }

    private void ScannerKey(QuanshengKey key)
    {
        // SCANNER_Key_EXIT (app/scanner.c:80-109): EXIT stops the scanner and returns to the main screen (the press
        // event of a long press acts the same); the other keys change nothing that is modelled.
        if (key == QuanshengKey.Exit)
        {
            Scanner = QuanshengSimulatedScanner.None;
        }
    }

    private void MenuKey(QuanshengKey key, bool longPress, TimeSpan held)
    {
        // app/menu.c: UP/DOWN move the cursor with wrap-around (MENU_Key_UP_DOWN, menu.c:1636), EXIT leaves the menu.
        switch (key)
        {
            case QuanshengKey.Up or QuanshengKey.Down:
                int direction = key == QuanshengKey.Up ? 1 : -1;
                for (int i = 0; i < Repeats(held); i++)
                {
                    MenuCursor = (((MenuCursor ?? 0) - direction) % MenuNames.Length + MenuNames.Length) % MenuNames.Length;
                }

                _lastMenuCursor = MenuCursor ?? 0;
                break;
            case QuanshengKey.Exit:
                _lastMenuCursor = MenuCursor ?? 0;
                MenuCursor = null;
                break;
            case QuanshengKey.F:
                FKey(longPress, fmScreen: false);
                break;
        }
    }

    private void FmKey(QuanshengKey key, bool longPress)
    {
        // FM_ProcessKeys (app/fm.c:540-584): F toggles F, F + 0 and EXIT turn the FM radio off (fm.c:344-345, 371-386).
        switch (key)
        {
            case QuanshengKey.F:
                FKey(longPress, fmScreen: true);
                break;
            case QuanshengKey.Key0 when FPending || longPress:
                FPending = false;
                ToggleFm();
                break;
            case QuanshengKey.Exit:
                ToggleFm();
                break;
            default:
                if (key <= QuanshengKey.Key9)
                {
                    FPending = false;
                }

                break;
        }
    }

    private void UpDown(int direction, TimeSpan held)
    {
        // app/main.c:661-759: nothing while digits are typed; a running scan only jumps on.
        if (_input.Length > 0 || Scan != QuanshengSimulatedScan.None)
        {
            return;
        }

        var slot = Main;
        for (int i = 0; i < Repeats(held); i++)
        {
            if (slot.Mode == QuanshengSimulatedSlotMode.Vfo)
            {
                int step = Step10Hz(slot.Current);
                uint frequency = QuanshengFrequencyEntry.Step(slot.Current.RxFrequency10Hz, direction, step, slot.Band);
                if (!QuanshengFrequencyEntry.IsValidRx(frequency))
                {
                    return;
                }

                StoreVfo(slot, slot.Current with { RxFrequency10Hz = frequency });
            }
            else
            {
                int next = FindNextChannel(slot.MrChannel + direction, direction);
                if (next < 0 || next == slot.MrChannel)
                {
                    return;
                }

                slot.MrChannel = next;
                SelectChannel(slot, next);
            }
        }
    }

    private void SwitchVfoMode(QuanshengSimulatedSlot slot)
    {
        // COMMON_SwitchVFOMode (app/common.c): only with VFO_OPEN; MR needs a valid channel.
        if (!_settings.VfoOpen)
        {
            return;
        }

        if (slot.Mode == QuanshengSimulatedSlotMode.Memory)
        {
            SelectVfo(slot);
            return;
        }

        int channel = FindNextChannel(slot.MrChannel, 1);
        if (channel >= 0)
        {
            slot.MrChannel = channel;
            SelectChannel(slot, channel);
        }
    }

    private static int Repeats(TimeSpan held) =>
        held < LongPress ? 1 : 2 + (int)((held - LongPress).Ticks / RepeatInterval.Ticks);

    private void SelectChannel(QuanshengSimulatedSlot slot, int channel)
    {
        slot.Mode = QuanshengSimulatedSlotMode.Memory;
        slot.Current = _channels[channel];
    }

    private static void SelectVfo(QuanshengSimulatedSlot slot)
    {
        slot.Mode = QuanshengSimulatedSlotMode.Vfo;
        slot.Current = slot.VfoRecord(slot.Band);
    }

    private static void StoreVfo(QuanshengSimulatedSlot slot, QuanshengChannel record)
    {
        slot.Mode = QuanshengSimulatedSlotMode.Vfo;
        slot.SetVfoRecord(slot.Band, record);
        slot.Current = record;
    }

    private static void Change(QuanshengSimulatedSlot slot, QuanshengChannel record)
    {
        // gRequestSaveChannel = 1: a VFO saves its record, a memory channel keeps the change in RAM only (settings.c:607).
        if (slot.Mode == QuanshengSimulatedSlotMode.Vfo)
        {
            StoreVfo(slot, record);
        }
        else
        {
            slot.Current = record;
        }
    }

    private static int Step10Hz(QuanshengChannel record) => QuanshengChannelOptions.Steps10Hz[record.StepIndex];

    private bool IsValidChannel(int channel) =>
        channel is >= 0 and < QuanshengEepromMap.ChannelCount && !_channels[channel].IsEmpty; // radio.c RADIO_CheckValidChannel

    /// <summary>RADIO_FindNextChannel without the scan-list check: the first valid channel from <paramref name="start"/>.</summary>
    private int FindNextChannel(int start, int direction)
    {
        int channel = start;
        for (int i = 0; i < QuanshengEepromMap.ChannelCount; i++, channel += direction)
        {
            if (channel < 0)
            {
                channel = QuanshengEepromMap.ChannelCount - 1;
            }
            else if (channel >= QuanshengEepromMap.ChannelCount)
            {
                channel = 0;
            }

            if (IsValidChannel(channel))
            {
                return channel;
            }
        }

        return -1;
    }

    private void AppendSlot(List<byte> output, int vfo, bool transmitting, string? state)
    {
        // UI_DisplayMain (ui/main.c:347-728); line = firmware text line, line + 128 x = the next line.
        int line = vfo == 0 ? 0 : 4;
        var slot = _slots[vfo];
        var c = slot.Current;
        bool main = vfo == TxVfo;
        bool inputting = main && _input.Length > 0;
        Element(output, QuanshengUiElementType.VfoMarker, line + 1, main ? 1 : 0, 0, string.Empty);
        if (transmitting)
        {
            Element(output, QuanshengUiElementType.SmallBoldText, 14, line, 6, "TX");
        }

        string ascii = Input.PadRight(8, '-');
        bool memory = slot.Mode == QuanshengSimulatedSlotMode.Memory;
        string label = memory
            ? (inputting ? "M" + ascii[..3] : Invariant($"M{slot.MrChannel + 1}"))
            : Invariant($"F{slot.Band + 1}{(c.RxFrequency10Hz < OneGHz10Hz ? string.Empty : "+")}");
        Element(output, QuanshengUiElementType.SmallText, 2, line + 1, 6, label);

        uint rx = c.RxFrequency10Hz;
        uint txConfig = c.TxFrequency10Hz;
        uint shown = transmitting ? (c.Reverse ? rx : txConfig) : (c.Reverse ? txConfig : rx);
        if (state is not null)
        {
            Element(output, QuanshengUiElementType.BigText, 31, line, 8, state);
        }
        else if (inputting && !memory)
        {
            // ui/main.c:509-530: the typed digits, then nothing else on this slot.
            bool giga = rx >= OneGHz10Hz;
            string typed = Invariant($"{ascii[..(3 + (giga ? 1 : 0))]}.{ascii.Substring(3 + (giga ? 1 : 0), 3)}");
            if (giga)
            {
                Element(output, QuanshengUiElementType.BigText, 32, line, 8, typed);
            }
            else
            {
                Element(output, QuanshengUiElementType.SmallText, 113, line + 1, 6, string.Empty);
                Element(output, QuanshengUiElementType.Frequency, 32, line, 0, typed);
            }

            return;
        }
        else if (memory)
        {
            // ui/main.c:539-612: scan-list and compander marks, then the channel display mode.
            if (c.ScanList1)
            {
                Element(output, QuanshengUiElementType.SmallText, 113, line, 4, "I");
            }

            if (c.ScanList2)
            {
                Element(output, QuanshengUiElementType.SmallText, 117, line, 4, "II");
            }

            if (c.Compander != QuanshengCompander.Off)
            {
                Element(output, QuanshengUiElementType.SmallText, 123, line, 4, "C");
            }

            string channelNumber = Invariant($"CH-{slot.MrChannel + 1:D3}");
            switch (_settings.DisplayMode)
            {
                case QuanshengChannelDisplayMode.Frequency:
                    AppendFrequency(output, line, shown);
                    break;
                case QuanshengChannelDisplayMode.ChannelNumber:
                    Element(output, QuanshengUiElementType.BigText, 32, line, 8, channelNumber);
                    break;
                case QuanshengChannelDisplayMode.Name:
                    Element(output, QuanshengUiElementType.BigText, 32, line, 8, c.Name.Length > 0 ? c.Name : channelNumber);
                    break;
                default:
                    Element(output, QuanshengUiElementType.SmallBoldText, 36, line, 6, c.Name.Length > 0 ? c.Name : channelNumber);
                    Element(output, QuanshengUiElementType.SmallText, 36, line + 1, 6, Invariant($"{shown / 100_000:D3}.{shown % 100_000:D5}"));
                    break;
            }
        }
        else
        {
            AppendFrequency(output, line, shown);
            if (slot.VfoCompander[slot.Band])
            {
                Element(output, QuanshengUiElementType.SmallText, 123, line, 4, "C");
            }
        }

        // ui/main.c:680-727: modulation, power, offset sign, reverse, narrow, DTMF, scrambler on the next line.
        var tone = transmitting ? (c.Reverse ? c.RxTone : c.TxTone) : (c.Reverse ? c.TxTone : c.RxTone);
        string modulation = c.Modulation switch
        {
            QuanshengModulation.Fm => tone.Type switch
            {
                QuanshengToneType.Ctcss => "CT",
                QuanshengToneType.Dcs => "DCS",
                QuanshengToneType.DcsInverted => "DCR",
                _ => string.Empty,
            },
            QuanshengModulation.Am => "AM",
            QuanshengModulation.Usb => "USB",
            QuanshengModulation.Byp => "BYP",
            _ => "RAW",
        };
        Element(output, QuanshengUiElementType.SmallText, 128 + 24, line + 1, 6, modulation);
        if (state is null)
        {
            Element(output, QuanshengUiElementType.SmallText, 128 + 46, line + 1, 6, c.Power switch
            {
                QuanshengPower.Mid => "M",
                QuanshengPower.High => "H",
                _ => "L",
            });
        }

        if (rx != txConfig)
        {
            Element(output, QuanshengUiElementType.SmallText, 128 + 54, line + 1, 6, c.OffsetDirection == QuanshengOffsetDirection.Minus ? "-" : "+");
        }

        if (c.Reverse)
        {
            Element(output, QuanshengUiElementType.SmallText, 128 + 62, line + 1, 6, "R");
        }

        if (c.Bandwidth == QuanshengBandwidth.Narrow)
        {
            Element(output, QuanshengUiElementType.SmallText, 128 + 70, line + 1, 6, "N");
        }

        if (c.DtmfDecode || _settings.Killed)
        {
            Element(output, QuanshengUiElementType.SmallText, 128 + 78, line + 1, 6, "DTMF");
        }

        if (c.Scrambler > 0 && _settings.ScrambleEnable)
        {
            Element(output, QuanshengUiElementType.SmallText, 128 + 106, line + 1, 6, "SCR");
        }
    }

    private static void AppendFrequency(List<byte> output, int line, uint frequency)
    {
        // ENABLE_BIG_FREQ (ui/main.c:568-583, 616-631): below 1 GHz the big digits and the 10 Hz digits at x 113.
        string text = Invariant($"{frequency / 100_000,3}.{frequency % 100_000:D5}");
        if (frequency < OneGHz10Hz)
        {
            Element(output, QuanshengUiElementType.SmallText, 113, line + 1, 6, text[7..]);
            Element(output, QuanshengUiElementType.Frequency, 32, line, 0, text[..7]);
        }
        else
        {
            Element(output, QuanshengUiElementType.BigText, 32, line, 8, text);
        }
    }

    private void AppendScanner(List<byte> output)
    {
        // UI_DisplayScanner (ui/scanner.c:30-86) while scanning, nothing found yet.
        uint frequency = Main.Current.Reverse ? Main.Current.TxFrequency10Hz : Main.Current.RxFrequency10Hz;
        string freq = Scanner == QuanshengSimulatedScanner.CodeScan
            ? Invariant($"FREQ:{frequency / 100_000}.{frequency % 100_000:D5}")
            : "FREQ:**.*****";
        Element(output, QuanshengUiElementType.BigText, 2, 1, 8, freq);
        Element(output, QuanshengUiElementType.BigText, 2, 3, 8, "CTC:******");
        Element(output, QuanshengUiElementType.BigText, 2, 5, 8, "SCAN.");
    }

    private static void AppendMenu(List<byte> output, int cursor)
    {
        // ENABLE_CUSTOM_MENU_LAYOUT, not in a sub-menu (ui/menu.c:440-473): the previous item small on line 1, the
        // current one big on line 2, the next one small on line 4, the cursor "%2u.%u" at x 2 on line 6.
        int count = MenuNames.Length;
        Element(output, QuanshengUiElementType.SmallText, 0, 1, 6, MenuNames[(cursor - 1 + count) % count]);
        Element(output, QuanshengUiElementType.BigText, 0, 2, 8, MenuNames[cursor]);
        Element(output, QuanshengUiElementType.SmallText, 0, 4, 6, MenuNames[(cursor + 1) % count]);
        Element(output, QuanshengUiElementType.SmallText, 2, 6, 6, Invariant($"{cursor + 1,2}.{count}"));
    }

    private void AppendFm(List<byte> output)
    {
        // UI_DisplayFM (ui/fmradio.c:34-90): "FM", the mode, the frequency in 100 kHz units.
        Element(output, QuanshengUiElementType.BigText, Centre("FM", 12, 127), 0, 12, "FM");
        Element(output, QuanshengUiElementType.BigText, Centre("VFO", 10, 127), 2, 10, "VFO");
        int f = _settings.FmFrequency100kHz;
        Element(output, QuanshengUiElementType.Frequency, 32, 4, 1, Invariant($"{f / 10,3}.{f % 10}"));
    }

    /// <summary>UI_PrintString centring (<c>ui/helper.c:88-89</c>): Start += ((End - Start) - Length * Width + 1) / 2.</summary>
    private static int Centre(string text, int width, int end) => (end - (text.Length * width) + 1) / 2;

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static void Element(List<byte> output, QuanshengUiElementType type, int v1, int v2, int v3, string text)
    {
        byte[] data = Encoding.ASCII.GetBytes(text);
        output.AddRange([UiMagic, (byte)type, (byte)v1, (byte)v2, (byte)v3, (byte)data.Length]);
        output.AddRange(data);
    }

    /// <summary>The settings the screen depends on, read like <c>SETTINGS_InitEEPROM</c> (<c>settings.c:41-256</c>).</summary>
    private sealed record Settings(
        QuanshengChannelDisplayMode DisplayMode,
        bool VfoOpen,
        int CallChannel,
        int FLock,
        bool Tx350,
        bool Killed,
        bool Tx200,
        bool Tx500,
        bool Enable350,
        bool ScrambleEnable,
        int FmFrequency100kHz)
    {
        public static Settings Read(byte[] e)
        {
            int fm = BinaryPrimitives.ReadUInt16LittleEndian(e.AsSpan(0x0E88));
            return new Settings(
                DisplayMode: (QuanshengChannelDisplayMode)(e[0x0E79] < 4 ? e[0x0E79] : 0), // settings.c:65
                VfoOpen: e[0x0E7F] < 2 ? e[0x0E7F] != 0 : true, // settings.c:71
                CallChannel: e[0x0E70] < QuanshengEepromMap.ChannelCount ? e[0x0E70] : 0, // settings.c:45
                FLock: e[0x0F40] < 8 ? e[0x0F40] : 0, // settings.c:232
                Tx350: e[0x0F41] < 2 && e[0x0F41] != 0,
                Killed: e[0x0F42] < 2 && e[0x0F42] != 0,
                Tx200: e[0x0F43] < 2 && e[0x0F43] != 0,
                Tx500: e[0x0F44] < 2 && e[0x0F44] != 0,
                Enable350: e[0x0F45] < 2 ? e[0x0F45] != 0 : true,
                ScrambleEnable: e[0x0F46] < 2 ? e[0x0F46] != 0 : true,
                FmFrequency100kHz: fm is >= 760 and <= 1080 ? fm : 960); // settings.c:97-102
        }

        /// <summary>TX_freq_check (<c>frequencies.c:162-237</c>): <see langword="true"/> when the radio may transmit.</summary>
        public bool TxAllowed(uint f)
        {
            if (f < QuanshengBands.Lowest10Hz || f > QuanshengBands.Highest10Hz
                || (f >= QuanshengBands.GapStart10Hz && f < QuanshengBands.GapEnd10Hz))
            {
                return false;
            }

            bool In(uint lower, uint upper) => f >= lower && f < upper;
            var lo = QuanshengBands.Lower10Hz;
            var hi = QuanshengBands.Upper10Hz;
            return FLock switch
            {
                0 => In(lo[2], hi[2]) || (Tx200 && In(lo[3], hi[3])) || (Tx350 && Enable350 && In(lo[4], hi[4]))
                    || In(lo[5], hi[5]) || (Tx500 && f >= lo[6] && f <= 60_000_000),
                1 => In(14_400_000, 14_800_000) || In(42_000_000, 45_000_000),
                2 => In(14_400_000, 14_600_000) || In(43_000_000, 44_000_000),
                3 => In(14_400_000, 14_800_000) || In(43_000_000, 44_000_000),
                4 => In(lo[2], 17_400_000) || In(40_000_000, 43_000_000),
                5 => In(lo[2], 17_400_000) || In(40_000_000, 43_800_000),
                6 => false,
                _ => Enumerable.Range(0, QuanshengBands.Count).Any(b => In(lo[b], hi[b])),
            };
        }
    }
}
