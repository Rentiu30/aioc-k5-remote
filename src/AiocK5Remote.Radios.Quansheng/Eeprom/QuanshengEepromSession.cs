// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using AiocK5Remote.Radios.Quansheng.Mirror;
using AiocK5Remote.Radios.Quansheng.Protocol;
using AiocK5Remote.Radios.Quansheng.Protocol.Replies;

namespace AiocK5Remote.Radios.Quansheng.Eeprom;

/// <summary>
/// One exclusive EEPROM session of <see cref="QuanshengEepromEngine.RunSessionAsync"/>, bound to the link it started
/// on. Every frame goes through the driver's writer, one at a time: the next frame is only sent after the reply to the
/// previous one (or its time-out) and <see cref="QuanshengMirrorOptions.EepromFrameGap"/>.
/// </summary>
/// <remarks>Use the session only inside the session body and from one caller at a time.</remarks>
public sealed class QuanshengEepromSession
{
    private readonly QuanshengMirrorDriver _driver;
    private readonly MirrorLink _link;
    private readonly QuanshengMirrorOptions _options;
    private volatile bool _closed;
    private volatile bool _framesSent;
    private bool _helloResent;

    /// <summary>Create a session.</summary>
    /// <param name="driver">The driver whose writer the session uses.</param>
    /// <param name="link">The link the session is bound to.</param>
    internal QuanshengEepromSession(QuanshengMirrorDriver driver, MirrorLink link)
    {
        _driver = driver;
        _link = link;
        _options = driver.Options;
    }

    /// <summary>Gets a value indicating whether the session wrote (or started writing) at least one frame.</summary>
    internal bool FramesSent => _framesSent;

    /// <summary>
    /// Read EEPROM bytes in chunks of up to <see cref="QuanshengCommands.MaxEepromReadSize"/> bytes. A chunk without a
    /// reply within <see cref="QuanshengMirrorOptions.EepromReplyTimeout"/> is retried up to
    /// <see cref="QuanshengMirrorOptions.EepromRetries"/> times; before the first retry of the session the dock Hello is
    /// sent again (another tool may have changed the session timestamp).
    /// </summary>
    /// <param name="offset">First byte, 0..8191.</param>
    /// <param name="length">Number of bytes, at least 1; the span must end inside the EEPROM.</param>
    /// <param name="bytesDone">Receives the number of bytes read so far after every chunk; may be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The bytes read.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The span is not inside the EEPROM.</exception>
    /// <exception cref="ObjectDisposedException">The session body has returned.</exception>
    /// <exception cref="QuanshengEepromException">
    /// <see cref="QuanshengEepromRefusal.NoReply"/> or <see cref="QuanshengEepromRefusal.LinkLost"/>.
    /// </exception>
    public async Task<byte[]> ReadAsync(int offset, int length, IProgress<int>? bytesDone, CancellationToken cancellationToken)
    {
        ThrowIfClosed();
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(offset, QuanshengEepromMap.Size);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, QuanshengEepromMap.Size - offset);

        var result = new byte[length];
        for (int done = 0; done < length;)
        {
            int size = Math.Min(QuanshengCommands.MaxEepromReadSize, length - done);
            var chunk = await ReadChunkAsync(offset + done, size, cancellationToken).ConfigureAwait(false);
            chunk.CopyTo(result, done);
            done += size;
            bytesDone?.Report(done);
        }

        return result;
    }

    /// <summary>
    /// Write runs of bytes and verify each chunk by reading it back. Every run is checked against
    /// <see cref="QuanshengEepromMap.IsWritable"/> before anything is sent. Each run is split into chunks of up to
    /// <see cref="QuanshengCommands.MaxEepromWriteSize"/> bytes; per chunk the write is sent, its acknowledgement awaited
    /// (a missing acknowledgement is not fatal), and the chunk read back and compared. The first mismatch or read-back
    /// failure stops the write: no later chunk is sent and no write is retried.
    /// </summary>
    /// <param name="runs">The runs, written in order.</param>
    /// <param name="bytesDone">Receives the number of bytes verified so far after every chunk; may be <see langword="null"/>.</param>
    /// <param name="cancellationToken">Cancels the write between frames.</param>
    /// <returns>The outcome; <see cref="QuanshengEepromWriteResult.Verified"/> is <see langword="true"/> only when every chunk matched.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="runs"/> or a run is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A run is empty.</exception>
    /// <exception cref="ObjectDisposedException">The session body has returned.</exception>
    /// <exception cref="QuanshengEepromException">
    /// <see cref="QuanshengEepromRefusal.ForbiddenRegion"/>: a run is not writable; nothing was written.
    /// </exception>
    public async Task<QuanshengEepromWriteResult> WriteAsync(
        IReadOnlyList<QuanshengEepromWrite> runs,
        IProgress<int>? bytesDone,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ThrowIfClosed();
        var chunks = Plan(runs);
        var verified = new List<EepromRange>();
        int done = 0;
        foreach (var (offset, data, region) in chunks)
        {
            var expected = data.ToArray();
            byte[] actual;
            try
            {
                var frame = QuanshengCommands.WriteEeprom((ushort)offset, expected, QuanshengProtocol.DockSessionTimestamp);
                try
                {
                    await RequestAsync(EepromReplyKind.Written, offset, expected.Length, frame, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // Not fatal: the acknowledgement proves nothing anyway, the read-back decides.
                }

                await GapAsync(cancellationToken).ConfigureAwait(false);
                actual = await ReadChunkAsync(offset, expected.Length, cancellationToken).ConfigureAwait(false);
            }
            catch (QuanshengEepromException ex)
            {
                return new QuanshengEepromWriteResult(false, verified, offset, expected, null, ex.Message);
            }

            if (!actual.AsSpan().SequenceEqual(expected))
            {
                return new QuanshengEepromWriteResult(
                    false,
                    verified,
                    offset,
                    expected,
                    actual,
                    $"Read-back mismatch at 0x{offset:X4} ({expected.Length} bytes, {region}).");
            }

            verified.Add(new EepromRange(offset, offset + expected.Length, region));
            done += expected.Length;
            bytesDone?.Report(done);
        }

        return new QuanshengEepromWriteResult(true, verified, null, null, null, null);
    }

    /// <summary>End the session: every later call throws <see cref="ObjectDisposedException"/>.</summary>
    internal void Close() => _closed = true;

    private static List<(int Offset, ReadOnlyMemory<byte> Data, string Region)> Plan(IReadOnlyList<QuanshengEepromWrite> runs)
    {
        var chunks = new List<(int, ReadOnlyMemory<byte>, string)>();
        foreach (var run in runs)
        {
            ArgumentNullException.ThrowIfNull(run, nameof(runs));
            if (run.Data.IsEmpty)
            {
                throw new ArgumentException($"The write run at 0x{run.Offset:X4} is empty.", nameof(runs));
            }

            for (int start = 0; start < run.Data.Length; start += QuanshengCommands.MaxEepromWriteSize)
            {
                int offset = run.Offset + start;
                int length = Math.Min(QuanshengCommands.MaxEepromWriteSize, run.Data.Length - start);
                if (!QuanshengEepromMap.IsWritable(offset, length))
                {
                    string region = offset is >= 0 and < QuanshengEepromMap.Size ? QuanshengEepromMap.DescribeRange(offset) : "outside the EEPROM";
                    throw new QuanshengEepromException(
                        QuanshengEepromRefusal.ForbiddenRegion,
                        $"EEPROM write of {length} bytes at 0x{offset:X4} refused (must be {QuanshengEepromMap.BlockSize}-byte aligned, "
                        + $"a multiple of {QuanshengEepromMap.BlockSize} bytes and inside one writable region): {region}. Nothing was written.");
                }

                chunks.Add((offset, run.Data.Slice(start, length), RegionOf(offset)));
            }
        }

        return chunks;
    }

    private static string RegionOf(int offset)
    {
        foreach (var range in QuanshengEepromMap.WritableRanges)
        {
            if (range.Contains(offset))
            {
                return range.Name;
            }
        }

        return "EEPROM";
    }

    private async Task<byte[]> ReadChunkAsync(int offset, int size, CancellationToken cancellationToken)
    {
        var frame = QuanshengCommands.ReadEeprom((ushort)offset, (byte)size, QuanshengProtocol.DockSessionTimestamp);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var reply = (EepromDataReply)await RequestAsync(EepromReplyKind.Data, offset, size, frame, cancellationToken).ConfigureAwait(false);
                await GapAsync(cancellationToken).ConfigureAwait(false);
                return reply.Data.ToArray();
            }
            catch (TimeoutException ex) when (attempt >= _options.EepromRetries)
            {
                throw new QuanshengEepromException(
                    QuanshengEepromRefusal.NoReply,
                    $"No reply to the EEPROM read of {size} bytes at 0x{offset:X4} after {attempt + 1} attempt(s).",
                    ex);
            }
            catch (TimeoutException)
            {
                // Retried below.
            }

            await ResendHelloOnceAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Send the dock Hello again, once per session: another tool may have changed the session timestamp.</summary>
    private async Task ResendHelloOnceAsync(CancellationToken cancellationToken)
    {
        if (_helloResent)
        {
            return;
        }

        _helloResent = true;
        await SendFrameAsync(QuanshengCommands.Hello(), cancellationToken).ConfigureAwait(false);
        await GapAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Send one EEPROM frame and wait for its reply.</summary>
    /// <exception cref="TimeoutException">No matching reply within <see cref="QuanshengMirrorOptions.EepromReplyTimeout"/>.</exception>
    private async Task<object> RequestAsync(EepromReplyKind kind, int offset, int size, QuanshengOutboundFrame frame, CancellationToken cancellationToken)
    {
        var slot = _driver.ExpectEepromReply(kind, (ushort)offset, (byte)size);
        try
        {
            await SendFrameAsync(frame, cancellationToken).ConfigureAwait(false);
            return await slot.Reply.WaitAsync(_options.EepromReplyTimeout, _driver.Time, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _driver.ClearEepromReply(slot);
        }
    }

    /// <summary>
    /// Write a frame through the driver's writer, only on the session's link and only while the session is open. EEPROM
    /// frames carry no transmit permit, so they are built before the writer lock is taken.
    /// </summary>
    private async Task SendFrameAsync(QuanshengOutboundFrame frame, CancellationToken cancellationToken)
    {
        try
        {
            await _driver.SendAsync(
                link =>
                {
                    ThrowIfClosed();
                    if (link != _link)
                    {
                        throw new QuanshengEepromException(QuanshengEepromRefusal.LinkLost, "The radio link was replaced during the memory session.");
                    }

                    // Recorded before the write: a half-written frame may still open the radio's serial-config window.
                    _framesSent = true;
                    return frame;
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is QuanshengEepromException || (ex is ObjectDisposedException && _closed))
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new QuanshengEepromException(QuanshengEepromRefusal.LinkLost, "The radio link was lost during the memory session.", ex);
        }
    }

    private Task GapAsync(CancellationToken cancellationToken) =>
        Task.Delay(_options.EepromFrameGap, _driver.Time, cancellationToken);

    private void ThrowIfClosed() => ObjectDisposedException.ThrowIf(_closed, this);
}
