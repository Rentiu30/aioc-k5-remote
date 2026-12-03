// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Audio;

/// <summary>An audio source, such as the AIOC sound card capturing the radio's receive audio.</summary>
public interface IAudioCaptureEndpoint : IAsyncDisposable
{
    /// <summary>Gets the identifier of the endpoint (for example an ALSA device name).</summary>
    string Id { get; }

    /// <summary>Gets the PCM format of the captured audio.</summary>
    AudioFormat Format { get; }

    /// <summary>Read captured PCM bytes.</summary>
    /// <param name="buffer">Destination buffer.</param>
    /// <param name="cancellationToken">Token that cancels the read.</param>
    /// <returns>Number of bytes read; 0 when the endpoint is closed.</returns>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);
}
