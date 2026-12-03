// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Core.Audio;

/// <summary>
/// Collects mono 16-bit samples into fixed-size frames (default 320 samples = 20 ms at 16 kHz). Samples that do not
/// fill a frame are kept and start the next one.
/// </summary>
public sealed class PcmFrameAssembler
{
    /// <summary>Default frame size: 20 ms at 16 kHz.</summary>
    public const int DefaultFrameSamples = 320;

    private short[] _pending;
    private int _pendingCount;

    /// <summary>Create an assembler.</summary>
    /// <param name="frameSamples">Samples per frame.</param>
    public PcmFrameAssembler(int frameSamples = DefaultFrameSamples)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameSamples);
        FrameSamples = frameSamples;
        _pending = new short[frameSamples];
    }

    /// <summary>Gets the number of samples per frame.</summary>
    public int FrameSamples { get; }

    /// <summary>Gets the number of samples waiting for the next frame.</summary>
    public int PendingSamples => _pendingCount;

    /// <summary>Add samples and return the frames they complete.</summary>
    /// <param name="samples">New samples.</param>
    /// <returns>The completed frames, oldest first (each a new array of <see cref="FrameSamples"/> samples).</returns>
    public IReadOnlyList<short[]> Append(ReadOnlySpan<short> samples)
    {
        List<short[]>? frames = null;
        while (!samples.IsEmpty)
        {
            var take = Math.Min(FrameSamples - _pendingCount, samples.Length);
            samples[..take].CopyTo(_pending.AsSpan(_pendingCount));
            _pendingCount += take;
            samples = samples[take..];
            if (_pendingCount == FrameSamples)
            {
                (frames ??= []).Add(_pending);
                _pending = new short[FrameSamples];
                _pendingCount = 0;
            }
        }

        return frames ?? (IReadOnlyList<short[]>)[];
    }

    /// <summary>Drop the pending samples.</summary>
    public void Reset() => _pendingCount = 0;
}
