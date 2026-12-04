// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import { formatFrequency, type Connection, type HelloMessage, type TxState } from './protocol.js';
import { txErrorText } from './tx-messages.js';

/**
 * Texts for the top bar and its menus: the TX indicator, the arm state, the read-only TX safeguards and the radio
 * information. Pure module: it only formats what the page already knows from hello and the state messages; it
 * decides nothing about transmitting (the server's TX guard does).
 */

/** The bands the server's TX guard allows (shown read-only; the guard enforces them). */
export const ALLOWED_BANDS = '144-146 and 430-440 MHz';

/** The connection badge texts per radio link state. */
export const RADIO_STATE_LABELS: Readonly<Record<string, string>> = {
  disconnected: 'Radio disconnected',
  connecting: 'Radio connecting',
  connected: 'Radio connected',
  faulted: 'Radio link faulted',
};

export type TxIndicatorState = 'no-link' | 'on-air' | 'off' | 'busy' | 'disarmed' | 'armed';

export interface TxIndicator {
  state: TxIndicatorState;
  label: string;
}

export interface TxIndicatorInput {
  socketOpen: boolean;
  connection: Connection | null;
  hello: HelloMessage | null;
  tx: TxState | null;
}

/** A label and value row of a read-only list. */
export interface InfoRow {
  label: string;
  value: string;
}

/** Whether the server's TX stage (Tx.Enabled) is on, from the latest state or else from hello. */
function serverEnabled(hello: HelloMessage | null, tx: TxState | null): boolean {
  return tx?.serverEnabled ?? hello?.tx?.enabled ?? false;
}

/**
 * The top-bar TX indicator. A closed control socket always shows NO LINK, even with a stale keyed state (the server
 * unkeys when the socket closes).
 */
export function txIndicator(input: TxIndicatorInput): TxIndicator {
  const { socketOpen, connection, hello, tx } = input;
  if (!socketOpen) {
    return { state: 'no-link', label: 'NO LINK' };
  }
  if (tx?.state === 'keyed') {
    return { state: 'on-air', label: 'ON AIR' };
  }
  if (connection?.state !== 'connected') {
    return { state: 'no-link', label: 'NO LINK' };
  }
  if (!serverEnabled(hello, tx)) {
    return { state: 'off', label: 'TX OFF' };
  }
  if (tx?.holder === 'other') {
    return { state: 'busy', label: 'TX BUSY' };
  }
  if (!(tx?.armed ?? false)) {
    return { state: 'disarmed', label: 'DISARMED' };
  }
  return { state: 'armed', label: 'ARMED' };
}

/** Why a PTT press is not allowed on this page: the code (an ack error code, or server) and the text shown. */
export interface PttBlockedReason {
  code: 'server' | 'tx-disabled' | 'not-armed' | 'not-connected';
  text: string;
}

/**
 * Why PTT is not allowed on this page right now, or null when a press may go to the server (whose TX guard still
 * decides). Checked in the order an operator fixes them: server link, server configuration, Arm TX, radio link.
 */
export function pttBlockedReason(input: TxIndicatorInput): PttBlockedReason | null {
  const { socketOpen, connection, hello, tx } = input;
  if (!socketOpen) {
    return { code: 'server', text: 'Server disconnected.' };
  }
  if (!serverEnabled(hello, tx)) {
    return { code: 'tx-disabled', text: 'TX is disabled in the server configuration.' };
  }
  if (!(tx?.armed ?? false)) {
    return { code: 'not-armed', text: 'Arm TX first.' };
  }
  if (connection?.state !== 'connected') {
    return { code: 'not-connected', text: 'The radio is not connected.' };
  }
  return null;
}

/**
 * The text shown over the LCD instead of a blank screen, or null when the display is drawn. A connected radio whose
 * display has not arrived yet shows "waiting" (the server forces a redraw on its own); an older server without
 * displayReady never shows it.
 */
export function lcdOverlay(socket: 'connecting' | 'open' | 'closed', connection: Connection | null): string | null {
  if (socket !== 'open') {
    return socket === 'connecting' ? 'Connecting to the server…' : 'Server disconnected';
  }
  switch (connection?.state) {
    case 'connected':
      return connection.displayReady === false ? 'Waiting for the radio display…' : null;
    case 'connecting':
      return 'Connecting to the radio…';
    case 'faulted':
      return 'Radio link faulted; reconnecting…';
    default:
      return 'Radio not connected';
  }
}

/** The arm state shown in the transmit panel. */
export function armStateText(hello: HelloMessage | null, tx: TxState | null): string {
  if (!serverEnabled(hello, tx)) {
    return 'TX is disabled on the server.';
  }
  return tx?.armed === true ? 'Armed on this page.' : 'Not armed.';
}

/**
 * The reason line of the transmit panel: the server's hello.tx.reason (TX disabled in the configuration, or the hint
 * to arm), and nothing once TX is enabled and armed on this page, so the arm hint never contradicts the arm state.
 */
export function txReasonText(hello: HelloMessage | null, tx: TxState | null): string {
  if (serverEnabled(hello, tx) && tx?.armed === true) {
    return '';
  }
  return hello?.tx?.reason ?? '';
}

/**
 * The transmit panel text while PTT may be pressed and nothing else is to report: "Ready." only for a known TX
 * frequency in the allowed bands. Otherwise the refusal the server's TX guard would give (frequency-unknown,
 * outside-band); the guard still decides every press.
 */
export function txReadyText(tx: TxState | null): string {
  if ((tx?.frequencyHz ?? null) === null) {
    return txErrorText('frequency-unknown') ?? '';
  }
  if (tx?.inBand === false) {
    return txErrorText('outside-band') ?? '';
  }
  return 'Ready.';
}

/** The read-only TX safeguards of the TX menu. */
export function txSafeguards(hello: HelloMessage | null, tx: TxState | null): InfoRow[] {
  const hz = tx?.frequencyHz ?? null;
  const inBand = tx?.inBand ?? null;
  const band = inBand === null ? '' : inBand ? ' (in band)' : ' (outside the allowed bands)';
  return [
    { label: 'Server TX (Tx.Enabled)', value: serverEnabled(hello, tx) ? 'enabled' : 'disabled' },
    { label: 'Arm TX (this page)', value: tx?.armed === true ? 'armed' : 'not armed' },
    { label: 'TX path', value: hello?.tx?.path || '—' },
    { label: 'Allowed bands', value: ALLOWED_BANDS },
    { label: 'TX frequency', value: formatFrequency(hz) + band },
  ];
}

/** The radio information of the Radio menu. */
export function radioInfo(hello: HelloMessage | null, connection: Connection | null): InfoRow[] {
  const firmware = connection?.firmware ?? null;
  const rows: InfoRow[] = [
    { label: 'Radio', value: hello?.radio?.name || '—' },
    { label: 'Profile', value: hello?.radio?.profile || '—' },
    { label: 'Link', value: connection === null ? '—' : RADIO_STATE_LABELS[connection.state] ?? connection.state },
    {
      label: 'Firmware',
      value: firmware === null ? 'unknown' : `${firmware.version} (${firmware.supported ? 'supported' : 'not supported'})`,
    },
  ];
  if (connection?.state === 'connected') {
    rows.push({ label: 'Display stream', value: connection.uiStreamActive ? 'active' : 'silent' });
  }
  rows.push({ label: 'TX path', value: hello?.tx?.path || '—' });
  return rows;
}
