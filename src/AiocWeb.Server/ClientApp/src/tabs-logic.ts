// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * The console tabs (Operate, Radio settings, Memory, AIOC, Log). Pure module: which tab is shown and where the ARIA
 * tabs keyboard pattern moves (ArrowLeft/ArrowRight wrap and skip hidden tabs, Home/End go to the first/last visible
 * tab). Radio settings and Memory are shown only when the server offers the radio-settings and memory panels.
 * Switching tabs never keys or unkeys anything; that is the DOM glue's job to keep.
 */

export type TabId = 'operate' | 'radio' | 'memory' | 'aioc' | 'log';

/** The tabs in page order. */
export const TAB_ORDER: readonly TabId[] = ['operate', 'radio', 'memory', 'aioc', 'log'];

/** The tab to show: the selected one when visible, else the first visible one, else Operate. */
export function effectiveTab(selected: TabId, visible: Readonly<Record<TabId, boolean>>): TabId {
  if (visible[selected]) {
    return selected;
  }
  return TAB_ORDER.find((tab) => visible[tab]) ?? 'operate';
}

/**
 * The tab a key moves to from the current one: ArrowRight/ArrowLeft (wrapping, skipping hidden tabs), Home, End.
 * @returns The target tab, or null for any other key (or when no tab is visible).
 */
export function tabKeyTarget(key: string, current: TabId, visible: Readonly<Record<TabId, boolean>>): TabId | null {
  const shown = TAB_ORDER.filter((tab) => visible[tab]);
  if (shown.length === 0) {
    return null;
  }
  switch (key) {
    case 'Home':
      return shown[0]!;
    case 'End':
      return shown[shown.length - 1]!;
    case 'ArrowRight':
    case 'ArrowLeft': {
      const step = key === 'ArrowRight' ? 1 : -1;
      const index = TAB_ORDER.indexOf(current);
      for (let offset = 1; offset <= TAB_ORDER.length; offset++) {
        const next = TAB_ORDER[(index + step * offset + TAB_ORDER.length * offset) % TAB_ORDER.length]!;
        if (visible[next]) {
          return next;
        }
      }
      return null;
    }
    default:
      return null;
  }
}
