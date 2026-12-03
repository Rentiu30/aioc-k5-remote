// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Audio;

/// <summary>
/// Streaming 16 kHz to 48 kHz interpolator (factor 3) for mono 16-bit PCM, the mirror of <see cref="PcmDecimator"/>.
/// Each input sample is followed by two zeros, and the result is filtered by a 63-tap Blackman-windowed sinc
/// low-pass with its cutoff at 7.2 kHz (at 48 kHz) and a gain of 3, so the DC gain is 1. The filter history is kept
/// across calls, so splitting the input into chunks of any size gives the same output as one call.
/// </summary>
public sealed class PcmInterpolator
{
    /// <summary>Interpolation factor (16 kHz in, 48 kHz out).</summary>
    public const int Factor = 3;

    /// <summary>Number of filter taps.</summary>
    public const int TapCount = 63;

    private const double OutputRate = 48_000;
    private const double Cutoff = 7_200;

    private static readonly double[] Taps = CreateTaps();

    // Each upsampled sample is stored twice (at i and i + TapCount), so the newest TapCount samples are contiguous.
    private readonly double[] _delay = new double[TapCount * 2];
    private int _position;

    /// <summary>Gets a copy of the filter coefficients (including the gain of <see cref="Factor"/>).</summary>
    internal static double[] Coefficients => (double[])Taps.Clone();

    /// <summary>Get the number of output samples a <see cref="Process"/> call produces for an input length.</summary>
    /// <param name="inputLength">Number of 16 kHz input samples.</param>
    /// <returns>Number of 48 kHz output samples.</returns>
    public static int GetOutputLength(int inputLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inputLength);
        return checked(inputLength * Factor);
    }

    /// <summary>Upsample and filter a block of 16 kHz samples.</summary>
    /// <param name="input16k">Input samples at 16 kHz.</param>
    /// <param name="output48k">Destination; must hold at least <see cref="GetOutputLength"/> samples.</param>
    /// <returns>Number of samples written to <paramref name="output48k"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="output48k"/> is too small.</exception>
    public int Process(ReadOnlySpan<short> input16k, Span<short> output48k)
    {
        var needed = GetOutputLength(input16k.Length);
        if (output48k.Length < needed)
        {
            throw new ArgumentException($"The output needs room for {needed} samples.", nameof(output48k));
        }

        var written = 0;
        foreach (var sample in input16k)
        {
            for (var phase = 0; phase < Factor; phase++)
            {
                double value = phase == 0 ? sample : 0;
                _delay[_position] = value;
                _delay[_position + TapCount] = value;
                _position = (_position + 1) % TapCount;

                // The taps are symmetric, so this convolution needs no reversal.
                var window = _delay.AsSpan(_position, TapCount);
                var acc = 0.0;
                for (var k = 0; k < TapCount; k++)
                {
                    acc += Taps[k] * window[k];
                }

                output48k[written++] = Saturate(acc);
            }
        }

        return written;
    }

    /// <summary>Clear the filter history.</summary>
    public void Reset()
    {
        Array.Clear(_delay);
        _position = 0;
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
        var fc = Cutoff / OutputRate; // normalised cutoff (cycles per sample)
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

        // Normalise to a DC gain of 1 and make up for the two inserted zeros.
        for (var n = 0; n < TapCount; n++)
        {
            taps[n] = taps[n] / sum * Factor;
        }

        return taps;
    }
}
