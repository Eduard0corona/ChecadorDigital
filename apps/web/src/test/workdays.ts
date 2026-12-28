import type {
  WorkdayActorView,
  WorkdayCorrectionView,
  WorkdayDetail,
  WorkdayDetailPunchView,
  WorkdayPunchValueView,
  WorkdayPunchView,
  WorkdaySegmentView,
  WorkdayView,
} from '@jornada/api-client';

/**
 * A day of a worker as 07 answers it (22a-2), for the tests of UX-021, UX-055 and `WorkdayTimeline`: Thursday 10-dic-2026 in Mexico City (UTC-6).
 * Entry 08:57 observed by the server; the meal break from 14:00 (captured offline: estimated) to 14:45 with a note of the worker; the exit recorded
 * at 18:00 and moved to 19:00 by a correction of her manager that she did not accept and HR applied (RN-164: in dispute); and a punch the manager
 * proposes to add that she has not answered yet.
 */
export const ZONE = 'America/Mexico_City';
export const DAY = '2026-12-10';
export const EMPLOYEE = '0190a000-0000-7000-8000-000000000201';

const punchId = (n: number) => `0190a000-0000-7000-8000-0000000003${String(n).padStart(2, '0')}`;
export const ENTRY = punchId(1);
export const BREAK_START = punchId(2);
export const BREAK_END = punchId(3);
export const EXIT = punchId(4);
export const DISPUTED = '0190a000-0000-7000-8000-000000000401';
export const PENDING = '0190a000-0000-7000-8000-000000000402';

const value = (
  type: string,
  occurredAt: string,
  overrides: Partial<WorkdayPunchValueView> = {},
): WorkdayPunchValueView => ({
  type,
  breakType: null,
  occurredAt,
  referenceTime: occurredAt,
  timeEvidenceStatus: 'ServerObserved',
  isEstimated: false,
  ...overrides,
});

const punch = (
  id: string,
  folio: string,
  original: WorkdayPunchValueView,
  overrides: Partial<WorkdayDetailPunchView> = {},
): WorkdayDetailPunchView => ({
  punchId: id,
  folio,
  channel: 'App',
  original,
  inForce: original,
  occurredAtSource: 'ServerReceipt',
  timeBound: { notBefore: null, notAfter: original.occurredAt },
  captureTime: original.occurredAt,
  captureTimeZone: ZONE,
  referenceTimeZone: ZONE,
  status: 'Valid',
  isCorrected: false,
  isDisputed: false,
  ...overrides,
});

const meal = { breakType: 'Meal' };
const exitOriginal = value('ClockOut', '2026-12-11T00:00:00Z');
const exitInForce = value('ClockOut', '2026-12-11T01:00:00Z', {
  timeEvidenceStatus: 'UnanchoredEstimate',
  isEstimated: true,
});

/** The punches as the API orders them (by their time in force); the tests shuffle them to see the timeline order them again. */
export const punches = (): WorkdayDetailPunchView[] => [
  punch(ENTRY, 'MX-000101', value('ClockIn', '2026-12-10T14:57:00Z')),
  punch(
    BREAK_START,
    'MX-000102',
    value('BreakStart', '2026-12-10T20:00:00Z', {
      ...meal,
      timeEvidenceStatus: 'AnchoredEstimate',
      isEstimated: true,
    }),
    { channel: 'Kiosk', occurredAtSource: 'MonotonicEstimate' },
  ),
  punch(BREAK_END, 'MX-000103', value('BreakEnd', '2026-12-10T20:45:00Z', meal), {
    channel: 'Kiosk',
  }),
  punch(EXIT, 'MX-000104', exitOriginal, {
    inForce: exitInForce,
    isCorrected: true,
    isDisputed: true,
  }),
];

/** One punch of the day by its id. */
export function punchOf(id: string): WorkdayDetailPunchView {
  const found = punches().find((punch) => punch.punchId === id);
  if (found === undefined) {
    throw new Error(`The day has no punch ${id}.`);
  }

  return found;
}

const actor = (role: string, displayName: string | null, kind = 'User'): WorkdayActorView => ({
  kind,
  role,
  displayName,
});

/** The exit moved from 18:00 to 19:00: proposed by her manager, not accepted by her, applied by HR (RN-164). */
export const disputed = (): WorkdayCorrectionView => ({
  correctionId: DISPUTED,
  workdayDate: DAY,
  kind: 'ChangeTime',
  origin: 'Manager',
  status: 'EmployerResolved',
  targetPunchId: EXIT,
  createdPunchId: null,
  parentCorrectionId: null,
  proposed: {
    type: null,
    occurredAt: '2026-12-11T01:00:00Z',
    referenceTime: '2026-12-11T01:00:00Z',
    timeEvidenceStatus: 'UnanchoredEstimate',
    isEstimated: true,
    workdayDate: null,
  },
  proposedBy: actor('Proposer', 'Marta Gómez'),
  proposedAt: '2026-12-11T15:00:00Z',
  statusChangedAt: '2026-12-14T17:10:00Z',
  responseDueAt: null,
  appliedAt: '2026-12-14T17:10:00Z',
  steps: [
    {
      eventId: 'e1',
      eventType: 'Proposed',
      fromStatus: null,
      toStatus: 'PendingEmployee',
      actor: actor('Proposer', 'Marta Gómez'),
      recordedAt: '2026-12-11T15:00:00Z',
    },
    {
      eventId: 'e2',
      eventType: 'Rejected',
      fromStatus: 'PendingEmployee',
      toStatus: 'Rejected',
      actor: actor('AffectedEmployee', 'Ana López'),
      recordedAt: '2026-12-12T16:00:00Z',
    },
    {
      eventId: 'e3',
      eventType: 'EmployerResolved',
      fromStatus: 'Rejected',
      toStatus: 'EmployerResolved',
      actor: actor('Hr', 'Rosa Díaz'),
      recordedAt: '2026-12-14T17:10:00Z',
    },
  ],
});

/** A punch the manager proposes to add (a return at 16:00) that she has not answered yet: it touches none of the punches of the day. */
export const pending = (): WorkdayCorrectionView => ({
  correctionId: PENDING,
  workdayDate: DAY,
  kind: 'AddPunch',
  origin: 'Manager',
  status: 'PendingEmployee',
  targetPunchId: null,
  createdPunchId: null,
  parentCorrectionId: null,
  proposed: {
    type: 'ClockIn',
    occurredAt: '2026-12-10T22:00:00Z',
    referenceTime: '2026-12-10T22:00:00Z',
    timeEvidenceStatus: 'UnanchoredEstimate',
    isEstimated: true,
    workdayDate: null,
  },
  proposedBy: actor('Proposer', 'Marta Gómez'),
  proposedAt: '2026-12-15T15:00:00Z',
  statusChangedAt: '2026-12-15T15:00:00Z',
  responseDueAt: '2026-12-18T15:00:00Z',
  appliedAt: null,
  steps: [
    {
      eventId: 'e4',
      eventType: 'Proposed',
      fromStatus: null,
      toStatus: 'PendingEmployee',
      actor: actor('Proposer', 'Marta Gómez'),
      recordedAt: '2026-12-15T15:00:00Z',
    },
  ],
});

const segmentPunch = (detail: WorkdayDetailPunchView): WorkdayPunchView => ({
  punchId: detail.punchId,
  type: detail.inForce.type,
  breakType: detail.inForce.breakType,
  occurredAt: detail.inForce.occurredAt,
  referenceTime: detail.inForce.referenceTime,
  status: detail.status,
  timeEvidenceStatus: detail.inForce.timeEvidenceStatus,
  isEstimated: detail.inForce.isEstimated,
  isCorrected: detail.isCorrected,
  isDisputed: detail.isDisputed,
});

/** The calculated workday of a date, as the lists and the detail give it (one segment with its meal break). */
export function workday(date = DAY, overrides: Partial<WorkdayView> = {}): WorkdayView {
  const [entry, start, end, exit] = punches().map(segmentPunch);
  return {
    workdayDate: date,
    ordinal: 1,
    referenceTimeZone: ZONE,
    dayKind: 'Workday',
    isHoliday: false,
    workMode: 'OnSite',
    workdayType: 'Day',
    actualWorkdayType: 'Day',
    segments: [
      {
        start: entry === undefined ? null : { ...entry, occurredAt: shift(entry.occurredAt, date) },
        end: exit === undefined ? null : { ...exit, occurredAt: shift(exit.occurredAt, date) },
        breaks: [{ start: start ?? null, end: end ?? null, closedByClockOut: false }],
      },
    ],
    deductedBreaks: [],
    unclassifiedBreaks: [],
    pendingBreaks: [],
    totals: {
      scheduledMinutes: 540,
      grossMinutes: 603,
      computableBreakMinutes: 0,
      nonComputableBreakMinutes: 45,
      earlyArrivalExcludedMinutes: 0,
      effectiveMinutes: 558,
      provisionalMinutes: 0,
      disputedMinutes: 60,
      unclassifiedBreakMinutes: 0,
      nightMinutes: 0,
    },
    incidents: [],
    flags: ['Corrected', 'Disputed'],
    calculatedAt: '2026-12-14T17:11:00Z',
    ...overrides,
  };
}

/** The same instant on another date (the lists of a week), so each row says its own entry and exit. */
function shift(instant: string, date: string): string {
  const days = (Date.parse(`${date}T00:00:00Z`) - Date.parse(`${DAY}T00:00:00Z`)) / 86_400_000;
  return new Date(Date.parse(instant) + days * 86_400_000).toISOString().replace('.000Z', 'Z');
}

/** The day of 10-dic with everything above. */
export const detail = (overrides: Partial<WorkdayDetail> = {}): WorkdayDetail => ({
  workdayDate: DAY,
  workdays: [workday()],
  punches: punches(),
  corrections: [disputed(), pending()],
  annotations: [
    {
      annotationId: '0190a000-0000-7000-8000-000000000501',
      punchId: BREAK_END,
      text: 'Fui al banco por la comida.',
      recordedAt: '2026-12-10T21:00:00Z',
    },
  ],
  ...overrides,
});

/** The one segment of a workday with its entry and its exit, which the workday of these tests always has. */
export function segmentOf(day: WorkdayView): {
  segment: WorkdaySegmentView;
  start: WorkdayPunchView;
  end: WorkdayPunchView;
} {
  const segment = day.segments[0];
  if (segment === undefined || segment.start === null || segment.end === null) {
    throw new Error('The workday has no closed segment.');
  }

  return { segment, start: segment.start, end: segment.end };
}
