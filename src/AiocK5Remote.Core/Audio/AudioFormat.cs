// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

namespace AiocK5Remote.Core.Audio;

/// <summary>PCM format of an audio endpoint.</summary>
/// <param name="SampleRate">Samples per second (for example 48000).</param>
/// <param name="Channels">Number of interleaved channels.</param>
/// <param name="BitsPerSample">Bits per sample (for example 16).</param>
public sealed record AudioFormat(int SampleRate, int Channels, int BitsPerSample);
