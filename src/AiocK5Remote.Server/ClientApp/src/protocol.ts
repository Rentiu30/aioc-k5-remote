// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * The /ws/control protocol, version 2 (mirrors src/AiocK5Remote.Server/Realtime/ControlMessages.cs).
 * Pure module: no DOM access, so it runs in the Jint tests as well as in the browser.
 */

export type ConnectionStateName = 'disconnected' | 'connecting' | 'connected' | 'faulted';

export type KeyAction = 'hold' | 'press' | 'release';

export type TxAction = 'arm' | 'disarm';

/** blocked: a press the page refused itself (not allowed); the server only audits it and never keys. */
export type PttAction = 'down' | 'heartbeat' | 'up' | 'blocked';

export interface RadioFunction {
  id: string;
  label: string;
  description: string;
}

export interface HelloRadio {
  profile: string;
  name: string;
  /** The panels the radio profile supports, for example lcd, keypad, functions, tx, rx-audio, aioc-settings. */
  panels: string[];
  functions: RadioFunction[];
}

export interface HelloMessage {
  type: 'hello';
  protocol: number;
  /** This page's control connection, used by the TX audio socket and the AIOC settings API. */
  connectionId: string;
  keys: string[];
  capabilities: { displayMirror: boolean; spectrum: boolean; xvfo: string };
  radio: HelloRadio;
  /** The first TX enable stage (server configuration). */
  tx: { enabled: boolean; reason: string; path: string };
}

/** The TX state of this page (the second enable stage, the lease, the frequency). */
export interface TxState {
  serverEnabled: boolean;
  armed: boolean;
  state: 'idle' | 'keyed';
  holder: 'self' | 'other' | null;
  frequencyHz: number | null;
  inBand: boolean | null;
  lastEnd: { reason: string; detail?: string | null } | null;
}

export interface Firmware {
  version: string;
  supported: boolean;
}

export interface Connection {
  state: ConnectionStateName;
  firmware: Firmware | null;
  warning: string | null;
  uiStreamActive: boolean;
  /** False until the radio has drawn display content on this link (older servers omit it). */
  displayReady?: boolean;
}

export interface TextItem {
  t: 'text';
  x: number;
  y: number;
  size: number;
  sx: number;
  sy: number;
  bold: boolean;
  text: string;
}

export interface RectItem {
  t: 'rect';
  x: number;
  y: number;
  w: number;
  h: number;
}

export type DisplayItem = TextItem | RectItem;

export interface DisplayRow {
  index: number;
  items: DisplayItem[];
}

export interface Display {
  width: number;
  height: number;
  rows: DisplayRow[];
}

export interface Status {
  tx: boolean;
  rx: boolean;
  battery: number | null;
  indicators: string[];
}

export interface Signal {
  level: number;
  over: number;
  /** The RSSI in dBm the radio prints next to its bar, or null. */
  dbm?: number | null;
}
/** The memory channel of a slot from the last memory read (the displayed reverse applied to RX/TX and the tones). */
export interface ChannelInfo {
  name: string;
  rxHz: number;
  txHz: number;
  offsetHz: number;
  /** '+', '-' or '' (simplex). */
  duplex: string;
  /** '', '88.5', 'D023N' or 'D023I'. */
  rxTone: string;
  txTone: string;
  /** 'Wide' or 'Narrow'. */
  bandwidth: string;
  /** 'Low', 'Mid' or 'High' as stored (the display shows the current power). */
  power: string;
  scanList1: boolean;
  scanList2: boolean;
}
/** One VFO slot of the radio display (A or B), read from the mirrored screen. */
export interface SlotState {
  /** Whether the display shows the slot (its VFO marker is drawn). */
  present: boolean;
  /** Whether it is the main (transmit) slot. */
  active: boolean;
  /** 'unknown', 'frequency', 'channelFrequency', 'channelNameFrequency', 'channelName', 'channelNumber' or 'state'. */
  display: string;
  memory: boolean;
  channel: number | null;
  name: string | null;
  frequencyHz: number | null;
  /** Whether frequencyHz has the 10 Hz digits. */
  exact: boolean;
  /** Read-only on the page. */
  modulation: 'fm' | 'am' | 'usb' | 'byp' | 'raw' | null;
  modulationText: string | null;
  power: 'L' | 'M' | 'H' | null;
  /** Read-only on the page. */
  narrow: boolean;
  offsetSign: '+' | '-' | null;
  reverse: boolean;
  scanList1: boolean;
  scanList2: boolean;
  /** A VFO state text, for example 'TX DISABLE'. */
  state: string | null;
  transmitting: boolean;
  receiving: boolean;
  /** The modulation is known and not FM: the firmware does not transmit. */
  rxOnly: boolean;
  /** Band index 0..6 (the radio shows F1..F7). */
  band: number | null;
  /** The step in Hz from the memory read, or null when unknown. */
  stepHz: number | null;
  channelInfo: ChannelInfo | null;
  /** Memory channel: whether the displayed RX matches the memory read; null when it cannot be compared. */
  memoryMatch: boolean | null;
}
/** What the radio display shows (the screen section), joined with the last memory read. */
export interface ScreenState {
  kind: 'unknown' | 'main' | 'menu' | 'scanner' | 'fm-radio' | 'locked' | 'other';
  activeSlot: 0 | 1 | null;
  scan: { running: boolean; kind: 'channels' | 'frequency' | null; list: '1' | '2' | 'all' | null };
  fmRadio: boolean;
  keyLock: boolean;
  /** A direct control or a function macro presses keys on the radio right now. */
  controlBusy: boolean;
  /** A radio memory (EEPROM) session runs. */
  memoryBusy: boolean;
  memoryReadUtc: string | null;
  /** Slot A, then slot B. */
  slots: SlotState[];
}

/** A snapshot carries every section; a delta only the changed ones (a present section may be null). */
export interface StateMessage {
  type: 'snapshot' | 'delta';
  seq: number;
  connection?: Connection;
  display?: Display;
  status?: Status | null;
  signal?: Signal | null;
  txAlert?: string | null;
  tx?: TxState;
  screen?: ScreenState | null;
}

export interface AckMessage {
  type: 'ack';
  id: string | number | null;
  ok: boolean;
  error?: string;
  /** The result text of a direct control (what the display shows, or why it gave up). */
  detail?: string;
}

export type ServerMessage = HelloMessage | StateMessage | AckMessage;

/** A keypad key action. */
export interface KeyCommand {
  type: 'key';
  id: number | string;
  action: KeyAction;
  key: string;
}

/** Arm or disarm TX on this page. */
export interface TxCommand {
  type: 'tx';
  id: number | string;
  action: TxAction;
}

/** PTT down, heartbeat (every 250 ms while down), up, or blocked (a refused press, audited only). */
export interface PttCommand {
  type: 'ptt';
  id: number | string;
  action: PttAction;
}

/** A one-click radio function (for example band). */
export interface FunctionCommand {
  type: 'function';
  id: number | string;
  function: string;
}

/** A direct control (for example set-power), verified by the server on the radio display; never PTT. */
export interface ControlCommand {
  type: 'control';
  id: number | string;
  control: string;
  /** 0 = slot A, 1 = slot B; omitted for the main slot. */
  slot?: number;
  value?: string;
}
export type ClientCommand = KeyCommand | TxCommand | PttCommand | FunctionCommand | ControlCommand;

/** The browser's view of the radio, built from hello, snapshot and delta messages. */
export interface ProtocolState {
  hello: HelloMessage | null;
  /** The sequence of the last applied snapshot or delta; -1 before the first snapshot. */
  seq: number;
  connection: Connection | null;
  display: Display;
  status: Status | null;
  signal: Signal | null;
  txAlert: string | null;
  tx: TxState | null;
  /** The screen section; null before the first (or for a radio without one). */
  screen: ScreenState | null;
  lastAck: AckMessage | null;
}

/** The QuanshengDock virtual canvas size, used until the first snapshot. */
export const VIRTUAL_WIDTH = 1024;
export const VIRTUAL_HEIGHT = 512;

/** Create an empty state. */
export function createState(): ProtocolState {
  return {
    hello: null,
    seq: -1,
    connection: null,
    display: { width: VIRTUAL_WIDTH, height: VIRTUAL_HEIGHT, rows: [] },
    status: null,
    signal: null,
    txAlert: null,
    tx: null,
    screen: null,
    lastAck: null,
  };
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function sortRows(rows: DisplayRow[]): DisplayRow[] {
  return rows.slice().sort((a, b) => a.index - b.index);
}

function mergeRows(current: DisplayRow[], changed: DisplayRow[]): DisplayRow[] {
  const byIndex = new Map<number, DisplayRow>();
  for (const row of current) {
    byIndex.set(row.index, row);
  }
  for (const row of changed) {
    byIndex.set(row.index, row);
  }
  return sortRows(Array.from(byIndex.values()));
}

function applySections(state: ProtocolState, msg: StateMessage, mergeDisplay: boolean): void {
  if (msg.connection !== undefined) {
    state.connection = msg.connection;
  }
  if (msg.display !== undefined && msg.display !== null) {
    state.display = {
      width: msg.display.width,
      height: msg.display.height,
      rows: mergeDisplay ? mergeRows(state.display.rows, msg.display.rows) : sortRows(msg.display.rows),
    };
  }
  if (msg.status !== undefined) {
    state.status = msg.status;
  }
  if (msg.signal !== undefined) {
    state.signal = msg.signal;
  }
  if (msg.txAlert !== undefined) {
    state.txAlert = msg.txAlert;
  }
  if (msg.tx !== undefined) {
    state.tx = msg.tx;
  }
  if (msg.screen !== undefined) {
    state.screen = msg.screen;
  }
  state.seq = msg.seq;
}

/**
 * Apply one server message to the state.
 * @returns The applied message type, or null when the message was ignored (unknown type, malformed, or a delta
 * before the first snapshot).
 */
export function applyMessage(state: ProtocolState, msg: unknown): ServerMessage['type'] | null {
  if (!isObject(msg) || typeof msg.type !== 'string') {
    return null;
  }
  switch (msg.type) {
    case 'hello':
      state.hello = msg as unknown as HelloMessage;
      return 'hello';
    case 'snapshot':
      if (typeof msg.seq !== 'number') {
        return null;
      }
      state.connection = null;
      state.display = { width: VIRTUAL_WIDTH, height: VIRTUAL_HEIGHT, rows: [] };
      state.status = null;
      state.signal = null;
      state.txAlert = null;
      state.tx = null;
      state.screen = null;
      applySections(state, msg as unknown as StateMessage, false);
      return 'snapshot';
    case 'delta':
      if (typeof msg.seq !== 'number' || state.seq < 0) {
        return null;
      }
      applySections(state, msg as unknown as StateMessage, true);
      return 'delta';
    case 'ack':
      state.lastAck = msg as unknown as AckMessage;
      return 'ack';
    default:
      return null;
  }
}

/** The text of every row, items left to right (then top to bottom) joined by spaces; empty rows give "". */
export function rowTexts(state: ProtocolState): string[] {
  return state.display.rows.map((row) =>
    row.items
      .filter((item): item is TextItem => item.t === 'text')
      .sort((a, b) => a.x - b.x || a.y - b.y)
      .map((item) => item.text)
      .join(' '));
}

/** Build a key command. */
export function keyCommand(id: number | string, action: KeyAction, key: string): KeyCommand {
  return { type: 'key', id, action, key };
}

/** Build an arm or disarm command. */
export function txCommand(id: number | string, action: TxAction): TxCommand {
  return { type: 'tx', id, action };
}

/** Build a PTT command. */
export function pttCommand(id: number | string, action: PttAction): PttCommand {
  return { type: 'ptt', id, action };
}

/** Build a function command. */
export function functionCommand(id: number | string, fn: string): FunctionCommand {
  return { type: 'function', id, function: fn };
}

/** Build a direct control command; slot and value are left out when not given. */
export function controlCommand(id: number | string, control: string, slot?: number | null, value?: string | null): ControlCommand {
  const command: ControlCommand = { type: 'control', id, control };
  if (slot !== undefined && slot !== null) {
    command.slot = slot;
  }
  if (value !== undefined && value !== null) {
    command.value = value;
  }
  return command;
}
/** Format a frequency in Hz as MHz with five decimals (for example 145.50000 MHz), or a dash when unknown. */
export function formatFrequency(hz: number | null): string {
  return hz === null ? '—' : `${(hz / 1_000_000).toFixed(5)} MHz`;
}
