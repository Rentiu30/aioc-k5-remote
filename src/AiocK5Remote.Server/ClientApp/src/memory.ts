// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import {
  RadioMemoryBar, base64Of, byId, downloadBlob, enterTogglesCheckboxes, fillList, memoryRequest,
} from './radio-memory-bar.js';
import {
  BULK_FIELDS, applyBulkEdit, canWrite, channelLabel, channelRow, copyChannels, deleteChannels, effectiveChannels,
  emptySelection, errorMessage, filterScanLog, formatLocalTime, formatMHz, parseMHz, pasteChannels, pendingList,
  prunePending, revertChanges, scanCsv, scanListCounts, scanRow, selectAll, selectClick, stageChanges, toggleScanList,
  validateChannel, allowedPttIds, pttIdProblem, PTT_ID_REASON, SCAN_COLUMNS,
  type BulkPatch, type ChannelOptions, type MemoryBand, type MemoryChannel, type MemoryChannels, type MemoryError, type MemoryImport,
  type MemoryOption, type MemoryPreview, type MemorySettings, type MemoryStatus, type PendingChanges, type ScanLog,
  type Selection,
} from './radio-memory-logic.js';
import { SettingsForm, writeSettings } from './radio-settings.js';

/**
 * The Memory tab with three sections. Channels: the 200 memory channels as a table with checkbox selection (click,
 * Ctrl+click, Shift+click), a "show empty channels" switch, inline scan list (SL1/SL2) toggles, a row editor with
 * every channel field, a bulk editor that sets only the checked fields, copy / paste (stopping at channel 200) /
 * delete, CSV and QuanshengDock .chan import (into pending changes) and export (with the pending changes), and
 * "Review N channel changes" -> preview -> confirmation dialog -> write. Scan lists: the scan list settings of the
 * settings schema (written through the settings endpoints): SList on its own line, then one row per list (enabled,
 * priority channels 1 and 2, member count). Scan activity: the scan activity log, polled every 2 s while the tab is
 * shown, with an "only during scan" filter, Clear and CSV export. The radio's channel scan itself is started with
 * Scan channels on the Operate tab (on the radio: a long press of *).
 */

/** Scan log poll interval while the tab is shown. */
const SCAN_LOG_POLL_MS = 2000;

type EditorKind = 'text' | 'mhz' | 'select' | 'number-select' | 'toggle';

interface EditorField {
  field: keyof MemoryChannel;
  label: string;
  kind: EditorKind;
  options?: (options: ChannelOptions) => MemoryOption[];
}

function toneOptions(options: ChannelOptions): MemoryOption[] {
  const inverted = options.dcs.map((o) => ({ value: o.value.replace(/N$/, 'I'), label: o.label.replace(/N$/, 'I') }));
  return [{ value: '', label: 'Off' }, ...options.ctcss, ...options.dcs, ...inverted.filter((o) => !options.dcs.some((d) => d.value === o.value))];
}

const EDITOR_FIELDS: readonly EditorField[] = [
  { field: 'name', label: 'Name (up to 10 characters)', kind: 'text' },
  { field: 'rxHz', label: 'RX frequency (MHz)', kind: 'mhz' },
  { field: 'duplex', label: 'Duplex', kind: 'select', options: (o) => o.duplex },
  { field: 'offsetHz', label: 'Offset (MHz)', kind: 'mhz' },
  { field: 'rxTone', label: 'RX tone', kind: 'select', options: toneOptions },
  { field: 'txTone', label: 'TX tone', kind: 'select', options: toneOptions },
  { field: 'modulation', label: 'Modulation', kind: 'select', options: (o) => o.modulations },
  { field: 'bandwidth', label: 'Bandwidth', kind: 'select', options: (o) => o.bandwidths },
  { field: 'power', label: 'Power', kind: 'select', options: (o) => o.powers },
  { field: 'stepIndex', label: 'Step (kHz)', kind: 'number-select', options: (o) => o.steps },
  { field: 'scrambler', label: 'Scrambler', kind: 'number-select', options: (o) => o.scramblers },
  { field: 'compander', label: 'Compander', kind: 'select', options: (o) => o.companders },
  { field: 'pttId', label: 'PTT ID', kind: 'select', options: (o) => o.pttIds },
  { field: 'busyLock', label: 'Busy channel lock-out', kind: 'toggle' },
  { field: 'reverse', label: 'Reverse', kind: 'toggle' },
  { field: 'dtmfDecode', label: 'DTMF decode', kind: 'toggle' },
  { field: 'scanList1', label: 'Scan list 1', kind: 'toggle' },
  { field: 'scanList2', label: 'Scan list 2', kind: 'toggle' },
];

const TABLE_COLUMNS: readonly string[] = [
  'Select', 'No.', 'Name', 'RX MHz', 'TX MHz', 'Duplex', 'RX tone', 'TX tone', 'Mode', 'Power', 'SL1', 'SL2', 'Warnings', 'Edit',
];

function two(value: number): string {
  return String(value).padStart(2, '0');
}

function cell(text: string): HTMLTableCellElement {
  const td = document.createElement('td');
  td.textContent = text;
  return td;
}

/** A small form of channel field inputs (the row editor and the bulk editor). */
class ChannelFieldInputs {
  readonly inputs = new Map<keyof MemoryChannel, HTMLInputElement | HTMLSelectElement>();

  constructor(container: HTMLElement, prefix: string, fields: readonly EditorField[], options: ChannelOptions, withApply: boolean,
    readonly applies = new Map<keyof MemoryChannel, HTMLInputElement>()) {
    const nodes: HTMLElement[] = [];
    for (const definition of fields) {
      const id = `${prefix}-${definition.field}`;
      const wrapper = document.createElement('div');
      wrapper.className = 'setting-field';
      let input: HTMLInputElement | HTMLSelectElement;
      if (definition.kind === 'select' || definition.kind === 'number-select') {
        const select = document.createElement('select');
        for (const option of definition.options?.(options) ?? []) {
          const node = document.createElement('option');
          node.value = option.value;
          node.textContent = option.label;
          select.append(node);
        }
        input = select;
      } else if (definition.kind === 'toggle') {
        const box = document.createElement('input');
        box.type = 'checkbox';
        input = box;
      } else {
        const text = document.createElement('input');
        text.type = 'text';
        text.autocomplete = 'off';
        text.spellcheck = false;
        if (definition.field === 'name') {
          text.maxLength = 10;
        } else {
          text.inputMode = 'decimal';
        }
        input = text;
      }
      input.id = id;
      this.inputs.set(definition.field, input);
      const label = document.createElement('label');
      label.htmlFor = id;
      label.textContent = definition.label;
      if (withApply) {
        const apply = document.createElement('input');
        apply.type = 'checkbox';
        apply.id = `${id}-apply`;
        apply.setAttribute('aria-label', `Set ${definition.label}`);
        this.applies.set(definition.field, apply);
        const applyLabel = document.createElement('label');
        applyLabel.className = 'check bulk-apply';
        applyLabel.append(apply, ' Set');
        input.addEventListener('change', () => {
          apply.checked = true;
        });
        wrapper.append(applyLabel);
      }
      if (definition.kind === 'toggle') {
        wrapper.classList.add('toggle-field');
        label.classList.add('check');
        label.prepend(input, ' ');
        wrapper.append(label);
      } else {
        wrapper.append(label, input);
      }
      nodes.push(wrapper);
    }
    container.replaceChildren(...nodes);
  }

  /** Allow only some options of a select (null = all) and show why the others are disabled. */
  restrict(field: keyof MemoryChannel, allowed: readonly string[] | null, reason: string): void {
    const select = this.inputs.get(field);
    if (!(select instanceof HTMLSelectElement)) {
      return;
    }
    for (const option of Array.from(select.options)) {
      option.disabled = allowed !== null && !allowed.includes(option.value);
    }
    let help = select.nextElementSibling;
    if (!(help instanceof HTMLParagraphElement) || !help.classList.contains('help')) {
      help = document.createElement('p');
      help.className = 'help';
      help.id = `${select.id}-help`;
      select.after(help);
      select.setAttribute('aria-describedby', help.id);
    }
    help.textContent = allowed === null ? '' : reason;
  }

  /** Fill the inputs from a channel. */
  fill(channel: MemoryChannel): void {
    for (const [field, input] of this.inputs) {
      const value = channel[field];
      if (input instanceof HTMLInputElement && input.type === 'checkbox') {
        input.checked = value === true;
      } else if (field === 'rxHz' || field === 'offsetHz') {
        input.value = channel.empty && field === 'rxHz' ? '' : formatMHz(value as number);
      } else {
        input.value = String(value ?? '');
      }
    }
  }

  /** The value of one input in the channel's type, or undefined when it is not a valid value. */
  value(field: keyof MemoryChannel): unknown {
    const input = this.inputs.get(field)!;
    if (input instanceof HTMLInputElement && input.type === 'checkbox') {
      return input.checked;
    }
    if (field === 'rxHz' || field === 'offsetHz') {
      const hz = parseMHz(input.value === '' && field === 'offsetHz' ? '0' : input.value);
      return hz === null ? undefined : hz;
    }
    if (field === 'stepIndex' || field === 'scrambler') {
      return Number.parseInt(input.value, 10);
    }
    return input.value;
  }
}

/** The Memory tab. */
export class MemoryView {
  private readonly showEmpty = byId<HTMLInputElement>('channels-show-empty');
  private readonly selectAllButton = byId<HTMLButtonElement>('channels-select-all');
  private readonly selectNoneButton = byId<HTMLButtonElement>('channels-select-none');
  private readonly editButton = byId<HTMLButtonElement>('channels-edit');
  private readonly bulkButton = byId<HTMLButtonElement>('channels-bulk');
  private readonly copyButton = byId<HTMLButtonElement>('channels-copy');
  private readonly pasteButton = byId<HTMLButtonElement>('channels-paste');
  private readonly deleteButton = byId<HTMLButtonElement>('channels-delete');
  private readonly importFile = byId<HTMLInputElement>('channels-import-file');
  private readonly exportFormat = byId<HTMLSelectElement>('channels-export-format');
  private readonly exportButton = byId<HTMLButtonElement>('channels-export');
  private readonly channelsStatus = byId<HTMLParagraphElement>('channels-status');
  private readonly head = byId<HTMLTableRowElement>('channels-head');
  private readonly body = byId<HTMLTableSectionElement>('channels-body');
  private readonly editor = byId<HTMLFieldSetElement>('channel-edit');
  private readonly editorTitle = byId<HTMLLegendElement>('channel-edit-title');
  private readonly editorFields = byId<HTMLDivElement>('channel-edit-fields');
  private readonly editorErrors = byId<HTMLUListElement>('channel-edit-errors');
  private readonly editorCancel = byId<HTMLButtonElement>('channel-edit-cancel');
  private readonly editorDelete = byId<HTMLButtonElement>('channel-edit-delete');
  private readonly editorApply = byId<HTMLButtonElement>('channel-edit-apply');
  private readonly bulk = byId<HTMLFieldSetElement>('channel-bulk');
  private readonly bulkTitle = byId<HTMLLegendElement>('channel-bulk-title');
  private readonly bulkFields = byId<HTMLDivElement>('channel-bulk-fields');
  private readonly bulkCancel = byId<HTMLButtonElement>('channel-bulk-cancel');
  private readonly bulkApply = byId<HTMLButtonElement>('channel-bulk-apply');
  private readonly revertButton = byId<HTMLButtonElement>('channels-revert');
  private readonly reviewButton = byId<HTMLButtonElement>('channels-review');
  private readonly writeReason = byId<HTMLParagraphElement>('channels-write-reason');
  private readonly channelsResult = byId<HTMLParagraphElement>('channels-result');
  private readonly scanRevert = byId<HTMLButtonElement>('scanlists-revert');
  private readonly scanReview = byId<HTMLButtonElement>('scanlists-review');
  private readonly scanReason = byId<HTMLParagraphElement>('scanlists-write-reason');
  private readonly scanResult = byId<HTMLParagraphElement>('scanlists-result');
  private readonly logOnlyScan = byId<HTMLInputElement>('scanlog-only-scan');
  private readonly logClear = byId<HTMLButtonElement>('scanlog-clear');
  private readonly logExport = byId<HTMLButtonElement>('scanlog-export');
  private readonly logStatus = byId<HTMLParagraphElement>('scanlog-status');
  private readonly logHead = byId<HTMLTableRowElement>('scanlog-head');
  private readonly logBody = byId<HTMLTableSectionElement>('scanlog-body');
  private readonly scanForm: SettingsForm;

  private channels: MemoryChannel[] = [];
  private options: ChannelOptions | null = null;
  private bands: MemoryBand[] = [];
  private pending: PendingChanges = {};
  private selection: Selection = emptySelection();
  private clipboard: MemoryChannel[] = [];
  private editing: number | null = null;
  private editorInputs: ChannelFieldInputs | null = null;
  private bulkInputs: ChannelFieldInputs | null = null;
  private shown: number[] = [];
  private loadedFor: string | null = null;
  private settingsFor: string | null = null;
  private loading = false;
  private active = false;
  private scanLog: ScanLog | null = null;
  private logTimer: number | null = null;

  constructor(private readonly bar: RadioMemoryBar, private readonly connectionId: () => string | null) {
    this.scanForm = new SettingsForm(byId<HTMLDivElement>('scanlists-form'), 'scan', (group) => group.id === 'scan', () => this.renderScanButtons(), 'scan-lists');
    this.head.replaceChildren(...TABLE_COLUMNS.map((name) => {
      const th = document.createElement('th');
      th.scope = 'col';
      th.textContent = name;
      return th;
    }));
    this.logHead.replaceChildren(...SCAN_COLUMNS.map((name) => {
      const th = document.createElement('th');
      th.scope = 'col';
      th.textContent = name;
      return th;
    }));
    const view = byId<HTMLElement>('view-memory');
    enterTogglesCheckboxes(view);

    this.showEmpty.addEventListener('change', () => this.render());
    this.selectAllButton.addEventListener('click', () => this.select(selectAll(this.shown)));
    this.selectNoneButton.addEventListener('click', () => this.select(emptySelection()));
    this.editButton.addEventListener('click', () => {
      const first = this.selection.numbers[0];
      if (first !== undefined) {
        this.openEditor(first);
      }
    });
    this.bulkButton.addEventListener('click', () => this.openBulk());
    this.copyButton.addEventListener('click', () => this.copy());
    this.pasteButton.addEventListener('click', () => this.paste());
    this.deleteButton.addEventListener('click', () => this.stage(deleteChannels(this.effective(), this.selection.numbers), 'Marked for deletion'));
    this.importFile.addEventListener('change', () => void this.importChannels());
    this.exportButton.addEventListener('click', () => void this.exportChannels());
    this.editorCancel.addEventListener('click', () => this.closeEditor());
    this.editorDelete.addEventListener('click', () => this.deleteEdited());
    this.editorApply.addEventListener('click', () => this.applyEditor());
    this.bulkCancel.addEventListener('click', () => {
      this.bulk.hidden = true;
    });
    this.bulkApply.addEventListener('click', () => this.applyBulk());
    this.revertButton.addEventListener('click', () => {
      this.pending = revertChanges(this.pending);
      this.channelsResult.textContent = 'Pending channel changes discarded.';
      this.render();
    });
    this.reviewButton.addEventListener('click', () => void this.writeChannels());
    this.scanRevert.addEventListener('click', () => this.scanForm.revert());
    this.scanReview.addEventListener('click', () => void this.writeScanLists());
    this.logOnlyScan.addEventListener('change', () => this.renderScanLog());
    this.logClear.addEventListener('click', () => void this.clearScanLog());
    this.logExport.addEventListener('click', () => this.exportScanLog());

    this.body.addEventListener('click', (event) => this.rowClick(event));
    this.body.addEventListener('change', (event) => this.rowChange(event));
    bar.onStatus((status) => this.statusChanged(status));
  }

  /** Show or hide the tab: loads the channels on first show and polls the scan log while shown. */
  setActive(active: boolean): void {
    if (active === this.active) {
      return;
    }
    this.active = active;
    if (active) {
      if (this.loadedFor === null) {
        void this.load();
      }
      void this.pollScanLog();
    } else if (this.logTimer !== null) {
      window.clearTimeout(this.logTimer);
      this.logTimer = null;
    }
  }

  /** Read the channels and the scan list settings of the last radio read; pending changes are kept. */
  async load(): Promise<void> {
    if (this.loading) {
      return;
    }
    this.loading = true;
    this.channelsStatus.textContent = 'Loading the memory channels…';
    const [channels, settings] = await Promise.all([
      memoryRequest<MemoryChannels>('/api/memory/channels'),
      memoryRequest<MemorySettings>('/api/memory/settings'),
    ]);
    this.loading = false;
    if (channels.ok && channels.body !== null) {
      this.channels = channels.body.channels;
      this.bands = channels.body.txBands;
      this.loadedFor = channels.body.readUtc;
      if (this.options === null) {
        this.options = channels.body.options;
        this.editorInputs = new ChannelFieldInputs(this.editorFields, 'ch-edit', EDITOR_FIELDS, this.options, false);
        this.bulkInputs = new ChannelFieldInputs(
          this.bulkFields, 'ch-bulk', EDITOR_FIELDS.filter((f) => BULK_FIELDS.includes(f.field)), this.options, true);
      }
      this.pending = prunePending(this.pending, this.channels);
      this.channelsStatus.textContent = `Channels as read from the radio at ${formatLocalTime(channels.body.readUtc)}.`;
    } else {
      this.channels = [];
      this.loadedFor = null;
      this.channelsStatus.textContent = channels.error?.code === 'read-first'
        ? 'Read the radio and back it up (above) to see its memory channels.'
        : `The channels could not be read: ${errorMessage(channels.error, channels.status)}`;
    }
    if (settings.ok && settings.body !== null) {
      this.settingsFor = settings.body.readUtc;
      // Pending scan list edits are kept; the preview compares them with the server's current values anyway.
      if (this.scanForm.changeCount() === 0) {
        this.scanForm.show(settings.body.groups);
      }
    } else {
      this.settingsFor = null;
      this.scanForm.clear();
    }
    this.render();
  }

  // ---- Channel grid -----------------------------------------------------------------------------------------

  private effective(): MemoryChannel[] {
    return effectiveChannels(this.channels, this.pending);
  }

  /** The channel as the radio holds it (last read), or undefined. */
  private original(number: number): MemoryChannel | undefined {
    return this.channels.find((c) => c.number === number);
  }

  /** What the server would refuse in a changed channel: codec and TX band rules, and the PTT ID rule. */
  private writeProblems(channel: MemoryChannel): string[] {
    const errors = validateChannel(channel, this.bands).errors;
    if (pttIdProblem(this.original(channel.number), channel) !== null) {
      errors.push(`PTT ID ${channel.pttId} can only be turned off or kept (${PTT_ID_REASON})`);
    }
    return errors;
  }

  private render(): void {
    const effective = this.effective();
    const original = new Map(this.channels.map((channel) => [channel.number, channel]));
    const selected = new Set(this.selection.numbers);
    const visible = effective.filter((channel) =>
      this.showEmpty.checked || !channel.empty || String(channel.number) in this.pending || original.get(channel.number)?.empty === false
      || selected.has(channel.number));
    this.shown = visible.map((channel) => channel.number);

    // The rows are rebuilt: keep the keyboard focus on the same control of the same row.
    const focused = document.activeElement instanceof HTMLElement && this.body.contains(document.activeElement)
      ? { number: this.numberOf(document.activeElement), action: document.activeElement.dataset.action } : null;

    this.body.replaceChildren(...visible.map((channel) => {
      const row = channelRow(channel, this.bands);
      const tr = document.createElement('tr');
      tr.dataset.number = String(channel.number);
      tr.classList.toggle('selected', selected.has(channel.number));
      tr.classList.toggle('dirty', String(channel.number) in this.pending);
      tr.classList.toggle('empty-row', channel.empty);

      const selectCell = document.createElement('td');
      const box = document.createElement('input');
      box.type = 'checkbox';
      box.dataset.action = 'select';
      box.checked = selected.has(channel.number);
      box.setAttribute('aria-label', `Select ${row.label}`);
      selectCell.append(box);

      const listCell = (list: 1 | 2, on: boolean): HTMLTableCellElement => {
        const td = document.createElement('td');
        const toggle = document.createElement('input');
        toggle.type = 'checkbox';
        toggle.dataset.action = `sl${list}`;
        toggle.checked = on;
        toggle.disabled = channel.empty;
        toggle.setAttribute('aria-label', `${row.label} in scan list ${list}`);
        td.append(toggle);
        return td;
      };

      const warnings = cell(row.warnings.join('; '));
      warnings.className = row.warnings.length > 0 ? 'warning-cell' : '';
      const editCell = document.createElement('td');
      const edit = document.createElement('button');
      edit.type = 'button';
      edit.className = 'secondary small';
      edit.dataset.action = 'edit';
      edit.textContent = channel.empty ? 'Add' : 'Edit';
      edit.setAttribute('aria-label', `${channel.empty ? 'Add' : 'Edit'} ${row.label}`);
      editCell.append(edit);

      tr.append(
        selectCell, cell(row.label), cell(channel.empty ? '(empty)' : row.name), cell(row.rx), cell(row.tx), cell(row.duplex),
        cell(row.rxTone), cell(row.txTone), cell(row.mode), cell(row.power), listCell(1, row.scanList1), listCell(2, row.scanList2),
        warnings, editCell,
      );
      return tr;
    }));
    if (focused !== null && focused.number !== null && focused.action !== undefined) {
      this.body.querySelector<HTMLElement>(`tr[data-number="${focused.number}"] [data-action="${focused.action}"]`)?.focus();
    }
    this.renderButtons();
  }

  private renderButtons(): void {
    const count = Object.keys(this.pending).length;
    const any = this.selection.numbers.length > 0;
    const loaded = this.loadedFor !== null;
    this.editButton.disabled = !loaded || !any;
    this.bulkButton.disabled = !loaded || !any;
    this.copyButton.disabled = !loaded || !any;
    this.pasteButton.disabled = !loaded || !any || this.clipboard.length === 0;
    this.deleteButton.disabled = !loaded || !any;
    this.exportButton.disabled = !loaded;
    this.importFile.disabled = !loaded;
    this.revertButton.disabled = count === 0;
    const ability = canWrite(this.bar.status, 'channels');
    this.reviewButton.disabled = count === 0 || !ability.ok;
    this.reviewButton.textContent = count === 0 ? 'Review channel changes' : `Review ${count} channel ${count === 1 ? 'change' : 'changes'}`;
    this.writeReason.textContent = count > 0 && !ability.ok ? `Cannot write now: ${ability.reason}` : '';
    // The Channels column of the scan list table follows the pending channel edits (SL1/SL2).
    this.scanForm.setScanListCounts(loaded ? scanListCounts(this.effective()) : null);
    this.bulkTitle.textContent = `Bulk edit ${this.selection.numbers.length} selected ${this.selection.numbers.length === 1 ? 'channel' : 'channels'}`;
  }

  private select(selection: Selection): void {
    this.selection = selection;
    this.render();
  }

  private numberOf(target: EventTarget | null): number | null {
    const row = target instanceof Element ? target.closest<HTMLTableRowElement>('tr[data-number]') : null;
    return row === null ? null : Number(row.dataset.number);
  }

  private rowClick(event: MouseEvent): void {
    const target = event.target;
    const number = this.numberOf(target);
    if (number === null || !(target instanceof Element)) {
      return;
    }
    const action = target.closest<HTMLElement>('[data-action]')?.dataset.action;
    if (action === 'edit') {
      this.openEditor(number);
      return;
    }
    if (action !== undefined) {
      return; // Checkboxes are handled on change.
    }
    this.select(selectClick(this.selection, number, { ctrl: event.ctrlKey || event.metaKey, shift: event.shiftKey }, this.shown));
  }

  private rowChange(event: Event): void {
    const target = event.target;
    const number = this.numberOf(target);
    if (number === null || !(target instanceof HTMLInputElement)) {
      return;
    }
    const channel = this.effective().find((c) => c.number === number);
    if (channel === undefined) {
      return;
    }
    switch (target.dataset.action) {
      case 'select':
        this.select(selectClick(this.selection, number, { ctrl: true, shift: false }, this.shown));
        break;
      case 'sl1':
        this.stage(toggleScanList(channel, 1), 'Scan list 1 changed');
        break;
      case 'sl2':
        this.stage(toggleScanList(channel, 2), 'Scan list 2 changed');
        break;
      default:
        break;
    }
  }

  private stage(changes: MemoryChannel[], what: string): void {
    if (changes.length === 0) {
      this.channelsResult.textContent = 'Nothing to change (empty channels are skipped).';
      return;
    }
    this.pending = stageChanges(this.pending, this.channels, changes);
    this.channelsResult.textContent = `${what}: ${changes.map((c) => channelLabel(c.number)).join(', ')} (pending until written).`;
    this.render();
  }

  private copy(): void {
    this.clipboard = copyChannels(this.effective(), this.selection.numbers);
    this.channelsResult.textContent = this.clipboard.length === 0
      ? 'Nothing copied (empty channels are skipped).'
      : `Copied ${this.clipboard.length} ${this.clipboard.length === 1 ? 'channel' : 'channels'}. Select the first target channel and press "Paste at selected".`;
    this.renderButtons();
  }

  private paste(): void {
    const start = this.selection.numbers[0];
    if (start === undefined || this.clipboard.length === 0) {
      return;
    }
    const result = pasteChannels(this.clipboard, start);
    this.stage(result.channels, 'Pasted');
    if (result.dropped > 0) {
      this.channelsResult.textContent += ` ${result.dropped} did not fit below channel 200 and were not pasted.`;
    }
  }

  // ---- Row editor -------------------------------------------------------------------------------------------

  private openEditor(number: number): void {
    const channel = this.effective().find((c) => c.number === number);
    if (channel === undefined || this.editorInputs === null) {
      return;
    }
    this.editing = number;
    this.editorTitle.textContent = channel.empty ? `Add ${channelLabel(number)}` : `Edit ${channelLabel(number)}`;
    this.editorInputs.fill(channel);
    this.editorInputs.restrict('pttId', allowedPttIds(this.original(number)), PTT_ID_REASON);
    this.editorDelete.disabled = channel.empty;
    this.editorErrors.replaceChildren();
    this.editor.hidden = false;
    this.bulk.hidden = true;
    this.editorInputs.inputs.get('name')?.focus();
  }

  private closeEditor(): void {
    this.editing = null;
    this.editor.hidden = true;
  }

  private applyEditor(): void {
    if (this.editing === null || this.editorInputs === null) {
      return;
    }
    const base = this.effective().find((c) => c.number === this.editing);
    if (base === undefined) {
      return;
    }
    const edited: Record<string, unknown> = { ...base, number: this.editing, empty: false };
    const errors: string[] = [];
    for (const definition of EDITOR_FIELDS) {
      const value = this.editorInputs.value(definition.field);
      if (value === undefined) {
        errors.push(`${definition.label}: enter a frequency in MHz, for example 145.500`);
      } else {
        edited[definition.field] = value;
      }
    }
    const channel = edited as unknown as MemoryChannel;
    if (errors.length === 0) {
      const validation = validateChannel(channel, this.bands);
      errors.push(...validation.errors);
      const pttId = pttIdProblem(this.original(channel.number), channel);
      if (pttId !== null) {
        errors.push(`${pttId}. ${PTT_ID_REASON}`);
      }
      if (validation.errors.length === 0 && validation.warnings.length > 0) {
        this.channelsResult.textContent = `Note: ${validation.warnings.join('; ')}.`;
      }
    }
    fillList(this.editorErrors, errors);
    if (errors.length > 0) {
      return;
    }
    this.closeEditor();
    this.stage([channel], 'Edited');
  }

  private deleteEdited(): void {
    if (this.editing === null) {
      return;
    }
    const number = this.editing;
    this.closeEditor();
    this.stage(deleteChannels(this.effective(), [number]), 'Marked for deletion');
  }

  // ---- Bulk editor ------------------------------------------------------------------------------------------

  private openBulk(): void {
    if (this.bulkInputs === null || this.selection.numbers.length === 0) {
      return;
    }
    const first = this.effective().find((c) => c.number === this.selection.numbers[0] && !c.empty) ?? this.effective().find((c) => !c.empty);
    if (first !== undefined) {
      this.bulkInputs.fill(first);
    }
    for (const apply of this.bulkInputs.applies.values()) {
      apply.checked = false;
    }
    // A bulk edit can only turn the PTT ID off (each channel may keep its own value, which a bulk set cannot express).
    this.bulkInputs.restrict('pttId', allowedPttIds(undefined), PTT_ID_REASON);
    const pttInput = this.bulkInputs.inputs.get('pttId');
    if (pttInput !== undefined) {
      pttInput.value = 'Off';
    }
    this.closeEditor();
    this.bulk.hidden = false;
    this.renderButtons();
  }

  private applyBulk(): void {
    if (this.bulkInputs === null) {
      return;
    }
    const patch: BulkPatch = {};
    for (const [field, apply] of this.bulkInputs.applies) {
      const value = this.bulkInputs.value(field);
      if (apply.checked && value === undefined) {
        this.channelsResult.textContent = `Bulk edit: the ${field} value is not valid.`;
        return;
      }
      patch[field] = { apply: apply.checked, value };
    }
    if (!Object.values(patch).some((entry) => entry?.apply === true)) {
      this.channelsResult.textContent = 'Bulk edit: check "Set" next to the fields to change.';
      return;
    }
    const changes = applyBulkEdit(this.effective(), this.selection.numbers, patch);
    const refused = changes.map((c) => ({ c, errors: this.writeProblems(c) })).filter((r) => r.errors.length > 0);
    if (refused.length > 0) {
      this.channelsResult.textContent = `Bulk edit not applied: ${refused.map((r) => `${channelLabel(r.c.number)} ${r.errors.join(', ')}`).join('; ')}.`;
      return;
    }
    this.stage(changes, 'Bulk edited');
  }

  // ---- Import / export --------------------------------------------------------------------------------------

  private async importChannels(): Promise<void> {
    const file = this.importFile.files?.[0];
    if (file === undefined) {
      return;
    }
    const format = /\.chan$/i.test(file.name) ? 'chan' : 'csv';
    this.channelsResult.textContent = `Importing ${file.name}…`;
    try {
      const contentBase64 = base64Of(await file.arrayBuffer());
      const response = await memoryRequest<MemoryImport>('/api/memory/channels/import', { format, contentBase64 });
      if (!response.ok || response.body === null) {
        this.channelsResult.textContent = `The file could not be imported: ${errorMessage(response.error, response.status)}`;
        return;
      }
      const imported = response.body;
      this.stage(imported.channels, `Imported ${imported.channels.length} from ${file.name}`);
      if (imported.problems.length > 0) {
        const shown = imported.problems.slice(0, 5).map((p) => (p.row > 0 ? `row ${p.row}: ${p.message}` : p.message));
        this.channelsResult.textContent += ` ${imported.problems.length} rows were refused: ${shown.join('; ')}${imported.problems.length > 5 ? '; …' : ''}.`;
      }
    } catch {
      this.channelsResult.textContent = 'The file could not be read.';
    } finally {
      this.importFile.value = '';
    }
  }

  private async exportChannels(): Promise<void> {
    const format = this.exportFormat.value === 'chan' ? 'chan' : 'csv';
    try {
      const response = await fetch('/api/memory/channels/export', {
        method: 'POST',
        credentials: 'same-origin',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ format, changes: pendingList(this.pending) }),
      });
      if (!response.ok) {
        let error: MemoryError | null = null;
        try {
          error = (await response.json()) as MemoryError;
        } catch {
          error = null;
        }
        this.channelsResult.textContent = `Export failed: ${errorMessage(error, response.status)}`;
        return;
      }
      const name = /filename="?([^";]+)"?/i.exec(response.headers.get('Content-Disposition') ?? '')?.[1] ?? `uvk5-channels.${format}`;
      downloadBlob(await response.blob(), name);
      const count = Object.keys(this.pending).length;
      this.channelsResult.textContent = `Exported ${name}${count > 0 ? ` including ${count} pending ${count === 1 ? 'change' : 'changes'}` : ''}.`;
    } catch {
      this.channelsResult.textContent = 'Export failed: the server could not be reached.';
    }
  }

  // ---- Write ------------------------------------------------------------------------------------------------

  private async writeChannels(): Promise<void> {
    const changes = pendingList(this.pending);
    const refused = changes.map((c) => ({ c, errors: this.writeProblems(c) })).filter((r) => r.errors.length > 0);
    if (refused.length > 0) {
      this.channelsResult.textContent = `Fix these first: ${refused.map((r) => `${channelLabel(r.c.number)} ${r.errors.join(', ')}`).join('; ')}.`;
      return;
    }
    this.channelsResult.textContent = 'Preparing the preview…';
    const preview = await memoryRequest<MemoryPreview>('/api/memory/channels/preview', { changes });
    if (!preview.ok || preview.body === null) {
      this.channelsResult.textContent = `The changes cannot be previewed: ${errorMessage(preview.error, preview.status)}`;
      return;
    }
    this.channelsResult.textContent = '';
    if (!(await this.bar.dialog.confirm(preview.body))) {
      this.channelsResult.textContent = 'Cancelled; nothing was written. The changes are still pending.';
      return;
    }
    this.channelsResult.textContent = 'Writing the channels…';
    const written = await this.bar.write('/api/memory/channels', { connectionId: this.connectionId(), confirm: true, changes }, this.channelsResult);
    if (written !== null) {
      const text = this.channelsResult.textContent;
      this.pending = {};
      await this.load();
      this.channelsResult.textContent = text;
    }
  }

  private renderScanButtons(): void {
    const count = this.scanForm.changeCount();
    const ability = canWrite(this.bar.status, 'settings');
    this.scanRevert.disabled = count === 0;
    this.scanReview.disabled = count === 0 || !ability.ok;
    this.scanReview.textContent = count === 0 ? 'Review scan list changes' : `Review ${count} scan list ${count === 1 ? 'change' : 'changes'}`;
    this.scanReason.textContent = count > 0 && !ability.ok ? `Cannot write now: ${ability.reason}` : '';
  }

  private async writeScanLists(): Promise<void> {
    if (await writeSettings(this.scanForm, this.bar, this.connectionId, this.scanResult)) {
      const text = this.scanResult.textContent;
      const settings = await memoryRequest<MemorySettings>('/api/memory/settings');
      if (settings.ok && settings.body !== null) {
        this.settingsFor = settings.body.readUtc;
        this.scanForm.show(settings.body.groups);
      }
      this.scanResult.textContent = text;
    }
  }

  private statusChanged(status: MemoryStatus | null): void {
    const readUtc = status?.image?.readUtc ?? null;
    // A new read of the radio (backup): reload the channels (pending changes are kept) and the scan list settings.
    if (this.active && readUtc !== null && (readUtc !== this.loadedFor || readUtc !== this.settingsFor) && !this.loading) {
      void this.load();
    }
    this.renderButtons();
    this.renderScanButtons();
  }

  // ---- Scan activity log ------------------------------------------------------------------------------------

  private async pollScanLog(): Promise<void> {
    if (this.logTimer !== null) {
      window.clearTimeout(this.logTimer);
      this.logTimer = null;
    }
    const response = await memoryRequest<ScanLog>('/api/scan-log');
    if (response.ok && response.body !== null) {
      this.scanLog = response.body;
      this.renderScanLog();
    } else {
      this.setLogStatus(`The scan activity log could not be read: ${errorMessage(response.error, response.status)}`);
    }
    if (this.active) {
      this.logTimer = window.setTimeout(() => void this.pollScanLog(), SCAN_LOG_POLL_MS);
    }
  }

  private shownLog(): ReturnType<typeof filterScanLog> {
    return filterScanLog(this.scanLog?.entries ?? [], this.logOnlyScan.checked);
  }

  private renderScanLog(): void {
    const entries = this.shownLog();
    const key = JSON.stringify(entries) + String(this.logOnlyScan.checked);
    if (this.logBody.dataset.rows !== key) {
      this.logBody.dataset.rows = key;
      this.logBody.replaceChildren(...entries.map((entry) => {
        const tr = document.createElement('tr');
        if (entry.endUtc === null) {
          tr.className = 'log-info';
        }
        tr.append(...scanRow(entry).map(cell));
        return tr;
      }));
    }
    const total = this.scanLog?.entries.length ?? 0;
    this.setLogStatus(`Showing ${entries.length} of ${total} entries, newest first (the server keeps the newest ${this.scanLog?.capacity ?? 0}).`);
    this.logExport.disabled = entries.length === 0;
  }

  private setLogStatus(text: string): void {
    // Only on change, so the live region is not re-announced every 2 s.
    if (this.logStatus.textContent !== text) {
      this.logStatus.textContent = text;
    }
  }

  private async clearScanLog(): Promise<void> {
    const response = await memoryRequest<ScanLog>('/api/scan-log/clear', {});
    if (response.ok && response.body !== null) {
      this.scanLog = response.body;
      this.renderScanLog();
    } else {
      this.setLogStatus(`The scan activity log could not be cleared: ${errorMessage(response.error, response.status)}`);
    }
  }

  private exportScanLog(): void {
    const entries = this.shownLog();
    if (entries.length === 0) {
      return;
    }
    const now = new Date();
    const stamp = `${now.getFullYear()}${two(now.getMonth() + 1)}${two(now.getDate())}-${two(now.getHours())}${two(now.getMinutes())}${two(now.getSeconds())}`;
    downloadBlob(new Blob(['\uFEFF' + scanCsv(entries)], { type: 'text/csv;charset=utf-8' }), `scan-activity-${stamp}.csv`);
  }
}
