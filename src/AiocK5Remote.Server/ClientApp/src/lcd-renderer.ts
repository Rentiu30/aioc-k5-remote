// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

import type { ProtocolState } from './protocol.js';

/**
 * Draws the mirrored display. The server sends ready-to-draw primitives in a virtual canvas (1024 x 512); this
 * module only scales that canvas to the drawing surface. Pure module: the target is a minimal subset of
 * CanvasRenderingContext2D, so tests can record the calls.
 */

/** The drawing calls the renderer uses (a CanvasRenderingContext2D satisfies it). */
export interface LcdTarget {
  fillStyle: string | CanvasGradient | CanvasPattern;
  font: string;
  textBaseline: CanvasTextBaseline;
  fillRect(x: number, y: number, w: number, h: number): void;
  fillText(text: string, x: number, y: number): void;
  clearRect(x: number, y: number, w: number, h: number): void;
  save(): void;
  restore(): void;
  translate(x: number, y: number): void;
  scale(x: number, y: number): void;
}

export interface LcdPalette {
  background: string;
  ink: string;
}

export const LCD_FONT = 'Consolas, "DejaVu Sans Mono", "Liberation Mono", monospace';

export const PALETTES: Readonly<Record<'uvk5' | 'dock' | 'console', LcdPalette>> = {
  /** Dark ink on a pale amber backlight, like the radio. */
  uvk5: { background: '#d8c98f', ink: '#1b1a12' },
  /** Lime on black, like QuanshengDock. */
  dock: { background: '#000000', ink: '#a6ff00' },
  /** The console page theme: readout lime on the dark inset shade (used by the page). */
  console: { background: '#0e1211', ink: '#9bd65a' },
};

/**
 * Render the display.
 * @param target The drawing surface.
 * @param state The protocol state (its display section is drawn).
 * @param palette The colours.
 * @param canvasWidth The drawing surface width in its own pixels; the height is width * virtual height / width.
 */
export function renderLcd(target: LcdTarget, state: ProtocolState, palette: LcdPalette, canvasWidth: number): void {
  const display = state.display;
  const k = canvasWidth / display.width;
  const canvasHeight = display.height * k;

  target.clearRect(0, 0, canvasWidth, canvasHeight);
  target.fillStyle = palette.background;
  target.fillRect(0, 0, canvasWidth, canvasHeight);
  target.fillStyle = palette.ink;
  target.textBaseline = 'top';

  for (const row of display.rows) {
    for (const item of row.items) {
      if (item.t === 'rect') {
        target.fillRect(item.x * k, item.y * k, item.w * k, item.h * k);
      } else {
        target.save();
        target.translate(item.x * k, item.y * k);
        target.scale(item.sx, item.sy);
        target.font = (item.bold ? 'bold ' : '') + item.size * k + 'px ' + LCD_FONT;
        target.fillText(item.text, 0, 0);
        target.restore();
      }
    }
  }
}
