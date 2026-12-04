// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import { formatMhz, splitMhz } from './frequency-entry-logic.js';
import type { ScreenState, Signal, SlotState } from './protocol.js';
import { smeter, type SMeterReading } from './smeter.js';

/**
 * The slot cards (A and B) and the action row of the Operate tab, computed from the screen section. Pure module: the
 * DOM glue (operate-view.ts) applies the views. Every control is locked while this page or another page transmits,
 * while PTT is held, while the radio memory is busy, while a control runs (this page waits for its ack, or another
 * page's control presses keys) and when the radio is not connected; slot controls also need the main screen, an
 * unlocked keypad and no running scan (the server and the driver check all of this again, see
 * QuanshengMirrorDriver.Controls.cs). Modulation and bandwidth are shown read-only.
 */

/** A band of the radio (frequencies.c:30-46 with ENABLE_WIDE_RX; the radio shows F1..F7). */
export interface BandInfo {
  index: number;
  /** F1..F7 as on the display. */
  label: string;
  /** The range, for example "137-174 MHz". */
  range: string;
  lowHz: number;
  highHz: number;
}

export const BANDS: readonly BandInfo[] = [
  { index: 0, label: 'F1', range: '18-108 MHz', lowHz: 18_000_000, highHz: 108_000_000 },
  { index: 1, label: 'F2', range: '108-137 MHz', lowHz: 108_000_000, highHz: 137_000_000 },
  { index: 2, label: 'F3', range: '137-174 MHz', lowHz: 137_000_000, highHz: 174_000_000 },
  { index: 3, label: 'F4', range: '174-350 MHz', lowHz: 174_000_000, highHz: 350_000_000 },
  { index: 4, label: 'F5', range: '350-400 MHz', lowHz: 350_000_000, highHz: 400_000_000 },
  { index: 5, label: 'F6', range: '400-470 MHz', lowHz: 400_000_000, highHz: 470_000_000 },
  { index: 6, label: 'F7', range: '470-1300 MHz', lowHz: 470_000_000, highHz: 1_300_000_000 },
];

/** The band of the 2 m amateur band (137-174 MHz). */
export const BAND_2M = 2;

/** The band of the 70 cm amateur band (400-470 MHz). */
export const BAND_70CM = 5;

/** The bands offered under "other" (every band but 2 m and 70 cm). */
export const OTHER_BANDS: readonly BandInfo[] = BANDS.filter((b) => b.index !== BAND_2M && b.index !== BAND_70CM);

/** The band index of a frequency: the highest band whose lower limit it reaches (FREQUENCY_GetBand), or null. */
export function bandOf(hz: number | null | undefined): number | null {
  if (hz === null || hz === undefined || !Number.isFinite(hz) || hz <= 0) {
    return null;
  }
  for (let i = BANDS.length - 1; i >= 0; i--) {
    if (hz >= BANDS[i].lowHz) {
      return i;
    }
  }
  return 0;
}

export type BandChoice = '2m' | '70cm' | 'other';

/** Which band button shows a band as selected. */
export function bandChoice(band: number | null): BandChoice | null {
  if (band === null) {
    return null;
  }
  return band === BAND_2M ? '2m' : band === BAND_70CM ? '70cm' : 'other';
}

/** A control this page sent and waits for (the server's ack ends it). */
export interface PendingControl {
  /** 0 = slot A, 1 = slot B, null for the action row. */
  slot: number | null;
  /** What shows "pending": a slot control ('power', 'mode', 'band', 'frequency', 'channel', 'step', 'reverse', 'activate') or an action id. */
  target: string;
}

/** What the page knows besides the screen section. */
export interface OperateContext {
  /** The control socket is open and the radio is connected. */
  connected: boolean;
  /** This page transmits. */
  txKeyed: boolean;
  /** Another page transmits. */
  txOther: boolean;
  /** This page holds PTT (pending or down). */
  pttHeld: boolean;
  /** The radio's status bar shows TX. */
  radioTx?: boolean;
  /** A radio memory (EEPROM) session runs. */
  memoryBusy: boolean;
  /** A direct control or a function macro presses keys. */
  controlBusy: boolean;
  /** A control of this page waits for its ack. */
  pending: PendingControl | null;
  /** The S-meter reading of the radio. */
  signal?: Signal | null;
  /** The radio menu view is open. */
  menuOpen?: boolean;
  /** What this page opened the scanner with, while the radio shows it. */
  scannerOrigin?: 'code-scan' | 'fc' | null;
}

/** The controls acting on a slot (they need the main screen). */
export const SLOT_CONTROLS: ReadonlySet<string> = new Set([
  'select-slot', 'set-mode', 'set-power', 'set-band', 'set-frequency', 'select-channel', 'step', 'reverse',
]);

/** Why nothing may be sent at all right now, or null. */
export function lockReason(screen: ScreenState | null, ctx: OperateContext): string | null {
  if (!ctx.connected || screen === null) {
    return 'Not connected';
  }
  if (ctx.txKeyed || ctx.txOther || ctx.pttHeld || ctx.radioTx === true) {
    return 'Transmitting';
  }
  if (ctx.memoryBusy || screen.memoryBusy) {
    return 'Radio memory busy';
  }
  if (ctx.pending !== null) {
    return 'Waiting for the radio';
  }
  if (ctx.controlBusy || screen.controlBusy) {
    return 'Another page changes a setting';
  }
  return null;
}

function mainScreenReason(screen: ScreenState, allowed: readonly string[] = ['main']): string | null {
  if (!allowed.includes(screen.kind)) {
    return 'The radio shows another screen';
  }
  return null;
}

/**
 * Why a control may not be sent now, or null when it may (the same order of checks as the driver).
 * @param slot The slot a slot control acts on (0 or 1), or null.
 */
export function controlRefusal(screen: ScreenState | null, ctx: OperateContext, control: string, slot: number | null = null): string | null {
  const general = lockReason(screen, ctx);
  if (general !== null || screen === null) {
    return general ?? 'Not connected';
  }
  switch (control) {
    case 'scan-stop':
    case 'scanner-stop':
    case 'leave':
      return null;
    case 'lock':
      return mainScreenReason(screen, ['main', 'locked', 'fm-radio']);
    case 'fm':
      if (screen.keyLock) {
        return 'The radio keypad is locked';
      }
      return mainScreenReason(screen, ['main', 'fm-radio']) ?? (screen.scan.running ? 'A scan is running' : null);
    default:
      break;
  }
  if (screen.keyLock) {
    return 'The radio keypad is locked';
  }
  const notMain = mainScreenReason(screen);
  if (notMain !== null) {
    return notMain;
  }
  if (control === 'scan-start') {
    return null;
  }
  if (screen.scan.running) {
    return 'A scan is running';
  }
  if (SLOT_CONTROLS.has(control)) {
    const target = slot ?? screen.activeSlot;
    const state = target === null ? undefined : screen.slots[target];
    if (state === undefined || !state.present) {
      return 'The radio does not show this slot';
    }
    if ((control === 'set-band' || control === 'set-frequency') && state.memory) {
      return 'Only in VFO mode';
    }
    if (control === 'select-channel' && !state.memory) {
      return 'Only in memory mode';
    }
  }
  return null;
}

/** One information chip of a card. */
export interface Chip {
  id: string;
  text: string;
  /** info (dim border), mark (REV, scan lists), warn (violet). */
  kind: 'info' | 'mark' | 'warn';
  title: string;
}

/** Everything one slot card shows. */
export interface CardView {
  title: 'A' | 'B';
  slot: number;
  present: boolean;
  /** The main (transmit) slot. */
  active: boolean;
  mode: 'vfo' | 'mr' | null;
  /** The channel name, "M22" or "VFO". */
  heading: string;
  /** "M22" under a name, or the VFO band ("F3 137-174 MHz"). */
  channelText: string;
  /** The displayed (or, for a memory channel, the stored) RX frequency, null when unknown. */
  frequencyHz: number | null;
  /** "145.500" (or a state text such as "TX DISABLE", or "—"). */
  frequencyMain: string;
  /** The two 10 Hz digits ("00"), or "". */
  frequencySmall: string;
  /** "TX 145.000 00 (-0.6)" for a channel with an offset, "TX offset -" for a VFO, or "". */
  txText: string;
  chips: Chip[];
  /** The modulation is known and not FM: the firmware does not transmit on it. */
  rxOnly: boolean;
  band: number | null;
  bandChoice: BandChoice | null;
  /** The label of the "other" band button: "F4 ▾" when another band is selected, else "Other ▾". */
  otherBandLabel: string;
  power: 'L' | 'M' | 'H' | null;
  reverse: boolean;
  channel: number | null;
  /** The VFO step in Hz from the memory read, or null. */
  stepHz: number | null;
  smeter: SMeterReading;
  /** Whether the slot's controls are locked (see disabledReason). */
  disabled: boolean;
  disabledReason: string | null;
  /** The control of this card that waits for its ack, or null. */
  pendingTarget: string | null;
}

function toneText(tone: string): string {
  return tone.startsWith('D') ? `DCS ${tone}` : `${tone} Hz`;
}

/** The offset of a TX frequency, for example "-0.6" or "+7.6" (MHz). */
export function offsetText(rxHz: number, txHz: number): string {
  const diff = txHz - rxHz;
  const mhz = Number((Math.abs(diff) / 1_000_000).toFixed(5)).toString();
  return `${diff < 0 ? '-' : '+'}${mhz}`;
}

function chipsOf(slot: SlotState): Chip[] {
  const info = slot.channelInfo;
  const chips: Chip[] = [];
  const shown = slot.modulationText?.trim() ?? '';
  const modulation = shown !== '' ? shown : slot.modulation === null ? null : slot.modulation.toUpperCase();
  if (modulation !== null) {
    chips.push({ id: 'modulation', text: modulation, kind: 'info', title: 'Modulation (read-only)' });
  }
  const bandwidth = info?.bandwidth ?? (slot.modulation !== null ? (slot.narrow ? 'Narrow' : 'Wide') : null);
  if (bandwidth !== null && bandwidth !== '') {
    chips.push({ id: 'bandwidth', text: bandwidth, kind: 'info', title: 'Bandwidth (read-only)' });
  }
  if (info !== null) {
    if (info.rxTone !== '' && info.rxTone === info.txTone) {
      chips.push({ id: 'tone', text: toneText(info.txTone), kind: 'info', title: 'TX and RX tone' });
    } else {
      if (info.txTone !== '') {
        chips.push({ id: 'tx-tone', text: `TX ${toneText(info.txTone)}`, kind: 'info', title: 'TX tone' });
      }
      if (info.rxTone !== '') {
        chips.push({ id: 'rx-tone', text: `RX ${toneText(info.rxTone)}`, kind: 'info', title: 'RX tone (squelch)' });
      }
    }
  }
  if (slot.offsetSign !== null) {
    chips.push({ id: 'offset', text: `Offset ${slot.offsetSign}`, kind: 'info', title: 'Repeater offset direction' });
  }
  if (slot.reverse) {
    chips.push({ id: 'reverse', text: 'REV', kind: 'mark', title: 'Reverse: RX and TX are swapped' });
  }
  if (slot.scanList1 || info?.scanList1 === true) {
    chips.push({ id: 'sl1', text: 'SL1', kind: 'mark', title: 'In scan list 1' });
  }
  if (slot.scanList2 || info?.scanList2 === true) {
    chips.push({ id: 'sl2', text: 'SL2', kind: 'mark', title: 'In scan list 2' });
  }
  if (slot.memoryMatch === false) {
    chips.push({ id: 'memory-differs', text: 'Memory read differs', kind: 'warn', title: 'The display differs from the last memory read; read the radio memory again.' });
  }
  if (slot.state !== null && slot.display !== 'state') {
    chips.push({ id: 'state', text: slot.state, kind: 'warn', title: 'Shown by the radio' });
  }
  return chips;
}

function txTextOf(slot: SlotState): string {
  const info = slot.channelInfo;
  if (slot.memory && info !== null) {
    return info.txHz === info.rxHz ? '' : `TX ${formatMhz(info.txHz)} (${offsetText(info.rxHz, info.txHz)})`;
  }
  return slot.offsetSign === null ? '' : `TX offset ${slot.offsetSign}`;
}

const EMPTY_SLOT: SlotState = {
  present: false, active: false, display: 'unknown', memory: false, channel: null, name: null, frequencyHz: null, exact: false,
  modulation: null, modulationText: null, power: null, narrow: false, offsetSign: null, reverse: false, scanList1: false,
  scanList2: false, state: null, transmitting: false, receiving: false, rxOnly: false, band: null, stepHz: null,
  channelInfo: null, memoryMatch: null,
};

/** The view of slot card A (0) or B (1). */
export function cardView(screen: ScreenState | null, slotIndex: number, ctx: OperateContext): CardView {
  const slot = screen?.slots[slotIndex] ?? EMPTY_SLOT;
  const info = slot.channelInfo;
  const present = screen !== null && slot.present;
  const mode = present ? (slot.memory ? 'mr' : 'vfo') : null;

  let heading: string;
  let channelText = '';
  const band = slot.band ?? bandOf(slot.frequencyHz);
  if (!present) {
    heading = screen === null ? '' : 'Not shown';
  } else if (slot.memory) {
    const name = slot.name ?? info?.name ?? null;
    const number = slot.channel === null ? 'Memory' : `M${slot.channel}`;
    heading = name !== null && name.trim() !== '' ? name : number;
    channelText = heading === number ? '' : number;
  } else {
    heading = 'VFO';
    channelText = band === null ? '' : `${BANDS[band].label} ${BANDS[band].range}`;
  }

  const fromDisplay = slot.frequencyHz;
  const frequencyHz = fromDisplay ?? (slot.memory ? info?.rxHz ?? null : null);
  let frequencyMain = '—';
  let frequencySmall = '';
  if (present && frequencyHz !== null) {
    const parts = splitMhz(frequencyHz);
    frequencyMain = parts.main;
    frequencySmall = fromDisplay === null || slot.exact ? parts.small : '';
  } else if (present && slot.state !== null) {
    frequencyMain = slot.state;
  }

  // Only the receiving slot shows the signal: when reception ends, the last reading is not moved to the main slot.
  const showsSignal = present && slot.receiving;
  const reading = showsSignal && ctx.signal ? smeter(ctx.signal.level, ctx.signal.over, ctx.signal.dbm ?? null) : { fraction: 0, label: 'S0' };

  const disabledReason = present ? controlRefusal(screen, ctx, 'select-slot', slotIndex) : (lockReason(screen, ctx) ?? 'The radio does not show this slot');
  const choice = present ? bandChoice(slot.memory ? null : band) : null;
  return {
    title: slotIndex === 0 ? 'A' : 'B',
    slot: slotIndex,
    present,
    active: present && slot.active,
    mode,
    heading,
    channelText,
    frequencyHz: present ? frequencyHz : null,
    frequencyMain,
    frequencySmall,
    txText: present ? txTextOf(slot) : '',
    chips: present ? chipsOf(slot) : [],
    rxOnly: present && slot.rxOnly,
    band: present ? band : null,
    bandChoice: choice,
    otherBandLabel: choice === 'other' && band !== null ? `${BANDS[band].label} ▾` : 'Other ▾',
    power: present ? slot.power : null,
    reverse: present && slot.reverse,
    channel: present ? slot.channel : null,
    stepHz: slot.stepHz,
    smeter: reading,
    disabled: disabledReason !== null,
    disabledReason,
    pendingTarget: ctx.pending !== null && ctx.pending.slot === slotIndex ? ctx.pending.target : null,
  };
}

/** One button of the action row. */
export interface ActionView {
  label: string;
  /** The control it sends. */
  control: string;
  /** aria-pressed, or null for a plain button. */
  pressed: boolean | null;
  /** A short state line under the label ("Scanning list 1"), or "". */
  stateText: string;
  disabled: boolean;
  reason: string | null;
  hidden: boolean;
  pending: boolean;
}

/** The action row. */
export interface ActionsView {
  scan: ActionView;
  scanNext: ActionView;
  codeScan: ActionView;
  fc: ActionView;
  fm: ActionView;
  call: ActionView;
  lock: ActionView;
  /** "Radio menu" never sends while locked, but always opens the view; aria-expanded = expanded. */
  menu: ActionView & { expanded: boolean };
}

function scanStateText(screen: ScreenState): string {
  if (!screen.scan.running) {
    return '';
  }
  if (screen.scan.kind === 'frequency') {
    return 'Scanning frequencies';
  }
  switch (screen.scan.list) {
    case '1': return 'Scanning list 1';
    case '2': return 'Scanning list 2';
    case 'all': return 'Scanning all channels';
    default: return 'Scanning channels';
  }
}

/** The action row: Scan channels / frequencies, Next list, Code scan, FC, FM radio, Call channel, Lock and Radio menu. */
export function actionsView(screen: ScreenState | null, ctx: OperateContext): ActionsView {
  const active = screen?.activeSlot ?? null;
  const activeSlot = active === null ? undefined : screen?.slots[active];
  const running = screen?.scan.running ?? false;
  const scanner = screen?.kind === 'scanner';
  const origin = scanner ? ctx.scannerOrigin ?? null : null;
  const pendingAction = ctx.pending !== null && ctx.pending.slot === null ? ctx.pending.target : null;

  function action(id: string, label: string, control: string, pressed: boolean | null, stateText = '', hidden = false): ActionView {
    const reason = controlRefusal(screen, ctx, control);
    return { label, control, pressed, stateText, disabled: reason !== null, reason, hidden, pending: pendingAction === id };
  }

  const scanLabel = activeSlot === undefined || !activeSlot.present ? 'Scan' : activeSlot.memory ? 'Scan channels' : 'Scan frequencies';
  const scan = running
    ? action('scan', 'Stop scan', 'scan-stop', true, scanStateText(screen!))
    : action('scan', scanLabel, 'scan-start', false);
  const scanNext = action('scan-next', 'Next list', 'scan-start', null, '', !(running && screen?.scan.kind === 'channels'));

  let codeScan: ActionView;
  let fc: ActionView;
  if (scanner && origin === 'fc') {
    codeScan = action('code-scan', 'Code scan', 'code-scan', false);
    fc = action('fc', 'Stop counter', 'scanner-stop', true, 'Frequency counter running');
  } else if (scanner) {
    codeScan = action('code-scan', origin === 'code-scan' ? 'Stop code scan' : 'Leave scanner', 'scanner-stop', true, origin === 'code-scan' ? 'Code scan running' : 'Scanner open');
    fc = action('fc', 'FC', 'fc', false);
  } else {
    codeScan = action('code-scan', 'Code scan', 'code-scan', false);
    fc = action('fc', 'FC', 'fc', false);
  }

  const fmOn = screen?.fmRadio ?? false;
  const locked = screen?.keyLock ?? false;
  const menuOpen = ctx.menuOpen ?? false;
  return {
    scan,
    scanNext,
    codeScan,
    fc,
    fm: action('fm', 'FM radio', 'fm', fmOn, fmOn ? 'On' : ''),
    call: action('call', 'Call channel', 'call', null),
    lock: action('lock', locked ? 'Unlock' : 'Lock', 'lock', locked, locked ? 'Keypad locked' : ''),
    menu: {
      label: 'Radio menu', control: 'menu', pressed: null, stateText: menuOpen ? 'Open' : '', disabled: false,
      reason: null, hidden: false, pending: pendingAction === 'menu', expanded: menuOpen,
    },
  };
}

/** Texts of the control error ids (the ack's detail is preferred when the server sends one). */
const CONTROL_ERRORS: Readonly<Record<string, string>> = {
  'not-connected': 'The radio is not connected.',
  'memory-busy': 'The radio memory is being read or written; try again in a few seconds.',
  transmitting: 'Controls are locked while transmitting.',
  busy: 'Another control is still running; try again.',
  'radio-busy': 'The radio is still changing a setting; try again.',
  'not-main-screen': 'The radio shows another screen; go back to the main screen first.',
  'invalid-value': 'The radio cannot take this value.',
  'vfo-only': 'Only in VFO mode.',
  'mr-only': 'Only in memory mode.',
  'gave-up': 'The radio did not confirm the change; check the display.',
  'unknown-control': 'This control is not supported.',
  'invalid-message': 'The server did not understand the request.',
};

/** The text of a refused or failed control: the server's detail when present, else a text for the error id. */
export function controlErrorText(error: string | null | undefined, detail?: string | null): string {
  if (detail !== null && detail !== undefined && detail.trim() !== '') {
    return detail;
  }
  if (error === null || error === undefined) {
    return 'The control failed.';
  }
  return CONTROL_ERRORS[error] ?? `Refused: ${error}.`;
}
