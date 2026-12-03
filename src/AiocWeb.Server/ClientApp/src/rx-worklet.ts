// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import { FRAME_SAMPLES, JitterBuffer } from './jitter-buffer.js';

/**
 * Receive-audio player, loaded with audioWorklet.addModule('/js/rx-worklet.js'). The main thread transfers each
 * /ws/audio message (uint32 LE sequence + 320 s16le samples) to the port; process() plays them through the
 * jitter buffer. About once a second it posts the buffer statistics back.
 */

/** The registered processor name (audio-player.ts uses the same literal; importing this module would register it). */
const RX_PROCESSOR = 'aioc-rx';

const HEADER_BYTES = 4;
const STATS_INTERVAL_S = 1;

class RxProcessor extends AudioWorkletProcessor {
  private readonly buffer = new JitterBuffer();
  private lastStats = 0;

  constructor() {
    super();
    this.port.onmessage = (event: MessageEvent<ArrayBuffer>) => this.onFrame(event.data);
  }

  process(_inputs: Float32Array[][], outputs: Float32Array[][]): boolean {
    const output = outputs[0];
    if (output !== undefined && output.length > 0) {
      const first = output[0];
      this.buffer.pull(first, sampleRate);
      for (let channel = 1; channel < output.length; channel++) {
        output[channel].set(first);
      }
    }

    if (currentTime - this.lastStats >= STATS_INTERVAL_S) {
      this.lastStats = currentTime;
      this.port.postMessage({
        depthMs: this.buffer.depthMs,
        targetMs: this.buffer.targetMs,
        underruns: this.buffer.underruns,
        drops: this.buffer.drops,
        concealed: this.buffer.concealed,
        playing: this.buffer.playing,
      });
    }
    return true;
  }

  private onFrame(data: ArrayBuffer): void {
    if (!(data instanceof ArrayBuffer) || data.byteLength !== HEADER_BYTES + FRAME_SAMPLES * 2) {
      return;
    }
    const seq = new DataView(data).getUint32(0, true);
    const samples = new Int16Array(FRAME_SAMPLES);
    const view = new DataView(data, HEADER_BYTES);
    for (let i = 0; i < FRAME_SAMPLES; i++) {
      samples[i] = view.getInt16(i * 2, true);
    }
    this.buffer.push(seq, samples, currentTime * 1000);
  }
}

registerProcessor(RX_PROCESSOR, RxProcessor);
