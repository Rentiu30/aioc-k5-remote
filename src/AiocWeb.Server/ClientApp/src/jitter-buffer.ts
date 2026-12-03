// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * Adaptive jitter buffer for the /ws/audio receive stream: 20 ms frames of 320 signed 16-bit samples at 16 kHz,
 * each tagged with a sequence number. Pure module (no DOM, no clock): the caller passes arrival times.
 *
 * - Playback starts once the buffered depth reaches the target depth (start 80 ms, clamped to 60..120 ms).
 * - The target follows an EWMA of the arrival jitter (RFC 3550 style): target = clamp(40 + 3 * jitter).
 * - An underrun outputs silence, raises the target by 20 ms and waits for the target depth again.
 * - When the depth exceeds target + 80 ms, the oldest samples are dropped down to the target.
 * - A sequence gap is concealed with silence; a sequence that goes backwards far restarts the stream.
 * - pull() resamples linearly when the output rate is not 16 kHz.
 */

export const INPUT_RATE = 16000;
export const FRAME_SAMPLES = 320;
export const FRAME_MS = 20;
export const MIN_TARGET_MS = 60;
export const MAX_TARGET_MS = 120;
export const START_TARGET_MS = 80;
export const UNDERRUN_STEP_MS = 20;
export const DROP_MARGIN_MS = 80;

/** Frames to conceal at most for one gap; a larger jump restarts the stream instead. */
const MAX_CONCEAL_FRAMES = 25;
/** Late or duplicate frames within this distance are discarded; further back means the sender restarted. */
const LATE_WINDOW_FRAMES = 50;
/** One second of input. */
const CAPACITY = INPUT_RATE;

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value));
}

export class JitterBuffer {
  private readonly ring = new Float32Array(CAPACITY);
  private readIndex = 0;
  private count = 0;
  /** Read position past ring[readIndex], in units of 1 / phaseRate input samples (resampling). */
  private phase = 0;
  private phaseRate = INPUT_RATE;
  private playingState = false;
  private nextSeq: number | null = null;
  private lastTransit: number | null = null;
  /** Smoothed arrival jitter in ms; chosen so that the first target is START_TARGET_MS. */
  private jitter = (START_TARGET_MS - 40) / 3;

  /** Underruns since creation. */
  underruns = 0;
  /** Frames dropped: frames' worth of samples removed from a too-deep buffer, plus late or duplicate frames. */
  drops = 0;
  /** Missing frames replaced with silence. */
  concealed = 0;

  /** The current target depth in ms. */
  get targetMs(): number {
    return clamp(40 + 3 * this.jitter, MIN_TARGET_MS, MAX_TARGET_MS);
  }

  /** The buffered audio in ms. */
  get depthMs(): number {
    return (this.count * 1000) / INPUT_RATE;
  }

  /** Whether the buffer is playing (false while it fills up to the target). */
  get playing(): boolean {
    return this.playingState;
  }

  /**
   * Add one frame.
   * @param seq The frame's sequence number.
   * @param samples The PCM samples (normally 320).
   * @param nowMs The arrival time in ms on any monotonic clock.
   */
  push(seq: number, samples: Int16Array, nowMs: number): void {
    if (this.nextSeq !== null) {
      const delta = seq - this.nextSeq;
      if (delta < 0 && -delta <= LATE_WINDOW_FRAMES) {
        this.drops++;
        return;
      }
      if (delta < 0 || delta > MAX_CONCEAL_FRAMES) {
        this.restart();
      } else if (delta > 0) {
        for (let i = 0; i < delta; i++) {
          this.writeSilence(FRAME_SAMPLES);
        }
        this.concealed += delta;
      }
    }

    this.updateJitter(seq, nowMs);
    this.nextSeq = seq + 1;
    this.write(samples);

    const target = this.targetSamples();
    if (this.count > target + this.msToSamples(DROP_MARGIN_MS)) {
      const excess = this.count - target;
      this.discard(excess);
      this.drops += Math.ceil(excess / FRAME_SAMPLES);
    }
  }

  /**
   * Fill the output with audio, or silence while filling up or on an underrun.
   * @param out The output block (mono, -1..1).
   * @param outRate The output sample rate.
   */
  pull(out: Float32Array, outRate: number): void {
    if (!this.playingState) {
      if (this.count >= this.targetSamples()) {
        this.playingState = true;
        this.phase = 0;
      } else {
        out.fill(0);
        return;
      }
    }

    if (outRate !== this.phaseRate) {
      this.phaseRate = outRate;
      this.phase = 0;
    }

    // The read position is readIndex + phase / outRate; integer maths keeps it exact for any rate.
    for (let i = 0; i < out.length; i++) {
      // Linear interpolation needs the next sample too, except at an exact sample position.
      const needed = this.phase === 0 ? 1 : 2;
      if (this.count < needed) {
        out.fill(0, i);
        this.underrun();
        return;
      }
      const a = this.ring[this.readIndex];
      const b = this.phase === 0 ? a : this.ring[(this.readIndex + 1) % CAPACITY];
      out[i] = a + ((b - a) * this.phase) / outRate;

      this.phase += INPUT_RATE;
      const whole = Math.floor(this.phase / outRate);
      if (whole > 0) {
        this.discard(Math.min(whole, this.count));
        this.phase -= whole * outRate;
      }
    }
  }

  private underrun(): void {
    this.underruns++;
    this.playingState = false;
    this.phase = 0;
    // Raise the effective (clamped) target by one step; the jitter estimate then decays from there.
    const raised = Math.min(this.targetMs + UNDERRUN_STEP_MS, MAX_TARGET_MS);
    this.jitter = (raised - 40) / 3;
  }

  private restart(): void {
    this.readIndex = 0;
    this.count = 0;
    this.phase = 0;
    this.playingState = false;
    this.lastTransit = null;
  }

  private updateJitter(seq: number, nowMs: number): void {
    const transit = nowMs - seq * FRAME_MS;
    if (this.lastTransit !== null) {
      const d = Math.abs(transit - this.lastTransit);
      this.jitter += (d - this.jitter) / 16;
    }
    this.lastTransit = transit;
  }

  private targetSamples(): number {
    return this.msToSamples(this.targetMs);
  }

  private msToSamples(ms: number): number {
    return Math.round((ms * INPUT_RATE) / 1000);
  }

  private write(samples: Int16Array): void {
    for (let i = 0; i < samples.length; i++) {
      this.writeSample(samples[i] / 32768);
    }
  }

  private writeSilence(length: number): void {
    for (let i = 0; i < length; i++) {
      this.writeSample(0);
    }
  }

  private writeSample(value: number): void {
    if (this.count === CAPACITY) {
      this.discard(1);
    }
    this.ring[(this.readIndex + this.count) % CAPACITY] = value;
    this.count++;
  }

  private discard(length: number): void {
    this.readIndex = (this.readIndex + length) % CAPACITY;
    this.count -= length;
  }
}
