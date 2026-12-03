// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Collections.ObjectModel;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>
/// The EEPROM layout of a UV-K5 running QuanshengDock firmware 0.32.21q and the write allow-list aioc-k5-remote enforces.
/// Only spans that lie inside one of <see cref="WritableRanges"/> can be written; the kill and revive codes, the AES
/// key, the F-Lock/TX-unlock block and the calibration area are listed in <see cref="ForbiddenRanges"/> and are never
/// written. Everything else (<see cref="ReadOnlyRanges"/>) is read-only because it is not on the allow-list.
/// </summary>
/// <remarks>
/// Facts from the firmware source (tag 0.32.21q): the 0x051D handler writes <c>Size / 8</c> blocks of 8 bytes
/// (<c>app/uart.c:404</c>) and <c>EEPROM_WriteBuffer</c> ignores offsets from 0x2000 (<c>driver/eeprom.c</c>).
/// </remarks>
public static class QuanshengEepromMap
{
    /// <summary>EEPROM size in bytes (8 KiB).</summary>
    public const int Size = 0x2000;

    /// <summary>The firmware writes whole 8-byte blocks (<c>app/uart.c:404</c>).</summary>
    public const int BlockSize = 8;

    /// <summary>Largest span one write frame may carry.</summary>
    public const int MaxTransferSize = 128;

    /// <summary>Number of memory (MR) channels.</summary>
    public const int ChannelCount = 200;

    /// <summary>Channel data, 16 bytes per channel (<c>settings.c:600</c>, <c>SETTINGS_SaveChannel</c>).</summary>
    public const int ChannelDataStart = 0x0000;

    /// <summary>Bytes of channel data per channel.</summary>
    public const int ChannelDataSize = 16;

    /// <summary>Channel attributes, 1 byte per channel (<c>settings.c:259</c>, <c>settings.c:684</c>).</summary>
    public const int ChannelAttributesStart = 0x0D60;

    /// <summary>Channel names, 16 bytes per channel of which 10 are used (<c>settings.c:362</c>, <c>settings.c:661-668</c>).</summary>
    public const int ChannelNamesStart = 0x0F50;

    /// <summary>Bytes reserved per channel name.</summary>
    public const int ChannelNameSize = 16;

    /// <summary>Characters used of a channel name (<c>settings.c:362</c>).</summary>
    public const int ChannelNameLength = 10;

    /// <summary>First settings block (<c>settings.c:44</c>).</summary>
    public const int SettingsStart = 0x0E70;

    /// <summary>End (exclusive) of the settings area, where the AES key starts (<c>settings.c:269</c>).</summary>
    public const int SettingsEnd = 0x0F30;

    /// <summary>DTMF kill code, 8 bytes (<c>settings.c:187</c>).</summary>
    public const int KillCode = 0x0EE8;

    /// <summary>DTMF revive code, 8 bytes (<c>settings.c:195</c>).</summary>
    public const int ReviveCode = 0x0EF0;

    /// <summary>Custom AES key, 16 bytes (<c>settings.c:269</c>).</summary>
    public const int AesKey = 0x0F30;

    /// <summary>F-Lock, TX unlock, killed and display flags, 8 bytes (<c>settings.c:231-250</c>).</summary>
    public const int FLockBlock = 0x0F40;

    /// <summary>Start of the calibration area (<c>settings.c:285-330</c>; factory reset stops below it, <c>settings.c:382</c>).</summary>
    public const int CalibrationStart = 0x1E00;

    /// <summary>
    /// Gets the regions aioc-k5-remote may write, sorted by offset and disjoint. Includes the FM state (0x0E88) and the
    /// unused power-on password (0x0E98) because they sit inside the settings blocks; aioc-k5-remote never changes them.
    /// </summary>
    public static IReadOnlyList<EepromRange> WritableRanges { get; } = new ReadOnlyCollection<EepromRange>(
    [
        // settings.c:600-633: 16 bytes per MR channel 0..199.
        new(0x0000, 0x0C80, "channel data"),

        // settings.c:259, 684-697: one attribute byte per MR channel; 0x0E28-0x0E2E are the VFO bands (read-only).
        new(0x0D60, 0x0E28, "channel attributes"),

        // settings.c:44-183, ui/welcome.c:77-78: settings blocks 0x0E70-0x0EAF, welcome strings, DTMF settings, ANI.
        new(0x0E70, 0x0EE8, "settings"),

        // settings.c:204-228: DTMF up/down codes 0x0EF8-0x0F17 and the scan lists 0x0F18.
        new(0x0EF8, 0x0F30, "settings (DTMF codes, scan lists)"),

        // settings.c:362, 661-668: 16 bytes per MR channel name.
        new(0x0F50, 0x1BD0, "channel names"),
    ]);

    /// <summary>Gets the regions that are never written; listed for messages and tests.</summary>
    public static IReadOnlyList<EepromRange> ForbiddenRanges { get; } = new ReadOnlyCollection<EepromRange>(
    [
        // settings.c:187-192.
        new(0x0EE8, 0x0EF0, "kill code"),

        // settings.c:195-200.
        new(0x0EF0, 0x0EF8, "revive code"),

        // settings.c:269-278; a write here can lock the radio's serial interface.
        new(0x0F30, 0x0F40, "AES key"),

        // settings.c:231-250: F-Lock, 350TX, KILLED, 200TX, 500TX, 350EN, scramble enable, display flags.
        new(0x0F40, 0x0F48, "F-Lock/TX unlock"),

        // settings.c:285-330 and the build options at 0x1FF0 (settings.c:757).
        new(0x1E00, 0x2000, "calibration"),
    ]);

    /// <summary>
    /// Gets the remaining regions, read-only because they are not on the allow-list. Used for messages only;
    /// <see cref="IsWritable"/> never consults this list.
    /// </summary>
    public static IReadOnlyList<EepromRange> ReadOnlyRanges { get; } = new ReadOnlyCollection<EepromRange>(
    [
        // settings.c:603-604: VFO data.
        new(0x0C80, 0x0D60, "VFO data"),

        // settings.c:259: VFO band attributes 0x0E28-0x0E2E, then unused bytes.
        new(0x0E28, 0x0E40, "VFO attributes"),

        // settings.c:109: FM presets 0x0E40-0x0E67, then unused bytes.
        new(0x0E40, 0x0E70, "FM presets"),

        // Between the F-Lock block and the channel names.
        new(0x0F48, 0x0F50, "reserved"),

        // After the last channel name.
        new(0x1BD0, 0x1C00, "unused"),

        // settings.c:387: DTMF contacts.
        new(0x1C00, 0x1E00, "DTMF contacts"),
    ]);

    /// <summary>Gets the region that identifies one physical radio: its calibration area.</summary>
    public static EepromRange FingerprintRange { get; } = new(CalibrationStart, Size, "calibration");

    /// <summary>Check whether a span may be written.</summary>
    /// <param name="offset">First byte; must be 8-byte aligned.</param>
    /// <param name="length">Number of bytes; a multiple of 8 in 8..128.</param>
    /// <returns><see langword="true"/> only when the span is aligned, correctly sized and inside one writable range.</returns>
    public static bool IsWritable(int offset, int length)
    {
        if (offset < 0 || offset % BlockSize != 0 || length < BlockSize || length > MaxTransferSize || length % BlockSize != 0)
        {
            return false;
        }

        foreach (var range in WritableRanges)
        {
            if (range.Contains(offset, length))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Name the region a byte offset belongs to, for error messages.</summary>
    /// <param name="offset">Byte offset.</param>
    /// <returns>The region, for example <c>AES key [0x0F30-0x0F3F] (forbidden)</c>.</returns>
    public static string DescribeRange(int offset)
    {
        foreach (var range in WritableRanges)
        {
            if (range.Contains(offset))
            {
                return $"{range} (writable)";
            }
        }

        foreach (var range in ForbiddenRanges)
        {
            if (range.Contains(offset))
            {
                return $"{range} (forbidden)";
            }
        }

        foreach (var range in ReadOnlyRanges)
        {
            if (range.Contains(offset))
            {
                return $"{range} (read-only)";
            }
        }

        return $"0x{offset:X4} (outside the EEPROM)";
    }
}
