// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * One-click and automatic start of RX audio and of TX arming. Pure module: app.ts keeps the browser glue.
 *
 * Both are remembered per browser (localStorage) as the operator's last choice and are on until turned off: a new page
 * starts the audio and arms TX on its own. Arming is still refused by the server unless Tx.Enabled is set in its
 * configuration, and every other TX safeguard (hold to key, allowed bands, time-out, dead-man) is unchanged.
 * Browsers start audio only after a click or key press on the page (autoplay rule), unless they allow it already.
 */

/** localStorage key: arm TX when the page connects. */
export const AUTO_ARM_KEY = 'aiock5remote.autoArm';

/** localStorage key: start RX audio when the page opens. */
export const AUTO_AUDIO_KEY = 'aiock5remote.autoAudio';

/** localStorage key: mute the RX audio while the radio receives nothing (its squelch is closed). */
export const RX_GATE_KEY = 'aiock5remote.rxGate';

/** A remembered on/off choice: on unless it was turned off. */
export function parsePreference(stored: string | null): boolean {
  return stored !== 'false';
}

/** What decides whether a control connection is armed on its own. */
export interface AutoArmInput {
  /** The remembered choice (AUTO_ARM_KEY). */
  preference: boolean;
  socketOpen: boolean;
  /** The connection id of the current hello, or null before it. */
  connectionId: string | null;
  /** The connection already armed on its own (or tried), so a disarm on this page is not undone. */
  autoArmedFor: string | null;
  /** The server configuration allows TX (Tx.Enabled). */
  serverEnabled: boolean;
  armed: boolean;
}

/** Whether to send "arm" now: once per control connection (a reconnect starts disarmed), when the server allows TX. */
export function shouldAutoArm(input: AutoArmInput): boolean {
  return input.preference
    && input.socketOpen
    && input.connectionId !== null
    && input.connectionId !== input.autoArmedFor
    && input.serverEnabled
    && !input.armed;
}

/** The label of the top-bar arm toggle. */
export function armToggleText(armed: boolean): string {
  return armed ? 'TX armed' : 'Arm TX';
}

/** The label of the top-bar audio toggle; "waiting" while the browser needs a click or key press first. */
export function audioToggleText(started: boolean, waiting: boolean): string {
  if (started) {
    return 'Audio on';
  }
  return waiting ? 'Audio: click page' : 'Audio off';
}
