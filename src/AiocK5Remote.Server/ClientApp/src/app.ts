// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import { AiocSettingsView } from './aioc-settings.js';
import { AuditLogView } from './audit-log.js';
import { AudioPlayer } from './audio-player.js';
import { ControlSocket, type SocketStatus } from './control-socket.js';
import { KeypadTracker, SHORTCUTS, shortcutKey, type KeypadAction } from './keypad-logic.js';
import { PALETTES, renderLcd } from './lcd-renderer.js';
import { MemoryView } from './memory.js';
import { MenuBar } from './menus.js';
import { MicCapture } from './mic-capture.js';
import { levelToDbfs, meterFraction } from './mic-settings.js';
import {
  applyMessage, createState, formatFrequency, functionCommand, keyCommand, pttCommand, rowTexts, txCommand,
  type AckMessage, type ClientCommand,
} from './protocol.js';
import { PttTracker, armToggleKey, isTextEntry, type PttTrackerAction } from './ptt-logic.js';
import { RadioMemoryBar } from './radio-memory-bar.js';
import { RadioSettingsView } from './radio-settings.js';
import { smeter } from './smeter.js';
import {
  ALLOWED_BANDS, RADIO_STATE_LABELS, armStateText, lcdOverlay, pttBlockedReason, radioInfo, txIndicator, txSafeguards,
  type InfoRow, type PttBlockedReason,
} from './status-logic.js';
import { TAB_ORDER, effectiveTab, tabKeyTarget, type TabId } from './tabs-logic.js';
import { functionButtons, functionKeyLabel, panelsFor, radioName } from './ui-profile.js';

/**
 * The console page, built from the radio profile the server announces in hello (panels shown only when the radio
 * supports them). A sticky top bar holds the tabs (Operate, Radio settings, Memory, AIOC, Log), the settings menus
 * (RX audio, microphone, Arm TX with the read-only TX safeguards, radio information), the connection badge, small RX
 * and microphone meters, the TX indicator, fullscreen and log out. The Operate tab has the readout tiles, the
 * mirrored LCD (canvas plus a text copy for screen readers) with the status indicators, the keypad, the transmit
 * panel (PTT button, on-air lamp, microphone summary) and the function buttons; the Radio settings and Memory tabs
 * (only for a radio whose memory aioc-k5-remote can read and write) the radio memory bar, the radio settings, the memory
 * channels, the scan list settings and the scan activity log; the AIOC tab the AIOC settings; the Log tab the TX
 * audit log. Space is PTT on every tab, and switching tabs never keys or unkeys. PTT reaches the radio only when TX
 * is enabled in the server configuration and armed on this page; the server's TX guard has the last word.
 */

function byId<T extends HTMLElement>(id: string): T {
  const element = document.getElementById(id);
  if (element === null) {
    throw new Error(`Missing element #${id}`);
  }
  return element as T;
}

const badge = byId<HTMLSpanElement>('connection-badge');
const uiSilent = byId<HTMLSpanElement>('ui-silent');
const logout = byId<HTMLButtonElement>('logout');
const txAlert = byId<HTMLDivElement>('tx-alert');
const firmwareWarning = byId<HTMLDivElement>('firmware-warning');
const txNotice = byId<HTMLDivElement>('tx-notice');
const txNoticeText = byId<HTMLSpanElement>('tx-notice-text');
const txNoticeArm = byId<HTMLButtonElement>('tx-notice-arm');
const lcd = byId<HTMLCanvasElement>('lcd');
const lcdText = byId<HTMLDivElement>('lcd-text');
const lcdWaiting = byId<HTMLParagraphElement>('lcd-waiting');
const indicators = byId<HTMLUListElement>('status-indicators');
const battery = byId<HTMLSpanElement>('battery');
const meter = byId<HTMLDivElement>('smeter');
const meterBar = byId<HTMLDivElement>('smeter-bar');
const meterLabel = byId<HTMLSpanElement>('smeter-label');
const keypad = byId<HTMLDivElement>('keypad');
const ptt = byId<HTMLButtonElement>('ptt');
const txArm = byId<HTMLInputElement>('tx-arm');
const txReason = byId<HTMLParagraphElement>('tx-reason');
const txStateText = byId<HTMLParagraphElement>('tx-state');
const frequencyValue = byId<HTMLSpanElement>('frequency-value');
const voxWarning = byId<HTMLDivElement>('vox-warning');
const functionButtonsBox = byId<HTMLDivElement>('function-buttons');
const radioNameText = byId<HTMLSpanElement>('radio-name');
const tablist = byId<HTMLDivElement>('tablist');
const tabs: Readonly<Record<TabId, HTMLButtonElement>> = {
  operate: byId<HTMLButtonElement>('tab-operate'),
  radio: byId<HTMLButtonElement>('tab-radio'),
  memory: byId<HTMLButtonElement>('tab-memory'),
  aioc: byId<HTMLButtonElement>('tab-aioc'),
  log: byId<HTMLButtonElement>('tab-log'),
};
const views: Readonly<Record<TabId, HTMLElement>> = {
  operate: byId<HTMLElement>('view-operate'),
  radio: byId<HTMLElement>('view-radio'),
  memory: byId<HTMLElement>('view-memory'),
  aioc: byId<HTMLElement>('aioc-view'),
  log: byId<HTMLElement>('view-log'),
};
const txIndicatorText = byId<HTMLSpanElement>('tx-indicator');
const readoutTx = byId<HTMLSpanElement>('readout-tx');
const txArmState = byId<HTMLSpanElement>('tx-arm-state');
const txArmOpen = byId<HTMLButtonElement>('tx-arm-open');
const onAir = byId<HTMLSpanElement>('on-air');
const txSafeguardsList = byId<HTMLDListElement>('tx-safeguards');
const txLimits = byId<HTMLParagraphElement>('tx-limits');
const radioInfoList = byId<HTMLDListElement>('radio-info');
const rxMini = byId<HTMLDivElement>('rx-mini');
const rxMiniBar = byId<HTMLDivElement>('rx-mini-bar');
const micMini = byId<HTMLDivElement>('mic-mini');
const micMiniBar = byId<HTMLDivElement>('mic-mini-bar');
const micSummaryDevice = byId<HTMLElement>('mic-summary-device');
const micSummaryGain = byId<HTMLElement>('mic-summary-gain');
const micOpen = byId<HTMLButtonElement>('mic-open');
const fullscreen = byId<HTMLButtonElement>('fullscreen');
const micEnable = byId<HTMLButtonElement>('mic-enable');
const micDevice = byId<HTMLSelectElement>('mic-device');
const micGain = byId<HTMLInputElement>('mic-gain');
const micMeter = byId<HTMLDivElement>('mic-meter');
const micMeterBar = byId<HTMLDivElement>('mic-meter-bar');
const micEcho = byId<HTMLInputElement>('mic-echo');
const micNoise = byId<HTMLInputElement>('mic-noise');
const micAgc = byId<HTMLInputElement>('mic-agc');
const micStatus = byId<HTMLSpanElement>('mic-status');
const audioStart = byId<HTMLButtonElement>('audio-start');
const volume = byId<HTMLInputElement>('volume');
const mute = byId<HTMLButtonElement>('mute');
const audioStatus = byId<HTMLSpanElement>('audio-status');

const lcdContext = lcd.getContext('2d');
const state = createState();
const tracker = new KeypadTracker();
const pttTracker = new PttTracker();
let socketStatus: SocketStatus = 'closed';
let commandId = 0;
let renderPending = false;
/** The id of the last PTT down, so a refusal (for example outside-band) ends the local hold. */
let pendingDown: number | null = null;
let wasKeyed = false;
let functionsFor: string | null = null;
/** The selected tab; the page always starts on Operate. */
let selectedTab: TabId = 'operate';

/** How often the page renews its session cookie (the server's idle limit is much longer). */
const SESSION_PING_MS = 15 * 60 * 1000;

/** How long the "PTT not allowed" notice stays up. */
const TX_NOTICE_MS = 5000;

const UNKEY_REASONS: Readonly<Record<string, string>> = {
  operator: 'released',
  'dead-man': 'the heartbeat stopped (dead-man)',
  timeout: 'the transmission time-out was reached; wait for the cool-down',
  'client-disconnected': 'the page disconnected',
  logout: 'logged out',
  'server-starting': 'the server started',
  'server-stopping': 'the server stopped',
  'key-failed': 'keying failed',
  'band-violation': 'the frequency left the allowed bands',
};

const ERROR_TEXTS: Readonly<Record<string, string>> = {
  'tx-disabled': 'TX is disabled in the server configuration.',
  'not-armed': 'Arm TX first.',
  'frequency-unknown': 'The radio frequency is unknown (show a VFO frequency on the radio).',
  'outside-band': 'The frequency is outside the allowed bands (144-146 and 430-440 MHz).',
  'cool-down': 'Cool-down after the time-out; try again shortly.',
  'lease-held': 'Another page is transmitting.',
  'unkey-failed-previously': 'An earlier unkey failed; TX is blocked until the radio is confirmed safe.',
  'unkey-in-progress': 'The radio is being unkeyed; try again.',
  'key-failed': 'Keying the radio failed.',
  'not-connected': 'The radio is not connected.',
  'memory-busy': 'The radio memory is being read or written; PTT is blocked for a few seconds.',
};
let lastTxError: string | null = null;

const INDICATOR_LABELS: Readonly<Record<string, string>> = {
  'power-save': 'Power save',
  noaa: 'NOAA',
  'dtmf-killed': 'DTMF killed',
  'fm-radio': 'FM radio',
  voice: 'Voice',
  'dual-watch': 'Dual watch',
  'dual-watch-standby': 'Dual watch (standby)',
  'cross-band': 'Cross band',
  vox: 'VOX',
  'key-lock': 'Key lock',
  'f-key': 'F',
  charging: 'Charging',
};

/** VOX can key the radio from its microphone input, so it is shown as a warning. */
const WARNING_INDICATORS = new Set(['vox']);

function indicatorLabel(id: string): string {
  if (id.startsWith('scan:')) {
    return `Scan ${id.slice(5)}`;
  }
  return INDICATOR_LABELS[id] ?? id;
}

// ---- Rendering ------------------------------------------------------------------------------------------------

function scheduleRender(): void {
  if (!renderPending) {
    renderPending = true;
    requestAnimationFrame(() => {
      renderPending = false;
      render();
    });
  }
}

function resizeLcd(): void {
  const width = Math.max(1, Math.round(lcd.clientWidth * window.devicePixelRatio));
  const height = Math.round(width / 2);
  if (lcd.width !== width || lcd.height !== height) {
    lcd.width = width;
    lcd.height = height;
  }
}

function renderBadge(): void {
  let name: string;
  let text: string;
  if (socketStatus !== 'open') {
    name = socketStatus === 'connecting' ? 'connecting' : 'disconnected';
    text = socketStatus === 'connecting' ? 'Connecting to server' : 'Server disconnected';
  } else {
    name = state.connection?.state ?? 'disconnected';
    text = RADIO_STATE_LABELS[name] ?? name;
  }
  badge.className = `badge badge-${name}`;
  badge.textContent = text;
}

function renderBanners(): void {
  txAlert.hidden = state.txAlert === null;
  txAlert.textContent = state.txAlert ?? '';

  const connection = state.connection;
  let warning = connection?.warning ?? null;
  if (warning === null && connection !== null && connection.firmware !== null && !connection.firmware.supported) {
    warning = `Firmware ${connection.firmware.version} is not a supported version.`;
  }
  firmwareWarning.hidden = warning === null;
  firmwareWarning.textContent = warning ?? '';

  uiSilent.hidden = !(socketStatus === 'open' && connection?.state === 'connected' && !connection.uiStreamActive);
}

function renderLcdText(): void {
  const lines = rowTexts(state).filter((line) => line.trim() !== '');
  lcdText.replaceChildren(...lines.map((line) => {
    const p = document.createElement('p');
    p.textContent = line;
    return p;
  }));
}

function renderStatus(): void {
  const status = state.status;
  const items: { label: string; warning: boolean }[] = [];
  if (status !== null) {
    if (status.rx) {
      items.push({ label: 'RX', warning: false });
    }
    if (status.tx) {
      items.push({ label: 'TX (radio)', warning: true });
    }
    for (const id of status.indicators) {
      items.push({ label: indicatorLabel(id), warning: WARNING_INDICATORS.has(id) });
    }
  }
  indicators.replaceChildren(...items.map((item) => {
    const li = document.createElement('li');
    li.textContent = item.label;
    if (item.warning) {
      li.className = 'indicator-warning';
    }
    return li;
  }));
  battery.textContent = status?.battery != null ? `${status.battery.toFixed(2)} V` : '';
}

function renderSignal(): void {
  const reading = state.signal === null ? { fraction: 0, label: 'S0' } : smeter(state.signal.level, state.signal.over);
  meterBar.style.width = `${(reading.fraction * 100).toFixed(1)}%`;
  meterLabel.textContent = reading.label;
  meter.setAttribute('aria-valuenow', reading.fraction.toFixed(2));
  meter.setAttribute('aria-valuetext', reading.label);
  rxMiniBar.style.width = meterBar.style.width;
  rxMini.setAttribute('aria-valuenow', reading.fraction.toFixed(2));
  rxMini.setAttribute('aria-valuetext', reading.label);
}

function renderKeys(): void {
  const known = state.hello?.keys;
  for (const button of keypad.querySelectorAll<HTMLButtonElement>('button[data-key]')) {
    const key = button.dataset.key ?? '';
    button.disabled = known !== undefined && !known.includes(key);
    button.classList.toggle('held', tracker.heldKey === key);
  }
}

function renderPanels(): void {
  const visible = panelsFor(state.hello);
  for (const element of document.querySelectorAll<HTMLElement>('[data-panel]')) {
    const panel = element.dataset.panel as keyof typeof visible;
    element.hidden = !(visible[panel] ?? false);
  }
  radioNameText.textContent = radioName(state.hello);
  renderTabs();
}

function tabVisibility(): Record<TabId, boolean> {
  const panels = panelsFor(state.hello);
  return { operate: true, radio: panels['radio-settings'], memory: panels.memory, aioc: panels['aioc-settings'], log: true };
}

// The tab buttons' visibility is set here only (they carry no data-panel).
function renderTabs(): void {
  const visible = tabVisibility();
  // A selected tab that is no longer offered falls back (to Operate) and stays there.
  selectedTab = effectiveTab(selectedTab, visible);
  for (const id of TAB_ORDER) {
    const active = id === selectedTab;
    tabs[id].hidden = !visible[id];
    tabs[id].setAttribute('aria-selected', String(active));
    tabs[id].tabIndex = active ? 0 : -1;
    views[id].hidden = !active;
  }
  syncMemoryViews();
}

// The radio memory bar sits in whichever of Radio settings / Memory is shown and polls only then; each view loads
// on its first show. Cheap when nothing changed (render() runs on every display update).
function syncMemoryViews(): void {
  const memoryTab = selectedTab === 'radio' || selectedTab === 'memory';
  memoryBar.attach(memoryTab ? views[selectedTab] : null);
  radioSettings.setActive(selectedTab === 'radio');
  memoryView.setActive(selectedTab === 'memory');
}

function renderInfoList(list: HTMLDListElement, rows: readonly InfoRow[]): void {
  // Rebuilt only when a value changed, so an open menu is not re-created on every display update.
  const key = JSON.stringify(rows);
  if (list.dataset.rows === key) {
    return;
  }
  list.dataset.rows = key;
  list.replaceChildren(...rows.map((row) => {
    const item = document.createElement('div');
    const dt = document.createElement('dt');
    dt.textContent = row.label;
    const dd = document.createElement('dd');
    dd.textContent = row.value;
    item.append(dt, dd);
    return item;
  }));
}

function renderRadioInfo(): void {
  renderInfoList(radioInfoList, radioInfo(state.hello, state.connection));
}

function renderFunctions(): void {
  const hello = state.hello;
  const key = hello === null ? null : hello.connectionId;
  if (key === functionsFor) {
    return;
  }
  functionsFor = key;
  functionButtonsBox.replaceChildren(...functionButtons(hello).map((fn) => {
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'function-button';
    button.textContent = fn.label;
    button.title = fn.description;
    const keyLabel = functionKeyLabel(fn);
    if (keyLabel !== '') {
      const small = document.createElement('small');
      small.textContent = keyLabel;
      button.append(small);
    }
    button.addEventListener('click', () => send(functionCommand(++commandId, fn.id)));
    return button;
  }));
}

function pttAllowed(): boolean {
  const tx = state.tx;
  return socketStatus === 'open' && state.connection?.state === 'connected' && tx !== null && tx.serverEnabled && tx.armed;
}

// A hold that stops being allowed (radio link lost, server disarm) is released with an explicit up at once, so it
// never lasts until a pointer event, a blur or the time-out (an extra up is answered with a harmless not-keyed). A
// pending hold (down not sent yet) just ends.
function releaseIfNotAllowed(): void {
  if (pttTracker.isHeld && !pttAllowed()) {
    sendPtt(pttTracker.notAllowed());
    scheduleRender();
  }
}

/** The reason PTT is not allowed, for the notice and the transmit panel. */
function blockedReason(): PttBlockedReason | null {
  return pttBlockedReason({ socketOpen: socketStatus === 'open', connection: state.connection, hello: state.hello, tx: state.tx });
}

let noticeTimer: number | null = null;
/** The text of the last blocked press, shown in the transmit panel until the next allowed press. */
let blockedText: string | null = null;

/**
 * A press while PTT is not allowed: show why in the top-bar notice (visible on every tab, with "Arm TX…" when arming
 * is the fix) and report it to the server's audit log once per press. Nothing is keyed.
 */
function pttBlocked(): void {
  const reason = blockedReason();
  if (reason === null) {
    return;
  }
  blockedText = reason.text;
  txNoticeText.textContent = reason.text;
  txNoticeArm.hidden = reason.code !== 'not-armed';
  txNotice.hidden = false;
  if (noticeTimer !== null) {
    window.clearTimeout(noticeTimer);
  }
  noticeTimer = window.setTimeout(hideTxNotice, TX_NOTICE_MS);
  if (socketStatus === 'open') {
    send(pttCommand(++commandId, 'blocked'));
  }
  scheduleRender();
}

function hideTxNotice(): void {
  if (noticeTimer !== null) {
    window.clearTimeout(noticeTimer);
    noticeTimer = null;
  }
  txNotice.hidden = true;
  blockedText = null;
  scheduleRender();
}

function renderTx(): void {
  const tx = state.tx;
  const hello = state.hello;
  txReason.textContent = hello?.tx.reason ?? '';
  txArm.disabled = !(hello?.tx.enabled ?? false) || socketStatus !== 'open';
  txArm.checked = tx?.armed ?? false;
  const allowed = pttAllowed();
  // Never disabled: a press while not allowed shows why (pttBlocked), and a held pointer's pointerup always arrives.
  ptt.setAttribute('aria-disabled', String(!allowed));
  const keyed = tx?.state === 'keyed';
  ptt.classList.toggle('keyed', keyed);
  ptt.setAttribute('aria-pressed', String(pttTracker.isHeld));
  ptt.textContent = keyed ? 'TRANSMITTING' : allowed ? 'PTT' : 'PTT (not armed)';

  let text: string;
  if (keyed) {
    text = 'Transmitting.';
  } else if (tx?.holder === 'other') {
    text = 'Another page is transmitting.';
  } else if (blockedText !== null) {
    text = blockedText;
  } else if (lastTxError !== null) {
    text = ERROR_TEXTS[lastTxError] ?? `Refused: ${lastTxError}.`;
  } else if (pttTracker.lastShortPress) {
    text = 'Hold PTT to transmit (a short tap does not key the radio).';
  } else if (pttTracker.isHeld && !pttTracker.isDown) {
    text = 'Keying…';
  } else if (tx?.lastEnd != null) {
    text = `Last transmission ended: ${UNKEY_REASONS[tx.lastEnd.reason] ?? tx.lastEnd.reason}.`;
  } else {
    text = allowed ? 'Ready.' : '';
  }
  txStateText.textContent = text;

  const hz = tx?.frequencyHz ?? null;
  frequencyValue.textContent = formatFrequency(hz) + (tx?.inBand === false ? ' (outside the allowed bands)' : '');
  voxWarning.hidden = !(state.status?.indicators.includes('vox') ?? false);

  // Read-only mirrors of the TX state for the top bar, the readout tile, the transmit panel and the TX menu.
  const indicator = txIndicator({ socketOpen: socketStatus === 'open', connection: state.connection, hello, tx });
  txIndicatorText.className = `tx-ind tx-ind-${indicator.state}`;
  txIndicatorText.textContent = indicator.label;
  txIndicatorText.title = text;
  readoutTx.className = `readout-value tx-ind-${indicator.state}`;
  readoutTx.textContent = indicator.label;
  txArmState.textContent = armStateText(hello, tx);
  onAir.classList.toggle('on', keyed);
  renderInfoList(txSafeguardsList, txSafeguards(hello, tx));
  txLimits.textContent = `Allowed bands: ${ALLOWED_BANDS}.`;
}

function render(): void {
  renderPanels();
  renderFunctions();
  renderTx();
  renderBadge();
  renderBanners();
  renderRadioInfo();
  // A hidden tab has no size; render() runs on every tab switch, so the LCD is drawn again when Operate returns.
  if (lcdContext !== null && lcd.clientWidth > 0) {
    resizeLcd();
    renderLcd(lcdContext, state, PALETTES.console, lcd.width);
  }
  // Instead of a blank LCD: why there is nothing to show yet (server or radio link, or the radio's first redraw).
  const overlay = lcdOverlay(socketStatus, state.connection);
  lcdWaiting.hidden = overlay === null;
  lcdWaiting.textContent = overlay ?? '';
  renderLcdText();
  renderStatus();
  renderSignal();
  renderKeys();
}

// ---- Control socket -------------------------------------------------------------------------------------------

function onAck(ack: AckMessage): void {
  if (pendingDown !== null && ack.id === pendingDown) {
    pendingDown = null;
    if (!ack.ok) {
      // Refused (for example outside-band): forget the hold, the radio was never keyed.
      pttTracker.ended();
    }
  }
  if (!ack.ok && ack.error !== undefined && ack.error in ERROR_TEXTS) {
    lastTxError = ack.error;
  }
}

const control = new ControlSocket(
  (message) => {
    const type = applyMessage(state, message);
    if (type === 'hello' && state.hello !== null) {
      mic.attach(state.hello.connectionId);
    }
    if (type === 'ack' && state.lastAck !== null) {
      onAck(state.lastAck);
    }
    const keyed = state.tx?.state === 'keyed';
    if (keyed) {
      lastTxError = null;
    }
    if (wasKeyed && !keyed && pttTracker.isDown) {
      // The server ended the transmission (dead-man, time-out, band): release and press again to transmit.
      pttTracker.ended();
    }
    wasKeyed = keyed;
    releaseIfNotAllowed();
    if (type !== null) {
      scheduleRender();
    }
  },
  (status) => {
    socketStatus = status;
    if (status !== 'open') {
      // The server releases a held key and unkeys when the socket closes; the new connection starts disarmed.
      tracker.reset();
      pttTracker.socketClosed();
      pendingDown = null;
      wasKeyed = false;
    }
    scheduleRender();
  },
);

function send(command: ClientCommand): void {
  control.send(command);
}

function sendKey(action: KeypadAction | null): void {
  if (action === null) {
    return;
  }
  send(keyCommand(++commandId, action.action, action.key));
  renderKeys();
}

function sendPtt(action: PttTrackerAction | null): void {
  if (action === null) {
    return;
  }
  const id = ++commandId;
  if (action === 'down') {
    pendingDown = id;
    lastTxError = null;
  }
  send(pttCommand(id, action));
  scheduleRender();
}

// ---- Keypad ---------------------------------------------------------------------------------------------------

function keyOf(target: EventTarget | null): { button: HTMLButtonElement; key: string } | null {
  const button = target instanceof Element ? target.closest<HTMLButtonElement>('button[data-key]') : null;
  if (button === null || button.disabled || !keypad.contains(button)) {
    return null;
  }
  return { button, key: button.dataset.key ?? '' };
}

keypad.addEventListener('pointerdown', (event) => {
  const hit = keyOf(event.target);
  if (hit === null || event.button !== 0) {
    return;
  }
  event.preventDefault();
  hit.button.setPointerCapture(event.pointerId);
  sendKey(tracker.pointerDown(event.pointerId, hit.key));
});
keypad.addEventListener('pointerup', (event) => sendKey(tracker.pointerUp(event.pointerId)));
keypad.addEventListener('pointercancel', (event) => sendKey(tracker.pointerCancel(event.pointerId)));
keypad.addEventListener('lostpointercapture', (event) => sendKey(tracker.pointerCancel(event.pointerId)));
keypad.addEventListener('contextmenu', (event) => event.preventDefault());

// Enter on a focused key holds it; Space is always PTT, never a keypad key.
keypad.addEventListener('keydown', (event) => {
  if (event.key !== 'Enter') {
    return;
  }
  const hit = keyOf(event.target);
  if (hit === null) {
    return;
  }
  event.preventDefault();
  event.stopPropagation();
  if (!event.repeat) {
    sendKey(tracker.keyDown(hit.key));
  }
});
keypad.addEventListener('keyup', (event) => {
  if (event.key === 'Enter') {
    event.preventDefault();
    sendKey(tracker.keyUp());
  }
});
keypad.addEventListener('focusout', () => sendKey(tracker.keyUp()));

// PC keyboard shortcuts for the radio keys (SHORTCUTS in keypad-logic). Never mapped to PTT, never inside a dialog.
function shortcutTarget(event: KeyboardEvent): string | null {
  const target = event.target;
  return shortcutKey({
    key: event.key,
    ctrl: event.ctrlKey,
    alt: event.altKey,
    meta: event.metaKey,
    inField: target instanceof HTMLInputElement || target instanceof HTMLTextAreaElement || target instanceof HTMLSelectElement,
    onButton: target instanceof HTMLButtonElement,
    inOpenDialog: target instanceof Element && target.closest('dialog[open]') !== null,
  });
}

function shortcutButton(key: string): HTMLButtonElement | null {
  return keypad.querySelector<HTMLButtonElement>(`button[data-key="${key}"]`);
}

document.addEventListener('keydown', (event) => {
  const key = shortcutTarget(event);
  if (key === null) {
    return;
  }
  event.preventDefault();
  if (!event.repeat) {
    sendKey(tracker.keyDown(key));
    shortcutButton(key)?.classList.add('pressed');
  }
});
document.addEventListener('keyup', (event) => {
  const key = SHORTCUTS[event.key];
  if (key === undefined || tracker.heldKey !== key) {
    return;
  }
  event.preventDefault();
  sendKey(tracker.keyUp());
  shortcutButton(key)?.classList.remove('pressed');
});

window.addEventListener('blur', () => {
  sendKey(tracker.blur());
  sendPtt(pttTracker.blur());
});
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'hidden') {
    sendKey(tracker.visibilityHidden());
    sendPtt(pttTracker.visibilityHidden());
  }
});

// ---- PTT: the on-screen button (hold) or Space while the page has focus -----------------------------------------

// Space is text only in text fields; on the Arm TX checkbox, the gain slider, the mic select or a button it is PTT.
function spaceTypesText(target: EventTarget | null): boolean {
  return target instanceof HTMLElement && isTextEntry(target);
}

// The button is never disabled (aria-disabled only), so a press while PTT is not allowed shows why instead of
// doing nothing; that press is reported to the server's audit log and never keys.
ptt.addEventListener('pointerdown', (event) => {
  if (event.button !== 0) {
    return;
  }
  event.preventDefault();
  if (!pttAllowed()) {
    pttBlocked();
    return;
  }
  hideTxNotice();
  ptt.setPointerCapture(event.pointerId);
  sendPtt(pttTracker.buttonDown(event.pointerId, performance.now()));
  scheduleRender();
});
ptt.addEventListener('pointerup', (event) => sendPtt(pttTracker.pointerUp(event.pointerId)));
ptt.addEventListener('pointercancel', (event) => sendPtt(pttTracker.pointerCancel(event.pointerId)));
ptt.addEventListener('lostpointercapture', (event) => sendPtt(pttTracker.lostPointerCapture(event.pointerId)));
ptt.addEventListener('contextmenu', (event) => event.preventDefault());

document.addEventListener('keydown', (event) => {
  if (event.key !== ' ' || event.ctrlKey || event.altKey || event.metaKey || spaceTypesText(event.target)) {
    return;
  }
  // Space never scrolls or activates a focused button here: it is PTT.
  event.preventDefault();
  if (pttAllowed()) {
    if (!event.repeat) {
      hideTxNotice();
    }
    sendPtt(pttTracker.spaceDown(event.repeat, performance.now()));
    scheduleRender();
  } else if (!event.repeat) {
    pttBlocked();
  }
});
document.addEventListener('keyup', (event) => {
  if (event.key !== ' ') {
    return;
  }
  if (!spaceTypesText(event.target)) {
    // Also keeps a focused checkbox or button from toggling or activating on keyup.
    event.preventDefault();
  }
  sendPtt(pttTracker.spaceUp());
});

// Every 50 ms: a press held for PTT_HOLD_MS sends down, then heartbeats every 250 ms (the server's dead-man is 750 ms).
window.setInterval(() => {
  releaseIfNotAllowed();
  const now = performance.now();
  if (pttTracker.isHeld && !pttTracker.isDown) {
    sendPtt(pttTracker.tick(now));
  } else if (pttTracker.heartbeatDue(now)) {
    send(pttCommand(++commandId, 'heartbeat'));
  }
}, 50);

txArm.addEventListener('change', () => {
  if (!txArm.checked) {
    pttTracker.disarm();
  }
  send(txCommand(++commandId, txArm.checked ? 'arm' : 'disarm'));
});

// Keyboard path to a checkbox (Arm TX, the mic options): Enter on the focused box toggles it. Space on it is PTT and
// never toggles it.
function enterToggles(box: HTMLInputElement): void {
  box.addEventListener('keydown', (event) => {
    if (!armToggleKey(event)) {
      return;
    }
    event.preventDefault();
    event.stopPropagation();
    if (!box.disabled) {
      box.checked = !box.checked;
      box.dispatchEvent(new Event('change', { bubbles: true }));
    }
  });
}

enterToggles(txArm);

// ---- Microphone -----------------------------------------------------------------------------------------------

const mic = new MicCapture(
  {
    devices: (devices, selected) => {
      micDevice.replaceChildren(...devices.map((device, index) => {
        const option = document.createElement('option');
        option.value = device.deviceId;
        option.textContent = device.label || `Microphone ${index + 1}`;
        option.selected = device.deviceId === selected;
        return option;
      }));
      micDevice.disabled = devices.length === 0;
      renderMicSummary();
    },
    level: (peak) => {
      const dbfs = levelToDbfs(peak);
      const width = `${(meterFraction(dbfs) * 100).toFixed(1)}%`;
      micMeterBar.style.width = width;
      micMeter.setAttribute('aria-valuenow', dbfs.toFixed(0));
      micMiniBar.style.width = width;
      micMini.setAttribute('aria-valuenow', dbfs.toFixed(0));
    },
    status: (text) => {
      micStatus.textContent = text;
    },
  },
  // TX audio is sent only while PTT is held and the server reports this page keyed; the server gate decides.
  () => pttTracker.isDown && state.tx?.state === 'keyed',
);
micGain.value = String(mic.gain);
micSummaryGain.textContent = `×${mic.gain.toFixed(2)}`;
micEcho.checked = mic.processing.echoCancellation;
micNoise.checked = mic.processing.noiseSuppression;
micAgc.checked = mic.processing.autoGainControl;

micEnable.addEventListener('click', () => {
  micEnable.disabled = true;
  mic.enable().then(
    () => {
      micEnable.textContent = 'Microphone enabled';
    },
    () => {
      micEnable.disabled = false;
    },
  );
});
micDevice.addEventListener('change', () => {
  renderMicSummary();
  void mic.selectDevice(micDevice.value);
});
micGain.addEventListener('input', () => {
  mic.gain = Number.parseFloat(micGain.value);
  micSummaryGain.textContent = `×${mic.gain.toFixed(2)}`;
});

// The transmit panel's read-only copy of the selected input.
function renderMicSummary(): void {
  const option = micDevice.selectedIndex >= 0 ? micDevice.options[micDevice.selectedIndex] : undefined;
  micSummaryDevice.textContent = option?.textContent || 'Not enabled';
}
for (const box of [micEcho, micNoise, micAgc]) {
  box.addEventListener('change', () => void mic.setProcessing({
    echoCancellation: micEcho.checked,
    noiseSuppression: micNoise.checked,
    autoGainControl: micAgc.checked,
  }));
  enterToggles(box);
}

// ---- Tabs, menus, radio memory, AIOC settings and the audit log -----------------------------------------------

const aiocSettings = new AiocSettingsView(() => state.hello?.connectionId ?? null);
const memoryBar = new RadioMemoryBar(() => state.hello?.connectionId ?? null);
const radioSettings = new RadioSettingsView(memoryBar, () => state.hello?.connectionId ?? null);
const memoryView = new MemoryView(memoryBar, () => state.hello?.connectionId ?? null);
const auditLog = new AuditLogView();
const menus = new MenuBar(byId<HTMLElement>('menubar'));

// Switching tabs only changes what is shown: it never sends PTT or key commands and keeps RX audio playing.
function selectTab(id: TabId): void {
  const changed = id !== selectedTab;
  selectedTab = id;
  menus.close();
  render();
  if (changed && selectedTab === 'aioc') {
    void aiocSettings.load();
  }
  if (changed && selectedTab === 'log') {
    void auditLog.load();
  }
}

for (const id of TAB_ORDER) {
  tabs[id].addEventListener('click', () => selectTab(id));
}

// ARIA tabs keyboard: ArrowLeft/ArrowRight (wrapping), Home and End; ArrowUp/ArrowDown stay radio shortcuts.
tablist.addEventListener('keydown', (event) => {
  if (event.ctrlKey || event.altKey || event.metaKey) {
    return;
  }
  const target = tabKeyTarget(event.key, selectedTab, tabVisibility());
  if (target === null) {
    return;
  }
  event.preventDefault();
  selectTab(target);
  tabs[target].focus();
});

txArmOpen.addEventListener('click', () => menus.open('menu-tx', txArm));
txNoticeArm.addEventListener('click', () => {
  hideTxNotice();
  menus.open('menu-tx', txArm);
});
micOpen.addEventListener('click', () => menus.open('menu-mic', micEnable.disabled ? micDevice : micEnable));

// ---- Audio ----------------------------------------------------------------------------------------------------

const player = new AudioPlayer((text) => {
  audioStatus.textContent = text;
});
volume.value = String(player.volume);
mute.setAttribute('aria-pressed', String(player.muted));
mute.textContent = player.muted ? 'Unmute' : 'Mute';

audioStart.addEventListener('click', () => {
  audioStart.disabled = true;
  player.start().then(
    () => {
      audioStart.textContent = 'Audio started';
    },
    () => {
      audioStart.disabled = false;
      audioStatus.textContent = 'Audio could not be started.';
    },
  );
});
volume.addEventListener('input', () => {
  player.volume = Number.parseFloat(volume.value);
});
mute.addEventListener('click', () => {
  player.muted = !player.muted;
  mute.setAttribute('aria-pressed', String(player.muted));
  mute.textContent = player.muted ? 'Unmute' : 'Mute';
});

// ---- Page -----------------------------------------------------------------------------------------------------

logout.addEventListener('click', () => {
  logout.disabled = true;
  fetch('/api/logout', { method: 'POST', credentials: 'same-origin' })
    .catch(() => undefined)
    .finally(() => {
      location.href = '/login';
    });
});

// Fullscreen only changes the layout (no key, no PTT); the button is hidden where the browser does not offer it.
fullscreen.hidden = !document.fullscreenEnabled;
fullscreen.addEventListener('click', () => {
  const change = document.fullscreenElement == null
    ? document.documentElement.requestFullscreen()
    : document.exitFullscreen();
  change.catch(() => undefined);
});
document.addEventListener('fullscreenchange', () => {
  fullscreen.setAttribute('aria-pressed', String(document.fullscreenElement != null));
  scheduleRender();
});

window.addEventListener('resize', scheduleRender);

// Keep the session cookie fresh while the page is open; a 401 means the session ended (logout or password change).
window.setInterval(() => {
  fetch('/api/session', { credentials: 'same-origin' })
    .then((response) => {
      if (response.status === 401) {
        location.href = '/login';
      }
    })
    .catch(() => undefined);
}, SESSION_PING_MS);

render();
control.connect();
