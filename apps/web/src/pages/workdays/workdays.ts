import {
  employeesGetWorkday,
  employeesListWorkdays,
  getEmployeesGetWorkdayQueryKey,
  getEmployeesListWorkdaysQueryKey,
  getMeGetWorkdayQueryKey,
  getMeListWorkdaysQueryKey,
  meGetWorkday,
  meListWorkdays,
  type ApiProblem,
  type WorkdayActorView,
  type WorkdayAnnotationView,
  type WorkdayCorrectionView,
  type WorkdayDetail,
  type WorkdayDetailPunchView,
  type WorkdayPage,
  type WorkdayPunchView,
  type WorkdayView,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { useQuery } from '@tanstack/react-query';
import { addDays, addMonths, formatLocalDate, localDateOf, startOfWeek } from '@jornada/ui-web';
import type { useTranslation } from 'react-i18next';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { countOf } from '../home/dashboard';
import { validDate } from '../reports/reports';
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

/** The zone of a day (RN-003): that of its workdays, else that of its punches; the one of reference of the API as the last resort. */
export function zoneOf(detail: WorkdayDetail): string {
  return (
    detail.workdays.at(0)?.referenceTimeZone ??
    detail.punches.at(0)?.referenceTimeZone ??
    REFERENCE_ZONE
  );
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

/** What the API answered instead of a day or a list: not found (or out of the scope: 07 never tells which), no permission, or anything else. */
export function failureOf(error: ApiProblem): 'notFound' | 'forbidden' | 'other' {
  if (error.status === 404) {
    return 'notFound';
  }

  return error.status === 403 ? 'forbidden' : 'other';
}

/** The dates a range asks the API for: those it shows (07: up to 31 days); null when it shows none (a month or a week still ahead). */
function paramsOf(range: DayRange): { from: string; to: string } | null {
  const to = range.shown.at(-1);
  return to === undefined ? null : { from: range.from, to };
}

/** The calculated workdays of the worker in a range (07 `GET /me/workdays`, Punch.ViewOwn): read when asked, never polled. */
export function useMyWorkdays(range: DayRange) {
  const params = paramsOf(range);
  return useQuery<WorkdayPage, ApiProblem>({
    queryKey: getMeListWorkdaysQueryKey(params ?? undefined),
    queryFn: ({ signal }) => meListWorkdays(params ?? undefined, { signal }),
    enabled: params !== null,
  });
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
