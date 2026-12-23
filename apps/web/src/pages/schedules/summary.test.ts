import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import { DAYS, draftOf, type ScheduleValues } from './definition';
import { dayList, describeSchedule, readSchedule } from './summary';

const t = createI18n().t;

const values = (overrides: Partial<ScheduleValues> = {}): ScheduleValues => ({
  code: 'A',
  name: 'A',
  validFrom: '2027-01-04',
  mode: 'days',
  days: DAYS.map((code) => ({
    works: code !== 'Sat' && code !== 'Sun',
    segments: [{ start: '09:00', end: '18:00' }],
    continuous: false,
    breaks: [],
  })),
  sameBreaks: true,
  breaks: [],
  flex: {
    bandStart: '07:00',
    bandEnd: '10:00',
    core: true,
    coreStart: '10:00',
    coreEnd: '15:00',
    target: 'daily',
    hours: '8',
    minutes: '',
    days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
  },
  ...overrides,
});

describe('the schedule of a template in the list', () => {
  it('reads back what the form sends, for every kind', () => {
    expect(readSchedule(draftOf(values()).definition)).toEqual({
      kind: 'days',
      days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'].map((day) => ({
        day,
        segments: [{ start: '09:00', end: '18:00' }],
      })),
    });
    expect(readSchedule(draftOf(values({ mode: 'Flexible' })).definition)).toEqual({
      kind: 'flex',
      band: { start: '07:00', end: '10:00' },
      core: { start: '10:00', end: '15:00' },
      target: { per: 'daily', minutes: 480 },
      days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
    });
    // A template without a schedule sends no definition; the API stores no day.
    expect(draftOf(values({ mode: 'Unscheduled' })).definition).toBeNull();
    expect(readSchedule({ days: {} })).toEqual({ kind: 'none' });
  });

  it('reads a flexible template as the API stores it, and nothing it cannot read', () => {
    expect(
      readSchedule({
        flex: {
          bandStart: '06:00',
          bandEnd: '09:00',
          coreStart: null,
          coreEnd: null,
          targetWeeklyMinutes: 2400,
          days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'],
          breaks: [],
        },
      }),
    ).toEqual({
      kind: 'flex',
      band: { start: '06:00', end: '09:00' },
      core: null,
      target: { per: 'weekly', minutes: 2400 },
      days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'],
    });
    expect(readSchedule(null)).toBeNull();
    expect(readSchedule('{}')).toBeNull();
    expect(readSchedule({ flex: { bandStart: '06:00' } })).toBeNull();
    expect(
      readSchedule({
        flex: { bandStart: '06:00', bandEnd: '09:00', days: ['Lun'], targetDailyMinutes: 480 },
      }),
    ).toBeNull();
    expect(readSchedule({ days: { Mon: { segments: 'none' } } })).toBeNull();
  });

  it('says the days in a sentence, with a range for three or more in a row', () => {
    expect(dayList(t, ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'])).toBe('lunes a viernes');
    expect(dayList(t, ['Mon', 'Wed', 'Fri'])).toBe('lunes, miércoles y viernes');
    expect(dayList(t, ['Sat', 'Sun'])).toBe('sábado y domingo');
    expect(dayList(t, ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri'])).toBe(
      'lunes a viernes y domingo',
    );
    expect(dayList(t, ['Thu'])).toBe('jueves');
    expect(dayList(t, [])).toBe('');
  });

  it('describes each kind from its definition', () => {
    const split = {
      segments: [
        { start: '09:00', end: '13:00' },
        { start: '15:00', end: '19:00' },
      ],
    };
    const office = { segments: [{ start: '09:00', end: '18:00' }] };

    expect(
      describeSchedule(
        t,
        readSchedule({ days: { Mon: office, Tue: office, Wed: office, Thu: office, Fri: office } }),
      ),
    ).toBe('Lunes a viernes, 09:00 a 18:00');
    expect(
      describeSchedule(
        t,
        readSchedule({
          days: {
            Mon: office,
            Tue: office,
            Wed: office,
            Thu: office,
            Fri: office,
            Sat: { segments: [{ start: '09:00', end: '14:00' }] },
          },
        }),
      ),
    ).toBe('Lunes a viernes, 09:00 a 18:00; sábado, 09:00 a 14:00');
    expect(
      describeSchedule(
        t,
        readSchedule({ days: { Mon: split, Tue: split, Wed: split, Thu: split, Fri: split } }),
      ),
    ).toBe('Partido: lunes a viernes, 09:00 a 13:00 y 15:00 a 19:00');
    expect(
      describeSchedule(t, readSchedule(draftOf(values({ mode: 'Flexible' })).definition)),
    ).toBe(
      'Banda de entrada de 07:00 a 10:00; horas núcleo de 10:00 a 15:00; 8 h 00 min al día; lunes a viernes',
    );
    expect(
      describeSchedule(
        t,
        readSchedule({
          flex: {
            bandStart: '06:00',
            bandEnd: '09:00',
            coreStart: null,
            coreEnd: null,
            targetWeeklyMinutes: 2400,
            days: ['Mon', 'Wed', 'Fri'],
            breaks: [],
          },
        }),
      ),
    ).toBe(
      'Banda de entrada de 06:00 a 09:00; 40 h 00 min a la semana; lunes, miércoles y viernes',
    );
    expect(describeSchedule(t, readSchedule({ days: {} }))).toBe('Sin días ni horas programados');
    expect(describeSchedule(t, readSchedule(null))).toBe('Definición no disponible');
  });
});
