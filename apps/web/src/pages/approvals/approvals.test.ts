import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import { contextTexts, isDueSoon, urgencyOf } from './approvals';

const t = createI18n().t;
const NOW = Date.parse('2027-01-14T18:00:00Z');
const MINUTE = 60_000;
const at = (offset: number) => new Date(NOW + offset).toISOString();

describe('the urgency of a step', () => {
  it.each([
    [90 * MINUTE + 1, 'Vence en 1 h 31 min', false],
    [24 * 60 * MINUTE, 'Vence el 15/01/2027 a las 12:00', false],
    [0, 'Venció hace 1 min', true],
    [-24 * 60 * MINUTE + MINUTE, 'Venció hace 23 h 59 min', true],
    [-24 * 60 * MINUTE, 'Venció el 13/01/2027 a las 12:00', true],
  ] as const)('%i ms from now reads "%s"', (offset, text, overdue) => {
    expect(urgencyOf(t, at(offset), NOW)).toEqual({ text, overdue });
  });

  it('says nothing of a time that is not one', () => {
    expect(urgencyOf(t, 'mañana', NOW)).toBeNull();
  });

  it('is due today within the next 24 hours, and also once it passed', () => {
    expect(isDueSoon({ dueAt: at(24 * 60 * MINUTE) }, NOW)).toBe(true);
    expect(isDueSoon({ dueAt: at(24 * 60 * MINUTE + 1) }, NOW)).toBe(false);
    expect(isDueSoon({ dueAt: at(-7 * 24 * 60 * MINUTE) }, NOW)).toBe(true);
  });
});

describe('the context of a step', () => {
  it('shows only the codes 07 defines, each with a whole count', () => {
    expect(
      contextTexts(t, [
        { code: 'LateArrivals90Days', value: 1 },
        { code: 'LateArrivals90Days', value: '0' },
        { code: 'LateArrivals90Days', value: -1 },
        { code: 'LateArrivals90Days', value: 2.5 },
        { code: 'Absences', value: 4 },
      ]),
    ).toEqual(['1 retardo en 90 días', '0 retardos en 90 días']);
  });
});
