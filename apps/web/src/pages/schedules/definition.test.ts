import { describe, expect, it } from 'vitest';
import {
  DAYS,
  draftOf,
  issuesOf,
  kindOf,
  placeOfScheduleError,
  readSegments,
  targetMinutes,
  windowMinutes,
  type BreakRow,
  type DayRow,
  type ScheduleValues,
} from './definition';

const meal: BreakRow = {
  type: 'Meal',
  from: '14:00',
  to: '15:00',
  minutes: '60',
  computable: false,
  punchRequired: false,
};
const rest: BreakRow = {
  type: 'Rest',
  from: '11:00',
  to: '11:30',
  minutes: '15',
  computable: true,
  punchRequired: true,
};

const day = (
  works: boolean,
  segments: [string, string][] = [['09:00', '18:00']],
  extra: Partial<DayRow> = {},
): DayRow => ({
  works,
  segments: segments.map(([start, end]) => ({ start, end })),
  continuous: false,
  breaks: [],
  ...extra,
});

/** An office week (Monday to Friday, 09:00 to 18:00, with a meal every day), with the overrides given. */
const values = (overrides: Partial<ScheduleValues> = {}): ScheduleValues => ({
  code: 'OFICINA',
  name: 'Oficina',
  validFrom: '2027-01-04',
  mode: 'days',
  days: DAYS.map((code) => day(code !== 'Sat' && code !== 'Sun')),
  sameBreaks: true,
  breaks: [meal],
  flex: {
    bandStart: '07:00',
    bandEnd: '10:00',
    core: false,
    coreStart: '',
    coreEnd: '',
    target: 'daily',
    hours: '8',
    minutes: '',
    days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
  },
  ...overrides,
});

/** The office week with the days given in place of its own (by index, Monday 0). */
const withDays = (rows: Partial<Record<number, DayRow>>, overrides: Partial<ScheduleValues> = {}) =>
  values({
    days: values().days.map((row, index) => rows[index] ?? row),
    ...overrides,
  });

const apiMeal = {
  type: 'Meal',
  window: ['14:00', '15:00'],
  expectedMinutes: 60,
  computable: false,
  punchRequired: false,
};

describe('the segments of a day', () => {
  it('are read as the API reads them: each one at or after the end of the one before, within a day from the first', () => {
    const read = (segments: [string, string][]) =>
      readSegments(segments.map(([start, end]) => ({ start, end })));

    expect(read([['09:00', '18:00']])).toEqual({ span: { start: 540, end: 1080 } });
    expect(
      read([
        ['09:00', '13:00'],
        ['15:00', '19:00'],
      ]),
    ).toEqual({ span: { start: 540, end: 1140 } });
    // A night split shift crosses midnight: 22:00 to 02:00 and 03:00 to 06:00 of the next day.
    expect(
      read([
        ['22:00', '02:00'],
        ['03:00', '06:00'],
      ]),
    ).toEqual({ span: { start: 1320, end: 1800 } });
    // The segment after it touches its end: allowed.
    expect(
      read([
        ['09:00', '13:00'],
        ['13:00', '14:00'],
      ]),
    ).toEqual({ span: { start: 540, end: 840 } });
    // A segment that starts before the previous one ends falls on the next day: more than a day.
    expect(
      read([
        ['09:00', '13:00'],
        ['12:00', '14:00'],
      ]),
    ).toEqual({ problem: 'span', index: 1 });
    expect(read([['09:00', '09:00']])).toEqual({ problem: 'same', index: 0 });
    expect(
      read([
        ['09:00', '13:00'],
        ['', '19:00'],
      ]),
    ).toEqual({ problem: 'time', index: 1 });
    expect(read([['24:00', '09:00']])).toEqual({ problem: 'time', index: 0 });
  });

  it('measures a window and a target as the API does', () => {
    expect(windowMinutes({ from: '14:00', to: '15:00' })).toBe(60);
    expect(windowMinutes({ from: '23:30', to: '00:30' })).toBe(60);
    expect(windowMinutes({ from: '13:00', to: '13:00' })).toBe(1440);
    expect(windowMinutes({ from: '', to: '15:00' })).toBeNull();
    expect(targetMinutes({ hours: '8', minutes: '' })).toBe(480);
    expect(targetMinutes({ hours: ' 7 ', minutes: '30' })).toBe(450);
    expect(targetMinutes({ hours: '8', minutes: '60' })).toBeNull();
    expect(targetMinutes({ hours: '', minutes: '30' })).toBeNull();
    expect(targetMinutes({ hours: '8.5', minutes: '' })).toBeNull();
  });
});

describe('the body of a new template', () => {
  it('sends an office week as a fixed template with its meal every day worked', () => {
    const office = { segments: [{ start: '09:00', end: '18:00' }], breaks: [apiMeal] };
    expect(draftOf(values())).toEqual({
      code: 'OFICINA',
      name: 'Oficina',
      kind: 'Fixed',
      validFrom: '2027-01-04',
      definition: { days: { Mon: office, Tue: office, Wed: office, Thu: office, Fri: office } },
    });
  });

  it('sends the segments of a split shift in order, and leaves out the breaks when there are none', () => {
    const split = withDays(
      Object.fromEntries(
        [0, 1, 2, 3, 4].map((index) => [
          index,
          day(true, [
            ['09:00', '13:00'],
            ['15:00', '19:00'],
          ]),
        ]),
      ),
      { breaks: [] },
    );

    const draft = draftOf(split);
    expect(draft.kind).toBe('Fixed');
    expect(draft.definition).toEqual({
      days: Object.fromEntries(
        ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'].map((code) => [
          code,
          {
            segments: [
              { start: '09:00', end: '13:00' },
              { start: '15:00', end: '19:00' },
            ],
          },
        ]),
      ),
    });
  });

  it('is weekly variable when a day has other segments, other breaks or another continuity', () => {
    expect(kindOf(withDays({ 5: day(true, [['09:00', '14:00']]) }))).toBe('WeeklyVariable');
    expect(kindOf(withDays({ 0: day(true, [['09:00', '18:00']], { continuous: true }) }))).toBe(
      'WeeklyVariable',
    );
    expect(
      kindOf(
        values({
          sameBreaks: false,
          days: values().days.map((row, index) => ({
            ...row,
            breaks: index === 0 ? [meal, rest] : [meal],
          })),
        }),
      ),
    ).toBe('WeeklyVariable');
    // The days not worked say nothing, whatever their hours.
    expect(kindOf(withDays({ 6: day(false, [['07:00', '15:00']]) }))).toBe('Fixed');
    expect(kindOf(values({ days: values().days.map((row) => ({ ...row, works: false })) }))).toBe(
      'Fixed',
    );
  });

  it('sends the breaks of each day when each day has its own, and continuous only on the days that are', () => {
    const draft = draftOf(
      values({
        sameBreaks: false,
        days: DAYS.map((code, index) =>
          day(index < 2, [['09:00', '18:00']], {
            breaks: code === 'Mon' ? [meal, rest] : [],
            continuous: code === 'Tue',
          }),
        ),
      }),
    );

    expect(draft.kind).toBe('WeeklyVariable');
    expect(draft.definition).toEqual({
      days: {
        Mon: {
          segments: [{ start: '09:00', end: '18:00' }],
          breaks: [
            apiMeal,
            {
              type: 'Rest',
              window: ['11:00', '11:30'],
              expectedMinutes: 15,
              computable: true,
              punchRequired: true,
            },
          ],
        },
        Tue: { segments: [{ start: '09:00', end: '18:00' }], continuous: true },
      },
    });
  });

  it('sends a flexible template with the names of the API: its band, its core hours, one target, its days from Monday and its breaks', () => {
    const daily = draftOf(
      values({
        mode: 'Flexible',
        breaks: [meal],
        flex: {
          bandStart: '07:00',
          bandEnd: '10:00',
          core: true,
          coreStart: '10:00',
          coreEnd: '15:00',
          target: 'daily',
          hours: '8',
          minutes: '30',
          days: ['Fri', 'Mon', 'Wed'],
        },
      }),
    );
    expect(daily).toEqual({
      code: 'OFICINA',
      name: 'Oficina',
      kind: 'Flexible',
      validFrom: '2027-01-04',
      definition: {
        flex: {
          bandStart: '07:00',
          bandEnd: '10:00',
          coreStart: '10:00',
          coreEnd: '15:00',
          targetDailyMinutes: 510,
          days: ['Mon', 'Wed', 'Fri'],
          breaks: [apiMeal],
        },
      },
    });

    const weekly = draftOf(
      values({
        mode: 'Flexible',
        breaks: [],
        flex: {
          ...values().flex,
          core: false,
          coreStart: '10:00',
          target: 'weekly',
          hours: '40',
          minutes: '',
        },
      }),
    );
    expect(weekly.definition).toEqual({
      flex: {
        bandStart: '07:00',
        bandEnd: '10:00',
        targetWeeklyMinutes: 2400,
        days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
      },
    });
  });

  it('sends a template without a schedule without a definition, whatever the form holds', () => {
    expect(draftOf(values({ mode: 'Unscheduled' }))).toEqual({
      code: 'OFICINA',
      name: 'Oficina',
      kind: 'Unscheduled',
      validFrom: '2027-01-04',
      definition: null,
    });
  });
});

describe('what the form checks before sending', () => {
  it('asks for a day worked and readable segments on each one', () => {
    expect(
      issuesOf(values({ days: values().days.map((row) => ({ ...row, works: false })) })),
    ).toEqual([{ kind: 'noDay' }]);
    expect(
      issuesOf(
        withDays({
          0: day(true, [['09:00', '09:00']]),
          2: day(true, [
            ['09:00', '13:00'],
            ['12:00', '14:00'],
          ]),
          // A day not worked is not checked.
          5: day(false, [['', '']]),
        }),
      ),
    ).toEqual([
      { kind: 'segment', day: 0, index: 0, problem: 'same' },
      { kind: 'segment', day: 2, index: 1, problem: 'span' },
    ]);
  });

  it('checks the window of a break of every day against each day worked, and names the days it misses', () => {
    const issues = issuesOf(withDays({ 5: day(true, [['07:00', '11:00']]) }));

    expect(issues).toEqual([
      { kind: 'break', owner: null, index: 0, field: 'from', problem: 'outside', days: ['Sat'] },
    ]);
  });

  it('checks the breaks of each day against that day only', () => {
    const issues = issuesOf(
      values({
        sameBreaks: false,
        days: DAYS.map((_, index) =>
          day(index < 2, [['09:00', '13:00']], {
            breaks:
              index === 0
                ? [meal]
                : [
                    { ...rest, minutes: '45' },
                    { ...rest, type: 'Lactation', computable: false, minutes: '30' },
                  ],
          }),
        ),
      }),
    );

    expect(issues).toEqual([
      { kind: 'break', owner: 0, index: 0, field: 'from', problem: 'outside', days: ['Mon'] },
      { kind: 'break', owner: 1, index: 0, field: 'minutes', problem: 'minutes' },
      { kind: 'break', owner: 1, index: 1, field: 'computable', problem: 'lactation' },
    ]);
  });

  it('checks a window, minutes from 1 to its length, and reads a window over midnight at its occurrence', () => {
    const night = withDays(
      Object.fromEntries([0, 1, 2, 3, 4].map((index) => [index, day(true, [['22:00', '06:00']])])),
      {
        breaks: [
          { ...meal, from: '02:00', to: '03:00', minutes: '61' },
          { ...meal, to: '' },
        ],
      },
    );

    expect(issuesOf(night)).toEqual([
      { kind: 'break', owner: null, index: 0, field: 'minutes', problem: 'minutes' },
      { kind: 'break', owner: null, index: 1, field: 'from', problem: 'time' },
    ]);
  });

  it('checks a flexible template as the API does', () => {
    const flex = (overrides: Partial<ScheduleValues['flex']>, breaks: BreakRow[] = []) =>
      issuesOf(values({ mode: 'Flexible', breaks, flex: { ...values().flex, ...overrides } }));

    expect(flex({})).toEqual([]);
    expect(flex({ bandStart: '', bandEnd: '' })).toEqual([
      { kind: 'flex', field: 'bandStart' },
      { kind: 'flex', field: 'bandEnd' },
    ]);
    expect(flex({ bandEnd: '07:00' })).toEqual([{ kind: 'flex', field: 'bandEnd' }]);
    // The core hours start within the band (at its close at the latest) and end at another hour.
    expect(flex({ core: true, coreStart: '10:00', coreEnd: '15:00' })).toEqual([]);
    expect(flex({ core: true, coreStart: '10:01', coreEnd: '15:00' })).toEqual([
      { kind: 'flex', field: 'coreStart' },
    ]);
    expect(flex({ core: true, coreStart: '09:00', coreEnd: '09:00' })).toEqual([
      { kind: 'flex', field: 'coreEnd' },
    ]);
    expect(flex({ core: true, coreStart: '', coreEnd: '' })).toEqual([
      { kind: 'flex', field: 'coreStart' },
      { kind: 'flex', field: 'coreEnd' },
    ]);
    // A target of 1 minute to a day, or to a week.
    expect(flex({ hours: '0', minutes: '' })).toEqual([{ kind: 'flex', field: 'target' }]);
    expect(flex({ hours: '24', minutes: '' })).toEqual([]);
    expect(flex({ hours: '24', minutes: '1' })).toEqual([{ kind: 'flex', field: 'target' }]);
    expect(flex({ target: 'weekly', hours: '168', minutes: '' })).toEqual([]);
    expect(flex({ target: 'weekly', hours: '168', minutes: '1' })).toEqual([
      { kind: 'flex', field: 'target' },
    ]);
    expect(flex({ days: [] })).toEqual([{ kind: 'flex', field: 'days' }]);
    // The windows of a flexible template always fall within the 24 hours from its band: only their minutes are checked.
    expect(flex({}, [{ ...meal, from: '01:00', to: '02:00' }])).toEqual([]);
    // The daily target and the breaks that do not count as time worked fit in a day.
    expect(flex({ hours: '23' }, [rest, { ...meal, minutes: '60' }, meal])).toEqual([
      { kind: 'flexBreaks', index: 1 },
    ]);
    expect(flex({ hours: '23' }, [{ ...meal, minutes: '60' }])).toEqual([]);
  });

  it('checks nothing of a template without a schedule', () => {
    expect(
      issuesOf(
        values({
          mode: 'Unscheduled',
          days: values().days.map((row) => ({ ...row, works: false })),
        }),
      ),
    ).toEqual([]);
  });
});

describe('the errors of the API', () => {
  it('go where the form shows them', () => {
    const places = Object.fromEntries(
      [
        'code',
        'name',
        'validFrom',
        'acceptWarnings',
        'kind',
        'definition',
        'definition.days',
        'definition.days.Sat',
        'definition.days.Sun.segments',
        'definition.days.Mon.breaks',
        'definition.days.Tue.segments[1]',
        'definition.days.Tue.segments[0].start',
        'definition.days.Tue.segments[2].end',
        'definition.days.Wed.breaks[0]',
        'definition.days.Wed.breaks[1].type',
        'definition.days.Wed.breaks[0].window',
        'definition.days.Wed.breaks[0].window[1]',
        'definition.days.Wed.breaks[0].expectedMinutes',
        'definition.days.Wed.breaks[0].computable',
        'definition.days.Wed.breaks[0].punchRequired',
        'definition.flex',
        'definition.flex.bandStart',
        'definition.flex.bandEnd',
        'definition.flex.coreStart',
        'definition.flex.coreEnd',
        'definition.flex.targetDailyMinutes',
        'definition.flex.targetWeeklyMinutes',
        'definition.flex.days',
        'definition.flex.days[3]',
        'definition.flex.breaks',
        'definition.flex.breaks[2].expectedMinutes',
        'definition.days.Mon.continuous',
        'definition.days.Mon.segments[0].other',
        'definition.flex.other',
        'body',
      ].map((path) => [path, placeOfScheduleError(path)]),
    );

    expect(places).toEqual({
      code: { place: 'field', field: 'code' },
      name: { place: 'field', field: 'name' },
      validFrom: { place: 'field', field: 'validFrom' },
      acceptWarnings: { place: 'warnings' },
      kind: { place: 'kind' },
      definition: { place: 'kind' },
      'definition.days': { place: 'week' },
      'definition.days.Sat': { place: 'day', day: 'Sat', problem: 'overlap' },
      'definition.days.Sun.segments': { place: 'day', day: 'Sun', problem: 'span' },
      'definition.days.Mon.breaks': { place: 'day', day: 'Mon', problem: 'breaks' },
      'definition.days.Tue.segments[1]': {
        place: 'segment',
        day: 'Tue',
        index: 1,
        part: 'segment',
      },
      'definition.days.Tue.segments[0].start': {
        place: 'segment',
        day: 'Tue',
        index: 0,
        part: 'hour',
      },
      'definition.days.Tue.segments[2].end': {
        place: 'segment',
        day: 'Tue',
        index: 2,
        part: 'hour',
      },
      'definition.days.Wed.breaks[0]': { place: 'break', day: 'Wed', index: 0, field: 'other' },
      'definition.days.Wed.breaks[1].type': { place: 'break', day: 'Wed', index: 1, field: 'type' },
      'definition.days.Wed.breaks[0].window': {
        place: 'break',
        day: 'Wed',
        index: 0,
        field: 'window',
      },
      'definition.days.Wed.breaks[0].window[1]': {
        place: 'break',
        day: 'Wed',
        index: 0,
        field: 'windowHour',
      },
      'definition.days.Wed.breaks[0].expectedMinutes': {
        place: 'break',
        day: 'Wed',
        index: 0,
        field: 'minutes',
      },
      'definition.days.Wed.breaks[0].computable': {
        place: 'break',
        day: 'Wed',
        index: 0,
        field: 'computable',
      },
      'definition.days.Wed.breaks[0].punchRequired': {
        place: 'break',
        day: 'Wed',
        index: 0,
        field: 'other',
      },
      'definition.flex': { place: 'flex', field: 'target' },
      'definition.flex.bandStart': { place: 'flex', field: 'bandStart' },
      'definition.flex.bandEnd': { place: 'flex', field: 'bandEnd' },
      'definition.flex.coreStart': { place: 'flex', field: 'coreStart' },
      'definition.flex.coreEnd': { place: 'flex', field: 'coreEnd' },
      'definition.flex.targetDailyMinutes': { place: 'flex', field: 'target' },
      'definition.flex.targetWeeklyMinutes': { place: 'flex', field: 'target' },
      'definition.flex.days': { place: 'flex', field: 'days' },
      'definition.flex.days[3]': { place: 'flex', field: 'days' },
      'definition.flex.breaks': { place: 'flexBreaks' },
      'definition.flex.breaks[2].expectedMinutes': {
        place: 'break',
        day: null,
        index: 2,
        field: 'minutes',
      },
      // What the form never sends has no control: the standard error.
      'definition.days.Mon.continuous': { place: 'general' },
      'definition.days.Mon.segments[0].other': { place: 'general' },
      'definition.flex.other': { place: 'general' },
      body: { place: 'general' },
    });
  });
});
