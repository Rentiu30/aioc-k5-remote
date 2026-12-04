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
import { OperateView } from './operate-view.js';
import { levelToDbfs, meterFraction } from './mic-settings.js';
import {
  applyMessage, createState, formatFrequency, functionCommand, keyCommand, pttCommand, rowTexts, txCommand,
  type AckMessage, type ClientCommand,
} from './protocol.js';
import { PttTracker, armToggleKey, isTextEntry, type PttTrackerAction } from './ptt-logic.js';
import {
  AUTO_ARM_KEY, AUTO_AUDIO_KEY, RX_GATE_KEY, armToggleText, audioToggleText, parsePreference, shouldAutoArm,
} from './quick-start-logic.js';
import { RadioMemoryBar } from './radio-memory-bar.js';
import { RadioSettingsView } from './radio-settings.js';
import { smeter } from './smeter.js';
import {
  ALLOWED_BANDS, RADIO_STATE_LABELS, armStateText, lcdOverlay, pttBlockedReason, radioInfo, txIndicator, txReadyText,
  txReasonText, txSafeguards, type InfoRow, type PttBlockedReason,
} from './status-logic.js';
import { TAB_ORDER, effectiveTab, tabKeyTarget, type TabId } from './tabs-logic.js';
import { lastEndText, radioRefusedText, txErrorText } from './tx-messages.js';
import { functionButtons, functionKeyLabel, panelsFor, radioName } from './ui-profile.js';

/**
 * The console page, built from the radio profile the server announces in hello (panels shown only when the radio
 * supports them). A sticky top bar holds the tabs (Operate, Radio settings, Memory, AIOC, Log), the settings menus
 * (RX audio, microphone, Arm TX with the read-only TX safeguards, radio information), the connection badge, small RX
 * and microphone meters, the TX indicator, fullscreen and log out. The Operate tab has the readout tiles, the slot
 * cards A and B with their direct controls and the action row (operate-view.ts), the radio screen view (the mirrored
 * LCD, a canvas plus a text copy for screen readers, with the status indicators, and the keypad; it opens with Radio
 * menu or for the radio's own screens, and is always shown for a radio without slot cards), the transmit panel (PTT
 * button, on-air lamp, microphone summary) and, without slot cards, the function buttons; the Radio settings and Memory tabs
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
const txReason = byId<HTMLParagraphElement>('tx-reason');
const txStateText = byId<HTMLParagraphElement>('tx-state');
const frequencyValue = byId<HTMLSpanElement>('frequency-value');
const readouts = byId<HTMLElement>('readouts');
const txFrequencyRow = byId<HTMLParagraphElement>('tx-frequency-row');
const txFrequency = byId<HTMLSpanElement>('tx-frequency');
const txArmRow = byId<HTMLDivElement>('tx-arm-row');
const batteryStatus = byId<HTMLSpanElement>('battery-status');
const voxWarning = byId<HTMLDivElement>('vox-warning');
const functionButtonsBox = byId<HTMLDivElement>('function-buttons');
const functionsPanel = byId<HTMLElement>('functions');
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
const readoutTx = byId<HTMLSpanElement>('readout-tx');
const txArmState = byId<HTMLSpanElement>('tx-arm-state');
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
const quickAudio = byId<HTMLButtonElement>('quick-audio');
const rxGate = byId<HTMLInputElement>('rx-gate');
const quickArm = byId<HTMLButtonElement>('quick-arm');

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
  const panels = panelsFor(state.hello);
  batteryStatus.textContent = battery.textContent === '' ? '' : `Battery ${battery.textContent}`;
  batteryStatus.hidden = batteryStatus.textContent === '' || !(panels.slots && panels.lcd);
}

/** The radio receives now: its status bar RX flag, or a slot showing the RX label. */
function receivingNow(): boolean {
  return state.status?.rx === true || (state.screen?.slots.some((s) => s.present && s.receiving) ?? false);
}

/** How long the audio stays open after reception ends (the end of a word is not cut). */
const RX_GATE_HANG_MS = 300;
let lastRxAt = -Infinity;
let gateTimer: number | null = null;

/**
 * The RX audio squelch: with "Mute when nothing is received" on, the audio plays only while the radio receives (or
 * plays FM broadcast), so the AIOC input's hiss is not heard while the radio's squelch is closed.
 */
function renderGate(): void {
  const now = performance.now();
  if (receivingNow() || state.screen?.fmRadio === true) {
    lastRxAt = now;
  }
  const hang = RX_GATE_HANG_MS - (now - lastRxAt);
  player.gate = !rxGate.checked || hang > 0;
  if (hang > 0 && gateTimer === null) {
    gateTimer = window.setTimeout(() => {
      gateTimer = null;
      scheduleRender();
    }, hang + 10);
  }
}

function renderSignal(): void {
  // The last reading stays in the state after reception ends; it is not shown then.
  const reading = state.signal === null || !receivingNow()
    ? { fraction: 0, label: 'S0' }
    : smeter(state.signal.level, state.signal.over, state.signal.dbm ?? null);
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
  // The slot cards and the action row replace the function buttons. They also replace the readout tiles: the signal
  // is in the cards, the TX state in the top bar, the TX frequency in the transmit panel, the battery in the status bar.
  if (visible.slots) {
    functionsPanel.hidden = true;
  }
  readouts.hidden = visible.slots;
  txFrequencyRow.hidden = !(visible.slots && visible.frequency);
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
 * A press while PTT is not allowed: show why in the top-bar notice (visible on every tab, with a one-click "Arm TX" when arming
 * is the fix) and report it to the server's audit log once per press. Nothing is keyed.
 */
function pttBlocked(): void {
  const reason = blockedReason();
  if (reason === null) {
    return;
  }
  showTxNotice(reason.text, reason.code === 'not-armed');
  if (socketStatus === 'open') {
    send(pttCommand(++commandId, 'blocked'));
  }
  scheduleRender();
}

/** Show a notice in the top bar (visible on every tab) and in the transmit panel; "Arm TX" only when arming is the fix. */
function showTxNotice(text: string, offerArm: boolean): void {
  blockedText = text;
  txNoticeText.textContent = text;
  txNoticeArm.hidden = !offerArm;
  txNotice.hidden = false;
  if (noticeTimer !== null) {
    window.clearTimeout(noticeTimer);
  }
  noticeTimer = window.setTimeout(hideTxNotice, TX_NOTICE_MS);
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
  const reason = txReasonText(hello, tx);
  txReason.textContent = reason;
  txReason.hidden = reason === '';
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
    text = txErrorText(lastTxError) ?? `Refused: ${lastTxError}.`;
  } else if (pttTracker.lastShortPress) {
    text = 'Hold PTT to transmit (a short tap does not key the radio).';
  } else if (pttTracker.isHeld && !pttTracker.isDown) {
    text = 'Keying…';
  } else if (tx?.lastEnd != null) {
    text = lastEndText(tx.lastEnd);
  } else {
    text = allowed ? txReadyText(tx) : '';
  }
  txStateText.textContent = text;

  const hz = tx?.frequencyHz ?? null;
  frequencyValue.textContent = formatFrequency(hz) + (tx?.inBand === false ? ' (outside the allowed bands)' : '');
  txFrequency.textContent = frequencyValue.textContent;
  // The arm state line only where arming is possible (the reason line says why it is not); the top-bar toggle arms.
  txArmRow.hidden = !(hello?.tx.enabled ?? false);
  voxWarning.hidden = !(state.status?.indicators.includes('vox') ?? false);

  // Read-only mirrors of the TX state for the readout tile and the transmit panel.
  const indicator = txIndicator({ socketOpen: socketStatus === 'open', connection: state.connection, hello, tx });
  readoutTx.className = `readout-value tx-ind-${indicator.state}`;
  readoutTx.textContent = indicator.label;
  txArmState.textContent = armStateText(hello, tx);
  // The top-bar toggle is the TX state too: armed or not, ON AIR while keyed, TX BUSY while another page transmits.
  const armed = tx?.armed === true;
  quickArm.hidden = !(hello?.tx.enabled ?? false);
  quickArm.disabled = socketStatus !== 'open';
  quickArm.setAttribute('aria-pressed', String(armed));
  quickArm.textContent = keyed ? 'ON AIR' : tx?.holder === 'other' ? 'TX BUSY' : armToggleText(armed);
  quickArm.classList.toggle('on-air', keyed);
  quickArm.title = text;
  quickAudio.setAttribute('aria-pressed', String(player.started));
  quickAudio.textContent = audioToggleText(player.started, audioWanted && !audioAllowed());
  onAir.classList.toggle('on', keyed);
  renderInfoList(txSafeguardsList, txSafeguards(hello, tx));
  txLimits.textContent = `Allowed bands: ${ALLOWED_BANDS}.`;
}

function render(): void {
  renderPanels();
  // Before the LCD: the radio screen view decides whether the LCD has a size.
  operate.render({
    screen: state.screen,
    connected: socketStatus === 'open' && state.connection?.state === 'connected',
    txKeyed: state.tx?.state === 'keyed',
    txOther: state.tx?.holder === 'other',
    pttHeld: pttTracker.isHeld,
    radioTx: state.status?.tx ?? false,
    signal: state.signal,
    slotsOffered: panelsFor(state.hello).slots,
  });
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
  renderGate();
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
  // A direct control's ack belongs to the slot cards (its errors are not PTT refusals).
  if (operate.onAck(ack)) {
    return;
  }
  if (!ack.ok && ack.error !== undefined && txErrorText(ack.error) !== null) {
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
    if (wasKeyed && !keyed && state.tx?.lastEnd?.reason === 'radio-refused') {
      // The radio did not transmit (for example TX DISABLE): say so where the operator looks.
      showTxNotice(radioRefusedText(state.tx.lastEnd.detail), false);
    }
    wasKeyed = keyed;
    releaseIfNotAllowed();
    autoStart();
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
      operate.socketClosed();
    }
    scheduleRender();
  },
);

function send(command: ClientCommand): void {
  control.send(command);
}

// The slot cards, the action row and the radio screen view; their controls are direct controls (never PTT).
const operate = new OperateView({ send, nextId: () => ++commandId, layout: scheduleRender });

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

/** Arm or disarm this page by the operator's choice, which is remembered for the next page (AUTO_ARM_KEY). */
function setArmed(armed: boolean): void {
  localStorage.setItem(AUTO_ARM_KEY, String(armed));
  if (!armed) {
    pttTracker.disarm();
  }
  send(txCommand(++commandId, armed ? 'arm' : 'disarm'));
  scheduleRender();
}

quickArm.addEventListener('click', () => setArmed(state.tx?.armed !== true));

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


// ---- Microphone -----------------------------------------------------------------------------------------------

const mic = new MicCapture(
  {
    devices: (devices, selected) => {
      const options = devices.map((device, index) => {
        const option = document.createElement('option');
        option.value = device.deviceId;
        option.textContent = device.label || `Microphone ${index + 1}`;
        option.selected = device.deviceId === selected;
        return option;
      });
      if (options.length === 0) {
        // A text instead of an empty box (the select stays disabled).
        const none = document.createElement('option');
        none.value = '';
        none.textContent = 'No microphone available';
        options.push(none);
      }
      micDevice.replaceChildren(...options);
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

function enableMic(): void {
  if (micEnable.disabled) {
    return;
  }
  micEnable.disabled = true;
  mic.enable().then(
    () => {
      micEnable.textContent = 'Microphone enabled';
      renderMicSummary();
    },
    () => {
      micEnable.disabled = false;
    },
  );
}

micEnable.addEventListener('click', enableMic);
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
  // The placeholder option (no device id) is not an input.
  micSummaryDevice.textContent = (option?.value ? option.textContent : '') || 'Not enabled';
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

// One click arms (the TX menu keeps the switch to disarm and the read-only safeguards).
txNoticeArm.addEventListener('click', () => {
  hideTxNotice();
  setArmed(true);
});
micOpen.addEventListener('click', () => menus.open('menu-mic', micEnable.disabled ? micDevice : micEnable));

// ---- Audio ----------------------------------------------------------------------------------------------------

const player = new AudioPlayer((text) => {
  audioStatus.textContent = text;
});
volume.value = String(player.volume);
mute.setAttribute('aria-pressed', String(player.muted));
mute.textContent = player.muted ? 'Unmute' : 'Mute';

/** Whether the operator wants RX audio (remembered, AUTO_AUDIO_KEY; on until turned off). */
let audioWanted = parsePreference(localStorage.getItem(AUTO_AUDIO_KEY));
let audioStarting = false;
/** A click or key press reached the page, so the browser lets it start audio. */
let gestureSeen = false;
/** The browser lets this page start audio without a click (it remembers the site, or the user allowed it). */
const autoplayAllowed = (() => {
  try {
    const probe = new AudioContext();
    const running = probe.state === 'running';
    void probe.close().catch(() => undefined);
    return running;
  } catch {
    return false;
  }
})();
let autoArmedFor: string | null = null;
let micAutoTried = false;

function audioAllowed(): boolean {
  return gestureSeen || autoplayAllowed;
}

function startAudio(): void {
  if (player.started || audioStarting) {
    return;
  }
  audioStarting = true;
  audioStart.disabled = true;
  player.start().then(
    () => {
      audioStarting = false;
      audioStart.textContent = 'Audio started';
      scheduleRender();
    },
    () => {
      audioStarting = false;
      audioStart.disabled = false;
      audioStatus.textContent = 'Audio could not be started.';
      scheduleRender();
    },
  );
}

function stopAudio(): void {
  void player.stop().then(() => {
    audioStart.disabled = false;
    audioStart.textContent = 'Start audio';
    scheduleRender();
  });
}

/**
 * Start what the operator wants without extra clicks: RX audio (once the browser allows it), arming of a new control
 * connection (once, so a disarm on this page stays), and the microphone once the page is armed.
 */
function autoStart(): void {
  if (audioWanted && audioAllowed()) {
    startAudio();
  }
  const connectionId = state.hello?.connectionId ?? null;
  if (shouldAutoArm({
    preference: parsePreference(localStorage.getItem(AUTO_ARM_KEY)),
    socketOpen: socketStatus === 'open',
    connectionId,
    autoArmedFor,
    serverEnabled: state.tx?.serverEnabled ?? false,
    armed: state.tx?.armed ?? false,
  })) {
    autoArmedFor = connectionId;
    send(txCommand(++commandId, 'arm'));
  }
  if (state.tx?.armed === true && !mic.enabled && !micAutoTried && audioAllowed()) {
    micAutoTried = true;
    enableMic();
  }
}

// The first click or key press on the page lets the browser start audio (autoplay rule).
function onFirstGesture(): void {
  document.removeEventListener('pointerdown', onFirstGesture, true);
  document.removeEventListener('keydown', onFirstGesture, true);
  gestureSeen = true;
  autoStart();
  scheduleRender();
}
document.addEventListener('pointerdown', onFirstGesture, true);
document.addEventListener('keydown', onFirstGesture, true);

audioStart.addEventListener('click', () => {
  audioWanted = true;
  localStorage.setItem(AUTO_AUDIO_KEY, 'true');
  startAudio();
});
quickAudio.addEventListener('click', () => {
  audioWanted = !player.started;
  localStorage.setItem(AUTO_AUDIO_KEY, String(audioWanted));
  if (audioWanted) {
    startAudio();
  } else {
    stopAudio();
  }
});
volume.addEventListener('input', () => {
  player.volume = Number.parseFloat(volume.value);
});
rxGate.checked = parsePreference(localStorage.getItem(RX_GATE_KEY));
rxGate.addEventListener('change', () => {
  localStorage.setItem(RX_GATE_KEY, String(rxGate.checked));
  scheduleRender();
});
enterToggles(rxGate);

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
