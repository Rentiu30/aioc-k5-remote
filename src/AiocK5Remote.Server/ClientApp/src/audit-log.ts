// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import {
  AUDIT_COLUMNS, CSV_COLUMNS, csvRow, filterEntries, kindLabel, kindTone, kindsOf, logSummary, tableRow, toCsv,
  type AuditEntry, type AuditLog,
} from './audit-log-logic.js';

/**
 * The Log tab: reads the TX audit log (GET /api/audit/tx, read-only, behind the login), shows it as a table with a
 * text and an event filter, and exports the filtered rows as CSV. It loads when the tab is selected and on Refresh;
 * it never polls.
 */

/** How many entries the page asks for. */
const LIMIT = 1000;

function byId<T extends HTMLElement>(id: string): T {
  const element = document.getElementById(id);
  if (element === null) {
    throw new Error(`Missing element #${id}`);
  }
  return element as T;
}

function two(value: number): string {
  return String(value).padStart(2, '0');
}

export class AuditLogView {
  private readonly filter = byId<HTMLInputElement>('log-filter');
  private readonly kind = byId<HTMLSelectElement>('log-kind');
  private readonly refresh = byId<HTMLButtonElement>('log-refresh');
  private readonly exportButton = byId<HTMLButtonElement>('log-export');
  private readonly status = byId<HTMLParagraphElement>('log-status');
  private readonly head = byId<HTMLTableRowElement>('log-head');
  private readonly body = byId<HTMLTableSectionElement>('log-body');
  private log: AuditLog | null = null;
  private shown: AuditEntry[] = [];
  private loading = false;

  constructor() {
    this.head.replaceChildren(...AUDIT_COLUMNS.map((name) => {
      const th = document.createElement('th');
      th.scope = 'col';
      th.textContent = name;
      return th;
    }));
    this.exportButton.disabled = true;
    this.filter.addEventListener('input', () => this.render());
    this.kind.addEventListener('change', () => this.render());
    this.refresh.addEventListener('click', () => void this.load());
    this.exportButton.addEventListener('click', () => this.exportCsv());
  }

  /** Read the audit log and show it. */
  async load(): Promise<void> {
    if (this.loading) {
      return;
    }
    this.loading = true;
    this.refresh.disabled = true;
    this.status.textContent = 'Loading the TX audit log…';
    try {
      const response = await fetch(`/api/audit/tx?limit=${LIMIT}`, { credentials: 'same-origin' });
      if (response.status === 401) {
        location.href = '/login';
        return;
      }
      const log = (await response.json()) as AuditLog;
      if (!response.ok && (log.error == null || log.error === '')) {
        log.error = `The TX audit log could not be read (HTTP ${response.status}).`;
      }
      this.log = { ...log, entries: Array.isArray(log.entries) ? log.entries : [] };
      this.fillKinds();
      this.render();
    } catch {
      this.status.textContent = 'The TX audit log could not be read.';
    } finally {
      this.loading = false;
      this.refresh.disabled = false;
    }
  }

  private fillKinds(): void {
    const current = this.kind.value;
    const kinds = kindsOf(this.log?.entries ?? []);
    const all = document.createElement('option');
    all.value = '';
    all.textContent = 'All events';
    this.kind.replaceChildren(all, ...kinds.map((kind) => {
      const option = document.createElement('option');
      option.value = kind;
      option.textContent = kindLabel(kind);
      return option;
    }));
    this.kind.value = kinds.includes(current) ? current : '';
  }

  private render(): void {
    if (this.log === null) {
      return;
    }
    this.shown = filterEntries(this.log.entries, { text: this.filter.value, kind: this.kind.value });
    this.body.replaceChildren(...this.shown.map((entry) => {
      const tr = document.createElement('tr');
      const tone = kindTone(entry.kind);
      if (tone !== '') {
        tr.className = `log-${tone}`;
      }
      const cells = tableRow(entry);
      cells.forEach((cell, index) => {
        const td = document.createElement('td');
        td.textContent = cell;
        if (AUDIT_COLUMNS[index] === 'Operator' && entry.holderId != null && entry.holderId !== cell) {
          td.title = entry.holderId; // The full id; the cell shows it shortened.
        }
        tr.append(td);
      });
      return tr;
    }));
    this.status.textContent = logSummary(this.shown.length, this.log);
    this.exportButton.disabled = this.shown.length === 0;
  }

  private exportCsv(): void {
    if (this.shown.length === 0) {
      return;
    }
    const csv = '\uFEFF' + toCsv(CSV_COLUMNS, this.shown.map(csvRow));
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }));
    const now = new Date();
    const stamp = `${now.getFullYear()}${two(now.getMonth() + 1)}${two(now.getDate())}-${two(now.getHours())}${two(now.getMinutes())}${two(now.getSeconds())}`;
    const link = document.createElement('a');
    link.href = url;
    link.download = `tx-audit-${stamp}.csv`;
    link.hidden = true;
    document.body.append(link);
    link.click();
    link.remove();
    window.setTimeout(() => URL.revokeObjectURL(url), 0);
  }
}
