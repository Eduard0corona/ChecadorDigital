/**
 * Dates without time (a day of work, the anchor of a period): `YYYY-MM-DD`, calculated in UTC so no zone of the device moves them a day (05 §2.4).
 */
const PATTERN = /^(\d{4})-(\d{2})-(\d{2})$/;

function toUtc(date: string): Date {
  const match = PATTERN.exec(date);
  const value = match
    ? new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, Number(match[3])))
    : null;
  if (value?.toISOString().slice(0, 10) !== date) {
    throw new RangeError(`"${date}" is not a date YYYY-MM-DD.`);
  }

  return value;
}

const fromUtc = (value: Date) => value.toISOString().slice(0, 10);

/** The date some days later (or earlier, with a negative number). */
export function addDays(date: string, days: number): string {
  const value = toUtc(date);
  value.setUTCDate(value.getUTCDate() + days);
  return fromUtc(value);
}

/** The same day of the month some months later (the last day when the month is shorter). */
export function addMonths(date: string, months: number): string {
  const value = toUtc(date);
  const day = value.getUTCDate();
  value.setUTCDate(1);
  value.setUTCMonth(value.getUTCMonth() + months);
  const last = new Date(Date.UTC(value.getUTCFullYear(), value.getUTCMonth() + 1, 0)).getUTCDate();
  value.setUTCDate(Math.min(day, last));
  return fromUtc(value);
}

/** The ISO day of the week (1 Monday … 7 Sunday). */
export function isoWeekday(date: string): number {
  const day = toUtc(date).getUTCDay();
  return day === 0 ? 7 : day;
}

/**
 * The first day of the week of a date, for the first day of the week the tenant uses (`week_start_day`, a parameter of the regulatory catalog,
 * BLK-F1-001: never a constant here).
 */
export function startOfWeek(date: string, weekStartDay: number): string {
  if (!Number.isInteger(weekStartDay) || weekStartDay < 1 || weekStartDay > 7) {
    throw new RangeError('The first day of the week is an ISO day, 1 (Monday) to 7 (Sunday).');
  }

  return addDays(date, -((isoWeekday(date) - weekStartDay + 7) % 7));
}

/** dd/mm/aaaa (RNF-015). */
export function formatLocalDate(date: string): string {
  const value = fromUtc(toUtc(date));
  return `${value.slice(8, 10)}/${value.slice(5, 7)}/${value.slice(0, 4)}`;
}

/** The month of a date in words: "noviembre de 2026". */
export function formatMonth(date: string): string {
  return new Intl.DateTimeFormat('es-MX', {
    timeZone: 'UTC',
    month: 'long',
    year: 'numeric',
  }).format(toUtc(date));
}

/** The day (YYYY-MM-DD) of an instant in an IANA zone: the day of work where it happened, never the one of the device. */
export function localDateOf(instantUtc: string, zone: string): string {
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone: zone,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).formatToParts(new Date(instantUtc));
  const part = (type: Intl.DateTimeFormatPartTypes) =>
    parts.find((item) => item.type === type)?.value ?? '';
  return `${part('year')}-${part('month')}-${part('day')}`;
}
