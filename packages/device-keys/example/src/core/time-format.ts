/**
 * Timestamp formats of the punch envelope (05 §6.2). Nothing here reads the clock: the harness passes the
 * `wallClockEpochMs` of a `ClockSnapshot` taken by the native module.
 */

const HOUR_MS = 3_600_000;

/** SUPUESTO: Mexico City is UTC-6 all year (no daylight saving time since 2022), so the fictitious punches use it. */
const MEXICO_CITY_OFFSET_MS = -6 * HOUR_MS;

/** `2027-01-15T14:11:23.072Z`: UTC with milliseconds, as `serverInstant` and `fixAt` are written. */
export function formatIsoUtc(epochMs: number): string {
  return new Date(epochMs).toISOString();
}

/** `2027-01-15T08:11:23.072-06:00`: the device wall clock with its offset (`time.deviceWallClock`). */
export function formatMexicoCityWallClock(epochMs: number): string {
  const local = new Date(epochMs + MEXICO_CITY_OFFSET_MS).toISOString();
  return `${local.slice(0, -1)}-06:00`;
}

/** `20261114`: the date part of an exported file name. */
export function formatCompactUtcDate(epochMs: number): string {
  return new Date(epochMs).toISOString().slice(0, 10).replaceAll('-', '');
}
