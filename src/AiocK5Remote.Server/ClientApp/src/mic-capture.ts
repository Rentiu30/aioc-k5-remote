// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import {
  DEVICE_KEY, GAIN_KEY, MAX_GAIN, PROCESSING_KEY, audioInputs, buildConstraints, chooseDevice, parseGain, parseProcessing,
  type InputDevice, type MicProcessing,
} from './mic-settings.js';
import { encodeFrame } from './resampler.js';

/**
 * The PC microphone for TX: getUserMedia on the chosen input (remembered per browser), a gain, the tx-worklet that
 * cuts 16 kHz frames, a level callback, and the upstream /ws/audio?tx=<connectionId> socket. A frame is sent only
 * while the page says so (PTT held and the server reports this page keyed); the server gate stays authoritative.
 */

export interface MicCallbacks {
  /** The input devices changed (after permission the labels are known). */
  devices: (devices: InputDevice[], selected: string | null) => void;
  /** The level of the last frame (0..1). */
  level: (peak: number, rms: number) => void;
  /** A status text. */
  status: (text: string) => void;
}

const TX_PROCESSOR = 'aioc-tx';
const MIN_BACKOFF_MS = 1000;
const MAX_BACKOFF_MS = 10000;

export class MicCapture {
  private context: AudioContext | null = null;
  private stream: MediaStream | null = null;
  private source: MediaStreamAudioSourceNode | null = null;
  private gainNode: GainNode | null = null;
  private workletNode: AudioWorkletNode | null = null;
  /** Whether the context was created at 16 kHz (rather than the device rate). */
  private fixedRate = false;
  private socket: WebSocket | null = null;
  private connectionId: string | null = null;
  private backoff = MIN_BACKOFF_MS;
  private sequence = 0;
  private gainValue = parseGain(localStorage.getItem(GAIN_KEY));
  private processingValue = parseProcessing(localStorage.getItem(PROCESSING_KEY));
  private deviceId: string | null = localStorage.getItem(DEVICE_KEY);

  constructor(private readonly callbacks: MicCallbacks, private readonly shouldSend: () => boolean) {
    navigator.mediaDevices?.addEventListener('devicechange', () => void this.enumerate());
  }

  get enabled(): boolean {
    return this.stream !== null;
  }

  get gain(): number {
    return this.gainValue;
  }

  set gain(value: number) {
    this.gainValue = Math.min(MAX_GAIN, Math.max(0, value));
    localStorage.setItem(GAIN_KEY, String(this.gainValue));
    if (this.gainNode !== null && this.context !== null) {
      this.gainNode.gain.setTargetAtTime(this.gainValue, this.context.currentTime, 0.02);
    }
  }

  get processing(): MicProcessing {
    return { ...this.processingValue };
  }

  /** Change the processing switches; an open microphone is reopened with them. */
  async setProcessing(processing: MicProcessing): Promise<void> {
    this.processingValue = { ...processing };
    localStorage.setItem(PROCESSING_KEY, JSON.stringify(this.processingValue));
    if (this.stream !== null) {
      await this.open();
    }
  }

  /** Choose an input device; an open microphone is reopened on it. */
  async selectDevice(deviceId: string): Promise<void> {
    this.deviceId = deviceId;
    localStorage.setItem(DEVICE_KEY, deviceId);
    if (this.stream !== null) {
      await this.open();
    }
  }

  /** Open the microphone (call from a user gesture: it asks for permission). */
  async enable(): Promise<void> {
    if (this.context === null) {
      await this.createContext(true);
    }
    await this.context!.resume();
    await this.open();
    await this.enumerate();
  }

  /**
   * Build the audio graph (gain -> tx-worklet). At 16 kHz where the engine allows it; otherwise, or when asked, at the
   * device rate (the worklet resamples from its sampleRate).
   */
  private async createContext(at16k: boolean): Promise<void> {
    let context: AudioContext | null = null;
    this.fixedRate = false;
    if (at16k) {
      try {
        context = new AudioContext({ sampleRate: 16000, latencyHint: 'interactive' });
        this.fixedRate = true;
      } catch {
        context = null;
      }
    }
    context ??= new AudioContext({ latencyHint: 'interactive' });
    await context.audioWorklet.addModule('/js/tx-worklet.js');
    const gain = context.createGain();
    gain.gain.value = this.gainValue;
    const node = new AudioWorkletNode(context, TX_PROCESSOR, { numberOfInputs: 1, numberOfOutputs: 1, outputChannelCount: [1] });
    node.port.onmessage = (event: MessageEvent<{ samples: ArrayBuffer; peak: number; rms: number }>) => this.onFrame(event.data);
    gain.connect(node).connect(context.destination);
    this.context = context;
    this.gainNode = gain;
    this.workletNode = node;
  }

  /** Replace a 16 kHz context by one at the device rate (some engines cannot connect a 48 kHz track to it). */
  private async rebuildAtDeviceRate(): Promise<void> {
    const old = this.context;
    this.gainNode?.disconnect();
    this.workletNode?.disconnect();
    if (this.workletNode !== null) {
      this.workletNode.port.onmessage = null;
    }
    this.context = null;
    this.gainNode = null;
    this.workletNode = null;
    await old?.close().catch(() => undefined);
    await this.createContext(false);
    await this.context!.resume();
  }

  /** Connect the stream to the graph; a sample-rate mismatch rebuilds the context once at the device rate. */
  private async connectSource(stream: MediaStream): Promise<void> {
    try {
      this.source = this.context!.createMediaStreamSource(stream);
    } catch (error) {
      if (!(this.fixedRate && error instanceof DOMException && error.name === 'NotSupportedError')) {
        throw error;
      }
      await this.rebuildAtDeviceRate();
      this.source = this.context!.createMediaStreamSource(stream);
    }
    this.source.connect(this.gainNode!);
  }

  /** Bind the upstream socket to this page's control connection (sent in hello; new after every reconnect). */
  attach(connectionId: string): void {
    if (this.connectionId === connectionId) {
      return;
    }
    this.connectionId = connectionId;
    const old = this.socket;
    this.socket = null;
    old?.close();
    if (this.stream !== null) {
      this.connect();
    }
  }

  private async open(): Promise<void> {
    this.stream?.getTracks().forEach((track) => track.stop());
    this.source?.disconnect();
    this.stream = null;
    let stream: MediaStream;
    try {
      stream = await navigator.mediaDevices.getUserMedia(buildConstraints(this.deviceId, this.processingValue) as MediaStreamConstraints);
    } catch (error) {
      if (this.deviceId !== null && error instanceof DOMException && error.name === 'OverconstrainedError') {
        // The remembered device is gone: fall back to the default input.
        stream = await navigator.mediaDevices.getUserMedia(buildConstraints(null, this.processingValue) as MediaStreamConstraints);
      } else {
        this.callbacks.status('The microphone could not be opened (permission denied or no input device).');
        throw error;
      }
    }
    try {
      await this.connectSource(stream);
    } catch (error) {
      stream.getTracks().forEach((track) => track.stop());
      this.callbacks.status('The microphone could not be connected to the browser audio engine.');
      throw error;
    }
    this.stream = stream;
    const settings = stream.getAudioTracks()[0]?.getSettings();
    if (settings?.deviceId !== undefined) {
      this.deviceId = settings.deviceId;
    }
    this.callbacks.status('Microphone ready.');
    if (this.connectionId !== null && this.socket === null) {
      this.connect();
    }
  }

  private async enumerate(): Promise<void> {
    if (navigator.mediaDevices === undefined) {
      return;
    }
    const all = await navigator.mediaDevices.enumerateDevices();
    const devices = audioInputs(all.map((d) => ({ deviceId: d.deviceId, kind: d.kind, label: d.label })));
    this.callbacks.devices(devices, chooseDevice(devices, this.deviceId));
  }

  private onFrame(data: { samples: ArrayBuffer; peak: number; rms: number }): void {
    this.callbacks.level(data.peak, data.rms);
    const socket = this.socket;
    if (socket !== null && socket.readyState === WebSocket.OPEN && this.shouldSend()) {
      socket.send(encodeFrame(this.sequence++, new Int16Array(data.samples)));
    }
  }

  private connect(): void {
    const id = this.connectionId;
    if (id === null) {
      return;
    }
    const socket = new WebSocket(`wss://${location.host}/ws/audio?tx=${encodeURIComponent(id)}`);
    socket.binaryType = 'arraybuffer';
    this.socket = socket;
    socket.onopen = () => {
      this.backoff = MIN_BACKOFF_MS;
    };
    socket.onclose = () => {
      if (this.socket !== socket) {
        return;
      }
      this.socket = null;
      const delay = this.backoff;
      this.backoff = Math.min(this.backoff * 2, MAX_BACKOFF_MS);
      window.setTimeout(() => {
        if (this.socket === null && this.connectionId === id) {
          this.connect();
        }
      }, delay);
    };
  }
}
