import type { WorkScheduleVersionView } from '@jornada/api-client';
import { describe, expect, it } from 'vitest';
import { kindOf, type BreakRow } from './definition';
import {
  lastVersionOf,
  modeOfKind,
  newVersionPath,
  startOfVersion,
  startsAfter,
  versionDraftOf,
  versionSavedOf,
} from './version';

const meal = {
  type: 'Meal',
  window: ['14:00', '15:00'],
  expectedMinutes: 60,
  computable: false,
  punchRequired: false,
};
const mealRow: BreakRow = {
  type: 'Meal',
  from: '14:00',
  to: '15:00',
  minutes: '60',
  computable: false,
  punchRequired: false,
};
const office = { segments: [{ start: '09:00', end: '18:00' }], breaks: [meal] };
const week = { Mon: office, Tue: office, Wed: office, Thu: office, Fri: office };
const fixed = { code: 'OFICINA', name: 'Oficina', kind: 'Fixed' };

const version = (versionNumber: number | string, validFrom: string): WorkScheduleVersionView => ({
  id: `v${String(versionNumber)}`,
  versionNumber,
  validFrom,
  validTo: null,
  definition: { days: week },
  scheduledWorkdayType: 'Day',
  weeklyScheduledMinutes: 2400,
  dailyScheduledMinutes: {},
  warnings: [],
  warningsAcceptedBy: null,
});

describe('the last version of a template', () => {
  it('is the one with the highest number, whatever their order and even when it comes as text', () => {
    const last = lastVersionOf({
      versions: [version(1, '2027-01-04'), version('3', '2027-06-01'), version(2, '2027-03-01')],
    });

    expect(last?.id).toBe('v3');
    expect(lastVersionOf({ versions: [] })).toBeNull();
  });
});

describe('the first day of a new version', () => {
  it('comes after the first day of the last version, within the dates the API reads', () => {
    expect(startsAfter('2027-03-02', '2027-03-01')).toBe(true);
    expect(startsAfter('2027-03-01', '2027-03-01')).toBe(false);
    expect(startsAfter('2027-02-28', '2027-03-01')).toBe(false);
    expect(startsAfter('9999-01-01', '2027-03-01')).toBe(false);
    expect(startsAfter('2027-02-30', '2027-01-01')).toBe(false);
    expect(startsAfter('', '2027-01-01')).toBe(false);
  });
});

describe('the kinds a new version is written for', () => {
  it('writes the days of a fixed or weekly variable template and the band of a flexible one, and nothing else', () => {
    expect(modeOfKind('Fixed')).toBe('days');
    expect(modeOfKind('WeeklyVariable')).toBe('days');
    expect(modeOfKind('Flexible')).toBe('Flexible');
    expect(modeOfKind('Unscheduled')).toBeNull();
    expect(modeOfKind('Rotating')).toBeNull();
  });
});

describe('the form of a new version starts from the last one', () => {
  it('reads a fixed week with its meal as the breaks of every day worked, and the days off as the first day worked', () => {
    const start = startOfVersion(fixed, { days: week });

    expect(start).not.toBeNull();
    expect(start?.code).toBe('OFICINA');
    expect(start?.validFrom).toBe('');
    expect(start?.mode).toBe('days');
    expect(start?.sameBreaks).toBe(true);
    expect(start?.breaks).toEqual([mealRow]);
    expect(start?.days.map((day) => day.works)).toEqual([
      true,
      true,
      true,
      true,
      true,
      false,
      false,
    ]);
    // Marking Saturday adds the same hours, so the template stays fixed.
    expect(start?.days[5]).toEqual({
      works: false,
      segments: [{ start: '09:00', end: '18:00' }],
      continuous: false,
      breaks: [],
    });
    if (start === null) {
      return;
    }

    expect(kindOf(start)).toBe('Fixed');
    expect(versionDraftOf({ ...start, validFrom: '2027-03-01' })).toEqual({
      validFrom: '2027-03-01',
      definition: { days: week },
    });
  });

  it('reads the defaults of the API: absent or null flags, a nursing break that counts and an empty flex', () => {
    const nursing = { type: 'Lactation', window: ['12:00', '13:00'], expectedMinutes: 60 };
    const start = startOfVersion(
      { ...fixed, kind: 'WeeklyVariable' },
      {
        days: {
          Mon: {
            segments: [
              { start: '07:00', end: '11:00' },
              { start: '12:00', end: '16:00' },
            ],
            breaks: [nursing],
            continuous: true,
          },
          Sat: { segments: [{ start: '08:00', end: '13:00' }], breaks: null, continuous: null },
        },
        flex: {},
      },
    );

    expect(start?.sameBreaks).toBe(false);
    expect(start?.days[0]).toEqual({
      works: true,
      segments: [
        { start: '07:00', end: '11:00' },
        { start: '12:00', end: '16:00' },
      ],
      continuous: true,
      breaks: [
        {
          type: 'Lactation',
          from: '12:00',
          to: '13:00',
          minutes: '60',
          computable: true,
          punchRequired: false,
        },
      ],
    });
    expect(start?.days[5]).toEqual({
      works: true,
      segments: [{ start: '08:00', end: '13:00' }],
      continuous: false,
      breaks: [],
    });
    if (start === null) {
      return;
    }

    expect(versionDraftOf({ ...start, validFrom: '2027-03-01' }).definition).toEqual({
      days: {
        Mon: {
          segments: [
            { start: '07:00', end: '11:00' },
            { start: '12:00', end: '16:00' },
          ],
          breaks: [{ ...nursing, computable: true, punchRequired: false }],
          continuous: true,
        },
        Sat: { segments: [{ start: '08:00', end: '13:00' }] },
      },
    });
  });

  it('reads a flexible schedule as the API stores it, with its target in hours and minutes', () => {
    const flex = {
      bandStart: '07:00',
      bandEnd: '10:00',
      coreStart: null,
      coreEnd: null,
      targetWeeklyMinutes: 2430,
      days: ['Fri', 'Mon'],
      breaks: [meal],
    };
    const start = startOfVersion({ ...fixed, kind: 'Flexible' }, { flex });

    expect(start?.mode).toBe('Flexible');
    expect(start?.flex).toEqual({
      bandStart: '07:00',
      bandEnd: '10:00',
      core: false,
      coreStart: '',
      coreEnd: '',
      target: 'weekly',
      hours: '40',
      minutes: '30',
      days: ['Mon', 'Fri'],
    });
    expect(start?.breaks).toEqual([mealRow]);
    if (start === null) {
      return;
    }

    expect(versionDraftOf({ ...start, validFrom: '2027-03-01' }).definition).toEqual({
      flex: {
        bandStart: '07:00',
        bandEnd: '10:00',
        targetWeeklyMinutes: 2430,
        days: ['Mon', 'Fri'],
        breaks: [meal],
      },
    });

    const core = startOfVersion(
      { ...fixed, kind: 'Flexible' },
      { flex: { ...flex, coreStart: '10:00', coreEnd: '15:00' } },
    );
    expect(core?.flex).toMatchObject({ core: true, coreStart: '10:00', coreEnd: '15:00' });
  });

  it('never starts from a schedule it cannot write back as it is', () => {
    const unreadable: [string, unknown][] = [
      ['Unscheduled', { days: {} }],
      ['Rotating', { days: week }],
      ['Fixed', null],
      ['Fixed', { days: {} }],
      ['Fixed', { days: week, extra: true }],
      ['Fixed', { days: { ...week, Sun: { segments: [] } } }],
      ['Fixed', { days: { Mon: { segments: [{ start: '9:00', end: '18:00' }] } } }],
      ['Fixed', { days: { Mon: { ...office, breaks: [{ ...meal, type: 'Nap' }] } } }],
      ['Fixed', { days: { Mon: { ...office, breaks: [{ ...meal, expectedMinutes: 0 }] } } }],
      ['Fixed', { days: { Mon: { ...office, note: 'x' } } }],
      ['Fixed', { days: week, flex: { bandStart: '07:00' } }],
      ['Flexible', { days: week }],
      [
        'Flexible',
        {
          flex: {
            bandStart: '07:00',
            bandEnd: '10:00',
            targetDailyMinutes: 480,
            targetWeeklyMinutes: 2400,
            days: ['Mon'],
          },
        },
      ],
      [
        'Flexible',
        {
          flex: {
            bandStart: '07:00',
            bandEnd: '10:00',
            coreStart: '10:00',
            targetDailyMinutes: 480,
            days: ['Mon'],
          },
        },
      ],
      [
        'Flexible',
        { flex: { bandStart: '07:00', bandEnd: '10:00', targetDailyMinutes: 480, days: [] } },
      ],
    ];

    for (const [kind, definition] of unreadable) {
      expect(startOfVersion({ ...fixed, kind }, definition)).toBeNull();
    }
  });
});

describe('what the page of a new version leaves to the list', () => {
  it('is read back only when it has the code, the number and a first day', () => {
    const savedVersion = { code: 'OFICINA', number: 2, validFrom: '2027-03-01' };

    expect(versionSavedOf({ savedVersion })).toEqual(savedVersion);
    expect(versionSavedOf({ savedVersion: { ...savedVersion, number: '2' } })).toBeNull();
    expect(versionSavedOf({ savedVersion: { ...savedVersion, validFrom: 'ayer' } })).toBeNull();
    expect(versionSavedOf({ created: { id: 'a', code: 'OFICINA' } })).toBeNull();
    expect(versionSavedOf(null)).toBeNull();
  });

  it('opens on the path of the template, with its id escaped', () => {
    expect(newVersionPath('a/b')).toBe('/configuracion/horarios/plantillas/a%2Fb/versiones/nueva');
  });
});
