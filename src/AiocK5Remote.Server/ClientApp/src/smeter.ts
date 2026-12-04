// SPDX-License-Identifier: GPL-2.0-only
// Copyright (C) 2026 Laurentiu Nitu (YO8CZO)

/**
 * S-meter mapping. The radio reports an S-unit level (0..9) and an amount over S9. The mirror's bar maths treats
 * level + over as one scale with about 13 units at full deflection, so "over" is read as 10 dB steps
 * (over = 2 is S9+20). Pure module.
 */

export interface SMeterReading {
  /** Bar length, 0..1. */
  fraction: number;
  /** For example "S0", "S5" or "S9+20". */
  label: string;
}

/** Units at full scale: S9 plus four 10 dB steps. */
export const FULL_SCALE_UNITS = 13;

/** The label is "S8", or "-78 dBm S8" when the radio's dBm reading is known. */
export function smeter(level: number, over: number, dbm: number | null = null): SMeterReading {
  const s = Math.max(0, Math.min(9, Math.round(level)));
  const extra = Math.max(0, Math.round(over));
  const fraction = Math.max(0, Math.min(1, (s + extra) / FULL_SCALE_UNITS));
  const units = extra > 0 ? `S9+${extra * 10}` : `S${s}`;
  const label = dbm === null || !Number.isFinite(dbm) ? units : `${Math.round(dbm)} dBm ${units}`;
  return { fraction, label };
}
