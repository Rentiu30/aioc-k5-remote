// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using System.Threading.Channels;

namespace AiocK5Remote.Core.Transport;

/// <summary>Creates in-memory connected transport pairs for simulators and tests.</summary>
public static class LoopbackTransport
{
    /// <summary>Create two connected transports: bytes written to one are read from the other.</summary>
    /// <returns>The two ends. Disposing one end makes reads on the other return 0 once drained.</returns>
    public static (IByteTransport A, IByteTransport B) CreatePair()
    {
        var aToB = CreateChannel();
        var bToA = CreateChannel();
        return (new Endpoint(bToA.Reader, aToB.Writer), new Endpoint(aToB.Reader, bToA.Writer));
    }

    private static Channel<byte[]> CreateChannel() =>
        Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private sealed class Endpoint(ChannelReader<byte[]> incoming, ChannelWriter<byte[]> outgoing) : IByteTransport
    {
        private byte[]? _chunk;
        private int _chunkOffset;
        private bool _disposed;

        public async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (buffer.IsEmpty)
            {
                return;
            }

            // Copy: the caller may reuse its buffer after the write returns.
            await outgoing.WriteAsync(buffer.ToArray(), cancellationToken).ConfigureAwait(false);
        }

        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (buffer.IsEmpty)
            {
                return 0;
            }

            while (_chunk is null)
            {
                if (!await incoming.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return 0;
                }

                if (incoming.TryRead(out var next))
                {
                    _chunk = next;
                    _chunkOffset = 0;
                }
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

        public ValueTask DisposeAsync()
        {
            _disposed = true;
            outgoing.TryComplete();
            return ValueTask.CompletedTask;
        }
    }
}
