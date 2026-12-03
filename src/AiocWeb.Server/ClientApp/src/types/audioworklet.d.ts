// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

// The AudioWorkletGlobalScope members used by rx-worklet.ts. The DOM lib does not declare them, and the
// "AudioWorklet" lib cannot be combined with "DOM" in one compilation.

declare abstract class AudioWorkletProcessor {
  readonly port: MessagePort;
  constructor();
  abstract process(inputs: Float32Array[][], outputs: Float32Array[][], parameters: Record<string, Float32Array>): boolean;
}

declare function registerProcessor(name: string, processorCtor: new () => AudioWorkletProcessor): void;

/** The context sample rate, in the worklet scope. */
declare const sampleRate: number;

/** The context time in seconds, in the worklet scope. */
declare const currentTime: number;
