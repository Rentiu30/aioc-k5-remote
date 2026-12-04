// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using AiocK5Remote.Radios.Quansheng.Eeprom;
using AiocK5Remote.Radios.Quansheng.Protocol;

namespace AiocK5Remote.Radios.Quansheng.Simulator;

/// <summary>
/// Deterministic model of a UV-K5 running QuanshengDock firmware 0.32.21q, as seen over its serial line.
/// <see cref="Receive"/> takes the bytes the PC sends and returns the bytes the radio answers with; the
/// <c>Emit…</c> and <see cref="PumpSweep"/> methods return bytes the radio sends on its own. Synchronous and not
/// thread-safe; <see cref="QuanshengSimulatorHost"/> serialises access.
/// </summary>
/// <remarks>
/// The model follows the firmware command handlers: a running sweep consumes the next valid frame (0x0809 adjusts
/// or ends it, anything else ends it unexecuted); XVFO mode handles 0x0871..0x0876 itself and passes everything
/// else to the normal handler; reset (0x05DD) and jet scan (0x0888) are only recorded, never executed. EEPROM
/// writes (0x051D) are executed like <c>CMD_051D</c> (<c>app/uart.c:377-420</c>): session timestamp check,
/// <c>Size / 8</c> blocks, an always-sent 0x051E reply, and skipped writes plus zero reads while a custom AES key
/// locks the interface. Command fields are read at their firmware struct offsets from a zero-filled 256-byte buffer,
/// so short frames read zeros instead of stale bytes.
/// </remarks>
public sealed class QuanshengFirmwareModel
{
    private const ushort ResetCommandId = 0x05DD;
    private const ushort JetScanCommandId = 0x0888;
    private const int CommandBufferLength = 256;
    private const int SignalsPerSweepFrame = 100;
    private const int SweepPayloadLength = 106;
    private const byte UiMagic = 0xB5;
    private const byte TxStatusFlag = 0x01;

    /// <summary>Registers the firmware saves on XVFO entry and sweep start and restores afterwards.</summary>
    private static readonly byte[] BackedUpRegisters =
        [0x10, 0x11, 0x12, 0x13, 0x14, 0x30, 0x37, 0x3D, 0x43, 0x47, 0x48, 0x7E];

    private readonly QuanshengSimulatorOptions _options;
    private readonly PcFrameDecoder _decoder = new();
    private readonly ushort[] _registers = new ushort[0x80];
    private readonly ushort[] _registerBackup = new ushort[BackedUpRegisters.Length];
    private readonly ushort[] _gpio = new ushort[3];
    private readonly byte[] _eeprom;
    private readonly byte[] _sweepReply = new byte[SweepPayloadLength];
    private readonly List<ushort> _forbidden = [];
    private readonly List<(ushort Offset, byte Size)> _eepromWrites = [];
    private Sweep? _sweep;
    private DateTimeOffset _serialConfigUntil = DateTimeOffset.MinValue;

    // Interactive main screen: the key pressed (held) and since when, whether that press was dropped, and when the
    // VFO state text was set (the firmware clears it after 2.5 s, vfo_state_resume_countdown_500ms, misc.c).
    private readonly QuanshengSimulatedMainScreen? _interactive;
    private QuanshengKey? _pressedKey;
    private DateTimeOffset _pressedAt;
    private bool _pressIgnored;
    private DateTimeOffset _vfoStateAt;
    private static readonly TimeSpan VfoStateResume = TimeSpan.FromMilliseconds(2500);

    /// <summary>Create a model.</summary>
    /// <param name="options">Start-up state; <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentException">The options are invalid.</exception>
    public QuanshengFirmwareModel(QuanshengSimulatorOptions? options = null)
    {
        _options = options ?? new QuanshengSimulatorOptions();
        _options.Validate();
        _eeprom = (byte[])_options.EepromImage.Clone();
        HasCustomAesKey = ComputeHasCustomAesKey(_eeprom);
        foreach (var (register, value) in _options.InitialRegisters)
        {
            _registers[register & 0x7F] = value;
        }

        RemoteUiEnabled = _options.RemoteUiAtBoot;
        if (_options.InteractiveMainScreen)
        {
            _interactive = new QuanshengSimulatedMainScreen(_eeprom, _options.Time);
        }
    }

    /// <summary>
    /// Gets the interactive main screen (both slots, scan, scanner, FM, key lock, menu) when
    /// <see cref="QuanshengSimulatorOptions.InteractiveMainScreen"/> is on, otherwise <see langword="null"/>.
    /// </summary>
    public QuanshengSimulatedMainScreen? InteractiveScreen => _interactive;

    /// <summary>Gets the number of key presses dropped by <see cref="QuanshengSimulatorOptions.IgnoreKeys"/>.</summary>
    public int KeysIgnored { get; private set; }

    /// <summary>Gets the session timestamp from the last Hello (0 before the first one).</summary>
    public uint SessionTimestamp { get; private set; }

    /// <summary>Gets a value indicating whether the UI element stream is on.</summary>
    public bool RemoteUiEnabled { get; private set; }

    /// <summary>Gets the held key, or <see langword="null"/> when no key is held (code 19).</summary>
    /// <remarks>The firmware masks the code with 0x1F, so undefined codes 20..31 can appear here.</remarks>
    public QuanshengKey? HeldKey { get; private set; }

    /// <summary>
    /// Gets the last key the radio was made to press: from a key press command, or EXIT when a sweep or XVFO ends
    /// (the firmware simulates EXIT when it restores the radio).
    /// </summary>
    public QuanshengKey? LastSimulatedKey { get; private set; }

    /// <summary>Gets the number of key press frames (0x0801) received and executed.</summary>
    public int KeyPressesReceived { get; private set; }

    /// <summary>Gets a value indicating whether the radio transmits because PTT (key 16) is held outside XVFO.</summary>
    public bool IsTransmitting { get; private set; }

    /// <summary>
    /// Gets the main VFO set by <see cref="ShowMainVfo"/>, or <see langword="null"/> (the default): then PTT keeps the
    /// simple model (any PTT press outside XVFO and the serial-config window transmits).
    /// </summary>
    public QuanshengSimulatedVfo? MainVfo { get; private set; }

    /// <summary>Gets the VFO state text drawn instead of the frequency (for example <c>TX DISABLE</c>), or <see langword="null"/>.</summary>
    public string? VfoState { get; private set; }

    /// <summary>Gets the number of PTT presses the radio refused with <c>TX DISABLE</c> (<see cref="MainVfo"/> only).</summary>
    public int TxRefusals { get; private set; }

    /// <summary>Gets a value indicating whether a spectrum sweep (0x0808) runs.</summary>
    public bool IsSweepActive => _sweep is not null;

    /// <summary>Gets the VFO frequency in 10 Hz units, as set by ending a sweep with density 0.</summary>
    public uint VfoFrequency10Hz { get; private set; }

    /// <summary>Gets a value indicating whether the radio is in XVFO (hardware control) mode.</summary>
    public bool IsXvfo { get; private set; }

    /// <summary>Gets the XVFO demodulation (raw value; the firmware does not range-check it).</summary>
    public XvfoModulation Modulation { get; private set; }

    /// <summary>Gets a value indicating whether the backlight is on (Hello turns it off; 0x0873/0x0874 in XVFO).</summary>
    public bool Backlight { get; private set; }

    /// <summary>Gets a value indicating whether XVFO AM transmit emulation is on.</summary>
    public bool AmTxEmulation { get; private set; }

    /// <summary>Gets the IDs of reset (0x05DD) and jet scan (0x0888) frames received; they are never executed.</summary>
    public IReadOnlyList<ushort> ForbiddenCommandsReceived => _forbidden;

    /// <summary>
    /// Gets a value indicating whether the EEPROM holds a custom AES key: any u32 at 0x0F30-0x0F3F is not
    /// 0xFFFFFFFF (<c>settings.c:269-279</c>). Computed at start-up and by <see cref="ReplaceEeprom"/> (a reboot); like
    /// the firmware, a write to the key area does not re-evaluate it while the interface is locked.
    /// </summary>
    public bool HasCustomAesKey { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the serial interface counts as locked. Always <see langword="true"/>: the
    /// firmware starts with <c>gIsLocked = 0xFF</c> (<c>misc.c:255</c>) and only the 0x052D challenge unlocks it,
    /// which the model does not implement. Reads and writes are refused only when <see cref="HasCustomAesKey"/> is set.
    /// </summary>
    public static bool IsAesLocked => true;

    /// <summary>
    /// Gets a value indicating whether the radio shows its power-on password lock screen. Always
    /// <see langword="false"/>: the firmware is built with <c>ENABLE_PWRON_PASSWORD=0</c>.
    /// </summary>
    public static bool IsInLockScreen => false;

    /// <summary>
    /// Gets every EEPROM write frame (0x051D) received, in order, with its offset and size field; includes frames
    /// ignored for a wrong session timestamp.
    /// </summary>
    public IReadOnlyList<(ushort Offset, byte Size)> EepromWritesReceived => _eepromWrites;

    /// <summary>Gets the number of 8-byte EEPROM blocks whose stored content changed through 0x051D writes.</summary>
    public int EepromBlocksChanged { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the serial-config window is open (only when
    /// <see cref="QuanshengSimulatorOptions.SerialConfigWindow"/> is positive): PTT does not start TX.
    /// </summary>
    public bool IsSerialConfigActive =>
        _options.SerialConfigWindow > TimeSpan.Zero && _options.Time.GetUtcNow() < _serialConfigUntil;

    /// <summary>Gets the number of frames dropped because of a CRC mismatch.</summary>
    public int CrcMismatches => _decoder.CrcMismatches;

    /// <summary>
    /// Gets the number of valid frames that had no effect in the current state: unknown IDs, 0x0809 outside a
    /// sweep, 0x0871..0x0876 outside XVFO and 0x0870 inside XVFO.
    /// </summary>
    public int IgnoredCommands { get; private set; }

    /// <summary>Read a BK4819 register.</summary>
    /// <param name="register">Register address; only the low 7 bits are used.</param>
    /// <returns>The register value.</returns>
    public ushort GetRegister(ushort register) => _registers[register & 0x7F];

    /// <summary>Read a GPIO port.</summary>
    /// <param name="port">Port A, B or C.</param>
    /// <returns>The 16 port bits.</returns>
    public ushort GetGpio(GpioPort port) => _gpio[(int)port];

    /// <summary>Copy the whole simulated EEPROM. Simulator-only hook for tests.</summary>
    /// <returns>A copy of the 8 KiB image.</returns>
    public byte[] CopyEeprom() => (byte[])_eeprom.Clone();

    /// <summary>
    /// Replace the whole EEPROM, modelling another radio being attached or a reboot after reflashing:
    /// <see cref="HasCustomAesKey"/> is re-computed. Simulator-only hook.
    /// </summary>
    /// <param name="image">The new image of <see cref="QuanshengSimulatorOptions.EepromSize"/> bytes; it is copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="image"/> has the wrong size.</exception>
    public void ReplaceEeprom(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length != QuanshengSimulatorOptions.EepromSize)
        {
            throw new ArgumentException($"The image must hold exactly {QuanshengSimulatorOptions.EepromSize} bytes.", nameof(image));
        }

        image.CopyTo(_eeprom, 0);
        HasCustomAesKey = ComputeHasCustomAesKey(_eeprom);
    }

    /// <summary>
    /// Overwrite EEPROM bytes directly, modelling the radio saving its own settings (for example after a menu
    /// change). Simulator-only hook; <see cref="HasCustomAesKey"/> is not re-computed.
    /// </summary>
    /// <param name="offset">First byte.</param>
    /// <param name="bytes">Bytes to store.</param>
    /// <exception cref="ArgumentOutOfRangeException">The span does not fit in the EEPROM.</exception>
    public void SetEepromBytes(int offset, ReadOnlySpan<byte> bytes)
    {
        if (offset < 0 || offset + bytes.Length > QuanshengSimulatorOptions.EepromSize)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "The span does not fit in the EEPROM.");
        }

        bytes.CopyTo(_eeprom.AsSpan(offset));
    }

    /// <summary>Feed bytes sent by the PC and execute every complete frame.</summary>
    /// <param name="fromPc">Bytes received on the radio's serial line.</param>
    /// <returns>Bytes the radio sends back in response (possibly empty).</returns>
    public byte[] Receive(ReadOnlySpan<byte> fromPc)
    {
        var output = new List<byte>();
        foreach (var frame in _decoder.Feed(fromPc))
        {
            var command = new byte[CommandBufferLength];
            frame.Payload.Span.CopyTo(command);
            Dispatch(frame.RawId, command, output);
        }

        return [.. output];
    }

    /// <summary>Run full sweep passes and return the 0x0908 frames they produce.</summary>
    /// <param name="passes">Number of passes.</param>
    /// <returns>The frames, or an empty array when no sweep runs.</returns>
    /// <remarks>
    /// Each pass is split into frames of up to 100 levels (<c>sync</c> 0, 1, …); the payload is always 106 bytes and
    /// <c>length</c> gives the valid count. Levels after <c>length</c> are stale, as in the firmware, which reuses
    /// one reply buffer. Sweep frames are replies, so they are sent even when the UI stream is off.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="passes"/> is negative.</exception>
    public byte[] PumpSweep(int passes = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(passes);
        if (_sweep is null)
        {
            return [];
        }

        var output = new List<byte>();
        for (int pass = 0; pass < passes; pass++)
        {
            byte sync = 0;
            int count = 0;
            uint frequency = _sweep.Start;
            for (uint step = 0; step < _sweep.Steps; step++, frequency += _sweep.Step)
            {
                _sweepReply[6 + count++] = _options.Rssi(frequency);
                if (count >= SignalsPerSweepFrame || step >= _sweep.Steps - 1)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(_sweepReply, (ushort)QuanshengReplyId.SpectrumData);
                    BinaryPrimitives.WriteUInt16LittleEndian(_sweepReply.AsSpan(2), SweepPayloadLength - 4);
                    _sweepReply[4] = (byte)count;
                    _sweepReply[5] = sync++;
                    output.AddRange(QuanshengFrameEncoder.EncodeRadioToPc(_sweepReply));
                    count = 0;
                }
            }
        }

        return [.. output];
    }

    /// <summary>Emit one UI element <c>B5 type v1 v2 v3 len data</c>.</summary>
    /// <param name="type">Element type.</param>
    /// <param name="v1">First value.</param>
    /// <param name="v2">Second value.</param>
    /// <param name="v3">Third value.</param>
    /// <param name="data">Element data; its length is sent as <c>len</c>.</param>
    /// <returns>
    /// The element, or an empty array when the UI stream is off, a sweep runs, or the type cannot occur in the
    /// current mode (only FSK FIFO and DTMF in XVFO, every other type only outside XVFO).
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">The type is undefined or <paramref name="data"/> exceeds 255 bytes.</exception>
    public byte[] EmitUiElement(QuanshengUiElementType type, byte v1, byte v2, byte v3, ReadOnlySpan<byte> data)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Undefined UI element type.");
        }

        if (data.Length > byte.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(data), data.Length, "UI element data is limited to 255 bytes.");
        }

        bool xvfoType = type is QuanshengUiElementType.FskFifo or QuanshengUiElementType.DtmfDigit;
        if (!CanEmitUi(xvfoType))
        {
            return [];
        }

        var output = new List<byte>(6 + data.Length);
        AppendUiElement(output, type, v1, v2, v3, data);
        return [.. output];
    }

    /// <summary>
    /// Emit a status bar the way the firmware draws it: <c>B5 05 00 00 00 00</c>, then <c>B5 06 v1 v2 v3 len</c>
    /// followed by <c>len</c> bytes of <see cref="QuanshengSimulatorOptions.AddressZeroImage"/>, with
    /// <c>len = min(voltage, 999) &gt;&gt; 2</c>.
    /// </summary>
    /// <param name="v1">First flag byte (bit 0 TX, bit 1 RX, …).</param>
    /// <param name="v2">Second flag byte.</param>
    /// <param name="v3">Scan indicator character, 0 for none.</param>
    /// <param name="batteryVoltage10mV">Battery voltage in 10 mV units.</param>
    /// <returns>The elements, or an empty array when the UI stream is off, in XVFO, or while a sweep runs.</returns>
    public byte[] EmitStatusBar(byte v1, byte v2, byte v3, ushort batteryVoltage10mV)
    {
        if (!CanEmitUi(xvfoType: false))
        {
            return [];
        }

        var output = new List<byte>();
        AppendStatusBar(output, v1, v2, v3, batteryVoltage10mV);
        return [.. output];
    }

    /// <summary>
    /// Emit a fixed scripted main screen with VFO A on <c>145.500</c> FM as the main VFO, at the positions of the real
    /// 0.32.21q redraw (<c>ui/main.c:418-631</c>): a status bar (no flags), the main VFO marker on line 1 (type 7), the
    /// VFO label <c>F3</c> (band 3) at x 2 and the 10 Hz digits <c>00</c> at x 113 on line 1 (type 1), the frequency
    /// <c>145.500</c> at x 32 on line 0 (type 3), and an S-meter at S5 (type 8).
    /// </summary>
    /// <returns>The elements, or an empty array when the UI stream is off, in XVFO, or while a sweep runs.</returns>
    public byte[] EmitHomeScreen()
    {
        if (!CanEmitUi(xvfoType: false))
        {
            return [];
        }

        var output = new List<byte>();
        AppendStatusBar(output, 0, 0, 0, _options.BatteryVoltage10mV);
        AppendUiElement(output, QuanshengUiElementType.VfoMarker, 1, 1, 0, []);
        AppendUiElement(output, QuanshengUiElementType.SmallText, 2, 1, 6, Encoding.ASCII.GetBytes("F3"));
        AppendUiElement(output, QuanshengUiElementType.SmallText, 113, 1, 6, Encoding.ASCII.GetBytes("00"));
        AppendUiElement(output, QuanshengUiElementType.Frequency, 32, 0, 0, Encoding.ASCII.GetBytes("145.500"));
        AppendUiElement(output, QuanshengUiElementType.SMeter, 5, 0, 0, []);
        return [.. output];
    }

    /// <summary>
    /// Emit the dual-VFO main screen the way the real 0.32.21q firmware redraws it: ClearLines 1..7, then for VFO A
    /// the VFO marker on line 1, the small 10 Hz digits at x 113 line 1 and the frequency at x 32 line 0; for VFO B
    /// the marker on line 5, the digits at x 113 line 5 and the frequency at x 32 line 4.
    /// </summary>
    /// <param name="vfoA">Frequency text of VFO A (for example <c>145.637</c>).</param>
    /// <param name="smallA">The two small digits of VFO A (for example <c>50</c>); empty to omit them.</param>
    /// <param name="vfoB">Frequency text of VFO B.</param>
    /// <param name="smallB">The two small digits of VFO B; empty to omit them.</param>
    /// <param name="aIsMain">VFO A is the main (transmit) VFO; otherwise VFO B.</param>
    /// <returns>The elements, or an empty array when the UI stream is off, in XVFO, or while a sweep runs.</returns>
    public byte[] EmitVfoScreen(string vfoA, string smallA, string vfoB, string smallB, bool aIsMain)
    {
        ArgumentNullException.ThrowIfNull(vfoA);
        ArgumentNullException.ThrowIfNull(smallA);
        ArgumentNullException.ThrowIfNull(vfoB);
        ArgumentNullException.ThrowIfNull(smallB);
        if (!CanEmitUi(xvfoType: false))
        {
            return [];
        }

        var output = new List<byte>();
        AppendUiElement(output, QuanshengUiElementType.ClearLines, 1, 7, 0, []);
        AppendVfo(output, line: 0, vfoA, smallA, aIsMain);
        AppendVfo(output, line: 4, vfoB, smallB, !aIsMain);
        return [.. output];
    }

    /// <summary>
    /// Show a main VFO (frequency mode or a memory channel in one of the channel display modes) on VFO A, the main
    /// VFO, and clear any VFO state text. From now on PTT follows the firmware: a scan is stopped without TX, a locked
    /// TX frequency or a modulation other than FM is refused with <c>TX DISABLE</c>, otherwise the radio transmits.
    /// </summary>
    /// <param name="vfo">The VFO.</param>
    /// <returns>The redrawn main screen, or an empty array when the UI stream is off, in XVFO, or while a sweep runs.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="vfo"/> is <see langword="null"/>.</exception>
    public byte[] ShowMainVfo(QuanshengSimulatedVfo vfo)
    {
        ArgumentNullException.ThrowIfNull(vfo);
        MainVfo = vfo;
        VfoState = null;
        var output = new List<byte>();
        AppendMainScreen(output);
        return [.. output];
    }

    /// <summary>
    /// Emit the status bar and the current screen of the interactive main screen (the periodic redraw of the firmware).
    /// </summary>
    /// <returns>
    /// The elements, or an empty array when <see cref="QuanshengSimulatorOptions.InteractiveMainScreen"/> is off, the UI
    /// stream is off, in XVFO, or while a sweep runs.
    /// </returns>
    public byte[] EmitInteractiveScreen()
    {
        var output = new List<byte>();
        AppendInteractiveScreen(output);
        return [.. output];
    }

    /// <summary>
    /// Emit a status bar of the interactive main screen: TX flag while transmitting, else the RX flag, and the FM, key-lock,
    /// F and scan indicators of the current state (<c>ui/status.c:40-131</c>).
    /// </summary>
    /// <param name="batteryVoltage10mV">Battery voltage in 10 mV units.</param>
    /// <returns>The elements, or an empty array when the interactive screen is off or no UI can be emitted.</returns>
    public byte[] EmitInteractiveStatusBar(ushort batteryVoltage10mV)
    {
        if (_interactive is null || !CanEmitUi(xvfoType: false))
        {
            return [];
        }

        var output = new List<byte>();
        AppendInteractiveStatusBar(output, IsTransmitting, batteryVoltage10mV);
        return [.. output];
    }

    private void AppendInteractiveStatusBar(List<byte> output, bool transmitting, ushort batteryVoltage10mV)
    {
        var (v1, v2) = _interactive!.StatusFlags;
        AppendStatusBar(output, (byte)(v1 | (transmitting ? TxStatusFlag : 0x02)), v2, _interactive.ScanCharacter, batteryVoltage10mV);
    }

    private void AppendInteractiveScreen(List<byte> output)
    {
        if (_interactive is null || !CanEmitUi(xvfoType: false))
        {
            return;
        }

        if (VfoState is not null && _options.Time.GetUtcNow() - _vfoStateAt >= VfoStateResume)
        {
            VfoState = null;
        }

        AppendInteractiveStatusBar(output, IsTransmitting, _options.BatteryVoltage10mV);
        _interactive.AppendScreen(output, IsTransmitting, VfoState);
    }

    /// <summary>A PTT status bar: unchanged for the scripted screens, with the interactive indicators otherwise.</summary>
    private void AppendPttStatusBar(List<byte> output, bool transmitting)
    {
        if (_interactive is null)
        {
            AppendStatusBar(output, transmitting ? TxStatusFlag : (byte)0, 0, 0, _options.BatteryVoltage10mV);
        }
        else
        {
            AppendInteractiveStatusBar(output, transmitting, _options.BatteryVoltage10mV);
        }
    }

    /// <summary>
    /// Key handling with the interactive main screen: PTT (and any key while transmitting) follows
    /// <see cref="KeyPressOnMainVfo"/> on the main slot; every other key is handled when it is let go, with the hold time
    /// measured by <see cref="QuanshengSimulatorOptions.Time"/>, and the screen is redrawn.
    /// </summary>
    private void KeyPressInteractive(byte key, bool click, List<byte> output)
    {
        var screen = _interactive!;
        var now = _options.Time.GetUtcNow();
        if (key == QuanshengProtocol.KeyReleaseCode)
        {
            var pressed = _pressedKey;
            bool ignored = _pressIgnored;
            _pressedKey = null;
            _pressIgnored = false;
            if (pressed == QuanshengKey.Ptt || IsTransmitting)
            {
                PttInteractive(output);
                return;
            }

            if (pressed is { } released && !ignored)
            {
                screen.HandleKey(released, now - _pressedAt);
                AppendInteractiveScreen(output);
            }

            return;
        }

        var code = (QuanshengKey)key;
        if (code == QuanshengKey.Ptt)
        {
            // PTT is never dropped by IgnoreKeys.
            _pressedKey = click ? null : QuanshengKey.Ptt;
            _pressIgnored = false;
            PttInteractive(output);
            return;
        }

        if (IsTransmitting)
        {
            // Another key replaces the held PTT: TX ends like in the scripted model.
            _pressedKey = null;
            PttInteractive(output);
            return;
        }

        if (_options.IgnoreKeys?.Invoke(code) == true)
        {
            KeysIgnored++;
            _pressedKey = click ? null : code;
            _pressIgnored = !click;
            return;
        }

        if (_pressedKey is { } previous && !_pressIgnored && previous != QuanshengKey.Ptt)
        {
            // A new key while one is held: the firmware lets the previous one go first (app/app.c:1055-1056).
            screen.HandleKey(previous, now - _pressedAt);
        }

        if (click)
        {
            _pressedKey = null;
            screen.HandleKey(code, TimeSpan.Zero);
            AppendInteractiveScreen(output);
            return;
        }

        _pressedKey = code;
        _pressedAt = now;
        _pressIgnored = false;
    }

    private void PttInteractive(List<byte> output)
    {
        var screen = _interactive!;
        if (HeldKey == QuanshengKey.Ptt)
        {
            screen.ClearInputForPtt(); // app/generic.c:110
        }

        MainVfo = screen.MainAsVfo();
        KeyPressOnMainVfo(output);
    }

    /// <summary>Emit an FSK FIFO element (type 9): the 64-bit value as 8 little-endian bytes.</summary>
    /// <param name="fifo">FIFO content as the firmware assembles it (first register read in the top 16 bits).</param>
    /// <returns>The element, or an empty array outside XVFO, while a sweep runs, or when the UI stream is off.</returns>
    public byte[] EmitFskFifo(ulong fifo)
    {
        Span<byte> data = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(data, fifo);
        return EmitUiElement(QuanshengUiElementType.FskFifo, 0, 0, 0, data);
    }

    /// <summary>Emit a received DTMF digit (type 10, value in the low 4 bits of v1).</summary>
    /// <param name="digit">DTMF code 0..15.</param>
    /// <returns>The element, or an empty array outside XVFO, while a sweep runs, or when the UI stream is off.</returns>
    public byte[] EmitDtmf(byte digit) => EmitUiElement(QuanshengUiElementType.DtmfDigit, (byte)(digit & 0x0F), 0, 0, []);

    private bool CanEmitUi(bool xvfoType) => RemoteUiEnabled && _sweep is null && xvfoType == IsXvfo;

    /// <summary>settings.c:269-279: a custom key exists when any u32 at 0x0F30-0x0F3F is not 0xFFFFFFFF.</summary>
    private static bool ComputeHasCustomAesKey(byte[] image)
    {
        for (int i = 0; i < 16; i += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(QuanshengEepromMap.AesKey + i)) != 0xFFFFFFFFu)
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendVfo(List<byte> output, byte line, string frequency, string small, bool main)
    {
        AppendUiElement(output, QuanshengUiElementType.VfoMarker, (byte)(line + 1), main ? (byte)1 : (byte)0, 0, []);
        if (small.Length > 0)
        {
            AppendUiElement(output, QuanshengUiElementType.SmallText, 113, (byte)(line + 1), 6, Encoding.ASCII.GetBytes(small));
        }

        AppendUiElement(output, QuanshengUiElementType.Frequency, 32, line, 0, Encoding.ASCII.GetBytes(frequency));
    }

    private void Dispatch(ushort id, byte[] command, List<byte> output)
    {
        if (_sweep is not null)
        {
            HandleDuringSweep(id, command);
            return;
        }

        if (IsXvfo)
        {
            switch (id)
            {
                case (ushort)QuanshengCommandId.XvfoExit:
                    IsXvfo = false;
                    RestoreRadio();
                    return;
                case (ushort)QuanshengCommandId.XvfoSetModulation:
                    Modulation = (XvfoModulation)BinaryPrimitives.ReadUInt16LittleEndian(command.AsSpan(6));
                    return;
                case (ushort)QuanshengCommandId.XvfoBacklightOn:
                    Backlight = true;
                    return;
                case (ushort)QuanshengCommandId.XvfoBacklightOff:
                    Backlight = false;
                    return;
                case (ushort)QuanshengCommandId.XvfoAmTxEmulationOn:
                    AmTxEmulation = true;
                    return;
                case (ushort)QuanshengCommandId.XvfoAmTxEmulationOff:
                    AmTxEmulation = false;
                    return;
                case (ushort)QuanshengCommandId.XvfoEnter:
                    IgnoredCommands++;
                    return;
            }
        }

        HandleCommand(id, command, output);
    }

    private void HandleCommand(ushort id, byte[] command, List<byte> output)
    {
        switch (id)
        {
            case (ushort)QuanshengCommandId.Hello:
                Hello(command, output);
                break;
            case (ushort)QuanshengCommandId.ReadEeprom:
                ReadEeprom(command, output);
                break;
            case (ushort)QuanshengCommandId.WriteEeprom:
                WriteEeprom(command, output);
                break;
            case (ushort)QuanshengCommandId.KeyPress:
                KeyPress(command[4], output);
                break;
            case (ushort)QuanshengCommandId.SpectrumStart:
                StartSweep(command);
                break;
            case (ushort)QuanshengCommandId.WriteRegisters:
                WriteRegisters(command);
                break;
            case (ushort)QuanshengCommandId.ReadRegisters:
                ReadRegisters(command, output);
                break;
            case (ushort)QuanshengCommandId.WriteGpio:
                WriteGpio(command);
                break;
            case (ushort)QuanshengCommandId.ReadGpio:
                ReadGpio(command, output);
                break;
            case (ushort)QuanshengCommandId.XvfoEnter:
                IsXvfo = true;
                IsTransmitting = false;
                BackupRegisters();
                break;
            case ResetCommandId:
            case JetScanCommandId:
                _forbidden.Add(id);
                break;
            default:
                // Includes 0x0809 outside a sweep and 0x0871..0x0876 outside XVFO: no handler in the firmware.
                IgnoredCommands++;
                break;
        }
    }

    private void HandleDuringSweep(ushort id, byte[] command)
    {
        var sweep = _sweep!;
        if (id != (ushort)QuanshengCommandId.SpectrumAdjust)
        {
            // Any other valid frame ends the sweep and is not executed.
            _sweep = null;
            RestoreRadio();
            return;
        }

        uint mid = BinaryPrimitives.ReadUInt32LittleEndian(command.AsSpan(4));
        uint step = BinaryPrimitives.ReadUInt32LittleEndian(command.AsSpan(8));
        ushort density = BinaryPrimitives.ReadUInt16LittleEndian(command.AsSpan(12));
        if (density == 0)
        {
            VfoFrequency10Hz = mid;
            _sweep = null;
            RestoreRadio();
            return;
        }

        // The firmware accepts any non-zero density here (the 0x300 limit is only checked at start).
        sweep.Retune(mid, step, density);
    }

    private void Hello(byte[] command, List<byte> output)
    {
        SessionTimestamp = BinaryPrimitives.ReadUInt32LittleEndian(command.AsSpan(4));
        Backlight = false;

        var reply = new byte[40];
        BinaryPrimitives.WriteUInt16LittleEndian(reply, (ushort)QuanshengReplyId.Version);
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(2), 36);
        Encoding.ASCII.GetBytes(_options.Version, reply.AsSpan(4, 16));

        // app/uart.c:292-293: bHasCustomAesKey, bIsInLockScreen; the challenge stays 0 in the simulator.
        reply[20] = HasCustomAesKey ? (byte)1 : (byte)0;
        reply[21] = IsInLockScreen ? (byte)1 : (byte)0;
        output.AddRange(QuanshengFrameEncoder.EncodeRadioToPc(reply));

        // The firmware sets the flag after sending the version.
        RemoteUiEnabled = SessionTimestamp == QuanshengProtocol.DockSessionTimestamp;
        StartSerialConfig(output);

        // The interactive screen is drawn as soon as the dock stream is on.
        AppendInteractiveScreen(output);
    }

    private void ReadEeprom(byte[] command, List<byte> output)
    {
        ushort offset = BinaryPrimitives.ReadUInt16LittleEndian(command.AsSpan(4));
        byte size = command[6];
        uint timestamp = BinaryPrimitives.ReadUInt32LittleEndian(command.AsSpan(8));
        if (timestamp != SessionTimestamp || size is 0 or > QuanshengCommands.MaxEepromReadSize)
        {
            return;
        }

        var reply = new byte[size + 8];
        BinaryPrimitives.WriteUInt16LittleEndian(reply, (ushort)QuanshengReplyId.EepromData);
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(2), (ushort)(size + 4));
        BinaryPrimitives.WriteUInt16LittleEndian(reply.AsSpan(4), offset);
        reply[6] = size;

        // app/uart.c:361-371: the reply is zero-filled and the EEPROM is not read while locked.
        if (!IsInterfaceLocked)
        {
            for (int i = 0; i < size; i++)
            {
                reply[8 + i] = _eeprom[(offset + i) % QuanshengSimulatorOptions.EepromSize];
            }
        }

        output.AddRange(QuanshengFrameEncoder.EncodeRadioToPc(reply));
        StartSerialConfig(output);
    }

    /// <summary>
    /// CMD_051D (<c>app/uart.c:377-420</c>): <c>u16 offset, u8 size, u8 bAllowPassword, u32 timestamp, data</c>.
    /// The model limits the blocks to those whose data fits in the 256-byte command buffer (at most 30).
    /// </summary>
    private void WriteEeprom(byte[] command, List<byte> output)
    {
        ushort offset = BinaryPrimitives.ReadUInt16LittleEndian(command.AsSpan(4));
        byte size = command[6];
        bool allowPassword = command[7] != 0;
        uint timestamp = BinaryPrimitives.ReadUInt32LittleEndian(command.AsSpan(8));
        _eepromWrites.Add((offset, size));
        if (timestamp != SessionTimestamp)
        {
            return;
        }

        if (!IsInterfaceLocked)
        {
            int blocks = Math.Min(size / QuanshengEepromMap.BlockSize, (CommandBufferLength - 12) / QuanshengEepromMap.BlockSize);
            for (int i = 0; i < blocks; i++)
            {
                // The firmware computes the block offset as uint16_t, so it wraps.
                ushort block = unchecked((ushort)(offset + (i * QuanshengEepromMap.BlockSize)));
                bool passwordBlock = block is >= 0x0E98 and < 0x0EA0;
                if (passwordBlock && IsInLockScreen && !allowPassword)
                {
                    continue;
                }

                StoreBlock(block, command.AsSpan(12 + (i * QuanshengEepromMap.BlockSize), QuanshengEepromMap.BlockSize));
            }

            // A write to 0x0F30-0x0F3F reloads the settings only when !gIsLocked (app/uart.c:408-417): never here.
        }

        // The reply is sent in every case, also when locked (app/uart.c:420).
        Span<byte> reply = stackalloc byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(reply, (ushort)QuanshengReplyId.EepromWritten);
        BinaryPrimitives.WriteUInt16LittleEndian(reply[2..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(reply[4..], offset);
        output.AddRange(QuanshengFrameEncoder.EncodeRadioToPc(reply));
        StartSerialConfig(output);
    }

    /// <summary>EEPROM_WriteBuffer (<c>driver/eeprom.c</c>): ignores offsets from 0x2000 and identical blocks.</summary>
    private void StoreBlock(ushort block, ReadOnlySpan<byte> sent)
    {
        if (block >= QuanshengEepromMap.Size)
        {
            return;
        }

        ReadOnlySpan<byte> data = sent;
        if (_options.WriteFault is { } fault && fault(block, sent.ToArray()) is { } stored)
        {
            if (stored.Length != QuanshengEepromMap.BlockSize)
            {
                throw new InvalidOperationException($"WriteFault must return {QuanshengEepromMap.BlockSize} bytes.");
            }

            data = stored;
        }

        var target = _eeprom.AsSpan(block, QuanshengEepromMap.BlockSize);
        if (target.SequenceEqual(data))
        {
            return;
        }

        data.CopyTo(target);
        EepromBlocksChanged++;
    }

    private bool IsInterfaceLocked => HasCustomAesKey && IsAesLocked;

    /// <summary>
    /// Open the serial-config window (<c>gSerialConfigCountDown_500ms = 12</c>) when it is modelled. The firmware
    /// ends an active TX while the window is open (<c>app.c:829</c>).
    /// </summary>
    private void StartSerialConfig(List<byte> output)
    {
        if (_options.SerialConfigWindow <= TimeSpan.Zero)
        {
            return;
        }

        _serialConfigUntil = _options.Time.GetUtcNow() + _options.SerialConfigWindow;
        if (IsTransmitting)
        {
            IsTransmitting = false;
            if (CanEmitUi(xvfoType: false))
            {
                AppendPttStatusBar(output, transmitting: false);
            }
        }
    }

    private void KeyPress(byte code, List<byte> output)
    {
        KeyPressesReceived++;
        byte key = (byte)(code & 0x1F);
        bool click = (code & QuanshengProtocol.KeyClickFlag) != 0;
        if (key != QuanshengProtocol.KeyReleaseCode)
        {
            LastSimulatedKey = (QuanshengKey)key;
        }

        HeldKey = click || key == QuanshengProtocol.KeyReleaseCode ? null : (QuanshengKey)key;
        if (_interactive is not null && !IsXvfo)
        {
            KeyPressInteractive(key, click, output);
            return;
        }

        if (MainVfo is not null && !IsXvfo)
        {
            KeyPressOnMainVfo(output);
            return;
        }

        // Keys are only processed by the main loop, which does not run in XVFO. While the serial-config window is
        // open the firmware treats PTT as released (app.c:1018-1031, radio.c:970); the model does not start TX
        // later on its own when the window closes with PTT still held: a new press is needed.
        bool transmit = !IsXvfo && HeldKey == QuanshengKey.Ptt && !IsSerialConfigActive;
        if (transmit != IsTransmitting)
        {
            IsTransmitting = transmit;
            if (CanEmitUi(xvfoType: false))
            {
                AppendStatusBar(output, transmit ? TxStatusFlag : (byte)0, 0, 0, _options.BatteryVoltage10mV);
            }
        }

        // The firmware redraws when a key is let go (a click, or the release of a held key).
        if (_options.RedrawOnKey && HeldKey is null && !IsXvfo && KeyPressesReceived > _options.KeysBeforeRedraw)
        {
            output.AddRange(EmitVfoScreen("145.500", "00", "433.500", "00", aIsMain: true));
        }
    }

    /// <summary>
    /// PTT handling with a main VFO shown, following <c>GENERIC_Key_PTT</c> (<c>app/generic.c:108-235</c>) and
    /// <c>RADIO_PrepareTX</c> (<c>radio.c:939-1021</c>). The refusal state text stays until the next
    /// <see cref="ShowMainVfo"/> or a granted TX (the firmware clears it after 2.5 s).
    /// </summary>
    private void KeyPressOnMainVfo(List<byte> output)
    {
        bool pttHeld = HeldKey == QuanshengKey.Ptt;
        if (pttHeld && !IsTransmitting)
        {
            if (IsSerialConfigActive)
            {
                // Treated as a release (app/generic.c:112): nothing happens and nothing is drawn.
                return;
            }

            if (MainVfo!.Scanning)
            {
                // A scan stops and TX is cancelled (app/generic.c:155-159): no TX, no state text.
                MainVfo = MainVfo with { Scanning = false };
                if (_interactive is not null)
                {
                    // The scan indicator goes with the scan (gUpdateStatus).
                    _interactive.StopScanForPtt();
                    if (CanEmitUi(xvfoType: false))
                    {
                        AppendInteractiveStatusBar(output, transmitting: false, _options.BatteryVoltage10mV);
                    }
                }

                AppendMainScreen(output);
                return;
            }

            if (MainVfo.TxLocked || MainVfo.Modulation != QuanshengModulation.Fm)
            {
                // TX frequency not allowed, or not FM without ENABLE_TX_WHEN_AM (radio.c:963-987).
                VfoState = "TX DISABLE";
                _vfoStateAt = _options.Time.GetUtcNow();
                TxRefusals++;
                AppendMainScreen(output);
                return;
            }

            IsTransmitting = true;
            VfoState = null;
            if (CanEmitUi(xvfoType: false))
            {
                // FUNCTION_Transmit redraws the main screen at once; the status bar follows (functions.c:181-183).
                AppendMainScreen(output);
                AppendPttStatusBar(output, transmitting: true);
            }

            return;
        }

        if (!pttHeld && IsTransmitting)
        {
            IsTransmitting = false;
            if (CanEmitUi(xvfoType: false))
            {
                AppendPttStatusBar(output, transmitting: false);
                AppendMainScreen(output);
            }

            return;
        }

        if (_options.RedrawOnKey && HeldKey is null && KeyPressesReceived > _options.KeysBeforeRedraw)
        {
            AppendMainScreen(output);
        }
    }

    /// <summary>
    /// The main screen with <see cref="MainVfo"/> on VFO A (firmware line 0, the main VFO) and a fixed VFO B, drawn at the
    /// positions of <c>ui/main.c:416-718</c>.
    /// </summary>
    private void AppendMainScreen(List<byte> output)
    {
        if (_interactive is not null)
        {
            // Both slots from the interactive state instead of MainVfo on A and a fixed B.
            if (CanEmitUi(xvfoType: false))
            {
                _interactive.AppendScreen(output, IsTransmitting, VfoState);
            }

            return;
        }

        if (MainVfo is not { } vfo || !CanEmitUi(xvfoType: false))
        {
            return;
        }

        const byte line = 0;
        const byte small = 6;
        const byte big = 8;
        AppendUiElement(output, QuanshengUiElementType.ClearLines, 1, 7, 0, []);
        AppendUiElement(output, QuanshengUiElementType.VfoMarker, line + 1, 1, 0, []);
        if (IsTransmitting)
        {
            AppendText(output, QuanshengUiElementType.SmallBoldText, 14, line, small, "TX");
        }

        string label = vfo.ChannelLabelOverride
            ?? (vfo.Channel is { } channel
                ? string.Create(CultureInfo.InvariantCulture, $"M{channel + 1}")
                : string.Create(CultureInfo.InvariantCulture, $"F{QuanshengBands.GetBand(vfo.RxFrequency10Hz) + 1}"));
        AppendText(output, QuanshengUiElementType.SmallText, 2, line + 1, small, label);
        uint shown = vfo.Shown10Hz(IsTransmitting);
        string full = string.Create(CultureInfo.InvariantCulture, $"{shown / 100_000,3}.{shown % 100_000:D5}");
        string channelNumber = string.Create(CultureInfo.InvariantCulture, $"CH-{(vfo.Channel ?? 0) + 1:D3}");
        if (VfoState is { } state)
        {
            AppendText(output, QuanshengUiElementType.BigText, 31, line, big, state);
        }
        else if (vfo.Channel is null || vfo.DisplayMode == QuanshengChannelDisplayMode.Frequency)
        {
            AppendText(output, QuanshengUiElementType.SmallText, 113, line + 1, small, full[7..]);
            AppendText(output, QuanshengUiElementType.Frequency, 32, line, 0, full[..7]);
        }
        else if (vfo.DisplayMode == QuanshengChannelDisplayMode.ChannelNumber)
        {
            AppendText(output, QuanshengUiElementType.BigText, 32, line, big, channelNumber);
        }
        else
        {
            string name = vfo.Name.Length > 0 ? vfo.Name : channelNumber;
            if (vfo.DisplayMode == QuanshengChannelDisplayMode.Name)
            {
                AppendText(output, QuanshengUiElementType.BigText, 32, line, big, name);
            }
            else
            {
                AppendText(output, QuanshengUiElementType.SmallBoldText, 36, line, small, name);
                AppendText(
                    output,
                    QuanshengUiElementType.SmallText,
                    36,
                    line + 1,
                    small,
                    string.Create(CultureInfo.InvariantCulture, $"{shown / 100_000:D3}.{shown % 100_000:D5}"));
            }
        }

        string modulation = vfo.Modulation switch
        {
            QuanshengModulation.Fm => vfo.TxTone switch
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
        AppendText(output, QuanshengUiElementType.SmallText, 128 + 24, line + 1, small, modulation);
        if (VfoState is null)
        {
            AppendText(output, QuanshengUiElementType.SmallText, 128 + 46, line + 1, small, vfo.Power switch
            {
                QuanshengPower.Mid => "M",
                QuanshengPower.High => "H",
                _ => "L",
            });
        }

        if (vfo.TxConfig10Hz != vfo.RxFrequency10Hz)
        {
            AppendText(output, QuanshengUiElementType.SmallText, 128 + 54, line + 1, small, vfo.OffsetDirection == QuanshengOffsetDirection.Minus ? "-" : "+");
        }

        if (vfo.Reverse)
        {
            AppendText(output, QuanshengUiElementType.SmallText, 128 + 62, line + 1, small, "R");
        }

        if (vfo.Narrow)
        {
            AppendText(output, QuanshengUiElementType.SmallText, 128 + 70, line + 1, small, "N");
        }

        AppendVfo(output, line: 4, "433.500", "00", main: false);
    }

    private static void AppendText(List<byte> output, QuanshengUiElementType type, int x, int line, byte width, string text) =>
        AppendUiElement(output, type, (byte)x, (byte)line, width, Encoding.ASCII.GetBytes(text));

    private void StartSweep(byte[] command)
    {
        uint mid = BinaryPrimitives.ReadUInt32LittleEndian(command.AsSpan(4));
        uint step = BinaryPrimitives.ReadUInt32LittleEndian(command.AsSpan(8));
        ushort density = BinaryPrimitives.ReadUInt16LittleEndian(command.AsSpan(12));
        if (density is 0 or >= 0x300)
        {
            return;
        }

        IsTransmitting = false;
        BackupRegisters();
        _sweep = new Sweep();
        _sweep.Retune(mid, step, density);
    }

    private void WriteRegisters(byte[] command)
    {
        int count = ReadCount(command, 4);
        for (int i = 0; i < count; i++)
        {
            ushort register = BinaryPrimitives.ReadUInt16LittleEndian(command.AsSpan(6 + (4 * i)));
            _registers[register & 0x7F] = BinaryPrimitives.ReadUInt16LittleEndian(command.AsSpan(8 + (4 * i)));
        }
    }

    private void ReadRegisters(byte[] command, List<byte> output)
    {
        int count = ReadCount(command, 2);
        Span<byte> reply = stackalloc byte[8];
        for (int i = 0; i < count; i++)
        {
            ushort register = BinaryPrimitives.ReadUInt16LittleEndian(command.AsSpan(6 + (2 * i)));
            BinaryPrimitives.WriteUInt16LittleEndian(reply, (ushort)QuanshengReplyId.RegisterValue);
            BinaryPrimitives.WriteUInt16LittleEndian(reply[2..], 4);
            BinaryPrimitives.WriteUInt16LittleEndian(reply[4..], register);
            BinaryPrimitives.WriteUInt16LittleEndian(reply[6..], GetRegister(register));
            output.AddRange(QuanshengFrameEncoder.EncodeRadioToPc(reply));
        }
    }

    private void WriteGpio(byte[] command)
    {
        int count = ReadCount(command, 2);
        for (int i = 0; i < count; i++)
        {
            byte op = command[6 + (2 * i)];
            byte bit = command[7 + (2 * i)];
            if (op > 5 || bit > 15)
            {
                continue;
            }

            ushort mask = (ushort)(1 << bit);
            if (op < 3)
            {
                _gpio[op] |= mask;
            }
            else
            {
                _gpio[op - 3] &= (ushort)~mask;
            }
        }
    }

    private void ReadGpio(byte[] command, List<byte> output)
    {
        int count = ReadCount(command, 2);
        Span<byte> reply = stackalloc byte[6];
        for (int i = 0; i < count; i++)
        {
            byte port = command[6 + (2 * i)];
            byte bit = command[7 + (2 * i)];
            if (port > 2)
            {
                // The firmware would report an uninitialised value; the simulator sends nothing.
                continue;
            }

            bool set = bit < 16 && (_gpio[port] & (1 << bit)) != 0;
            BinaryPrimitives.WriteUInt16LittleEndian(reply, (ushort)QuanshengReplyId.GpioValue);
            BinaryPrimitives.WriteUInt16LittleEndian(reply[2..], 2);
            reply[4] = (byte)(port + (set ? 0 : 3));
            reply[5] = bit;
            output.AddRange(QuanshengFrameEncoder.EncodeRadioToPc(reply));
        }
    }

    /// <summary>
    /// Read the u16 count at offset 4. The firmware does not bound it; the model limits it to the entries that fit
    /// in the 256-byte command buffer.
    /// </summary>
    private static int ReadCount(byte[] command, int entrySize) =>
        Math.Min((int)BinaryPrimitives.ReadUInt16LittleEndian(command.AsSpan(4)), (CommandBufferLength - 6) / entrySize);

    private void BackupRegisters()
    {
        for (int i = 0; i < BackedUpRegisters.Length; i++)
        {
            _registerBackup[i] = _registers[BackedUpRegisters[i]];
        }
    }

    /// <summary>The firmware's radio restore after a sweep or XVFO: registers back, EXIT pressed, hold released.</summary>
    private void RestoreRadio()
    {
        for (int i = 0; i < BackedUpRegisters.Length; i++)
        {
            _registers[BackedUpRegisters[i]] = _registerBackup[i];
        }

        LastSimulatedKey = QuanshengKey.Exit;
        HeldKey = null;
    }

    private void AppendStatusBar(List<byte> output, byte v1, byte v2, byte v3, ushort batteryVoltage10mV)
    {
        int length = Math.Min((int)batteryVoltage10mV, 999) >> 2;
        AppendUiElement(output, QuanshengUiElementType.ClearLines, 0, 0, 0, []);
        output.AddRange([UiMagic, (byte)QuanshengUiElementType.StatusBar, v1, v2, v3, (byte)length]);
        output.AddRange(_options.AddressZeroImage.AsSpan(0, length));
    }

    private static void AppendUiElement(
        List<byte> output, QuanshengUiElementType type, byte v1, byte v2, byte v3, ReadOnlySpan<byte> data)
    {
        output.AddRange([UiMagic, (byte)type, v1, v2, v3, (byte)data.Length]);
        output.AddRange(data);
    }

    private sealed class Sweep
    {
        public uint Start { get; private set; }

        public uint Step { get; private set; }

        public uint Steps { get; private set; }

        public void Retune(uint mid, uint step, ushort density)
        {
            Step = step;
            Steps = (uint)(density | 1);
            Start = unchecked(mid - ((Steps >> 1) * step));
        }
    }
}
