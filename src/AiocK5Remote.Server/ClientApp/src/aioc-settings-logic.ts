// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * The AIOC settings form (mirrors /api/aioc in src/AiocK5Remote.Server/Aioc/AiocSettingsEndpoints.cs). Pure module: the
 * form values from the settings, the change set from an edited form, and which fields can transmit on their own.
 * The server decides what is refused; this module only marks and describes.
 */

export interface AiocSettings {
  magicValid: boolean;
  ptt1Source: string;
  ptt2Source: string;
  volumeUpSource: string;
  volumeDownSource: string;
  playbackMuteSource: string;
  recordMuteSource: string;
  vpttThreshold: number;
  vpttTimeoutMs: number;
  vcosThreshold: number;
  vcosTimeoutMs: number;
  usbVid: number;
  usbPid: number;
  foxhuntPresent: boolean;
  foxhuntVolume: number;
  foxhuntWpm: number;
  foxhuntInterval: number;
  foxhuntMessage: string;
  rxGain: number;
  txBoost: boolean;
  ptt1Active: boolean;
  ptt2Active: boolean;
  vpttActive: boolean;
  vcosActive: boolean;
}

export interface AiocFlag {
  id: string;
  description: string;
}

export interface AiocStatus {
  available: boolean;
  reason?: string;
  device: { path: string; bcdDevice: string | null; firmware: string[] } | null;
  settings: AiocSettings | null;
  flags: AiocFlag[];
  /** Read-back states that key the radio outside the TX guard (refused sources set, unexpected active PTT). */
  alerts: AiocFlag[];
  profile: string;
  profilePttSources: string;
  /** PTT sources the radio profile never allows (for the Quansheng profile SERIALRTS|SERIALNDTRRTS). */
  refusedPttSources: string;
  refusedReason: string;
}

/** The PTT source names (aioc-util style), in bit order. */
export const PTT_SOURCES = ['CM108GPIO1', 'CM108GPIO2', 'CM108GPIO3', 'CM108GPIO4', 'SERIALDTR', 'SERIALRTS', 'SERIALDTRNRTS', 'SERIALNDTRRTS', 'VPTT'] as const;

/** The button source names, in bit order. */
export const BUTTON_SOURCES = ['IN1', 'IN2', 'VCOS'] as const;

/** The editable fields of the form. */
export const EDITABLE_FIELDS = [
  'ptt1Source', 'ptt2Source', 'volumeUpSource', 'volumeDownSource', 'playbackMuteSource', 'recordMuteSource',
  'vpttThreshold', 'vpttTimeoutMs', 'vcosThreshold', 'vcosTimeoutMs', 'usbVid', 'usbPid',
  'foxhuntVolume', 'foxhuntWpm', 'foxhuntInterval', 'foxhuntMessage',
] as const;

export type EditableField = (typeof EDITABLE_FIELDS)[number];

/** The form: source fields as name lists, numbers as numbers, the message as text. */
export type AiocForm = Record<EditableField, string | number>;

/** Fields that can make the radio transmit without aioc-k5-remote's TX guard ("can transmit on its own"). */
export const TX_CAPABLE_FIELDS: readonly EditableField[] = ['ptt1Source', 'ptt2Source', 'foxhuntInterval'];

/** Split a source set into names ("NONE" is the empty set). */
export function sourceNames(value: string): string[] {
  return value.split('|').map((s) => s.trim().toUpperCase()).filter((s) => s !== '' && s !== 'NONE');
}

/** Join names into a source set in a stable order. */
export function joinSources(names: readonly string[], order: readonly string[]): string {
  const set = new Set(names.map((n) => n.toUpperCase()));
  const known = order.filter((n) => set.has(n));
  const unknown = Array.from(set).filter((n) => !order.includes(n)).sort();
  const all = known.concat(unknown);
  return all.length === 0 ? 'NONE' : all.join('|');
}

/** The form values of a settings set. */
export function formFromSettings(settings: AiocSettings): AiocForm {
  const form = {} as AiocForm;
  for (const field of EDITABLE_FIELDS) {
    form[field] = settings[field];
  }
  return form;
}

function normalise(field: EditableField, value: string | number): string | number {
  if (field.endsWith('Source')) {
    return joinSources(sourceNames(String(value)), field.startsWith('ptt') ? PTT_SOURCES : BUTTON_SOURCES);
  }
  if (field === 'foxhuntMessage') {
    return String(value);
  }
  return typeof value === 'number' ? value : Number.parseFloat(String(value));
}

/** The changed fields only (the request body's changes), or an empty object. */
export function changesFrom(settings: AiocSettings, form: Partial<AiocForm>): Partial<AiocForm> {
  const changes: Partial<AiocForm> = {};
  for (const field of EDITABLE_FIELDS) {
    const value = form[field];
    if (value === undefined) {
      continue;
    }
    const before = normalise(field, settings[field]);
    const after = normalise(field, value);
    if (before !== after) {
      changes[field] = after;
    }
  }
  return changes;
}

/** Whether a change touches a transmit-capable field (the server checks whether it is newly enabling). */
export function touchesTxCapable(changes: Partial<AiocForm>): boolean {
  return TX_CAPABLE_FIELDS.some((field) => changes[field] !== undefined);
}

/**
 * Human-readable lines for the confirmation dialog.
 * @param labels Optional field labels shown instead of the field names (the page passes the labels of its form).
 */
export function describeChanges(
  settings: AiocSettings, changes: Partial<AiocForm>, refused: readonly string[] = [],
  labels: Partial<Record<EditableField, string>> = {},
): string[] {
  const refusedFields = new Set<EditableField>(newlyRefused(settings, changes, refused).map((item) => item.field));
  return EDITABLE_FIELDS
    .filter((field) => changes[field] !== undefined)
    .map((field) => {
      const mark = refusedFields.has(field) ? ' (refused for this radio profile)'
        : TX_CAPABLE_FIELDS.includes(field) ? ' (can transmit on its own)' : '';
      return `${labels[field] ?? field}: ${String(normalise(field, settings[field]))} -> ${String(changes[field])}${mark}`;
    });
}

/** The PTT source names the radio profile refuses. */
export function refusedSources(status: Pick<AiocStatus, 'refusedPttSources'>): string[] {
  return sourceNames(status.refusedPttSources ?? 'NONE');
}

/** The PTT fields of a change that newly set a refused source (the server refuses these whatever TX says). */
export function newlyRefused(
  settings: AiocSettings, changes: Partial<AiocForm>, refused: readonly string[],
): { field: 'ptt1Source' | 'ptt2Source'; names: string[] }[] {
  const result: { field: 'ptt1Source' | 'ptt2Source'; names: string[] }[] = [];
  const blocked = new Set(refused.map((name) => name.toUpperCase()));
  for (const field of ['ptt1Source', 'ptt2Source'] as const) {
    const change = changes[field];
    if (change === undefined) {
      continue;
    }
    const before = new Set(sourceNames(settings[field]));
    const names = sourceNames(String(change)).filter((name) => blocked.has(name) && !before.has(name));
    if (names.length > 0) {
      result.push({ field, names });
    }
  }
  return result;
}

/**
 * Whether a source checkbox is disabled: a refused source cannot be ticked, but one that is already set stays
 * enabled so that it can be cleared.
 */
export function sourceBoxDisabled(name: string, checked: boolean, refused: readonly string[]): boolean {
  return !checked && refused.some((r) => r.toUpperCase() === name.toUpperCase());
}

/** The red banner of the AIOC page, or null when the AIOC reports nothing that keys the radio outside the guard. */
export function alertBanner(status: Pick<AiocStatus, 'alerts' | 'refusedReason'>): string | null {
  const alerts = status.alerts ?? [];
  if (alerts.length === 0) {
    return null;
  }
  const text = `AIOC alert: ${alerts.map((a) => a.description).join('; ')}. This keys the radio outside aioc-k5-remote's TX guard. `
    + 'Clear the source below now (clearing always works; loading the defaults needs TX enabled and armed).';
  const refused = alerts.some((a) => a.id.endsWith('-source-refused'));
  return refused && status.refusedReason ? `${text} (${status.refusedReason})` : text;
}

/** Whether a change of the USB ids needs a warning (auto-detection looks for 1209:7388). */
export function changesUsbId(changes: Partial<AiocForm>): boolean {
  return changes.usbVid !== undefined || changes.usbPid !== undefined;
}

/** Format a USB id as four hex digits. */
export function hex4(value: number): string {
  return value.toString(16).toUpperCase().padStart(4, '0');
}
