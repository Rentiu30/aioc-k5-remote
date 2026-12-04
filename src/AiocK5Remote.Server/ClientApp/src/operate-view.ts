// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import {
  completeEntry, digitAt, formatMhz, indexOfPower, isEntryCharacter, parseFrequency, sanitizeEntry, tuneDigit,
} from './frequency-entry-logic.js';
import { MenuModeTracker, type MenuModeState } from './menu-mode-logic.js';
import { controlCommand, type AckMessage, type ClientCommand, type ScreenState, type Signal } from './protocol.js';
import { byId, memoryRequest } from './radio-memory-bar.js';
import type { MemoryChannel, MemoryChannels } from './radio-memory-logic.js';
import {
  BAND_2M, BAND_70CM, actionsView, cardView, controlErrorText, controlRefusal, type ActionView, type ActionsView,
  type CardView, type OperateContext,
} from './slot-cards-logic.js';

/**
 * The Operate tab's slot cards, action row and radio menu view (DOM glue for slot-cards-logic, frequency-entry-logic and
 * menu-mode-logic). Every control sends one direct control and shows "pending" until the server's ack; a failure or a
 * give-up shows the server's text on the card or under the action row. Nothing is sent while the page or another page
 * transmits, PTT is held, the radio memory is busy or a control runs (controlRefusal), and never a PTT key: the
 * controls are the server's direct controls, which refuse PTT. Space stays PTT in the frequency fields (data-ptt-space,
 * see app.ts and ptt-logic.ts).
 */

/** What app.ts passes on every render. */
export interface OperateInput {
  screen: ScreenState | null;
  /** The control socket is open and the radio is connected. */
  connected: boolean;
  txKeyed: boolean;
  txOther: boolean;
  pttHeld: boolean;
  radioTx: boolean;
  signal: Signal | null;
  /** The radio offers the slot cards (the slots panel); without them the radio screen view is always shown. */
  slotsOffered: boolean;
}

/** The page services the view needs. */
export interface OperateHost {
  send(command: ClientCommand): void;
  nextId(): number;
  /** Ask for a render (the view changed outside a state update). */
  layout(): void;
}

/** Tuned (wheel, arrow keys) frequencies are sent this long after the last change, or on Enter. */
const TUNE_DEBOUNCE_MS = 600;

/** A channel picked with the keyboard is sent this long after the last change. */
const CHANNEL_DEBOUNCE_MS = 500;

/** A control without an ack after this long is given up on the page. */
const PENDING_TIMEOUT_MS = 30_000;

type MessageKey = 0 | 1 | 'actions';

interface Message {
  text: string;
  error: boolean;
}

interface Pending {
  id: number;
  slot: number | null;
  target: string;
  control: string;
  at: number;
}

const SCREEN_TEXTS: Readonly<Record<string, string>> = {
  menu: 'The radio shows its menu.',
  scanner: 'The radio shows its scanner.',
  'fm-radio': 'The radio plays FM broadcast.',
  locked: 'The radio keypad is locked.',
  other: 'The radio shows another screen.',
};

class SlotUi {
  readonly card: HTMLElement;
  readonly tag: HTMLElement;
  readonly activate: HTMLButtonElement;
  readonly modeVfo: HTMLButtonElement;
  readonly modeMr: HTMLButtonElement;
  readonly heading: HTMLElement;
  readonly channelText: HTMLElement;
  readonly freqView: HTMLElement;
  readonly freqMain: HTMLElement;
  readonly freqSmall: HTMLElement;
  readonly tx: HTMLElement;
  readonly rxOnly: HTMLElement;
  readonly chips: HTMLUListElement;
  readonly smeter: HTMLElement;
  readonly smeterBar: HTMLElement;
  readonly smeterLabel: HTMLElement;
  readonly channel: HTMLSelectElement;
  readonly channelHelp: HTMLElement;
  readonly freq: HTMLInputElement;
  readonly up: HTMLButtonElement;
  readonly down: HTMLButtonElement;
  readonly bands: HTMLElement;
  readonly band2m: HTMLButtonElement;
  readonly band70cm: HTMLButtonElement;
  readonly bandOther: HTMLButtonElement;
  readonly bandMenu: HTMLUListElement;
  readonly power: Readonly<Record<'H' | 'M' | 'L', HTMLButtonElement>>;
  readonly reverse: HTMLButtonElement;
  readonly status: HTMLElement;
  /** The operator typed or tuned in the frequency field (it no longer follows the display). */
  dirty = false;
  tuneTimer: number | null = null;
  channelTimer: number | null = null;
  pointerFocus = false;
  view: CardView | null = null;

  constructor(readonly index: number, letter: 'a' | 'b') {
    const slotElement = <T extends HTMLElement>(suffix: string): T => byId<T>(`slot-${letter}-${suffix}`);
    this.card = byId<HTMLElement>(`slot-${letter}`);
    this.tag = slotElement('tag');
    this.activate = slotElement('activate');
    this.modeVfo = slotElement('mode-vfo');
    this.modeMr = slotElement('mode-mr');
    this.heading = slotElement('heading');
    this.channelText = slotElement('channel-text');
    this.freqView = slotElement('freq-view');
    this.freqMain = slotElement('freq-main');
    this.freqSmall = slotElement('freq-small');
    this.tx = slotElement('tx');
    this.rxOnly = slotElement('rxonly');
    this.chips = slotElement('chips');
    this.smeter = slotElement('smeter');
    this.smeterBar = slotElement('smeter-bar');
    this.smeterLabel = slotElement('smeter-label');
    this.channel = slotElement('channel');
    this.channelHelp = slotElement('channel-help');
    this.freq = slotElement('freq');
    this.up = slotElement('up');
    this.down = slotElement('down');
    this.bands = slotElement('bands');
    this.band2m = slotElement('band-2m');
    this.band70cm = slotElement('band-70cm');
    this.bandOther = slotElement('band-other');
    this.bandMenu = slotElement('band-menu');
    this.power = { H: slotElement('power-h'), M: slotElement('power-m'), L: slotElement('power-l') };
    this.reverse = slotElement('reverse');
    this.status = slotElement('status');
  }

  /** The element that shows "pending" for a control target. */
  targetElement(target: string): HTMLElement | null {
    switch (target) {
      case 'activate': return this.card;
      case 'mode': return this.modeVfo.parentElement;
      case 'power': return this.power.H.parentElement;
      case 'band': return this.bands;
      case 'frequency': return this.freq;
      case 'channel': return this.channel;
      case 'step': return this.up.parentElement;
      case 'reverse': return this.reverse;
      default: return null;
    }
  }
}

function setDisabled(element: HTMLButtonElement | HTMLSelectElement, disabled: boolean): void {
  if (element.disabled !== disabled) {
    element.disabled = disabled;
  }
}

function setText(element: HTMLElement, text: string): void {
  if (element.textContent !== text) {
    element.textContent = text;
  }
}

export class OperateView {
  private readonly slots: readonly SlotUi[];
  private readonly slotsSection = byId<HTMLElement>('slots');
  private readonly menuMode = byId<HTMLElement>('menu-mode');
  private readonly menuModeStatus = byId<HTMLElement>('menu-mode-status');
  private readonly menuModeDone = byId<HTMLButtonElement>('menu-mode-done');
  private readonly actionsStatus = byId<HTMLElement>('actions-status');
  private readonly pad = byId<HTMLElement>('freq-pad');
  private readonly actionButtons: Readonly<Record<keyof ActionsView, HTMLButtonElement>> = {
    scan: byId<HTMLButtonElement>('action-scan'),
    scanNext: byId<HTMLButtonElement>('action-scan-next'),
    codeScan: byId<HTMLButtonElement>('action-code-scan'),
    fc: byId<HTMLButtonElement>('action-fc'),
    fm: byId<HTMLButtonElement>('action-fm'),
    call: byId<HTMLButtonElement>('action-call'),
    lock: byId<HTMLButtonElement>('action-lock'),
    menu: byId<HTMLButtonElement>('action-menu'),
  };
  private readonly tracker = new MenuModeTracker();
  private readonly coarse = window.matchMedia('(pointer: coarse)');
  private input: OperateInput | null = null;
  private menu: MenuModeState = { open: false, reason: null, waiting: false };
  private pending: Pending | null = null;
  private readonly messages = new Map<MessageKey, Message>();
  private scannerOrigin: 'code-scan' | 'fc' | null = null;
  private actions: ActionsView | null = null;
  private channels: MemoryChannel[] | null = null;
  private channelsFor: string | null = null;
  private channelsKey = '';
  private padSlot: number | null = null;

  constructor(private readonly host: OperateHost) {
    this.slots = [new SlotUi(0, 'a'), new SlotUi(1, 'b')];
    for (const ui of this.slots) {
      this.bindSlot(ui);
    }
    this.bindActions();
    this.bindPad();
    this.menuModeDone.addEventListener('click', () => this.done());
    // Clicks outside an open band menu close it.
    document.addEventListener('click', (event) => {
      for (const ui of this.slots) {
        if (!ui.bandMenu.hidden && !(event.target instanceof Node && ui.bandOther.parentElement?.contains(event.target))) {
          this.closeBandMenu(ui, false);
        }
      }
    });
    this.applyInputMode();
    this.coarse.addEventListener('change', () => this.applyInputMode());
    // The radio menu view opens and closes on time (300 ms / 500 ms) even without a state update.
    window.setInterval(() => this.tick(), 100);
  }

  /** Whether the radio screen view (LCD and keypad) is shown. */
  get menuOpen(): boolean {
    return this.menu.open;
  }

  /** Apply a state update. */
  render(input: OperateInput): void {
    this.input = input;
    const now = performance.now();
    this.menu = input.slotsOffered ? this.tracker.update(input.screen?.kind, now) : { open: true, reason: null, waiting: false };
    if (this.scannerOrigin !== null && input.screen?.kind !== 'scanner' && this.pending === null) {
      this.scannerOrigin = null;
    }
    this.loadChannels(input.screen?.memoryReadUtc ?? null);

    const menuShown = !input.slotsOffered || this.menu.open;
    if (menuShown) {
      this.slotsSection.hidden = true;
    }
    this.menuMode.hidden = !menuShown;
    this.menuModeDone.hidden = !input.slotsOffered;
    setText(this.menuModeStatus, this.menuStatusText(input.screen));

    const ctx = this.context();
    for (const ui of this.slots) {
      this.renderSlot(ui, cardView(input.screen, ui.index, ctx));
    }
    this.renderActions(actionsView(input.screen, ctx));
  }

  /**
   * An ack from the server: ends the pending control and shows its failure.
   * @returns Whether the ack belonged to a control of this view.
   */
  onAck(ack: AckMessage): boolean {
    const pending = this.pending;
    if (pending === null || ack.id !== pending.id) {
      return false;
    }
    this.pending = null;
    const key: MessageKey = pending.slot === null ? 'actions' : pending.slot === 0 ? 0 : 1;
    if (ack.ok) {
      this.messages.delete(key);
      if (pending.control === 'code-scan' || pending.control === 'fc') {
        this.scannerOrigin = pending.control;
      } else if (pending.control === 'scanner-stop') {
        this.scannerOrigin = null;
      }
      if (pending.slot !== null && pending.control === 'set-frequency') {
        this.slots[pending.slot].dirty = false;
      }
    } else {
      this.messages.set(key, { text: controlErrorText(ack.error, ack.detail), error: true });
    }
    this.host.layout();
    return true;
  }

  /** The control socket closed: no ack will come for a pending control (the server stops it). */
  socketClosed(): void {
    if (this.pending !== null) {
      this.pending = null;
      this.host.layout();
    }
  }

  // ---- State ------------------------------------------------------------------------------------------------

  private context(): OperateContext {
    const input = this.input;
    return {
      connected: input?.connected ?? false,
      txKeyed: input?.txKeyed ?? false,
      txOther: input?.txOther ?? false,
      pttHeld: input?.pttHeld ?? false,
      radioTx: input?.radioTx ?? false,
      memoryBusy: input?.screen?.memoryBusy ?? false,
      controlBusy: input?.screen?.controlBusy ?? false,
      pending: this.pending === null ? null : { slot: this.pending.slot, target: this.pending.target },
      signal: input?.signal ?? null,
      menuOpen: this.menu.open,
      scannerOrigin: this.scannerOrigin,
    };
  }

  private tick(): void {
    const now = performance.now();
    if (this.pending !== null && now - this.pending.at > PENDING_TIMEOUT_MS) {
      const key: MessageKey = this.pending.slot === null ? 'actions' : this.pending.slot === 0 ? 0 : 1;
      this.pending = null;
      this.messages.set(key, { text: 'No answer from the server; check the radio display.', error: true });
      this.host.layout();
      return;
    }
    if (this.input === null || !this.input.slotsOffered) {
      return;
    }
    const next = this.tracker.update(this.input.screen?.kind, now);
    if (next.open !== this.menu.open || next.waiting !== this.menu.waiting) {
      this.host.layout();
    }
  }

  /**
   * Send a control unless controlRefusal says no (then its reason is shown and nothing is sent).
   * @returns Whether it was sent.
   */
  private send(slot: number | null, control: string, value: string | null, target: string): boolean {
    const screen = this.input?.screen ?? null;
    const key: MessageKey = slot === null ? 'actions' : slot === 0 ? 0 : 1;
    const reason = controlRefusal(screen, this.context(), control, slot);
    if (reason !== null) {
      this.messages.set(key, { text: `${reason}: nothing was sent.`, error: true });
      this.host.layout();
      return false;
    }
    const id = this.host.nextId();
    this.pending = { id, slot, target, control, at: performance.now() };
    this.messages.delete(key);
    this.host.send(controlCommand(id, control, slot, value));
    this.host.layout();
    return true;
  }

  // ---- Slot cards ---------------------------------------------------------------------------------------------

  private bindSlot(ui: SlotUi): void {
    const index = ui.index;
    // A click on the card body (not on one of its controls) makes it the transmit slot.
    ui.card.addEventListener('click', (event) => {
      if (event.target instanceof Element && event.target.closest('button, input, select, a, .band-other') !== null) {
        return;
      }
      this.selectSlot(ui);
    });
    ui.activate.addEventListener('click', () => this.selectSlot(ui));
    ui.modeVfo.addEventListener('click', () => this.setMode(ui, 'vfo'));
    ui.modeMr.addEventListener('click', () => this.setMode(ui, 'mr'));
    for (const level of ['H', 'M', 'L'] as const) {
      ui.power[level].addEventListener('click', () => {
        if (ui.view?.power !== level) {
          this.send(index, 'set-power', level, 'power');
        }
      });
    }
    for (const group of [[ui.modeVfo, ui.modeMr], [ui.power.H, ui.power.M, ui.power.L]]) {
      this.bindRadioGroup(group);
    }
    ui.reverse.addEventListener('click', () => this.send(index, 'reverse', null, 'reverse'));
    ui.up.addEventListener('click', () => this.send(index, 'step', 'up', 'step'));
    ui.down.addEventListener('click', () => this.send(index, 'step', 'down', 'step'));
    ui.band2m.addEventListener('click', () => this.setBand(ui, BAND_2M));
    ui.band70cm.addEventListener('click', () => this.setBand(ui, BAND_70CM));
    ui.bandOther.addEventListener('click', () => {
      if (ui.bandMenu.hidden) {
        ui.bandMenu.hidden = false;
        ui.bandOther.setAttribute('aria-expanded', 'true');
        ui.bandMenu.querySelector<HTMLButtonElement>('button')?.focus();
      } else {
        this.closeBandMenu(ui, true);
      }
    });
    ui.bandMenu.addEventListener('click', (event) => {
      const button = event.target instanceof Element ? event.target.closest<HTMLButtonElement>('button[data-band]') : null;
      if (button !== null) {
        this.closeBandMenu(ui, true);
        this.setBand(ui, Number.parseInt(button.dataset.band ?? '', 10));
      }
    });
    // Escape closes the band menu here and never reaches the radio's EXIT shortcut.
    ui.bandMenu.addEventListener('keydown', (event) => {
      if (event.key === 'Escape') {
        event.preventDefault();
        event.stopPropagation();
        this.closeBandMenu(ui, true);
      }
    });

    ui.channel.addEventListener('change', () => {
      if (ui.channelTimer !== null) {
        window.clearTimeout(ui.channelTimer);
      }
      ui.channelTimer = window.setTimeout(() => {
        ui.channelTimer = null;
        const channel = ui.channel.value;
        if (channel !== '' && channel !== String(ui.view?.channel ?? '')) {
          this.send(index, 'select-channel', channel, 'channel');
        }
      }, CHANNEL_DEBOUNCE_MS);
    });

    this.bindFrequency(ui);
  }

  /** Left/Right move between the radios of a group (Up/Down stay the radio's arrow keys); Enter or a click selects. */
  private bindRadioGroup(buttons: readonly HTMLButtonElement[]): void {
    buttons.forEach((button, i) => {
      button.addEventListener('keydown', (event) => {
        if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') {
          return;
        }
        event.preventDefault();
        const next = buttons[(i + (event.key === 'ArrowRight' ? 1 : buttons.length - 1)) % buttons.length];
        next.focus();
      });
    });
  }

  private closeBandMenu(ui: SlotUi, focusButton: boolean): void {
    ui.bandMenu.hidden = true;
    ui.bandOther.setAttribute('aria-expanded', 'false');
    if (focusButton) {
      ui.bandOther.focus();
    }
  }

  private selectSlot(ui: SlotUi): void {
    if (ui.view !== null && ui.view.present && !ui.view.active) {
      this.send(ui.index, 'select-slot', null, 'activate');
    }
  }

  private setMode(ui: SlotUi, mode: 'vfo' | 'mr'): void {
    if (ui.view?.mode !== mode) {
      this.send(ui.index, 'set-mode', mode, 'mode');
    }
  }

  private setBand(ui: SlotUi, band: number): void {
    if (Number.isInteger(band) && ui.view?.band !== band) {
      this.send(ui.index, 'set-band', String(band), 'band');
    }
  }

  private renderSlot(ui: SlotUi, view: CardView): void {
    ui.view = view;
    const disabled = view.disabled;
    ui.card.classList.toggle('active', view.active);
    ui.card.classList.toggle('absent', !view.present);
    ui.card.classList.toggle('locked', disabled);
    ui.tag.hidden = !view.active;
    ui.activate.setAttribute('aria-pressed', String(view.active));
    setText(ui.activate, view.active ? 'TX slot' : 'Use for TX');
    setDisabled(ui.activate, disabled || view.active);
    ui.activate.title = disabled && view.disabledReason !== null ? view.disabledReason : '';

    ui.modeVfo.setAttribute('aria-checked', String(view.mode === 'vfo'));
    ui.modeMr.setAttribute('aria-checked', String(view.mode === 'mr'));
    setDisabled(ui.modeVfo, disabled);
    setDisabled(ui.modeMr, disabled);

    setText(ui.heading, view.heading);
    setText(ui.channelText, view.channelText);
    setText(ui.freqMain, view.frequencyMain);
    setText(ui.freqSmall, view.frequencySmall);
    ui.freqView.classList.toggle('no-frequency', view.frequencyHz === null);
    // The TX line keeps its place when empty (CSS min-height), so the card does not change height on every scan step.
    setText(ui.tx, view.txText);
    ui.rxOnly.hidden = !view.rxOnly;
    const chipsKey = JSON.stringify(view.chips);
    if (ui.chips.dataset.key !== chipsKey) {
      ui.chips.dataset.key = chipsKey;
      ui.chips.replaceChildren(...view.chips.map((chip) => {
        const li = document.createElement('li');
        li.className = `chip chip-${chip.kind}`;
        li.textContent = chip.text;
        li.title = chip.title;
        return li;
      }));
    }
    ui.smeterBar.style.width = `${(view.smeter.fraction * 100).toFixed(1)}%`;
    setText(ui.smeterLabel, view.smeter.label);
    ui.smeter.setAttribute('aria-valuenow', view.smeter.fraction.toFixed(2));
    ui.smeter.setAttribute('aria-valuetext', view.smeter.label);

    const vfo = view.mode === 'vfo';
    const mr = view.mode === 'mr';
    // MR: the channel name is the large readout and the frequency the smaller line under it (CSS .mode-mr).
    ui.card.classList.toggle('mode-mr', mr);
    ui.freq.hidden = !vfo;
    ui.bands.hidden = !vfo;
    ui.channel.hidden = !mr;
    this.renderChannel(ui, view, disabled);
    this.renderFrequency(ui, view, disabled);
    setDisabled(ui.up, disabled);
    setDisabled(ui.down, disabled);

    ui.band2m.setAttribute('aria-pressed', String(view.bandChoice === '2m'));
    ui.band70cm.setAttribute('aria-pressed', String(view.bandChoice === '70cm'));
    ui.bandOther.classList.toggle('current', view.bandChoice === 'other');
    setText(ui.bandOther, view.otherBandLabel);
    for (const button of [ui.band2m, ui.band70cm, ui.bandOther]) {
      setDisabled(button, disabled);
    }
    if (disabled && !ui.bandMenu.hidden) {
      this.closeBandMenu(ui, false);
    }

    for (const level of ['H', 'M', 'L'] as const) {
      ui.power[level].setAttribute('aria-checked', String(view.power === level));
      setDisabled(ui.power[level], disabled);
    }
    ui.reverse.setAttribute('aria-pressed', String(view.reverse));
    setDisabled(ui.reverse, disabled);

    for (const target of ['activate', 'mode', 'power', 'band', 'frequency', 'channel', 'step', 'reverse']) {
      ui.targetElement(target)?.classList.toggle('pending', view.pendingTarget === target);
    }

    const message = this.messages.get(ui.index === 0 ? 0 : 1);
    let status = '';
    let error = false;
    if (view.pendingTarget !== null) {
      status = 'Pending…';
    } else if (message !== undefined) {
      status = message.text;
      error = message.error;
    } else if (disabled && view.present && view.disabledReason !== null) {
      status = `${view.disabledReason}.`;
    }
    setText(ui.status, status);
    ui.status.classList.toggle('error', error);
  }

  private renderChannel(ui: SlotUi, view: CardView, disabled: boolean): void {
    const channels = this.channels;
    const key = `${this.channelsKey}|${view.channel ?? ''}`;
    if (ui.channel.dataset.key !== key) {
      ui.channel.dataset.key = key;
      const options: HTMLOptionElement[] = [];
      if (channels === null || channels.length === 0) {
        const option = document.createElement('option');
        option.value = '';
        option.textContent = view.channel === null ? 'Read the radio memory on the Memory tab' : `M${view.channel} (memory not read)`;
        options.push(option);
      } else {
        if (view.channel !== null && !channels.some((c) => c.number === view.channel)) {
          options.push(this.channelOption(view.channel, `M${view.channel} (not in the memory read)`));
        }
        for (const channel of channels) {
          const name = channel.name.trim() === '' ? '' : ` ${channel.name.trim()}`;
          options.push(this.channelOption(channel.number, `${channel.number}${name} · ${formatMhz(channel.rxHz)}`));
        }
      }
      ui.channel.replaceChildren(...options);
    }
    const available = channels !== null && channels.length > 0;
    ui.channelHelp.hidden = available || view.mode !== 'mr';
    setDisabled(ui.channel, disabled || !available);
    if (available && ui.channelTimer === null && document.activeElement !== ui.channel && view.channel !== null) {
      ui.channel.value = String(view.channel);
    }
  }

  private channelOption(number: number, text: string): HTMLOptionElement {
    const option = document.createElement('option');
    option.value = String(number);
    option.textContent = text;
    return option;
  }

  /** The channel list for the pickers, loaded again whenever the memory read changes. */
  private loadChannels(readUtc: string | null): void {
    if (readUtc === this.channelsFor) {
      return;
    }
    this.channelsFor = readUtc;
    if (readUtc === null) {
      this.channels = null;
      this.channelsKey = '';
      return;
    }
    void memoryRequest<MemoryChannels>('/api/memory/channels').then((response) => {
      if (this.channelsFor !== readUtc) {
        return;
      }
      this.channels = response.ok && response.body !== null ? response.body.channels.filter((c) => !c.empty) : null;
      this.channelsKey = response.ok ? readUtc : '';
      this.host.layout();
    });
  }

  // ---- Frequency field ----------------------------------------------------------------------------------------

  private bindFrequency(ui: SlotUi): void {
    const input = ui.freq;
    input.addEventListener('pointerdown', () => {
      ui.pointerFocus = true;
    });
    input.addEventListener('focus', () => {
      // From the keyboard the whole value is selected, so typing replaces it; a click keeps the caret for tuning.
      if (!ui.pointerFocus) {
        input.select();
      }
      ui.pointerFocus = false;
      this.showPad(ui);
    });
    input.addEventListener('blur', (event) => {
      if (!(event.relatedTarget instanceof Node && this.pad.contains(event.relatedTarget))) {
        this.pad.hidden = true;
        this.padSlot = null;
      }
      // An unsent typed value is dropped (a tuned value is still sent by its timer).
      if (ui.dirty && ui.tuneTimer === null && !this.isPending(ui, 'frequency')) {
        ui.dirty = false;
        this.host.layout();
      }
    });
    // Only digits and the decimal separators: a pasted or dropped text is cleaned up.
    input.addEventListener('input', () => {
      const clean = sanitizeEntry(input.value);
      if (clean !== input.value) {
        input.value = clean;
      }
      ui.dirty = true;
      this.cancelTune(ui);
      this.messages.delete(ui.index === 0 ? 0 : 1);
    });
    input.addEventListener('keydown', (event) => {
      if (event.ctrlKey || event.altKey || event.metaKey) {
        return;
      }
      switch (event.key) {
        case 'Enter':
          event.preventDefault();
          this.submitFrequency(ui);
          return;
        case 'Escape':
          event.preventDefault();
          this.revertFrequency(ui);
          return;
        case 'ArrowUp':
        case 'ArrowDown': {
          // Never reaches the radio shortcuts: the arrows tune the digit under the caret.
          event.preventDefault();
          const power = digitAt(this.tuneText(ui), input.selectionStart ?? 0);
          if (power !== null) {
            this.tune(ui, power, event.key === 'ArrowUp' ? 1 : -1);
          }
          return;
        }
        default:
          // Space is PTT (app.ts handles it on the document and stops the character); other characters are refused.
          if (event.key.length === 1 && !isEntryCharacter(event.key)) {
            event.preventDefault();
          }
      }
    });
    input.addEventListener('wheel', (event) => {
      if (input.readOnly || ui.view === null || ui.view.frequencyHz === null) {
        return;
      }
      const power = digitAt(this.tuneText(ui), this.characterIndexAt(input, event.offsetX));
      if (power === null || event.deltaY === 0) {
        return;
      }
      event.preventDefault();
      this.tune(ui, power, event.deltaY < 0 ? 1 : -1);
    }, { passive: false });
  }

  /** The text digit tuning works on: what the field shows, formatted when it parses. */
  private tuneText(ui: SlotUi): string {
    const hz = parseFrequency(ui.freq.value);
    return hz === null ? ui.freq.value : formatMhz(hz);
  }

  /** The character under a pointer x in a monospace field. */
  private characterIndexAt(input: HTMLInputElement, x: number): number {
    const style = getComputedStyle(input);
    const canvas = document.createElement('canvas');
    const context = canvas.getContext('2d');
    if (context === null) {
      return -1;
    }
    context.font = style.font;
    const width = context.measureText('0').width;
    const left = Number.parseFloat(style.paddingLeft) + Number.parseFloat(style.borderLeftWidth);
    return width > 0 ? Math.floor((x - left + input.scrollLeft) / width) : -1;
  }

  private tune(ui: SlotUi, power: number, delta: number): void {
    if (ui.freq.readOnly) {
      this.showLockedReason(ui);
      return;
    }
    const base = parseFrequency(ui.freq.value) ?? ui.view?.frequencyHz ?? null;
    if (base === null) {
      return;
    }
    const text = formatMhz(tuneDigit(base, power, delta));
    ui.freq.value = text;
    ui.dirty = true;
    const index = indexOfPower(text, power);
    if (index >= 0 && document.activeElement === ui.freq) {
      ui.freq.setSelectionRange(index, index + 1);
    }
    this.cancelTune(ui);
    ui.tuneTimer = window.setTimeout(() => {
      ui.tuneTimer = null;
      this.submitFrequency(ui);
    }, TUNE_DEBOUNCE_MS);
  }

  private cancelTune(ui: SlotUi): void {
    if (ui.tuneTimer !== null) {
      window.clearTimeout(ui.tuneTimer);
      ui.tuneTimer = null;
    }
  }

  /** Enter (or the end of tuning): complete, round, check and send; an invalid value is shown and nothing is sent. */
  private submitFrequency(ui: SlotUi): void {
    this.cancelTune(ui);
    const view = ui.view;
    if (view === null || !ui.dirty) {
      return;
    }
    const key: MessageKey = ui.index === 0 ? 0 : 1;
    const result = completeEntry(ui.freq.value, view.frequencyHz, view.stepHz);
    if (!result.ok) {
      this.messages.set(key, { text: result.reason, error: true });
      this.host.layout();
      return;
    }
    if (result.hz === view.frequencyHz) {
      this.revertFrequency(ui);
      return;
    }
    ui.freq.value = formatMhz(result.hz);
    this.send(ui.index, 'set-frequency', String(result.hz), 'frequency');
  }

  private revertFrequency(ui: SlotUi): void {
    this.cancelTune(ui);
    ui.dirty = false;
    this.messages.delete(ui.index === 0 ? 0 : 1);
    this.renderFrequency(ui, ui.view, ui.freq.readOnly);
    this.host.layout();
  }

  private renderFrequency(ui: SlotUi, view: CardView | null, disabled: boolean): void {
    const input = ui.freq;
    input.readOnly = disabled;
    input.setAttribute('aria-disabled', String(disabled));
    input.title = disabled && view?.disabledReason ? view.disabledReason : '';
    if (ui.dirty || view === null) {
      return;
    }
    const text = view.frequencyHz === null ? '' : formatMhz(view.frequencyHz);
    if (input.value !== text) {
      const focused = document.activeElement === input;
      const start = input.selectionStart;
      const end = input.selectionEnd;
      input.value = text;
      if (focused && start !== null && end !== null) {
        input.setSelectionRange(start, end);
      }
    }
  }

  private showLockedReason(ui: SlotUi): void {
    const reason = ui.view?.disabledReason;
    if (reason) {
      this.messages.set(ui.index === 0 ? 0 : 1, { text: `${reason}: nothing was sent.`, error: true });
      this.host.layout();
    }
  }

  private isPending(ui: SlotUi, target: string): boolean {
    return this.pending !== null && this.pending.slot === ui.index && this.pending.target === target;
  }

  // ---- Touch numeric pad (coarse pointers only) ---------------------------------------------------------------

  private applyInputMode(): void {
    for (const ui of this.slots) {
      ui.freq.inputMode = this.coarse.matches ? 'none' : 'decimal';
    }
  }

  private showPad(ui: SlotUi): void {
    if (!this.coarse.matches) {
      return;
    }
    this.padSlot = ui.index;
    this.pad.hidden = false;
  }

  private bindPad(): void {
    // The field keeps the focus while the pad is used.
    this.pad.addEventListener('pointerdown', (event) => event.preventDefault());
    this.pad.addEventListener('click', (event) => {
      const button = event.target instanceof Element ? event.target.closest<HTMLButtonElement>('button[data-pad]') : null;
      if (button === null || this.padSlot === null) {
        return;
      }
      const ui = this.slots[this.padSlot];
      const input = ui.freq;
      const key = button.dataset.pad ?? '';
      if (key === 'enter') {
        this.submitFrequency(ui);
        return;
      }
      if (input.readOnly) {
        this.showLockedReason(ui);
        return;
      }
      const start = input.selectionStart ?? input.value.length;
      const end = input.selectionEnd ?? start;
      if (key === 'back') {
        input.setRangeText('', start === end ? Math.max(0, start - 1) : start, end, 'end');
      } else {
        input.setRangeText(key, start, end, 'end');
      }
      input.dispatchEvent(new Event('input', { bubbles: true }));
      input.focus();
    });
  }

  // ---- Action row and the radio menu view ---------------------------------------------------------------------

  private bindActions(): void {
    for (const key of Object.keys(this.actionButtons) as (keyof ActionsView)[]) {
      this.actionButtons[key].addEventListener('click', () => {
        if (key === 'menu') {
          this.menuButton();
          return;
        }
        const view = this.actions?.[key];
        if (view !== undefined && !view.disabled) {
          this.send(null, view.control, null, key);
        }
      });
    }
  }

  private renderActions(view: ActionsView): void {
    this.actions = view;
    for (const key of Object.keys(this.actionButtons) as (keyof ActionsView)[]) {
      this.renderAction(this.actionButtons[key], view[key]);
    }
    const menu = this.actionButtons.menu;
    menu.setAttribute('aria-expanded', String(view.menu.expanded));
    menu.classList.toggle('expanded', view.menu.expanded);

    const message = this.messages.get('actions');
    const pending = Object.values(view).some((a: ActionView) => a.pending);
    let text = '';
    if (pending) {
      text = 'Pending…';
    } else if (message !== undefined) {
      text = message.text;
    } else {
      const states = [view.scan.stateText, view.codeScan.stateText, view.fc.stateText].filter((s) => s !== '');
      text = states.join(' · ');
    }
    setText(this.actionsStatus, text);
    this.actionsStatus.classList.toggle('error', !pending && message?.error === true);
  }

  private renderAction(button: HTMLButtonElement, view: ActionView): void {
    button.hidden = view.hidden;
    const label = button.querySelector<HTMLElement>('.action-label');
    const state = button.querySelector<HTMLElement>('.action-state');
    if (label !== null) {
      setText(label, view.label);
    }
    if (state !== null) {
      setText(state, view.pending ? 'pending…' : view.stateText);
    }
    if (view.pressed !== null) {
      button.setAttribute('aria-pressed', String(view.pressed));
    }
    button.classList.toggle('pending', view.pending);
    setDisabled(button, view.disabled);
    button.dataset.reason = view.reason ?? '';
    const title = button.dataset.title ?? button.title;
    button.dataset.title = title;
    button.title = view.reason === null ? title : `${title} (${view.reason})`;
  }

  /** "Radio menu": opens the radio screen view and presses MENU; when the view is open it acts as Done. */
  private menuButton(): void {
    if (this.menu.open) {
      this.done();
      return;
    }
    const now = performance.now();
    this.menu = this.tracker.openManual(now);
    const reason = controlRefusal(this.input?.screen ?? null, this.context(), 'menu');
    if (reason === null) {
      this.send(null, 'menu', null, 'menu');
    } else {
      this.messages.set('actions', { text: `${reason}: MENU was not pressed.`, error: true });
    }
    this.host.layout();
  }

  /** Done: back to the slot cards; EXIT (up to three) when the radio is not on its main screen. */
  private done(): void {
    const kind = this.input?.screen?.kind;
    this.menu = this.tracker.done(performance.now());
    if (kind !== undefined && kind !== 'main' && kind !== 'unknown') {
      this.send(null, 'leave', null, 'menu');
    }
    this.host.layout();
  }

  private menuStatusText(screen: ScreenState | null): string {
    if (this.menu.waiting) {
      return 'Waiting for the radio menu…';
    }
    const kind = screen?.kind ?? 'unknown';
    const text = SCREEN_TEXTS[kind];
    if (text !== undefined) {
      return `${text} The cards return when the radio is back on its main screen.`;
    }
    return this.menu.open ? 'Use the keypad or the PC keyboard; Done returns to the slot cards.' : '';
  }
}
