// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from QuanshengDock by nicsure ("code by -nicsure- 2024"),
// https://github.com/nicsure/QuanshengDock, commit 103acd3, file QuanshengDock/Serial/Comms.cs, GPL-2.0.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-11-29: SendCommand2() frame assembly split from serial I/O, restricted to allow-listed IDs and the 248-byte limit; radio-side frame builder added.

using System.Buffers.Binary;

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>
/// Assembles framed packets <c>AB CD L_lo L_hi payload crc_lo crc_hi DC BA</c>. Internal on purpose: the only
/// public way to obtain a PC-to-radio frame is <see cref="QuanshengCommands"/>.
/// </summary>
internal static class QuanshengFrameEncoder
{
    private const int HeaderLength = 4;
    private const int FrameOverhead = 8;

    /// <summary>Build a PC-to-radio frame with a real CRC over the plain payload.</summary>
    /// <param name="id">Allow-listed command ID.</param>
    /// <param name="parameters">Command parameters (after the ID and the inner size field).</param>
    /// <returns>The complete obfuscated frame.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="id"/> is not a defined <see cref="QuanshengCommandId"/> (for example reset 0x05DD or jet
    /// scan 0x0888), or the payload would exceed <see cref="QuanshengProtocol.MaxPayloadLength"/>.
    /// </exception>
    internal static byte[] EncodePcToRadio(QuanshengCommandId id, ReadOnlySpan<byte> parameters)
    {
        if (!Enum.IsDefined(id))
        {
            throw new ArgumentException($"Command ID 0x{(ushort)id:X4} is not on the allow-list.", nameof(id));
        }

        int length = HeaderLength + parameters.Length;
        if (length > QuanshengProtocol.MaxPayloadLength)
        {
            throw new ArgumentException(
                $"Payload length {length} exceeds {QuanshengProtocol.MaxPayloadLength} bytes.", nameof(parameters));
        }

        var frame = new byte[length + FrameOverhead];
        WriteEnvelope(frame, length);
        var payload = frame.AsSpan(HeaderLength, length);
        BinaryPrimitives.WriteUInt16LittleEndian(payload, (ushort)id);
        BinaryPrimitives.WriteUInt16LittleEndian(payload[2..], (ushort)parameters.Length);
        parameters.CopyTo(payload[4..]);

        ushort crc = Crc16Ccitt.Compute(payload);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(HeaderLength + length, 2), crc);

        // Payload and CRC share one continuous key index, starting at 0.
        QuanshengObfuscation.Apply(frame.AsSpan(HeaderLength, length + 2), 0);
        return frame;
    }

    /// <summary>
    /// Build a radio-to-PC frame the way the firmware does: the payload is obfuscated from key index 0 and the
    /// CRC field carries <c>0xFF ^ key[L % 16]</c>, <c>0xFF ^ key[(L + 1) % 16]</c> instead of a checksum.
    /// </summary>
    /// <param name="payload">Whole reply including the reply ID and the inner size field.</param>
    /// <returns>The complete obfuscated frame.</returns>
    /// <exception cref="ArgumentException">The payload is shorter than 4 or longer than 248 bytes.</exception>
    internal static byte[] EncodeRadioToPc(ReadOnlySpan<byte> payload)
    {
        int length = payload.Length;
        if (length < HeaderLength || length > QuanshengProtocol.MaxPayloadLength)
        {
            throw new ArgumentException(
                $"Payload length {length} is outside 4..{QuanshengProtocol.MaxPayloadLength} bytes.", nameof(payload));
        }

        var frame = new byte[length + FrameOverhead];
        WriteEnvelope(frame, length);
        payload.CopyTo(frame.AsSpan(HeaderLength));
        frame[HeaderLength + length] = 0xFF;
        frame[HeaderLength + length + 1] = 0xFF;
        QuanshengObfuscation.Apply(frame.AsSpan(HeaderLength, length + 2), 0);
        return frame;
    }

    private static void WriteEnvelope(byte[] frame, int length)
    {
        frame[0] = 0xAB;
        frame[1] = 0xCD;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(2, 2), (ushort)length);
        frame[^2] = 0xDC;
        frame[^1] = 0xBA;
    }
}
