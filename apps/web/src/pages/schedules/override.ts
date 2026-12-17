import { isoWeekday } from '@jornada/ui-web';
import { DAYS, type DayCode } from './definition';
import { isDate, readPositions, type RotationPosition } from './rotation';

/** The section of the changes of shift by date of Horarios (UX-095; BLK-F2-003 part 3m-2). */
export const OVERRIDES = '/configuracion/horarios/cambios';

/** The page of a new change of shift. */
export const NEW_OVERRIDE = `${OVERRIDES}/nuevo`;

/** Who reads the changes of a worker, and who makes them (07 GET/POST /employees/{employeeId}/shift-overrides; matrix version 9 of part 3f). */
export const OVERRIDE_VIEW = 'ShiftOverride.View';
export const OVERRIDE_MANAGE = 'ShiftOverride.Manage';

/** The longest reason (06 ENT-ShiftOverride `Reason` nvc(200); `OverrideRules.ReasonMaxLength`). */
export const REASON_MAX = 200;

/** The first and the last year of a date the API reads (`ScheduleRules.Date`: "entre 1900 y 9998"). */
const FIRST_YEAR = 1900;
const LAST_YEAR = 9998;

/** A control character (`char.IsControl` of .NET, which the API refuses in a reason): C0, DEL and C1. */
// eslint-disable-next-line no-control-regex -- the control characters are what the expression finds.
const CONTROL = /[\u0000-\u001f\u007f-\u009f]/;

/** A worker chosen in the search: their id and how the page names them (name and number, never the CURP, RFC or NSS). */
export interface OverrideWorker {
  id: string;
  label: string;
}

/** Whether a text is a day the API takes for a change (`YYYY-MM-DD` that exists, from 1900 to 9998). */
export function isWorkdayDate(text: string): boolean {
  if (!isDate(text)) {
    return false;
  }

  const year = Number(text.slice(0, 4));
  return year >= FIRST_YEAR && year <= LAST_YEAR;
}

/**
 * Whether a reason, as written, is one the API takes once trimmed, which is how the form sends it (`OverrideRules.Errors`): none (an empty one is
 * omitted), or 1 to 200 characters without control characters (a line break, a tab).
 */
export function isReason(text: string): boolean {
  const trimmed = text.trim();
  return trimmed === '' || (trimmed.length <= REASON_MAX && !CONTROL.test(trimmed));
}

/** The day of the week of a date (`Mon` … `Sun`), counted in UTC so no zone of the device moves it. */
export function dayOf(date: string): DayCode {
  const day = DAYS[isoWeekday(date) - 1];
  if (day === undefined) {
    throw new RangeError(`"${date}" has no day of the week.`);
  }

  return day;
}

/**
 * What a change schedules on its day as the API gives it (`definition`, a JSON element): `"Rest"` or `{"workScheduleVersionId","day"}`, the shape of a
 * position of a rotation (`SUPUESTO` 61 of the block); `null` when it has another shape, which the page shows as unreadable instead of guessing.
 */
export function readOverrideDefinition(value: unknown): RotationPosition | null {
  return readPositions([value])?.[0] ?? null;
}

/** Where an error of the API on a new change goes in its form (07 §1.3: `errors` by path; `OverrideRules` of part 3f). */
export type OverrideErrorPlace =
  | { field: 'workdayDate' | 'reason' | 'designation' }
  | { field: 'shift'; dayOfVersion: boolean }
  | { group: 'warnings' | 'general' };

/**
 * The place of a path of an error of the API: the day (`workdayDate`), the shift or rest (`definition` and its members; `definition.day` says that the
 * version does not work that day of the week), the designation of the holiday (`isHolidayWorkDesignation`), the reason, the warnings of RN-047
 * (`acceptWarnings`) apart, and the rest (`body`, a field this web does not send) in general.
 */
export function placeOfOverrideError(path: string): OverrideErrorPlace {
  switch (path) {
    case 'workdayDate':
    case 'reason':
      return { field: path };
    case 'isHolidayWorkDesignation':
      return { field: 'designation' };
    case 'acceptWarnings':
      return { group: 'warnings' };
    case 'definition.day':
      return { field: 'shift', dayOfVersion: true };
    default:
      return path === 'definition' || path.startsWith('definition.')
        ? { field: 'shift', dayOfVersion: false }
        : { group: 'general' };
  }
}

/** What the form of a new change leaves to the list: the worker, and the day it saved for the message of the list. */
export interface OverrideState {
  worker: OverrideWorker;
  savedDate?: string;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

/** The worker and the day saved of the state of a navigation, or `null` when the state is about something else. */
export function overrideStateOf(state: unknown): OverrideState | null {
  const worker = isRecord(state) ? state.overrideWorker : undefined;
  if (!isRecord(worker) || typeof worker.id !== 'string' || typeof worker.label !== 'string') {
    return null;
  }

  const savedDate = isRecord(state) ? state.savedOverride : undefined;
  return typeof savedDate === 'string' && isDate(savedDate)
    ? { worker: { id: worker.id, label: worker.label }, savedDate }
    : { worker: { id: worker.id, label: worker.label } };
}

/** The state of a navigation that carries a worker, and the day saved when there is one. */
export function overrideState(
  worker: OverrideWorker,
  savedDate?: string,
): { overrideWorker: OverrideWorker; savedOverride?: string } {
  return savedDate === undefined
    ? { overrideWorker: worker }
    : { overrideWorker: worker, savedOverride: savedDate };
}
