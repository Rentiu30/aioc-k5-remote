// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
// Portions derived from QuanshengDock by nicsure ("code by -nicsure- 2024"),
// https://github.com/nicsure/QuanshengDock, commit 103acd3, file QuanshengDock/Serial/Comms.cs, GPL-2.0.
// Changed by Laurentiu Nitu (YO8CZO) on 2026-11-29: ByteIn() state machine rewritten as a buffered, non-blocking parser; type-6 trailing bytes skipped, failed candidates resynchronise one byte later, length limit and discard reporting added.

using System.Buffers.Binary;

namespace AiocK5Remote.Radios.Quansheng.Protocol;

/// <summary>
/// Incremental parser for the radio-to-PC byte stream, which interleaves obfuscated frames
/// (<c>AB CD L … DC BA</c>) with unframed UI elements (<c>B5 type v1 v2 v3 len data</c>).
/// </summary>
/// <remarks>
/// The radio's CRC field is ignored (the firmware sends a constant). A candidate that fails (wrong second
/// magic byte, length outside 4..248, bad footer, unknown UI type) costs only its first byte; scanning resumes at the
/// next byte. Incomplete candidates wait for more input, so feeding the stream byte by byte yields the same
/// events as feeding it at once. Dropped bytes are reported as one <see cref="DiscardedBytes"/> event right
/// before the next frame or element. Not thread-safe.
/// </remarks>
public sealed class QuanshengStreamParser
{
    private const byte FrameMagic1 = 0xAB;
    private const byte FrameMagic2 = 0xCD;
    private const byte FooterMagic1 = 0xDC;
    private const byte FooterMagic2 = 0xBA;
    private const byte UiMagic = 0xB5;
    private const int UiHeaderLength = 6;
    private const int MaxUiType = (int)QuanshengUiElementType.DtmfDigit;

    private byte[] _buffer = new byte[512];
    private int _count;
    private int _pendingDiscard;

    private enum Candidate
    {
        Complete,
        Incomplete,
        Invalid,
    }

    /// <summary>Gets the number of buffered bytes that are not yet decided.</summary>
    public int BufferedByteCount => _count;

    /// <summary>Gets the number of dropped bytes not yet reported because no frame or element followed them.</summary>
    public int PendingDiscardCount => _pendingDiscard;

    /// <summary>Feed received bytes and return the events completed by them.</summary>
    /// <param name="data">Bytes read from the serial line.</param>
    /// <returns>Decoded events in stream order.</returns>
    public IReadOnlyList<QuanshengInbound> Feed(ReadOnlySpan<byte> data)
    {
        Append(data);
        var events = new List<QuanshengInbound>();
        int pos = 0;
        while (pos < _count)
        {
            byte b = _buffer[pos];
            Candidate result;
            QuanshengInbound? decoded = null;
            int consumed = 0;
            if (b == FrameMagic1)
            {
                result = TryFrame(pos, out decoded, out consumed);
            }
            else if (b == UiMagic)
            {
                result = TryUiElement(pos, out decoded, out consumed);
            }
            else
            {
                result = Candidate.Invalid;
            }

            if (result == Candidate.Incomplete)
            {
                break;
            }

            if (result == Candidate.Invalid)
            {
                _pendingDiscard++;
                pos++;
                continue;
            }

            if (_pendingDiscard > 0)
            {
                events.Add(new DiscardedBytes(_pendingDiscard));
                _pendingDiscard = 0;
            }

            events.Add(decoded!);
            pos += consumed;
        }

        Compact(pos);
        return events;
    }

    private Candidate TryFrame(int pos, out QuanshengInbound? decoded, out int consumed)
    {
        decoded = null;
        consumed = 0;
        int available = _count - pos;
        if (available < 2)
        {
            return Candidate.Incomplete;
        }

        if (_buffer[pos + 1] != FrameMagic2)
        {
            return Candidate.Invalid;
        }

        if (available < 4)
        {
            return Candidate.Incomplete;
        }

        int length = BinaryPrimitives.ReadUInt16LittleEndian(_buffer.AsSpan(pos + 2, 2));
        if (length < 4 || length > QuanshengProtocol.MaxPayloadLength)
        {
            return Candidate.Invalid;
        }

        int total = length + 8;
        if (available < total)
        {
            return Candidate.Incomplete;
        }

        if (_buffer[pos + total - 2] != FooterMagic1 || _buffer[pos + total - 1] != FooterMagic2)
        {
            return Candidate.Invalid;
        }

        var payload = _buffer.AsSpan(pos + 4, length).ToArray();
        QuanshengObfuscation.Apply(payload, 0);
        ushort rawId = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        QuanshengReplyId? id = Enum.IsDefined((QuanshengReplyId)rawId) ? (QuanshengReplyId)rawId : null;
        decoded = new InboundFrame(rawId, id, payload);
        consumed = total;
        return Candidate.Complete;
    }

    private Candidate TryUiElement(int pos, out QuanshengInbound? decoded, out int consumed)
    {
        decoded = null;
        consumed = 0;
        int available = _count - pos;
        if (available < 2)
        {
            return Candidate.Incomplete;
        }

        int type = _buffer[pos + 1];
        if (type > MaxUiType)
        {
            return Candidate.Invalid;
        }

        if (available < UiHeaderLength)
        {
            return Candidate.Incomplete;
        }

        byte length = _buffer[pos + 5];
        int total = UiHeaderLength + length;
        if (available < total)
        {
            return Candidate.Incomplete;
        }

        var elementType = (QuanshengUiElementType)type;
        bool isStatusBar = elementType == QuanshengUiElementType.StatusBar;
        ReadOnlyMemory<byte> data = isStatusBar
            ? ReadOnlyMemory<byte>.Empty
            : _buffer.AsSpan(pos + UiHeaderLength, length).ToArray();
        var element = new QuanshengUiElement(
            elementType,
            _buffer[pos + 2],
            _buffer[pos + 3],
            _buffer[pos + 4],
            length,
            data,
            isStatusBar ? length : 0);
        decoded = new InboundUiElement(element);
        consumed = total;
        return Candidate.Complete;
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
