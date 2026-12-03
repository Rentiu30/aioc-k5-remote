// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

using AiocK5Remote.Core.Audio;

namespace AiocK5Remote.Server.Audio;

/// <summary>A playback endpoint that discards everything (the <c>silence</c> and <c>tone</c> audio backends).</summary>
internal sealed class DiscardingPlaybackEndpoint : IAudioPlaybackEndpoint
{
    /// <inheritdoc />
    public string Id => "discard";

    /// <inheritdoc />
    public AudioFormat Format { get; } = new(48_000, 1, 16);

    /// <inheritdoc />
    public ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
