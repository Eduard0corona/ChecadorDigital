import type {
  ApiProblem,
  TimesheetDayView,
  TimesheetDetail,
  TimesheetDocumentView,
  TimesheetPunchView,
  TimesheetWorkdayView,
} from '@jornada/api-client';
import { addDays } from '@jornada/ui-web';
import { mayHaveArrived, sameKeyConflict } from '../../app/idempotency';
import { offsetAt } from '../audit/auditLog';
import { countOf } from '../home/dashboard';

/** The list of the weekly summaries of the worker (09 §3.2 `[WT]`; BLK-F1-028 part 28g-1). */
export const MY_TIMESHEETS_PATH = '/mi/semana';

/** UX-024, one version of the weekly summary of the worker (09 §3.2 `/mi/semana/{id}`): its id only in the address (SEC-047). */
export const myTimesheetPath = (timesheetId: string) =>
  `${MY_TIMESHEETS_PATH}/${encodeURIComponent(timesheetId)}`;

/** The permission the API reads the summaries of the worker with (07 GET /me/timesheets, column S; `PA-028-33`). */
export const TIMESHEET_VIEW_PERMISSION = 'Timesheet.View';

/** The permission the API answers them with (07 POST /me/timesheets/{id}/acknowledge and /object, only EMP in the matrix). */
export const TIMESHEET_RESPOND_PERMISSION = 'Timesheet.RespondOwn';

/** The statuses of a version (RN-188), in the words of the page; any other is "other". */
export const TIMESHEET_STATUSES = [
  'Pending',
  'Acknowledged',
  'Objected',
  'NoResponse',
  'Superseded',
] as const;

export type TimesheetStatus = (typeof TIMESHEET_STATUSES)[number];

export const knownStatus = (status: string): TimesheetStatus | null =>
  TIMESHEET_STATUSES.find((each) => each === status) ?? null;

/** The last date of a week (RN-006: the seven dates from its first day, which the API gives). */
export const weekEndOf = (weekStart: string) => addDays(weekStart, 6);

/** The seven dates of the week of a version, in order, as the API gives them (never computed from the browser). */
export const datesOf = (content: TimesheetDocumentView): string[] =>
  content.days.map((day) => day.date);

/** Every punch of a date, of every workday of it (RN-005: a double shift). */
export const punchesOfDay = (day: TimesheetDayView): TimesheetPunchView[] =>
  day.workdays.flatMap((workday) => workday.punches);

/** A date the worker has no punch on: "Sin registro" (D63), never an absence the summary does not calculate. */
export const hasNoRecord = (day: TimesheetDayView) => punchesOfDay(day).length === 0;

/** Minutes of the document (an integer that may arrive as text); 0 when unreadable. */
const minutes = (value: number | string) => countOf(value) ?? 0;

/** The totals of the week (UX-024 item 2): the sum of each count of its workdays. */
export function totalsOf(content: TimesheetDocumentView): {
  effective: number;
  scheduled: number;
  provisional: number;
  disputed: number;
} {
  const workdays = content.days.flatMap((day) => day.workdays);
  const sum = (pick: (workday: TimesheetWorkdayView) => number | string) =>
    workdays.reduce((total, workday) => total + minutes(pick(workday)), 0);
  return {
    effective: sum((workday) => workday.effectiveMinutes),
    scheduled: sum((workday) => workday.scheduledMinutes),
    provisional: sum((workday) => workday.provisionalMinutes),
    disputed: sum((workday) => workday.disputedMinutes),
  };
}

/** The punches of the week under review (RN-180), which UX-024 announces: "Incluye 1 registro en revisión". */
export const underReviewCount = (content: TimesheetDocumentView) =>
  content.days.flatMap(punchesOfDay).filter((punch) => punch.status === 'UnderReview').length;

/** The corrections of the week applied without the agreement of the worker (RN-164, D14): "Incluye 1 cambio en disputa". */
export const disputedCount = (content: TimesheetDocumentView) =>
  content.days
    .flatMap((day) => day.corrections)
    .filter((correction) => correction.status === 'EmployerResolved').length;

/** Whether any time of the week is an estimate (RN-007, D50): the page then says that it is not certified. */
export const hasEstimated = (content: TimesheetDocumentView) =>
  content.days.flatMap(punchesOfDay).some((punch) => punch.isEstimated);

/** The first entry and the last exit of a workday, by time; null where it lacks them (RN-025: no hour is estimated for a missing one). */
export function rangeOf(workday: TimesheetWorkdayView): {
  start: TimesheetPunchView | null;
  end: TimesheetPunchView | null;
} {
  const ordered = [...workday.punches].sort(
    (a, b) => Date.parse(a.occurredAt) - Date.parse(b.occurredAt),
  );
  const first = ordered.at(0);
  const last = ordered.at(-1);
  return {
    start: first?.type === 'ClockIn' ? first : null,
    end: last?.type === 'ClockOut' ? last : null,
  };
}

/** Whether a version is replaced by a newer one (RN-188 `Superseded`, or the API names the one that replaced it). */
export const isSuperseded = (detail: TimesheetDetail) =>
  detail.status === 'Superseded' || detail.supersededById !== null;

/** Whether the term of a version is still open at `now`: its `responseDueAt` is its last instant (5 natural days from the delivery, D37). */
export const isOpen = (detail: Pick<TimesheetDetail, 'responseDueAt'>, now: number) =>
  now <= Date.parse(detail.responseDueAt);

/**
 * The status a version is shown with (D14, review `5078058012` of #580): a `Pending` past its last instant is `NoResponse` ("Sin respuesta"), also
 * before `TimesheetDeadlineJob` writes it, as `State` says; by instants only, never by dates of a zone. Any other status as the API gives it.
 */
export const shownStatus = (
  detail: Pick<TimesheetDetail, 'status' | 'responseDueAt'>,
  now: number,
): string => (detail.status === 'Pending' && !isOpen(detail, now) ? 'NoResponse' : detail.status);

/**
 * Whether the worker may answer this version here: still `Pending`, not replaced, within its term, and with the permission the API answers with. The
 * API decides anyway (RN-188: `409 TimesheetContentMismatch`, `422 InvalidStateTransition`); this only keeps the buttons away from what it refuses.
 */
export const answerable = (detail: TimesheetDetail, now: number, permissions: readonly string[]) =>
  detail.status === 'Pending' &&
  !isSuperseded(detail) &&
  isOpen(detail, now) &&
  permissions.includes(TIMESHEET_RESPOND_PERMISSION);

/** Why an answer was not recorded, or that it was (`applied`: the first request of the key was done and its answer lost). */
export type AnswerFailure =
  | 'offline'
  | 'serverError'
  | 'running'
  | 'busy'
  | 'applied'
  | 'changed'
  | 'state'
  | 'session'
  | 'forbidden'
  | 'gone'
  | 'invalid'
  | 'failed';

/**
 * The failure of an answer of 07 to `POST /me/timesheets/{id}/acknowledge` or `/object` (28e-1, §6): no usable answer or a 5xx (it may have been
 * recorded); 409 `Conflict` of the same `Idempotency-Key`, still running with `Retry-After` or done without it (07 §1.4, `sameKeyConflict`); 409
 * `TimesheetBusy` (the lock of the week, nothing written, `PA-028-32`); 409 `TimesheetContentMismatch` (replaced or another hash); 422
 * `InvalidStateTransition` (already answered or out of term, `PA-028-30`); 401 (the session ended); 403; 404; 400; anything else.
 */
export function answerFailure(error: ApiProblem): AnswerFailure {
  if (mayHaveArrived(error)) {
    return error.isNetworkError ? 'offline' : 'serverError';
  }

  const conflict = sameKeyConflict(error);
  if (conflict !== null) {
    return conflict;
  }

  switch (error.code) {
    case 'TimesheetBusy':
      return 'busy';
    case 'TimesheetContentMismatch':
      return 'changed';
    case 'InvalidStateTransition':
      return 'state';
    default:
      break;
  }

  switch (error.status) {
    case 401:
      return 'session';
    case 403:
      return 'forbidden';
    case 404:
      return 'gone';
    case 400:
      return 'invalid';
    default:
      return 'failed';
  }
}

/**
 * Whether the outcome of an answer is in doubt, so its body and its key stay frozen and only the same answer goes again: no usable answer, a 5xx, the
 * first request of the key still running, or the lock of the week (nothing written, and the same key answers once it is free, 28e-1).
 */
export const inDoubt = (failure: AnswerFailure) =>
  failure === 'offline' || failure === 'serverError' || failure === 'running' || failure === 'busy';

/** Whether a failure shows its support code: one the page cannot explain. */
export const showsCode = (failure: AnswerFailure) =>
  failure === 'failed' || failure === 'serverError';

/**
 * The UTC offset of an instant in a zone, "UTC−06:00" (with the minus sign of 09 §2.5), so a time shown in the display zone is an unambiguous instant
 * also across a change of the clock or of zone (`PA-028-57`).
 */
export function offsetText(instant: string, zone: string): string {
  const minutes = Math.round(offsetAt(Date.parse(instant), zone) / 60_000);
  const sign = minutes < 0 ? '−' : '+';
  const hours = String(Math.floor(Math.abs(minutes) / 60)).padStart(2, '0');
  const rest = String(Math.abs(minutes) % 60).padStart(2, '0');
  return `UTC${sign}${hours}:${rest}`;
}

/**
 * The zone the page shows the instants of a version in (`PA-028-57`): only a zone of display, never "the zone of that week", which the version does
 * not keep. Taken from the last workday `GET /me/workdays` gives for the week (`workdays`), or the zone of reference (`reference`) when there is none,
 * the read failed or the session cannot read its workdays. Chosen once when the version is presented and kept while the page shows it.
 */
export interface DisplayZone {
  zone: string;
  source: 'workdays' | 'reference';
}

/** The display zone from the workdays read for the week (their zone, RN-003), or the zone of reference without one. */
export function displayZoneOf(
  items: readonly { referenceTimeZone: string }[] | undefined,
  reference: string,
): DisplayZone {
  const last = items?.at(-1)?.referenceTimeZone;
  return last === undefined
    ? { zone: reference, source: 'reference' }
    : { zone: last, source: 'workdays' };
}

/** One answer as it goes to the API, with everything that makes it one operation: the version, its kind, its body and its key (07 §1.4). */
export type AnswerAttempt =
  | { version: string; kind: 'acknowledge'; key: string; body: { contentSha256: string } }
  | {
      version: string;
      kind: 'object';
      key: string;
      body: { contentSha256: string; days: { date: string }[] };
    };

/**
 * Whether a press may send `next` while `frozen` is in doubt: only the very same answer again (its version, its kind, its body and its key), never
 * the contrary one nor another body (MINOR `5077623827` of #580).
 */
export const mayResend = (frozen: AnswerAttempt | null, kind: AnswerAttempt['kind']) =>
  frozen === null || frozen.kind === kind;
