// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * PTT tracking. Pure module: the DOM glue feeds the on-screen PTT button's pointer events and the Space key in and
 * sends the returned actions to the server. One source at a time holds PTT. A press is first pending: down is sent
 * only once it has been held for PTT_HOLD_MS (tick), so a tap, a touchpad tap-to-click or a spurious release right
 * after the press never keys the radio; a release while pending sends nothing. Every down is followed by exactly one
 * up, on pointer up, pointer cancel, lost pointer capture, Space up, window blur, the page being hidden or PTT no
 * longer being allowed. A closed control socket or a disarm forgets the hold without sending (the server already
 * unkeyed). While down, a heartbeat is due every 250 ms (the server's dead-man is 750 ms).
 */

export type PttSource = 'button' | 'space';

export type PttTrackerAction = 'down' | 'up';

/** The heartbeat interval while PTT is down. */
export const HEARTBEAT_MS = 250;

/** How long the button or Space must be held before down is sent. */
export const PTT_HOLD_MS = 150;

/** Input types in which Space types a character. */
const TEXT_INPUT_TYPES: ReadonlySet<string> = new Set(['text', 'password', 'number', 'search', 'email', 'url', 'tel']);

/** The parts of a focused element that decide whether Space types text (an HTMLElement fits). */
export interface FocusTarget {
  readonly tagName?: string;
  readonly type?: string;
  readonly isContentEditable?: boolean;
  /** The element's data attributes; data-ptt-space (pttSpace) marks a field in which Space stays PTT. */
  readonly dataset?: { readonly pttSpace?: string };
}

/**
 * Whether Space on the focused element types text, so it must stay text and is not PTT: text-like inputs, textareas
 * and editable content. Checkboxes (Arm TX), sliders (mic gain), selects (mic device) and buttons are not text entry;
 * Space keys PTT there and never toggles, opens or activates them. A field marked data-ptt-space (the frequency fields
 * of the slot cards, which take no spaces) is not text entry either: Space is PTT there too.
 */
export function isTextEntry(target: FocusTarget | null | undefined): boolean {
  if (target === null || target === undefined) {
    return false;
  }
  if (target.dataset?.pttSpace !== undefined) {
    return false;
  }
  if (target.isContentEditable === true) {
    return true;
  }
  const tag = (target.tagName ?? '').toUpperCase();
  if (tag === 'TEXTAREA') {
    return true;
  }
  return tag === 'INPUT' && TEXT_INPUT_TYPES.has((target.type || 'text').toLowerCase());
}

/** The parts of a key event that decide whether it toggles Arm TX (a KeyboardEvent fits). */
export interface ArmKeyEvent {
  readonly key: string;
  readonly repeat?: boolean;
  readonly ctrlKey?: boolean;
  readonly altKey?: boolean;
  readonly metaKey?: boolean;
  readonly shiftKey?: boolean;
}

/**
 * Whether a keydown on the focused Arm TX switch toggles it: Enter without modifiers and not auto-repeated. Space
 * stays PTT (it never toggles the switch), so Enter is the keyboard path to arm and disarm.
 */
export function armToggleKey(event: ArmKeyEvent): boolean {
  return event.key === 'Enter' && event.repeat !== true
    && event.ctrlKey !== true && event.altKey !== true && event.metaKey !== true && event.shiftKey !== true;
}

export class PttTracker {
  private source: PttSource | null = null;
  private pointer: number | null = null;
  private sent = false;
  private pressedAt = 0;
  private lastHeartbeat = 0;
  private shortPress = false;

  /** Whether down was sent and PTT is still held. */
  get isDown(): boolean {
    return this.source !== null && this.sent;
  }

  /** Whether the button or Space is held (pending or down). */
  get isHeld(): boolean {
    return this.source !== null;
  }

  /** The source holding PTT, or null. */
  get heldBy(): PttSource | null {
    return this.source;
  }

  /** Whether the last press was released before PTT_HOLD_MS (nothing was sent); cleared by the next press. */
  get lastShortPress(): boolean {
    return this.shortPress;
  }

  /** The PTT button was pressed (primary pointer): the hold is pending. Ignored while another source holds PTT. */
  buttonDown(pointerId: number, now: number): PttTrackerAction | null {
    if (this.source !== null) {
      return null;
    }
    this.press('button', now);
    this.pointer = pointerId;
    return null;
  }

  /** Time passed: returns down once a pending hold has lasted PTT_HOLD_MS. */
  tick(now: number): PttTrackerAction | null {
    if (this.source === null || this.sent || now - this.pressedAt < PTT_HOLD_MS) {
      return null;
    }
    this.sent = true;
    this.lastHeartbeat = now;
    return 'down';
  }

  /** The pointer went up. */
  pointerUp(pointerId: number): PttTrackerAction | null {
    return this.source === 'button' && this.pointer === pointerId ? this.release(true) : null;
  }

  /** The pointer was cancelled. */
  pointerCancel(pointerId: number): PttTrackerAction | null {
    return this.pointerUp(pointerId);
  }

  /** The button lost the pointer capture. */
  lostPointerCapture(pointerId: number): PttTrackerAction | null {
    return this.pointerUp(pointerId);
  }

  /** Space went down: the hold is pending; auto-repeat is ignored. Ignored while the button holds PTT. */
  spaceDown(repeat: boolean, now: number): PttTrackerAction | null {
    if (repeat || this.source !== null) {
      return null;
    }
    this.press('space', now);
    this.pointer = null;
    return null;
  }

  /** Space went up. */
  spaceUp(): PttTrackerAction | null {
    return this.source === 'space' ? this.release(true) : null;
  }

  /** The window lost focus. */
  blur(): PttTrackerAction | null {
    return this.release(false);
  }

  /** The page became hidden. */
  visibilityHidden(): PttTrackerAction | null {
    return this.release(false);
  }

  /**
   * PTT stopped being allowed while held (for example the radio link left "connected"): release and send up (when
   * down was sent), so the hold never depends on a pointer event reaching a button that is no longer usable.
   */
  notAllowed(): PttTrackerAction | null {
    return this.release(false);
  }

  /** The control socket closed: the server unkeyed already, so nothing is sent. */
  socketClosed(): void {
    this.reset();
  }

  /** TX was disarmed: the server unkeys, so nothing is sent. */
  disarm(): void {
    this.reset();
  }

  /**
   * The server refused the down or ended the transmission (dead-man, time-out, band): forget the hold without
   * sending; the operator has to release and press again.
   */
  ended(): void {
    this.reset();
  }

  /** Whether a heartbeat is due (only after down was sent); when it is, the next one is scheduled from now. */
  heartbeatDue(now: number): boolean {
    if (!this.isDown || now - this.lastHeartbeat < HEARTBEAT_MS) {
      return false;
    }
    this.lastHeartbeat = now;
    return true;
  }

  private press(source: PttSource, now: number): void {
    this.source = source;
    this.sent = false;
    this.pressedAt = now;
    this.shortPress = false;
  }

  /** End the hold: up when down was sent; nothing while pending (a short operator release is remembered). */
  private release(byOperator: boolean): PttTrackerAction | null {
    if (this.source === null) {
      return null;
    }
    const wasDown = this.sent;
    this.reset();
    if (!wasDown && byOperator) {
      this.shortPress = true;
    }
    return wasDown ? 'up' : null;
  }

  private reset(): void {
    this.source = null;
    this.pointer = null;
    this.sent = false;
  }
}
