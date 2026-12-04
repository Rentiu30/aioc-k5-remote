// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * The frequency field of the slot cards: parsing what the operator types on the PC keyboard, rounding to the VFO step
 * like the radio, range checks, the "145.500 00" display form and digit tuning (arrow keys or the mouse wheel over a
 * digit). Pure module (no DOM); the rules match QuanshengFrequencyEntry on the server (firmware 0.32.21q,
 * app/main.c:359-416, frequencies.c:147-160), which checks every value again before a key is pressed.
 */

/** The lowest frequency the radio tunes (18 MHz). */
export const LOWEST_HZ = 18_000_000;

/** The highest frequency the radio tunes (1300 MHz). */
export const HIGHEST_HZ = 1_300_000_000;

/** The BK4819 gap: the radio cannot tune from 630 MHz up to (not including) 840 MHz. */
export const GAP_START_HZ = 630_000_000;
export const GAP_END_HZ = 840_000_000;

/** From 1 GHz the radio takes seven kHz digits instead of six. */
export const ONE_GHZ = 1_000_000_000;

/** The 8.33 kHz aviation step in Hz (stored as 833 in 10 Hz units). */
export const AVIATION_STEP_HZ = 8_330;

/** The radio's frequency resolution (10 Hz). */
export const RESOLUTION_HZ = 10;

/**
 * Parse a typed frequency: "145.5", "145,5" or "145.50625" are MHz (up to five decimals); 4 to 7 digits without a
 * separator and a value of at least 1000 are kHz ("145500"); 1 to 3 digits are MHz ("433"). The grouping space of the
 * display form ("145.500 00") is ignored. Anything else is null.
 */
export function parseFrequency(text: string | null | undefined): number | null {
  const t = (text ?? '').trim().replace(/ /g, '').replace(',', '.');
  if (t.length === 0 || !/^[0-9.]+$/.test(t)) {
    return null;
  }
  const dot = t.indexOf('.');
  if (dot >= 0) {
    const whole = t.slice(0, dot);
    const fraction = t.slice(dot + 1);
    if (whole.length < 1 || whole.length > 4 || fraction.length < 1 || fraction.length > 5 || fraction.includes('.')) {
      return null;
    }
    return Number.parseInt(whole, 10) * 1_000_000 + Number.parseInt(fraction.padEnd(6, '0'), 10);
  }
  const value = Number.parseInt(t, 10);
  if (t.length <= 3) {
    return value * 1_000_000;
  }
  return t.length <= 7 && value >= 1000 ? value * 1000 : null;
}

/**
 * Round a frequency to a step exactly like the radio (FREQUENCY_RoundToStep, frequencies.c:147-160), in Hz: a 10 Hz
 * step leaves it unchanged; a step of 10 kHz or more rounds to half the step (12.5 kHz to 6.25 kHz); 8.33 kHz converts
 * the aviation channel numbering. A missing or invalid step leaves the frequency at the nearest 10 Hz.
 */
export function roundToStep(hz: number, stepHz: number | null | undefined): number {
  const f = Math.round(hz / RESOLUTION_HZ);
  if (stepHz === null || stepHz === undefined || !(stepHz > 0)) {
    return f * RESOLUTION_HZ;
  }
  const step10 = Math.round(stepHz / RESOLUTION_HZ);
  if (step10 === AVIATION_STEP_HZ / RESOLUTION_HZ) {
    const block = Math.floor(f / 2500) * 2500;
    const channel = Math.floor((f - block) / 700);
    return (block + channel * 833 + (channel === 3 ? 1 : 0)) * RESOLUTION_HZ;
  }
  if (step10 <= 1) {
    return f * RESOLUTION_HZ;
  }
  const step = step10 >= 1000 ? Math.floor(step10 / 2) : step10;
  return Math.floor((f + Math.floor((step + 1) / 2)) / step) * step * RESOLUTION_HZ;
}

/**
 * Check whether a frequency can be typed on the slot's keypad: 10 Hz resolution, 18-630 or 840-1300 MHz, and 1 GHz or
 * more only while the slot already shows 1 GHz or more (the radio takes six digits below).
 * @returns null when it can be typed, otherwise the reason as text.
 */
export function validate(hz: number, currentHz: number | null | undefined): string | null {
  if (!Number.isFinite(hz) || hz % RESOLUTION_HZ !== 0) {
    return 'The radio tunes in steps of 10 Hz.';
  }
  if (hz < LOWEST_HZ || hz > HIGHEST_HZ) {
    return 'The radio tunes 18 to 1300 MHz.';
  }
  if (hz >= GAP_START_HZ && hz < GAP_END_HZ) {
    return 'The radio cannot tune 630 to 840 MHz.';
  }
  if (hz >= ONE_GHZ && (currentHz ?? 0) < ONE_GHZ) {
    return '1 GHz and more can be typed only while the slot already shows 1 GHz or more.';
  }
  return null;
}

/** The outcome of a typed entry: the frequency to send, or why nothing is sent. */
export type EntryResult =
  | { ok: true; hz: number; rounded: boolean }
  | { ok: false; reason: string };

/**
 * Complete a typed entry: parse, round to the step (when known), and check the result.
 * @param stepHz The VFO step in Hz from the memory read, or null (the radio rounds; the server checks).
 */
export function completeEntry(text: string, currentHz: number | null, stepHz: number | null): EntryResult {
  const typed = parseFrequency(text);
  if (typed === null) {
    return { ok: false, reason: 'Type MHz (145.5) or kHz (145500).' };
  }
  const hz = roundToStep(typed, stepHz);
  const reason = validate(hz, currentHz);
  return reason === null ? { ok: true, hz, rounded: hz !== typed } : { ok: false, reason };
}

/** Format a frequency as MHz with three decimals and the two 10 Hz digits apart, for example "145.500 00". */
export function formatMhz(hz: number): string {
  const tens = Math.round(hz / RESOLUTION_HZ);
  const mhz = Math.floor(tens / 100_000);
  const rest = String(tens % 100_000).padStart(5, '0');
  return `${mhz}.${rest.slice(0, 3)} ${rest.slice(3)}`;
}

/** The two parts of formatMhz: "145.500" and the small "00". */
export function splitMhz(hz: number): { main: string; small: string } {
  const text = formatMhz(hz);
  const space = text.indexOf(' ');
  return { main: text.slice(0, space), small: text.slice(space + 1) };
}

function isDigit(c: string | undefined): boolean {
  return c !== undefined && c >= '0' && c <= '9';
}

/** The power of ten of the digit at an index of a MHz text (6 = the MHz units digit), or null. */
function powerOfIndex(text: string, index: number): number | null {
  if (!isDigit(text[index])) {
    return null;
  }
  const dot = text.indexOf('.');
  const point = dot < 0 ? text.length : dot;
  let count = 0;
  if (index < point) {
    for (let i = index + 1; i < point; i++) {
      if (isDigit(text[i])) {
        count++;
      }
    }
    return 6 + count;
  }
  for (let i = point + 1; i <= index; i++) {
    if (isDigit(text[i])) {
      count++;
    }
  }
  const power = 6 - count;
  return power >= 1 ? power : null;
}

/**
 * The power of ten of the digit under the caret in a MHz text ("145.500 00": the "1" is 8, the first "5" after the
 * point is 5, the last digit is 1): the character right of the caret, else the one left of it; "." and spaces are no
 * digits. Null when neither is a digit.
 */
export function digitAt(text: string, caretIndex: number): number | null {
  return powerOfIndex(text, caretIndex) ?? powerOfIndex(text, caretIndex - 1);
}

/** The index of the digit with a power of ten in a MHz text, or -1 (keeps the caret on the tuned digit). */
export function indexOfPower(text: string, power: number): number {
  for (let i = 0; i < text.length; i++) {
    if (powerOfIndex(text, i) === power) {
      return i;
    }
  }
  return -1;
}

/**
 * Change one digit: add delta times ten to the power (with carry into the higher digits) and clamp into the radio's
 * range; a value in the 630-840 MHz gap moves to its edge in the direction of the change.
 */
export function tuneDigit(hz: number, power: number, delta: number): number {
  let next = Math.round(hz + delta * 10 ** power);
  if (next < LOWEST_HZ) {
    next = LOWEST_HZ;
  } else if (next > HIGHEST_HZ) {
    next = HIGHEST_HZ;
  }
  if (next >= GAP_START_HZ && next < GAP_END_HZ) {
    next = delta > 0 ? GAP_END_HZ : GAP_START_HZ - RESOLUTION_HZ;
  }
  return next;
}

/** Whether a character may be typed into the frequency field (digits and the decimal separators). */
export function isEntryCharacter(c: string): boolean {
  return /^[0-9.,]$/.test(c);
}

/** Remove everything a frequency field does not accept (digits, ".", "," and the display's grouping space stay). */
export function sanitizeEntry(text: string): string {
  return text.replace(/[^0-9., ]/g, '');
}
