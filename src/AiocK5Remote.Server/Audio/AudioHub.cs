// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Buffers.Binary;
using System.Threading.Channels;
using AiocK5Remote.Core.Audio;

namespace AiocK5Remote.Server.Audio;

/// <summary>
/// Shares one receive audio capture among all listeners. The first subscriber starts the capture
/// (48 kHz → <see cref="PcmDecimator"/> → 16 kHz → 320-sample frames); the last unsubscribe stops it and disposes the
/// endpoint. Each subscriber has its own queue of 25 frames (500 ms) that drops the oldest frame when it falls behind.
/// </summary>
internal sealed class AudioHub : IAsyncDisposable
{
    /// <summary>The frames each subscriber may queue.</summary>
    public const int SubscriberCapacity = 25;

    private const int ReadBytes = 1920;

    private readonly ICaptureEndpointFactory _factory;
    private readonly ILogger<AudioHub> _logger;
    private readonly Lock _gate = new();
    private readonly List<Subscription> _subscribers = [];
    private CancellationTokenSource? _captureStop;
    private Task _capture = Task.CompletedTask;
    private bool _disposed;

    /// <summary>Create the hub.</summary>
    /// <param name="factory">Creates the capture endpoint on demand.</param>
    /// <param name="logger">Logger.</param>
    public AudioHub(ICaptureEndpointFactory factory, ILogger<AudioHub> logger)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(logger);
        _factory = factory;
        _logger = logger;
    }

    /// <summary>Gets a value indicating whether a capture runs.</summary>
    internal bool IsCapturing
    {
        get
        {
            lock (_gate)
            {
                return _captureStop is not null;
            }
        }
    }

    /// <summary>Subscribe to the receive audio; dispose the subscription to leave.</summary>
    /// <returns>The subscription with its frame reader.</returns>
    /// <exception cref="ObjectDisposedException">The hub was disposed.</exception>
    public Subscription Subscribe()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var subscription = new Subscription(this);
            _subscribers.Add(subscription);
            if (_captureStop is null)
            {
                _captureStop = new CancellationTokenSource();
                var previous = _capture;
                var stop = _captureStop.Token;
                _capture = Task.Run(() => CaptureAsync(previous, stop), CancellationToken.None);
            }

            return subscription;
        }
    }

    /// <summary>Stop the capture and complete every subscription.</summary>
    /// <returns>A task that completes when the capture has stopped.</returns>
    public async ValueTask DisposeAsync()
    {
        Task capture;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (var subscriber in _subscribers)
            {
                subscriber.Complete();
            }

            _subscribers.Clear();
            capture = StopCaptureLocked();
        }

        await capture.ConfigureAwait(false);
    }

    private async Task UnsubscribeAsync(Subscription subscription)
    {
        Task capture;
        lock (_gate)
        {
            if (!_subscribers.Remove(subscription))
            {
                return;
            }

            subscription.Complete();
            if (_subscribers.Count > 0)
            {
                return;
            }

            capture = StopCaptureLocked();
        }

        await capture.ConfigureAwait(false);
    }

    private Task StopCaptureLocked()
    {
        if (_captureStop is { } stop)
        {
            stop.Cancel();
            _captureStop = null;
        }

        return _capture;
    }

    private async Task CaptureAsync(Task previous, CancellationToken stop)
    {
        // A new run starts only after the previous one has closed its device.
        await previous.ConfigureAwait(false);
        if (stop.IsCancellationRequested)
        {
            return;
        }

        IAudioCaptureEndpoint endpoint;
        try
        {
            endpoint = _factory.Create();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Starting the receive audio capture failed.");
            return;
        }

        _logger.LogInformation("Receive audio capture started ({Endpoint}).", endpoint.Id);
        try
        {
            await PumpAsync(endpoint, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The last listener left.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The receive audio capture failed.");
        }
        finally
        {
            await endpoint.DisposeAsync().ConfigureAwait(false);
            _logger.LogInformation("Receive audio capture stopped ({Endpoint}).", endpoint.Id);
        }
    }

    private async Task PumpAsync(IAudioCaptureEndpoint endpoint, CancellationToken stop)
    {
        var decimator = new PcmDecimator();
        var assembler = new PcmFrameAssembler(AudioFrame.Samples);
        var bytes = new byte[ReadBytes + 1];
        var samples = new short[ReadBytes / 2];
        var decimated = new short[decimator.GetOutputLength(samples.Length) + PcmDecimator.Factor];
        var carried = 0;
        uint sequence = 0;
        while (!stop.IsCancellationRequested)
        {
            var read = await endpoint.ReadAsync(bytes.AsMemory(carried, ReadBytes), stop).ConfigureAwait(false);
            if (read == 0)
            {
                _logger.LogWarning("The receive audio endpoint {Endpoint} closed.", endpoint.Id);
                return;
            }

            // Keep an odd trailing byte for the next read: samples are two bytes.
            var total = carried + read;
            var count = total / 2;
            for (var i = 0; i < count; i++)
            {
                samples[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i * 2));
            }

            carried = total - (count * 2);
            if (carried == 1)
            {
                bytes[0] = bytes[total - 1];
            }

            var produced = decimator.Process(samples.AsSpan(0, count), decimated);
            foreach (var frame in assembler.Append(decimated.AsSpan(0, produced)))
            {
                var pcm = new byte[AudioFrame.Bytes];
                for (var i = 0; i < frame.Length; i++)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), frame[i]);
                }

                Publish(new AudioFrame(sequence++, pcm));
            }
        }
    }

    private void Publish(AudioFrame frame)
    {
        lock (_gate)
        {
            foreach (var subscriber in _subscribers)
            {
                subscriber.Offer(frame);
            }
        }
    }

    /// <summary>One listener's frame queue.</summary>
    internal sealed class Subscription : IAsyncDisposable
    {
        private readonly AudioHub _hub;
        private readonly Channel<AudioFrame> _frames = Channel.CreateBounded<AudioFrame>(
            new BoundedChannelOptions(SubscriberCapacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = true,
            });

        /// <summary>Create a subscription.</summary>
        /// <param name="hub">The owning hub.</param>
        internal Subscription(AudioHub hub) => _hub = hub;

        /// <summary>Gets the frames; completed when the subscription ends.</summary>
        public ChannelReader<AudioFrame> Reader => _frames.Reader;

        /// <summary>Leave the hub (the last one stops the capture).</summary>
        /// <returns>A task that completes when the capture has stopped, if this was the last listener.</returns>
        public ValueTask DisposeAsync() => new(_hub.UnsubscribeAsync(this));

        internal void Offer(AudioFrame frame) => _frames.Writer.TryWrite(frame);

        internal void Complete() => _frames.Writer.TryComplete();
    }
}
