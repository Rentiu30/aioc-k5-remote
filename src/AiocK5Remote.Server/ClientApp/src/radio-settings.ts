// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import {
  RadioMemoryBar, byId, enterTogglesCheckboxes, memoryRequest,
} from './radio-memory-bar.js';
import {
  canWrite, errorMessage, formatLocalTime,
  type MemoryPreview, type MemorySettings, type MemoryStatus, type SettingField, type SettingGroup,
} from './radio-memory-logic.js';

/**
 * The Radio settings tab: the settings of the last radio read (GET /api/memory/settings) as one fieldset per group
 * in radio menu order, with the radio menu name next to each label. Read-only settings are shown disabled with their
 * reason; a stored value the radio would not accept is marked. Changes are reviewed (preview), confirmed in the
 * dialog and written; afterwards the form shows the read-back values and the power-cycle banner. The SettingsForm
 * class is also used by the Memory tab for the scan list settings.
 */

/** A schema-driven settings form for some of the setting groups. */
export class SettingsForm {
  private fields: SettingField[] = [];
  private readonly inputs = new Map<string, HTMLInputElement | HTMLSelectElement>();

  /**
   * @param container Where the fieldsets go.
   * @param prefix The id prefix of the inputs (unique per form).
   * @param include Which groups this form shows.
   * @param changed Called after every edit.
   */
  constructor(
    private readonly container: HTMLElement,
    private readonly prefix: string,
    private readonly include: (group: SettingGroup) => boolean,
    private readonly changed: () => void,
  ) {
    enterTogglesCheckboxes(container);
  }

  /** Whether the form shows any field. */
  get loaded(): boolean {
    return this.fields.length > 0;
  }

  /** Render the groups (the edits are discarded). */
  show(groups: readonly SettingGroup[]): void {
    this.fields = [];
    this.inputs.clear();
    this.container.replaceChildren(...groups.filter(this.include).map((group) => this.groupNode(group)));
    this.changed();
  }

  /** Remove every field. */
  clear(): void {
    this.fields = [];
    this.inputs.clear();
    this.container.replaceChildren();
    this.changed();
  }

  /** The changed editable settings: id -> new value. */
  changes(): Record<string, string> {
    const changes: Record<string, string> = {};
    for (const field of this.fields) {
      const value = this.valueOf(field);
      if (!field.readOnly && value !== null && value !== field.value) {
        changes[field.id] = value;
      }
    }
    return changes;
  }

  /** The number of changed settings. */
  changeCount(): number {
    return Object.keys(this.changes()).length;
  }

  /** Put every input back to the radio's value. */
  revert(): void {
    for (const field of this.fields) {
      const input = this.inputs.get(field.id);
      if (input instanceof HTMLInputElement && input.type === 'checkbox') {
        input.checked = field.value === 'true';
      } else if (input !== undefined) {
        input.value = field.value;
      }
    }
    this.markDirty();
    this.changed();
  }

  private valueOf(field: SettingField): string | null {
    const input = this.inputs.get(field.id);
    if (input === undefined) {
      return null;
    }
    if (input instanceof HTMLInputElement && input.type === 'checkbox') {
      return input.checked ? 'true' : 'false';
    }
    return input.value;
  }

  private markDirty(): void {
    for (const field of this.fields) {
      const wrapper = this.inputs.get(field.id)?.closest('.setting-field');
      const value = this.valueOf(field);
      wrapper?.classList.toggle('dirty', !field.readOnly && value !== null && value !== field.value);
    }
  }

  private groupNode(group: SettingGroup): HTMLElement {
    const fieldset = document.createElement('fieldset');
    fieldset.className = 'settings-group';
    const legend = document.createElement('legend');
    legend.textContent = group.label;
    const grid = document.createElement('div');
    grid.className = 'settings-grid';
    grid.append(...group.fields.map((field) => this.fieldNode(field)));
    fieldset.append(legend, grid);
    return fieldset;
  }

  private fieldNode(field: SettingField): HTMLElement {
    this.fields.push(field);
    const id = `${this.prefix}-${field.id}`;
    const wrapper = document.createElement('div');
    wrapper.className = 'setting-field';
    wrapper.classList.toggle('readonly', field.readOnly);
    wrapper.classList.toggle('invalid', field.invalid);

    const notes: HTMLElement[] = [];
    const note = (text: string, className: string): void => {
      const small = document.createElement('small');
      small.id = `${id}-${className}`;
      small.className = className;
      small.textContent = text;
      notes.push(small);
    };
    if (field.readOnly) {
      note(`Read-only: ${field.readOnlyReason ?? 'aioc-k5-remote does not change this setting.'}`, 'readonly-reason');
    }
    if (field.invalid) {
      note(field.invalidMessage ?? `The stored value is not valid; the radio uses ${this.display(field, field.value)}.`, 'invalid-note');
    }
    if (field.help !== null && field.help !== '') {
      note(field.help, 'setting-help');
    }

    const kind = field.kind.toLowerCase();
    let input: HTMLInputElement | HTMLSelectElement;
    const label = document.createElement('label');
    label.htmlFor = id;
    const name = document.createElement('span');
    name.textContent = field.label + (field.unit !== null && field.unit !== '' ? ` (${field.unit})` : '');
    label.append(name);
    if (field.menu !== null && field.menu !== '') {
      const menu = document.createElement('span');
      menu.className = 'menu-name';
      menu.textContent = field.menu;
      menu.title = 'Radio menu name';
      label.append(' ', menu);
    }

    if (kind === 'select') {
      const select = document.createElement('select');
      for (const option of field.options) {
        const node = document.createElement('option');
        node.value = option.value;
        node.textContent = option.disabled && option.disabledReason ? `${option.label} (${option.disabledReason})` : option.label;
        // A disabled option that is already set stays selectable as the current value.
        node.disabled = option.disabled && option.value !== field.value;
        select.append(node);
      }
      select.value = field.value;
      input = select;
    } else if (kind === 'toggle') {
      const box = document.createElement('input');
      box.type = 'checkbox';
      box.checked = field.value === 'true';
      input = box;
    } else {
      const text = document.createElement('input');
      if (kind === 'number') {
        text.type = 'number';
        text.step = '1';
        if (field.min !== null) {
          text.min = String(field.min);
        }
        if (field.max !== null) {
          text.max = String(field.max);
        }
      } else {
        text.type = 'text';
        text.autocomplete = 'off';
        text.spellcheck = false;
        if (field.maxLength !== null) {
          text.maxLength = field.maxLength;
        }
        if (field.minLength !== null) {
          text.minLength = field.minLength;
        }
      }
      text.value = field.value;
      input = text;
    }
    input.id = id;
    input.disabled = field.readOnly;
    if (notes.length > 0) {
      input.setAttribute('aria-describedby', notes.map((n) => n.id).join(' '));
    }
    input.addEventListener(kind === 'toggle' || kind === 'select' ? 'change' : 'input', () => {
      this.markDirty();
      this.changed();
    });
    this.inputs.set(field.id, input);

    if (kind === 'toggle') {
      label.classList.add('check');
      label.prepend(input, ' ');
      wrapper.append(label, ...notes);
    } else {
      wrapper.append(label, input, ...notes);
    }
    return wrapper;
  }

  private display(field: SettingField, value: string): string {
    return field.options.find((option) => option.value === value)?.label ?? value;
  }
}

/**
 * Review the form's changes and write them: preview -> confirmation dialog -> write. Returns true after a verified
 * write (the caller reloads the settings).
 */
export async function writeSettings(
  form: SettingsForm, bar: RadioMemoryBar, connectionId: () => string | null, result: HTMLElement,
): Promise<boolean> {
  const changes = form.changes();
  if (Object.keys(changes).length === 0) {
    result.textContent = 'Nothing changed.';
    return false;
  }
  result.textContent = 'Preparing the preview…';
  const preview = await memoryRequest<MemoryPreview>('/api/memory/settings/preview', { changes });
  if (!preview.ok || preview.body === null) {
    result.textContent = `The changes cannot be previewed: ${errorMessage(preview.error, preview.status)}`;
    return false;
  }
  if (!(await bar.dialog.confirm(preview.body))) {
    result.textContent = 'Cancelled; nothing was written.';
    return false;
  }
  result.textContent = 'Writing the settings…';
  const written = await bar.write('/api/memory/settings', { connectionId: connectionId(), confirm: true, changes }, result);
  return written !== null;
}

/** The Radio settings tab. */
export class RadioSettingsView {
  private readonly status = byId<HTMLParagraphElement>('settings-status');
  private readonly reload = byId<HTMLButtonElement>('settings-reload');
  private readonly revert = byId<HTMLButtonElement>('settings-revert');
  private readonly review = byId<HTMLButtonElement>('settings-review');
  private readonly reason = byId<HTMLParagraphElement>('settings-write-reason');
  private readonly result = byId<HTMLParagraphElement>('settings-result');
  private readonly form: SettingsForm;
  private active = false;
  private loadedFor: string | null = null;
  private loading = false;

  constructor(private readonly bar: RadioMemoryBar, private readonly connectionId: () => string | null) {
    this.form = new SettingsForm(byId<HTMLDivElement>('settings-form'), 'setting', (group) => group.id !== 'scan', () => this.renderButtons());
    this.reload.addEventListener('click', () => void this.load());
    this.revert.addEventListener('click', () => this.form.revert());
    this.review.addEventListener('click', () => void this.write());
    bar.onStatus((status) => this.statusChanged(status));
  }

  /** Show or hide the tab; the settings load when the tab is first shown and after every new radio read. */
  setActive(active: boolean): void {
    if (active === this.active) {
      return;
    }
    this.active = active;
    if (active && this.loadedFor === null) {
      void this.load();
    }
  }

  /** Read the settings of the last radio read and show them (pending edits are discarded). */
  async load(): Promise<void> {
    if (this.loading) {
      return;
    }
    this.loading = true;
    this.status.textContent = 'Loading the radio settings…';
    const response = await memoryRequest<MemorySettings>('/api/memory/settings');
    this.loading = false;
    if (response.ok && response.body !== null) {
      this.loadedFor = response.body.readUtc;
      this.form.show(response.body.groups);
      this.status.textContent = `Settings as read from the radio at ${formatLocalTime(response.body.readUtc)}.`;
    } else {
      this.loadedFor = null;
      this.form.clear();
      this.status.textContent = response.error?.code === 'read-first'
        ? 'Read the radio and back it up (above) to see its settings.'
        : `The settings could not be read: ${errorMessage(response.error, response.status)}`;
    }
    this.renderButtons();
  }

  private statusChanged(status: MemoryStatus | null): void {
    const readUtc = status?.image?.readUtc ?? null;
    // A new read of the radio (backup) replaces the shown values unless the operator is editing.
    if (this.active && readUtc !== null && readUtc !== this.loadedFor && this.form.changeCount() === 0 && !this.loading) {
      void this.load();
    }
    this.renderButtons();
  }

  private renderButtons(): void {
    const count = this.form.changeCount();
    const ability = canWrite(this.bar.status, 'settings');
    this.revert.disabled = count === 0;
    this.review.disabled = count === 0 || !ability.ok;
    this.review.textContent = count === 0 ? 'Review changes' : `Review ${count} ${count === 1 ? 'change' : 'changes'}`;
    this.reason.textContent = count > 0 && !ability.ok ? `Cannot write now: ${ability.reason}` : '';
  }

  private async write(): Promise<void> {
    if (await writeSettings(this.form, this.bar, this.connectionId, this.result)) {
      const text = this.result.textContent;
      await this.load();
      this.result.textContent = text;
    }
  }
}
