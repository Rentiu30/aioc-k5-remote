// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import { formatFrequency } from './protocol.js';

/**
 * The Log tab: formatting, filtering and CSV export of the TX audit log (GET /api/audit/tx). Pure module: no DOM
 * access, so it runs in the Jint tests as well as in the browser.
 */

/** One audit entry in the audit file's JSON shape (TxAuditEvent: camelCase, enums as strings). */
export interface AuditEntry {
  timestamp: string;
  kind: string;
  holderId: string | null;
  txPathId: string | null;
  frequencyHz: number | null;
  refusal: string | null;
  unkeyReason: string | null;
  /** A .NET TimeSpan text such as 00:00:03.3000000. */
  duration: string | null;
  detail: string | null;
}

/** The response of GET /api/audit/tx. */
export interface AuditLog {
  entries: AuditEntry[];
  total: number;
  truncated: boolean;
  skipped: number;
  error: string | null;
}

export interface AuditFilter {
  /** Free text, matched case-insensitively against every shown cell. */
  text: string;
  /** An exact event kind, or '' for all. */
  kind: string;
}

/** The table columns. */
export const AUDIT_COLUMNS: readonly string[] = ['Time', 'Event', 'Frequency', 'Duration', 'Reason', 'Operator', 'Path', 'Detail'];

/** The CSV columns (raw values). */
export const CSV_COLUMNS: readonly string[] = [
  'timestamp', 'kind', 'frequencyHz', 'durationSeconds', 'reason', 'holderId', 'txPathId', 'detail',
];

const KIND_LABELS: Readonly<Record<string, string>> = {
  KeyRefused: 'Key refused',
  Keyed: 'Keyed',
  Unkeyed: 'Unkeyed',
  UnkeyFailed: 'Unkey failed',
  ForcedUnkey: 'Forced unkey',
  SettingChanged: 'Setting changed',
  SettingRefused: 'Setting refused',
  SettingFailed: 'Setting failed',
  SettingAlert: 'Setting alert',
  MemoryBackup: 'Memory backup',
  MemoryWritten: 'Memory written',
  MemoryWriteRefused: 'Memory write refused',
  MemoryWriteFailed: 'Memory write failed',
  MemoryRestored: 'Memory restored',
  RadioRefused: 'Radio refused TX',
  MemoryBackupDeleted: 'Backup deleted',
};

const TX_KINDS: ReadonlySet<string> = new Set(['Keyed', 'UnkeyFailed', 'SettingFailed', 'SettingAlert', 'MemoryWriteFailed']);
const INFO_KINDS: ReadonlySet<string> = new Set(['KeyRefused', 'SettingRefused', 'MemoryWriteRefused', 'RadioRefused']);

/** The readable name of an event kind (an unknown kind is shown as is). */
export function kindLabel(kind: string): string {
  return KIND_LABELS[kind] ?? kind;
}

/** The row tone: 'tx' for transmissions and failures, 'info' for refusals, '' otherwise. */
export function kindTone(kind: string): 'tx' | 'info' | '' {
  return TX_KINDS.has(kind) ? 'tx' : INFO_KINDS.has(kind) ? 'info' : '';
}

/** An ISO timestamp as "YYYY-MM-DD HH:MM:SS UTC" (or with its offset); the fraction is dropped. */
export function formatTimestamp(iso: string): string {
  const match = /^(\d{4}-\d{2}-\d{2})T(\d{2}:\d{2}:\d{2})(?:\.\d+)?(Z|[+-]\d{2}:\d{2})?$/.exec(iso);
  if (match === null) {
    return iso;
  }
  const zone = match[3];
  const suffix = zone === undefined ? '' : zone === 'Z' || zone === '+00:00' ? ' UTC' : ` ${zone}`;
  return `${match[1]} ${match[2]}${suffix}`;
}

/** A TimeSpan text ([d.]hh:mm:ss[.fffffff]) in seconds, or null when absent or unparsable. */
export function durationSeconds(text: string | null): number | null {
  if (text == null) {
    return null;
  }
  const match = /^(?:(\d+)\.)?(\d{1,2}):(\d{2}):(\d{2})(?:\.(\d{1,7}))?$/.exec(text);
  if (match === null) {
    return null;
  }
  const days = match[1] === undefined ? 0 : Number(match[1]);
  const fraction = match[5] === undefined ? 0 : Number(`0.${match[5]}`);
  return days * 86400 + Number(match[2]) * 3600 + Number(match[3]) * 60 + Number(match[4]) + fraction;
}

/** A duration for the table, for example "3.3 s"; "" when absent. */
export function formatDuration(text: string | null): string {
  const seconds = durationSeconds(text);
  return seconds === null ? '' : `${seconds.toFixed(1)} s`;
}

/** The refusal reason (unless None), else the unkey reason, else "". */
export function reasonOf(entry: AuditEntry): string {
  if (entry.refusal != null && entry.refusal !== '' && entry.refusal !== 'None') {
    return entry.refusal;
  }
  return entry.unkeyReason ?? '';
}

const REASON_LABELS: Readonly<Record<string, string>> = {
  RadioControlBusy: 'Radio busy (control running)',
};
/**
 * The readable name of a refusal or unkey reason: a label where one is defined, else the enum name split into words
 * ("TxDisabled" -> "TX disabled", "ServerStarting" -> "Server starting"). The CSV keeps the raw name.
 */
export function reasonLabel(reason: string): string {
  const label = REASON_LABELS[reason];
  if (label !== undefined) {
    return label;
  }
  const words = reason.replace(/([a-z0-9])([A-Z])/g, '$1 $2').split(' ').filter((word) => word !== '');
  return words
    .map((word, index) => (/^(Tx|Rx|Ptt|Tot|Vox|Aioc|Mr)$/.test(word) ? word.toUpperCase() : index === 0 ? word : word.toLowerCase()))
    .join(' ');
}

/**
 * The operator column: a long "fingerprint/page" id shortened to the first 8 characters of each part ("2BB922C2…/8b60afa3…");
 * short ids stay as they are. The table cell's title keeps the full id.
 */
export function shortHolder(holderId: string): string {
  return holderId.split('/').map((part) => (part.length > 12 ? `${part.slice(0, 8)}…` : part)).join('/');
}
/** The table cells of an entry, in AUDIT_COLUMNS order. */
export function tableRow(entry: AuditEntry): string[] {
  return [
    formatTimestamp(entry.timestamp),
    kindLabel(entry.kind),
    entry.frequencyHz == null ? '' : formatFrequency(entry.frequencyHz),
    formatDuration(entry.duration),
    reasonLabel(reasonOf(entry)),
    shortHolder(entry.holderId ?? ''),
    entry.txPathId ?? '',
    entry.detail ?? '',
  ];
}

/** The CSV cells of an entry (raw values), in CSV_COLUMNS order. */
export function csvRow(entry: AuditEntry): string[] {
  const seconds = durationSeconds(entry.duration);
  return [
    entry.timestamp,
    entry.kind,
    entry.frequencyHz == null ? '' : String(entry.frequencyHz),
    seconds === null ? '' : String(seconds),
    reasonOf(entry),
    entry.holderId ?? '',
    entry.txPathId ?? '',
    entry.detail ?? '',
  ];
}

/** The entries matching the kind (exact, '' for all) and the text (case-insensitive, any shown cell). */
export function filterEntries(entries: readonly AuditEntry[], filter: AuditFilter): AuditEntry[] {
  const text = filter.text.trim().toLowerCase();
  return entries.filter((entry) =>
    (filter.kind === '' || entry.kind === filter.kind)
    && (text === '' || tableRow(entry).some((cell) => cell.toLowerCase().includes(text))));
}

/** The event kinds present, sorted, without duplicates. */
export function kindsOf(entries: readonly AuditEntry[]): string[] {
  return Array.from(new Set(entries.map((entry) => entry.kind))).sort();
}

function csvCell(value: string): string {
  // A cell a spreadsheet would run as a formula is prefixed with an apostrophe.
  const guarded = /^[=+\-@\t\r]/.test(value) ? `'${value}` : value;
  return /[",\r\n]|^ | $/.test(guarded) ? `"${guarded.replace(/"/g, '""')}"` : guarded;
}

/** RFC 4180 CSV: CRLF line ends (also after the last row), quoting where needed, formula cells guarded. */
export function toCsv(header: readonly string[], rows: readonly (readonly string[])[]): string {
  return [header, ...rows].map((row) => row.map(csvCell).join(',') + '\r\n').join('');
}

/** The status line under the table. */
export function logSummary(shown: number, log: AuditLog): string {
  let text = `Showing ${shown} of ${log.entries.length} loaded entries, newest first.`;
  if (log.truncated) {
    text += ` Only the newest ${log.entries.length + log.skipped} of ${log.total} lines are loaded.`;
  }
  if (log.skipped > 0) {
    text += ` ${log.skipped} unreadable ${log.skipped === 1 ? 'line' : 'lines'} skipped.`;
  }
  if (log.error != null && log.error !== '') {
    text += ` ${log.error}`;
  }
  return text;
}
