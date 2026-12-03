// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
namespace AiocK5Remote.Core.Audio;

/// <summary>
/// Streaming 48 kHz to 16 kHz decimator (factor 3) for mono 16-bit PCM. The anti-alias filter is a 63-tap
/// Blackman-windowed sinc low-pass with its cutoff at 7 kHz, normalised to a DC gain of 1. The filter history is
/// kept across calls, so splitting the input into chunks of any size gives the same output as one call.
/// </summary>
public sealed class PcmDecimator
{
    /// <summary>Decimation factor (48 kHz in, 16 kHz out).</summary>
    public const int Factor = 3;

    /// <summary>Number of filter taps.</summary>
    public const int TapCount = 63;

    private const double InputRate = 48_000;
    private const double Cutoff = 7_000;

    private static readonly double[] Taps = CreateTaps();

    // Each sample is stored twice (at i and i + TapCount), so the newest TapCount samples are always contiguous.
    private readonly double[] _delay = new double[TapCount * 2];
    private int _position;
    private int _phase;

    /// <summary>Gets a copy of the filter coefficients.</summary>
    internal static double[] Coefficients => (double[])Taps.Clone();

    /// <summary>Get the number of output samples the next <see cref="Process"/> call produces for an input length.</summary>
    /// <param name="inputLength">Number of 48 kHz input samples.</param>
    /// <returns>Number of 16 kHz output samples.</returns>
    public int GetOutputLength(int inputLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inputLength);
        return (_phase + inputLength) / Factor;
    }

    /// <summary>Filter and decimate a block of 48 kHz samples.</summary>
    /// <param name="input48k">Input samples at 48 kHz.</param>
    /// <param name="output16k">Destination; must hold at least <see cref="GetOutputLength"/> samples.</param>
    /// <returns>Number of samples written to <paramref name="output16k"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="output16k"/> is too small.</exception>
    public int Process(ReadOnlySpan<short> input48k, Span<short> output16k)
    {
        var needed = GetOutputLength(input48k.Length);
        if (output16k.Length < needed)
        {
            throw new ArgumentException($"The output needs room for {needed} samples.", nameof(output16k));
        }

        var written = 0;
        foreach (var sample in input48k)
        {
            _delay[_position] = sample;
            _delay[_position + TapCount] = sample;
            _position = (_position + 1) % TapCount;
            if (++_phase < Factor)
            {
                continue;
            }

            _phase = 0;

            // _delay[_position .. _position + TapCount) holds the newest TapCount samples, oldest first. The taps are
            // symmetric, so this convolution needs no reversal.
            var window = _delay.AsSpan(_position, TapCount);
            var acc = 0.0;
            for (var k = 0; k < TapCount; k++)
            {
                acc += Taps[k] * window[k];
            }

            output16k[written++] = Saturate(acc);
        }

        return written;
    }

    /// <summary>Clear the filter history.</summary>
    public void Reset()
    {
        Array.Clear(_delay);
        _position = 0;
        _phase = 0;
    }

    private static short Saturate(double value)
    {
        var rounded = Math.Round(value, MidpointRounding.AwayFromZero);
        return rounded >= short.MaxValue ? short.MaxValue
            : rounded <= short.MinValue ? short.MinValue
            : (short)rounded;
    }

    private static double[] CreateTaps()
    {
        var taps = new double[TapCount];
        var fc = Cutoff / InputRate; // normalised cutoff (cycles per sample)
        var middle = (TapCount - 1) / 2.0;
        var sum = 0.0;
        for (var n = 0; n < TapCount; n++)
        {
            var x = n - middle;
            var sinc = x == 0 ? 2 * fc : Math.Sin(2 * Math.PI * fc * x) / (Math.PI * x);
            var window = 0.42
                - (0.5 * Math.Cos(2 * Math.PI * n / (TapCount - 1)))
                + (0.08 * Math.Cos(4 * Math.PI * n / (TapCount - 1)));
            taps[n] = sinc * window;
            sum += taps[n];
        }

        for (var n = 0; n < TapCount; n++)
        {
            taps[n] /= sum;
        }

        return taps;
    }
}
