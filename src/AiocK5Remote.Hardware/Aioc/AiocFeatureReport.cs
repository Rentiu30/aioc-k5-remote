// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from aioc-util (https://github.com/hrafnkelle/aioc-util, commit e9f50d8, aioc-util.py: read,
// write_feat_report, cmd), Copyright (c) 2025 Hrafnkell Eiríksson, and from the AIOC firmware
// (https://github.com/skuep/AIOC, commit 159895a, stm32/aioc-fw/Src/usb_hid.c: tud_hid_get_report_cb,
// tud_hid_set_report_cb), Copyright (c) 2022 Simon Kueppers, both under the MIT license:
//
//   Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
//   documentation files (the "Software"), to deal in the Software without restriction, including without limitation
//   the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and
//   to permit persons to whom the Software is furnished to do so, subject to the following conditions:
//
//   The above copyright notice and this permission notice shall be included in all copies or substantial portions
//   of the Software.
//
//   THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO
//   THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
//   AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
//   CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
//   IN THE SOFTWARE.
//
// Changed by Laurentiu Nitu (YO8CZO) on 2026-12-02: Struct("<BBBL") packing rewritten as span encoding for hidraw
// (report number byte first), with validation of the returned address.

using System.Buffers.Binary;

namespace AiocK5Remote.Hardware.Aioc;

/// <summary>
/// Encodes and decodes the AIOC settings feature report as exchanged through Linux hidraw: 7 bytes, the report number
/// (always 0) followed by the 6-byte report.
/// </summary>
/// <remarks>
/// <para>Set feature: <c>[0, command, address, value (u32 little-endian)]</c>. Every set latches the address.</para>
/// <para>
/// Get feature: the caller passes 7 bytes with byte 0 = 0; the AIOC returns <c>[0, 0, latched address, value (u32
/// little-endian)]</c>. A register read is therefore a set with <see cref="AiocCommand.None"/> followed by a get.
/// </para>
/// </remarks>
public static class AiocFeatureReport
{
    /// <summary>Length of a report including the report number byte.</summary>
    public const int Length = 7;

    /// <summary>Encode a set-feature report.</summary>
    /// <param name="command">Control bits.</param>
    /// <param name="address">Register address (0 for a pure command).</param>
    /// <param name="value">Register value (0 when not writing).</param>
    /// <returns>The 7 bytes to pass to <c>HIDIOCSFEATURE</c>.</returns>
    public static byte[] EncodeSet(AiocCommand command, byte address, uint value)
    {
        var report = new byte[Length];
        report[0] = 0;
        report[1] = (byte)command;
        report[2] = address;
        BinaryPrimitives.WriteUInt32LittleEndian(report.AsSpan(3), value);
        return report;
    }

    /// <summary>Encode the set-feature report that latches a register for reading.</summary>
    /// <param name="register">The register to read.</param>
    /// <returns>The 7 bytes.</returns>
    public static byte[] EncodeReadRequest(AiocRegister register) => EncodeSet(AiocCommand.None, (byte)register, 0);

    /// <summary>Encode the set-feature report that writes a register.</summary>
    /// <param name="register">A writable register.</param>
    /// <param name="value">The new value.</param>
    /// <returns>The 7 bytes.</returns>
    /// <exception cref="ArgumentException">The register is read-only.</exception>
    public static byte[] EncodeWrite(AiocRegister register, uint value)
    {
        if (!AiocRegisters.IsWritable(register))
        {
            throw new ArgumentException($"Register {register} (0x{(byte)register:X2}) is read-only.", nameof(register));
        }

        return EncodeSet(AiocCommand.WriteStrobe, (byte)register, value);
    }

    /// <summary>Encode a pure command (for example <see cref="AiocCommand.Store"/>).</summary>
    /// <param name="command">The command bits; must not contain <see cref="AiocCommand.WriteStrobe"/>.</param>
    /// <returns>The 7 bytes.</returns>
    /// <exception cref="ArgumentException">The command contains a write strobe.</exception>
    public static byte[] EncodeCommand(AiocCommand command)
    {
        if ((command & AiocCommand.WriteStrobe) != 0)
        {
            throw new ArgumentException("A register write needs an address; use EncodeWrite.", nameof(command));
        }

        return EncodeSet(command, 0, 0);
    }

    /// <summary>Create the buffer passed to <c>HIDIOCGFEATURE</c> (report number 0, the rest zero).</summary>
    /// <returns>A new 7-byte buffer.</returns>
    public static byte[] CreateGetBuffer() => new byte[Length];

    /// <summary>Decode a get-feature response.</summary>
    /// <param name="response">The bytes returned by <c>HIDIOCGFEATURE</c>, including the report number byte.</param>
    /// <param name="register">The register the read request latched.</param>
    /// <returns>The register value.</returns>
    /// <exception cref="InvalidDataException">The response is shorter than <see cref="Length"/>, or reports another address.</exception>
    public static uint DecodeGet(ReadOnlySpan<byte> response, AiocRegister register)
    {
        if (response.Length < Length)
        {
            throw new InvalidDataException($"The AIOC feature report has {response.Length} bytes; {Length} expected.");
        }

        if (response[2] != (byte)register)
        {
            throw new InvalidDataException(
                $"The AIOC returned register 0x{response[2]:X2}, not 0x{(byte)register:X2} ({register}).");
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(response[3..]);
    }
}
