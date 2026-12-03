// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Buffers.Binary;

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>A PC-to-radio frame as the firmware sees it after de-obfuscation and a successful CRC check.</summary>
/// <param name="RawId">Command ID from the plain payload.</param>
/// <param name="Payload">Plain payload including the command ID and the inner size field.</param>
public sealed record DecodedPcFrame(ushort RawId, ReadOnlyMemory<byte> Payload);

/// <summary>
/// Firmware-side decoder of the PC-to-radio byte stream, modelled on the firmware's command reader. Used by the
/// simulator and by round-trip tests. Not thread-safe.
/// </summary>
/// <remarks>
/// Bytes before <c>AB</c> are dropped. A frame is examined once at least 8 bytes are buffered from its start.
/// A declared length with <c>Size + 8 &gt; 256</c> or a bad footer drops every pending byte, like the firmware
/// discarding its receive ring. A CRC mismatch drops only that frame. Frames are always de-obfuscated, because
/// aioc-k5-remote never switches the radio to plain mode.
/// </remarks>
public sealed class PcFrameDecoder
{
    private const int MinimumExamineLength = 8;
    private const int FrameOverhead = 8;

    private byte[] _buffer = new byte[512];
    private int _count;

    /// <summary>Gets the number of frames dropped because of a CRC mismatch.</summary>
    public int CrcMismatches { get; private set; }

    /// <summary>Gets the number of times every pending byte was dropped (oversized length or bad footer).</summary>
    public int DroppedBufferEvents { get; private set; }

    /// <summary>Feed bytes sent by the PC and return the frames completed by them.</summary>
    /// <param name="data">Bytes received by the radio.</param>
    /// <returns>Decoded frames in order.</returns>
    public IReadOnlyList<DecodedPcFrame> Feed(ReadOnlySpan<byte> data)
    {
        Append(data);
        var frames = new List<DecodedPcFrame>();
        int pos = 0;
        while (true)
        {
            while (pos < _count && _buffer[pos] != 0xAB)
            {
                pos++;
            }

            int available = _count - pos;
            if (available < MinimumExamineLength)
            {
                break;
            }

            if (_buffer[pos + 1] != 0xCD)
            {
                pos++;
                continue;
            }

            int size = BinaryPrimitives.ReadUInt16LittleEndian(_buffer.AsSpan(pos + 2, 2));
            if (size + FrameOverhead > 256)
            {
                DropAll();
                return frames;
            }

            int total = size + FrameOverhead;
            if (available < total)
            {
                break;
            }

            if (_buffer[pos + total - 2] != 0xDC || _buffer[pos + total - 1] != 0xBA)
            {
                DropAll();
                return frames;
            }

            var body = _buffer.AsSpan(pos + 4, size + 2).ToArray();
            QuanshengObfuscation.Apply(body, 0);
            pos += total;

            ushort crc = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(size, 2));
            var payload = body.AsMemory(0, size);
            if (Crc16Ccitt.Compute(payload.Span) != crc)
            {
                CrcMismatches++;
                continue;
            }

            ushort rawId = size >= 2 ? BinaryPrimitives.ReadUInt16LittleEndian(payload.Span) : (ushort)0;
            frames.Add(new DecodedPcFrame(rawId, payload));
        }

        Compact(pos);
        return frames;
    }

    private void DropAll()
    {
        _count = 0;
        DroppedBufferEvents++;
    }

    private void Append(ReadOnlySpan<byte> data)
    {
        if (_count + data.Length > _buffer.Length)
        {
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _count + data.Length));
        }

        data.CopyTo(_buffer.AsSpan(_count));
        _count += data.Length;
    }

    private void Compact(int consumed)
    {
        if (consumed == 0)
        {
            return;
        }

        _buffer.AsSpan(consumed, _count - consumed).CopyTo(_buffer);
        _count -= consumed;
    }
}
