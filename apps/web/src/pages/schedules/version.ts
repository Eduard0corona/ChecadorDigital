import type {
  WorkScheduleVersionDraft,
  WorkScheduleVersionView,
  WorkScheduleView,
} from '@jornada/api-client';
import {
  BREAK_TYPES,
  DAYS,
  MAX_BREAKS,
  MAX_SEGMENTS,
  daysDefinitionOf,
  flexDefinitionOf,
  minuteOf,
  type BreakRow,
  type BreakType,
  type DayCode,
  type DayRow,
  type FlexRow,
  type Mode,
  type ScheduleValues,
} from './definition';
import { isWorkdayDate } from './override';

/** The page of a new version of a template (UX-095: "editar una plantilla en uso pide fecha efectiva y crea versión"; BLK-F2-003 part 3m-4). */
export const newVersionPath = (workScheduleId: string) =>
  `/configuracion/horarios/plantillas/${encodeURIComponent(workScheduleId)}/versiones/nueva`;

/** What the page of a new version leaves to the list when it saves one: the code of the template, the number of the version and its first day. */
export interface VersionSavedState {
  savedVersion: { code: string; number: number; validFrom: string };
}

/** A number of the API, which may come as text (`int32` of the contract, "integer or string"). */
export const numberOf = (value: number | string) =>
  typeof value === 'number' ? value : Number(value);

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** The saved version of the state of a navigation, or `null`. */
export function versionSavedOf(state: unknown): VersionSavedState['savedVersion'] | null {
  const saved = isRecord(state) ? state.savedVersion : undefined;
  return isRecord(saved) &&
    typeof saved.code === 'string' &&
    typeof saved.number === 'number' &&
    typeof saved.validFrom === 'string' &&
    isWorkdayDate(saved.validFrom)
    ? { code: saved.code, number: saved.number, validFrom: saved.validFrom }
    : null;
}

/**
 * The last version of a template: the one with the highest number, which the API keeps open (`validTo` absent) and which may start in the future. A new
 * version starts after its first day (`AddWorkScheduleVersionHandler`); `null` for a template without versions, which the API never gives.
 */
export function lastVersionOf(
  schedule: Pick<WorkScheduleView, 'versions'>,
): WorkScheduleVersionView | null {
  return schedule.versions.reduce<WorkScheduleVersionView | null>(
    (last, version) =>
      last === null || numberOf(version.versionNumber) > numberOf(last.versionNumber)
        ? version
        : last,
    null,
  );
}

/**
 * What the form writes for a template of a kind: its days (`Fixed` and `WeeklyVariable`) or its flexible schedule (`Flexible`). `null` for a template
 * without a schedule, whose versions never change anything (`definition` is always absent, `SUPUESTO` 131 of BLK-F2-003), and for a kind this web does
 * not know.
 */
export function modeOfKind(kind: string): Exclude<Mode, 'Unscheduled'> | null {
  switch (kind) {
    case 'Fixed':
    case 'WeeklyVariable':
      return 'days';
    case 'Flexible':
      return 'Flexible';
    default:
      return null;
  }
}

/**
 * Whether the first day of a new version is one the API takes (`AddWorkScheduleVersionHandler`): a date from 1900 to 9998 (`ScheduleRules.Date`) after
 * the first day of the last version, so history is never rewritten (409 `EffectiveDateConflict` otherwise). Dates `YYYY-MM-DD` compare as text.
 */
export function startsAfter(validFrom: string, last: string): boolean {
  return isWorkdayDate(validFrom) && validFrom > last;
}

const isTime = (value: unknown): value is string =>
  typeof value === 'string' && minuteOf(value) !== null;

/** Whether an object has only the fields given (the API refuses the rest, so a definition with another one was not written by it). */
const onlyFields = (value: Record<string, unknown>, fields: readonly string[]) =>
  Object.keys(value).every((name) => fields.includes(name));

/** A value the API reads as absent: a field left out or `null`. */
const absent = (value: unknown) => value === undefined || value === null;

/** A boolean field the API reads as its default when it is absent (`ScheduleDefinitionJson.ReadBreak`); `undefined` when it is of another type. */
function flag(value: unknown, fallback: boolean): boolean | undefined {
  if (absent(value)) {
    return fallback;
  }

  return typeof value === 'boolean' ? value : undefined;
}

const isBreakType = (value: unknown): value is BreakType =>
  typeof value === 'string' && (BREAK_TYPES as readonly string[]).includes(value);

/**
 * A break of a definition as the form writes it, read as the API reads it (`ScheduleDefinitionJson.ReadBreak`): its type, its window, its minutes,
 * `punchRequired` false when absent and `computable` true when absent only for nursing; `null` for anything the API would not have stored.
 */
function breakRowOf(value: unknown): BreakRow | null {
  if (
    !isRecord(value) ||
    !onlyFields(value, ['type', 'window', 'expectedMinutes', 'punchRequired', 'computable'])
  ) {
    return null;
  }

  const { type, window, expectedMinutes } = value;
  const punchRequired = flag(value.punchRequired, false);
  const computable = flag(value.computable, type === 'Lactation');
  if (
    !isBreakType(type) ||
    !Array.isArray(window) ||
    window.length !== 2 ||
    !isTime(window[0]) ||
    !isTime(window[1]) ||
    typeof expectedMinutes !== 'number' ||
    !Number.isInteger(expectedMinutes) ||
    expectedMinutes < 1 ||
    punchRequired === undefined ||
    computable === undefined
  ) {
    return null;
  }

  return {
    type,
    from: window[0],
    to: window[1],
    minutes: String(expectedMinutes),
    computable,
    punchRequired,
  };
}

/** The breaks of a day or of a flexible schedule: none when absent, up to the most a day takes; `null` when one cannot be read. */
function breakRowsOf(value: unknown): BreakRow[] | null {
  if (absent(value)) {
    return [];
  }

  if (!Array.isArray(value) || value.length > MAX_BREAKS) {
    return null;
  }

  const rows = value.map(breakRowOf);
  return rows.every((row) => row !== null) ? rows : null;
}

/** A day worked of a definition: its segments in order, its breaks and whether it is continuous; `null` when it cannot be read. */
function dayOf(
  value: unknown,
): { segments: DayRow['segments']; breaks: BreakRow[]; continuous: boolean } | null {
  if (!isRecord(value) || !onlyFields(value, ['segments', 'breaks', 'continuous'])) {
    return null;
  }

  const { segments } = value;
  const continuous = flag(value.continuous, false);
  const breaks = breakRowsOf(value.breaks);
  if (
    !Array.isArray(segments) ||
    segments.length === 0 ||
    segments.length > MAX_SEGMENTS ||
    continuous === undefined ||
    breaks === null
  ) {
    return null;
  }

  const rows = segments.map((segment: unknown) =>
    isRecord(segment) &&
    onlyFields(segment, ['start', 'end']) &&
    isTime(segment.start) &&
    isTime(segment.end)
      ? { start: segment.start, end: segment.end }
      : null,
  );
  return rows.every((row) => row !== null) ? { segments: rows, breaks, continuous } : null;
}

/** A day that is not worked of a flexible template, whose grid the form never shows: no segment written and no break. */
const freeDay = (): DayRow => ({
  works: false,
  segments: [{ start: '', end: '' }],
  continuous: false,
  breaks: [],
});

/**
 * A day that is not worked of a template of days: it starts as the first day worked, as the days not worked of a new template start with its hours, so
 * marking it adds the same segments, the same continuity and the same breaks, and a fixed template stays fixed.
 */
const restDay = (first: DayRow | undefined): DayRow =>
  first === undefined
    ? freeDay()
    : {
        works: false,
        segments: first.segments.map((segment) => ({ ...segment })),
        continuous: first.continuous,
        breaks: first.breaks.map((row) => ({ ...row })),
      };

/** The breaks as text, to tell whether two days have the same ones. */
const breaksText = (rows: readonly BreakRow[]) => JSON.stringify(rows);

/**
 * The days of a definition of a template of days (`{"days":{…}}`, with `flex` absent, null or empty, as `ScheduleDefinitionJson` takes it), as the grid
 * of the form writes them. The breaks are "the same every day worked" when every day worked has the same ones; otherwise each day keeps its own.
 */
function daysOf(
  definition: Record<string, unknown>,
): Pick<ScheduleValues, 'days' | 'sameBreaks' | 'breaks'> | null {
  const { days, flex } = definition;
  if (
    !onlyFields(definition, ['days', 'flex']) ||
    !(absent(flex) || (isRecord(flex) && Object.keys(flex).length === 0)) ||
    !isRecord(days) ||
    !onlyFields(days, DAYS) ||
    Object.keys(days).length === 0
  ) {
    return null;
  }

  const read = DAYS.map((code) => (days[code] === undefined ? undefined : dayOf(days[code])));
  if (read.some((day) => day === null)) {
    return null;
  }

  const worked = read.filter((day) => day !== undefined && day !== null);
  const [first] = worked;
  const sameBreaks = worked.every(
    (day) => breaksText(day.breaks) === breaksText(first?.breaks ?? []),
  );
  const rows = read.map((day): DayRow | undefined =>
    day === undefined || day === null
      ? undefined
      : {
          works: true,
          segments: day.segments,
          continuous: day.continuous,
          breaks: sameBreaks ? [] : day.breaks,
        },
  );
  const firstRow = rows.find((row) => row !== undefined);
  return {
    days: rows.map((row) => row ?? restDay(firstRow)),
    sameBreaks,
    breaks: first?.breaks ?? [],
  };
}

const isDayCode = (value: unknown): value is DayCode =>
  typeof value === 'string' && (DAYS as readonly string[]).includes(value);

const isTarget = (value: unknown): value is number =>
  typeof value === 'number' && Number.isInteger(value) && value > 0;

/**
 * The flexible schedule of a definition as the API stores it (`FlexibleScheduleJson.Canonical`, 3g): the band, the core hours (both or neither), one
 * target, the days without repeating one, and the breaks; `null` when it cannot be read. The target is written in hours and minutes.
 */
function flexOf(
  definition: Record<string, unknown>,
): Pick<ScheduleValues, 'flex' | 'breaks'> | null {
  const { flex } = definition;
  if (
    !onlyFields(definition, ['flex']) ||
    !isRecord(flex) ||
    !onlyFields(flex, [
      'bandStart',
      'bandEnd',
      'coreStart',
      'coreEnd',
      'targetDailyMinutes',
      'targetWeeklyMinutes',
      'days',
      'breaks',
    ])
  ) {
    return null;
  }

  const { bandStart, bandEnd, coreStart, coreEnd, targetDailyMinutes, targetWeeklyMinutes, days } =
    flex;
  const core = isTime(coreStart) && isTime(coreEnd);
  const target =
    isTarget(targetDailyMinutes) && absent(targetWeeklyMinutes)
      ? { per: 'daily' as const, minutes: targetDailyMinutes }
      : isTarget(targetWeeklyMinutes) && absent(targetDailyMinutes)
        ? { per: 'weekly' as const, minutes: targetWeeklyMinutes }
        : null;
  const breaks = breakRowsOf(flex.breaks);
  if (
    !isTime(bandStart) ||
    !isTime(bandEnd) ||
    !(core || (absent(coreStart) && absent(coreEnd))) ||
    target === null ||
    !Array.isArray(days) ||
    days.length === 0 ||
    !days.every(isDayCode) ||
    new Set(days).size !== days.length ||
    breaks === null
  ) {
    return null;
  }

  const row: FlexRow = {
    bandStart,
    bandEnd,
    core,
    coreStart: core ? coreStart : '',
    coreEnd: core ? coreEnd : '',
    target: target.per,
    hours: String(Math.floor(target.minutes / 60)),
    minutes: String(target.minutes % 60),
    days: DAYS.filter((day) => days.includes(day)),
  };
  return { flex: row, breaks };
}

/** A flexible schedule not written: the form of a template of days never shows it, but its values are complete. */
const noFlex: FlexRow = {
  bandStart: '',
  bandEnd: '',
  core: false,
  coreStart: '',
  coreEnd: '',
  target: 'daily',
  hours: '',
  minutes: '',
  days: [],
};

/**
 * The values the form of a new version starts with (BLK-F2-003 part 3m-4, `SUPUESTO` 128): the code and the name of the template, which do not change,
 * no first day, and what its last version schedules as the API gives it, read with the rules the API reads it with. `null` when the kind takes no new
 * version from this web (`modeOfKind`) or the definition holds something the form cannot write back as it is, so the page never starts from a schedule
 * other than the one in force.
 */
export function startOfVersion(
  schedule: Pick<WorkScheduleView, 'code' | 'name' | 'kind'>,
  definition: unknown,
): ScheduleValues | null {
  const mode = modeOfKind(schedule.kind);
  if (mode === null || !isRecord(definition)) {
    return null;
  }

  const header = { code: schedule.code, name: schedule.name, validFrom: '' };
  if (mode === 'days') {
    const days = daysOf(definition);
    return days === null ? null : { ...header, mode, ...days, flex: noFlex };
  }

  const flexible = flexOf(definition);
  return flexible === null
    ? null
    : {
        ...header,
        mode,
        days: DAYS.map(freeDay),
        sameBreaks: true,
        ...flexible,
      };
}

/** The body of POST /work-schedules/{workScheduleId}/versions: the first day and the definition, in the shape of the kind of the template. */
export function versionDraftOf(values: ScheduleValues): WorkScheduleVersionDraft {
  return {
    validFrom: values.validFrom,
    definition: values.mode === 'Flexible' ? flexDefinitionOf(values) : daysDefinitionOf(values),
  };
}
