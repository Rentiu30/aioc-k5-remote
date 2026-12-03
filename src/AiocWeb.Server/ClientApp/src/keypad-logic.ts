// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * Keypad hold/release tracking. Pure module: the DOM glue feeds pointer and keyboard events in and sends the
 * returned actions to the server. Only one key is held at a time, and every hold is followed by exactly one release,
 * whether the pointer goes up, is cancelled, the window loses focus or the page is hidden.
 */

export interface KeypadAction {
  action: 'hold' | 'release';
  key: string;
}

/** PC keyboard shortcuts for the radio keys (similar to QuanshengDock). Never mapped to PTT. */
export const SHORTCUTS: Readonly<Record<string, string>> = {
  '0': '0', '1': '1', '2': '2', '3': '3', '4': '4', '5': '5', '6': '6', '7': '7', '8': '8', '9': '9',
  ArrowUp: 'up', ArrowDown: 'down', Enter: 'menu', Escape: 'exit', Backspace: 'exit',
  '*': 'star', '#': 'f', f: 'f', F: 'f',
};

/** The parts of a keydown that decide whether it is a radio shortcut (built from a KeyboardEvent and its target). */
export interface ShortcutInput {
  readonly key: string;
  readonly ctrl?: boolean;
  readonly alt?: boolean;
  readonly meta?: boolean;
  /** Focus is in an input, textarea or select. */
  readonly inField?: boolean;
  /** Focus is on a button. */
  readonly onButton?: boolean;
  /** Focus is inside an open dialog (for example the AIOC confirmation): its keys belong to the dialog. */
  readonly inOpenDialog?: boolean;
}

/**
 * The radio key a keydown maps to, or null: no shortcut with a modifier, in a form field or inside an open dialog
 * (Escape there closes the dialog and never sends EXIT), and Enter on a focused button keeps activating that button.
 */
export function shortcutKey(input: ShortcutInput): string | null {
  if (input.ctrl === true || input.alt === true || input.meta === true) {
    return null;
  }
  if (input.inField === true || input.inOpenDialog === true) {
    return null;
  }
  if (input.key === 'Enter' && input.onButton === true) {
    return null;
  }
  return Object.prototype.hasOwnProperty.call(SHORTCUTS, input.key) ? SHORTCUTS[input.key] : null;
}

/** The pseudo pointer id used for the keyboard (Space/Enter on a focused key). */
export const KEYBOARD_POINTER = 'keyboard';

export type PointerId = number | string;

export class KeypadTracker {
  private activePointer: PointerId | null = null;
  private activeKey: string | null = null;

  /** The held key, or null. */
  get heldKey(): string | null {
    return this.activeKey;
  }

  /** A pointer went down on a key: hold it, unless another pointer already holds a key. */
  pointerDown(pointerId: PointerId, key: string): KeypadAction | null {
    if (this.activePointer !== null) {
      return null;
    }
    this.activePointer = pointerId;
    this.activeKey = key;
    return { action: 'hold', key };
  }

  /** The pointer went up: release its key. */
  pointerUp(pointerId: PointerId): KeypadAction | null {
    return pointerId === this.activePointer ? this.release() : null;
  }

  /** The pointer was cancelled or lost its capture: release its key. */
  pointerCancel(pointerId: PointerId): KeypadAction | null {
    return this.pointerUp(pointerId);
  }

  /** Space/Enter went down on a focused key (auto-repeat is ignored while held). */
  keyDown(key: string): KeypadAction | null {
    return this.pointerDown(KEYBOARD_POINTER, key);
  }

  /** Space/Enter went up: release the key the keyboard holds. */
  keyUp(): KeypadAction | null {
    return this.pointerUp(KEYBOARD_POINTER);
  }

  /** The window lost focus: release whatever is held. */
  blur(): KeypadAction | null {
    return this.release();
  }

  /** The page became hidden: release whatever is held. */
  visibilityHidden(): KeypadAction | null {
    return this.release();
  }

  /** Forget the held key without an action (the server already released it, for example on a socket close). */
  reset(): void {
    this.activePointer = null;
    this.activeKey = null;
  }

  private release(): KeypadAction | null {
    const key = this.activeKey;
    this.reset();
    return key === null ? null : { action: 'release', key };
  }
}
