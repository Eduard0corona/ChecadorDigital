import type { WorkScheduleDraft } from '@jornada/api-client';

/** The days of a definition (06 ENT-WorkScheduleVersion, `DefinitionJson`), Monday first, as the API names them. */
export const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'] as const;

export type DayCode = (typeof DAYS)[number];

/** The most segments and the most breaks of a day, as the API reads a definition (`ScheduleDefinitionJson.MaxSegmentsPerDay`, `MaxBreaksPerDay`). */
export const MAX_SEGMENTS = 6;
export const MAX_BREAKS = 6;

/**
 * The minutes of a day and of a week. They bound what the API reads: the segments of a day last at most a day from the start of the first one, and the
 * target of a flexible template is at most a day (`targetDailyMinutes`) or a week (`targetWeeklyMinutes`; `FlexibleSchedule.MaxDailyTarget` and
 * `MaxWeeklyTarget`). They are the length of a day and of a week, not legal values: the web holds none (RN-047 and the figures come from the API).
 */
export const MINUTES_PER_DAY = 24 * 60;
export const MINUTES_PER_WEEK = 7 * MINUTES_PER_DAY;

/** The types of a break (RN-026), as the API names them. */
export const BREAK_TYPES = ['Meal', 'Rest', 'Personal', 'Lactation', 'UncountedTravel'] as const;

export type BreakType = (typeof BREAK_TYPES)[number];

/** A segment of a day as the form writes it ("09:00"). */
export interface SegmentRow {
  start: string;
  end: string;
}

/** A break as the form writes it: its type, its window, how long it lasts (the text of its input), whether it counts as time worked and is punched. */
export interface BreakRow {
  type: BreakType;
  from: string;
  to: string;
  minutes: string;
  computable: boolean;
  punchRequired: boolean;
}

/** A day of the grid of UX-095: whether it is worked, its segments in order, whether it is a continuous workday (art. 63), and its own breaks. */
export interface DayRow {
  works: boolean;
  segments: SegmentRow[];
  continuous: boolean;
  breaks: BreakRow[];
}

/** The target of a flexible template: of each day worked (`targetDailyMinutes`) or of the week (`targetWeeklyMinutes`). */
export type Target = 'daily' | 'weekly';

/** A flexible template as the form writes it (RN-043, `flex` of 3g): the band of entry, the core hours when it has them, the target and the days. */
export interface FlexRow {
  bandStart: string;
  bandEnd: string;
  core: boolean;
  coreStart: string;
  coreEnd: string;
  target: Target;
  /** The target in hours and minutes, the text of their inputs. */
  hours: string;
  minutes: string;
  days: DayCode[];
}

/** What the form writes: a template of days and segments (`Fixed` or `WeeklyVariable`, by its days), a `Flexible` one or an `Unscheduled` one. */
export type Mode = 'days' | 'Flexible' | 'Unscheduled';

/** The values of the form of a new template. */
export interface ScheduleValues {
  code: string;
  name: string;
  validFrom: string;
  mode: Mode;
  days: DayRow[];
  /** Whether every day worked takes the breaks of `breaks` (the common case) or each one its own. */
  sameBreaks: boolean;
  /** The breaks of every day worked when `sameBreaks`, and those of a flexible template. */
  breaks: BreakRow[];
  flex: FlexRow;
}

/** A break of `DefinitionJson` (RN-026): its type, its window, how long it lasts, whether it counts as time worked and whether it is punched. */
export interface DefinitionBreak {
  type: BreakType;
  window: [string, string];
  expectedMinutes: number;
  computable: boolean;
  punchRequired: boolean;
}

/** A day of `DefinitionJson`: its segments, its breaks when it has some, and `continuous` when it is a continuous workday. */
export interface DefinitionDay {
  segments: SegmentRow[];
  breaks?: DefinitionBreak[];
  continuous?: true;
}

/** The definition of a template of days (06 ENT-WorkScheduleVersion): each day worked by its code; the days not worked are left out (RN-041). */
export interface DaysDefinition {
  days: Partial<Record<DayCode, DefinitionDay>>;
}

/** The definition of a flexible template (`FlexibleScheduleJson`, 3g): one target only, and the core hours only when it has them. */
export interface FlexDefinition {
  flex: {
    bandStart: string;
    bandEnd: string;
    coreStart?: string;
    coreEnd?: string;
    targetDailyMinutes?: number;
    targetWeeklyMinutes?: number;
    days: DayCode[];
    breaks?: DefinitionBreak[];
  };
}

const TIME = /^([01]\d|2[0-3]):([0-5]\d)$/;

/** The minute of the day of an hour "HH:mm", as the API reads it (from 00:00 to 23:59); null for anything else. */
export function minuteOf(text: string): number | null {
  const match = TIME.exec(text);
  return match === null ? null : Number(match[1]) * 60 + Number(match[2]);
}

const modulo = (minute: number) => ((minute % MINUTES_PER_DAY) + MINUTES_PER_DAY) % MINUTES_PER_DAY;

/** The first minute at or after `cursor` with the hour of `minute` (`ScheduleDefinitionJson.AtOrAfter`). */
function atOrAfter(minute: number, cursor: number): number {
  const candidate = cursor - modulo(cursor) + minute;
  return candidate >= cursor ? candidate : candidate + MINUTES_PER_DAY;
}

/** The first minute strictly after `start` with the hour of `minute` (`ScheduleDefinitionJson.After`). */
const after = (minute: number, start: number) => atOrAfter(minute, start + 1);

/** A span of minutes from the start of a day, `[start, end)`. */
export interface Span {
  start: number;
  end: number;
}

const overlaps = (one: Span, other: Span) => one.start < other.end && other.start < one.end;

/** What is wrong with the segments of a day: an hour that is not one, a segment that ends when it starts, or segments over more than a day. */
export type SegmentProblem = 'time' | 'same' | 'span';

/**
 * The segments of a day read as the API reads them (`ScheduleDefinitionJson.ReadSegments`): each hour at its first occurrence at or after the end of the
 * previous segment, so a segment never overlaps the one before it, and all of them within a day from the start of the first. Gives the span of the day,
 * from the start of its first segment to the end of its last one, or the first problem with the segment it is about.
 */
export function readSegments(
  segments: readonly SegmentRow[],
): { span: Span } | { problem: SegmentProblem; index: number } {
  let first: number | null = null;
  let cursor: number | null = null;
  for (const [index, segment] of segments.entries()) {
    const start = minuteOf(segment.start);
    const end = minuteOf(segment.end);
    if (start === null || end === null) {
      return { problem: 'time', index };
    }

    if (start === end) {
      return { problem: 'same', index };
    }

    const startsAt: number = cursor === null ? start : atOrAfter(start, cursor);
    first ??= startsAt;
    cursor = after(end, startsAt);
  }

  if (first === null || cursor === null) {
    return { problem: 'time', index: 0 };
  }

  return cursor - first > MINUTES_PER_DAY
    ? { problem: 'span', index: segments.length - 1 }
    : { span: { start: first, end: cursor } };
}

/** How long the window of a break lasts, from its start to the first occurrence of its end after it (a whole day when both are the same hour). */
export function windowMinutes(row: Pick<BreakRow, 'from' | 'to'>): number | null {
  const from = minuteOf(row.from);
  const to = minuteOf(row.to);
  return from === null || to === null ? null : after(to, from) - from;
}

/** Whether the window of a break, at one of its occurrences (the evening before, the same day or the next one), overlaps the span of a day. */
function windowOverlaps(row: BreakRow, span: Span): boolean {
  const from = minuteOf(row.from);
  const to = minuteOf(row.to);
  if (from === null || to === null) {
    return true;
  }

  return [-1, 0, 1].some((day) => {
    const start = from + day * MINUTES_PER_DAY;
    return overlaps({ start, end: after(to, start) }, span);
  });
}

/** Where a break is: in the list of every day (`null`), or in the list of the day of that index. */
export type BreakOwner = number | null;

/** What is wrong with the form, each problem with the control it is about. */
export type Issue =
  | { kind: 'noDay' }
  | { kind: 'segment'; day: number; index: number; problem: SegmentProblem }
  | {
      kind: 'break';
      owner: BreakOwner;
      index: number;
      field: 'from' | 'minutes' | 'computable';
      problem: 'time' | 'outside' | 'minutes' | 'lactation';
      /** The days whose segments the window misses, for a break of every day. */
      days?: DayCode[];
    }
  | { kind: 'flex'; field: 'bandStart' | 'bandEnd' | 'coreStart' | 'coreEnd' | 'target' | 'days' }
  | { kind: 'flexBreaks'; index: number };

/**
 * The problems of a break, as the API finds them (`ScheduleDefinitionJson.ReadBreak`): its window, at an occurrence that overlaps the segments of each
 * day it is for (`spans`; a day whose segments cannot be read is not checked); how long it lasts, from 1 minute to what its window lasts; and a break
 * for nursing (`Lactation`), which always counts as time worked (art. 170 fr. IV).
 */
function breakIssues(
  row: BreakRow,
  owner: BreakOwner,
  index: number,
  spans: readonly { day: DayCode; span: Span }[],
): Issue[] {
  const issues: Issue[] = [];
  const length = windowMinutes(row);
  if (length === null) {
    issues.push({ kind: 'break', owner, index, field: 'from', problem: 'time' });
  } else {
    const outside = spans.filter(({ span }) => !windowOverlaps(row, span)).map(({ day }) => day);
    if (outside.length > 0) {
      issues.push({
        kind: 'break',
        owner,
        index,
        field: 'from',
        problem: 'outside',
        days: outside,
      });
    }
  }

  const minutes = row.minutes.trim();
  if (
    !/^\d{1,4}$/.test(minutes) ||
    Number(minutes) < 1 ||
    Number(minutes) > (length ?? MINUTES_PER_DAY)
  ) {
    issues.push({ kind: 'break', owner, index, field: 'minutes', problem: 'minutes' });
  }

  if (issues.length === 0 && row.type === 'Lactation' && !row.computable) {
    issues.push({ kind: 'break', owner, index, field: 'computable', problem: 'lactation' });
  }

  return issues;
}

/** The minutes of the target of a flexible template, from its hours and minutes; null when they are not whole numbers or the minutes pass 59. */
export function targetMinutes(flex: Pick<FlexRow, 'hours' | 'minutes'>): number | null {
  const hours = flex.hours.trim();
  const minutes = flex.minutes.trim() === '' ? '0' : flex.minutes.trim();
  if (!/^\d{1,4}$/.test(hours) || !/^\d{1,2}$/.test(minutes) || Number(minutes) > 59) {
    return null;
  }

  return Number(hours) * 60 + Number(minutes);
}

/** The most minutes of a target: a day for a daily one, a week for a weekly one. */
export const maxTarget = (target: Target) =>
  target === 'daily' ? MINUTES_PER_DAY : MINUTES_PER_WEEK;

/** The problems of the days of a template of days: a day worked at least; the segments of each day worked; and the breaks of each one. */
function daysIssues(values: ScheduleValues): Issue[] {
  const worked = DAYS.flatMap((day, index) => {
    const row = values.days[index];
    return row?.works === true ? [{ day, index, row }] : [];
  });
  if (worked.length === 0) {
    return [{ kind: 'noDay' }];
  }

  const issues: Issue[] = [];
  const spans = new Map<number, Span>();
  for (const { index, row } of worked) {
    const read = readSegments(row.segments);
    if ('span' in read) {
      spans.set(index, read.span);
    } else {
      issues.push({ kind: 'segment', day: index, index: read.index, problem: read.problem });
    }
  }

  const spanOf = (index: number, day: DayCode) => {
    const span = spans.get(index);
    return span === undefined ? [] : [{ day, span }];
  };
  if (values.sameBreaks) {
    const every = worked.flatMap(({ day, index }) => spanOf(index, day));
    values.breaks.forEach((row, index) => {
      issues.push(...breakIssues(row, null, index, every));
    });
  } else {
    for (const { day, index, row } of worked) {
      row.breaks.forEach((item, breakIndex) => {
        issues.push(...breakIssues(item, index, breakIndex, spanOf(index, day)));
      });
    }
  }

  return issues;
}

/**
 * The problems of a flexible template, as the API finds them (`FlexibleScheduleJson`): the band of entry, which closes at an hour other than the one it
 * opens at; the core hours, both or neither, starting within the band and ending at an hour other than their start; one target of 1 minute to a day or
 * a week; a day at least; the breaks, whose windows always fall within the 24 hours from the band; and the daily target, if it has one, with the breaks
 * that do not count as time worked, within a day.
 */
function flexIssues(values: ScheduleValues): Issue[] {
  const { flex } = values;
  const issues: Issue[] = [];
  const bandStart = minuteOf(flex.bandStart);
  const bandEnd = minuteOf(flex.bandEnd);
  if (bandStart === null) {
    issues.push({ kind: 'flex', field: 'bandStart' });
  }

  if (bandEnd === null || bandEnd === bandStart) {
    issues.push({ kind: 'flex', field: 'bandEnd' });
  }

  if (flex.core) {
    const coreStart = minuteOf(flex.coreStart);
    const coreEnd = minuteOf(flex.coreEnd);
    const withinBand =
      coreStart === null ||
      bandStart === null ||
      bandEnd === null ||
      atOrAfter(coreStart, bandStart) <= after(bandEnd, bandStart);
    if (coreStart === null || !withinBand) {
      issues.push({ kind: 'flex', field: 'coreStart' });
    }

    if (coreEnd === null || coreEnd === coreStart) {
      issues.push({ kind: 'flex', field: 'coreEnd' });
    }
  }

  const target = targetMinutes(flex);
  if (target === null || target < 1 || target > maxTarget(flex.target)) {
    issues.push({ kind: 'flex', field: 'target' });
  }

  if (flex.days.length === 0) {
    issues.push({ kind: 'flex', field: 'days' });
  }

  values.breaks.forEach((row, index) => {
    issues.push(...breakIssues(row, null, index, []));
  });
  const first = values.breaks.findIndex((row) => !row.computable);
  if (issues.length === 0 && target !== null && first >= 0) {
    const notCounted = values.breaks
      .filter((row) => !row.computable)
      .reduce((sum, row) => sum + Number(row.minutes.trim()), 0);
    if ((flex.target === 'daily' ? target : 0) + notCounted > MINUTES_PER_DAY) {
      issues.push({ kind: 'flexBreaks', index: first });
    }
  }

  return issues;
}

/** What is wrong with the definition the form writes, before it is sent (a template without a schedule has none). */
export function issuesOf(values: ScheduleValues): Issue[] {
  switch (values.mode) {
    case 'days':
      return daysIssues(values);
    case 'Flexible':
      return flexIssues(values);
    case 'Unscheduled':
      return [];
  }
}

/** A break of the form as `DefinitionJson` takes it. */
export function breakOf(row: BreakRow): DefinitionBreak {
  return {
    type: row.type,
    window: [row.from, row.to],
    expectedMinutes: Number(row.minutes.trim()),
    computable: row.computable,
    punchRequired: row.punchRequired,
  };
}

/** The breaks a day worked takes: those of every day, or its own. */
const breaksOf = (values: ScheduleValues, row: DayRow) =>
  values.sameBreaks ? values.breaks : row.breaks;

/**
 * The `DefinitionJson` of the days (06 ENT-WorkScheduleVersion): each day worked with its segments in order, its breaks when it has some, and
 * `continuous` when it is a continuous workday; the days not worked are left out (RN-041: they are rest or non-working days).
 */
export function daysDefinitionOf(values: ScheduleValues): DaysDefinition {
  const days: DaysDefinition['days'] = {};
  DAYS.forEach((code, index) => {
    const row = values.days[index];
    if (row?.works !== true) {
      return;
    }

    const breaks = breaksOf(values, row);
    days[code] = {
      segments: row.segments.map(({ start, end }) => ({ start, end })),
      ...(breaks.length > 0 ? { breaks: breaks.map(breakOf) } : {}),
      ...(row.continuous ? { continuous: true } : {}),
    };
  });
  return { days };
}

/**
 * The `DefinitionJson` of a flexible template (`FlexibleScheduleJson`, 3g): the band, the core hours only when it has them, the one target it has, its
 * days from Monday and its breaks, which are the same every day worked.
 */
export function flexDefinitionOf(values: ScheduleValues): FlexDefinition {
  const { flex } = values;
  const minutes = targetMinutes(flex) ?? 0;
  return {
    flex: {
      bandStart: flex.bandStart,
      bandEnd: flex.bandEnd,
      ...(flex.core ? { coreStart: flex.coreStart, coreEnd: flex.coreEnd } : {}),
      ...(flex.target === 'daily'
        ? { targetDailyMinutes: minutes }
        : { targetWeeklyMinutes: minutes }),
      days: DAYS.filter((day) => flex.days.includes(day)),
      ...(values.breaks.length > 0 ? { breaks: values.breaks.map(breakOf) } : {}),
    },
  };
}

/** The kinds a template written in this form takes (`ScheduleVocabulary.WritableKinds`). */
export type WrittenKind = 'Fixed' | 'WeeklyVariable' | 'Flexible' | 'Unscheduled';

/**
 * The kind of the template: `Flexible` and `Unscheduled` as chosen; a template of days is `Fixed` when every day worked has the same segments, the same
 * breaks and the same continuity, and `WeeklyVariable` when they differ. It is the rule the API applies (`ScheduleFigures.SameEveryDay`), so the form
 * never sends a kind the API would refuse for its days.
 */
export function kindOf(values: ScheduleValues): WrittenKind {
  if (values.mode !== 'days') {
    return values.mode;
  }

  const worked = Object.values(daysDefinitionOf(values).days).map((day) => JSON.stringify(day));
  return worked.every((day) => day === worked[0]) ? 'Fixed' : 'WeeklyVariable';
}

/** The body of POST /work-schedules: a template without a schedule has no definition (the API refuses one). */
export function draftOf(values: ScheduleValues): WorkScheduleDraft {
  return {
    code: values.code,
    name: values.name,
    kind: kindOf(values),
    validFrom: values.validFrom,
    definition:
      values.mode === 'days'
        ? daysDefinitionOf(values)
        : values.mode === 'Flexible'
          ? flexDefinitionOf(values)
          : null,
  };
}

/** The part of a break an error of the API is about: its type, its window (which misses the day), an hour of its window, its minutes, and so on. */
export type BreakErrorField = 'type' | 'window' | 'windowHour' | 'minutes' | 'computable' | 'other';

/** A field of a flexible template an error of the API is about. */
export type FlexErrorField = 'bandStart' | 'bandEnd' | 'coreStart' | 'coreEnd' | 'target' | 'days';

/**
 * Where an error of the API on a template goes (07 §1.3: `errors` by path; the paths of the definition start with `definition.`): a field of the form, the
 * warnings of RN-047 to accept, the choice of the kind, the grid of days, a day, a segment, a break (of a day, or `day` null for those of a flexible
 * template), a field of a flexible template, the breaks of a flexible template, or nowhere in the form (`general`, the standard error).
 */
export type ErrorPlace =
  | { place: 'field'; field: 'code' | 'name' | 'validFrom' }
  | { place: 'warnings' }
  | { place: 'kind' }
  | { place: 'week' }
  | { place: 'day'; day: DayCode; problem: 'overlap' | 'span' | 'breaks' }
  | { place: 'segment'; day: DayCode; index: number; part: 'hour' | 'segment' }
  | { place: 'break'; day: DayCode | null; index: number; field: BreakErrorField }
  | { place: 'flex'; field: FlexErrorField }
  | { place: 'flexBreaks' }
  | { place: 'general' };

const DAY = '(Mon|Tue|Wed|Thu|Fri|Sat|Sun)';
const DAY_PATH = new RegExp(`^definition\\.days\\.${DAY}(\\.segments|\\.breaks)?$`);
const SEGMENT = new RegExp(
  `^definition\\.days\\.${DAY}\\.segments\\[(\\d+)\\](?:\\.(start|end))?$`,
);
const BREAK = new RegExp(
  `^definition\\.(?:days\\.${DAY}|flex)\\.breaks\\[(\\d+)\\]` +
    '(?:\\.(type|window|expectedMinutes|computable|punchRequired)(\\[[01]\\])?)?$',
);
const FLEX_FIELDS: Partial<Record<string, FlexErrorField>> = {
  'definition.flex': 'target',
  'definition.flex.bandStart': 'bandStart',
  'definition.flex.bandEnd': 'bandEnd',
  'definition.flex.coreStart': 'coreStart',
  'definition.flex.coreEnd': 'coreEnd',
  'definition.flex.targetDailyMinutes': 'target',
  'definition.flex.targetWeeklyMinutes': 'target',
  'definition.flex.days': 'days',
};

function breakField(part: string | undefined, hour: string | undefined): BreakErrorField {
  switch (part) {
    case 'type':
      return 'type';
    case 'window':
      // `.window` is a window that misses the segments of its day (or is not a pair); `.window[0]` and `.window[1]` are its hours.
      return hour === undefined ? 'window' : 'windowHour';
    case 'expectedMinutes':
      return 'minutes';
    case 'computable':
      return 'computable';
    default:
      return 'other';
  }
}

/**
 * Where an error of the API goes in the form (`ErrorPlace`). The form says each one in its own words (09 §2.5), never with the text of the API, except
 * for the warnings of RN-047, which say what the template exceeds. A path the form has no control for (an unknown field) goes to the standard error.
 */
export function placeOfScheduleError(path: string): ErrorPlace {
  if (path === 'code' || path === 'name' || path === 'validFrom') {
    return { place: 'field', field: path };
  }

  if (path === 'acceptWarnings') {
    return { place: 'warnings' };
  }

  if (path === 'kind' || path === 'definition') {
    return { place: 'kind' };
  }

  if (path === 'definition.days') {
    return { place: 'week' };
  }

  const flex =
    FLEX_FIELDS[path] ?? (/^definition\.flex\.days\[\d+\]$/.test(path) ? 'days' : undefined);
  if (flex !== undefined) {
    return { place: 'flex', field: flex };
  }

  if (path === 'definition.flex.breaks') {
    return { place: 'flexBreaks' };
  }

  const day = DAY_PATH.exec(path);
  if (day !== null) {
    return {
      place: 'day',
      day: day[1] as DayCode,
      problem: day[2] === '.segments' ? 'span' : day[2] === '.breaks' ? 'breaks' : 'overlap',
    };
  }

  const segment = SEGMENT.exec(path);
  if (segment !== null) {
    return {
      place: 'segment',
      day: segment[1] as DayCode,
      index: Number(segment[2]),
      part: segment[3] === undefined ? 'segment' : 'hour',
    };
  }

  const item = BREAK.exec(path);
  if (item !== null) {
    return {
      place: 'break',
      day: (item[1] as DayCode | undefined) ?? null,
      index: Number(item[2]),
      field: breakField(item[3], item[4]),
    };
  }

  return { place: 'general' };
}
