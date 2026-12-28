import { describe, expect, it } from 'vitest';
import { countsOf, lastClosedWeek, progressStatusOf, rateOf } from './progress';

describe('the conformity of a week (BLK-F1-028 part 28g-2a)', () => {
  it('rates a count over the answered or expired, and never over an empty base or an unreadable count', () => {
    expect(rateOf(2, 4)).toBe(0.5);
    expect(rateOf(0, 4)).toBe(0);
    expect(rateOf(0, 0)).toBeNull();
    expect(rateOf(null, 4)).toBeNull();
    expect(rateOf(1, null)).toBeNull();
  });

  it('reads the counts as numbers, also as text, and an unreadable one as null, never 0', () => {
    expect(
      countsOf({
        issued: '5',
        pending: 1,
        acknowledged: 2,
        objected: 1,
        noResponse: 1,
        closed: '4',
        acknowledgedAnyVersion: 3,
        objectedDates: 'x',
      }),
    ).toEqual({
      issued: 5,
      pending: 1,
      acknowledged: 2,
      objected: 1,
      noResponse: 1,
      closed: 4,
      acknowledgedAnyVersion: 3,
      objectedDates: null,
    });
  });

  it('opens on the last week that ended, by the first day of the week of the tenant', () => {
    expect(lastClosedWeek('2026-12-16', 1)).toBe('2026-12-07');
    expect(lastClosedWeek('2026-12-14', 1)).toBe('2026-12-07');
    expect(lastClosedWeek('2026-12-16', 7)).toBe('2026-12-06');
  });

  it('filters only by the four effective statuses of MET-046', () => {
    expect(['Pending', 'Acknowledged', 'Objected', 'NoResponse'].map(progressStatusOf)).toEqual([
      'Pending',
      'Acknowledged',
      'Objected',
      'NoResponse',
    ]);
    expect(progressStatusOf('Superseded')).toBeNull();
    expect(progressStatusOf('')).toBeNull();
  });
});
