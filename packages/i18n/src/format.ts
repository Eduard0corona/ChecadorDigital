/**
 * The formats of RNF-015 and 09 §2.5: dates dd/mm/aaaa, times of 24 h by default (12 h with "a. m."/"p. m." as a
 * preference), durations like "2 h 05 min". Every date and time is shown in an explicit IANA zone (05 §2.4: the instant is
 * UTC; the zone is that of the work site or of the person), never in the zone of the device.
 */

/** The clock a person prefers (RNF-015: 24 h by default). */
export type Clock = '24h' | '12h';

const LOCALE = 'es-MX';

/** The date of an instant in a zone, as dd/mm/aaaa. */
export function formatDate(instant: Date | string, zone: string): string {
  const parts = partsOf(instant, zone);
  return `${parts.day}/${parts.month}/${parts.year}`;
}

/** The time of an instant in a zone: "09:58" (24 h) or "9:58 a. m." (12 h). */
export function formatTime(instant: Date | string, zone: string, clock: Clock = '24h'): string {
  const { hour, minute } = partsOf(instant, zone);
  if (clock === '24h') {
    return `${hour}:${minute}`;
  }

  // Built from the hour, not from the day period of ICU, which writes "a.m." or "a. m." (with an ordinary or a no-break
  // space) depending on its version.
  const value = Number(hour);
  return `${String(value % 12 === 0 ? 12 : value % 12)}:${minute} ${value < 12 ? 'a. m.' : 'p. m.'}`;
}

/** A duration in whole minutes: "45 min", "2 h 05 min" (09 §2.5). */
export function formatDuration(minutes: number): string {
  if (!Number.isInteger(minutes) || minutes < 0) {
    throw new RangeError(
      `A duration is a whole, non-negative number of minutes, not ${String(minutes)}.`,
    );
  }

  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  return hours === 0
    ? `${String(rest)} min`
    : `${String(hours)} h ${String(rest).padStart(2, '0')} min`;
}

/**
 * An instant as text: RFC 3339 with `Z` or an offset. A date alone ("2026-11-12", a `LocalDate`) would be read as midnight UTC (a day early in
 * Mexico), and a time without a zone in the zone of the device: neither is an instant, so both are refused.
 */
const INSTANT = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})$/i;

function partsOf(
  instant: Date | string,
  zone: string,
): Record<'day' | 'month' | 'year' | 'hour' | 'minute', string> {
  if (typeof instant === 'string' && !INSTANT.test(instant)) {
    throw new RangeError(`"${instant}" is not an instant: RFC 3339 with Z or an offset.`);
  }

  const date = typeof instant === 'string' ? new Date(instant) : instant;
  if (Number.isNaN(date.getTime())) {
    throw new RangeError('The instant is not a valid date.');
  }

  // An unknown zone throws a RangeError here (Intl validates IANA names).
  const parts = new Intl.DateTimeFormat(LOCALE, {
    timeZone: zone,
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).formatToParts(date);
  const part = (type: Intl.DateTimeFormatPartTypes) =>
    parts.find((item) => item.type === type)?.value ?? '';
  return {
    day: part('day'),
    month: part('month'),
    year: part('year'),
    hour: part('hour'),
    minute: part('minute'),
  };
}
