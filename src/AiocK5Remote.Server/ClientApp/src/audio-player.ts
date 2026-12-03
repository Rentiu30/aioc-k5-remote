// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import { sessionExpired } from './control-socket.js';

/**
 * Receive audio: an AudioContext (created on a user gesture), the rx-worklet jitter-buffer player, a GainNode for
 * volume and mute (both kept in localStorage) and the /ws/audio socket. Receive only: nothing is sent on this socket (TX audio uses mic-capture.ts).
 */

export interface AudioStats {
  depthMs: number;
  targetMs: number;
  underruns: number;
  drops: number;
  concealed: number;
  playing: boolean;
}

export type AudioStatusListener = (text: string) => void;

const VOLUME_KEY = 'aiock5remote.volume';
const MUTED_KEY = 'aiock5remote.muted';
const MIN_BACKOFF_MS = 1000;
const MAX_BACKOFF_MS = 10000;
/** Registered by rx-worklet.ts. */
const RX_PROCESSOR = 'aioc-rx';

function readNumber(key: string, fallback: number): number {
  const value = Number.parseFloat(localStorage.getItem(key) ?? '');
  return Number.isFinite(value) ? Math.min(1, Math.max(0, value)) : fallback;
}

export class AudioPlayer {
  private context: AudioContext | null = null;
  private node: AudioWorkletNode | null = null;
  private gain: GainNode | null = null;
  private socket: WebSocket | null = null;
  private backoff = MIN_BACKOFF_MS;
  private volumeValue = readNumber(VOLUME_KEY, 0.8);
  private mutedValue = localStorage.getItem(MUTED_KEY) === 'true';

  constructor(private readonly onStatus: AudioStatusListener) {}

  get started(): boolean {
    return this.context !== null;
  }

  get volume(): number {
    return this.volumeValue;
  }

  get muted(): boolean {
    return this.mutedValue;
  }

  set volume(value: number) {
    this.volumeValue = Math.min(1, Math.max(0, value));
    localStorage.setItem(VOLUME_KEY, String(this.volumeValue));
    this.applyGain();
  }

  set muted(value: boolean) {
    this.mutedValue = value;
    localStorage.setItem(MUTED_KEY, String(value));
    this.applyGain();
  }

  /** Start playback; call from a user gesture (browsers keep an AudioContext suspended otherwise). */
  async start(): Promise<void> {
    if (this.context !== null) {
      await this.context.resume();
      return;
    }
    let context: AudioContext;
    try {
      context = new AudioContext({ sampleRate: 16000, latencyHint: 'interactive' });
    } catch {
      // A browser without 16 kHz contexts: the worklet resamples to the device rate.
      context = new AudioContext({ latencyHint: 'interactive' });
    }
    try {
      await context.audioWorklet.addModule('/js/rx-worklet.js');
    } catch (error) {
      await context.close();
      throw error;
    }
    this.context = context;
    const node = new AudioWorkletNode(context, RX_PROCESSOR, {
      numberOfInputs: 0,
      numberOfOutputs: 1,
      outputChannelCount: [1],
    });
    node.port.onmessage = (event: MessageEvent<AudioStats>) => this.report(event.data);
    const gain = context.createGain();
    node.connect(gain).connect(context.destination);
    this.node = node;
    this.gain = gain;
    this.applyGain();
    await context.resume();
    this.connect();
  }

  private applyGain(): void {
    if (this.gain !== null && this.context !== null) {
      this.gain.gain.setTargetAtTime(this.mutedValue ? 0 : this.volumeValue, this.context.currentTime, 0.02);
    }
  }

  private connect(): void {
    this.onStatus('Connecting audio...');
    const socket = new WebSocket(`wss://${location.host}/ws/audio`);
    socket.binaryType = 'arraybuffer';
    this.socket = socket;
    let opened = false;
    socket.onopen = () => {
      opened = true;
      this.backoff = MIN_BACKOFF_MS;
      this.onStatus('Audio connected, buffering...');
    };
    socket.onmessage = (event: MessageEvent) => {
      if (this.node !== null && event.data instanceof ArrayBuffer) {
        this.node.port.postMessage(event.data, [event.data]);
      }
    };
    socket.onclose = () => {
      if (this.socket !== socket) {
        return;
      }
      this.socket = null;
      this.onStatus('Audio disconnected, retrying...');
      void this.reconnect(opened);
    };
  }

  private async reconnect(wasOpen: boolean): Promise<void> {
    if (!wasOpen && (await sessionExpired())) {
      location.href = '/login';
      return;
    }
    const delay = this.backoff;
    this.backoff = Math.min(this.backoff * 2, MAX_BACKOFF_MS);
    window.setTimeout(() => this.connect(), delay);
  }

  private report(stats: AudioStats): void {
    if (this.socket === null) {
      return;
    }
    const state = stats.playing ? 'Playing' : 'Buffering';
    this.onStatus(
      `${state}: buffer ${Math.round(stats.depthMs)} ms (target ${Math.round(stats.targetMs)} ms), ` +
        `underruns ${stats.underruns}, drops ${stats.drops}`);
  }
}
