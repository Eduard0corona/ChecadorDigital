import { ApiProblem, type TimesheetDetail, type TimesheetWorkdayView } from '@jornada/api-client';
import { describe, expect, it } from 'vitest';
import {
  answerFailure,
  answerable,
  hasNoRecord,
  inDoubt,
  isOpen,
  myTimesheetPath,
  rangeOf,
  weekEndOf,
} from './timesheets';

const problem = (status: number, code: string, retryAfter: string | null = null) =>
  new ApiProblem(status, { status, code }, retryAfter);

const workday = (punches: [string, string][]): TimesheetWorkdayView => ({
  ordinal: 1,
  dayKind: 'Workday',
  isHoliday: false,
  punches: punches.map(([type, occurredAt], index) => ({
    punchId: String(index),
    type,
    occurredAt,
    status: 'Valid',
    isEstimated: false,
  })),
  scheduledMinutes: 540,
  effectiveMinutes: 0,
  provisionalMinutes: 0,
  disputedMinutes: 0,
  flags: [],
  incidents: [],
});

const detail = (overrides: Partial<TimesheetDetail>) =>
  ({
    status: 'Pending',
    supersededById: null,
    responseDueAt: '2026-12-20T05:59:59.999Z',
    ...overrides,
  }) as TimesheetDetail;

describe('the weekly summary of the worker (BLK-F1-028 part 28g-1)', () => {
  it('maps each answer of 07 to what the page says, and keeps the key only while the outcome is in doubt', () => {
    const cases: [ApiProblem, string, boolean][] = [
      [ApiProblem.network(new TypeError('x')), 'offline', true],
      [problem(503, 'Unavailable'), 'serverError', true],
      [problem(409, 'Conflict', '2'), 'running', true],
      [problem(409, 'TimesheetBusy'), 'busy', true],
      [problem(409, 'Conflict'), 'applied', false],
      [problem(409, 'TimesheetContentMismatch'), 'changed', false],
      [problem(422, 'InvalidStateTransition'), 'state', false],
      [problem(401, 'Unauthenticated'), 'session', false],
      [problem(403, 'Forbidden'), 'forbidden', false],
      [problem(404, 'NotFound'), 'gone', false],
      [problem(400, 'ValidationFailed'), 'invalid', false],
      [problem(429, 'RateLimited', '5'), 'failed', false],
    ];
    expect(
      cases.map(([error]) => {
        const failure = answerFailure(error);
        return [failure, inDoubt(failure)];
      }),
    ).toEqual(cases.map(([, failure, doubt]) => [failure, doubt]));
  });

  it('answers only a Pending version, not replaced, within its last instant, with Timesheet.RespondOwn', () => {
    const due = Date.parse('2026-12-20T05:59:59.999Z');
    const own = ['Timesheet.View', 'Timesheet.RespondOwn'];
    expect(answerable(detail({}), due, own)).toBe(true);
    expect(isOpen(detail({}), due + 1)).toBe(false);
    expect(answerable(detail({}), due + 1, own)).toBe(false);
    expect(answerable(detail({ supersededById: 'x' }), due, own)).toBe(false);
    expect(answerable(detail({ status: 'Objected' }), due, own)).toBe(false);
    expect(answerable(detail({}), due, ['Timesheet.View'])).toBe(false);
  });

  it('takes the entry and the exit of a workday by their time, and none where it lacks them', () => {
    const full = rangeOf(
      workday([
        ['ClockOut', '2026-12-08T00:02:00.000Z'],
        ['ClockIn', '2026-12-07T14:58:00.000Z'],
      ]),
    );
    expect([full.start?.type, full.end?.type]).toEqual(['ClockIn', 'ClockOut']);
    const open = rangeOf(workday([['ClockIn', '2026-12-07T14:58:00.000Z']]));
    expect([open.start?.type, open.end]).toEqual(['ClockIn', null]);
    expect(hasNoRecord({ date: '2026-12-09', workdays: [workday([])], corrections: [] })).toBe(
      true,
    );
  });

  it('names the week by its dates and the version by its id only', () => {
    expect(weekEndOf('2026-12-28')).toBe('2027-01-03');
    expect(myTimesheetPath('a/b')).toBe('/mi/semana/a%2Fb');
  });
});
