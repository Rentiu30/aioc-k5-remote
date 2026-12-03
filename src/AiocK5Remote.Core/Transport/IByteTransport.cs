// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Transport;

/// <summary>A bidirectional byte stream to a radio, such as the AIOC virtual serial port.</summary>
public interface IByteTransport : IAsyncDisposable
{
    /// <summary>Write bytes to the peer.</summary>
    /// <param name="buffer">Bytes to send.</param>
    /// <param name="cancellationToken">Token that cancels the write.</param>
    /// <returns>A task that completes when the bytes are handed to the transport.</returns>
    ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken);

    /// <summary>Read bytes from the peer.</summary>
    /// <param name="buffer">Destination buffer.</param>
    /// <param name="cancellationToken">Token that cancels the read.</param>
    /// <returns>Number of bytes read (at most <c>buffer.Length</c>); 0 when the transport is closed.</returns>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);
}
