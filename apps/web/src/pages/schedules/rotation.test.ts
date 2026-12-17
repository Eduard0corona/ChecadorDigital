import { addDays } from '@jornada/ui-web';
import { describe, expect, it } from 'vitest';
import {
  choiceOf,
  daysBetween,
  isDate,
  MAX_CYCLE,
  MIN_CYCLE,
  placeOfRotationError,
  positionOfChoice,
  positionOn,
  PREVIEW_DAYS,
  previewOf,
  readPositions,
  REST,
  shiftDaysOf,
} from './rotation';

/** A generator with a fixed seed (mulberry32), so the cases of the property are the same on every run. */
function seeded(seed: number) {
  let state = seed >>> 0;
  return (below: number) => {
    state = (state + 0x6d2b79f5) >>> 0;
    let value = state;
    value = Math.imul(value ^ (value >>> 15), value | 1);
    value ^= value + Math.imul(value ^ (value >>> 7), value | 61);
    return Math.floor((((value ^ (value >>> 14)) >>> 0) / 4_294_967_296) * below);
  };
}

describe('the position of a date in a rotation (RN-042)', () => {
  it('gives crew B with offset 7 position 15 of a cycle of 21 days anchored on 1 January, on 8 January', () => {
    // The example of RN-042 and RF-TUR-003: (7 + 7) mod 21 = 14, position 15 counted from 1.
    expect(positionOn('2027-01-01', 21, '2027-01-08', 7)).toBe(14);
    expect(positionOn('2027-01-01', 21, '2027-01-08', 0)).toBe(7);
    expect(positionOn('2027-01-01', 21, '2027-01-08', 14)).toBe(0);
    // The anchor is position 0 only for offset 0.
    expect(positionOn('2027-01-01', 21, '2027-01-01', 7)).toBe(7);
    expect(positionOn('2027-01-01', 21, '2027-01-01', 0)).toBe(0);
  });

  it('goes on backwards before its anchor, as the API computes it', () => {
    expect(positionOn('2027-01-01', 21, '2026-12-31', 0)).toBe(20);
    expect(positionOn('2027-01-01', 21, '2026-12-31', 7)).toBe(6);
    expect(positionOn('2027-01-01', 21, '2026-12-11', 0)).toBe(0);
    expect(positionOn('2027-01-01', 21, '2026-12-10', 0)).toBe(20);
    expect(positionOn('2027-01-01', 21, '2026-12-25', 0)).toBe(14);
  });

  it('is the one reached by walking the cycle one day at a time from the anchor', () => {
    const next = seeded(20_270_101);
    for (let test = 0; test < 1_000; test += 1) {
      const length = MIN_CYCLE + next(MAX_CYCLE - MIN_CYCLE + 1);
      const anchor = addDays('2020-01-01', next(5_844));
      const offset = next(length);
      const days = next(3_001) - 1_500;

      let expected = offset;
      for (let step = 0; step !== days; step += Math.sign(days)) {
        expected = days > 0 ? (expected + 1) % length : (expected + length - 1) % length;
      }

      expect(
        positionOn(anchor, length, addDays(anchor, days), offset),
        `N = ${String(length)}`,
      ).toBe(expected);
    }
  });

  it('counts the days in UTC, across a leap day and backwards', () => {
    expect(daysBetween('2028-02-28', '2028-03-01')).toBe(2);
    expect(daysBetween('2027-02-28', '2027-03-01')).toBe(1);
    expect(daysBetween('2027-03-14', '2027-03-15')).toBe(1);
    expect(daysBetween('2027-01-08', '2027-01-01')).toBe(-7);
    expect(daysBetween('2027-01-01', '2027-01-01')).toBe(0);
  });
});

describe('the dates of the form of a rotation', () => {
  it('takes only a date that exists, written YYYY-MM-DD', () => {
    expect(isDate('2028-02-29')).toBe(true);
    expect(isDate('2027-12-31')).toBe(true);
    expect(isDate('2027-02-29')).toBe(false);
    expect(isDate('2027-02-30')).toBe(false);
    expect(isDate('2027-1-01')).toBe(false);
    expect(isDate('01/01/2027')).toBe(false);
    expect(isDate('')).toBe(false);
  });
});

describe('the preview of a rotation (09 UX-095)', () => {
  it('gives 4 weeks from the day asked for, with the position of each crew in its order', () => {
    const rows = previewOf(
      '2027-01-01',
      3,
      [
        { code: 'A', offset: 0 },
        { code: 'B', offset: 1 },
      ],
      '2026-12-31',
    );

    expect(rows).toHaveLength(PREVIEW_DAYS);
    expect(rows[0]).toEqual({ date: '2026-12-31', positions: [2, 0] });
    expect(rows[1]).toEqual({ date: '2027-01-01', positions: [0, 1] });
    expect(rows[2]).toEqual({ date: '2027-01-02', positions: [1, 2] });
    expect(rows[27]).toEqual({ date: '2027-01-27', positions: [2, 0] });
  });

  it('has no positions without crews', () => {
    expect(
      previewOf('2027-01-01', 2, [], '2027-01-01').every((row) => row.positions.length === 0),
    ).toBe(true);
  });
});

describe('the positions of a rotation as the API gives them', () => {
  it('reads rest and the shift of a day of a version', () => {
    expect(
      readPositions([
        { workScheduleVersionId: 'v-1', day: 'Mon' },
        'Rest',
        { workScheduleVersionId: 'v-2', day: 'Sun' },
      ]),
    ).toEqual([
      { workScheduleVersionId: 'v-1', day: 'Mon' },
      REST,
      { workScheduleVersionId: 'v-2', day: 'Sun' },
    ]);
    expect(readPositions([])).toEqual([]);
  });

  it('gives nothing for a shape it does not know, instead of guessing', () => {
    expect(readPositions(null)).toBeNull();
    expect(readPositions({ 0: 'Rest' })).toBeNull();
    expect(readPositions(['Rest', 'rest'])).toBeNull();
    expect(readPositions([{ workScheduleVersionId: 'v-1', day: 'Monday' }])).toBeNull();
    expect(readPositions([{ workScheduleVersionId: 7, day: 'Mon' }])).toBeNull();
    expect(readPositions([null])).toBeNull();
  });
});

describe('the days of a template that a position may name', () => {
  it('are the days with segments, Monday first, with every segment of a split shift', () => {
    expect(
      shiftDaysOf({
        days: {
          Sat: { segments: [{ start: '09:00', end: '14:00' }] },
          Mon: {
            segments: [
              { start: '06:00', end: '10:00' },
              { start: '11:00', end: '15:00' },
            ],
            breaks: [],
          },
          Tue: { segments: [] },
          Wed: {},
        },
      }),
    ).toEqual([
      {
        day: 'Mon',
        segments: [
          { start: '06:00', end: '10:00' },
          { start: '11:00', end: '15:00' },
        ],
      },
      { day: 'Sat', segments: [{ start: '09:00', end: '14:00' }] },
    ]);
  });

  it('are none for a definition without days, such as a flexible one', () => {
    expect(shiftDaysOf({ flex: { band: ['07:00', '10:00'] } })).toEqual([]);
    expect(shiftDaysOf(null)).toEqual([]);
    expect(shiftDaysOf({ days: { Mon: { segments: [{ start: 9 }] } } })).toEqual([]);
  });
});

describe('the choice of a day of the cycle', () => {
  it('names rest or the shift of a day of a version, and reads it back', () => {
    const shift = { workScheduleVersionId: 'v-1', day: 'Thu' } as const;
    expect(choiceOf(REST)).toBe('Rest');
    expect(positionOfChoice(choiceOf(REST))).toBe(REST);
    expect(choiceOf(shift)).toBe('v-1|Thu');
    expect(positionOfChoice(choiceOf(shift))).toEqual(shift);
  });

  it('is no position while nothing is chosen, or when it is not a choice', () => {
    expect(positionOfChoice('')).toBeNull();
    expect(positionOfChoice('v-1')).toBeNull();
    expect(positionOfChoice('v-1|Thursday')).toBeNull();
    expect(positionOfChoice('|Thu')).toBeNull();
    expect(positionOfChoice('v-1|Thu|x')).toBeNull();
  });
});

describe('where an error of the API on a rotation goes', () => {
  it('puts the name, the anchor and the status on their field', () => {
    expect(placeOfRotationError('name')).toEqual({ field: 'name' });
    expect(placeOfRotationError('anchorDate')).toEqual({ field: 'anchorDate' });
    expect(placeOfRotationError('status')).toEqual({ field: 'status' });
  });

  it('puts a position on the cycle with its day, and the positions as a whole without one', () => {
    expect(placeOfRotationError('positions[3].workScheduleVersionId')).toEqual({
      group: 'cycle',
      day: 3,
    });
    expect(placeOfRotationError('positions[0].day')).toEqual({ group: 'cycle', day: 0 });
    expect(placeOfRotationError('positions')).toEqual({ group: 'cycle', day: null });
  });

  it('puts a field of a crew on its control, and a crew without a field or the crews on the crews', () => {
    expect(placeOfRotationError('crews[1].offsetDays')).toEqual({ field: 'offsetDays', index: 1 });
    expect(placeOfRotationError('crews[12].crewCode')).toEqual({ field: 'crewCode', index: 12 });
    expect(placeOfRotationError('crews[2]')).toEqual({ group: 'crews' });
    expect(placeOfRotationError('crews')).toEqual({ group: 'crews' });
  });

  it('keeps the warnings of the LFT apart and the rest in general', () => {
    expect(placeOfRotationError('acceptWarnings')).toEqual({ group: 'warnings' });
    expect(placeOfRotationError('body')).toEqual({ group: 'general' });
    expect(placeOfRotationError('cycleLengthDays')).toEqual({ group: 'general' });
  });
});
