// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import { FrameCollector, LinearResampler, TX_RATE, floatToInt16, frameLevels } from './resampler.js';

/**
 * Microphone capture, loaded with audioWorklet.addModule('/js/tx-worklet.js'). The first input channel is resampled
 * to 16 kHz (a no-op when the context already runs at 16 kHz), converted to s16 and cut into 320-sample frames; each
 * frame is posted to the main thread with its peak and RMS for the level meter. The output stays silent.
 */

/** The registered processor name (mic-capture.ts uses the same literal). */
const TX_PROCESSOR = 'aioc-tx';

class TxProcessor extends AudioWorkletProcessor {
  private readonly resampler = new LinearResampler(sampleRate, TX_RATE);
  private readonly frames = new FrameCollector();

  process(inputs: Float32Array[][]): boolean {
    const input = inputs[0];
    if (input === undefined || input.length === 0) {
      return true;
    }
    const samples = floatToInt16(this.resampler.process(input[0]));
    for (const frame of this.frames.push(samples)) {
      const levels = frameLevels(frame);
      this.port.postMessage({ samples: frame.buffer, peak: levels.peak, rms: levels.rms }, [frame.buffer]);
    }
    return true;
  }
}

registerProcessor(TX_PROCESSOR, TxProcessor);
