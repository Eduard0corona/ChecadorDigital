import { formatDuration } from '@jornada/i18n';
import type { useTranslation } from 'react-i18next';
import { DAYS, type DayCode } from './definition';
import { shiftDaysOf, type ShiftDay } from './rotation';
import { hoursOf } from './shifts';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * The schedule of a version as its definition says it (07: the `definition` of `WorkScheduleVersionView`, as it was sent for a template of days and as
 * the API stores it for a flexible one): the days worked with their segments; a flexible schedule with its band, its core hours, its target and its
 * days; no day at all (`Unscheduled`, stored as `{"days":{}}`); or `null`, a definition this web cannot read.
 */
export type ScheduleShape =
  | { kind: 'days'; days: ShiftDay[] }
  | {
      kind: 'flex';
      band: { start: string; end: string };
      core: { start: string; end: string } | null;
      target: { per: 'daily' | 'weekly'; minutes: number };
      days: DayCode[];
    }
  | { kind: 'none' }
  | null;

const isDayCode = (value: unknown): value is DayCode =>
  typeof value === 'string' && (DAYS as readonly string[]).includes(value);

const isMinutes = (value: unknown): value is number =>
  typeof value === 'number' && Number.isInteger(value) && value > 0;

function readFlex(flex: unknown): ScheduleShape {
  if (typeof flex !== 'object' || flex === null) {
    return null;
  }

  const { bandStart, bandEnd, coreStart, coreEnd, targetDailyMinutes, targetWeeklyMinutes, days } =
    flex as Record<string, unknown>;
  if (typeof bandStart !== 'string' || typeof bandEnd !== 'string' || !Array.isArray(days)) {
    return null;
  }

  const target = isMinutes(targetDailyMinutes)
    ? { per: 'daily' as const, minutes: targetDailyMinutes }
    : isMinutes(targetWeeklyMinutes)
      ? { per: 'weekly' as const, minutes: targetWeeklyMinutes }
      : null;
  const worked = (days as unknown[]).filter(isDayCode);
  if (target === null || worked.length !== days.length || worked.length === 0) {
    return null;
  }

  return {
    kind: 'flex',
    band: { start: bandStart, end: bandEnd },
    core:
      typeof coreStart === 'string' && typeof coreEnd === 'string'
        ? { start: coreStart, end: coreEnd }
        : null,
    target,
    days: DAYS.filter((day) => worked.includes(day)),
  };
}

/** Reads the definition of a version (`ScheduleShape`). */
export function readSchedule(definition: unknown): ScheduleShape {
  if (typeof definition !== 'object' || definition === null) {
    return null;
  }

  const { flex, days } = definition as { flex?: unknown; days?: unknown };
  if (flex !== undefined && flex !== null) {
    return readFlex(flex);
  }

  if (typeof days !== 'object' || days === null) {
    return null;
  }

  if (Object.keys(days).length === 0) {
    return { kind: 'none' };
  }

  const worked = shiftDaysOf(definition);
  return worked.length === 0 ? null : { kind: 'days', days: worked };
}

/** Days in a sentence, Monday first: three or more in a row as a range ("lunes a viernes"), the rest one by one ("lunes, miércoles y sábado"). */
export function dayList(t: Translate, days: readonly DayCode[]): string {
  const name = (day: DayCode) => t(($) => $.page.schedules.dayNames[day]);
  const runs: DayCode[][] = [];
  let previous = -2;
  DAYS.forEach((day, index) => {
    if (!days.includes(day)) {
      return;
    }

    const run = runs.at(-1);
    if (run !== undefined && previous === index - 1) {
      run.push(day);
    } else {
      runs.push([day]);
    }
    previous = index;
  });

  const items = runs.flatMap((run) => {
    const [first] = run;
    const last = run.at(-1);
    return run.length >= 3 && first !== undefined && last !== undefined
      ? [t(($) => $.page.schedules.summary.range, { from: name(first), to: name(last) })]
      : run.map(name);
  });
  const last = items.pop();
  if (last === undefined) {
    return '';
  }

  return items.length === 0
    ? last
    : `${items.join(t(($) => $.page.schedules.summary.comma))}${t(($) => $.page.schedules.summary.and)}${last}`;
}

const capitalized = (text: string) => text.charAt(0).toLocaleUpperCase('es-MX') + text.slice(1);

/**
 * The schedule of a template in a sentence, from its definition as the API gives it (never computed again with legal values): the days with the same
 * segments together ("Lunes a viernes, 09:00 a 18:00"), "Partido" first when a day has more than one segment; a flexible template by its band, its core
 * hours, its target and its days; "Sin días ni horas programados" without days; and a definition it cannot read as such.
 */
export function describeSchedule(t: Translate, shape: ScheduleShape): string {
  if (shape === null) {
    return t(($) => $.page.schedules.summary.unknown);
  }

  if (shape.kind === 'none') {
    return t(($) => $.page.schedules.summary.none);
  }

  if (shape.kind === 'flex') {
    const duration = formatDuration(shape.target.minutes);
    return [
      t(($) => $.page.schedules.summary.band, shape.band),
      ...(shape.core === null ? [] : [t(($) => $.page.schedules.summary.core, shape.core)]),
      shape.target.per === 'daily'
        ? t(($) => $.page.schedules.summary.daily, { duration })
        : t(($) => $.page.schedules.summary.weekly, { duration }),
      dayList(t, shape.days),
    ].join(t(($) => $.page.schedules.summary.separator));
  }

  const groups: { hours: string; days: DayCode[]; split: boolean }[] = [];
  for (const day of shape.days) {
    const hours = hoursOf(t, day.segments);
    const group = groups.find((item) => item.hours === hours);
    if (group === undefined) {
      groups.push({ hours, days: [day.day], split: day.segments.length > 1 });
    } else {
      group.days.push(day.day);
    }
  }

  const schedule = groups
    .map((group) =>
      t(($) => $.page.schedules.summary.days, { days: dayList(t, group.days), hours: group.hours }),
    )
    .join(t(($) => $.page.schedules.summary.separator));
  return groups.some((group) => group.split)
    ? t(($) => $.page.schedules.summary.split, { schedule })
    : capitalized(schedule);
}
