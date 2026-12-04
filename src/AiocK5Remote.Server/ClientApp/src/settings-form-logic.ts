// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import type { SettingField } from './radio-memory-logic.js';

/**
 * The row model of the settings list (Radio settings tab) and of the scan-list form (Memory tab). Pure module: the
 * DOM glue in radio-settings.ts renders one row per setting from rowModel(), groups the scan list settings with
 * scanListRows() and lets sharedReadOnlyNotes() print a read-only reason that several settings of a group share only
 * once.
 */

/** How a setting is shown: an editable control, or no control at all (read-only). */
export type RowKind = 'toggle' | 'select' | 'number' | 'text' | 'readonly';

/** A note under the label of a row. */
export interface RowNote {
  /** readonly-reason (why it cannot be changed) or invalid-note (the stored value is not valid). */
  kind: 'readonly-reason' | 'invalid-note';
  text: string;
}

/** One row of the settings list. */
export interface RowModel {
  kind: RowKind;
  /** The kind of the control the setting would have when it were editable. */
  inputKind: Exclude<RowKind, 'readonly'>;
  /** The label with the unit, for example "Battery save (ratio)". */
  label: string;
  /** The radio menu name (for example "Sql"), or null. */
  menuCode: string | null;
  /** The help text, or null. */
  help: string | null;
  notes: RowNote[];
  /** The option label for selects, On/Off for toggles, the raw value otherwise ("(empty)" when a read-only value is empty). */
  displayValue: string;
  /** The value differs from the radio's value (never for read-only settings). */
  changed: boolean;
}

/** The text of a read-only reason when the server gives none. */
export const DEFAULT_READONLY_REASON = 'aioc-k5-remote does not change this setting.';

function inputKindOf(field: SettingField): Exclude<RowKind, 'readonly'> {
  const kind = field.kind.toLowerCase();
  return kind === 'select' || kind === 'toggle' || kind === 'number' ? kind : 'text';
}

/** The text a value of a setting is shown as: the option label of a select, On/Off of a toggle, else the value. */
export function displayValueOf(field: SettingField, value: string): string {
  const kind = inputKindOf(field);
  if (kind === 'toggle') {
    return value === 'true' ? 'On' : 'Off';
  }
  if (kind === 'select') {
    return field.options.find((option) => option.value === value)?.label ?? value;
  }
  return value;
}

/** The read-only reason of a setting as shown ("Read-only: ..."). */
export function readOnlyText(field: SettingField): string {
  const reason = field.readOnlyReason !== null && field.readOnlyReason !== '' ? field.readOnlyReason : DEFAULT_READONLY_REASON;
  return `Read-only: ${reason}`;
}

/**
 * The row of a setting.
 * @param field The setting as the server sent it (value = the radio's value).
 * @param currentValue The value of the control now, or null when there is no control (or no edit yet).
 */
export function rowModel(field: SettingField, currentValue: string | null): RowModel {
  const inputKind = inputKindOf(field);
  const notes: RowNote[] = [];
  if (field.readOnly) {
    notes.push({ kind: 'readonly-reason', text: readOnlyText(field) });
  }
  if (field.invalid) {
    notes.push({
      kind: 'invalid-note',
      text: field.invalidMessage !== null && field.invalidMessage !== ''
        ? field.invalidMessage
        : `The stored value is not valid; the radio uses ${displayValueOf(field, field.value)}.`,
    });
  }
  const value = field.readOnly || currentValue === null ? field.value : currentValue;
  let displayValue = displayValueOf(field, value);
  if (field.readOnly && displayValue === '') {
    displayValue = '(empty)';
  }
  return {
    kind: field.readOnly ? 'readonly' : inputKind,
    inputKind,
    label: field.label + (field.unit !== null && field.unit !== '' ? ` (${field.unit})` : ''),
    menuCode: field.menu !== null && field.menu !== '' ? field.menu : null,
    help: field.help !== null && field.help !== '' ? field.help : null,
    notes,
    displayValue,
    changed: !field.readOnly && currentValue !== null && currentValue !== field.value,
  };
}

/** A read-only reason that two or more settings of a group share: printed once under the group. */
export interface SharedNote {
  /** 1-based number of the note in its group. */
  number: number;
  /** The reason as shown ("Read-only: ..."). */
  text: string;
  /** The ids of the settings with this reason, in group order. */
  fieldIds: string[];
}

/**
 * The read-only reasons of a group that more than one setting shares, numbered in order of first use. A row whose
 * reason is shared shows only "Read-only (note N)"; the full reason is printed once below the group.
 */
export function sharedReadOnlyNotes(fields: readonly SettingField[]): SharedNote[] {
  const byText = new Map<string, string[]>();
  for (const field of fields) {
    if (field.readOnly) {
      const text = readOnlyText(field);
      const ids = byText.get(text) ?? [];
      ids.push(field.id);
      byText.set(text, ids);
    }
  }
  const notes: SharedNote[] = [];
  for (const [text, fieldIds] of byText) {
    if (fieldIds.length > 1) {
      notes.push({ number: notes.length + 1, text, fieldIds });
    }
  }
  return notes;
}

/** One scan list of the scan-list form: its on/off setting and its two priority channels (null = not in the schema). */
export interface ScanListRow {
  list: 1 | 2;
  enabled: SettingField | null;
  priority1: SettingField | null;
  priority2: SettingField | null;
}

/** The scan list settings arranged for the scan-list form. */
export interface ScanListLayout {
  /** SList: which list the channel scan uses (LIST1, LIST2, ALL), or null. */
  slist: SettingField | null;
  rows: ScanListRow[];
  /** Any other setting of the group (shown as plain rows, so nothing is lost when the schema grows). */
  other: SettingField[];
}

/** Arrange the scan group's settings: SList on its own, then one row per list (scanList{1,2}Enabled / Priority{1,2}). */
export function scanListRows(fields: readonly SettingField[]): ScanListLayout {
  const byId = new Map(fields.map((field) => [field.id, field]));
  const used = new Set<string>();
  const take = (id: string): SettingField | null => {
    const field = byId.get(id);
    if (field === undefined) {
      return null;
    }
    used.add(id);
    return field;
  };
  const slist = take('scanListDefault');
  const rows: ScanListRow[] = ([1, 2] as const).map((list) => ({
    list,
    enabled: take(`scanList${list}Enabled`),
    priority1: take(`scanList${list}Priority1`),
    priority2: take(`scanList${list}Priority2`),
  }));
  return { slist, rows, other: fields.filter((field) => !used.has(field.id)) };
}
