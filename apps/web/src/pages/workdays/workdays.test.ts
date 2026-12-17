import { ApiProblem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  BREAK_END,
  BREAK_START,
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
  changeOf,
  dayKindText,
  employeeDayPath,
  employeeWeekPath,
  failureOf,
  hasEstimated,
  hoursText,
  monthRange,
  myDayPath,
  myHistoryPath,
  proposedText,
  proposerText,
  spanText,
  statusLook,
  statusText,
  timelineOf,
  validMonth,
  weekRange,
} from './workdays';

const t = createI18n().t;

describe('the routes of the workdays', () => {
  it('puts only ids and dates in the address, never a name', () => {
    expect(myDayPath('2026-12-10')).toBe('/mi/historial/2026-12-10');
    expect(myHistoryPath(null)).toBe('/mi/historial');
    expect(myHistoryPath('2026-11')).toBe('/mi/historial?mes=2026-11');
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
  it('tells a 404 (not found or out of the scope) and a 403 from anything else', () => {
    const problem = (status: number) => new ApiProblem(status, { status, code: 'X' });
    expect(failureOf(problem(404))).toBe('notFound');
    expect(failureOf(problem(403))).toBe('forbidden');
    expect(failureOf(problem(500))).toBe('other');
  });
});
