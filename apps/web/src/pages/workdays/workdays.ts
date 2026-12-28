import {
  employeesGetWorkday,
  employeesListWorkdays,
  getEmployeesGetWorkdayQueryKey,
  getEmployeesListWorkdaysQueryKey,
  getMeGetSummaryQueryKey,
  getMeGetWorkdayQueryKey,
  getMeListWorkdaysQueryKey,
  meGetSummary,
  meGetWorkday,
  meListWorkdays,
  type ApiProblem,
  type MeGetSummaryParams,
  type MySummaryView,
  type ReportMetricView,
  type WorkdayActorView,
  type WorkdayAnnotationView,
  type WorkdayCorrectionView,
  type WorkdayDetail,
  type WorkdayDetailPunchView,
  type WorkdayPage,
  type WorkdayPunchView,
  type WorkdayView,
} from '@jornada/api-client';
import { formatDate, formatDuration, formatTime } from '@jornada/i18n';
import { useQuery } from '@tanstack/react-query';
import {
  addDays,
  addMonths,
  formatLocalDate,
  formatMonth,
  localDateOf,
  startOfWeek,
} from '@jornada/ui-web';
import type { useTranslation } from 'react-i18next';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { countOf } from '../home/dashboard';
import { isoWeekStart, validDate } from '../reports/reports';
import { weekdayText } from '../reviews/evidence';

type Translate = ReturnType<typeof useTranslation>['t'];

/** Who reads a day: the worker their own (UX-021, "Aceptada por ti") or a manager, HR, payroll or the auditor someone else's (UX-055). */
export type Viewer = 'self' | 'other';

/** The permission of `/me/workdays` (07 API-Me; `PA-022-2`): the person over themselves. */
export const OWN_WORKDAYS_PERMISSION = 'Punch.ViewOwn';

/** The permission of `/employees/{employeeId}/workdays` (07 API-Team; `PA-022-1`): held over others. */
export const WORKDAYS_PERMISSION = 'Punch.View';

/** The history of the worker in the web (09 §3.2: `/mi/historial`, UX-020/021/022). */
export const MY_HISTORY_PATH = '/mi/historial';

/** The detail of a day of the worker (UX-021): `/mi/historial/2026-12-10`. */
export const myDayPath = (date: string) => `${MY_HISTORY_PATH}/${encodeURIComponent(date)}`;

/** The history of a month (`?mes=2026-12`), or of the current one. */
export const myHistoryPath = (month: string | null) =>
  month === null ? MY_HISTORY_PATH : `${MY_HISTORY_PATH}?mes=${month}`;

/** The history of the week of a day (`?semana=2026-12-10`: any day of it; BLK-F1-027 part 27g-1). */
export const myWeekPath = (day: string) => `${MY_HISTORY_PATH}?semana=${day}`;

/**
 * The permission of the summary of the worker (07 `GET /me/summary`, BLK-F1-027 part 27b-2): Report.View, whose grant to the worker is their own
 * record (S), read from the session. It also tells the first day of the week (`weekStart`), so the week and the calendar of UX-020 need it too.
 */
export const MY_SUMMARY_PERMISSION = 'Report.View';

/** What the address of the history asks for (UX-020 "Semana | Mes"): the week of a day (`?semana=`), else a month (`?mes=`, or the current one). */
export type HistoryView = { mode: 'week'; day: string } | { mode: 'month'; month: string };

/**
 * SUPUESTO: the month stays what `/mi/historial` opens (the route of BLK-F1-022 part 22b, `?mes=`), and the week has its own parameter, as UX-055
 * (`?semana=`, any day of it). A week also wins over a month when both come, and anything else is the current month.
 */
export function historyViewOf(search: URLSearchParams, today: string): HistoryView {
  const day = validDate(search.get('semana'));
  return day === null
    ? { mode: 'month', month: validMonth(search.get('mes')) ?? today.slice(0, 7) }
    : { mode: 'week', day };
}

/** The address of a view of the history; the current month leaves the address. */
export function historySearchOf(view: HistoryView, today: string): Record<string, string> {
  if (view.mode === 'week') {
    return { semana: view.day };
  }

  return view.month === today.slice(0, 7) ? {} : { mes: view.month };
}

/**
 * SUPUESTO (09 §3 gives no web route to UX-055): the workdays of a worker hang from the person (09 §3.5 "Personas → Ficha → Jornada"), by week with
 * any day of it in `?semana=`, and each day below. Only the id and dates go in the address, never a name (SEC-047).
 */
export const employeeWeekPath = (employeeId: string, day: string | null) =>
  `/personas/${encodeURIComponent(employeeId)}/jornada${day === null ? '' : `?semana=${day}`}`;

/** The day of a worker for a manager or HR (UX-055): `/personas/{employeeId}/jornada/2026-12-10`. */
export const employeeDayPath = (employeeId: string, date: string) =>
  `/personas/${encodeURIComponent(employeeId)}/jornada/${encodeURIComponent(date)}`;

/** The neutral route of the resource of 07 that N-14 escalated links to (`PA-021-27`): the web takes it to the day of UX-055. */
export const NEUTRAL_DAY_ROUTE = 'employees/:employeeId/workdays/:workdayDate';

/** The month of the address (`2026-12`), or null for anything else. */
export function validMonth(value: string | null): string | null {
  return value !== null && /^\d{4}-\d{2}$/.test(value) && validDate(`${value}-01`) !== null
    ? value
    : null;
}

/** The days of a range, both included. */
export function datesOf(from: string, to: string): string[] {
  const dates: string[] = [];
  for (let date = from; date <= to; date = addDays(date, 1)) {
    dates.push(date);
  }

  return dates;
}

/** A range of days to read and the days of it to show (those up to today: the days ahead have nothing to tell yet). */
export interface DayRange {
  from: string;
  to: string;
  shown: string[];
}

/** The month of the history (UX-020): from its first day to its last, shown up to today. */
export function monthRange(month: string, today: string): DayRange {
  const from = `${month}-01`;
  const to = addDays(addMonths(from, 1), -1);
  return { from, to, shown: datesOf(from, to < today ? to : today) };
}

/** The week of a day, from the first day of the week of the tenant (`week_start_day`, never a constant), shown up to today. */
export function weekRange(day: string, weekStartDay: number, today: string): DayRange {
  const from = startOfWeek(day, weekStartDay);
  const to = addDays(from, 6);
  return { from, to, shown: datesOf(from, to < today ? to : today) };
}

/**
 * The weeks of a month as a calendar shows them (UX-020 item 5): from the first day of the week of the tenant (`week_start_day`, RN-006: never a
 * constant), seven dates each, null for a day of the month before or after.
 */
export function calendarOf(month: string, weekStartDay: number): (string | null)[][] {
  const first = `${month}-01`;
  const last = addDays(addMonths(first, 1), -1);
  const weeks: (string | null)[][] = [];
  for (let start = startOfWeek(first, weekStartDay); start <= last; start = addDays(start, 7)) {
    weeks.push(
      Array.from({ length: 7 }, (_, place) => {
        const date = addDays(start, place);
        return date.startsWith(month) ? date : null;
      }),
    );
  }

  return weeks;
}

/** The ISO days of a week (1 Monday … 7 Sunday) in the order of the tenant, from its first day. */
export function weekdaysFrom(weekStartDay: number): number[] {
  return Array.from({ length: 7 }, (_, place) => ((weekStartDay - 1 + place) % 7) + 1);
}

/** The names the texts give to the ISO days, 1 Monday … 7 Sunday. */
export const WEEKDAY_NAMES = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'] as const;

/**
 * The one mark of a day in the calendar (UX-020 "icono por día"), by what a worker most needs to see first: a dispute, then a missing punch, a
 * provisional calculation, a correction and a workday in progress (RN-031); "calculada" when it has none of them, and "none" without a calculated
 * workday (`PA-022-3`). The words of every flag still go with the day, in its name and in the alternative list. A provisional day is «Cálculo
 * provisional» whatever its cause: the calendar has the flag alone, so it never guesses one (BLK-F1-016 16d).
 */
export type DayMark =
  'dispute' | 'incomplete' | 'provisional' | 'corrected' | 'open' | 'calculated' | 'none';

/** The marks in the order of the legend. */
export const DAY_MARKS: readonly DayMark[] = [
  'dispute',
  'incomplete',
  'provisional',
  'corrected',
  'open',
  'calculated',
  'none',
];

const MARK_FLAGS: readonly [string, DayMark][] = [
  ['Disputed', 'dispute'],
  ['Incomplete', 'incomplete'],
  ['Provisional', 'provisional'],
  ['Corrected', 'corrected'],
  ['Open', 'open'],
];

/** The mark of a date by its calculated workdays (a double shift takes the flags of both). */
export function dayMarkOf(items: readonly WorkdayView[]): DayMark {
  if (items.length === 0) {
    return 'none';
  }

  const flags = new Set(items.flatMap((item) => item.flags));
  return MARK_FLAGS.find(([flag]) => flags.has(flag))?.[1] ?? 'calculated';
}

/** The flags of RN-031 in words, as the badges and chips of a day say them; null for one this web does not know yet (left out, never misnamed). */
export function flagText(t: Translate, flag: string): string | null {
  switch (flag) {
    case 'Open':
      return t(($) => $.page.workdays.summary.flags.Open);
    case 'Incomplete':
      return t(($) => $.workday.flag.incomplete);
    case 'Provisional':
      return t(($) => $.workday.flag.provisional);
    case 'Corrected':
      return t(($) => $.workday.flag.corrected);
    case 'Disputed':
      return t(($) => $.workday.flag.disputed);
    case 'PostClose':
      return t(($) => $.page.workdays.summary.flags.PostClose);
    case 'NoAgreement':
      return t(($) => $.agreement.status.missing);
    case 'Exempt':
      return t(($) => $.page.workdays.summary.flags.Exempt);
    case 'UnclassifiedBreakPending':
      return t(($) => $.page.workdays.summary.flags.UnclassifiedBreakPending);
    default:
      return null;
  }
}

/** A cause of RN-031 `Provisional` that the day proves (BLK-F1-016 16d), in the order they are shown. */
export type ProvisionalCause = 'UnderReview' | 'OutOfSequence' | 'UnclassifiedBreakPending';

/**
 * The causes of «Cálculo provisional» of a workday that the data of its day prove, never one inferred (RN-031; review of #572, answer 2): a punch of
 * the workday "en revisión" by the status of the punch now (that of `WorkdayDetail.punches`, which the timeline shows); an anomaly `OutOfSequence`
 * in the incidents of its calculation, which stays while the order is broken even if the punch was validated; and `UnclassifiedBreakPending`, which
 * the API gives only for a workday that knows it. None for a workday that is not `Provisional`, and none from `provisionalMinutes` or from a value
 * that is unknown (null): such a workday says «Cálculo provisional» alone.
 */
export function provisionalCausesOf(
  workday: Pick<WorkdayView, 'flags' | 'segments' | 'incidents'>,
  punches: readonly Pick<WorkdayDetailPunchView, 'punchId' | 'status'>[],
): ProvisionalCause[] {
  if (!workday.flags.includes('Provisional')) {
    return [];
  }

  // The punches of the workday: those of its segments and breaks, and those of its incidents (a punch out of sequence is in no segment, RN-022).
  const ids = new Set([
    ...workday.segments
      .flatMap((segment) => [
        segment.start,
        segment.end,
        ...segment.breaks.flatMap((taken) => [taken.start, taken.end]),
      ])
      .flatMap((punch) => (punch === null ? [] : [punch.punchId])),
    ...workday.incidents.flatMap((incident) =>
      incident.punchId === null ? [] : [incident.punchId],
    ),
  ]);
  const causes: ProvisionalCause[] = [];
  if (punches.some((punch) => ids.has(punch.punchId) && punch.status === 'UnderReview')) {
    causes.push('UnderReview');
  }

  if (workday.incidents.some((incident) => incident.code === 'OutOfSequence')) {
    causes.push('OutOfSequence');
  }

  if (workday.flags.includes('UnclassifiedBreakPending')) {
    causes.push('UnclassifiedBreakPending');
  }

  return causes;
}

/** The kind of a day with a workday as a chip of UX-020 ("Descanso", "Festivo", "No laborable"); null on a working day or a kind it does not know. */
export function dayKindChipOf(
  t: Translate,
  workday: Pick<WorkdayView, 'dayKind' | 'isHoliday'>,
): string | null {
  if (workday.isHoliday || workday.dayKind === 'Holiday') {
    return t(($) => $.page.workdays.days.dayKinds.Holiday);
  }

  switch (workday.dayKind) {
    case 'RestDay':
      return t(($) => $.page.workdays.days.dayKinds.RestDay);
    case 'NonWorkingDay':
      return t(($) => $.page.workdays.days.dayKinds.NonWorkingDay);
    default:
      return null;
  }
}

/**
 * The state of a date in words, for the name of its day in the calendar: "Sin jornada calculada"; else the kind of the day when it is not a working
 * one and every flag of its workdays, or "Sin marcas" when it has none.
 */
export function dayStateText(t: Translate, items: readonly WorkdayView[]): string {
  if (items.length === 0) {
    return t(($) => $.page.workdays.history.calendar.marks.none);
  }

  const words = [
    ...new Set([
      ...items.flatMap((item) => dayKindChipOf(t, item) ?? []),
      ...items.flatMap((item) => item.flags.flatMap((flag) => flagText(t, flag) ?? [])),
    ]),
  ];
  return words.length === 0 ? t(($) => $.page.workdays.days.noFlags) : words.join(', ');
}

/** The calculated workdays of each date, by their place in the date (above 1, a double shift, RN-005). */
export function byDate(items: readonly WorkdayView[]): Map<string, WorkdayView[]> {
  const dates = new Map<string, WorkdayView[]>();
  for (const item of [...items].sort((a, b) => Number(a.ordinal) - Number(b.ordinal))) {
    dates.set(item.workdayDate, [...(dates.get(item.workdayDate) ?? []), item]);
  }

  return dates;
}

/** Minutes of the contract (an integer that may arrive as text); 0 when unreadable. */
export const minutesOf = (value: number | string | null): number => countOf(value) ?? 0;

/** The first entry and the last exit of a workday; null where it lacks them (RN-025: no hours are estimated for a missing one). */
export function rangeOf(workday: WorkdayView): {
  start: WorkdayPunchView | null;
  end: WorkdayPunchView | null;
} {
  return {
    start: workday.segments.at(0)?.start ?? null,
    end: workday.segments.at(-1)?.end ?? null,
  };
}

/** A time in a zone as text, "18:00", or "18:00 (estimada)" when the server did not observe it (RN-007, D50): never as if it were certified. */
export function timeText(
  t: Translate,
  value: { occurredAt: string; isEstimated: boolean },
  zone: string,
): string {
  const time = formatTime(value.occurredAt, zone);
  return value.isEstimated ? t(($) => $.time.estimated, { time }) : time;
}

/**
 * A date of the calendar of the month in words, "Jueves 10 de diciembre de 2026": the number the cell shows is a word of its name (WCAG 2.5.3, «Label
 * in Name»), which "Jueves 07/12/2026" is not for the 7th.
 */
export function calendarDayText(t: Translate, date: string): string {
  return t(($) => $.page.workdays.history.calendar.date, {
    weekday: weekdayText(t, date),
    number: String(Number(date.slice(8, 10))),
    month: formatMonth(`${date.slice(0, 7)}-01`),
  });
}

/** A date in words with its weekday: "Jueves 10/12/2026". */
export function dayText(t: Translate, date: string): string {
  return t(($) => $.page.workdays.days.dayName, {
    weekday: weekdayText(t, date),
    date: formatLocalDate(date),
  });
}

/** The entry and the exit of a workday as one text, "08:57 a 18:04", with what it lacks in words. */
export function hoursText(t: Translate, workday: WorkdayView): string {
  const { start, end } = rangeOf(workday);
  const zone = workday.referenceTimeZone;
  if (start !== null && end !== null) {
    return t(($) => $.page.workdays.days.range, {
      from: timeText(t, start, zone),
      to: timeText(t, end, zone),
    });
  }

  if (start !== null) {
    return t(($) => $.page.workdays.days.noEnd, { from: timeText(t, start, zone) });
  }

  return end === null
    ? t(($) => $.page.workdays.days.empty)
    : t(($) => $.page.workdays.days.noStart, { to: timeText(t, end, zone) });
}

/**
 * The span of a workday in a sentence (UX-021: "Jornada del lun 10 · 22:00 a 06:00 del mar 11"): "De 08:57 a 18:04", or "De 22:00 a 06:00 del
 * Martes 11/12/2026" when it ends on another date of its zone.
 */
export function spanText(t: Translate, workday: WorkdayView): string {
  const { start, end } = rangeOf(workday);
  const zone = workday.referenceTimeZone;
  if (start !== null && end !== null) {
    const endDate = localDateOf(end.occurredAt, zone);
    return endDate === workday.workdayDate
      ? t(($) => $.page.workdays.summary.range, {
          from: timeText(t, start, zone),
          to: timeText(t, end, zone),
        })
      : t(($) => $.page.workdays.summary.rangeNextDay, {
          from: timeText(t, start, zone),
          to: timeText(t, end, zone),
          day: dayText(t, endDate),
        });
  }

  if (start !== null) {
    return t(($) => $.page.workdays.summary.noEnd, { from: timeText(t, start, zone) });
  }

  return end === null
    ? t(($) => $.page.workdays.summary.noPunches)
    : t(($) => $.page.workdays.summary.noStart, { to: timeText(t, end, zone) });
}

/** A punch of the day with the corrections that touch it and the notes of the worker about it. */
export interface TimelineEntry {
  punch: WorkdayDetailPunchView;
  corrections: WorkdayCorrectionView[];
  notes: WorkdayAnnotationView[];
}

/** The day as `WorkdayTimeline` shows it: its punches in order, and the corrections of the day that touch none of them. */
export interface Timeline {
  entries: TimelineEntry[];
  others: WorkdayCorrectionView[];
}

const instantOf = (value: string) => Date.parse(value);

/**
 * The punches of a day by their time in force (then by folio, so two at the same instant keep one order), invalidated ones included: none is ever
 * left out (D18). Each takes the corrections that change it or that created it and the notes about it; a correction of the day that touches none of
 * them (an `AddPunch` not applied yet, one moved to another day) goes apart, so none is lost either.
 */
export function timelineOf(detail: WorkdayDetail): Timeline {
  const punches = [...detail.punches].sort(
    (a, b) =>
      instantOf(a.inForce.occurredAt) - instantOf(b.inForce.occurredAt) ||
      a.folio.localeCompare(b.folio),
  );
  const ids = new Set(punches.map((punch) => punch.punchId));
  const touches = (correction: WorkdayCorrectionView, punchId: string) =>
    correction.targetPunchId === punchId || correction.createdPunchId === punchId;
  return {
    entries: punches.map((punch) => ({
      punch,
      corrections: detail.corrections.filter((correction) => touches(correction, punch.punchId)),
      notes: detail.annotations.filter((note) => note.punchId === punch.punchId),
    })),
    others: detail.corrections.filter(
      (correction) =>
        !(correction.targetPunchId !== null && ids.has(correction.targetPunchId)) &&
        !(correction.createdPunchId !== null && ids.has(correction.createdPunchId)),
    ),
  };
}

/** Whether the value in force differs from the original (RN-162): in its time, in its type, or both. */
export function changeOf(punch: WorkdayDetailPunchView): { time: boolean; type: boolean } {
  return {
    time: instantOf(punch.original.occurredAt) !== instantOf(punch.inForce.occurredAt),
    type:
      punch.original.type !== punch.inForce.type ||
      punch.original.breakType !== punch.inForce.breakType,
  };
}

/** The zone a day carries (RN-003): that of its workdays, else that of its punches; `null` when it has neither. */
export function knownZoneOf(detail: WorkdayDetail): string | null {
  return (
    detail.workdays.at(0)?.referenceTimeZone ?? detail.punches.at(0)?.referenceTimeZone ?? null
  );
}

/** The zone of a day (RN-003): the one it carries (`knownZoneOf`); the one of reference of the API as the last resort. */
export function zoneOf(detail: WorkdayDetail): string {
  return knownZoneOf(detail) ?? REFERENCE_ZONE;
}

/** Whether any time the day shows is an estimate, so the page explains what "(estimada)" means. */
export function hasEstimated(detail: WorkdayDetail): boolean {
  return (
    detail.punches.some((punch) => punch.original.isEstimated || punch.inForce.isEstimated) ||
    // The proposed time is shown "(estimada)" unless the API says it is not (`proposedText`): the note goes with it.
    detail.corrections.some(
      (correction) =>
        correction.proposed.occurredAt !== null && correction.proposed.isEstimated !== false,
    ) ||
    detail.workdays.some((workday) =>
      workday.segments.some((segment) =>
        [
          segment.start,
          segment.end,
          ...segment.breaks.flatMap((item) => [item.start, item.end]),
        ].some((punch) => punch?.isEstimated === true),
      ),
    )
  );
}

/** The kinds of day of Scheduling (`DayKind`: RN-041, RN-048) that `WorkdayRecord.DayKind` keeps. */
const DAY_KINDS = ['Workday', 'NonWorkingDay', 'RestDay', 'Holiday'] as const;

/** The kind of day in words, "Otro" for one this web does not know; ", festivo" when it falls on a holiday that is not already its kind. */
export function dayKindText(
  t: Translate,
  workday: Pick<WorkdayView, 'dayKind' | 'isHoliday'>,
): string {
  const known = DAY_KINDS.find((kind) => kind === workday.dayKind);
  const kind =
    known === undefined
      ? t(($) => $.page.workdays.summary.dayKinds.unknown)
      : t(($) => $.page.workdays.summary.dayKinds[known]);
  return workday.isHoliday && known !== 'Holiday'
    ? t(($) => $.page.workdays.summary.holiday, { kind })
    : kind;
}

const PUNCH_TYPES = ['ClockIn', 'ClockOut', 'BreakStart', 'BreakEnd'] as const;
const BREAK_TYPES = ['Meal', 'Rest', 'Personal', 'Lactation', 'UncountedTravel'] as const;
const CHANNELS = ['App', 'Kiosk', 'Web', 'Correction', 'SupervisorAssisted'] as const;
const SOURCES = [
  'ServerReceipt',
  'MonotonicEstimate',
  'DeviceClockCorrected',
  'Unverifiable',
] as const;
const KINDS = [
  'AddPunch',
  'ChangeTime',
  'ChangeType',
  'InvalidatePunch',
  'ReassignWorkdayDate',
] as const;
const STATUSES = [
  'PendingEmployee',
  'PendingApproval',
  'Accepted',
  'Rejected',
  'NoResponse',
  'EmployerResolved',
  'Withdrawn',
] as const;
const EVENTS = [
  'Proposed',
  'Requested',
  'ApprovedAsIs',
  'ApprovedWithChanges',
  'Accepted',
  'Rejected',
  'CounterProposed',
  'NoResponse',
  'Withdrawn',
  'EmployerResolved',
] as const;

const isOne = <T extends string>(values: readonly T[], value: string | null): value is T =>
  value !== null && (values as readonly string[]).includes(value);

/** The type of a break in words ("Comida"); the code itself for one this web does not know. */
export function breakText(t: Translate, breakType: string): string {
  return isOne(BREAK_TYPES, breakType)
    ? t(($) => $.page.schedules.breakTypes[breakType])
    : breakType;
}

/** The type of a punch in words, with the type of its break when it has one: "Inicio de pausa (Comida)". */
export function typeText(t: Translate, value: { type: string; breakType: string | null }): string {
  const type = isOne(PUNCH_TYPES, value.type)
    ? t(($) => $.page.workdays.timeline.types[value.type as (typeof PUNCH_TYPES)[number]])
    : value.type;
  return value.breakType === null
    ? type
    : t(($) => $.page.workdays.timeline.typeWithBreak, {
        type,
        kind: breakText(t, value.breakType),
      });
}

/** How a punch arrived (UX-021 "método"). */
export function channelText(t: Translate, channel: string): string {
  return isOne(CHANNELS, channel)
    ? t(($) => $.page.workdays.timeline.channels[channel])
    : t(($) => $.page.workdays.timeline.channels.unknown);
}

/** Where the time recorded came from (07 `occurredAtSource`, RN-007). */
export function sourceText(t: Translate, source: string): string {
  return isOne(SOURCES, source)
    ? t(($) => $.page.workdays.timeline.evidence.sources[source])
    : t(($) => $.page.workdays.timeline.evidence.sources.unknown);
}

/** What a correction changes (RN-160). */
export function kindText(t: Translate, kind: string): string {
  return isOne(KINDS, kind)
    ? t(($) => $.page.workdays.timeline.correction.kinds[kind])
    : t(($) => $.page.workdays.timeline.correction.kinds.unknown);
}

/** A step of a correction (06 ENT-PunchCorrectionEvent). */
export function eventText(t: Translate, event: string): string {
  return isOne(EVENTS, event)
    ? t(($) => $.page.workdays.timeline.correction.events[event])
    : t(($) => $.page.workdays.timeline.correction.events.unknown);
}

/**
 * Where a correction stands (RN-187), as its reader reads it: "Aplicada sin tu acuerdo · en disputa" to the worker and "Aplicada sin acuerdo del
 * trabajador · en disputa" to HR (RN-164); a request of the worker that the approver turned down is "Rechazada", never "No aceptada por el trabajador".
 */
export function statusText(
  t: Translate,
  correction: Pick<WorkdayCorrectionView, 'status' | 'origin'>,
  viewer: Viewer,
): string {
  const status = correction.status;
  if (!isOne(STATUSES, status)) {
    return t(($) => $.page.workdays.timeline.correction.status.unknown);
  }

  if (status === 'Rejected' && correction.origin === 'Employee') {
    return t(($) => $.page.workdays.timeline.correction.status.RejectedRequest);
  }

  if (
    viewer === 'self' &&
    (status === 'PendingEmployee' || status === 'Rejected' || status === 'EmployerResolved')
  ) {
    return t(($) => $.page.workdays.timeline.correction.statusSelf[status]);
  }

  return t(($) => $.page.workdays.timeline.correction.status[status]);
}

/** The look of each status of a correction (09 §2.2): pending in blue, agreed as "Corregido", resolved by the employer as "En disputa". */
export function statusLook(status: string): 'pending' | 'corrected' | 'dispute' | 'invalid' {
  switch (status) {
    case 'PendingEmployee':
    case 'PendingApproval':
      return 'pending';
    case 'Accepted':
      return 'corrected';
    case 'EmployerResolved':
      return 'dispute';
    default:
      return 'invalid';
  }
}

/**
 * Who did a step (RF-MAR-013 CA1: "quién"): "ti" for the worker reading their own day, "el sistema", the name the tenant shows, or a person no longer
 * in the tenant, whose name the API no longer gives.
 */
export function actorText(t: Translate, actor: WorkdayActorView, viewer: Viewer): string {
  if (actor.kind === 'System') {
    return t(($) => $.page.workdays.timeline.actor.system);
  }

  if (viewer === 'self' && actor.role === 'AffectedEmployee') {
    return t(($) => $.page.workdays.timeline.actor.self);
  }

  return actor.displayName ?? t(($) => $.page.workdays.timeline.actor.unknown);
}

/** Who proposed or requested a correction: the worker reading a request of their own is "ti". */
export function proposerText(t: Translate, correction: WorkdayCorrectionView, viewer: Viewer) {
  return viewer === 'self' && correction.origin === 'Employee'
    ? t(($) => $.page.workdays.timeline.actor.self)
    : actorText(t, correction.proposedBy, viewer);
}

/** The date and the time of an instant in the zone of the day (05 §2.4): never the zone of the device. */
export function whenOf(instant: string, zone: string): { date: string; time: string } {
  return { date: formatDate(instant, zone), time: formatTime(instant, zone) };
}

/** What a correction proposes, in a sentence; null when it proposes nothing this web can say. */
export function proposedText(
  t: Translate,
  correction: WorkdayCorrectionView,
  zone: string,
): string | null {
  const { proposed } = correction;
  const time =
    proposed.occurredAt === null
      ? null
      : timeText(
          t,
          { occurredAt: proposed.occurredAt, isEstimated: proposed.isEstimated !== false },
          zone,
        );
  const type =
    proposed.type === null ? null : typeText(t, { type: proposed.type, breakType: null });
  if (correction.kind === 'InvalidatePunch') {
    return t(($) => $.page.workdays.timeline.correction.value.invalidate);
  }

  if (proposed.workdayDate !== null && correction.kind === 'ReassignWorkdayDate') {
    return t(($) => $.page.workdays.timeline.correction.value.date, {
      date: formatLocalDate(proposed.workdayDate),
    });
  }

  if (time !== null && type !== null) {
    return t(($) => $.page.workdays.timeline.correction.value.typeAndTime, { type, time });
  }

  if (time !== null) {
    return t(($) => $.page.workdays.timeline.correction.value.time, { time });
  }

  return type === null ? null : t(($) => $.page.workdays.timeline.correction.value.type, { type });
}

/**
 * What the API answered instead of a day or a list: not found (or out of the scope: 07 never tells which), no permission, the session that ended (any
 * 401: 09 §2.5 "Sesión vencida", as in BLK-F1-022 part 22e-1), or anything else.
 */
export function failureOf(error: ApiProblem): 'notFound' | 'forbidden' | 'sessionEnded' | 'other' {
  switch (error.status) {
    case 404:
      return 'notFound';
    case 403:
      return 'forbidden';
    case 401:
      return 'sessionEnded';
    default:
      return 'other';
  }
}

/** The dates a range asks the API for: those it shows (07: up to 31 days); null when it shows none (a month or a week still ahead). */
function paramsOf(range: DayRange): { from: string; to: string } | null {
  const to = range.shown.at(-1);
  return to === undefined ? null : { from: range.from, to };
}

/** The calculated workdays of the worker in a range (07 `GET /me/workdays`, Punch.ViewOwn): read when asked, never polled. */
export function useMyWorkdays(range: DayRange | null, enabled = true) {
  const params = range === null ? null : paramsOf(range);
  return useQuery<WorkdayPage, ApiProblem>({
    queryKey: getMeListWorkdaysQueryKey(params ?? undefined),
    queryFn: ({ signal }) => meListWorkdays(params ?? undefined, { signal }),
    enabled: enabled && params !== null,
  });
}

/**
 * The first day of the week of the tenant for the worker (`week_start_day` of the regulatory catalog, RN-006: never a constant): 07 `GET /me/summary`
 * says it in `weekStart` by week, so the summary of today by week tells it, as `useWeekStart` of the reports does for HR with a report. Read once.
 * SUPUESTO: the one in force today serves every week of the history, as in UX-055; the summary of each week still counts by its own (part 27b-2).
 */
export function useMyWeekStart(enabled: boolean, today: string) {
  const params: MeGetSummaryParams = { granularity: 'week', from: today, to: today };
  return useQuery<number | null, ApiProblem>({
    queryKey: [...getMeGetSummaryQueryKey(params), 'weekStart'],
    queryFn: async ({ signal }) => isoWeekStart((await meGetSummary(params, { signal })).weekStart),
    enabled,
    staleTime: Infinity,
  });
}

/**
 * The summary of the worker for the days a range shows (07 `GET /me/summary`, Report.View over themselves; part 27b-2): by week for a week, by month
 * for a month, from its first day to today at most (a day still ahead has nothing to count). Read when asked, never polled.
 */
export function useMySummary(
  range: DayRange | null,
  granularity: 'week' | 'month',
  enabled: boolean,
) {
  const shown = range === null ? null : paramsOf(range);
  const params: MeGetSummaryParams | undefined =
    shown === null ? undefined : { granularity, ...shown };
  return useQuery<MySummaryView, ApiProblem>({
    queryKey: getMeGetSummaryQueryKey(params),
    queryFn: ({ signal }) => meGetSummary(params, { signal }),
    enabled: enabled && params !== undefined,
  });
}

/** A count of a metric of 07 (`met/v1`: the numerator of a count is the count itself); null when the API has no source for it, never 0. */
export function countOfMetric(metric: ReportMetricView | null): number | null {
  return metric === null ? null : countOf(metric.numerator);
}

/** The minutes of a sum of hours of 07 (MET-017, MET-018: the numerator is in minutes); null when the API has no source for it, never 0. */
export const minutesOfMetric = countOfMetric;

/** A difference of minutes as 09 §2.5 writes a duration, with its sign: "+1 h 10 min", "−7 h 50 min", "0 min". */
export function signedDuration(minutes: number): string {
  const text = formatDuration(Math.abs(minutes));
  if (minutes < 0) {
    return `−${text}`;
  }

  return minutes > 0 ? `+${text}` : text;
}

/** A day of the worker (07 `GET /me/workdays/{workdayDate}`); a date that is no date is not asked for. */
export function useMyWorkday(date: string | null) {
  return useQuery<WorkdayDetail, ApiProblem>({
    queryKey: getMeGetWorkdayQueryKey(date ?? ''),
    queryFn: ({ signal }) => meGetWorkday(date ?? '', { signal }),
    enabled: date !== null,
  });
}

/** The calculated workdays of a worker in a range (07 `GET /employees/{employeeId}/workdays`, Punch.View): the API keeps to the scope. */
export function useEmployeeWorkdays(employeeId: string, range: DayRange | null) {
  const params = range === null ? null : paramsOf(range);
  return useQuery<WorkdayPage, ApiProblem>({
    queryKey: getEmployeesListWorkdaysQueryKey(employeeId, params ?? undefined),
    queryFn: ({ signal }) => employeesListWorkdays(employeeId, params ?? undefined, { signal }),
    enabled: params !== null,
  });
}

/** A day of a worker (07 `GET /employees/{employeeId}/workdays/{workdayDate}`): 404 out of the scope too, never telling which. */
export function useEmployeeWorkday(employeeId: string, date: string | null) {
  return useQuery<WorkdayDetail, ApiProblem>({
    queryKey: getEmployeesGetWorkdayQueryKey(employeeId, date ?? ''),
    queryFn: ({ signal }) => employeesGetWorkday(employeeId, date ?? '', { signal }),
    enabled: date !== null,
  });
}
