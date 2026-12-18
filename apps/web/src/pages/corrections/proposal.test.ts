import { ApiProblem, type WorkdayCorrectionView } from '@jornada/api-client';
import { describe, expect, it } from 'vitest';
import { DAY, EMPLOYEE, EXIT, detail } from '../../test/workdays';
import {
  daysLeft,
  prefillOf,
  proposalBody,
  proposalFailure,
  retriesSame,
  wallInstant,
  type ProposalValues,
} from './proposal';

const ZONE = 'America/Mexico_City';
const REJECTED = '0190c000-0000-7000-8000-0000000000e1';
const COUNTER = '0190c000-0000-7000-8000-0000000000e2';

const values = (overrides: Partial<ProposalValues> = {}): ProposalValues => ({
  kind: 'AddPunch',
  punchId: EXIT,
  punchType: 'ClockOut',
  date: DAY,
  time: '18:05',
  workdayDate: '2026-12-11',
  reasonCode: 'KioskFailure',
  reasonText: '  El kiosco no encendió.  ',
  ...overrides,
});

const correction = (overrides: Partial<WorkdayCorrectionView>): WorkdayCorrectionView => ({
  correctionId: REJECTED,
  workdayDate: DAY,
  kind: 'ChangeTime',
  origin: 'Hr',
  status: 'Rejected',
  targetPunchId: EXIT,
  createdPunchId: null,
  parentCorrectionId: null,
  proposed: {
    type: null,
    occurredAt: '2026-12-11T01:30:00Z',
    referenceTime: '2026-12-10T19:30:00-06:00',
    timeEvidenceStatus: 'UnanchoredEstimate',
    isEstimated: true,
    workdayDate: null,
  },
  proposedBy: { kind: 'User', role: 'Hr', displayName: 'Rosa Díaz' },
  proposedAt: '2026-12-11T15:00:00Z',
  statusChangedAt: '2026-12-12T15:00:00Z',
  responseDueAt: null,
  appliedAt: null,
  steps: [],
  ...overrides,
});

describe('the sheet of a proposal (F-10, RN-160)', () => {
  it('turns the wall time of the zone of the workday into UTC, never through the zone of the browser', () => {
    expect(wallInstant(DAY, '18:05', ZONE)).toBe('2026-12-11T00:05:00.000Z');
    expect(wallInstant('2026-12-11', '06:10', ZONE)).toBe('2026-12-11T12:10:00.000Z');
    expect(wallInstant(DAY, '18:05', 'America/Tijuana')).toBe('2026-12-11T02:05:00.000Z');
    // Tijuana skips 02:00 to 03:00 on 14-mar-2027: that time does not exist there.
    expect(wallInstant('2027-03-14', '02:30', 'America/Tijuana')).toBeNull();
    expect(wallInstant('2027-03-14', '03:30', 'America/Tijuana')).toBe('2027-03-14T10:30:00.000Z');
    expect(wallInstant(DAY, '24:00', ZONE)).toBeNull();
    expect(wallInstant(DAY, '9:00', ZONE)).toBeNull();
  });

  it('sends only the values each kind uses, the others null, with the reason trimmed', () => {
    const target = { employeeId: EMPLOYEE, workdayDate: DAY, zone: ZONE };
    expect(proposalBody(values(), target)).toEqual({
      employeeId: EMPLOYEE,
      workdayDate: DAY,
      kind: 'AddPunch',
      targetPunchId: null,
      proposed: {
        punchType: 'ClockOut',
        occurredAt: '2026-12-11T00:05:00.000Z',
        workdayDate: null,
      },
      reasonCode: 'KioskFailure',
      reasonText: 'El kiosco no encendió.',
    });
    expect(proposalBody(values({ kind: 'ChangeTime' }), target).proposed).toEqual({
      punchType: null,
      occurredAt: '2026-12-11T00:05:00.000Z',
      workdayDate: null,
    });
    expect(proposalBody(values({ kind: 'ChangeType' }), target)).toMatchObject({
      targetPunchId: EXIT,
      proposed: { punchType: 'ClockOut', occurredAt: null, workdayDate: null },
    });
    expect(proposalBody(values({ kind: 'InvalidatePunch' }), target)).toMatchObject({
      targetPunchId: EXIT,
      proposed: { punchType: null, occurredAt: null, workdayDate: null },
    });
    expect(proposalBody(values({ kind: 'ReassignWorkdayDate' }), target)).toMatchObject({
      targetPunchId: EXIT,
      proposed: { punchType: null, occurredAt: null, workdayDate: '2026-12-11' },
    });
  });

  it('prefills "Nueva propuesta" with the time the worker gave when they gave one, else with the old proposal; never its reason', () => {
    const rejected = correction({});
    const counter = correction({
      correctionId: COUNTER,
      origin: 'Employee',
      status: 'PendingApproval',
      parentCorrectionId: REJECTED,
      proposed: { ...rejected.proposed, occurredAt: '2026-12-11T00:10:00Z' },
    });
    expect(prefillOf(detail({ corrections: [rejected, counter] }), REJECTED, ZONE)).toEqual({
      values: {
        kind: 'ChangeTime',
        punchId: EXIT,
        punchType: '',
        date: DAY,
        time: '18:10',
        workdayDate: '',
      },
      fromWorker: true,
    });
    expect(prefillOf(detail({ corrections: [rejected] }), REJECTED, ZONE)).toMatchObject({
      values: { time: '19:30' },
      fromWorker: false,
    });
    expect(prefillOf(detail(), REJECTED, ZONE)).toBeNull();
  });

  it('tells the failures of 07 apart, and keeps the key only while the answer may still come', () => {
    const problem = (status: number, code: string, retryAfter: string | null = null) =>
      new ApiProblem(status, { status, code }, retryAfter);
    expect(proposalFailure(problem(409, 'CorrectionAlreadyOpen'))).toBe('alreadyOpen');
    expect(proposalFailure(problem(422, 'CorrectionInvalidSequence'))).toBe('sequence');
    expect(proposalFailure(problem(409, 'CorrectionContentMismatch'))).toBe('changed');
    expect(proposalFailure(problem(422, 'CorrectionWindowExpired'))).toBe('window');
    expect(proposalFailure(problem(401, 'ReauthenticationRequired'))).toBe('reauth');
    expect(proposalFailure(problem(409, 'InvalidStateTransition'))).toBe('state');
    expect(proposalFailure(problem(409, 'Conflict', '2'))).toBe('running');
    expect(retriesSame('offline')).toBe(true);
    expect(retriesSame('running')).toBe(true);
    expect(retriesSame('sequence')).toBe(false);
    expect(retriesSame('reauth')).toBe(false);
  });

  it('counts the whole days left to answer in the zone of the workday', () => {
    // Wednesday 16-dic at 12:00 in Mexico City; the term ends with Friday 18-dic there.
    const now = Date.parse('2026-12-16T18:00:00Z');
    expect(daysLeft('2026-12-19T05:59:59.999Z', now, ZONE)).toBe(2);
    expect(daysLeft('2026-12-17T05:59:59.999Z', now, ZONE)).toBe(0);
    expect(daysLeft('2026-12-16T05:59:59.999Z', now, ZONE)).toBe(-1);
  });
});
