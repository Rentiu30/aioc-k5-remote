// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * When the Operate tab shows the radio menu view (the mirrored LCD and the keypad) instead of the slot cards. Pure
 * module: the DOM glue feeds the screen kind of every state update and the time in. The view opens on its own when
 * the radio shows a screen the cards cannot represent (menu, scanner, FM radio, lock hint, other) for AUTO_OPEN_MS, and
 * closes once the radio is back on the main screen for AUTO_CLOSE_MS. "Radio menu" opens it by hand and waits up to
 * MANUAL_WAIT_MS for the radio to leave the main screen; when it never does, the view stays open until Done. Done
 * closes it, and the radio screen cannot reopen it for DONE_GRACE_MS (the radio needs a moment to leave its menu).
 */

export type ScreenKind = 'unknown' | 'main' | 'menu' | 'scanner' | 'fm-radio' | 'locked' | 'other';

export type MenuModeReason = 'manual' | 'radio-screen';

/** The view state. */
export interface MenuModeState {
  open: boolean;
  /** Why it is open, or null when closed. */
  reason: MenuModeReason | null;
  /** Opened by hand and still waiting for the radio to leave the main screen. */
  waiting: boolean;
}

/** How long a non-main screen must stay before the view opens on its own. */
export const AUTO_OPEN_MS = 300;

/** How long the main screen must stay before the view closes on its own. */
export const AUTO_CLOSE_MS = 500;

/** How long "Radio menu" waits for the radio to show its menu. */
export const MANUAL_WAIT_MS = 2000;

/** After Done, how long a non-main screen cannot reopen the view. */
export const DONE_GRACE_MS = 2000;

function isOtherScreen(kind: ScreenKind | null | undefined): boolean {
  return kind !== null && kind !== undefined && kind !== 'main' && kind !== 'unknown';
}

export class MenuModeTracker {
  private isOpen = false;
  private why: MenuModeReason | null = null;
  private otherSince: number | null = null;
  private mainSince: number | null = null;
  private manualAt = 0;
  private leftMain = false;
  private graceUntil = -Infinity;

  /** Feed the current screen kind; returns the view state at this time. */
  update(kind: ScreenKind | null | undefined, nowMs: number): MenuModeState {
    if (isOtherScreen(kind)) {
      this.mainSince = null;
      this.otherSince ??= nowMs;
      if (this.isOpen) {
        this.leftMain = true;
      } else if (nowMs - this.otherSince >= AUTO_OPEN_MS && nowMs >= this.graceUntil) {
        this.isOpen = true;
        this.why = 'radio-screen';
        this.leftMain = true;
      }
    } else if (kind === 'main') {
      this.otherSince = null;
      this.mainSince ??= nowMs;
      const closes = this.why === 'radio-screen' || (this.why === 'manual' && this.leftMain);
      if (this.isOpen && closes && nowMs - this.mainSince >= AUTO_CLOSE_MS) {
        this.close();
      }
    } else {
      // Unknown (no link, or a blank redraw): counts for neither.
      this.otherSince = null;
      this.mainSince = null;
    }
    return this.state(nowMs);
  }

  /** "Radio menu": open by hand (the page sends MENU) and wait for the radio to leave the main screen. */
  openManual(nowMs: number): MenuModeState {
    this.isOpen = true;
    this.why = 'manual';
    this.manualAt = nowMs;
    this.leftMain = false;
    this.mainSince = null;
    return this.state(nowMs);
  }

  /** Done: close the view (the page sends EXIT when the radio is not on the main screen). */
  done(nowMs: number): MenuModeState {
    this.close();
    this.graceUntil = nowMs + DONE_GRACE_MS;
    this.otherSince = null;
    return this.state(nowMs);
  }

  /** The view state at a time (the manual wait ends after MANUAL_WAIT_MS). */
  state(nowMs: number): MenuModeState {
    return {
      open: this.isOpen,
      reason: this.isOpen ? this.why : null,
      waiting: this.isOpen && this.why === 'manual' && !this.leftMain && nowMs - this.manualAt < MANUAL_WAIT_MS,
    };
  }

  private close(): void {
    this.isOpen = false;
    this.why = null;
    this.leftMain = false;
    this.mainSince = null;
  }
}
