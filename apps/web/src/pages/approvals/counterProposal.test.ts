import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import type { CorrectionCard } from './approvals';
import {
  counterChanges,
  counterErrors,
  counterFields,
  counterKindOf,
  counterStart,
  type CounterKind,
  type CounterValues,
} from './counterProposal';

const t = createI18n().t;
const MEXICO = 'America/Mexico_City';
/** Tijuana is UTC-8 in January, two hours behind Mexico City, and moves its clock on 14/03/2027. */
const TIJUANA = 'America/Tijuana';
/** Friday 15/01/2027 at 12:00 in Mexico City. */
const NOW = Date.parse('2027-01-15T18:00:00Z');

const exitInForce = {
  punchType: 'ClockOut',
  occurredAt: '2027-01-15T00:05:00Z',
  referenceTime: '2027-01-14T18:05:00.000-06:00',
};
/** A request of the worker: the exit of Thursday 14/01/2027, in force at 18:05, which the person asks to move to 18:00 (Mexico City). */
const changeTime: CorrectionCard = {
  workdayDate: '2027-01-14',
  kind: 'ChangeTime',
  inForce: exitInForce,
  proposed: { punchType: null, occurredAt: '2027-01-15T00:00:00Z', workdayDate: null },
  proposedLocal: { referenceTime: '2027-01-14T18:00:00.000-06:00' },
  reasonCode: 'ForgotToPunch',
  isExtemporaneous: false,
};
const addPunch: CorrectionCard = {
  ...changeTime,
  kind: 'AddPunch',
  inForce: null,
  proposed: { punchType: 'ClockOut', occurredAt: '2027-01-15T00:00:00Z', workdayDate: null },
};
const changeType: CorrectionCard = {
  ...changeTime,
  kind: 'ChangeType',
  inForce: { ...exitInForce, punchType: 'ClockIn' },
  proposed: { punchType: 'ClockOut', occurredAt: null, workdayDate: null },
  proposedLocal: null,
};
const reassign: CorrectionCard = {
  ...changeTime,
  kind: 'ReassignWorkdayDate',
  proposed: { punchType: null, occurredAt: null, workdayDate: '2027-01-15' },
  proposedLocal: null,
};

const values = (overrides: Partial<CounterValues>): CounterValues => ({
  punchType: '',
  date: '2027-01-14',
  time: '',
  workdayDate: '',
  ...overrides,
});

const errorsOf = (
  card: CorrectionCard,
  given: Partial<CounterValues>,
  zone: string | null = MEXICO,
  now = NOW,
) => counterErrors(t, card, card.kind as CounterKind, values(given), zone, now);

describe('the kinds "Aprobar con otro valor" is for', () => {
  it.each([
    ['AddPunch', 'AddPunch', ['punchType', 'date', 'time']],
    ['ChangeTime', 'ChangeTime', ['date', 'time']],
    ['ChangeType', 'ChangeType', ['punchType']],
    ['ReassignWorkdayDate', 'ReassignWorkdayDate', ['workdayDate']],
    ['InvalidatePunch', null, null],
    ['SomethingNew', null, null],
  ] as const)('gives %s the fields of its value', (kind, counter, fields) => {
    expect(counterKindOf({ ...changeTime, kind })).toBe(counter);
    if (counter !== null) {
      expect(counterFields(counter)).toEqual(fields);
    }
  });
});

describe('where the form starts', () => {
  it('starts with what the person asked for, the time on the wall clock of the zone of the workday', () => {
    expect(counterStart(changeTime, MEXICO)).toEqual(values({ time: '18:00' }));
    expect(counterStart(changeTime, TIJUANA)).toEqual(values({ time: '16:00' }));
    expect(counterStart(addPunch, MEXICO)).toEqual(
      values({ punchType: 'ClockOut', time: '18:00' }),
    );
    expect(counterStart(changeType, null)).toEqual(values({ punchType: 'ClockOut' }));
    expect(counterStart(reassign, null)).toEqual(values({ workdayDate: '2027-01-15' }));
  });

  it('leaves the time empty without a zone, or when it falls on none of the three days around the workday', () => {
    expect(counterStart(changeTime, null)).toEqual(values({}));
    const far = {
      ...changeTime,
      proposed: { ...changeTime.proposed, occurredAt: '2027-01-20T00:00:00Z' },
    };
    expect(counterStart(far, MEXICO)).toEqual(values({}));
  });
});

describe('the changes of a counterproposal', () => {
  it('carry only the values the kind changes, the time as an instant of the zone of the workday', () => {
    expect(
      counterChanges('ChangeTime', values({ punchType: 'ClockIn', time: '17:55' }), MEXICO),
    ).toEqual({
      proposed: { punchType: null, occurredAt: '2027-01-14T23:55:00.000Z', workdayDate: null },
    });
    expect(counterChanges('ChangeTime', values({ time: '17:55' }), TIJUANA)).toEqual({
      proposed: { punchType: null, occurredAt: '2027-01-15T01:55:00.000Z', workdayDate: null },
    });
    expect(
      counterChanges(
        'AddPunch',
        values({ punchType: 'BreakEnd', date: '2027-01-15', time: '00:30' }),
        MEXICO,
      ),
    ).toEqual({
      proposed: {
        punchType: 'BreakEnd',
        occurredAt: '2027-01-15T06:30:00.000Z',
        workdayDate: null,
      },
    });
    expect(
      counterChanges('ChangeType', values({ punchType: 'BreakStart', time: '17:55' }), null),
    ).toEqual({
      proposed: { punchType: 'BreakStart', occurredAt: null, workdayDate: null },
    });
    expect(
      counterChanges(
        'ReassignWorkdayDate',
        values({ workdayDate: '2027-01-13', time: '17:55' }),
        null,
      ),
    ).toEqual({ proposed: { punchType: null, occurredAt: null, workdayDate: '2027-01-13' } });
  });
  it('keep the time asked for in the hour repeated at the end of daylight saving time while it is not changed (review of #498)', () => {
    // 01:30 on 7 November 2027 happens twice in Tijuana; the person asked for the second one (PST, 09:30Z).
    const fallBack: CorrectionCard = {
      ...addPunch,
      workdayDate: '2027-11-07',
      proposed: { punchType: 'ClockIn', occurredAt: '2027-11-07T09:30:00Z', workdayDate: null },
    };
    const start = counterStart(fallBack, TIJUANA);
    expect(start).toMatchObject({ date: '2027-11-07', time: '01:30' });
    const otherType = { ...start, punchType: 'BreakEnd' };
    expect(
      counterChanges('AddPunch', otherType, TIJUANA, fallBack.proposed.occurredAt).proposed
        .occurredAt,
    ).toBe('2027-11-07T09:30:00.000Z');
    expect(
      counterErrors(
        t,
        fallBack,
        'AddPunch',
        otherType,
        TIJUANA,
        Date.parse('2027-11-20T00:00:00Z'),
      ),
    ).toEqual({});
    // The same time unchanged, with the same type, is what the person asked for.
    expect(
      counterErrors(t, fallBack, 'AddPunch', start, TIJUANA, Date.parse('2027-11-20T00:00:00Z')),
    ).toEqual({ time: expect.any(String) as string });
    // A time typed by the approver is the instant its wall clock names.
    expect(
      counterChanges(
        'AddPunch',
        { ...otherType, time: '01:45' },
        TIJUANA,
        fallBack.proposed.occurredAt,
      ).proposed.occurredAt,
    ).toBe('2027-11-07T08:45:00.000Z');
  });
});

describe('the checks of a counterproposal', () => {
  it('admits another time, another type or another day', () => {
    expect(errorsOf(changeTime, { time: '17:55' })).toEqual({});
    expect(errorsOf(addPunch, { punchType: 'BreakEnd', time: '18:00' })).toEqual({});
    expect(errorsOf(addPunch, { punchType: 'ClockOut', time: '18:10' })).toEqual({});
    expect(errorsOf(changeType, { punchType: 'BreakStart' }, null)).toEqual({});
    expect(errorsOf(reassign, { workdayDate: '2027-01-13' }, null)).toEqual({});
  });

  it('refuses what the person asked for, on the last field of its kind', () => {
    const same =
      'Es lo mismo que pidió la persona. Cambia el valor o, si estás de acuerdo, usa «Aprobar».';
    expect(errorsOf(changeTime, { time: '18:00' })).toEqual({ time: same });
    expect(errorsOf(changeTime, { time: '16:00' }, TIJUANA)).toEqual({ time: same });
    expect(errorsOf(addPunch, { punchType: 'ClockOut', time: '18:00' })).toEqual({ time: same });
    expect(errorsOf(changeType, { punchType: 'ClockOut' }, null)).toEqual({ punchType: same });
    expect(errorsOf(reassign, { workdayDate: '2027-01-15' }, null)).toEqual({ workdayDate: same });
  });

  it('refuses the value in force', () => {
    expect(errorsOf(changeTime, { time: '18:05' })).toEqual({
      time: 'Es la misma hora que ya tiene el registro.',
    });
    expect(errorsOf(changeType, { punchType: 'ClockIn' }, null)).toEqual({
      punchType: 'Es el mismo tipo que ya tiene el registro.',
    });
  });

  it('asks for each value of the kind, a time that exists in its zone and is not ahead of the clock of the server', () => {
    const invalid = 'Escribe una hora válida, de 00:00 a 23:59.';
    expect(errorsOf(changeTime, { time: '' })).toEqual({ time: invalid });
    expect(errorsOf(changeTime, { time: '24:00' })).toEqual({ time: invalid });
    expect(errorsOf(changeTime, { date: '2027-01-17', time: '08:00' })).toEqual({ time: invalid });
    expect(errorsOf(changeTime, { date: '2027-01-15', time: '12:01' })).toEqual({
      time: 'La hora no puede ser posterior a la actual.',
    });
    expect(errorsOf(changeTime, { date: '2027-01-15', time: '12:00' })).toEqual({});
    const springForward = { ...changeTime, workdayDate: '2027-03-14' };
    expect(
      errorsOf(
        springForward,
        { date: '2027-03-14', time: '02:30' },
        TIJUANA,
        Date.parse('2027-03-20T00:00:00Z'),
      ),
    ).toEqual({
      time: 'Esa hora no existe en la zona de la jornada por el cambio de horario. Escribe otra.',
    });
    expect(errorsOf(addPunch, { punchType: '', time: '18:10' })).toEqual({
      punchType: 'Elige el tipo de registro.',
    });
    expect(errorsOf(reassign, { workdayDate: '' }, null)).toEqual({
      workdayDate: 'Elige el día anterior o el siguiente.',
    });
    expect(errorsOf(reassign, { workdayDate: '2027-01-14' }, null)).toEqual({
      workdayDate: 'Elige el día anterior o el siguiente.',
    });
  });
});
