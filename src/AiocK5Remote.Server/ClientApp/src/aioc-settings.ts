// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import {
  BUTTON_SOURCES, PTT_SOURCES, TX_CAPABLE_FIELDS, alertBanner, changesFrom, changesUsbId, describeChanges, hex4, joinSources,
  newlyRefused, refusedSources, sourceBoxDisabled, sourceNames,
  type AiocForm, type AiocSettings, type AiocStatus, type EditableField,
} from './aioc-settings-logic.js';
import { armToggleKey } from './ptt-logic.js';

/**
 * The AIOC settings view: reads /api/aioc, shows the registers as a form, and writes changes, "store to flash" and
 * "defaults", each after a confirmation dialog. Settings that can transmit on their own are marked; the server
 * refuses enabling them unless TX is enabled in the configuration and armed on this page. PTT sources the radio
 * profile refuses cannot be ticked (one that is already set can be cleared), and a red banner shows a read-back state
 * that keys the radio outside the TX guard.
 */

interface FieldDefinition {
  field: EditableField;
  label: string;
  kind: 'ptt' | 'button' | 'number' | 'hex' | 'text';
  min?: number;
  max?: number;
  step?: number;
  help?: string;
}

const FIELDS: readonly FieldDefinition[] = [
  { field: 'ptt1Source', label: 'PTT1 sources', kind: 'ptt' },
  { field: 'ptt2Source', label: 'PTT2 sources', kind: 'ptt' },
  { field: 'volumeUpSource', label: 'CM108 button 1 (volume up) source', kind: 'button' },
  { field: 'volumeDownSource', label: 'CM108 button 2 (volume down) source', kind: 'button' },
  { field: 'playbackMuteSource', label: 'CM108 button 3 (playback mute) source', kind: 'button' },
  { field: 'recordMuteSource', label: 'CM108 button 4 (record mute) source', kind: 'button' },
  { field: 'vpttThreshold', label: 'VPTT threshold level', kind: 'number', min: 0, max: 65535, step: 1 },
  { field: 'vpttTimeoutMs', label: 'VPTT trailing time (ms)', kind: 'number', min: 0, max: 4095.9375, step: 0.0625 },
  { field: 'vcosThreshold', label: 'VCOS threshold level', kind: 'number', min: 0, max: 65535, step: 1 },
  { field: 'vcosTimeoutMs', label: 'VCOS trailing time (ms)', kind: 'number', min: 0, max: 4095.9375, step: 0.0625 },
  { field: 'usbVid', label: 'USB vendor id (hex)', kind: 'hex', help: 'Changing it breaks auto-detection: set Aioc.Hid to the device path.' },
  { field: 'usbPid', label: 'USB product id (hex)', kind: 'hex', help: 'Changing it breaks auto-detection: set Aioc.Hid to the device path.' },
  { field: 'foxhuntVolume', label: 'Fox hunt volume', kind: 'number', min: 0, max: 65535, step: 1 },
  { field: 'foxhuntWpm', label: 'Fox hunt Morse speed (WPM)', kind: 'number', min: 0, max: 255, step: 1 },
  { field: 'foxhuntInterval', label: 'Fox hunt interval (s, 0 = off)', kind: 'number', min: 0, max: 255, step: 1 },
  { field: 'foxhuntMessage', label: 'Fox hunt message (max 16 characters)', kind: 'text' },
];

function byId<T extends HTMLElement>(id: string): T {
  const element = document.getElementById(id);
  if (element === null) {
    throw new Error(`Missing element #${id}`);
  }
  return element as T;
}

export class AiocSettingsView {
  private readonly alert = byId<HTMLDivElement>('aioc-alert');
  private readonly status = byId<HTMLParagraphElement>('aioc-status');
  private readonly device = byId<HTMLParagraphElement>('aioc-device');
  private readonly flags = byId<HTMLUListElement>('aioc-flags');
  private readonly fields = byId<HTMLDivElement>('aioc-fields');
  private readonly readonly = byId<HTMLParagraphElement>('aioc-readonly');
  private readonly result = byId<HTMLParagraphElement>('aioc-result');
  private readonly apply = byId<HTMLButtonElement>('aioc-apply');
  private readonly store = byId<HTMLButtonElement>('aioc-store');
  private readonly defaults = byId<HTMLButtonElement>('aioc-defaults');
  private readonly reload = byId<HTMLButtonElement>('aioc-reload');
  private readonly dialog = byId<HTMLDialogElement>('aioc-confirm');
  private readonly dialogText = byId<HTMLParagraphElement>('aioc-confirm-text');
  private readonly dialogList = byId<HTMLUListElement>('aioc-confirm-list');
  private readonly dialogOk = byId<HTMLButtonElement>('aioc-confirm-ok');
  private readonly dialogCancel = byId<HTMLButtonElement>('aioc-confirm-cancel');
  private settings: AiocSettings | null = null;
  private refused: string[] = [];
  private refusedReason = '';
  private confirmResolve: ((ok: boolean) => void) | null = null;

  constructor(private readonly connectionId: () => string | null) {
    this.buildFields();
    this.reload.addEventListener('click', () => void this.load());
    this.apply.addEventListener('click', () => void this.applyChanges());
    this.store.addEventListener('click', () => void this.command('store'));
    this.defaults.addEventListener('click', () => void this.command('defaults'));
    this.dialogOk.addEventListener('click', () => this.closeDialog(true));
    this.dialogCancel.addEventListener('click', () => this.closeDialog(false));
    this.dialog.addEventListener('cancel', () => this.closeDialog(false));
    // Space is PTT on every tab, so Enter toggles a focused checkbox here (the same key rule as Arm TX).
    this.fields.addEventListener('keydown', (event) => {
      const box = event.target;
      if (!(box instanceof HTMLInputElement) || box.type !== 'checkbox' || box.disabled || !armToggleKey(event)) {
        return;
      }
      event.preventDefault();
      event.stopPropagation();
      box.checked = !box.checked;
      box.dispatchEvent(new Event('change', { bubbles: true }));
    });
  }

  /** Read the AIOC and show it. */
  async load(): Promise<void> {
    this.result.textContent = '';
    try {
      const response = await fetch('/api/aioc', { credentials: 'same-origin' });
      this.show((await response.json()) as AiocStatus);
    } catch {
      this.status.textContent = 'The AIOC settings could not be read.';
    }
  }

  private async reloadKeepingResult(): Promise<void> {
    const text = this.result.textContent;
    await this.load();
    this.result.textContent = text;
  }

  private show(status: AiocStatus): void {
    this.settings = status.settings;
    this.refused = refusedSources(status);
    this.refusedReason = status.refusedReason ?? '';
    const banner = alertBanner(status);
    this.alert.hidden = banner === null;
    this.alert.textContent = banner ?? '';
    const available = status.available && status.settings !== null;
    for (const button of [this.apply, this.store, this.defaults]) {
      button.disabled = !available;
    }
    this.fields.hidden = !available;
    if (!available) {
      this.status.textContent = `No AIOC settings interface: ${status.reason ?? 'unknown reason'} Everything else keeps working.`;
      this.device.textContent = '';
      this.flags.replaceChildren();
      this.readonly.textContent = '';
      return;
    }
    const settings = status.settings!;
    this.status.textContent = `Radio profile ${status.profile} keys through AIOC PTT sources: ${status.profilePttSources}.`;
    const firmware = status.device?.firmware.join(' ') ?? '';
    const bcd = status.device?.bcdDevice ? ` USB bcdDevice ${status.device.bcdDevice}.` : '';
    this.device.textContent = `Device ${status.device?.path ?? ''}. ${firmware}${bcd}`;
    this.flags.replaceChildren(...status.flags.map((flag) => {
      const li = document.createElement('li');
      li.className = 'indicator-warning';
      li.textContent = `Can transmit on its own: ${flag.description}`;
      return li;
    }));
    this.readonly.textContent =
      `RX gain ${settings.rxGain}x, TX boost ${settings.txBoost ? 'on' : 'off'}. ` +
      `Now: PTT1 ${settings.ptt1Active ? 'active' : 'off'}, PTT2 ${settings.ptt2Active ? 'active' : 'off'}, ` +
      `VPTT ${settings.vpttActive ? 'active' : 'off'}, VCOS ${settings.vcosActive ? 'open' : 'closed'}.` +
      (settings.foxhuntPresent ? '' : ' Fox hunt registers are not present on this firmware.');
    this.fill(settings);
  }

  private buildFields(): void {
    const nodes: HTMLElement[] = [];
    for (const definition of FIELDS) {
      const wrapper = document.createElement('div');
      wrapper.className = 'aioc-field';
      const txCapable = TX_CAPABLE_FIELDS.includes(definition.field);
      if (definition.kind === 'ptt' || definition.kind === 'button') {
        const fieldset = document.createElement('fieldset');
        const legend = document.createElement('legend');
        legend.textContent = definition.label + (txCapable ? ' (can transmit on its own)' : '');
        fieldset.append(legend);
        for (const name of definition.kind === 'ptt' ? PTT_SOURCES : BUTTON_SOURCES) {
          const label = document.createElement('label');
          const box = document.createElement('input');
          box.type = 'checkbox';
          box.dataset.field = definition.field;
          box.value = name;
          label.append(box, ` ${name}`);
          fieldset.append(label);
        }
        if (definition.kind === 'ptt') {
          const note = document.createElement('small');
          note.className = 'refused-note';
          note.dataset.refusedNote = definition.field;
          note.hidden = true;
          fieldset.append(note);
        }
        wrapper.append(fieldset);
      } else {
        const id = `aioc-${definition.field}`;
        const label = document.createElement('label');
        label.htmlFor = id;
        label.textContent = definition.label + (txCapable ? ' (can transmit on its own)' : '');
        const input = document.createElement('input');
        input.id = id;
        input.dataset.field = definition.field;
        if (definition.kind === 'number') {
          input.type = 'number';
          input.min = String(definition.min ?? 0);
          input.max = String(definition.max ?? 65535);
          input.step = String(definition.step ?? 1);
        } else {
          input.type = 'text';
          input.maxLength = definition.kind === 'hex' ? 4 : 16;
          if (definition.kind === 'hex') {
            input.pattern = '[0-9A-Fa-f]{1,4}';
          }
        }
        wrapper.append(label, input);
        if (definition.help !== undefined) {
          const help = document.createElement('small');
          help.textContent = definition.help;
          wrapper.append(help);
        }
      }
      if (txCapable) {
        wrapper.classList.add('tx-capable');
      }
      nodes.push(wrapper);
    }
    this.fields.replaceChildren(...nodes);
  }

  private fill(settings: AiocSettings): void {
    for (const definition of FIELDS) {
      const value = settings[definition.field];
      if (definition.kind === 'ptt' || definition.kind === 'button') {
        const names = new Set(sourceNames(String(value)));
        for (const box of this.fields.querySelectorAll<HTMLInputElement>(`input[data-field="${definition.field}"]`)) {
          box.checked = names.has(box.value);
          box.disabled = definition.kind === 'ptt' && sourceBoxDisabled(box.value, box.checked, this.refused);
          box.title = box.disabled ? 'Refused for this radio profile' : '';
          // Refused sources look refused (dim, struck through), not like an editable box.
          box.closest('label')?.classList.toggle('refused', box.disabled);
        }
        const note = this.fields.querySelector<HTMLElement>(`[data-refused-note="${definition.field}"]`);
        if (note !== null) {
          // The same reason applies to PTT1 and PTT2: the full text once (under PTT1), a short pointer under PTT2.
          const first = definition.field === 'ptt1Source';
          note.hidden = this.refused.length === 0;
          note.textContent = this.refused.length === 0 ? ''
            : first ? `Refused for this radio profile (PTT1 and PTT2): ${this.refused.join(', ')}. ${this.refusedReason}`
            : `Refused: ${this.refused.join(', ')} (see PTT1).`;
        }
      } else {
        const input = this.fields.querySelector<HTMLInputElement>(`input[data-field="${definition.field}"]`)!;
        input.value = definition.kind === 'hex' ? hex4(Number(value)) : String(value);
      }
    }
  }

  private readForm(): Partial<AiocForm> {
    const form: Partial<AiocForm> = {};
    for (const definition of FIELDS) {
      if (definition.kind === 'ptt' || definition.kind === 'button') {
        const names = Array.from(this.fields.querySelectorAll<HTMLInputElement>(`input[data-field="${definition.field}"]`))
          .filter((box) => box.checked)
          .map((box) => box.value);
        form[definition.field] = joinSources(names, definition.kind === 'ptt' ? PTT_SOURCES : BUTTON_SOURCES);
      } else {
        const input = this.fields.querySelector<HTMLInputElement>(`input[data-field="${definition.field}"]`)!;
        form[definition.field] = definition.kind === 'hex' ? Number.parseInt(input.value, 16)
          : definition.kind === 'number' ? Number.parseFloat(input.value)
          : input.value;
      }
    }
    return form;
  }

  private async applyChanges(): Promise<void> {
    if (this.settings === null) {
      return;
    }
    const changes = changesFrom(this.settings, this.readForm());
    const refused = newlyRefused(this.settings, changes, this.refused);
    if (refused.length > 0) {
      const what = refused.map((r) => `${r.field} ${r.names.join('|')}`).join(', ');
      this.result.textContent = `Not written: ${what} refused for this radio profile. ${this.refusedReason}`;
      return;
    }
    const labels = Object.fromEntries(FIELDS.map((definition) => [definition.field, definition.label]));
    const lines = describeChanges(this.settings, changes, this.refused, labels);
    if (lines.length === 0) {
      this.result.textContent = 'Nothing changed.';
      return;
    }
    let text = 'Write these settings to the AIOC? They take effect at once but are lost on power-off until stored to flash.';
    if (changesUsbId(changes)) {
      text += ' Changing the USB ids breaks auto-detection: set Aioc.Hid to the device path afterwards.';
    }
    if (await this.confirm(text, lines)) {
      await this.post('/api/aioc/settings', { connectionId: this.connectionId(), confirm: true, changes });
    }
  }

  private async command(kind: 'store' | 'defaults'): Promise<void> {
    const text = kind === 'store'
      ? 'Store the current AIOC settings to flash? They then survive a power-off. While a setting that can transmit on its own is active (beyond the firmware defaults), this needs TX enabled and armed; a PTT source the radio profile refuses is never stored.'
      : 'Load the AIOC firmware defaults? This sets PTT1 to CM108GPIO3|SERIALDTRNRTS and PTT2 to CM108GPIO4 (not stored until you store to flash).';
    if (await this.confirm(text, [])) {
      await this.post(`/api/aioc/${kind}`, { connectionId: this.connectionId(), confirm: true });
    }
  }

  private async post(path: string, body: unknown): Promise<void> {
    try {
      const response = await fetch(path, {
        method: 'POST',
        credentials: 'same-origin',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body),
      });
      const json = (await response.json()) as Record<string, unknown>;
      if (response.ok) {
        this.show(json as unknown as AiocStatus);
        this.result.textContent = 'Written.';
      } else if (response.status === 409) {
        const items = (json.items as { description: string }[] | undefined) ?? [];
        this.result.textContent = `Refused: ${String(json.message)} (${items.map((i) => i.description).join('; ')})`;
        if (json.error === 'profile-refused') {
          // The read-back state may itself be the problem (a refused source already set): show it again.
          await this.reloadKeepingResult();
        }
      } else {
        this.result.textContent = `Not written: ${String(json.message ?? response.status)}`;
      }
    } catch {
      this.result.textContent = 'The request failed.';
    }
  }

  private confirm(text: string, lines: string[]): Promise<boolean> {
    this.dialogText.textContent = text;
    this.dialogList.replaceChildren(...lines.map((line) => {
      const li = document.createElement('li');
      li.textContent = line;
      return li;
    }));
    this.dialog.showModal();
    this.dialogCancel.focus();
    return new Promise((resolve) => {
      this.confirmResolve = resolve;
    });
  }

  private closeDialog(ok: boolean): void {
    if (this.dialog.open) {
      this.dialog.close();
    }
    const resolve = this.confirmResolve;
    this.confirmResolve = null;
    resolve?.(ok);
  }
}
