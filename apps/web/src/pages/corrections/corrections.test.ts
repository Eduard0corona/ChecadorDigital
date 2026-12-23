import { ApiProblem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  actionFailure,
  actionsFor,
  keepsAttempt,
  proposedText,
  proposesAgain,
  statusLook,
  tabOf,
  tabParams,
  wallTimeText,
} from './corrections';

const t = createI18n().t;

const problem = (status: number, code: string, retryAfter: string | null = null) =>
  new ApiProblem(status, { status, code }, retryAfter);

describe('the tabs of UX-072', () => {
  it('open the first tab without a known one, and ask each by the statuses and origins of 07', () => {
    expect(tabOf(null).id).toBe('waiting');
    expect(tabOf('otra').id).toBe('waiting');
    expect(tabParams(tabOf('no-aceptadas'))).toEqual({
      status: ['Rejected'],
      origin: ['Manager', 'Hr', 'Objection'],
      limit: 50,
    });
    expect(tabParams(tabOf('en-disputa'))).toEqual({ status: ['EmployerResolved'], limit: 50 });
  });
});

describe('the times of a correction (RN-007, D50)', () => {
  it('say the wall clock of the workday, never the zone of the browser, with the date when it is another day', () => {
    expect(wallTimeText(t, '2026-12-10T18:00:00.000-06:00', '2026-12-10', false)).toBe('18:00');
    expect(wallTimeText(t, '2026-12-11T06:10:00.000-06:00', '2026-12-10', true)).toBe(
      '06:10 del 11/12/2026 (estimada)',
    );
  });

  it('mark every proposed time "(estimada)" and say the other kinds in words', () => {
    const base = {
      workdayDate: '2026-12-10',
      original: {
        punchType: 'ClockIn',
        occurredAt: '2026-12-10T15:00:00.000Z',
        referenceTime: '2026-12-10T09:00:00.000-06:00',
      },
      proposed: { punchType: null, occurredAt: null, workdayDate: null },
      proposedLocal: { referenceTime: '2026-12-10T08:30:00.000-06:00' },
    };
    expect(proposedText(t, { ...base, kind: 'ChangeTime' })).toBe('Entrada 08:30 (estimada)');
    expect(
      proposedText(t, {
        ...base,
        kind: 'ChangeType',
        proposed: { ...base.proposed, punchType: 'BreakStart' },
      }),
    ).toBe('Tipo: Inicio de comida');
    expect(proposedText(t, { ...base, kind: 'InvalidatePunch' })).toBe('Invalidar el registro');
    expect(
      proposedText(t, {
        ...base,
        kind: 'ReassignWorkdayDate',
        proposed: { ...base.proposed, workdayDate: '2026-12-09' },
      }),
    ).toBe('Pasar a la jornada del 09/12/2026');
  });
});

describe('the actions of HR (RN-164, RN-187)', () => {
  const hr = new Set(['Correction.View', 'Correction.Propose', 'Correction.Resolve']);

  it('are only for a proposal of the employer the worker rejected or did not answer, and only with Correction.Resolve', () => {
    expect(actionsFor({ status: 'Rejected', origin: 'Hr' }, hr)).toEqual({
      resolve: true,
      withdraw: true,
    });
    expect(actionsFor({ status: 'NoResponse', origin: 'Manager' }, hr)).toEqual({
      resolve: true,
      withdraw: true,
    });
    expect(actionsFor({ status: 'Rejected', origin: 'Employee' }, hr)).toEqual({
      resolve: false,
      withdraw: false,
    });
    expect(actionsFor({ status: 'PendingEmployee', origin: 'Hr' }, hr)).toEqual({
      resolve: false,
      withdraw: false,
    });
    expect(
      actionsFor(
        { status: 'Rejected', origin: 'Hr' },
        new Set(['Correction.View', 'Correction.Propose']),
      ),
    ).toEqual({ resolve: false, withdraw: false });
  });

  it('offer "Nueva propuesta" only where HR resolves, to whoever also proposes, creates and reads the day (RN-187)', () => {
    const proposer = ['Correction.Propose', 'Correction.Create', 'Punch.View'];
    const full = new Set([...hr, ...proposer]);
    expect(proposesAgain({ status: 'Rejected', origin: 'Hr' }, full)).toBe(true);
    expect(proposesAgain({ status: 'NoResponse', origin: 'Manager' }, full)).toBe(true);
    expect(proposesAgain({ status: 'PendingEmployee', origin: 'Hr' }, full)).toBe(false);
    expect(proposesAgain({ status: 'Rejected', origin: 'Employee' }, full)).toBe(false);
    // A manager whose policy lets them propose, without Correction.Resolve: 07 does not let a new one take the place of the old one.
    expect(
      proposesAgain(
        { status: 'Rejected', origin: 'Manager' },
        new Set(['Correction.View', ...proposer]),
      ),
    ).toBe(false);
    // HR that resolves but does not read the day.
    expect(
      proposesAgain({ status: 'Rejected', origin: 'Hr' }, new Set([...hr, 'Correction.Create'])),
    ).toBe(false);
  });

  it('say a request of the worker rejected by its approver "Rechazada", and a dispute with its own look', () => {
    expect(t(statusLook('Rejected', 'Employee').label)).toBe('Rechazada');
    expect(t(statusLook('Rejected', 'Hr').label)).toBe('No aceptada por el trabajador');
    expect(statusLook('EmployerResolved', 'Hr').status).toBe('dispute');
  });

  it('send the same body again with its key only when the answer was lost or the record was busy', () => {
    const failures = [
      new ApiProblem(0, {}),
      problem(503, 'Unavailable'),
      problem(409, 'Conflict', '2'),
      problem(409, 'Conflict'),
      problem(409, 'PunchBusy'),
      problem(409, 'InvalidStateTransition'),
      problem(403, 'ConflictOfInterest'),
      problem(401, 'ReauthenticationRequired'),
      problem(422, 'IdempotencyKeyReused'),
    ].map(actionFailure);

    expect(failures).toEqual([
      'offline',
      'serverError',
      'running',
      'applied',
      'busy',
      'state',
      'ownRecord',
      'reauth',
      'failed',
    ]);
    expect(failures.filter(keepsAttempt)).toEqual(['offline', 'serverError', 'running', 'busy']);
  });
});
