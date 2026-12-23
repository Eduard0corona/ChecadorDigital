import { ApiProblem, type ReportFiguresView, type ReportRowView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  DEFAULT_CHOICE,
  backgroundDraft,
  backgroundFailure,
  choiceFromSearch,
  exportFailure,
  exportFileName,
  formatMetric,
  groupText,
  hasFilters,
  isoWeekStart,
  legendOf,
  metricsOf,
  normalized,
  periodRange,
  reportFailure,
  reportParams,
  reportsFor,
  rowsOf,
  searchOf,
  shownMetrics,
  splitsFor,
  todayOf,
  validDate,
  withinReports,
  withoutFilters,
  type ReportChoice,
} from './reports';

const SITE = '0190A000-0000-7000-8000-0000000002A1';
const TEAM = '0190a000-0000-7000-8000-0000000003b1';
const t = createI18n().t;

const choice = (overrides: Partial<ReportChoice> = {}): ReportChoice => ({
  ...DEFAULT_CHOICE,
  ...overrides,
});

describe('the reports each role is offered (04 §4; the API answers 404 to the others)', () => {
  it('offers REP-019 to HR, the admin, the auditor and the executive only, the same list each time', () => {
    for (const roles of [
      ['HrGeneralist'],
      ['TenantAdmin'],
      ['Auditor'],
      ['ExecutiveViewer'],
      ['Manager', 'HrGeneralist'],
    ]) {
      expect(reportsFor(roles)).toEqual(['attendance', 'worked-vs-scheduled', 'record-quality']);
    }

    for (const roles of [['Manager', 'Employee'], ['Payroll'], ['Support'], ['Employee'], []]) {
      expect(reportsFor(roles)).toEqual(['attendance', 'worked-vs-scheduled']);
    }

    expect(reportsFor(['Payroll'])).toBe(reportsFor(['Manager']));
    expect(reportsFor(['Auditor'])).toBe(reportsFor(['HrGeneralist']));
  });

  it('opens attendance, with the filters it takes, for a choice of a report the session is not offered', () => {
    const offered = reportsFor(['Payroll']);
    expect(
      withinReports(choice({ report: 'record-quality', split: 'day', workMode: 'field' }), offered),
    ).toEqual(choice({ split: 'day', workMode: 'field' }));
    const hours = choice({ report: 'worked-vs-scheduled', groupBy: 'team' });
    expect(withinReports(hours, offered)).toBe(hours);
    const quality = choice({ report: 'record-quality' });
    expect(withinReports(quality, reportsFor(['Auditor']))).toBe(quality);
  });
});

describe('the choice in the address (UX-111: filtros en la URL, ids only)', () => {
  it('opens attendance of the month in progress without parameters', () => {
    expect(choiceFromSearch(new URLSearchParams())).toEqual(DEFAULT_CHOICE);
  });

  it('reads every parameter in Spanish, the ids as GUIDs in lower case', () => {
    expect(
      choiceFromSearch(
        new URLSearchParams(
          `reporte=horas&periodo=mes&fecha=2026-11-15&desglose=semana&agrupar=centro&centro=${SITE}&equipo=${TEAM}&modalidad=remoto`,
        ),
      ),
    ).toEqual({
      ...DEFAULT_CHOICE,
      report: 'worked-vs-scheduled',
      date: '2026-11-15',
      split: 'week',
      groupBy: 'workSite',
      workSiteId: SITE.toLowerCase(),
      teamId: TEAM,
      workMode: 'remote',
    });
  });

  it('leaves out what it does not know: a report, a period, a date that does not exist, an id that is not a GUID, a name', () => {
    expect(
      choiceFromSearch(
        new URLSearchParams(
          'reporte=nomina&periodo=anio&fecha=2026-02-30&centro=Planta%20Norte&razonSocial=1&agrupar=nombre&modalidad=hibrido',
        ),
      ),
    ).toEqual(DEFAULT_CHOICE);
    expect(validDate('1999-12-31')).toBeNull();
    expect(validDate('2100-01-01')).toBeNull();
    expect(validDate('2026-12-10')).toBe('2026-12-10');
  });

  it('takes the matrix only with attendance, and then neither a split nor a grouping (07)', () => {
    expect(
      choiceFromSearch(new URLSearchParams('vista=matriz&desglose=dia&agrupar=equipo')),
    ).toEqual({ ...DEFAULT_CHOICE, matrix: true });
    expect(choiceFromSearch(new URLSearchParams('reporte=calidad&vista=matriz')).matrix).toBe(
      false,
    );
  });

  it('takes the splits each period allows: none for a day, by day for a week, by day or week for a month', () => {
    expect(splitsFor('day', false)).toEqual([]);
    expect(splitsFor('week', false)).toEqual(['day']);
    expect(splitsFor('month', false)).toEqual(['day', 'week']);
    expect(splitsFor('month', true)).toEqual([]);
    expect(choiceFromSearch(new URLSearchParams('periodo=semana&desglose=semana')).split).toBe(
      null,
    );
    expect(choiceFromSearch(new URLSearchParams('periodo=dia&desglose=dia')).split).toBe(null);
  });

  it('writes only what differs from the defaults, always in the same order, and without the date for a saved filter', () => {
    const chosen = choice({
      report: 'record-quality',
      period: 'week',
      date: '2026-12-02',
      split: 'day',
      groupBy: 'team',
      teamId: TEAM,
      workMode: 'field',
    });
    expect(searchOf(chosen).toString()).toBe(
      `reporte=calidad&periodo=semana&fecha=2026-12-02&desglose=dia&agrupar=equipo&equipo=${TEAM}&modalidad=campo`,
    );
    expect(searchOf(chosen, false).toString()).toBe(
      `reporte=calidad&periodo=semana&desglose=dia&agrupar=equipo&equipo=${TEAM}&modalidad=campo`,
    );
    expect(choiceFromSearch(searchOf(chosen))).toEqual(chosen);
    expect(searchOf(DEFAULT_CHOICE).toString()).toBe('');
  });

  it('drops after a change what the new report or period does not take', () => {
    expect(normalized(choice({ matrix: true, report: 'worked-vs-scheduled' })).matrix).toBe(false);
    expect(normalized(choice({ period: 'day', split: 'week' })).split).toBeNull();
  });

  it('clears the filters by unit and work mode and keeps the report and the period', () => {
    const narrowed = choice({
      report: 'record-quality',
      period: 'week',
      workSiteId: SITE,
      workMode: 'remote',
    });
    expect(hasFilters(narrowed)).toBe(true);
    const cleared = withoutFilters(narrowed);
    expect(hasFilters(cleared)).toBe(false);
    expect(cleared).toEqual(choice({ report: 'record-quality', period: 'week' }));
  });
});

describe('the dates of a period', () => {
  const today = '2026-12-10';

  it('is today in Mexico City by the clock of the server', () => {
    // 02:00 UTC of the 11th is still the 10th in Mexico City.
    expect(todayOf(Date.parse('2026-12-11T02:00:00Z'))).toBe('2026-12-10');
  });

  it('gives a day, a week from the first day of the tenant, and a month; a period in progress ends today', () => {
    expect(periodRange('day', '2026-12-03', null, today)).toEqual({
      from: '2026-12-03',
      to: '2026-12-03',
      untilToday: false,
    });
    expect(periodRange('week', '2026-12-03', 1, today)).toEqual({
      from: '2026-11-30',
      to: '2026-12-06',
      untilToday: false,
    });
    // A tenant whose week starts on Sunday (week_start_day 7), never a constant.
    expect(periodRange('week', '2026-12-03', 7, today)).toEqual({
      from: '2026-11-29',
      to: '2026-12-05',
      untilToday: false,
    });
    expect(periodRange('month', '2026-11-17', null, today)).toEqual({
      from: '2026-11-01',
      to: '2026-11-30',
      untilToday: false,
    });
    expect(periodRange('month', today, null, today)).toEqual({
      from: '2026-12-01',
      to: '2026-12-10',
      untilToday: true,
    });
    expect(periodRange('week', today, 1, today)).toEqual({
      from: '2026-12-07',
      to: '2026-12-10',
      untilToday: true,
    });
  });

  it('keeps a period ahead whole, waits for the first day of the week, and stays within the dates of 07', () => {
    expect(periodRange('month', '2027-01-05', null, today)).toEqual({
      from: '2027-01-01',
      to: '2027-01-31',
      untilToday: false,
    });
    expect(periodRange('week', today, null, today)).toBeNull();
    expect(periodRange('week', '2000-01-01', 1, today)?.from).toBe('2000-01-01');
  });

  it('reads the first day of the week the API names', () => {
    expect(isoWeekStart('Monday')).toBe(1);
    expect(isoWeekStart('Sunday')).toBe(7);
    expect(isoWeekStart(null)).toBeNull();
    expect(isoWeekStart('Lunes')).toBeNull();
  });
});

describe('the parameters of 07 and the name of the CSV', () => {
  const range = { from: '2026-12-01', to: '2026-12-10', untilToday: true };

  it('send only the dates of a choice without filters', () => {
    expect(reportParams(DEFAULT_CHOICE, range)).toEqual({ from: '2026-12-01', to: '2026-12-10' });
  });

  it('send the view, the split, the grouping, the ids and the work mode chosen, never a name', () => {
    expect(
      reportParams(
        choice({
          split: 'week',
          groupBy: 'manager',
          employerId: TEAM,
          workSiteId: SITE,
          workMode: 'onSite',
        }),
        range,
      ),
    ).toEqual({
      from: '2026-12-01',
      to: '2026-12-10',
      granularity: 'week',
      groupBy: 'manager',
      employerId: TEAM,
      workSiteId: SITE,
      workMode: 'onSite',
    });
    expect(reportParams(choice({ matrix: true }), range)).toEqual({
      from: '2026-12-01',
      to: '2026-12-10',
      view: 'matrix',
    });
  });

  it('ask for the same report in the background (07 POST /exports/reports): its alias, every field written, null when not chosen, in CSV with comma', () => {
    expect(backgroundDraft(DEFAULT_CHOICE, range)).toEqual({
      reportCode: 'attendance',
      from: '2026-12-01',
      to: '2026-12-10',
      granularity: null,
      groupBy: null,
      mode: null,
      view: null,
      employerId: null,
      workSiteId: null,
      departmentId: null,
      teamId: null,
      managerId: null,
      managerReach: null,
      employeeId: null,
      workMode: null,
      format: 'csv',
      separator: 'comma',
    });
    // 32j-2: the format chosen, with the same separator, which the XLSX keeps but does not use.
    expect(backgroundDraft(DEFAULT_CHOICE, range, 'xlsx')).toEqual({
      ...backgroundDraft(DEFAULT_CHOICE, range),
      format: 'xlsx',
    });
    expect(
      backgroundDraft(
        choice({
          report: 'worked-vs-scheduled',
          split: 'week',
          groupBy: 'team',
          departmentId: TEAM,
          teamId: TEAM,
          workMode: 'remote',
        }),
        range,
      ),
    ).toEqual({
      reportCode: 'worked-vs-scheduled',
      from: '2026-12-01',
      to: '2026-12-10',
      granularity: 'week',
      groupBy: 'team',
      mode: null,
      view: null,
      employerId: null,
      workSiteId: null,
      departmentId: TEAM,
      teamId: TEAM,
      managerId: null,
      managerReach: null,
      employeeId: null,
      workMode: 'remote',
      format: 'csv',
      separator: 'comma',
    });
    // The matrix goes by its view, as on screen: the API keeps REP-004 as its code.
    expect(backgroundDraft(choice({ matrix: true }), range)).toMatchObject({
      reportCode: 'attendance',
      view: 'matrix',
    });
    // The same choice is the same body (and keeps its Idempotency-Key).
    expect(JSON.stringify(backgroundDraft(choice({ workSiteId: SITE }), range))).toBe(
      JSON.stringify(backgroundDraft(choice({ workSiteId: SITE }), range)),
    );
  });

  it('names the CSV with the code of 04, as the API does', () => {
    expect(exportFileName(DEFAULT_CHOICE, range)).toBe('REP-005_2026-12-01_2026-12-10.csv');
    expect(exportFileName(choice({ matrix: true }), range)).toBe(
      'REP-004_2026-12-01_2026-12-10.csv',
    );
    expect(exportFileName(choice({ report: 'worked-vs-scheduled' }), range)).toBe(
      'REP-010_2026-12-01_2026-12-10.csv',
    );
    expect(exportFileName(choice({ report: 'record-quality' }), range)).toBe(
      'REP-019_2026-12-01_2026-12-10.csv',
    );
  });
});

describe('the figures (met/v1)', () => {
  const metric = (value: number | null) => ({
    value,
    numerator: null,
    denominator: null,
    provisional: 0,
    disputed: 0,
  });
  const figures = (overrides: Partial<ReportFiguresView> = {}): ReportFiguresView => ({
    workers: 3,
    workerDays: 60,
    attendance: {
      scheduledDays: metric(44),
      expectedDays: null,
      attendanceRate: metric(0.9643),
      daysWithoutRecord: metric(2),
      workedDayRate: metric(null),
      orphanDays: metric(0),
      orphanRate: metric(0),
    },
    workedTime: null,
    recordQuality: null,
    flags: { provisional: 0, corrected: 0, disputed: 0, noAgreement: null },
    ...overrides,
  });

  it('writes counts, rates and durations of 09 §2.5, with the sign of the difference', () => {
    expect(formatMetric('count', 1204)).toBe('1,204');
    expect(formatMetric('rate', 0.9643)).toBe('96.4%');
    expect(formatMetric('hours', 41.5)).toBe('41 h 30 min');
    expect(formatMetric('signedHours', 1.5)).toBe('+1 h 30 min');
    expect(formatMetric('signedHours', -0.25)).toBe('−15 min');
    expect(formatMetric('signedHours', 0)).toBe('0 min');
    expect(formatMetric('minutes', 45)).toBe('45 min');
  });

  it('leaves out a metric without a source (S2), never as 0, and keeps one over an empty base', () => {
    const shown = shownMetrics(metricsOf('attendance'), figures()).map((spec) => spec.key);
    expect(shown).not.toContain('expectedDays');
    expect(shown).toContain('workedDayRate');
    expect(shownMetrics(metricsOf('worked-vs-scheduled'), figures())).toEqual([]);
    expect(metricsOf('unknown-report')).toEqual([]);
  });

  it('names the group without a unit and the unit without a name', () => {
    const row = (groupId: string | null, groupName: string | null): ReportRowView => ({
      groupId,
      groupName,
      periodStart: '2026-12-01',
      periodEnd: '2026-12-10',
      figures: figures(),
      matrix: null,
    });
    expect(groupText(t, 'team', row(null, null))).toBe('Sin equipo');
    expect(groupText(t, 'manager', row(TEAM, null))).toBe('Nombre no disponible');
    expect(groupText(t, 'workSite', row(SITE, 'Planta Norte'))).toBe('Planta Norte');
    expect(
      rowsOf([{ rows: [row(SITE, 'A')] }, { rows: [row(SITE, 'A'), row(TEAM, 'B')] }] as never),
    ).toHaveLength(2);
  });

  it('keeps the legend in the order of the API, without the statuses this web does not know', () => {
    expect(legendOf(['WithoutRecord', 'Attended', 'Absent'])).toEqual([
      'WithoutRecord',
      'Attended',
    ]);
    expect(legendOf(null)).toHaveLength(11);
  });
});

describe('the failures', () => {
  const problem = (status: number, code: string, retryAfter: string | null = null) =>
    new ApiProblem(status, { status, code }, retryAfter);

  it('of a report: 403, 404 of a unit of a filtered report, 422 too large, anything else', () => {
    expect(reportFailure(problem(403, 'Forbidden'), false)).toBe('forbidden');
    expect(reportFailure(problem(404, 'NotFound'), true)).toBe('notFound');
    expect(reportFailure(problem(404, 'NotFound'), false)).toBe('other');
    expect(reportFailure(problem(422, 'ReportTooLarge'), true)).toBe('tooLarge');
    expect(reportFailure(problem(422, 'ReportOptionNotAvailable'), false)).toBe('other');
    expect(reportFailure(problem(500, 'InternalError'), false)).toBe('other');
  });

  it('of an export: 401 reauthentication, 422 too large only for ReportTooLarge, 429 with its seconds, 403', () => {
    expect(exportFailure(problem(401, 'ReauthenticationRequired'))).toEqual({ kind: 'reauth' });
    expect(exportFailure(problem(422, 'ReportTooLarge'))).toEqual({ kind: 'tooLarge' });
    expect(exportFailure(problem(422, 'ReportOptionNotAvailable')).kind).toBe('other');
    expect(exportFailure(problem(429, 'RateLimited', '30'))).toEqual({
      kind: 'rateLimited',
      seconds: 30,
    });
    expect(exportFailure(problem(429, 'RateLimited', 'soon'))).toEqual({
      kind: 'rateLimited',
      seconds: null,
    });
    expect(exportFailure(problem(403, 'Forbidden'))).toEqual({ kind: 'forbidden' });
  });

  it('of a report in the background: 401, no answer, 422 of an option, 403, 404, 409 running or done, 429 with its seconds, anything else', () => {
    expect(backgroundFailure(problem(401, 'ReauthenticationRequired'))).toEqual({
      kind: 'reauth',
    });
    expect(backgroundFailure(new ApiProblem(0, {}))).toEqual({ kind: 'offline' });
    expect(backgroundFailure(problem(422, 'ReportOptionNotAvailable'))).toEqual({
      kind: 'optionNotAvailable',
    });
    expect(backgroundFailure(problem(403, 'Forbidden'))).toEqual({ kind: 'forbidden' });
    expect(backgroundFailure(problem(404, 'NotFound'))).toEqual({ kind: 'notFound' });
    // 07 §1.4: the same key still running (Retry-After) or already done, its answer lost (without it).
    expect(backgroundFailure(problem(409, 'Conflict', '2'))).toEqual({ kind: 'conflict' });
    expect(backgroundFailure(problem(409, 'Conflict'))).toEqual({ kind: 'applied' });
    expect(backgroundFailure(problem(429, 'RateLimited', '60'))).toEqual({
      kind: 'rateLimited',
      seconds: 60,
    });
    expect(backgroundFailure(problem(429, 'RateLimited'))).toEqual({
      kind: 'rateLimited',
      seconds: null,
    });
    const otherOption = problem(422, 'IdempotencyKeyReused');
    expect(backgroundFailure(otherOption)).toEqual({ kind: 'other', problem: otherOption });
    const gateway = problem(502, 'BadGateway');
    expect(backgroundFailure(gateway)).toEqual({ kind: 'other', problem: gateway });
  });
});
