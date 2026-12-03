// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * TX audio framing. Pure module (also imported by tx-worklet.js): a streaming resampler to 16 kHz (anti-alias FIR
 * low-pass, then linear interpolation) for browsers whose AudioContext cannot run at 16 kHz, float to s16
 * conversion, and assembly into the 320-sample frames
 * of /ws/audio (uint32 LE sequence + 320 s16le samples = 644 bytes).
 */

/** The TX sample rate. */
export const TX_RATE = 16000;

/** Samples per frame (20 ms). */
export const FRAME_SAMPLES = 320;

/** Bytes per upstream message. */
export const MESSAGE_BYTES = 4 + FRAME_SAMPLES * 2;

/**
 * Taps of a Blackman-windowed sinc low-pass for decimating from `inputRate` to `outputRate`: cut-off at 0.45 of the
 * output rate (7.2 kHz for 16 kHz), about 21 taps per output sample (63 at 48 kHz), so the transition band ends near
 * the output Nyquist frequency with more than 70 dB stop-band attenuation; normalised to unity gain at DC.
 */
export function lowPassTaps(inputRate: number, outputRate: number = TX_RATE): Float64Array {
  if (!(inputRate > 0) || !(outputRate > 0)) {
    throw new RangeError('The rates must be positive.');
  }
  const ratio = inputRate / outputRate;
  const count = Math.max(3, Math.round(ratio * 21)) | 1;
  const cutoff = (0.45 * outputRate) / inputRate;
  const middle = (count - 1) / 2;
  const taps = new Float64Array(count);
  let sum = 0;
  for (let i = 0; i < count; i++) {
    const x = i - middle;
    const sinc = x === 0 ? 2 * cutoff : Math.sin(2 * Math.PI * cutoff * x) / (Math.PI * x);
    const window = 0.42 - 0.5 * Math.cos((2 * Math.PI * i) / (count - 1)) + 0.08 * Math.cos((4 * Math.PI * i) / (count - 1));
    taps[i] = sinc * window;
    sum += taps[i];
  }
  for (let i = 0; i < count; i++) {
    taps[i] /= sum;
  }
  return taps;
}

/** A streaming FIR filter; the history is kept across calls and starts filled with the first sample. */
export class FirFilter {
  private readonly history: Float64Array;
  private index = 0;
  private started = false;

  constructor(private readonly taps: Float64Array) {
    if (taps.length === 0) {
      throw new RangeError('A filter needs at least one tap.');
    }
    this.history = new Float64Array(taps.length);
  }

  /** Filter a block (same length as the input). */
  process(input: ArrayLike<number>): Float64Array {
    const taps = this.taps;
    const history = this.history;
    const length = taps.length;
    const out = new Float64Array(input.length);
    for (let n = 0; n < input.length; n++) {
      if (!this.started) {
        // A constant start (not zeros) keeps a DC input exact from the first sample.
        history.fill(input[n]);
        this.started = true;
      }
      history[this.index] = input[n];
      let acc = 0;
      let k = this.index;
      for (let t = 0; t < length; t++) {
        acc += taps[t] * history[k];
        k = k === 0 ? length - 1 : k - 1;
      }
      out[n] = acc;
      this.index = this.index + 1 === length ? 0 : this.index + 1;
    }
    return out;
  }
}

/**
 * A streaming resampler: a windowed-sinc low-pass (only when the rate goes down) followed by linear interpolation.
 * The low-pass removes content above the output Nyquist frequency (fan noise, sibilance, USB mic hiss above 8 kHz)
 * that would otherwise fold into the voice band. The phase and the filter history are kept across calls, so chunking
 * does not change the output.
 */
export class LinearResampler {
  private readonly step: number;
  private readonly filter: FirFilter | null;
  private position = 0;
  private previous = 0;
  private started = false;

  constructor(readonly inputRate: number, readonly outputRate: number = TX_RATE) {
    if (!(inputRate > 0) || !(outputRate > 0)) {
      throw new RangeError('The rates must be positive.');
    }
    this.step = inputRate / outputRate;
    this.filter = inputRate > outputRate ? new FirFilter(lowPassTaps(inputRate, outputRate)) : null;
  }

  /** Resample a block. */
  process(block: ArrayLike<number>): Float32Array {
    if (this.inputRate === this.outputRate) {
      return Float32Array.from(block);
    }
    const input = this.filter === null ? block : this.filter.process(block);
    const out: number[] = [];
    // position is the output sample's place in input coordinates, relative to `previous` (index -1).
    for (let i = 0; i < input.length; i++) {
      const current = input[i];
      if (!this.started) {
        this.previous = current;
        this.started = true;
        this.position = 1;
      }
      while (this.position <= 1) {
        out.push(this.previous + (current - this.previous) * this.position);
        this.position += this.step;
      }
      this.position -= 1;
      this.previous = current;
    }
    return Float32Array.from(out);
  }
}

/** Convert float samples (-1..1) to s16 with a gain, clipping at full scale. */
export function floatToInt16(samples: ArrayLike<number>, gain = 1): Int16Array {
  const out = new Int16Array(samples.length);
  for (let i = 0; i < samples.length; i++) {
    const value = Math.max(-1, Math.min(1, samples[i] * gain));
    out[i] = Math.round(value < 0 ? value * 32768 : value * 32767);
  }
  return out;
}

/** Collects samples into whole 320-sample frames. */
export class FrameCollector {
  private readonly pending = new Int16Array(FRAME_SAMPLES);
  private filled = 0;

  /** Add samples; returns the frames completed by them (copies). */
  push(samples: ArrayLike<number>): Int16Array[] {
    const frames: Int16Array[] = [];
    for (let i = 0; i < samples.length; i++) {
      this.pending[this.filled++] = samples[i];
      if (this.filled === FRAME_SAMPLES) {
        frames.push(this.pending.slice());
        this.filled = 0;
      }
    }
    return frames;
  }

  /** Drop a partial frame. */
  reset(): void {
    this.filled = 0;
  }
}

/** Encode one upstream message. */
export function encodeFrame(sequence: number, samples: Int16Array): ArrayBuffer {
  if (samples.length !== FRAME_SAMPLES) {
    throw new RangeError(`A frame has ${FRAME_SAMPLES} samples.`);
  }
  const buffer = new ArrayBuffer(MESSAGE_BYTES);
  const view = new DataView(buffer);
  view.setUint32(0, sequence >>> 0, true);
  for (let i = 0; i < FRAME_SAMPLES; i++) {
    view.setInt16(4 + i * 2, samples[i], true);
  }
  return buffer;
}

/** Peak and RMS (0..1) of a frame, for the level meter. */
export function frameLevels(samples: Int16Array): { peak: number; rms: number } {
  let peak = 0;
  let sum = 0;
  for (let i = 0; i < samples.length; i++) {
    const value = Math.abs(samples[i]) / 32768;
    peak = Math.max(peak, value);
    sum += value * value;
  }
  return { peak, rms: samples.length === 0 ? 0 : Math.sqrt(sum / samples.length) };
}
