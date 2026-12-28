import { ApiProblem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  BREAK_END,
  BREAK_START,
  DAY,
  DISPUTED,
  ENTRY,
  EXIT,
  PENDING,
  detail,
  disputed,
  punchOf,
  punches,
  segmentOf,
  workday,
} from '../../test/workdays';
import {
  actorText,
  byDate,
  calendarDayText,
  calendarOf,
  changeOf,
  countOfMetric,
  dayKindChipOf,
  dayKindText,
  dayMarkOf,
  dayStateText,
  employeeDayPath,
  employeeWeekPath,
  failureOf,
  hasEstimated,
  historySearchOf,
  historyViewOf,
  hoursText,
  minutesOfMetric,
  monthRange,
  myDayPath,
  myHistoryPath,
  myWeekPath,
  proposedText,
  proposerText,
  provisionalCausesOf,
  signedDuration,
  spanText,
  statusLook,
  statusText,
  timelineOf,
  validMonth,
  weekRange,
  weekdaysFrom,
} from './workdays';

const t = createI18n().t;

describe('the routes of the workdays', () => {
  it('puts only ids and dates in the address, never a name', () => {
    expect(myDayPath('2026-12-10')).toBe('/mi/historial/2026-12-10');
    expect(myHistoryPath(null)).toBe('/mi/historial');
    expect(myHistoryPath('2026-11')).toBe('/mi/historial?mes=2026-11');
    expect(myWeekPath('2026-12-10')).toBe('/mi/historial?semana=2026-12-10');
    expect(employeeWeekPath('emp/1', null)).toBe('/personas/emp%2F1/jornada');
    expect(employeeWeekPath('emp-1', '2026-12-10')).toBe(
      '/personas/emp-1/jornada?semana=2026-12-10',
    );
    expect(employeeDayPath('emp-1', '2026-12-10')).toBe('/personas/emp-1/jornada/2026-12-10');
  });

  it.each([
    ['2026-11', '2026-11'],
    ['2026-13', null],
    ['2026-1', null],
    ['1999-12', null],
    [null, null],
  ])('reads the month of the address %s as %s', (value, month) => {
    expect(validMonth(value)).toBe(month);
  });
});

describe('the ranges of days', () => {
  it('reads a whole month and shows it up to today', () => {
    expect(monthRange('2026-11', '2026-12-16')).toMatchObject({
      from: '2026-11-01',
      to: '2026-11-30',
    });
    expect(monthRange('2026-11', '2026-12-16').shown).toHaveLength(30);
    const current = monthRange('2026-12', '2026-12-16');
    expect(current.to).toBe('2026-12-31');
    expect(current.shown.at(-1)).toBe('2026-12-16');
    expect(monthRange('2027-01', '2026-12-16').shown).toEqual([]);
  });

  it('starts a week on the first day of the tenant, never a constant', () => {
    expect(weekRange('2026-12-10', 1, '2026-12-16')).toEqual({
      from: '2026-12-07',
      to: '2026-12-13',
      shown: [
        '2026-12-07',
        '2026-12-08',
        '2026-12-09',
        '2026-12-10',
        '2026-12-11',
        '2026-12-12',
        '2026-12-13',
      ],
    });
    expect(weekRange('2026-12-10', 7, '2026-12-16')).toMatchObject({
      from: '2026-12-06',
      to: '2026-12-12',
    });
    expect(weekRange('2026-12-16', 1, '2026-12-16').shown).toEqual([
      '2026-12-14',
      '2026-12-15',
      '2026-12-16',
    ]);
  });

  it('groups the workdays by date, a double shift by its place in the date', () => {
    const second = workday('2026-12-10', { ordinal: '2' });
    const first = workday('2026-12-10', { ordinal: 1 });
    const dates = byDate([second, workday('2026-12-09'), first]);
    expect([...dates.keys()].sort()).toEqual(['2026-12-09', '2026-12-10']);
    expect(dates.get('2026-12-10')).toEqual([first, second]);
  });
});

describe('the hours of a workday', () => {
  it('says the entry and the exit in the zone of the day, an estimated one as estimated', () => {
    expect(hoursText(t, workday())).toBe('08:57 a 19:00 (estimada)');
    expect(spanText(t, workday())).toBe('De 08:57 a 19:00 (estimada)');
  });

  it('says what a workday lacks, without estimating the missing time (RN-025)', () => {
    const day = workday();
    const { segment } = segmentOf(day);
    const open = { ...day, segments: [{ ...segment, end: null }] };
    expect(hoursText(t, open)).toBe('08:57 a — (sin salida)');
    expect(spanText(t, open)).toBe('Desde 08:57, sin salida registrada');
    expect(hoursText(t, { ...day, segments: [] })).toBe('Sin registros');
  });

  it('names the date of an exit after midnight (a night shift)', () => {
    const day = workday();
    const { segment, start, end } = segmentOf(day);
    const night = {
      ...day,
      segments: [
        {
          ...segment,
          start: { ...start, occurredAt: '2026-12-11T04:00:00Z' },
          end: { ...end, occurredAt: '2026-12-11T12:00:00Z', isEstimated: false },
        },
      ],
    };
    expect(spanText(t, night)).toBe('De 22:00 a 06:00 del Viernes 11/12/2026');
  });
});

describe('timelineOf', () => {
  it('orders the punches by their time in force, then by folio, and keeps the invalidated ones (D18)', () => {
    const end = punchOf(BREAK_END);
    const invalidated = { ...end, punchId: 'x', folio: 'MX-000099', status: 'Invalidated' };
    const timeline = timelineOf(
      detail({
        punches: [punchOf(EXIT), end, invalidated, punchOf(BREAK_START), punchOf(ENTRY)],
      }),
    );
    expect(timeline.entries.map((entry) => entry.punch.punchId)).toEqual([
      ENTRY,
      BREAK_START,
      'x',
      BREAK_END,
      EXIT,
    ]);
  });

  it('gives each punch the corrections that change it and its notes, and keeps apart the ones that touch none', () => {
    const timeline = timelineOf(detail());
    const byPunch = new Map(timeline.entries.map((entry) => [entry.punch.punchId, entry]));
    expect(byPunch.get(EXIT)?.corrections.map((item) => item.correctionId)).toEqual([DISPUTED]);
    expect(byPunch.get(BREAK_END)?.notes).toHaveLength(1);
    expect(byPunch.get(ENTRY)?.corrections).toEqual([]);
    expect(timeline.others.map((item) => item.correctionId)).toEqual([PENDING]);
  });

  it('gives the punch a correction created to it (an AddPunch applied)', () => {
    const added = { ...disputed(), kind: 'AddPunch', targetPunchId: null, createdPunchId: ENTRY };
    const timeline = timelineOf(detail({ corrections: [added] }));
    expect(timeline.entries[0]?.corrections).toEqual([added]);
    expect(timeline.others).toEqual([]);
  });

  it('tells a change of time from a change of type', () => {
    const entry = punchOf(ENTRY);
    expect(changeOf(punchOf(EXIT))).toEqual({ time: true, type: false });
    expect(changeOf(entry)).toEqual({ time: false, type: false });
    expect(changeOf({ ...entry, inForce: { ...entry.inForce, type: 'ClockOut' } })).toEqual({
      time: false,
      type: true,
    });
  });

  it('knows when the day shows an estimated time', () => {
    expect(hasEstimated(detail())).toBe(true);
    const observed = punches().map((punch) => ({
      ...punch,
      original: { ...punch.original, isEstimated: false },
      inForce: { ...punch.inForce, isEstimated: false },
    }));
    const day = workday();
    const plain = {
      ...day,
      segments: day.segments.map((segment) => ({
        ...segment,
        end: segment.end === null ? null : { ...segment.end, isEstimated: false },
        breaks: segment.breaks.map((item) => ({
          ...item,
          start: item.start === null ? null : { ...item.start, isEstimated: false },
        })),
      })),
    };
    expect(hasEstimated(detail({ punches: observed, corrections: [], workdays: [plain] }))).toBe(
      false,
    );
    // A proposed time the API does not tell about is shown "(estimada)" (`proposedText`), so the note goes with it.
    const unknown = disputed();
    unknown.proposed = { ...unknown.proposed, isEstimated: null };
    expect(proposedText(t, unknown, 'America/Mexico_City')).toContain('(estimada)');
    expect(
      hasEstimated(detail({ punches: observed, corrections: [unknown], workdays: [plain] })),
    ).toBe(true);
    // Without a time, nothing of the correction is shown as estimated.
    const typeOnly = disputed();
    typeOnly.proposed = { ...typeOnly.proposed, occurredAt: null, isEstimated: null };
    expect(
      hasEstimated(detail({ punches: observed, corrections: [typeOnly], workdays: [plain] })),
    ).toBe(false);
  });

  it('names each kind of day of Scheduling (RN-041, RN-048), and the holiday only once', () => {
    const day = (dayKind: string, isHoliday: boolean) => dayKindText(t, { dayKind, isHoliday });
    expect(day('Workday', false)).toBe('Laboral');
    expect(day('NonWorkingDay', false)).toBe('No laborable');
    expect(day('RestDay', false)).toBe('Descanso');
    expect(day('Holiday', true)).toBe('Festivo');
    expect(day('Workday', true)).toBe('Laboral, festivo');
    expect(day('RestDay', true)).toBe('Descanso, festivo');
    expect(day('Something', false)).toBe('Otro');
  });
});

describe('the words of a correction', () => {
  it('says a correction resolved by the employer is in dispute, to the worker and to HR (RN-164)', () => {
    const correction = { status: 'EmployerResolved', origin: 'Manager' };
    expect(statusText(t, correction, 'self')).toBe('Aplicada sin tu acuerdo · en disputa');
    expect(statusText(t, correction, 'other')).toBe(
      'Aplicada sin acuerdo del trabajador · en disputa',
    );
    expect(statusLook('EmployerResolved')).toBe('dispute');
  });

  it('tells a proposal the worker did not accept from a request of the worker that was turned down', () => {
    expect(statusText(t, { status: 'Rejected', origin: 'Manager' }, 'other')).toBe(
      'No aceptada por el trabajador',
    );
    expect(statusText(t, { status: 'Rejected', origin: 'Manager' }, 'self')).toBe(
      'No la aceptaste',
    );
    expect(statusText(t, { status: 'Rejected', origin: 'Employee' }, 'self')).toBe('Rechazada');
    expect(statusText(t, { status: 'PendingEmployee', origin: 'Hr' }, 'self')).toBe(
      'Esperando tu respuesta',
    );
    expect(statusText(t, { status: 'Whatever', origin: 'Hr' }, 'self')).toBe('Otro estado');
    expect(statusLook('PendingApproval')).toBe('pending');
    expect(statusLook('Accepted')).toBe('corrected');
    expect(statusLook('Withdrawn')).toBe('invalid');
  });

  it('names who did each step: "ti" to the worker, the system, or a person no longer in the tenant', () => {
    const employee = { kind: 'User', role: 'AffectedEmployee', displayName: 'Ana López' };
    expect(actorText(t, employee, 'self')).toBe('ti');
    expect(actorText(t, employee, 'other')).toBe('Ana López');
    expect(actorText(t, { kind: 'System', role: 'System', displayName: null }, 'other')).toBe(
      'el sistema',
    );
    expect(actorText(t, { kind: 'User', role: 'Hr', displayName: null }, 'other')).toBe(
      'una persona que ya no está en la empresa',
    );
    const request = { ...disputed(), origin: 'Employee' };
    expect(proposerText(t, request, 'self')).toBe('ti');
    expect(proposerText(t, request, 'other')).toBe('Marta Gómez');
  });

  it('says what a correction proposes, an estimated time as estimated', () => {
    const zone = 'America/Mexico_City';
    expect(proposedText(t, disputed(), zone)).toBe('Propone la hora 19:00 (estimada)');
    expect(proposedText(t, { ...disputed(), kind: 'InvalidatePunch' }, zone)).toBe(
      'Propone invalidar el registro',
    );
    expect(
      proposedText(
        t,
        {
          ...disputed(),
          kind: 'ReassignWorkdayDate',
          proposed: { ...disputed().proposed, occurredAt: null, workdayDate: '2026-12-09' },
        },
        zone,
      ),
    ).toBe('Propone pasarlo a la jornada del 09/12/2026');
    // A time the API does not say was observed is never shown as certified.
    expect(
      proposedText(
        t,
        { ...disputed(), proposed: { ...disputed().proposed, isEstimated: null } },
        zone,
      ),
    ).toBe('Propone la hora 19:00 (estimada)');
  });
});

describe('failureOf', () => {
  it('tells a 404 (not found or out of the scope), a 403 and the session that ended (any 401) from anything else', () => {
    const problem = (status: number, code = 'X') => new ApiProblem(status, { status, code });
    expect(failureOf(problem(404))).toBe('notFound');
    expect(failureOf(problem(403))).toBe('forbidden');
    expect(failureOf(problem(401))).toBe('sessionEnded');
    expect(failureOf(problem(401, 'ReauthenticationRequired'))).toBe('sessionEnded');
    expect(failureOf(problem(500))).toBe('other');
  });
});

describe('the views of the history (UX-020 "Semana | Mes")', () => {
  const TODAY = '2026-12-16';
  const view = (search: string) => historyViewOf(new URLSearchParams(search), TODAY);

  it('opens the current month, a month of the address, or the week of any day of it', () => {
    expect(view('')).toEqual({ mode: 'month', month: '2026-12' });
    expect(view('mes=2026-11')).toEqual({ mode: 'month', month: '2026-11' });
    expect(view('mes=2026-13')).toEqual({ mode: 'month', month: '2026-12' });
    expect(view('semana=2026-12-10')).toEqual({ mode: 'week', day: '2026-12-10' });
    expect(view('semana=2026-02-30')).toEqual({ mode: 'month', month: '2026-12' });
    expect(view('semana=2026-12-10&mes=2026-11')).toEqual({ mode: 'week', day: '2026-12-10' });
  });

  it('writes the address of each view, the current month without one', () => {
    expect(historySearchOf({ mode: 'month', month: '2026-12' }, TODAY)).toEqual({});
    expect(historySearchOf({ mode: 'month', month: '2026-11' }, TODAY)).toEqual({ mes: '2026-11' });
    expect(historySearchOf({ mode: 'week', day: TODAY }, TODAY)).toEqual({ semana: TODAY });
  });
});

describe('the calendar of the month', () => {
  it('lays the weeks from the first day of the week of the tenant, never a constant', () => {
    // December 2026 starts on a Tuesday.
    const fromMonday = calendarOf('2026-12', 1);
    expect(fromMonday).toHaveLength(5);
    expect(fromMonday[0]).toEqual([
      null,
      '2026-12-01',
      '2026-12-02',
      '2026-12-03',
      '2026-12-04',
      '2026-12-05',
      '2026-12-06',
    ]);
    expect(fromMonday[4]).toEqual([
      '2026-12-28',
      '2026-12-29',
      '2026-12-30',
      '2026-12-31',
      null,
      null,
      null,
    ]);
    const fromSunday = calendarOf('2026-12', 7);
    expect(fromSunday[0]).toEqual([
      null,
      null,
      '2026-12-01',
      '2026-12-02',
      '2026-12-03',
      '2026-12-04',
      '2026-12-05',
    ]);
    expect(fromSunday.at(-1)).toEqual([
      '2026-12-27',
      '2026-12-28',
      '2026-12-29',
      '2026-12-30',
      '2026-12-31',
      null,
      null,
    ]);
    // February 2026 starts on a Sunday and has 28 days: four whole weeks from Sunday, five from Monday.
    expect(calendarOf('2026-02', 7)).toHaveLength(4);
    expect(
      calendarOf('2026-02', 7)
        .flat()
        .every((date) => date !== null),
    ).toBe(true);
    expect(calendarOf('2026-02', 1)).toHaveLength(5);
  });

  it('names the days of the head in the order of the tenant', () => {
    expect(weekdaysFrom(1)).toEqual([1, 2, 3, 4, 5, 6, 7]);
    expect(weekdaysFrom(7)).toEqual([7, 1, 2, 3, 4, 5, 6]);
    expect(weekdaysFrom(3)).toEqual([3, 4, 5, 6, 7, 1, 2]);
  });

  it('marks each day by what the worker needs to see first, and says every flag in words', () => {
    const day = (flags: string[], overrides = {}) => workday('2026-12-10', { flags, ...overrides });
    expect(dayMarkOf([])).toBe('none');
    expect(dayMarkOf([day([])])).toBe('calculated');
    expect(dayMarkOf([day(['Corrected', 'Disputed'])])).toBe('dispute');
    expect(dayMarkOf([day(['Provisional', 'Incomplete'])])).toBe('incomplete');
    expect(dayMarkOf([day(['Corrected', 'Provisional'])])).toBe('provisional');
    expect(dayMarkOf([day(['Open', 'Corrected'])])).toBe('corrected');
    expect(dayMarkOf([day(['Open', 'NoAgreement'])])).toBe('open');
    expect(dayMarkOf([day(['PostClose', 'Exempt', 'SomethingNew'])])).toBe('calculated');
    // A double shift takes the flags of both.
    expect(dayMarkOf([day([]), day(['Disputed'], { ordinal: 2 })])).toBe('dispute');

    expect(dayStateText(t, [])).toBe('Sin jornada calculada');
    expect(dayStateText(t, [day([])])).toBe('Sin marcas');
    expect(dayStateText(t, [day(['Provisional', 'Corrected', 'Disputed'])])).toBe(
      'Cálculo provisional, Corregido, En disputa',
    );
    expect(
      dayStateText(t, [
        day(['Open', 'Incomplete', 'PostClose', 'NoAgreement', 'Exempt', 'SomethingNew']),
      ]),
    ).toBe(
      'En curso, Incompleta, Ajustada después del cierre, Sin convenio aceptado, Sin control de horario',
    );
    expect(
      dayStateText(t, [day([], { dayKind: 'RestDay' }), day(['Corrected'], { ordinal: 2 })]),
    ).toBe('Descanso, Corregido');
  });

  it('names a day that is not a working one ("Descanso", "Festivo"), and none on a working day', () => {
    expect(dayKindChipOf(t, { dayKind: 'Workday', isHoliday: false })).toBeNull();
    expect(dayKindChipOf(t, { dayKind: 'RestDay', isHoliday: false })).toBe('Descanso');
    expect(dayKindChipOf(t, { dayKind: 'NonWorkingDay', isHoliday: false })).toBe('No laborable');
    expect(dayKindChipOf(t, { dayKind: 'Holiday', isHoliday: true })).toBe('Festivo');
    expect(dayKindChipOf(t, { dayKind: 'Workday', isHoliday: true })).toBe('Festivo');
    expect(dayKindChipOf(t, { dayKind: 'SomethingNew', isHoliday: false })).toBeNull();
  });

  it('names a day of the calendar with the number it shows as a word, so a voice can say it (WCAG 2.5.3)', () => {
    expect(calendarDayText(t, '2026-12-07')).toBe('Lunes 7 de diciembre de 2026');
    expect(calendarDayText(t, '2026-12-10')).toBe('Jueves 10 de diciembre de 2026');
    expect(calendarDayText(t, '2027-01-01')).toBe('Viernes 1 de enero de 2027');
  });
});

describe('the causes of «Cálculo provisional» (RN-031; BLK-F1-016 16d)', () => {
  const STRAY = '0190a000-0000-7000-8000-000000000305';
  const outOfSequence = {
    code: 'OutOfSequence',
    punchType: null,
    punchId: STRAY,
    breakType: null,
    expectedMinutes: null,
    overMinutes: null,
  };
  const now = (status: Record<string, string>) =>
    [...punches(), { ...punchOf(ENTRY), punchId: STRAY }].map((punch) => ({
      punchId: punch.punchId,
      status: status[punch.punchId] ?? 'Valid',
    }));

  it('are the ones the data of the day prove, each from its own, in the order they are shown', () => {
    const provisional = (overrides = {}) => workday(DAY, { flags: ['Provisional'], ...overrides });

    expect(provisionalCausesOf(provisional(), now({ [EXIT]: 'UnderReview' }))).toEqual([
      'UnderReview',
    ]);
    // A punch out of sequence is in no segment: it belongs to the workday by its incident.
    expect(
      provisionalCausesOf(
        provisional({ incidents: [outOfSequence] }),
        now({ [STRAY]: 'UnderReview' }),
      ),
    ).toEqual(['UnderReview', 'OutOfSequence']);
    expect(provisionalCausesOf(provisional({ incidents: [outOfSequence] }), now({}))).toEqual([
      'OutOfSequence',
    ]);
    expect(
      provisionalCausesOf(
        provisional({ flags: ['Provisional', 'UnclassifiedBreakPending'] }),
        now({}),
      ),
    ).toEqual(['UnclassifiedBreakPending']);
    expect(
      provisionalCausesOf(
        provisional({
          flags: ['UnclassifiedBreakPending', 'Provisional'],
          incidents: [outOfSequence],
        }),
        now({ [BREAK_START]: 'UnderReview' }),
      ),
    ).toEqual(['UnderReview', 'OutOfSequence', 'UnclassifiedBreakPending']);
  });

  it('never come from a stale or a foreign status, from the minutes, or for a workday that is not provisional', () => {
    const provisional = workday(DAY, {
      flags: ['Provisional'],
      totals: { ...workday().totals, provisionalMinutes: 558, unclassifiedBreakMinutes: null },
    });
    const stale = {
      ...provisional,
      segments: provisional.segments.map((segment) => ({
        ...segment,
        start: segment.start === null ? null : { ...segment.start, status: 'UnderReview' },
      })),
    };

    // The status of the punch now governs: one validated after the calculation is not a cause, whatever the segment kept.
    expect(provisionalCausesOf(stale, now({}))).toEqual([]);
    // A punch under review of another workday of the date (a double shift) is not one of its punches.
    expect(provisionalCausesOf(provisional, now({ [STRAY]: 'UnderReview' }))).toEqual([]);
    // Neither its minutes nor an unknown break say a cause.
    expect(provisionalCausesOf(provisional, now({}))).toEqual([]);
    expect(
      provisionalCausesOf(
        workday(DAY, { flags: ['UnclassifiedBreakPending'], incidents: [outOfSequence] }),
        now({ [ENTRY]: 'UnderReview', [STRAY]: 'UnderReview' }),
      ),
    ).toEqual([]);
  });
});

describe('the figures of the summary', () => {
  const metric = (numerator: number | string | null) => ({
    value: numerator,
    numerator,
    denominator: null,
    provisional: 0,
    disputed: 0,
  });

  it('reads a count or the minutes of a sum of hours, and never a figure without a source as 0', () => {
    expect(countOfMetric(metric(3))).toBe(3);
    expect(countOfMetric(metric('12'))).toBe(12);
    expect(minutesOfMetric(metric('2290'))).toBe(2290);
    expect(countOfMetric(null)).toBeNull();
    expect(minutesOfMetric(metric(null))).toBeNull();
  });

  it('writes a difference with its sign', () => {
    expect(signedDuration(-470)).toBe('−7 h 50 min');
    expect(signedDuration(70)).toBe('+1 h 10 min');
    expect(signedDuration(0)).toBe('0 min');
  });
});
