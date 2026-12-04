// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * The texts the page shows for a refused PTT (ack error codes) and for the end of a transmission (tx.lastEnd).
 * Pure: no DOM.
 */

/** The page text of each PTT refusal code. */
export const TX_ERROR_TEXTS: Readonly<Record<string, string>> = {
  'tx-disabled': 'TX is disabled in the server configuration.',
  'not-armed': 'Arm TX first.',
  'frequency-unknown':
    'The radio frequency is unknown. Show the main screen (a VFO frequency or a memory channel) on the radio.',
  'outside-band': 'The frequency is outside the allowed bands (144-146 and 430-440 MHz).',
  'cool-down': 'Cool-down after the time-out; try again shortly.',
  'lease-held': 'Another page is transmitting.',
  'unkey-failed-previously': 'An earlier unkey failed; TX is blocked until the radio is confirmed safe.',
  'unkey-in-progress': 'The radio is being unkeyed; try again.',
  'key-failed': 'Keying the radio failed.',
  'not-connected': 'The radio is not connected.',
  'memory-busy': 'The radio memory is being read or written; PTT is blocked for a few seconds.',
  'not-fm': 'This firmware transmits only in FM. Switch the channel to FM.',
  'channel-unknown':
    'The memory channel number cannot be read from the radio display. Finish selecting the channel on the radio and try again.',
  'channel-frequency-hidden':
    "The radio shows this memory channel by name or number only, so its frequency cannot be checked. Set the radio's channel display (menu ChDisp) to NAME + FREQ or FREQ.",
  'memory-not-read':
    'A memory channel transmits on the frequency stored in the radio. Read the radio memory on the Memory tab (Back up), then try again.',
  'memory-mismatch':
    'The memory channel on the radio does not match the last memory read. Read the radio memory again on the Memory tab, then try again.',
  'radio-busy': 'Wait: the radio is still changing a setting.',
};

/** Why a transmission ended, per tx.lastEnd.reason. */
export const UNKEY_REASON_TEXTS: Readonly<Record<string, string>> = {
  operator: 'released',
  'dead-man': 'the heartbeat stopped (dead-man)',
  timeout: 'the transmission time-out was reached; wait for the cool-down',
  'client-disconnected': 'the page disconnected',
  logout: 'logged out',
  'server-starting': 'the server started',
  'server-stopping': 'the server stopped',
  'key-failed': 'keying failed',
  'band-violation': 'the frequency left the allowed bands',
  'radio-refused': 'the radio refused to transmit',
};

/** The page text of a PTT refusal code, or null for a code the page does not know. */
export function txErrorText(code: string): string | null {
  return Object.prototype.hasOwnProperty.call(TX_ERROR_TEXTS, code) ? (TX_ERROR_TEXTS[code] ?? null) : null;
}

/** The notice when the radio did not transmit after the PTT key, naming what it showed. */
export function radioRefusedText(detail: string | null | undefined): string {
  return `The radio refused to transmit (${detail ?? 'no TX indicator'}).`;
}

/** The transmit panel text for the end of the last transmission. */
export function lastEndText(lastEnd: { reason: string; detail?: string | null }): string {
  if (lastEnd.reason === 'radio-refused') {
    return radioRefusedText(lastEnd.detail);
  }
  return `Last transmission ended: ${UNKEY_REASON_TEXTS[lastEnd.reason] ?? lastEnd.reason}.`;
}
