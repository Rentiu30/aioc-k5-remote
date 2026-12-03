// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * Microphone settings. Pure module: getUserMedia constraints, the device choice, the stored keys and the level
 * conversion. Echo cancellation, noise suppression and automatic gain control are off by default (they distort
 * speech on a radio channel) and can be switched on.
 */

export interface MicProcessing {
  echoCancellation: boolean;
  noiseSuppression: boolean;
  autoGainControl: boolean;
}

export interface InputDevice {
  deviceId: string;
  kind: string;
  label: string;
}

/** localStorage key of the chosen input device. */
export const DEVICE_KEY = 'aiock5remote.micDevice';

/** localStorage key of the mic gain. */
export const GAIN_KEY = 'aiock5remote.micGain';

/** localStorage key of the processing switches. */
export const PROCESSING_KEY = 'aiock5remote.micProcessing';

/** The largest mic gain. */
export const MAX_GAIN = 2;

/** The processing defaults: all off. */
export function defaultProcessing(): MicProcessing {
  return { echoCancellation: false, noiseSuppression: false, autoGainControl: false };
}

/** Parse stored processing switches; anything invalid gives the defaults. */
export function parseProcessing(stored: string | null): MicProcessing {
  const defaults = defaultProcessing();
  if (stored === null) {
    return defaults;
  }
  try {
    const value = JSON.parse(stored) as Partial<MicProcessing>;
    return {
      echoCancellation: value.echoCancellation === true,
      noiseSuppression: value.noiseSuppression === true,
      autoGainControl: value.autoGainControl === true,
    };
  } catch {
    return defaults;
  }
}

/** Parse a stored gain (0..2, default 1). */
export function parseGain(stored: string | null): number {
  const value = Number.parseFloat(stored ?? '');
  return Number.isFinite(value) ? Math.min(MAX_GAIN, Math.max(0, value)) : 1;
}

/** The getUserMedia constraints: the exact device when one is chosen, mono, and the processing switches. */
export function buildConstraints(deviceId: string | null, processing: MicProcessing): { audio: Record<string, unknown>; video: false } {
  const audio: Record<string, unknown> = {
    channelCount: 1,
    echoCancellation: processing.echoCancellation,
    noiseSuppression: processing.noiseSuppression,
    autoGainControl: processing.autoGainControl,
  };
  if (deviceId !== null && deviceId !== '') {
    audio.deviceId = { exact: deviceId };
  }
  return { audio, video: false };
}

/** The audio inputs of an enumerateDevices result. */
export function audioInputs(devices: readonly InputDevice[]): InputDevice[] {
  return devices.filter((d) => d.kind === 'audioinput' && d.deviceId !== '');
}

/** The remembered input when it is still present, else the first input, else null. */
export function chooseDevice(devices: readonly InputDevice[], remembered: string | null): string | null {
  const inputs = audioInputs(devices);
  if (remembered !== null && inputs.some((d) => d.deviceId === remembered)) {
    return remembered;
  }
  return inputs.length > 0 ? inputs[0].deviceId : null;
}

/** A level (RMS or peak, 0..1) in dBFS, floored at -100. */
export function levelToDbfs(level: number): number {
  return level <= 0 ? -100 : Math.max(-100, 20 * Math.log10(level));
}

/** The meter fill (0..1) for a level in dBFS, mapping -60..0 dBFS. */
export function meterFraction(dbfs: number): number {
  return Math.min(1, Math.max(0, (dbfs + 60) / 60));
}
