// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Threading.Channels;
using AiocK5Remote.Core.Transport;

namespace AiocK5Remote.Hardware.Serial;

/// <summary>
/// <see cref="IByteTransport"/> over one open serial port (the AIOC's virtual COM port). The port is opened with RTS
/// high and DTR low, so the AIOC's serial PTT (DTR=1, RTS=0) cannot key the radio. One instance represents one open
/// port: after a fault it stays faulted and the caller opens a new one (see <see cref="SerialTransportFactory"/>).
/// </summary>
/// <remarks>
/// A dedicated reader thread moves received bytes into an in-memory queue. Each <see cref="WriteAsync"/> call is one
/// frame of at most <see cref="SerialTransportOptions.MaxWriteLength"/> bytes; writes are serialised and paced by
/// <see cref="SerialTransportOptions.MinFrameInterval"/>. Any port error faults the transport: reads deliver the bytes
/// received before the fault and then throw <see cref="IOException"/>, writes throw <see cref="IOException"/>.
/// </remarks>
public sealed class SerialByteTransport : IByteTransport
{
    private readonly SerialTransportOptions _options;
    private readonly TimeProvider _time;
    private readonly ISerialPortAdapter _port;
    private readonly Channel<byte[]> _incoming =
        Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly Task _reader;
    private byte[]? _chunk;
    private int _chunkOffset;
    private long _lastWriteEnd;
    private bool _hasWritten;
    private Exception? _fault;
    private volatile bool _stopping;
    private volatile bool _disposed;

    private SerialByteTransport(SerialTransportOptions options, TimeProvider time, ISerialPortAdapter port)
    {
        _options = options;
        _time = time;
        _port = port;
        _reader = Task.Factory.StartNew(
            ReadLoop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Gets the device path of the port.</summary>
    public string DevicePath => _options.DevicePath;

    /// <summary>Open a serial port with the safe line order (RTS high, then DTR low, then open).</summary>
    /// <param name="options">Port settings.</param>
    /// <param name="timeProvider">Time source for write pacing; <see langword="null"/> uses the system clock.</param>
    /// <param name="cancellationToken">Token that cancels the open before it starts.</param>
    /// <returns>The open transport.</returns>
    /// <exception cref="IOException">The port cannot be opened or its line state cannot be confirmed.</exception>
    public static Task<SerialByteTransport> OpenAsync(
        SerialTransportOptions options, TimeProvider? timeProvider = null, CancellationToken cancellationToken = default) =>
        OpenAsync(options, timeProvider, static o => new SystemSerialPortAdapter(o), cancellationToken);

    internal static Task<SerialByteTransport> OpenAsync(
        SerialTransportOptions options,
        TimeProvider? timeProvider,
        Func<SerialTransportOptions, ISerialPortAdapter> adapterFactory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(adapterFactory);
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();

        ISerialPortAdapter port;
        try
        {
            port = adapterFactory(options);
        }
        catch (Exception ex)
        {
            return Task.FromException<SerialByteTransport>(ToOpenFailure(options, ex));
        }

        try
        {
            // RTS high before DTR low before Open: see SystemSerialPortAdapter.
            port.RtsEnable = true;
            port.DtrEnable = false;
            port.Open();
            port.DtrEnable = false;
            if (port.DtrEnable || !port.RtsEnable)
            {
                throw new IOException(
                    $"The serial port {options.DevicePath} did not confirm the safe line state (DTR low, RTS high).");
            }
        }
        catch (Exception ex)
        {
            CloseQuietly(port);
            port.Dispose();
            return Task.FromException<SerialByteTransport>(ToOpenFailure(options, ex));
        }

        return Task.FromResult(new SerialByteTransport(options, timeProvider ?? TimeProvider.System, port));
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentOutOfRangeException">The buffer is longer than <see cref="SerialTransportOptions.MaxWriteLength"/>.</exception>
    /// <exception cref="IOException">The port failed (now or earlier).</exception>
    public async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.Length > _options.MaxWriteLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(buffer), buffer.Length, $"One write is one frame of at most {_options.MaxWriteLength} bytes.");
        }

        if (buffer.IsEmpty)
        {
            return;
        }

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfFaulted();
            if (_hasWritten)
            {
                var wait = _options.MinFrameInterval - _time.GetElapsedTime(_lastWriteEnd);
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, _time, cancellationToken).ConfigureAwait(false);
                }
            }

            ObjectDisposedException.ThrowIf(_disposed, this);
            ThrowIfFaulted();

            // Copy: the caller may reuse its buffer, and the blocking write runs on the thread pool.
            var frame = buffer.ToArray();
            try
            {
                await Task.Run(() => _port.Write(frame, 0, frame.Length), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Fault(ex);
                throw CreateFaultException(ex);
            }
            finally
            {
                _lastWriteEnd = _time.GetTimestamp();
                _hasWritten = true;
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <inheritdoc/>
    /// <exception cref="IOException">The port failed; thrown once the bytes received before the fault are read.</exception>
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (_disposed || buffer.IsEmpty)
        {
            return 0;
        }

        while (_chunk is null)
        {
            if (_incoming.Reader.TryRead(out var next))
            {
                _chunk = next;
                _chunkOffset = 0;
                break;
            }

            if (!await _incoming.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (_disposed)
                {
                    return 0;
                }

                ThrowIfFaulted();
                return 0;
            }
        }

        if (_disposed)
        {
            return 0;
        }

        var count = Math.Min(buffer.Length, _chunk.Length - _chunkOffset);
        _chunk.AsSpan(_chunkOffset, count).CopyTo(buffer.Span);
        _chunkOffset += count;
        if (_chunkOffset == _chunk.Length)
        {
            _chunk = null;
        }

        return count;
    }

    /// <summary>Stop the reader thread and close the port. Closing drops DTR and RTS together.</summary>
    /// <returns>A task that completes when the port is closed and the reader thread has stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stopping = true;
        CloseQuietly(_port);
        await _reader.ConfigureAwait(false);
        _incoming.Writer.TryComplete();
        _port.Dispose();

        // _writeGate is not disposed: a write that is still finishing releases it after this point.
    }

    private void ReadLoop()
    {
        var buffer = new byte[4096];
        try
        {
            while (!_stopping)
            {
                int read;
                try
                {
                    read = _port.Read(buffer, 0, buffer.Length);
                }
                catch (TimeoutException)
                {
                    continue;
                }

                if (read > 0)
                {
                    _incoming.Writer.TryWrite(buffer.AsSpan(0, read).ToArray());
                }
            }
        }
        catch (Exception ex) when (!_stopping)
        {
            Fault(ex);
        }
        catch (Exception)
        {
            // Closing the port during dispose makes the blocked read throw; that is the normal stop path.
        }
        finally
        {
            _incoming.Writer.TryComplete();
        }
    }

    private void Fault(Exception ex)
    {
        Interlocked.CompareExchange(ref _fault, ex, null);
        _incoming.Writer.TryComplete();
    }

    private void ThrowIfFaulted()
    {
        if (Volatile.Read(ref _fault) is { } fault)
        {
            throw CreateFaultException(fault);
        }
    }

    private IOException CreateFaultException(Exception fault) =>
        new($"The serial port {_options.DevicePath} failed: {fault.Message}", fault);

    private static IOException ToOpenFailure(SerialTransportOptions options, Exception ex) =>
        ex as IOException ?? new IOException($"Cannot open the serial port {options.DevicePath}: {ex.Message}", ex);

    private static void CloseQuietly(ISerialPortAdapter port)
    {
        try
        {
            port.Close();
        }
        catch (Exception)
        {
            // Best effort: the port is being abandoned.
        }
    }
}
