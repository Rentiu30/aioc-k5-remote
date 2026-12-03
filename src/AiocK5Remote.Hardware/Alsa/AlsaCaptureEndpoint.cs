// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Buffers;
using System.Threading.Channels;
using AiocK5Remote.Core.Audio;

namespace AiocK5Remote.Hardware.Alsa;

/// <summary>
/// Captures the radio's receive audio from the AIOC sound card through libasound2 (16-bit signed little-endian,
/// interleaved). The device is opened by name, so a changing card index does not matter.
/// </summary>
/// <remarks>
/// A dedicated worker thread reads one period at a time into a bounded queue that drops the oldest period when the
/// caller falls behind. An overrun is recovered in place. An unplugged or failing device is closed and reopened with a
/// doubling back-off (<see cref="AlsaDeviceOptions.ReopenInitialDelay"/> to <see cref="AlsaDeviceOptions.ReopenMaxDelay"/>);
/// <see cref="ReadAsync"/> keeps waiting meanwhile. A missing libasound (for example on Windows) is handled the same
/// way and reported in <see cref="LastError"/>.
/// </remarks>
public sealed class AlsaCaptureEndpoint : IAudioCaptureEndpoint
{
    private const int WaitTimeoutMilliseconds = 100;

    private readonly AlsaDeviceOptions _options;
    private readonly IAlsaPcm _pcm;
    private readonly AlsaDeviceConnection _connection;
    private readonly Channel<AudioChunk> _queue;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private AudioChunk _current;
    private bool _hasCurrent;
    private int _currentOffset;
    private volatile bool _disposed;

    /// <summary>Start capturing from <see cref="AlsaDeviceOptions.CaptureDevice"/>.</summary>
    /// <param name="options">Device settings.</param>
    /// <param name="timeProvider">Time source for the reopen back-off; <see langword="null"/> uses the system clock.</param>
    public AlsaCaptureEndpoint(AlsaDeviceOptions options, TimeProvider? timeProvider = null)
        : this(options, timeProvider, new NativeAlsaPcm())
    {
    }

    internal AlsaCaptureEndpoint(AlsaDeviceOptions options, TimeProvider? timeProvider, IAlsaPcm pcm)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(pcm);
        options.Validate();
        _options = options;
        _pcm = pcm;
        Id = options.CaptureDevice;
        Format = new AudioFormat(options.SampleRate, options.Channels, 16);
        _queue = Channel.CreateBounded<AudioChunk>(
            new BoundedChannelOptions(options.QueueCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = true,
            },
            static dropped => dropped.Return());
        _connection = new AlsaDeviceConnection(
            pcm,
            new AlsaOpenRequest(
                Id, AlsaDirection.Capture, AlsaNative.FormatS16Le, options.SampleRate, options.Channels,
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
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (_disposed || buffer.IsEmpty)
        {
            return 0;
        }

        while (!_hasCurrent)
        {
            if (_queue.Reader.TryRead(out var next))
            {
                _current = next;
                _currentOffset = 0;
                _hasCurrent = true;
                break;
            }

            if (!await _queue.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }
        }

        if (_disposed)
        {
            return 0;
        }

        var count = Math.Min(buffer.Length, _current.Length - _currentOffset);
        _current.Buffer.AsSpan(_currentOffset, count).CopyTo(buffer.Span);
        _currentOffset += count;
        if (_currentOffset == _current.Length)
        {
            _current.Return();
            _hasCurrent = false;
        }

        return count;
    }

    /// <summary>Stop the worker thread and close the device.</summary>
    /// <returns>A task that completes when the worker has stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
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
        var periodBytes = _options.PeriodFrames * _options.BytesPerFrame;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    if (!_connection.EnsureOpen())
                    {
                        break;
                    }

                    // Short waits keep the thread responsive to dispose.
                    var ready = _pcm.Wait(WaitTimeoutMilliseconds);
                    if (_stop.IsCancellationRequested)
                    {
                        break;
                    }

                    if (ready == 0)
                    {
                        continue;
                    }

                    if (ready < 0)
                    {
                        _connection.HandleError(ready, "wait");
                        continue;
                    }

                    ReadPeriod(periodBytes);
                }
                catch (Exception ex)
                {
                    _connection.Fail($"capture on {Id} failed: {ex.Message}");
                }
            }
        }
        finally
        {
            _connection.Close();
            _queue.Writer.TryComplete();
        }
    }

    private void ReadPeriod(int periodBytes)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(periodBytes);
        var queued = false;
        try
        {
            var frames = _pcm.Read(buffer.AsSpan(0, periodBytes), _options.PeriodFrames);
            if (frames < 0)
            {
                _connection.HandleError(frames, "read");
                return;
            }

            if (frames > 0)
            {
                queued = _queue.Writer.TryWrite(new AudioChunk(buffer, frames * _options.BytesPerFrame));
            }
        }
        finally
        {
            if (!queued)
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }
}
