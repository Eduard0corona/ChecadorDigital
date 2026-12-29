import type { TimesheetProgressCounts } from '@jornada/api-client';
import { addDays, startOfWeek } from '@jornada/ui-web';
import { countOf } from '../home/dashboard';

/** The conformity view for HR and managers (no UX id yet, PA-028-60), the conformity of a week (BLK-F1-028 part 28g-2a): its place in "Asistencia" (09 §3.5). */
export const TIMESHEET_PROGRESS_PATH = '/asistencia/resumenes-semanales';

/** The permission the API reads the progress with (07 GET /timesheets, Timesheet.View: MGR over the team, HR, ADM, PAY and AUD), held over others. */
export const TIMESHEET_PROGRESS_PERMISSION = 'Timesheet.View';

/** The effective statuses of 07 `GET /timesheets` (MET-046) a list may be filtered by: `status` filters the items, never the counts. */
export const PROGRESS_STATUSES = ['Pending', 'Acknowledged', 'Objected', 'NoResponse'] as const;

export type ProgressStatus = (typeof PROGRESS_STATUSES)[number];

export const progressStatusOf = (status: string): ProgressStatus | null =>
  PROGRESS_STATUSES.find((each) => each === status) ?? null;

/**
 * The week the page opens on (`SUPUESTO` of 28g-2a): the last one that has ended, since a summary is issued after its week closes (D37); the first day
 * of the week of the tenant (RN-006), never a constant.
 */
export const lastClosedWeek = (today: string, weekStartDay: number) =>
  addDays(startOfWeek(today, weekStartDay), -7);

/** The counts of MET-046 as numbers (an integer that may arrive as text); null for one that is not a count, never 0. */
export function countsOf(
  counts: TimesheetProgressCounts,
): Record<keyof TimesheetProgressCounts, number | null> {
  return {
    issued: countOf(counts.issued),
    pending: countOf(counts.pending),
    acknowledged: countOf(counts.acknowledged),
    objected: countOf(counts.objected),
    noResponse: countOf(counts.noResponse),
    closed: countOf(counts.closed),
    acknowledgedAnyVersion: countOf(counts.acknowledgedAnyVersion),
    objectedDates: countOf(counts.objectedDates),
  };
}

/**
 * A rate of MET-046 over the summaries answered or expired (`closed`, its denominator `G`), as a fraction, which 07 leaves to whoever shows it (nothing
 * is rounded until it is written, `formatRate`); null over an empty base or an unreadable count, never 0 % (D14: no answer is never agreement).
 */
export function rateOf(count: number | null, closed: number | null): number | null {
  return count === null || closed === null || closed <= 0 ? null : count / closed;
}
