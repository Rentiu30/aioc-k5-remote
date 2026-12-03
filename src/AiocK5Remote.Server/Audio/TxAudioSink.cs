// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Runtime.InteropServices;
using AiocK5Remote.Core.Audio;
using AiocK5Remote.Core.Safety;
using AiocK5Remote.Server.Tx;

namespace AiocK5Remote.Server.Audio;

/// <summary>
/// The TX audio gate: a 16 kHz frame from a page is forwarded to the radio's microphone input only while that page
/// holds the active TX lease; everything else is discarded, so aioc-k5-remote audio can never trigger radio-side VOX.
/// </summary>
/// <remarks>
/// Forwarded frames are upsampled to 48 kHz (<see cref="PcmInterpolator"/>) and written to a playback endpoint created
/// on the first forwarded frame of a lease and disposed (device closed, queued audio dropped) when the lease ends.
/// </remarks>
internal sealed class TxAudioSink : IAsyncDisposable
{
    private readonly TxCoordinator _coordinator;
    private readonly TxGuard _guard;
    private readonly IPlaybackEndpointFactory _factory;
    private readonly ILogger<TxAudioSink> _logger;
    private readonly SemaphoreSlim _io = new(1, 1);
    private readonly PcmInterpolator _interpolator = new();
    private readonly short[] _input = new short[AudioFrame.Samples];
    private readonly short[] _output = new short[AudioFrame.Samples * PcmInterpolator.Factor];
    private readonly Lock _pendingGate = new();
    private IAudioPlaybackEndpoint? _endpoint;
    private Guid? _endpointLease;
    private Task _pendingClose = Task.CompletedTask;
    private long _forwarded;
    private long _discarded;
    private long _bytesWritten;

    /// <summary>Create the sink.</summary>
    /// <param name="coordinator">Says which page holds the lease.</param>
    /// <param name="guard">The TX guard (lease end).</param>
    /// <param name="factory">Creates the playback endpoint.</param>
    /// <param name="logger">Logger.</param>
    public TxAudioSink(TxCoordinator coordinator, TxGuard guard, IPlaybackEndpointFactory factory, ILogger<TxAudioSink> logger)
    {
        ArgumentNullException.ThrowIfNull(coordinator);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(logger);
        _coordinator = coordinator;
        _guard = guard;
        _factory = factory;
        _logger = logger;
        _guard.LeaseEnded += OnLeaseEnded;
    }

    /// <summary>Gets how many frames were forwarded to the radio.</summary>
    internal long ForwardedFrames => Interlocked.Read(ref _forwarded);

    /// <summary>Gets how many frames were discarded (no lease, wrong page).</summary>
    internal long DiscardedFrames => Interlocked.Read(ref _discarded);

    /// <summary>Gets how many 48 kHz bytes were written to playback endpoints.</summary>
    internal long BytesWritten => Interlocked.Read(ref _bytesWritten);

    /// <summary>Gets the closing of the last endpoint, for tests.</summary>
    internal Task PendingClose
    {
        get
        {
            lock (_pendingGate)
            {
                return _pendingClose;
            }
        }
    }

    /// <summary>Forward or discard one frame.</summary>
    /// <param name="connectionId">The page that sent it.</param>
    /// <param name="pcm">640 bytes: 320 samples of 16 kHz mono s16le.</param>
    /// <param name="cancellationToken">Cancels waiting for the gate.</param>
    /// <returns><see langword="true"/> when forwarded.</returns>
    public async Task<bool> AcceptAsync(string connectionId, ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connectionId);
        if (pcm.Length != AudioFrame.Bytes)
        {
            throw new ArgumentException($"A TX frame has {AudioFrame.Bytes} bytes.", nameof(pcm));
        }

        if (!_coordinator.HoldsActiveLease(connectionId, out var lease))
        {
            Interlocked.Increment(ref _discarded);
            return false;
        }

        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Re-check inside the gate: the lease may have ended while waiting (its close then runs after this).
            if (!_guard.IsActive(lease!))
            {
                Interlocked.Increment(ref _discarded);
                return false;
            }

            if (_endpoint is null || _endpointLease != lease!.Id)
            {
                if (_endpoint is { } stale)
                {
                    await CloseQuietlyAsync(stale).ConfigureAwait(false);
                }

                _endpoint = _factory.Create();
                _endpointLease = lease!.Id;
                _interpolator.Reset();
            }

            MemoryMarshal.Cast<byte, short>(pcm.Span).CopyTo(_input);
            if (!BitConverter.IsLittleEndian)
            {
                for (int i = 0; i < _input.Length; i++)
                {
                    _input[i] = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(_input[i]);
                }
            }

            int samples = _interpolator.Process(_input, _output);
            var bytes = MemoryMarshal.AsBytes(_output.AsSpan(0, samples)).ToArray();
            await _endpoint.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            Interlocked.Add(ref _bytesWritten, bytes.Length);
            Interlocked.Increment(ref _forwarded);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Writing TX audio failed.");
            Interlocked.Increment(ref _discarded);
            return false;
        }
        finally
        {
            _io.Release();
        }
    }

    /// <summary>Stop observing the guard and close the endpoint.</summary>
    /// <returns>A task that completes when closed.</returns>
    public async ValueTask DisposeAsync()
    {
        _guard.LeaseEnded -= OnLeaseEnded;
        await _io.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_endpoint is { } endpoint)
            {
                _endpoint = null;
                _endpointLease = null;
                await CloseQuietlyAsync(endpoint).ConfigureAwait(false);
            }
        }
        finally
        {
            _io.Release();
        }

        await PendingClose.ConfigureAwait(false);
    }

    private void OnLeaseEnded(object? sender, TxLeaseEnded ended)
    {
        var close = CloseForLeaseAsync(ended.Lease.Id);
        lock (_pendingGate)
        {
            _pendingClose = _pendingClose.IsCompleted ? close : Task.WhenAll(_pendingClose, close);
        }
    }

    private async Task CloseForLeaseAsync(Guid leaseId)
    {
        await Task.Yield();
        await _io.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_endpoint is { } endpoint && _endpointLease == leaseId)
            {
                _endpoint = null;
                _endpointLease = null;
                await CloseQuietlyAsync(endpoint).ConfigureAwait(false);
            }
        }
        finally
        {
            _io.Release();
        }
    }

    private async Task CloseQuietlyAsync(IAudioPlaybackEndpoint endpoint)
    {
        try
        {
            await endpoint.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Closing the TX audio device failed.");
        }
    }
}
