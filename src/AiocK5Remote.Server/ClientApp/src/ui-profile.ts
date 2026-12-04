// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import type { HelloMessage, RadioFunction } from './protocol.js';

/**
 * The capability-driven page layout. Pure module: the server computes the panels from the radio profile and the
 * driver's capabilities and sends them in hello; this module maps them to visible page sections.
 */

/**
 * Every panel the page knows, in page order. slots is the slot cards and direct controls (the screen section). radio-settings
 * and memory are the Radio settings and Memory tabs (the server offers them only for a radio whose memory aioc-k5-remote can
 * read and write).
 */
export const PANELS = [
  'lcd', 'smeter', 'keypad', 'functions', 'frequency', 'tx', 'rx-audio', 'slots', 'radio-settings', 'memory', 'aioc-settings',
] as const;

export type PanelName = (typeof PANELS)[number];

/** Panels shown whatever the radio (the AIOC is always there). */
const ALWAYS: readonly PanelName[] = ['rx-audio', 'aioc-settings'];

/** The visibility of every panel; before the first hello only the always-present panels are visible. */
export function panelsFor(hello: HelloMessage | null): Record<PanelName, boolean> {
  const offered = new Set(hello?.radio?.panels ?? []);
  const result = {} as Record<PanelName, boolean>;
  for (const panel of PANELS) {
    result[panel] = hello !== null && (offered.has(panel) || ALWAYS.includes(panel));
  }
  return result;
}

/** The function buttons in hello order. A VOX function is never shown (radio-side VOX bypasses the TX guard). */
export function functionButtons(hello: HelloMessage | null): RadioFunction[] {
  return (hello?.radio?.functions ?? []).filter((f) => !/vox/i.test(f.id) && !/vox/i.test(f.label));
}

/**
 * The small key label of a function button: the description text before the first ":" (for example "F+1" or
 * "Long press F"), or "" when there is none or it is longer than 14 characters.
 */
export function functionKeyLabel(fn: RadioFunction): string {
  const description = fn.description ?? '';
  const colon = description.indexOf(':');
  if (colon < 0) {
    return '';
  }
  const label = description.slice(0, colon).trim();
  return label.length >= 1 && label.length <= 14 ? label : '';
}

/** The radio name shown in the header. */
export function radioName(hello: HelloMessage | null): string {
  return hello?.radio?.name ?? '';
}
