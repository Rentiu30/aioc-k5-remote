// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
using System.Buffers.Binary;
using AiocK5Remote.Core.Audio;

namespace AiocK5Remote.Server.Audio;

/// <summary>
/// A synthetic capture source: 48 kHz mono 16-bit little-endian, one 20 ms period (960 samples) per tick of a
/// <see cref="TimeProvider"/> timer. Single reader.
/// </summary>
internal abstract class GeneratedCaptureEndpoint : IAudioCaptureEndpoint
{
    /// <summary>The sample rate.</summary>
    public const int SampleRate = 48_000;

    /// <summary>The samples per period.</summary>
    public const int PeriodSamples = 960;

    /// <summary>The period length.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromMilliseconds(20);

    private readonly PeriodicTimer _timer;
    private readonly short[] _samples = new short[PeriodSamples];
    private readonly byte[] _period = new byte[PeriodSamples * 2];
    private int _offset = PeriodSamples * 2;
    private bool _disposed;

    /// <summary>Create the endpoint.</summary>
    /// <param name="id">Endpoint identifier.</param>
    /// <param name="time">Clock that paces the periods.</param>
    protected GeneratedCaptureEndpoint(string id, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        Id = id;
        _timer = new PeriodicTimer(Period, time);
    }

    /// <inheritdoc />
    public string Id { get; }

    /// <inheritdoc />
    public AudioFormat Format { get; } = new(SampleRate, 1, 16);

    /// <inheritdoc />
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (_disposed || buffer.IsEmpty)
        {
            return 0;
        }

        if (_offset == _period.Length)
        {
            if (!await _timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }

            Fill(_samples);
            for (var i = 0; i < _samples.Length; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(_period.AsSpan(i * 2), _samples[i]);
            }

            _offset = 0;
        }

        var count = Math.Min(buffer.Length, _period.Length - _offset);
        _period.AsSpan(_offset, count).CopyTo(buffer.Span);
        _offset += count;
        return count;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _disposed = true;
        _timer.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>Produce the next period.</summary>
    /// <param name="samples">Receives <see cref="PeriodSamples"/> samples.</param>
    protected abstract void Fill(Span<short> samples);
}

/// <summary>Generated silence.</summary>
internal sealed class SilenceCaptureEndpoint(TimeProvider time) : GeneratedCaptureEndpoint("silence", time)
{
    /// <inheritdoc />
    protected override void Fill(Span<short> samples) => samples.Clear();
}

/// <summary>A generated 1 kHz sine tone with amplitude 8000.</summary>
internal sealed class ToneCaptureEndpoint(TimeProvider time) : GeneratedCaptureEndpoint("tone", time)
{
    /// <summary>The tone frequency in Hz.</summary>
    public const double Frequency = 1000;

    /// <summary>The peak amplitude.</summary>
    public const double Amplitude = 8000;

    private long _sample;

    /// <inheritdoc />
    protected override void Fill(Span<short> samples)
    {
        for (var i = 0; i < samples.Length; i++, _sample++)
        {
            // 48 samples per cycle: the index wraps without phase error.
            samples[i] = (short)Math.Round(Amplitude * Math.Sin(2 * Math.PI * Frequency * (_sample % 48) / SampleRate));
        }
    }
}
