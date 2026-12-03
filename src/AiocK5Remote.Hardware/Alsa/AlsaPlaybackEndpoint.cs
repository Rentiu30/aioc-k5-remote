// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Buffers;
using System.Threading.Channels;
using AiocK5Remote.Core.Audio;

namespace AiocK5Remote.Hardware.Alsa;

/// <summary>
/// Plays PCM to the AIOC sound card (the radio's microphone input) through libasound2 (16-bit signed little-endian,
/// interleaved).
/// </summary>
/// <remarks>
/// <para>
/// The server creates this endpoint only for a keyed transmission (the TX audio gate in AiocK5Remote.Server) and disposes it
/// when the <c>TxGuard</c> lease ends, so the AIOC TX audio line stays silent otherwise and radio-side VOX cannot be
/// triggered through aioc-k5-remote.
/// </para>
/// <para>
/// <see cref="WriteAsync"/> queues the bytes in a bounded queue that drops the oldest buffer when full. A worker thread
/// opens the device on first use and writes at most one period per <c>snd_pcm_writei</c> call. An underrun is
/// recovered in place; an unplugged or failing device is closed and reopened with a doubling back-off.
/// </para>
/// </remarks>
public sealed class AlsaPlaybackEndpoint : IAudioPlaybackEndpoint
{
    private const int MaxRetriesPerPeriod = 3;

    private readonly AlsaDeviceOptions _options;
    private readonly IAlsaPcm _pcm;
    private readonly AlsaDeviceConnection _connection;
    private readonly Channel<AudioChunk> _queue;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private volatile bool _disposed;

    /// <summary>Create the endpoint for <see cref="AlsaDeviceOptions.PlaybackDevice"/>. The device opens on the first write.</summary>
    /// <param name="options">Device settings.</param>
    /// <param name="timeProvider">Time source for the reopen back-off; <see langword="null"/> uses the system clock.</param>
    public AlsaPlaybackEndpoint(AlsaDeviceOptions options, TimeProvider? timeProvider = null)
        : this(options, timeProvider, new NativeAlsaPcm())
    {
    }

    internal AlsaPlaybackEndpoint(AlsaDeviceOptions options, TimeProvider? timeProvider, IAlsaPcm pcm)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(pcm);
        options.Validate();
        _options = options;
        _pcm = pcm;
        Id = options.PlaybackDevice;
        Format = new AudioFormat(options.SampleRate, options.Channels, 16);
        _queue = Channel.CreateBounded<AudioChunk>(
            new BoundedChannelOptions(options.QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            },
            static dropped => dropped.Return());
        _connection = new AlsaDeviceConnection(
            pcm,
            new AlsaOpenRequest(
                Id, AlsaDirection.Playback, AlsaNative.FormatS16Le, options.SampleRate, options.Channels,
                options.LatencyMicroseconds),
            options,
            timeProvider ?? TimeProvider.System,
            _stop.Token);
        _worker = Task.Factory.StartNew(
            Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <inheritdoc/>
    public string Id { get; }

    /// <inheritdoc/>
    public AudioFormat Format { get; }

    /// <summary>Gets the most recent device error (open failure, unplug, missing libasound), or <see langword="null"/>.</summary>
    public string? LastError => _connection.LastError;

    internal bool IsWorkerRunning => !_worker.IsCompleted;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The buffer does not hold whole frames.</exception>
    public ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (buffer.Length % _options.BytesPerFrame != 0)
        {
            throw new ArgumentException($"The buffer must hold whole frames of {_options.BytesPerFrame} bytes.", nameof(buffer));
        }

        if (buffer.IsEmpty)
        {
            return ValueTask.CompletedTask;
        }

        var rented = ArrayPool<byte>.Shared.Rent(buffer.Length);
        buffer.Span.CopyTo(rented);
        if (!_queue.Writer.TryWrite(new AudioChunk(rented, buffer.Length)))
        {
            ArrayPool<byte>.Shared.Return(rented);
            throw new ObjectDisposedException(GetType().FullName);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Stop the worker thread, drop queued audio and close the device.</summary>
    /// <returns>A task that completes when the worker has stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _queue.Writer.TryComplete();
        await _stop.CancelAsync().ConfigureAwait(false);
        await _worker.ConfigureAwait(false);
        while (_queue.Reader.TryRead(out var chunk))
        {
            chunk.Return();
        }

        _stop.Dispose();
    }

    private void Run()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                bool more;
                try
                {
                    more = _queue.Reader.WaitToReadAsync(_stop.Token).AsTask().GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (!more)
                {
                    break;
                }

                if (!_queue.Reader.TryRead(out var chunk))
                {
                    continue;
                }

                try
                {
                    Play(chunk);
                }
                catch (Exception ex)
                {
                    _connection.Fail($"playback on {Id} failed: {ex.Message}");
                }
                finally
                {
                    chunk.Return();
                }
            }
        }
        finally
        {
            _connection.Close();
        }
    }

    private void Play(AudioChunk chunk)
    {
        var bytesPerFrame = _options.BytesPerFrame;
        var remaining = chunk.Length / bytesPerFrame;
        var offset = 0;
        var retries = 0;
        while (remaining > 0 && !_stop.IsCancellationRequested)
        {
            if (!_connection.EnsureOpen())
            {
                return;
            }

            var frames = Math.Min(remaining, _options.PeriodFrames);
            var written = _pcm.Write(chunk.Buffer.AsSpan(offset * bytesPerFrame, frames * bytesPerFrame), frames);
            if (written < 0)
            {
                // An underrun is recovered and the same period is written again (a few times at most); a device
                // failure drops the rest of the buffer.
                _connection.HandleError(written, "write");
                if (!_connection.IsOpen || ++retries > MaxRetriesPerPeriod)
                {
                    return;
                }

                continue;
            }

            retries = 0;

            if (written == 0)
            {
                return;
            }

            offset += written;
            remaining -= written;
        }
    }
}
