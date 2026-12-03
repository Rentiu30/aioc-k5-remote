// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Audio;

/// <summary>An audio sink, such as the AIOC sound card feeding the radio's microphone input.</summary>
public interface IAudioPlaybackEndpoint : IAsyncDisposable
{
    /// <summary>Gets the identifier of the endpoint (for example an ALSA device name).</summary>
    string Id { get; }

    /// <summary>Gets the PCM format the endpoint expects.</summary>
    AudioFormat Format { get; }

    /// <summary>Write PCM bytes for playback.</summary>
    /// <param name="buffer">Bytes to play, in <see cref="Format"/>.</param>
    /// <param name="cancellationToken">Token that cancels the write.</param>
    /// <returns>A task that completes when the bytes are queued.</returns>
    ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken);
}
