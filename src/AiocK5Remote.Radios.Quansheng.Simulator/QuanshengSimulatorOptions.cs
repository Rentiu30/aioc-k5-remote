// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Radios.Quansheng.Protocol;

namespace AiocK5Remote.Radios.Quansheng.Simulator;

/// <summary>Start-up state of a <see cref="QuanshengFirmwareModel"/>.</summary>
/// <remarks>A record, so a copy with one changed value can be made with <c>with { … }</c>.</remarks>
public sealed record QuanshengSimulatorOptions
{
    /// <summary>Size of the simulated EEPROM in bytes (8 KiB).</summary>
    public const int EepromSize = 8192;

    /// <summary>Longest version string; the firmware field holds 16 bytes including the terminating NUL.</summary>
    public const int MaxVersionLength = 15;

    /// <summary>Fewest bytes <see cref="AddressZeroImage"/> must hold: the status bar sends up to 999 &gt;&gt; 2 = 249.</summary>
    public const int MinAddressZeroImageLength = 250;

    /// <summary>Gets the version string reported in the 0x0515 reply. Defaults to <c>EGZUMER0_32_21q</c>.</summary>
    public string Version { get; init; } = "EGZUMER0_32_21q";

    /// <summary>
    /// Gets a value indicating whether the UI element stream is on before the first Hello. The firmware boots with
    /// it on; a Hello with a timestamp other than the dock timestamp turns it off.
    /// </summary>
    public bool RemoteUiAtBoot { get; init; } = true;

    /// <summary>Gets the EEPROM content (<see cref="EepromSize"/> bytes). Defaults to all 0xFF.</summary>
    public byte[] EepromImage { get; init; } = CreateErasedEeprom();

    /// <summary>Gets the BK4819 register values at start-up; missing registers read as 0.</summary>
    public IReadOnlyDictionary<ushort, ushort> InitialRegisters { get; init; } = new Dictionary<ushort, ushort>();

    /// <summary>Gets the signal level reported by a sweep for a frequency in 10 Hz units. Defaults to 0.</summary>
    public Func<uint, byte> Rssi { get; init; } = static _ => 0;

    /// <summary>
    /// Gets the bytes the firmware reads from address 0 and sends after a status bar element. The default is a
    /// fixed 256-byte pattern that contains a UI element marker (0xB5), a frame header (<c>AB CD</c>) and a frame
    /// footer (<c>DC BA</c>), so a parser that does not skip these bytes fails.
    /// </summary>
    public byte[] AddressZeroImage { get; init; } = CreateDefaultAddressZeroImage();

    /// <summary>
    /// Gets the battery voltage in 10 mV units used by the status bars the model emits on its own (PTT changes and
    /// <see cref="QuanshengFirmwareModel.EmitHomeScreen"/>). Defaults to 800 (8.00 V, 200 trailing bytes).
    /// </summary>
    public ushort BatteryVoltage10mV { get; init; } = 800;

    /// <summary>
    /// Gets a value indicating whether the model redraws its main screen (the dual-VFO screen of
    /// <see cref="QuanshengFirmwareModel.EmitVfoScreen"/> with 145.500 on VFO A as the main VFO and 433.500 on VFO B)
    /// when a key is let go: a click or a release. Defaults to <see langword="false"/> (keys emit nothing, apart from
    /// the TX status bar).
    /// </summary>
    public bool RedrawOnKey { get; init; }

    /// <summary>
    /// Gets how many key frames (0x0801) the model takes without redrawing before <see cref="RedrawOnKey"/> applies,
    /// for example 2 to model a radio that swallows the redraw of the connect sequence (EXIT press and release).
    /// Defaults to 0.
    /// </summary>
    public int KeysBeforeRedraw { get; init; }

    /// <summary>
    /// Gets how long the model's serial-config window lasts after a Hello, an EEPROM read or an EEPROM write. While
    /// it is open a PTT press does not start TX, and such a command arriving during TX ends it. The firmware value is
    /// 6 s (<c>gSerialConfigCountDown_500ms = 12</c>, <c>app/uart.c:333/355/387</c>, <c>misc.h:342</c>). Defaults to
    /// <see cref="TimeSpan.Zero"/>: the window is not modelled.
    /// </summary>
    public TimeSpan SerialConfigWindow { get; init; } = TimeSpan.Zero;

    /// <summary>Gets the clock used for <see cref="SerialConfigWindow"/>. Defaults to <see cref="TimeProvider.System"/>.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>
    /// Gets a test-only fault injection for EEPROM writes, not firmware behaviour: called with the block offset and
    /// the 8 bytes sent; it returns the 8 bytes actually stored, or <see langword="null"/> to store them as sent.
    /// Defaults to <see langword="null"/> (no faults).
    /// </summary>
    public Func<ushort, byte[], byte[]?>? WriteFault { get; init; }

    /// <summary>
    /// Gets a value indicating whether the model runs the interactive main screen (<see cref="QuanshengSimulatedMainScreen"/>):
    /// both VFO slots initialised from <see cref="EepromImage"/>, drawn at the firmware positions, and changed by the
    /// keys the way the firmware's main, menu, scanner and FM screens handle them. PTT keeps the semantics of
    /// <see cref="QuanshengFirmwareModel.ShowMainVfo"/> on the main slot. Defaults to <see langword="false"/>: the scripted
    /// screens of the model, byte for byte as before.
    /// </summary>
    public bool InteractiveMainScreen { get; init; }

    /// <summary>
    /// Gets a test-only hook, not firmware behaviour: with <see cref="InteractiveMainScreen"/> on, a key press for which it
    /// returns <see langword="true"/> is dropped silently (no state change, no redraw), and so is the release that follows
    /// it; <see cref="QuanshengFirmwareModel.KeysIgnored"/> counts the dropped presses. Defaults to <see langword="null"/>.
    /// </summary>
    public Func<QuanshengKey, bool>? IgnoreKeys { get; init; }

    /// <summary>Check the options.</summary>
    /// <exception cref="ArgumentException">A value is missing or has the wrong size.</exception>
    public void Validate()
    {
        if (Version is null || Version.Length > MaxVersionLength || Version.Any(c => c > 0x7F || c == '\0'))
        {
            throw new ArgumentException($"Version must be ASCII without NUL and at most {MaxVersionLength} characters.", nameof(Version));
        }

        if (EepromImage is null || EepromImage.Length != EepromSize)
        {
            throw new ArgumentException($"EepromImage must hold exactly {EepromSize} bytes.", nameof(EepromImage));
        }

        if (AddressZeroImage is null || AddressZeroImage.Length < MinAddressZeroImageLength)
        {
            throw new ArgumentException(
                $"AddressZeroImage must hold at least {MinAddressZeroImageLength} bytes.", nameof(AddressZeroImage));
        }

        if (InitialRegisters is null || Rssi is null)
        {
            throw new ArgumentException("InitialRegisters and Rssi must not be null.");
        }

        if (KeysBeforeRedraw < 0)
        {
            throw new ArgumentException("KeysBeforeRedraw must not be negative.", nameof(KeysBeforeRedraw));
        }

        if (SerialConfigWindow < TimeSpan.Zero)
        {
            throw new ArgumentException("SerialConfigWindow must not be negative.", nameof(SerialConfigWindow));
        }

        if (Time is null)
        {
            throw new ArgumentException("Time must not be null.", nameof(Time));
        }
    }

    private static byte[] CreateErasedEeprom()
    {
        var image = new byte[EepromSize];
        image.AsSpan().Fill(0xFF);
        return image;
    }

    private static byte[] CreateDefaultAddressZeroImage()
    {
        // Deterministic filler with protocol magic bytes planted at fixed offsets.
        var image = new byte[256];
        for (int i = 0; i < image.Length; i++)
        {
            image[i] = (byte)((i * 0x1D) + 0x5B);
        }

        ReadOnlySpan<byte> uiHeader = [0xB5, 0x00, 0x01, 0x02, 0x03, 0x04];
        ReadOnlySpan<byte> frameHeader = [0xAB, 0xCD, 0x08, 0x00];
        ReadOnlySpan<byte> frameFooter = [0xDC, 0xBA];
        ReadOnlySpan<byte> statusHeader = [0xB5, 0x06, 0x01, 0x00, 0x00, 0xC8];
        uiHeader.CopyTo(image.AsSpan(16));
        frameHeader.CopyTo(image.AsSpan(40));
        frameFooter.CopyTo(image.AsSpan(60));
        statusHeader.CopyTo(image.AsSpan(100));
        frameHeader.CopyTo(image.AsSpan(180));
        frameFooter.CopyTo(image.AsSpan(244));
        return image;
    }
}
