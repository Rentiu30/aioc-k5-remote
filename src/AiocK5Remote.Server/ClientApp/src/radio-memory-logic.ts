// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import { toCsv } from './audit-log-logic.js';
import { smeter } from './smeter.js';

/**
 * The Radio settings and Memory tabs: the API shapes of /api/memory/* and /api/scan-log, the status line, whether a
 * write is possible, the confirmation texts of a preview, the error messages, the channel grid (rows, selection,
 * bulk edit, copy/paste, delete, pending changes, validation mirroring the server) and the scan activity log rows
 * and CSV. Pure module: no DOM access, so it runs in the Jint tests as well as in the browser.
 */

// ---- API shapes (camelCase, enums as strings) -------------------------------------------------------------------

/** A TX band of the allow-list, inclusive, in Hz. */
export interface MemoryBand {
  lowHz: number;
  highHz: number;
}

/** The progress of the running memory operation. */
export interface MemoryProgress {
  kind: 'backup' | 'write' | 'restore' | string;
  phase: 'reading' | 'checking' | 'writing' | string;
  done: number;
  total: number;
}

/** A stored backup of the current radio. */
export interface MemoryBackup {
  id: string;
  createdUtc: string;
  firmware: string | null;
  sha256: string;
  size: number;
  downloaded: boolean;
  fileName: string;
}

/** The image the server holds (the last full read, patched by verified writes). */
export interface MemoryImage {
  fingerprint: string;
  fingerprintShort: string;
  readUtc: string;
  firmware: string | null;
  calibrationBlank: boolean;
  uncertain: boolean;
}

/** A written region. */
export interface MemoryRun {
  offset: number;
  length: number;
}

/** A refused change or a policy violation. */
export interface MemoryProblem {
  field: string;
  message: string;
  channel?: number;
}

/** The outcome of a write or restore. */
export interface MemoryWriteResult {
  kind: string;
  verified: boolean;
  regions: string;
  runs: MemoryRun[];
  bytes: number;
  timeUtc: string;
  failedOffset: number | null;
  expected: string | null;
  actual: string | null;
  error: string | null;
  restoreBackupId: string | null;
  kept: MemoryProblem[];
}

/** The power-cycle reminder after a write. */
export interface MemoryPowerCycle {
  sinceUtc: string;
  what: string;
  message: string;
}

/** GET /api/memory/status. */
export interface MemoryStatus {
  available: boolean;
  connection: string;
  firmware: string | null;
  firmwareSupported: boolean;
  hasCustomAesKey: boolean;
  isInLockScreen: boolean;
  busy: boolean;
  progress: MemoryProgress | null;
  blocksPtt: boolean;
  holdOffUntil: string | null;
  image: MemoryImage | null;
  backups: MemoryBackup[];
  lastWrite: MemoryWriteResult | null;
  pendingPowerCycle: MemoryPowerCycle | null;
  txBands: MemoryBand[];
  sameRadio: string;
  restoreBackupId: string | null;
}

/** POST /api/memory/backup. */
export interface MemoryBackupResponse {
  backup: MemoryBackup;
  status: MemoryStatus;
}

/** One choice of a select setting. */
export interface SettingOption {
  value: string;
  label: string;
  disabled: boolean;
  disabledReason: string | null;
}

/** A setting with its current value (QuanshengSettingField). */
export interface SettingField {
  id: string;
  group: string;
  menu: string | null;
  label: string;
  /** Select, Number, Text or Toggle. */
  kind: string;
  value: string;
  options: SettingOption[];
  min: number | null;
  max: number | null;
  minLength: number | null;
  maxLength: number | null;
  allowedChars: string | null;
  unit: string | null;
  default: string;
  readOnly: boolean;
  readOnlyReason: string | null;
  help: string | null;
  invalid: boolean;
  invalidMessage: string | null;
}

/** A group of settings in radio menu order. */
export interface SettingGroup {
  id: string;
  label: string;
  fields: SettingField[];
}

/** GET /api/memory/settings. */
export interface MemorySettings {
  groups: SettingGroup[];
  readUtc: string;
}

/** A memory channel (number 1..200, frequencies in Hz). */
export interface MemoryChannel {
  number: number;
  empty: boolean;
  name: string;
  rxHz: number;
  duplex: '' | '+' | '-' | string;
  offsetHz: number;
  /** Output only. */
  txHz?: number;
  rxTone: string;
  txTone: string;
  modulation: string;
  bandwidth: string;
  power: string;
  stepIndex: number;
  scrambler: number;
  compander: string;
  pttId: string;
  busyLock: boolean;
  reverse: boolean;
  dtmfDecode: boolean;
  scanList1: boolean;
  scanList2: boolean;
  /** Output only: warnings about the stored channel. */
  warnings?: string[] | null;
}

/** A choice of a channel field. */
export interface MemoryOption {
  value: string;
  label: string;
}

/** The option tables of the channel fields. */
export interface ChannelOptions {
  modulations: MemoryOption[];
  bandwidths: MemoryOption[];
  powers: MemoryOption[];
  companders: MemoryOption[];
  pttIds: MemoryOption[];
  duplex: MemoryOption[];
  steps: MemoryOption[];
  scramblers: MemoryOption[];
  ctcss: MemoryOption[];
  dcs: MemoryOption[];
}

/** GET /api/memory/channels. */
export interface MemoryChannels {
  channels: MemoryChannel[];
  options: ChannelOptions;
  txBands: MemoryBand[];
  readUtc: string;
}

/** A changed setting in a preview. */
export interface SettingChange {
  id: string;
  label: string;
  menu: string | null;
  from: string;
  to: string;
}

/** A changed channel field in a preview. */
export interface FieldChange {
  field: string;
  from: string;
  to: string;
}

/** A changed channel in a preview. */
export interface ChannelChange {
  number: number;
  name: string;
  action: 'add' | 'edit' | 'delete' | string;
  fields: FieldChange[];
}

/** The response of the preview endpoints. */
export interface MemoryPreview {
  kind: 'settings' | 'channels' | 'restore' | string;
  settings: SettingChange[];
  channels: ChannelChange[];
  runs: MemoryRun[];
  bytes: number;
  regions: string;
  problems: MemoryProblem[];
  violations: MemoryProblem[];
  kept: MemoryProblem[];
  backupId: string | null;
}

/** A successful write or restore. */
export interface MemoryWriteResponse {
  write: MemoryWriteResult;
  status: MemoryStatus;
}

/** POST /api/memory/channels/import. */
export interface MemoryImport {
  channels: MemoryChannel[];
  problems: { row: number; message: string }[];
}

/** An error of the memory API. */
export interface MemoryError {
  code: string;
  message: string;
  problems?: MemoryProblem[];
  write?: MemoryWriteResult;
}

/** One scan activity entry. */
export interface ScanLogEntry {
  startUtc: string;
  endUtc: string | null;
  durationSeconds: number;
  frequencyHz: number | null;
  label: string | null;
  channel: number | null;
  channelName: string | null;
  scanning: boolean;
  peakLevel: number;
  peakOverS9: number;
}

/** GET /api/scan-log. */
export interface ScanLog {
  entries: ScanLogEntry[];
  capacity: number;
}

// ---- Status --------------------------------------------------------------------------------------------------

/** The number of memory channels. */
export const CHANNEL_COUNT = 200;

/** The instruction after every write (the firmware loads settings and channels only at power-on). */
export const POWER_CYCLE_TEXT =
  'Switch the radio off and on to load the new values. Until then do not change settings on the radio itself or with the keypad and function buttons on the Operate tab: the radio would write its old values back.';

export type StatusTone = 'ok' | 'info' | 'warn' | 'danger' | 'busy' | 'dim';

export interface StatusSummary {
  tone: StatusTone;
  text: string;
}

const PHASE_TEXTS: Readonly<Record<string, string>> = {
  reading: 'reading',
  checking: 'checking',
  writing: 'writing',
};

const KIND_TEXTS: Readonly<Record<string, string>> = {
  backup: 'Backing up the radio memory',
  write: 'Writing the radio memory',
  restore: 'Restoring the radio memory',
};

/** The progress of an operation in percent (0..100). */
export function progressPercent(progress: MemoryProgress | null): number {
  if (progress === null || progress.total <= 0) {
    return 0;
  }
  return Math.max(0, Math.min(100, Math.round((progress.done / progress.total) * 100)));
}

/** The newest downloaded backup of the current radio, or null. */
export function downloadedBackup(status: MemoryStatus | null): MemoryBackup | null {
  return status?.backups.find((backup) => backup.downloaded) ?? null;
}

/** The newest backup of the current radio, or null. */
export function latestBackup(status: MemoryStatus | null): MemoryBackup | null {
  return status?.backups[0] ?? null;
}

/** The reason every memory operation is impossible right now (not connected, locked, ...), or null. */
function blockedText(status: MemoryStatus | null): StatusSummary | null {
  if (status === null) {
    return { tone: 'dim', text: 'The radio memory status is not known yet.' };
  }
  if (!status.available) {
    return { tone: 'dim', text: 'This radio has no memory access in aioc-k5-remote.' };
  }
  if (status.connection !== 'connected') {
    return { tone: 'dim', text: 'The radio is not connected.' };
  }
  if (status.hasCustomAesKey) {
    return {
      tone: 'danger',
      text: 'The radio is locked by a custom AES key: it answers memory reads with zeros and skips writes, so aioc-k5-remote does not read or write it.',
    };
  }
  if (status.isInLockScreen) {
    return { tone: 'danger', text: 'The radio shows its lock screen: unlock it on the radio before reading or writing its memory.' };
  }
  if (status.firmware === null) {
    return { tone: 'info', text: 'Waiting for the radio to report its firmware version.' };
  }
  if (!status.firmwareSupported) {
    return { tone: 'danger', text: `Firmware ${status.firmware} is not supported: aioc-k5-remote reads and writes the memory of QuanshengDock 0.32.21q only.` };
  }
  return null;
}

/** The status line of the radio memory bar. */
export function statusSummary(status: MemoryStatus | null): StatusSummary {
  if (status !== null && status.busy) {
    const kind = KIND_TEXTS[status.progress?.kind ?? ''] ?? 'Working on the radio memory';
    const phase = status.progress === null ? '' : `: ${PHASE_TEXTS[status.progress.phase] ?? status.progress.phase}`;
    return { tone: 'busy', text: `${kind}${phase}, ${progressPercent(status.progress)}%. PTT, the keypad and the function buttons are blocked meanwhile.` };
  }
  const blocked = blockedText(status);
  if (blocked !== null) {
    return blocked;
  }
  const s = status!;
  if (s.pendingPowerCycle !== null) {
    return { tone: 'warn', text: s.pendingPowerCycle.message || POWER_CYCLE_TEXT };
  }
  if (s.image === null) {
    return { tone: 'info', text: 'No backup yet: read the radio and back it up before changing anything.' };
  }
  if (s.image.calibrationBlank) {
    return { tone: 'danger', text: 'The radio calibration is blank, so this radio cannot be identified; writes are refused.' };
  }
  if (s.image.uncertain) {
    return { tone: 'danger', text: 'The last write failed its read-back: the radio content is not known exactly. Restore from the backup or read the radio again.' };
  }
  const backup = downloadedBackup(s);
  if (backup === null) {
    return { tone: 'warn', text: 'Backup not downloaded: download the backup file before writing to the radio.' };
  }
  return { tone: 'ok', text: `Ready. Radio ${s.image.fingerprintShort}, read ${formatLocalTime(s.image.readUtc)}; backup ${backup.id} downloaded.` };
}

export type WriteKind = 'settings' | 'channels' | 'restore';

export interface WriteAbility {
  ok: boolean;
  reason: string;
}

/** Whether a write of this kind can be started now, else why not (the server checks everything again). */
export function canWrite(status: MemoryStatus | null, kind: WriteKind = 'settings'): WriteAbility {
  const blocked = blockedText(status);
  if (blocked !== null) {
    return { ok: false, reason: blocked.text };
  }
  const s = status!;
  if (s.busy) {
    return { ok: false, reason: 'Another radio memory operation is running.' };
  }
  if (s.image === null) {
    return { ok: false, reason: 'Read the radio and back it up first.' };
  }
  if (s.image.calibrationBlank) {
    return { ok: false, reason: 'The radio calibration is blank, so this radio cannot be identified.' };
  }
  if (s.image.uncertain && kind !== 'restore') {
    return { ok: false, reason: 'The last write failed: restore from the backup or read the radio again first.' };
  }
  if (downloadedBackup(s) === null) {
    return { ok: false, reason: 'Download the backup file first.' };
  }
  return { ok: true, reason: '' };
}

// ---- Errors --------------------------------------------------------------------------------------------------

/** A readable message for every error code of the memory API. */
export const ERROR_MESSAGES: Readonly<Record<string, string>> = {
  'invalid-request': 'The request was not understood by the server.',
  'confirm-required': 'The write needs an explicit confirmation.',
  'invalid-change': 'Some changes are invalid or read-only.',
  'no-changes': 'Nothing to write: the changes equal the radio\'s values.',
  'invalid-image': 'The image must be a backup of exactly 8192 bytes.',
  'unknown-backup': 'That backup does not exist (any more).',
  'read-first': 'Read the radio (back up) first.',
  'backup-required': 'Read and back up this radio, and download the backup file, before writing.',
  'other-radio': 'This is a different radio than the one that was read: read and back it up again.',
  'calibration-blank': 'The radio calibration is blank, so this radio cannot be identified; writes are refused.',
  'radio-changed': 'The radio memory changed since it was read (for example from the radio menu): read the radio again.',
  'image-uncertain': 'The last write failed, so the radio content is not known exactly: restore from the backup or read the radio again.',
  'policy-refused': 'The write policy refuses some changes.',
  transmitting: 'A page is transmitting; the radio memory cannot be used now.',
  busy: 'Another radio memory operation is running.',
  'keypad-active': 'A keypad key is held or a function button runs on the Operate tab; try again when it has ended.',
  'not-connected': 'The radio is not connected.',
  'locked-aes': 'The radio is locked (custom AES key or lock screen).',
  'no-version-reply': 'The radio did not report its firmware version.',
  'unsupported-firmware': 'The radio firmware is not supported (QuanshengDock 0.32.21q only).',
  'write-failed': 'The write failed its read-back check. Restore from the backup.',
  'link-lost': 'The link to the radio was lost during the operation.',
  'no-reply': 'The radio did not answer.',
  'forbidden-region': 'The write would touch a protected memory region and was refused.',
  'too-large': 'The request is too large.',
};

/** The message of a failed request: the code's text, or the server's message, or the HTTP status. */
export function errorMessage(error: Partial<MemoryError> | null | undefined, httpStatus: number): string {
  if (httpStatus === 401) {
    return 'The session ended: log in again.';
  }
  if (httpStatus === 403) {
    return 'The server refused the request (origin check).';
  }
  if (httpStatus === 415) {
    return 'The server refused the request (content type).';
  }
  const code = error?.code ?? '';
  const text = ERROR_MESSAGES[code];
  if (text !== undefined) {
    const detail = error?.message !== undefined && error.message !== '' && error.message !== text ? ` ${error.message}` : '';
    return code === 'invalid-change' || code === 'policy-refused' || code === 'write-failed' ? `${text}${detail}` : text;
  }
  if (error?.message !== undefined && error.message !== '') {
    return error.message;
  }
  return `The request failed (HTTP ${httpStatus}).`;
}

/** The problem texts of an error or preview, one per line ("CH-003: ..." for channel problems). */
export function problemLines(problems: readonly MemoryProblem[] | null | undefined): string[] {
  return (problems ?? []).map((problem) =>
    problem.channel != null && !problem.message.startsWith('CH-') ? `${channelLabel(problem.channel)}: ${problem.message}` : problem.message);
}

// ---- Preview -------------------------------------------------------------------------------------------------

/** "CH-007" for channel 7. */
export function channelLabel(number: number): string {
  return `CH-${String(number).padStart(3, '0')}`;
}

/** The number of changes a preview writes (settings + channels; for a restore without them, the runs). */
export function changeCount(preview: MemoryPreview): number {
  const changes = preview.settings.length + preview.channels.length;
  return changes > 0 || preview.kind !== 'restore' ? changes : preview.runs.length;
}

/** The label of the confirm button. */
export function confirmLabel(count: number): string {
  return `Write ${count} ${count === 1 ? 'change' : 'changes'} to the radio`;
}

const ACTION_TEXTS: Readonly<Record<string, string>> = { add: 'added', edit: 'changed', delete: 'deleted' };

/** One line per change of a preview, exactly what will be written. */
export function previewLines(preview: MemoryPreview): string[] {
  const lines: string[] = [];
  for (const change of preview.settings) {
    const menu = change.menu === null || change.menu === '' ? '' : ` (${change.menu})`;
    lines.push(`${change.label}${menu}: ${change.from} → ${change.to}`);
  }
  for (const change of preview.channels) {
    const name = change.name === '' ? '' : ` "${change.name}"`;
    const action = ACTION_TEXTS[change.action] ?? change.action;
    const fields = change.action === 'delete' || change.fields.length === 0
      ? ''
      : `: ${change.fields.map((f) => `${f.field} ${f.from === '' ? '(none)' : f.from} → ${f.to === '' ? '(none)' : f.to}`).join('; ')}`;
    lines.push(`${channelLabel(change.number)}${name} ${action}${fields}`);
  }
  if (preview.kind === 'restore') {
    lines.push(`Restore ${preview.bytes} bytes in ${preview.runs.length} ${preview.runs.length === 1 ? 'run' : 'runs'}${preview.regions === '' ? '' : ` (${preview.regions})`}.`);
    for (const kept of preview.kept) {
      lines.push(`Kept at the radio's value (protected): ${kept.message}`);
    }
  }
  return lines;
}

export interface PreviewSummary {
  /** The dialog title. */
  title: string;
  /** The change lines. */
  lines: string[];
  /** The refused changes and policy violations; when any, the write would be refused. */
  refused: string[];
  /** The number of changes (for the confirm button). */
  count: number;
  /** The backup text, or why there is none. */
  backup: string;
  /** Whether the confirm button may be pressed. */
  canConfirm: boolean;
}

const PREVIEW_TITLES: Readonly<Record<string, string>> = {
  settings: 'Write radio settings',
  channels: 'Write memory channels',
  restore: 'Restore the radio memory from a backup',
};

/** Everything the confirmation dialog shows for a preview. */
export function previewSummary(preview: MemoryPreview): PreviewSummary {
  const refused = [...problemLines(preview.problems), ...problemLines(preview.violations)];
  const count = changeCount(preview);
  const backup = preview.backupId === null
    ? 'No downloaded backup of this radio protects this write, so the server will refuse it: back up and download first.'
    : `Protected by the downloaded backup ${preview.backupId}.`;
  return {
    title: PREVIEW_TITLES[preview.kind] ?? 'Write the radio memory',
    lines: previewLines(preview),
    refused,
    count,
    backup,
    canConfirm: count > 0 && refused.length === 0 && preview.backupId !== null,
  };
}

/** The result line after a write. */
export function writeResultText(write: MemoryWriteResult): string {
  if (write.verified) {
    return `Written and verified: ${write.regions}.`;
  }
  const at = write.failedOffset === null ? '' : ` at 0x${write.failedOffset.toString(16).toUpperCase().padStart(4, '0')}`;
  return `The write failed${at}: ${write.error ?? 'read-back mismatch'}.`;
}

// ---- Channel grid --------------------------------------------------------------------------------------------

/** The editable fields of a channel, in form order. */
export const CHANNEL_FIELDS: readonly (keyof MemoryChannel)[] = [
  'name', 'rxHz', 'duplex', 'offsetHz', 'rxTone', 'txTone', 'modulation', 'bandwidth', 'power', 'stepIndex', 'scrambler',
  'compander', 'pttId', 'busyLock', 'reverse', 'dtmfDecode', 'scanList1', 'scanList2',
];

/** The fields the bulk edit can set on many channels at once (name and RX frequency stay per channel). */
export const BULK_FIELDS: readonly (keyof MemoryChannel)[] = [
  'duplex', 'offsetHz', 'rxTone', 'txTone', 'modulation', 'bandwidth', 'power', 'stepIndex', 'scrambler', 'compander',
  'pttId', 'busyLock', 'reverse', 'dtmfDecode', 'scanList1', 'scanList2',
];

/** Frequency in Hz as MHz with five decimals ("145.50000"), or "" for null. */
export function formatMHz(hz: number | null | undefined): string {
  return hz == null ? '' : (hz / 1_000_000).toFixed(5);
}

/**
 * MHz text ("145.5", "145,525") as Hz rounded to 10 Hz (the radio's resolution), or null when it is not a number.
 */
export function parseMHz(text: string): number | null {
  const trimmed = text.trim().replace(',', '.');
  if (!/^\d+(\.\d+)?$/.test(trimmed)) {
    return null;
  }
  return Math.round(Number(trimmed) * 100_000) * 10;
}

/** The TX frequency a channel uses (RX with the offset applied; reverse swaps both, which keeps the pair). */
export function txHzOf(channel: MemoryChannel): number {
  if (channel.duplex === '+') {
    return channel.rxHz + channel.offsetHz;
  }
  if (channel.duplex === '-') {
    return channel.rxHz - channel.offsetHz;
  }
  return channel.rxHz;
}

/** Whether a frequency lies inside one of the TX bands. */
export function inTxBand(hz: number, bands: readonly MemoryBand[]): boolean {
  return bands.some((band) => hz >= band.lowHz && hz <= band.highHz);
}

/** Whether the radio can tune a frequency (18-630 MHz and 840-1300 MHz, like RX_freq_check). */
export function isTunable(hz: number): boolean {
  return hz >= 18_000_000 && hz <= 1_300_000_000 && !(hz >= 630_000_000 && hz < 840_000_000);
}

/** A tone for the grid: "" is "Off". */
export function toneText(tone: string): string {
  return tone === '' ? 'Off' : tone;
}

/** A table row of the channel grid. */
export interface ChannelRow {
  number: number;
  label: string;
  empty: boolean;
  name: string;
  rx: string;
  tx: string;
  duplex: string;
  rxTone: string;
  txTone: string;
  mode: string;
  power: string;
  scanList1: boolean;
  scanList2: boolean;
  warnings: string[];
}

/** The display row of a channel. */
export function channelRow(channel: MemoryChannel, bands: readonly MemoryBand[]): ChannelRow {
  if (channel.empty) {
    return {
      number: channel.number, label: channelLabel(channel.number), empty: true, name: '', rx: '', tx: '', duplex: '',
      rxTone: '', txTone: '', mode: '', power: '', scanList1: false, scanList2: false, warnings: [],
    };
  }
  const warnings = [...(channel.warnings ?? [])];
  const straddle = straddleText(channel, bands);
  if (straddle !== null && warnings.length === 0) {
    warnings.push(straddle);
  }
  return {
    number: channel.number,
    label: channelLabel(channel.number),
    empty: false,
    name: channel.name,
    rx: formatMHz(channel.rxHz),
    tx: formatMHz(channel.txHz ?? txHzOf(channel)),
    duplex: channel.duplex === '' ? '' : `${channel.duplex}${formatMHz(channel.offsetHz)}`,
    rxTone: toneText(channel.rxTone),
    txTone: toneText(channel.txTone),
    mode: `${channel.modulation.toUpperCase()} ${channel.bandwidth === 'Narrow' ? 'N' : 'W'}`,
    power: channel.power,
    scanList1: channel.scanList1,
    scanList2: channel.scanList2,
    warnings,
  };
}

function straddleText(channel: MemoryChannel, bands: readonly MemoryBand[]): string | null {
  const tx = txHzOf(channel);
  return inTxBand(channel.rxHz, bands) !== inTxBand(tx, bands)
    ? `RX ${formatMHz(channel.rxHz)} MHz and TX ${formatMHz(tx)} MHz must both be inside or both outside the TX bands`
    : null;
}

/** The result of validating a channel. */
export interface ChannelValidation {
  /** Problems the server refuses (the write would fail). */
  errors: string[];
  /** Hints that do not block the write. */
  warnings: string[];
}

/** Validate a changed channel like the server does (codec rules and the TX band rule of the write policy). */
export function validateChannel(channel: MemoryChannel, bands: readonly MemoryBand[]): ChannelValidation {
  const errors: string[] = [];
  const warnings: string[] = [];
  if (!Number.isInteger(channel.number) || channel.number < 1 || channel.number > CHANNEL_COUNT) {
    errors.push(`channel number must be 1..${CHANNEL_COUNT}`);
  }
  if (channel.empty) {
    return { errors, warnings };
  }
  if (channel.name.length > 10) {
    errors.push('name is longer than 10 characters');
  }
  if (!/^[\x20-\x7E]*$/.test(channel.name)) {
    errors.push('name may only contain printable ASCII characters');
  }
  if (!Number.isInteger(channel.rxHz) || channel.rxHz % 10 !== 0) {
    errors.push('RX frequency must be a multiple of 10 Hz');
  } else if (!isTunable(channel.rxHz)) {
    errors.push(`RX frequency ${formatMHz(channel.rxHz)} MHz is outside the radio's range (18-630 MHz, 840-1300 MHz)`);
  }
  if (channel.duplex !== '' && channel.duplex !== '+' && channel.duplex !== '-') {
    errors.push('unknown offset direction');
  }
  if (!Number.isInteger(channel.offsetHz) || channel.offsetHz < 0 || channel.offsetHz % 10 !== 0) {
    errors.push('offset must be a positive multiple of 10 Hz');
  } else if (channel.offsetHz >= 1_000_000_000) {
    errors.push('offset must be below 1000 MHz');
  }
  const tx = txHzOf(channel);
  if (channel.duplex !== '' && !isTunable(tx)) {
    errors.push(`TX frequency ${formatMHz(tx)} MHz is outside the radio's range (18-630 MHz, 840-1300 MHz)`);
  }
  const straddle = straddleText(channel, bands);
  if (straddle !== null) {
    // The write policy refuses it: a repeater offset must not move TX out of (or into) the allowed bands.
    errors.push(straddle);
  }
  if (!inTxBand(channel.rxHz, bands)) {
    warnings.push('outside the TX bands: aioc-k5-remote never transmits on this channel');
  }
  return { errors, warnings };
}

/** Why a channel's PTT ID can only be turned off or kept (the server's write policy refuses anything else). */
export const PTT_ID_REASON =
  'A PTT ID makes the radio send DTMF codes or a tone on its own after aioc-k5-remote unkeys (Down, Apollo) or delays the unkey (Up), outside aioc-k5-remote\'s TX guard, so it can only be turned off or kept.';

/** The PTT ID values a channel may get: Off and the radio's current value (Off for a slot that is empty on the radio). */
export function allowedPttIds(original: MemoryChannel | undefined): string[] {
  const current = original === undefined || original.empty ? 'Off' : original.pttId;
  return current === 'Off' ? ['Off'] : ['Off', current];
}

/** The PTT ID problem of a changed channel compared with the radio's channel, or null. */
export function pttIdProblem(original: MemoryChannel | undefined, edited: MemoryChannel): string | null {
  if (edited.empty || allowedPttIds(original).includes(edited.pttId)) {
    return null;
  }
  return `${channelLabel(edited.number)}: PTT ID ${edited.pttId} cannot be set, only Off or the radio's current value`;
}

/** An empty slot. */
export function emptyChannel(number: number): MemoryChannel {
  return {
    number, empty: true, name: '', rxHz: 0, duplex: '', offsetHz: 0, rxTone: '', txTone: '', modulation: 'Fm',
    bandwidth: 'Wide', power: 'Low', stepIndex: 0, scrambler: 0, compander: 'Off', pttId: 'Off', busyLock: false,
    reverse: false, dtmfDecode: false, scanList1: false, scanList2: false,
  };
}

/** A copy of a channel without the output-only fields, as the server takes it. */
export function channelChange(channel: MemoryChannel): MemoryChannel {
  const copy: MemoryChannel = { ...channel };
  delete copy.txHz;
  delete copy.warnings;
  return copy;
}

/** Whether two channels store the same thing (two empty slots are equal whatever their other fields). */
export function channelsEqual(a: MemoryChannel, b: MemoryChannel): boolean {
  if (a.empty || b.empty) {
    return a.empty === b.empty;
  }
  return CHANNEL_FIELDS.every((field) => a[field] === b[field]);
}

/** The fields that differ between the radio's channel and the edited one. */
export function dirtyFields(original: MemoryChannel, edited: MemoryChannel): string[] {
  if (original.empty !== edited.empty) {
    return ['empty'];
  }
  if (edited.empty) {
    return [];
  }
  return CHANNEL_FIELDS.filter((field) => original[field] !== edited[field]).map(String);
}

// ---- Selection -----------------------------------------------------------------------------------------------

/** The selected channel numbers (ascending) and the anchor of a shift range. */
export interface Selection {
  numbers: number[];
  anchor: number | null;
}

/** No channel selected. */
export function emptySelection(): Selection {
  return { numbers: [], anchor: null };
}

/**
 * A click on a row: plain selects only it, ctrl (or the row checkbox) toggles it, shift selects the range from the
 * anchor in the shown order (ctrl+shift adds the range).
 * @param shown The channel numbers in grid order (hidden empty channels are not part of a range).
 */
export function selectClick(
  selection: Selection, number: number, modifiers: { ctrl: boolean; shift: boolean }, shown: readonly number[],
): Selection {
  if (modifiers.shift && selection.anchor !== null) {
    const from = shown.indexOf(selection.anchor);
    const to = shown.indexOf(number);
    if (from >= 0 && to >= 0) {
      const range = shown.slice(Math.min(from, to), Math.max(from, to) + 1);
      const base = modifiers.ctrl ? selection.numbers : [];
      return { numbers: sortedUnique([...base, ...range]), anchor: selection.anchor };
    }
  }
  if (modifiers.ctrl) {
    const has = selection.numbers.includes(number);
    return {
      numbers: has ? selection.numbers.filter((n) => n !== number) : sortedUnique([...selection.numbers, number]),
      anchor: number,
    };
  }
  return { numbers: [number], anchor: number };
}

/** Select every shown channel. */
export function selectAll(shown: readonly number[]): Selection {
  return { numbers: sortedUnique(shown), anchor: shown[0] ?? null };
}

function sortedUnique(numbers: readonly number[]): number[] {
  return Array.from(new Set(numbers)).sort((a, b) => a - b);
}

/** The channels of the given numbers, in number order. */
function selected(channels: readonly MemoryChannel[], numbers: readonly number[]): MemoryChannel[] {
  const wanted = new Set(numbers);
  return channels.filter((channel) => wanted.has(channel.number)).sort((a, b) => a.number - b.number);
}

// ---- Edits (each returns the changed channels; stage them with stageChanges) ------------------------------------

/** One field of a bulk edit: applied only when its box is checked. */
export interface BulkField {
  apply: boolean;
  value: unknown;
}

export type BulkPatch = Partial<Record<keyof MemoryChannel, BulkField>>;

/** Set the checked bulk fields on every selected non-empty channel; unchecked fields stay as they are. */
export function applyBulkEdit(channels: readonly MemoryChannel[], numbers: readonly number[], patch: BulkPatch): MemoryChannel[] {
  const fields = BULK_FIELDS.filter((field) => patch[field]?.apply === true);
  return selected(channels, numbers)
    .filter((channel) => !channel.empty)
    .map((channel) => {
      const edited: MemoryChannel = channelChange(channel);
      for (const field of fields) {
        (edited as unknown as Record<string, unknown>)[field] = patch[field]!.value;
      }
      return edited;
    });
}

/** Copy the selected non-empty channels (in number order) to the page clipboard. */
export function copyChannels(channels: readonly MemoryChannel[], numbers: readonly number[]): MemoryChannel[] {
  return selected(channels, numbers).filter((channel) => !channel.empty).map(channelChange);
}

/** The result of a paste. */
export interface PasteResult {
  channels: MemoryChannel[];
  /** Clipboard channels that did not fit below channel 200. */
  dropped: number;
}

/** Paste the clipboard into consecutive slots from startNumber on, stopping at channel 200 (like QuanshengDock). */
export function pasteChannels(clipboard: readonly MemoryChannel[], startNumber: number): PasteResult {
  const room = Math.max(0, CHANNEL_COUNT - startNumber + 1);
  const pasted = clipboard.slice(0, room).map((channel, index) => ({ ...channelChange(channel), number: startNumber + index }));
  return { channels: pasted, dropped: clipboard.length - pasted.length };
}

/** Delete the selected non-empty channels (empty slots). */
export function deleteChannels(channels: readonly MemoryChannel[], numbers: readonly number[]): MemoryChannel[] {
  return selected(channels, numbers).filter((channel) => !channel.empty).map((channel) => emptyChannel(channel.number));
}

/** Toggle a scan list flag of one non-empty channel. */
export function toggleScanList(channel: MemoryChannel, list: 1 | 2): MemoryChannel[] {
  if (channel.empty) {
    return [];
  }
  const edited = channelChange(channel);
  if (list === 1) {
    edited.scanList1 = !edited.scanList1;
  } else {
    edited.scanList2 = !edited.scanList2;
  }
  return [edited];
}

// ---- Pending changes -----------------------------------------------------------------------------------------

/** The changes not yet written, by channel number. */
export type PendingChanges = Record<string, MemoryChannel>;

/**
 * Stage changed channels: each replaces its slot's pending change; a change equal to the radio's channel drops the
 * pending entry (it is no longer dirty).
 */
export function stageChanges(pending: PendingChanges, original: readonly MemoryChannel[], changes: readonly MemoryChannel[]): PendingChanges {
  const next: PendingChanges = { ...pending };
  for (const change of changes) {
    const base = original.find((channel) => channel.number === change.number) ?? emptyChannel(change.number);
    if (channelsEqual(base, change)) {
      delete next[String(change.number)];
    } else {
      next[String(change.number)] = channelChange(change);
    }
  }
  return next;
}

/** Drop the pending changes of the given numbers (all when omitted). */
export function revertChanges(pending: PendingChanges, numbers?: readonly number[]): PendingChanges {
  if (numbers === undefined) {
    return {};
  }
  const next: PendingChanges = { ...pending };
  for (const number of numbers) {
    delete next[String(number)];
  }
  return next;
}

/** The pending changes in number order (the body of preview, write and export). */
export function pendingList(pending: PendingChanges): MemoryChannel[] {
  return Object.keys(pending).map((key) => pending[key]!).sort((a, b) => a.number - b.number);
}

/** The radio's channels with the pending changes applied. */
export function effectiveChannels(original: readonly MemoryChannel[], pending: PendingChanges): MemoryChannel[] {
  return original.map((channel) => pending[String(channel.number)] ?? channel);
}

/** Drop pending entries that now equal the radio's channels (after a reload). */
export function prunePending(pending: PendingChanges, original: readonly MemoryChannel[]): PendingChanges {
  return stageChanges({}, original, pendingList(pending));
}

/** The members of scan list 1 and 2 among non-empty channels. */
export function scanListCounts(channels: readonly MemoryChannel[]): { list1: number; list2: number } {
  let list1 = 0;
  let list2 = 0;
  for (const channel of channels) {
    if (!channel.empty) {
      list1 += channel.scanList1 ? 1 : 0;
      list2 += channel.scanList2 ? 1 : 0;
    }
  }
  return { list1, list2 };
}

// ---- Scan activity log ---------------------------------------------------------------------------------------

function two(value: number): string {
  return String(value).padStart(2, '0');
}

/** An ISO timestamp in the browser's local time, "YYYY-MM-DD HH:MM:SS" (the input when unparsable). */
export function formatLocalTime(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) {
    return iso;
  }
  return `${date.getFullYear()}-${two(date.getMonth() + 1)}-${two(date.getDate())} ${two(date.getHours())}:${two(date.getMinutes())}:${two(date.getSeconds())}`;
}

/** The S-level text of a peak: "S7", "S9+20" (over = 10 dB steps, like the S-meter). */
export function sLevelText(level: number, over: number): string {
  return smeter(level, over).label;
}

/** The table columns of the scan activity log. */
export const SCAN_COLUMNS: readonly string[] = ['Time', 'Duration', 'Frequency', 'Channel / label', 'Peak', 'Scan'];

/** The CSV columns of the scan activity log (raw values). */
export const SCAN_CSV_COLUMNS: readonly string[] = [
  'startUtc', 'endUtc', 'durationSeconds', 'frequencyHz', 'channel', 'channelName', 'label', 'peak', 'scanning',
];

/** The table cells of an entry in SCAN_COLUMNS order. */
export function scanRow(entry: ScanLogEntry): string[] {
  const duration = `${entry.durationSeconds.toFixed(1)} s${entry.endUtc === null ? ' (receiving)' : ''}`;
  let what = '';
  if (entry.channel !== null) {
    what = `${channelLabel(entry.channel)}${entry.channelName ? ` ${entry.channelName}` : ''}`;
  } else if (entry.label !== null && entry.label !== '') {
    what = entry.label;
  }
  return [
    formatLocalTime(entry.startUtc),
    duration,
    entry.frequencyHz === null ? '' : `${formatMHz(entry.frequencyHz)} MHz`,
    what,
    sLevelText(entry.peakLevel, entry.peakOverS9),
    entry.scanning ? 'yes' : '',
  ];
}

/** The CSV cells of an entry in SCAN_CSV_COLUMNS order. */
export function scanCsvRow(entry: ScanLogEntry): string[] {
  return [
    entry.startUtc,
    entry.endUtc ?? '',
    String(Math.round(entry.durationSeconds * 10) / 10),
    entry.frequencyHz === null ? '' : String(entry.frequencyHz),
    entry.channel === null ? '' : String(entry.channel),
    entry.channelName ?? '',
    entry.label ?? '',
    sLevelText(entry.peakLevel, entry.peakOverS9),
    entry.scanning ? 'true' : 'false',
  ];
}

/** The entries to show: all, or only those recorded while the radio was scanning. */
export function filterScanLog(entries: readonly ScanLogEntry[], onlyScanning: boolean): ScanLogEntry[] {
  return onlyScanning ? entries.filter((entry) => entry.scanning) : [...entries];
}

/** The scan activity log as CSV (RFC 4180, formula cells guarded). */
export function scanCsv(entries: readonly ScanLogEntry[]): string {
  return toCsv(SCAN_CSV_COLUMNS, entries.map(scanCsvRow));
}
