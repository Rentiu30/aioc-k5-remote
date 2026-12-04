// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import { armToggleKey } from './ptt-logic.js';
import {
  POWER_CYCLE_TEXT, canWrite, confirmLabel, errorMessage, formatLocalTime, latestBackup, previewSummary, problemLines,
  progressPercent, statusSummary, writeResultText,
  type MemoryBackupResponse, type MemoryError, type MemoryPreview, type MemoryStatus, type MemoryWriteResponse,
} from './radio-memory-logic.js';

/**
 * The radio memory bar shared by the Radio settings and Memory tabs (the page moves it into the shown tab): the
 * memory status line, "Read radio & back up", the backup download link, the progress bar, the power-cycle banner
 * with its acknowledgement and the restore actions (after a failed write, from a stored backup of this radio, or from
 * an uploaded backup file; each goes through the restore preview and the confirmation dialog). It polls GET /api/memory/status only while one of the two tabs is
 * shown (every 500 ms while an operation runs, else every 5 s). Also the confirmation dialog every write goes
 * through, and the small request helpers of both tabs.
 */

/** Poll interval while an operation runs. */
const BUSY_POLL_MS = 500;
/** Poll interval otherwise. */
const IDLE_POLL_MS = 5000;
/** The size of a radio backup (the whole 8 KiB EEPROM). */
const BACKUP_SIZE = 8192;

/** Base64 of a file's bytes, in chunks (String.fromCharCode has an argument limit). */
export function base64Of(buffer: ArrayBuffer): string {
  const bytes = new Uint8Array(buffer);
  let binary = '';
  for (let i = 0; i < bytes.length; i += 0x8000) {
    binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  }
  return btoa(binary);
}

export function byId<T extends HTMLElement>(id: string): T {
  const element = document.getElementById(id);
  if (element === null) {
    throw new Error(`Missing element #${id}`);
  }
  return element as T;
}

/** The outcome of a request to the memory API. */
export interface MemoryResult<T> {
  ok: boolean;
  status: number;
  body: T | null;
  error: MemoryError | null;
}

/** GET or POST (JSON) to the memory API; never throws (a network failure is status 0). */
export async function memoryRequest<T>(path: string, body?: unknown): Promise<MemoryResult<T>> {
  try {
    const response = await fetch(path, body === undefined
      ? { credentials: 'same-origin' }
      : { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
    if (response.status === 401) {
      location.href = '/login';
    }
    let json: unknown = null;
    try {
      json = await response.json();
    } catch {
      json = null;
    }
    return response.ok
      ? { ok: true, status: response.status, body: json as T, error: null }
      : { ok: false, status: response.status, body: null, error: json as MemoryError | null };
  } catch {
    return { ok: false, status: 0, body: null, error: { code: '', message: 'The server could not be reached.' } };
  }
}

/** Offer a blob as a file download. */
export function downloadBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.hidden = true;
  document.body.append(link);
  link.click();
  link.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 0);
}

/** Space is PTT on every tab, so Enter toggles a focused checkbox inside the container (the Arm TX key rule). */
export function enterTogglesCheckboxes(container: HTMLElement): void {
  container.addEventListener('keydown', (event) => {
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

/** Replace the items of a list with one li per text. */
export function fillList(list: HTMLElement, lines: readonly string[]): void {
  list.replaceChildren(...lines.map((line) => {
    const li = document.createElement('li');
    li.textContent = line;
    return li;
  }));
}

/**
 * The confirmation dialog of every memory write: it lists exactly what changes, which downloaded backup protects the
 * write and the power-cycle note. Cancel has the focus, Escape cancels; the confirm button reads "Write N changes to
 * the radio" and is disabled when the server would refuse the write.
 */
export class ConfirmDialog {
  private readonly dialog = byId<HTMLDialogElement>('memory-confirm');
  private readonly title = byId<HTMLHeadingElement>('memory-confirm-title');
  private readonly text = byId<HTMLParagraphElement>('memory-confirm-text');
  private readonly list = byId<HTMLUListElement>('memory-confirm-list');
  private readonly refused = byId<HTMLUListElement>('memory-confirm-refused');
  private readonly backup = byId<HTMLParagraphElement>('memory-confirm-backup');
  private readonly note = byId<HTMLParagraphElement>('memory-confirm-note');
  private readonly ok = byId<HTMLButtonElement>('memory-confirm-ok');
  private readonly cancel = byId<HTMLButtonElement>('memory-confirm-cancel');
  private resolve: ((ok: boolean) => void) | null = null;

  constructor() {
    this.ok.addEventListener('click', () => this.close(true));
    this.cancel.addEventListener('click', () => this.close(false));
    this.dialog.addEventListener('cancel', (event) => {
      event.preventDefault();
      this.close(false);
    });
  }

  /** Show a preview; resolves true only when the operator confirmed. */
  confirm(preview: MemoryPreview): Promise<boolean> {
    const summary = previewSummary(preview);
    this.title.textContent = summary.title;
    this.text.textContent = summary.refused.length > 0
      ? 'The server refuses these changes; nothing is written:'
      : summary.count === 0 ? 'Nothing would change.' : 'These changes will be written to the radio and verified by reading them back:';
    fillList(this.list, summary.lines);
    fillList(this.refused, summary.refused);
    this.refused.hidden = summary.refused.length === 0;
    this.backup.textContent = summary.backup;
    this.note.textContent = `After the write: ${POWER_CYCLE_TEXT}`;
    this.ok.textContent = confirmLabel(summary.count);
    this.ok.disabled = !summary.canConfirm;
    if (this.resolve !== null) {
      this.close(false);
    }
    this.dialog.showModal();
    this.cancel.focus();
    return new Promise((resolve) => {
      this.resolve = resolve;
    });
  }

  private close(ok: boolean): void {
    if (this.dialog.open) {
      this.dialog.close();
    }
    const resolve = this.resolve;
    this.resolve = null;
    resolve?.(ok);
  }
}

export type StatusListener = (status: MemoryStatus | null) => void;

/** The shared radio memory bar. */
export class RadioMemoryBar {
  readonly dialog = new ConfirmDialog();
  private readonly bar = byId<HTMLElement>('memory-bar');
  private readonly statusText = byId<HTMLParagraphElement>('memory-status');
  private readonly progress = byId<HTMLDivElement>('memory-progress');
  private readonly progressBar = byId<HTMLDivElement>('memory-progress-bar');
  private readonly backupButton = byId<HTMLButtonElement>('memory-backup');
  private readonly download = byId<HTMLAnchorElement>('memory-download');
  private readonly restoreButton = byId<HTMLButtonElement>('memory-restore');
  private readonly backupInfo = byId<HTMLParagraphElement>('memory-backup-info');
  private readonly result = byId<HTMLParagraphElement>('memory-result');
  private readonly sameRadio = byId<HTMLParagraphElement>('memory-same-radio');
  private readonly powerCycle = byId<HTMLDivElement>('memory-power-cycle');
  private readonly powerCycleText = byId<HTMLSpanElement>('memory-power-cycle-text');
  private readonly powerCycleAck = byId<HTMLButtonElement>('memory-power-cycle-ack');
  private readonly listeners: StatusListener[] = [];
  private current: MemoryStatus | null = null;
  private host: HTMLElement | null = null;
  private timer: number | null = null;
  private requesting = false;
  private readonly restoreSelect = byId<HTMLSelectElement>('memory-restore-backup');
  private readonly restoreStored = byId<HTMLButtonElement>('memory-restore-stored');
  private readonly deleteStored = byId<HTMLButtonElement>('memory-delete-stored');
  private readonly restoreFileInput = byId<HTMLInputElement>('memory-restore-file');
  private restoreId: string | null = null;
  private backupChoiceKey: string | null = null;

  constructor(private readonly connectionId: () => string | null) {
    this.backupButton.addEventListener('click', () => void this.backup());
    this.restoreStored.addEventListener('click', () => {
      if (this.restoreSelect.value !== '') {
        void this.restore(this.restoreSelect.value);
      }
    });
    this.restoreFileInput.addEventListener('change', () => void this.restoreFile());
    this.restoreSelect.addEventListener('change', () => this.renderDelete());
    this.deleteStored.addEventListener('click', () => void this.deleteBackup());
    this.powerCycleAck.addEventListener('click', () => void this.acknowledgePowerCycle());
    this.restoreButton.addEventListener('click', () => {
      if (this.restoreId !== null) {
        void this.restore(this.restoreId);
      }
    });
    this.download.addEventListener('click', () => {
      // The server marks the backup downloaded when it serves the file; show that soon after.
      window.setTimeout(() => void this.refresh(), 1500);
    });
  }

  /** The last status read, or null. */
  get status(): MemoryStatus | null {
    return this.current;
  }

  /** Call the listener on every status read. */
  onStatus(listener: StatusListener): void {
    this.listeners.push(listener);
  }

  /**
   * Show the bar in the given view and poll the status, or stop polling (null). Cheap when nothing changes, so the
   * page can call it on every render.
   */
  attach(view: HTMLElement | null): void {
    if (view === this.host) {
      return;
    }
    this.host = view;
    if (view === null) {
      this.stopPolling();
      return;
    }
    view.prepend(this.bar);
    void this.refresh();
  }

  /** Read the status now (and keep polling while a tab with the bar is shown). */
  async refresh(): Promise<void> {
    this.stopPolling();
    const result = await memoryRequest<MemoryStatus>('/api/memory/status');
    if (result.ok && result.body !== null) {
      this.show(result.body);
    } else if (!result.ok) {
      this.statusText.textContent = `The radio memory status could not be read: ${errorMessage(result.error, result.status)}`;
    }
    this.schedule();
  }

  /** Show a status returned by a write or backup. */
  show(status: MemoryStatus): void {
    this.current = status;
    const summary = statusSummary(status);
    this.statusText.textContent = summary.text;
    this.statusText.className = `memory-status memory-${summary.tone}`;

    this.progress.hidden = !status.busy;
    const percent = progressPercent(status.progress);
    this.progressBar.style.width = `${percent}%`;
    this.progress.setAttribute('aria-valuenow', String(percent));
    this.progress.setAttribute('aria-valuetext', `${percent}%`);

    const restoreAbility = canWrite(status, 'restore');
    const blocked = !status.available || status.connection !== 'connected' || status.hasCustomAesKey || status.isInLockScreen
      || status.firmware === null || !status.firmwareSupported;
    this.backupButton.disabled = blocked || status.busy || this.requesting;

    const backup = latestBackup(status);
    this.download.hidden = backup === null;
    if (backup !== null) {
      this.download.href = `/api/memory/backups/${encodeURIComponent(backup.id)}`;
      this.download.download = backup.fileName;
      this.download.textContent = backup.downloaded ? 'Download backup file again' : 'Download backup file';
      this.backupInfo.textContent = `Latest backup ${backup.id}, read ${formatLocalTime(backup.createdUtc)}`
        + `${backup.firmware === null ? '' : `, firmware ${backup.firmware}`}: ${backup.downloaded ? 'downloaded' : 'not downloaded yet (download it before writing)'}.`;
    } else {
      this.backupInfo.textContent = status.image === null ? '' : 'No backup of this radio is stored.';
    }

    this.restoreId = status.restoreBackupId;
    this.restoreButton.hidden = status.restoreBackupId === null;
    this.restoreButton.disabled = !restoreAbility.ok;
    this.restoreButton.title = restoreAbility.reason;
    this.showBackupChoice(status, restoreAbility.ok);

    this.powerCycle.hidden = status.pendingPowerCycle === null;
    this.powerCycleText.textContent = status.pendingPowerCycle === null ? ''
      : `${status.pendingPowerCycle.what === '' ? '' : `Written: ${status.pendingPowerCycle.what}. `}${status.pendingPowerCycle.message || POWER_CYCLE_TEXT}`;

    this.sameRadio.textContent = status.sameRadio;
    for (const listener of this.listeners) {
      listener(status);
    }
  }

  /** Show the restore action for a backup (after a failed write). */
  offerRestore(backupId: string | null): void {
    if (backupId === null) {
      return;
    }
    this.restoreId = backupId;
    this.restoreButton.hidden = false;
  }

  /** Restore a stored backup: preview -> confirmation dialog -> restore. */
  restore(backupId: string): Promise<void> {
    return this.restoreFrom({ backupId });
  }

  /** Restore preview -> confirmation dialog -> restore, from a stored backup or an uploaded image. */
  private async restoreFrom(source: { backupId: string } | { imageBase64: string }): Promise<void> {
    this.result.textContent = 'Preparing the restore…';
    const preview = await memoryRequest<MemoryPreview>('/api/memory/restore/preview', source);
    if (!preview.ok || preview.body === null) {
      this.result.textContent = `The restore cannot be prepared: ${errorMessage(preview.error, preview.status)}`;
      return;
    }
    if (!(await this.dialog.confirm(preview.body))) {
      this.result.textContent = 'Restore cancelled; nothing was written.';
      return;
    }
    this.result.textContent = 'Restoring…';
    await this.write('/api/memory/restore', { connectionId: this.connectionId(), confirm: true, ...source }, this.result);
  }

  /** Restore from the chosen backup file (an 8192-byte image). */
  private async restoreFile(): Promise<void> {
    const file = this.restoreFileInput.files?.[0];
    this.restoreFileInput.value = '';
    if (file === undefined) {
      return;
    }
    if (file.size !== BACKUP_SIZE) {
      this.result.textContent = `${file.name} is not a radio backup: it has ${file.size} bytes, a backup has ${BACKUP_SIZE}.`;
      return;
    }
    try {
      await this.restoreFrom({ imageBase64: base64Of(await file.arrayBuffer()) });
    } catch {
      this.result.textContent = `${file.name} could not be read.`;
    }
  }

  /** Fill the stored-backup choice, keeping the selection when that backup is still listed. */
  private showBackupChoice(status: MemoryStatus, ability: boolean): void {
    const key = status.backups.map((backup) => `${backup.id}:${backup.downloaded}`).join('|');
    if (key !== this.backupChoiceKey) {
      // Rebuilt only when the list changes, so a poll does not close an open drop-down.
      this.backupChoiceKey = key;
      const selected = this.restoreSelect.value;
      const options = status.backups.map((backup) => {
        const option = document.createElement('option');
        option.value = backup.id;
        option.textContent = `${formatLocalTime(backup.createdUtc)}${backup.downloaded ? '' : ' (not downloaded)'}`;
        return option;
      });
      if (options.length === 0) {
        // A disabled select with a text instead of an empty box (value '' restores nothing).
        const none = document.createElement('option');
        none.value = '';
        none.textContent = 'No stored backups yet';
        options.push(none);
      }
      this.restoreSelect.replaceChildren(...options);
      if (status.backups.some((backup) => backup.id === selected)) {
        this.restoreSelect.value = selected;
      }
    }
    const usable = ability && !status.busy && !this.requesting;
    // The choice also serves Delete, which needs no radio link.
    this.restoreSelect.disabled = status.backups.length === 0 || status.busy || this.requesting;
    this.restoreStored.disabled = status.backups.length === 0 || !usable;
    this.restoreFileInput.disabled = !usable;
    this.renderDelete();
  }

  /** Delete is offered for the chosen backup unless it is the newest downloaded one (a write needs it). */
  private renderDelete(): void {
    const backups = this.current?.backups ?? [];
    const id = this.restoreSelect.value;
    const kept = backups.find((backup) => backup.downloaded)?.id ?? null;
    this.deleteStored.disabled = id === '' || id === kept || this.requesting || (this.current?.busy ?? false);
    this.deleteStored.title = id !== '' && id === kept
      ? 'The newest downloaded backup is kept: a memory write needs it.'
      : 'Delete the chosen backup from the server.';
  }

  /** Delete the chosen stored backup after a confirmation. */
  private async deleteBackup(): Promise<void> {
    const backup = this.current?.backups.find((b) => b.id === this.restoreSelect.value);
    if (backup === undefined || !window.confirm(`Delete the backup read ${formatLocalTime(backup.createdUtc)} from the server? This cannot be undone.`)) {
      return;
    }
    this.requesting = true;
    const response = await memoryRequest<MemoryStatus>(`/api/memory/backups/${encodeURIComponent(backup.id)}/delete`, { connectionId: this.connectionId() });
    this.requesting = false;
    if (response.ok && response.body !== null) {
      this.result.textContent = `Backup ${formatLocalTime(backup.createdUtc)} deleted.`;
      this.show(response.body);
    } else {
      this.result.textContent = `The backup could not be deleted: ${errorMessage(response.error, response.status)}`;
    }
  }

  /**
   * POST a confirmed write, show its outcome in the result element and the returned status; a failed read-back
   * offers the restore. Resolves to the response on success.
   */
  async write(path: string, body: Record<string, unknown>, result: HTMLElement): Promise<MemoryWriteResponse | null> {
    this.requesting = true;
    this.schedule(BUSY_POLL_MS);
    const response = await memoryRequest<MemoryWriteResponse>(path, body);
    this.requesting = false;
    if (response.ok && response.body !== null) {
      result.textContent = `${writeResultText(response.body.write)} ${POWER_CYCLE_TEXT}`;
      this.show(response.body.status);
      this.schedule();
      return response.body;
    }
    const error = response.error;
    const problems = problemLines(error?.problems);
    result.textContent = `${error?.write != null ? writeResultText(error.write) + ' ' : ''}${errorMessage(error, response.status)}`
      + (problems.length > 0 ? ` ${problems.join('; ')}` : '');
    this.offerRestore(error?.write?.restoreBackupId ?? null);
    await this.refresh();
    return null;
  }

  private async backup(): Promise<void> {
    this.requesting = true;
    this.backupButton.disabled = true;
    this.result.textContent = 'Reading the radio memory (8 KiB)…';
    this.schedule(BUSY_POLL_MS);
    const response = await memoryRequest<MemoryBackupResponse>('/api/memory/backup', { connectionId: this.connectionId() });
    this.requesting = false;
    if (response.ok && response.body !== null) {
      this.result.textContent = `Backup ${response.body.backup.id} stored on the server. Download the file and keep it safe before writing.`;
      this.show(response.body.status);
      this.schedule();
    } else {
      this.result.textContent = `The radio could not be read: ${errorMessage(response.error, response.status)}`;
      await this.refresh();
    }
  }

  private async acknowledgePowerCycle(): Promise<void> {
    const response = await memoryRequest<MemoryStatus>('/api/memory/power-cycle-ack', {});
    if (response.ok && response.body !== null) {
      this.result.textContent = 'Power cycle acknowledged.';
      this.show(response.body);
    } else {
      this.result.textContent = errorMessage(response.error, response.status);
    }
  }

  private schedule(delay?: number): void {
    this.stopPolling();
    if (this.host === null) {
      return;
    }
    const ms = delay ?? (this.requesting || this.current?.busy === true ? BUSY_POLL_MS : IDLE_POLL_MS);
    this.timer = window.setTimeout(() => void this.refresh(), ms);
  }

  private stopPolling(): void {
    if (this.timer !== null) {
      window.clearTimeout(this.timer);
      this.timer = null;
    }
  }
}
