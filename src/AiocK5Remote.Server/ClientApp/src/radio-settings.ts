// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import {
  RadioMemoryBar, byId, enterTogglesCheckboxes, memoryRequest,
} from './radio-memory-bar.js';
import {
  canWrite, errorMessage, formatLocalTime,
  type MemoryPreview, type MemorySettings, type MemoryStatus, type SettingField, type SettingGroup,
} from './radio-memory-logic.js';
import {
  rowModel, scanListRows, sharedReadOnlyNotes, type RowModel, type SharedNote,
} from './settings-form-logic.js';

/**
 * The Radio settings tab: the settings of the last radio read (GET /api/memory/settings) as a settings list, one
 * section per group in radio menu order and one row per setting: the label with the radio menu name and the dim help
 * on the left, a fixed-width control column on the right (a switch for on/off settings). A read-only setting has no
 * control: it shows a lock, its value and the reason; a stored value the radio would not accept is marked; a changed
 * value is marked "changed". Changes are reviewed (preview), confirmed in the dialog and written; afterwards the form
 * shows the read-back values and the power-cycle banner. The SettingsForm class is also used by the Memory tab for the
 * scan list settings ('scan-lists' layout: SList on its own line, then one table row per scan list).
 */

/** How a SettingsForm arranges its settings. */
export type SettingsLayout = 'list' | 'scan-lists';

/** The member counts of the scan lists (shown in the Channels column of the 'scan-lists' layout). */
export interface ScanListCounts {
  list1: number;
  list2: number;
}

type Control = HTMLInputElement | HTMLSelectElement;

/** A schema-driven settings form for some of the setting groups. */
export class SettingsForm {
  private fields: SettingField[] = [];
  private readonly inputs = new Map<string, Control>();
  /** The row (or table cell) of each setting: it gets the dirty class. */
  private readonly hosts = new Map<string, HTMLElement>();
  /** The "changed" marker of each editable setting. */
  private readonly badges = new Map<string, HTMLElement>();
  /** The Channels cells of the 'scan-lists' layout. */
  private readonly countCells = new Map<1 | 2, HTMLElement>();
  private counts: ScanListCounts | null = null;

  /**
   * @param container Where the groups go.
   * @param prefix The id prefix of the controls (unique per form).
   * @param include Which groups this form shows.
   * @param changed Called after every edit.
   * @param layout 'list' (one row per setting) or 'scan-lists' (SList, then one row per scan list).
   */
  constructor(
    private readonly container: HTMLElement,
    private readonly prefix: string,
    private readonly include: (group: SettingGroup) => boolean,
    private readonly changed: () => void,
    private readonly layout: SettingsLayout = 'list',
  ) {
    enterTogglesCheckboxes(container);
  }

  /** Whether the form shows any field. */
  get loaded(): boolean {
    return this.fields.length > 0;
  }

  /** Render the groups (the edits are discarded). */
  show(groups: readonly SettingGroup[]): void {
    this.reset();
    this.container.replaceChildren(...groups.filter(this.include).map((group) => this.groupNode(group)));
    this.renderCounts();
    this.changed();
  }

  /** Remove every field. */
  clear(): void {
    this.reset();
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

  /** Put every control back to the radio's value. */
  revert(): void {
    for (const field of this.fields) {
      const input = this.inputs.get(field.id);
      if (input instanceof HTMLInputElement && input.type === 'checkbox') {
        input.checked = field.value === 'true';
      } else if (input !== undefined) {
        input.value = field.value;
      }
      if (input !== undefined) {
        this.decorate(field, input);
      }
    }
    this.markDirty();
    this.changed();
  }

  /** The member counts of the scan lists ('scan-lists' layout; null = unknown). */
  setScanListCounts(counts: ScanListCounts | null): void {
    this.counts = counts;
    this.renderCounts();
  }

  private reset(): void {
    this.fields = [];
    this.inputs.clear();
    this.hosts.clear();
    this.badges.clear();
    this.countCells.clear();
  }

  private renderCounts(): void {
    for (const [list, cell] of this.countCells) {
      const count = this.counts === null ? null : list === 1 ? this.counts.list1 : this.counts.list2;
      cell.textContent = count === null ? '—' : String(count);
      cell.title = count === null ? 'Not known yet' : `${count} ${count === 1 ? 'channel' : 'channels'} in scan list ${list}`;
    }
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
      const changed = rowModel(field, this.valueOf(field)).changed;
      this.hosts.get(field.id)?.classList.toggle('dirty', changed);
      const badge = this.badges.get(field.id);
      if (badge !== undefined) {
        badge.hidden = !changed;
      }
    }
  }

  /** Keep the On/Off text of a switch and the tooltip of a select in step with the value. */
  private decorate(field: SettingField, input: Control): void {
    const model = rowModel(field, this.valueOf(field));
    if (input instanceof HTMLInputElement && input.type === 'checkbox') {
      const state = input.parentElement?.querySelector('.switch-state');
      if (state) {
        state.textContent = model.displayValue;
      }
    } else if (input instanceof HTMLSelectElement) {
      input.title = model.displayValue;
    }
  }

  private groupNode(group: SettingGroup): HTMLElement {
    const section = document.createElement('section');
    section.className = 'settings-group';
    const headingId = `${this.prefix}-group-${group.id}`;
    section.setAttribute('aria-labelledby', headingId);
    const heading = document.createElement('h3');
    heading.id = headingId;
    heading.className = 'settings-group-title';
    heading.textContent = group.label;
    const shared = sharedReadOnlyNotes(group.fields);
    const noteId = (note: SharedNote): string => `${this.prefix}-${group.id}-note-${note.number}`;

    const nodes: HTMLElement[] = [heading];
    if (this.layout === 'scan-lists') {
      // The panel title already says "Scan lists"; the group heading stays for screen readers only.
      heading.classList.add('visually-hidden');
      section.classList.add('scanlist-group');
      const layout = scanListRows(group.fields);
      if (layout.slist !== null) {
        nodes.push(this.list([this.rowNode(layout.slist, shared, noteId)]));
      }
      nodes.push(this.scanListTable(layout.rows, shared, noteId));
      if (layout.other.length > 0) {
        nodes.push(this.list(layout.other.map((field) => this.rowNode(field, shared, noteId))));
      }
    } else {
      nodes.push(this.list(group.fields.map((field) => this.rowNode(field, shared, noteId))));
    }
    if (shared.length > 0) {
      const footer = document.createElement('div');
      footer.className = 'group-notes';
      footer.append(...shared.map((note) => {
        const p = document.createElement('p');
        p.id = noteId(note);
        p.className = 'group-note';
        const number = document.createElement('span');
        number.className = 'note-number';
        number.textContent = `Note ${note.number}.`;
        p.append(number, ' ', note.text);
        return p;
      }));
      nodes.push(footer);
    }
    section.append(...nodes);
    return section;
  }

  private list(rows: HTMLElement[]): HTMLElement {
    const list = document.createElement('div');
    list.className = 'setting-list';
    list.append(...rows);
    return list;
  }

  /**
   * The notes of a setting (help, read-only reason, invalid note) as small elements, and the ids the control (or the
   * read-only value) is described by. A read-only reason shared with other settings of the group is a short pointer
   * to the group note.
   */
  private notesOf(field: SettingField, model: RowModel, id: string, shared: SharedNote[], noteId: (note: SharedNote) => string):
    { nodes: HTMLElement[]; describedBy: string[] } {
    const nodes: HTMLElement[] = [];
    const describedBy: string[] = [];
    const small = (text: string, className: string): void => {
      const node = document.createElement('small');
      node.id = `${id}-${className}`;
      node.className = className;
      node.textContent = text;
      nodes.push(node);
      describedBy.push(node.id);
    };
    for (const note of model.notes) {
      const sharedNote = note.kind === 'readonly-reason' ? shared.find((n) => n.fieldIds.includes(field.id)) : undefined;
      if (sharedNote !== undefined) {
        small(`Read-only (note ${sharedNote.number} below).`, note.kind);
        describedBy.push(noteId(sharedNote));
      } else {
        small(note.text, note.kind);
      }
    }
    if (model.help !== null) {
      small(model.help, 'setting-help');
    }
    return { nodes, describedBy };
  }

  private badge(field: SettingField): HTMLElement {
    const badge = document.createElement('span');
    badge.className = 'changed-badge';
    badge.textContent = 'changed';
    badge.hidden = true;
    this.badges.set(field.id, badge);
    return badge;
  }

  /** One row of the settings list. */
  private rowNode(field: SettingField, shared: SharedNote[], noteId: (note: SharedNote) => string): HTMLElement {
    this.fields.push(field);
    const id = `${this.prefix}-${field.id}`;
    const model = rowModel(field, null);
    const row = document.createElement('div');
    row.className = 'setting-row';
    row.classList.toggle('readonly', field.readOnly);
    row.classList.toggle('invalid', field.invalid);
    this.hosts.set(field.id, row);

    const text = document.createElement('div');
    text.className = 'setting-text';
    const head = document.createElement('div');
    head.className = 'setting-head';
    const label = document.createElement(field.readOnly ? 'span' : 'label');
    label.className = 'setting-label';
    label.id = `${id}-label`;
    if (label instanceof HTMLLabelElement) {
      label.htmlFor = id;
    }
    const name = document.createElement('span');
    name.textContent = model.label;
    label.append(name);
    if (model.menuCode !== null) {
      const menu = document.createElement('span');
      menu.className = 'menu-name';
      menu.textContent = model.menuCode;
      menu.title = 'Radio menu name';
      label.append(' ', menu);
    }
    head.append(label);
    if (!field.readOnly) {
      head.append(this.badge(field));
    }
    const notes = this.notesOf(field, model, id, shared, noteId);
    text.append(head, ...notes.nodes);

    const control = document.createElement('div');
    control.className = 'setting-control';
    control.append(this.controlNode(field, model, id, notes.describedBy, null, label.id));
    row.append(text, control);
    return row;
  }

  /** The scan list table: List | Enabled | Priority channel 1 | Priority channel 2 | Channels. */
  private scanListTable(rows: ReturnType<typeof scanListRows>['rows'], shared: SharedNote[], noteId: (note: SharedNote) => string): HTMLElement {
    const wrap = document.createElement('div');
    wrap.className = 'scanlist-wrap';
    const table = document.createElement('table');
    table.className = 'scanlist-table';
    const caption = document.createElement('caption');
    caption.className = 'visually-hidden';
    caption.textContent = 'Scan list settings and channel counts';
    const head = document.createElement('thead');
    const headRow = document.createElement('tr');
    const columns = ['List', 'Enabled', 'Priority channel 1', 'Priority channel 2', 'Channels'];
    headRow.append(...columns.map((title) => {
      const th = document.createElement('th');
      th.scope = 'col';
      th.textContent = title;
      return th;
    }));
    head.append(headRow);
    const body = document.createElement('tbody');
    for (const row of rows) {
      const tr = document.createElement('tr');
      const th = document.createElement('th');
      th.scope = 'row';
      th.textContent = `List ${row.list}`;
      const count = document.createElement('td');
      count.className = 'scanlist-count';
      this.countCells.set(row.list, count);
      const cells = [
        this.cellNode(row.enabled, `List ${row.list} enabled`, shared, noteId),
        this.cellNode(row.priority1, `List ${row.list} priority channel 1`, shared, noteId),
        this.cellNode(row.priority2, `List ${row.list} priority channel 2`, shared, noteId),
        count,
      ];
      // The column titles, shown in front of each cell when the phone layout stacks the table.
      cells.forEach((cell, index) => {
        cell.dataset.label = columns[index + 1];
      });
      tr.append(th, ...cells);
      body.append(tr);
    }
    table.append(caption, head, body);
    wrap.append(table);
    return wrap;
  }

  /** One control cell of the scan list table (empty when the schema lacks the setting). */
  private cellNode(field: SettingField | null, ariaLabel: string, shared: SharedNote[], noteId: (note: SharedNote) => string): HTMLElement {
    const td = document.createElement('td');
    if (field === null) {
      td.textContent = '—';
      return td;
    }
    this.fields.push(field);
    const id = `${this.prefix}-${field.id}`;
    const model = rowModel(field, null);
    td.className = 'scanlist-cell';
    td.classList.toggle('readonly', field.readOnly);
    td.classList.toggle('invalid', field.invalid);
    this.hosts.set(field.id, td);
    const notes = this.notesOf(field, model, id, shared, noteId);
    const body = document.createElement('div');
    body.className = 'scanlist-cell-body';
    body.append(this.controlNode(field, model, id, notes.describedBy, ariaLabel, null));
    if (!field.readOnly) {
      body.append(this.badge(field));
    }
    body.append(...notes.nodes);
    td.append(body);
    return td;
  }

  /**
   * The control of a setting: a switch, a select or an input (registered in inputs), or for a read-only setting a
   * lock with the plain value and no form control at all.
   * @param ariaLabel The accessible name when no label element points at the control (table cells), else null.
   * @param labelId The id of the row label (named by it when the setting is read-only), else null.
   */
  private controlNode(field: SettingField, model: RowModel, id: string, describedBy: string[], ariaLabel: string | null,
    labelId: string | null): HTMLElement {
    if (model.kind === 'readonly') {
      const value = document.createElement('span');
      value.id = id;
      value.className = 'readonly-value';
      const lock = document.createElement('span');
      lock.className = 'lock';
      lock.setAttribute('aria-hidden', 'true');
      lock.textContent = '\u{1F512}';
      const text = document.createElement('span');
      text.className = 'readonly-text';
      text.textContent = model.displayValue;
      text.title = model.displayValue;
      if (ariaLabel !== null) {
        value.setAttribute('aria-label', `${ariaLabel}: ${model.displayValue}`);
      } else if (labelId !== null) {
        value.setAttribute('aria-labelledby', `${labelId} ${id}-text`);
        text.id = `${id}-text`;
      }
      if (describedBy.length > 0) {
        value.setAttribute('aria-describedby', describedBy.join(' '));
      }
      value.append(lock, text);
      return value;
    }

    let input: Control;
    let node: HTMLElement;
    if (model.kind === 'select') {
      const select = document.createElement('select');
      for (const option of field.options) {
        const item = document.createElement('option');
        item.value = option.value;
        item.textContent = option.disabled && option.disabledReason ? `${option.label} (${option.disabledReason})` : option.label;
        // A disabled option that is already set stays selectable as the current value.
        item.disabled = option.disabled && option.value !== field.value;
        select.append(item);
      }
      select.value = field.value;
      input = select;
      node = select;
    } else if (model.kind === 'toggle') {
      const box = document.createElement('input');
      box.type = 'checkbox';
      box.className = 'switch-input';
      box.setAttribute('role', 'switch');
      box.checked = field.value === 'true';
      const state = document.createElement('span');
      state.className = 'switch-state';
      state.setAttribute('aria-hidden', 'true');
      const wrap = document.createElement('span');
      wrap.className = 'switch-wrap';
      wrap.append(box, state);
      input = box;
      node = wrap;
    } else {
      const text = document.createElement('input');
      if (model.kind === 'number') {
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
      node = text;
    }
    input.id = id;
    if (ariaLabel !== null) {
      input.setAttribute('aria-label', ariaLabel);
    }
    if (describedBy.length > 0) {
      input.setAttribute('aria-describedby', describedBy.join(' '));
    }
    input.addEventListener(model.kind === 'toggle' || model.kind === 'select' ? 'change' : 'input', () => {
      this.decorate(field, input);
      this.markDirty();
      this.changed();
    });
    this.inputs.set(field.id, input);
    this.decorate(field, input);
    return node;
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
  // The dialog shows the preview; no stale "Preparing" line below it.
  result.textContent = '';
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
