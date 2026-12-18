import type {
  ApiProblem,
  CorrectionProposalRequest,
  CorrectionSimulationRequest,
  PunchValueView,
  WorkdayCorrectionView,
  WorkdayDetail,
  WorkdayDetailPunchView,
} from '@jornada/api-client';
import { formatTime } from '@jornada/i18n';
import { addDays, localDateOf } from '@jornada/ui-web';
import { offsetAt } from '../audit/auditLog';
import { actionFailure, type ActionFailure } from './corrections';

/** The kinds of 07 `CorrectionKind`, in the order of the sheet of UX-055. */
export const KINDS = [
  'AddPunch',
  'ChangeTime',
  'ChangeType',
  'InvalidatePunch',
  'ReassignWorkdayDate',
] as const;

export type Kind = (typeof KINDS)[number];

export const isKind = (value: string): value is Kind =>
  (KINDS as readonly string[]).includes(value);

/** The types of a punch a proposal may give (07 `ProposedValues.punchType`). */
export const PUNCH_TYPES = ['ClockIn', 'BreakStart', 'BreakEnd', 'ClockOut'] as const;

/** What each kind asks for (RN-160; 07 refuses a value the kind does not use). */
export function needsOf(kind: string): {
  punch: boolean;
  type: boolean;
  time: boolean;
  date: boolean;
} {
  return {
    punch: kind !== 'AddPunch' && kind !== '',
    type: kind === 'AddPunch' || kind === 'ChangeType',
    time: kind === 'AddPunch' || kind === 'ChangeTime',
    date: kind === 'ReassignWorkdayDate',
  };
}

/** The values of the sheet: the time as the wall clock of the zone of the workday says it, its date among the three around the workday. */
export interface ProposalValues {
  kind: string;
  punchId: string;
  punchType: string;
  date: string;
  time: string;
  workdayDate: string;
  reasonCode: string;
  reasonText: string;
}

/** The dates a proposed time may fall on (07: the day of the workday, the one before or the one after). */
export const datesAround = (date: string): string[] => [addDays(date, -1), date, addDays(date, 1)];

const CLOCK = /^([01]\d|2[0-3]):([0-5]\d)$/;
const DATE = /^(\d{4})-(\d{2})-(\d{2})$/;

/**
 * The instant of a wall time in an IANA zone, as 07 takes it (UTC with milliseconds), never through the zone of the browser: the wall clock minus the
 * offset of the zone then (`offsetAt`, from `Intl`), checked once more at that instant. Null for a time that is not one, or one the clock of the zone
 * skips (the change to summer time of a border zone).
 */
export function wallInstant(date: string, time: string, zone: string): string | null {
  const clock = CLOCK.exec(time);
  const day = DATE.exec(date);
  if (clock === null || day === null) {
    return null;
  }

  const wall = Date.UTC(
    Number(day[1]),
    Number(day[2]) - 1,
    Number(day[3]),
    Number(clock[1]),
    Number(clock[2]),
  );
  const first = wall - offsetAt(wall, zone);
  const instant = new Date(wall - offsetAt(first, zone)).toISOString();
  return localDateOf(instant, zone) === date && formatTime(instant, zone) === time ? instant : null;
}

/** The wall date and time of an instant in a zone, as the sheet shows them. */
export const wallOf = (instant: string, zone: string) => ({
  date: localDateOf(instant, zone),
  time: formatTime(instant, zone),
});

/** The body of 07 `POST /corrections` from the sheet: only the values the kind uses, the others null (07 refuses them). */
export function proposalBody(
  values: ProposalValues,
  target: { employeeId: string; workdayDate: string; zone: string },
): CorrectionProposalRequest {
  const needs = needsOf(values.kind);
  return {
    employeeId: target.employeeId,
    workdayDate: target.workdayDate,
    kind: values.kind,
    targetPunchId: needs.punch ? values.punchId : null,
    proposed: {
      punchType: needs.type ? values.punchType : null,
      occurredAt: needs.time ? wallInstant(values.date, values.time, target.zone) : null,
      workdayDate: needs.date ? values.workdayDate : null,
    },
    reasonCode: values.reasonCode,
    reasonText: values.reasonText.trim(),
  };
}

/** The body of 07 `POST /corrections/simulate` of a proposal: the same change without its reason. */
export const simulationOf = (body: CorrectionProposalRequest): CorrectionSimulationRequest => ({
  employeeId: body.employeeId,
  workdayDate: body.workdayDate,
  kind: body.kind,
  targetPunchId: body.targetPunchId,
  proposed: body.proposed,
});

/** The punches a proposal may change: every one of the day but the invalidated ones (07: 409 `InvalidStateTransition`), in the order of their time. */
export function correctablePunches(detail: WorkdayDetail): WorkdayDetailPunchView[] {
  return detail.punches
    .filter((punch) => punch.status !== 'Invalidated')
    .sort((a, b) => Date.parse(a.inForce.occurredAt) - Date.parse(b.inForce.occurredAt));
}

const OPEN = ['PendingEmployee', 'PendingApproval'];

/** Whether a punch has a correction that still waits (09 UX-055: one is not proposed over it; 07 replaces it only for whoever may withdraw it). */
export const hasOpenCorrection = (detail: WorkdayDetail, punchId: string) =>
  detail.corrections.some(
    (correction) => correction.targetPunchId === punchId && OPEN.includes(correction.status),
  );

/**
 * "Nueva propuesta" (09 UX-072, RN-164): the sheet prefilled with the correction it replaces, and with the time of the worker when they gave one (their
 * counterproposal: the request of the worker linked to it, the latest one). The reason is written again: it is the one of the new proposal. Null when
 * the day does not hold that correction.
 */
export function prefillOf(
  detail: WorkdayDetail,
  replaces: string,
  zone: string,
): { values: Partial<ProposalValues>; fromWorker: boolean } | null {
  const replaced = detail.corrections.find((correction) => correction.correctionId === replaces);
  if (replaced === undefined) {
    return null;
  }

  const counter = detail.corrections
    .filter(
      (correction: WorkdayCorrectionView) =>
        correction.parentCorrectionId === replaces && correction.origin === 'Employee',
    )
    .at(-1);
  const source = counter ?? replaced;
  const at = source.proposed.occurredAt;
  return {
    values: {
      kind: replaced.kind,
      punchId: replaced.targetPunchId ?? '',
      punchType: source.proposed.type ?? '',
      ...(at === null ? {} : wallOf(at, zone)),
      workdayDate: source.proposed.workdayDate ?? '',
    },
    fromWorker: counter !== undefined,
  };
}

/** A value of a punch of the day as `proposedText` of `corrections.ts` reads it. */
export const punchValueOf = (punch: WorkdayDetailPunchView): PunchValueView => ({
  punchType: punch.inForce.type,
  occurredAt: punch.inForce.occurredAt,
  referenceTime: punch.inForce.referenceTime,
});

/** Why a proposal, a response or a simulation was not done: those of the actions of HR and those of 07 `POST /corrections`. */
export type ProposalFailure = ActionFailure | 'alreadyOpen' | 'sequence' | 'changed' | 'window';

/** The failure of an answer of 07 to `POST /corrections`, its simulation, `accept` or `reject`. */
export function proposalFailure(error: ApiProblem): ProposalFailure {
  switch (error.code) {
    case 'CorrectionAlreadyOpen':
      return 'alreadyOpen';
    case 'CorrectionInvalidSequence':
      return 'sequence';
    case 'CorrectionContentMismatch':
      return 'changed';
    case 'CorrectionWindowExpired':
      return 'window';
    default:
      return actionFailure(error);
  }
}

/** Whether the same body goes again with its key: the answer was lost, or the first request still runs or the punch was busy (07 §1.4). */
export const retriesSame = (failure: ProposalFailure) =>
  failure === 'offline' || failure === 'serverError' || failure === 'running' || failure === 'busy';

/** Whether a failure shows its support code: one the page cannot explain. */
export const showsCode = (failure: ProposalFailure) =>
  failure === 'failed' || failure === 'serverError';

/**
 * The whole days left to answer (RN-163: the term ends with the last natural day in the zone of the workday): 0 on its last day, negative once it ended.
 */
export function daysLeft(responseDueAt: string, now: number, zone: string): number {
  const due = localDateOf(responseDueAt, zone);
  const today = localDateOf(new Date(now).toISOString(), zone);
  return Math.round(
    (Date.parse(`${due}T00:00:00Z`) - Date.parse(`${today}T00:00:00Z`)) / 86_400_000,
  );
}
