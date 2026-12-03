// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Radios.Quansheng.Eeprom;

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>
/// Typed factory for every PC-to-radio frame aioc-k5-remote may send. This is the only public way to build a
/// <see cref="QuanshengOutboundFrame"/>; there is no method for reset (0x05DD) or jet scan (0x0888), and PTT
/// (key 16) needs a valid <see cref="TxPermit"/> for <see cref="QuanshengCapabilities.MirrorPttPathId"/>.
/// EEPROM writes (<see cref="WriteEeprom"/>) only reach the allow-listed regions of
/// <see cref="QuanshengEepromMap.WritableRanges"/> and never set the firmware's password override.
/// All multi-byte values are little-endian.
/// </summary>
public static class QuanshengCommands
{
    /// <summary>Largest EEPROM block one <see cref="ReadEeprom"/> may request.</summary>
    public const int MaxEepromReadSize = 128;

    /// <summary>Largest EEPROM span one <see cref="WriteEeprom"/> may carry.</summary>
    public const int MaxEepromWriteSize = QuanshengEepromMap.MaxTransferSize;

    /// <summary>Largest spectrum sweep density.</summary>
    public const int MaxSpectrumDensity = 0x2FF;

    /// <summary>Most register/value pairs in one <see cref="WriteRegisters"/>.</summary>
    public const int MaxRegisterWrites = 25;

    /// <summary>Most registers in one <see cref="ReadRegisters"/>.</summary>
    public const int MaxRegisterReads = 50;

    /// <summary>Most (operation or port, bit) pairs in one GPIO command.</summary>
    public const int MaxGpioPairs = 25;

    /// <summary>Highest BK4819 register address.</summary>
    public const ushort MaxRegister = 0x7F;

    /// <summary>Start a session (0x0514). The dock timestamp also turns the UI element stream on.</summary>
    /// <param name="sessionTimestamp">Session identifier; later EEPROM reads must repeat it.</param>
    /// <returns>The frame.</returns>
    public static QuanshengOutboundFrame Hello(uint sessionTimestamp = QuanshengProtocol.DockSessionTimestamp)
    {
        Span<byte> p = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(p, sessionTimestamp);
        return Build(QuanshengCommandId.Hello, p);
    }

    /// <summary>Read an EEPROM block (0x051B).</summary>
    /// <param name="offset">EEPROM byte offset.</param>
    /// <param name="size">Number of bytes, 1..128.</param>
    /// <param name="sessionTimestamp">Timestamp of the current session (as sent with <see cref="Hello"/>).</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is 0 or greater than 128.</exception>
    public static QuanshengOutboundFrame ReadEeprom(ushort offset, byte size, uint sessionTimestamp)
    {
        if (size is 0 or > MaxEepromReadSize)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, $"Size must be 1..{MaxEepromReadSize}.");
        }

        Span<byte> p = stackalloc byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(p, offset);
        p[2] = size;
        p[3] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(p[4..], sessionTimestamp);
        return Build(QuanshengCommandId.ReadEeprom, p);
    }

    /// <summary>
    /// Write 8-byte EEPROM blocks (0x051D): <c>u16 offset, u8 size, u8 bAllowPassword = 0, u32 timestamp, data</c>.
    /// </summary>
    /// <remarks>
    /// The span must lie inside one of <see cref="QuanshengEepromMap.WritableRanges"/>; the kill and revive codes,
    /// the AES key, the F-Lock/TX-unlock block, the calibration area and every region not on the allow-list are
    /// refused here, independent of any caller check. The radio acknowledges every write with
    /// <see cref="QuanshengReplyId.EepromWritten"/>, also when it skipped it, so verify by reading back.
    /// </remarks>
    /// <param name="offset">EEPROM byte offset, 8-byte aligned.</param>
    /// <param name="data">Bytes to write: a multiple of 8 in 8..128.</param>
    /// <param name="sessionTimestamp">Timestamp of the current session (as sent with <see cref="Hello"/>).</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentException">The span is unaligned, has an invalid size or is not writable.</exception>
    public static QuanshengOutboundFrame WriteEeprom(ushort offset, ReadOnlySpan<byte> data, uint sessionTimestamp)
    {
        if (!QuanshengEepromMap.IsWritable(offset, data.Length))
        {
            string reason = data.Length < QuanshengEepromMap.BlockSize || data.Length > MaxEepromWriteSize
                || data.Length % QuanshengEepromMap.BlockSize != 0
                ? $"the size must be a multiple of {QuanshengEepromMap.BlockSize} in {QuanshengEepromMap.BlockSize}..{MaxEepromWriteSize}"
                : offset % QuanshengEepromMap.BlockSize != 0
                    ? $"the offset must be {QuanshengEepromMap.BlockSize}-byte aligned"
                    : "the span is not inside one writable region";
            throw new ArgumentException(
                $"EEPROM write of {data.Length} bytes at 0x{offset:X4} refused: {reason}; region {QuanshengEepromMap.DescribeRange(offset)}.",
                nameof(data));
        }

        Span<byte> p = stackalloc byte[8 + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(p, offset);
        p[2] = (byte)data.Length;
        p[3] = 0; // bAllowPassword: never set (app/uart.c:412).
        BinaryPrimitives.WriteUInt32LittleEndian(p[4..], sessionTimestamp);
        data.CopyTo(p[8..]);
        return Build(QuanshengCommandId.WriteEeprom, p);
    }

    /// <summary>Press (and hold) or click a key (0x0801). PTT is not allowed here; use <see cref="PttPress"/>.</summary>
    /// <param name="key">Key to press.</param>
    /// <param name="click">Send a click (press without hold) instead of a held press.</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentException"><paramref name="key"/> is <see cref="QuanshengKey.Ptt"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="key"/> is not a defined key.</exception>
    public static QuanshengOutboundFrame KeyPress(QuanshengKey key, bool click = false)
    {
        if (!Enum.IsDefined(key))
        {
            throw new ArgumentOutOfRangeException(nameof(key), key, "Undefined key code.");
        }

        if (key == QuanshengKey.Ptt)
        {
            throw new ArgumentException("PTT needs a transmit permit; use PttPress.", nameof(key));
        }

        byte code = (byte)((byte)key | (click ? QuanshengProtocol.KeyClickFlag : 0));
        return KeyFrame(code);
    }

    /// <summary>Release the held key (0x0801 with code 19). Also ends a simulated PTT.</summary>
    /// <returns>The frame.</returns>
    public static QuanshengOutboundFrame KeyRelease() => KeyFrame(QuanshengProtocol.KeyReleaseCode);

    /// <summary>Hold the PTT key (0x0801 with code 16) in mirror mode.</summary>
    /// <remarks>
    /// The permit is checked only here, when the frame is encoded; the returned bytes stay sendable after the
    /// permit is revoked. Encode the frame immediately before writing it to the transport, never cache or
    /// queue it, and do not write it if the permit was revoked in between.
    /// </remarks>
    /// <param name="permit">Valid permit minted by <see cref="TxGuard"/> for <see cref="QuanshengCapabilities.MirrorPttPathId"/>.</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="permit"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The permit is revoked or belongs to another transmit path.</exception>
    public static QuanshengOutboundFrame PttPress(TxPermit permit)
    {
        ArgumentNullException.ThrowIfNull(permit);
        if (!permit.IsValid)
        {
            throw new ArgumentException("The transmit permit is no longer valid.", nameof(permit));
        }

        if (!string.Equals(permit.TxPathId, QuanshengCapabilities.MirrorPttPathId, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"The permit is for '{permit.TxPathId}', not '{QuanshengCapabilities.MirrorPttPathId}'.", nameof(permit));
        }

        return KeyFrame((byte)QuanshengKey.Ptt);
    }

    /// <summary>Start a blocking spectrum sweep (0x0808).</summary>
    /// <param name="mid10Hz">Centre frequency in 10 Hz units.</param>
    /// <param name="step10Hz">Step in 10 Hz units.</param>
    /// <param name="density">Number of steps, 1..0x2FF; sent as <c>density | 1</c>.</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="density"/> is 0 or greater than 0x2FF.</exception>
    public static QuanshengOutboundFrame SpectrumStart(uint mid10Hz, uint step10Hz, ushort density) =>
        Spectrum(QuanshengCommandId.SpectrumStart, mid10Hz, step10Hz, CheckDensity(density));

    /// <summary>Re-tune a running spectrum sweep (0x0809).</summary>
    /// <param name="mid10Hz">Centre frequency in 10 Hz units.</param>
    /// <param name="step10Hz">Step in 10 Hz units.</param>
    /// <param name="density">Number of steps, 1..0x2FF; sent as <c>density | 1</c>.</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="density"/> is 0 or greater than 0x2FF.</exception>
    public static QuanshengOutboundFrame SpectrumAdjust(uint mid10Hz, uint step10Hz, ushort density) =>
        Spectrum(QuanshengCommandId.SpectrumAdjust, mid10Hz, step10Hz, CheckDensity(density));

    /// <summary>End a running spectrum sweep and tune the VFO (0x0809 with density 0).</summary>
    /// <param name="tune10Hz">Frequency the VFO is set to, in 10 Hz units.</param>
    /// <returns>The frame.</returns>
    public static QuanshengOutboundFrame SpectrumEnd(uint tune10Hz) =>
        Spectrum(QuanshengCommandId.SpectrumAdjust, tune10Hz, 0, 0);

    /// <summary>Write BK4819 registers (0x0850).</summary>
    /// <param name="writes">1..25 register/value pairs; registers 0x00..0x7F.</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="writes"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The count or a register address is out of range.</exception>
    public static QuanshengOutboundFrame WriteRegisters(IReadOnlyList<RegisterWrite> writes)
    {
        ArgumentNullException.ThrowIfNull(writes);
        CheckCount(writes.Count, MaxRegisterWrites, nameof(writes));
        Span<byte> p = stackalloc byte[2 + (4 * writes.Count)];
        BinaryPrimitives.WriteUInt16LittleEndian(p, (ushort)writes.Count);
        for (int i = 0; i < writes.Count; i++)
        {
            CheckRegister(writes[i].Register, nameof(writes));
            BinaryPrimitives.WriteUInt16LittleEndian(p[(2 + (4 * i))..], writes[i].Register);
            BinaryPrimitives.WriteUInt16LittleEndian(p[(4 + (4 * i))..], writes[i].Value);
        }

        return Build(QuanshengCommandId.WriteRegisters, p);
    }

    /// <summary>Read BK4819 registers (0x0851); the radio answers with one register value reply per register.</summary>
    /// <param name="registers">1..50 register addresses, 0x00..0x7F.</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="registers"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The count or a register address is out of range.</exception>
    public static QuanshengOutboundFrame ReadRegisters(IReadOnlyList<ushort> registers)
    {
        ArgumentNullException.ThrowIfNull(registers);
        CheckCount(registers.Count, MaxRegisterReads, nameof(registers));
        Span<byte> p = stackalloc byte[2 + (2 * registers.Count)];
        BinaryPrimitives.WriteUInt16LittleEndian(p, (ushort)registers.Count);
        for (int i = 0; i < registers.Count; i++)
        {
            CheckRegister(registers[i], nameof(registers));
            BinaryPrimitives.WriteUInt16LittleEndian(p[(2 + (2 * i))..], registers[i]);
        }

        return Build(QuanshengCommandId.ReadRegisters, p);
    }

    /// <summary>Set or clear GPIO bits (0x0860).</summary>
    /// <param name="operations">1..25 (operation, bit) pairs.</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="operations"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The count is out of range or an operation is undefined.</exception>
    public static QuanshengOutboundFrame WriteGpio(IReadOnlyList<(GpioWriteOp Op, byte Bit)> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);
        CheckCount(operations.Count, MaxGpioPairs, nameof(operations));
        Span<byte> p = stackalloc byte[2 + (2 * operations.Count)];
        BinaryPrimitives.WriteUInt16LittleEndian(p, (ushort)operations.Count);
        for (int i = 0; i < operations.Count; i++)
        {
            var (op, bit) = operations[i];
            if (!Enum.IsDefined(op))
            {
                throw new ArgumentOutOfRangeException(nameof(operations), op, "Undefined GPIO operation.");
            }

            p[2 + (2 * i)] = (byte)op;
            p[3 + (2 * i)] = bit;
        }

        return Build(QuanshengCommandId.WriteGpio, p);
    }

    /// <summary>Read GPIO bits (0x0861); the radio answers with one GPIO value reply per pair.</summary>
    /// <param name="bits">1..25 (port, bit) pairs; ports A, B or C.</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="bits"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The count is out of range or a port is undefined.</exception>
    public static QuanshengOutboundFrame ReadGpio(IReadOnlyList<(GpioPort Port, byte Bit)> bits)
    {
        ArgumentNullException.ThrowIfNull(bits);
        CheckCount(bits.Count, MaxGpioPairs, nameof(bits));
        Span<byte> p = stackalloc byte[2 + (2 * bits.Count)];
        BinaryPrimitives.WriteUInt16LittleEndian(p, (ushort)bits.Count);
        for (int i = 0; i < bits.Count; i++)
        {
            var (port, bit) = bits[i];
            if (!Enum.IsDefined(port))
            {
                throw new ArgumentOutOfRangeException(nameof(bits), port, "Only ports A, B and C can be read.");
            }

            p[2 + (2 * i)] = (byte)port;
            p[3 + (2 * i)] = bit;
        }

        return Build(QuanshengCommandId.ReadGpio, p);
    }

    /// <summary>Enter XVFO (hardware control) mode (0x0870).</summary>
    /// <returns>The frame.</returns>
    public static QuanshengOutboundFrame XvfoEnter() => Build(QuanshengCommandId.XvfoEnter, []);

    /// <summary>Leave XVFO mode and restore the radio (0x0871).</summary>
    /// <returns>The frame.</returns>
    public static QuanshengOutboundFrame XvfoExit() => Build(QuanshengCommandId.XvfoExit, []);

    /// <summary>Turn the backlight on (0x0873, XVFO only).</summary>
    /// <returns>The frame.</returns>
    public static QuanshengOutboundFrame XvfoBacklightOn() => Build(QuanshengCommandId.XvfoBacklightOn, []);

    /// <summary>Turn the backlight off (0x0874, XVFO only).</summary>
    /// <returns>The frame.</returns>
    public static QuanshengOutboundFrame XvfoBacklightOff() => Build(QuanshengCommandId.XvfoBacklightOff, []);

    /// <summary>Turn AM transmit emulation on (0x0875) or off (0x0876), XVFO only.</summary>
    /// <param name="on"><see langword="true"/> to turn it on.</param>
    /// <returns>The frame.</returns>
    public static QuanshengOutboundFrame XvfoAmTxEmulation(bool on) =>
        Build(on ? QuanshengCommandId.XvfoAmTxEmulationOn : QuanshengCommandId.XvfoAmTxEmulationOff, []);

    /// <summary>Set the XVFO demodulation (0x0872): <c>u16 1, u16 mode</c>.</summary>
    /// <param name="modulation">Demodulation mode.</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="modulation"/> is undefined.</exception>
    public static QuanshengOutboundFrame XvfoSetModulation(XvfoModulation modulation)
    {
        if (!Enum.IsDefined(modulation))
        {
            throw new ArgumentOutOfRangeException(nameof(modulation), modulation, "Undefined modulation.");
        }

        Span<byte> p = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(p, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(p[2..], (ushort)modulation);
        return Build(QuanshengCommandId.XvfoSetModulation, p);
    }

    private static QuanshengOutboundFrame KeyFrame(byte code)
    {
        ReadOnlySpan<byte> p = [code, 0];
        return Build(QuanshengCommandId.KeyPress, p);
    }

    private static QuanshengOutboundFrame Spectrum(QuanshengCommandId id, uint mid10Hz, uint step10Hz, ushort density)
    {
        Span<byte> p = stackalloc byte[10];
        BinaryPrimitives.WriteUInt32LittleEndian(p, mid10Hz);
        BinaryPrimitives.WriteUInt32LittleEndian(p[4..], step10Hz);
        BinaryPrimitives.WriteUInt16LittleEndian(p[8..], density);
        return Build(id, p);
    }

    private static ushort CheckDensity(ushort density)
    {
        if (density is 0 or > MaxSpectrumDensity)
        {
            throw new ArgumentOutOfRangeException(nameof(density), density, $"Density must be 1..0x{MaxSpectrumDensity:X}.");
        }

        return (ushort)(density | 1);
    }

    private static void CheckCount(int count, int max, string paramName)
    {
        if (count < 1 || count > max)
        {
            throw new ArgumentOutOfRangeException(paramName, count, $"Count must be 1..{max}.");
        }
    }

    private static void CheckRegister(ushort register, string paramName)
    {
        if (register > MaxRegister)
        {
            throw new ArgumentOutOfRangeException(paramName, register, $"Register must be 0x00..0x{MaxRegister:X2}.");
        }
    }

    private static QuanshengOutboundFrame Build(QuanshengCommandId id, ReadOnlySpan<byte> parameters) =>
        new(id, QuanshengFrameEncoder.EncodePcToRadio(id, parameters));
}
