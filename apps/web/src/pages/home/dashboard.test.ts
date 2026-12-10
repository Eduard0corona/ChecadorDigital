import type {
  ReportMetricView,
  ReportRecordQualityView,
  ReportView,
  TodayBoardCounters,
  TodayBoardView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  countOf,
  isEmptyTenant,
  monthToDate,
  nextBoardState,
  qualityTiles,
  readsRecordQuality,
  todayTiles,
  updatedText,
} from './dashboard';

const t = createI18n().t;

const counters = (overrides: Partial<TodayBoardCounters> = {}): TodayBoardCounters => ({
  scheduled: 4,
  present: 3,
  working: 2,
  onBreak: 1,
  notRegistered: 1,
  remote: 1,
  underReview: 1,
  missingPunches: 1,
  withoutAgreement: 2,
  late: null,
  lateNotified: null,
  absentJustified: null,
  traveling: null,
  alerts: null,
  kiosksOffline: null,
  ...overrides,
});

const board = (overrides: Partial<TodayBoardView> = {}): TodayBoardView => ({
  asOf: '2026-12-10T15:00:00Z',
  date: '2026-12-10',
  metricVersion: 'met/v1',
  counters: counters(),
  presenceRate: { value: 0.75, numerator: 3, denominator: 4 },
  ...overrides,
});

const metric = (value: number | string | null): ReportMetricView => ({
  value,
  numerator: null,
  denominator: null,
  provisional: 0,
  disputed: 0,
});

/** REP-019 with the metrics the daily fact carries; the ones without a source in null (S2). */
const recordQuality = (
  overrides: Partial<ReportRecordQualityView> = {},
): ReportRecordQualityView => ({
  incompleteWorkdays: metric(5),
  daysWithPunches: metric(120),
  incompleteRate: metric(0.0417),
  overdueIncomplete: null,
  punches: metric(480),
  validRate: metric(0.97),
  underReviewRate: metric(0.01),
  enteredUnderReviewRate: metric(0.02),
  invalidatedRate: metric(0),
  byCorrectionRate: metric(0.01),
  rejectedAttempts: null,
  correctedWorkdayRate: metric(0.02),
  disputedWorkdays: metric(2),
  disputedRate: metric(0.0167),
  disputedMinutes: metric(95),
  withoutConsent: null,
  agreementCut: '2026-12-10',
  agreementRate: metric(0.9111),
  pendingReacceptance: metric(2),
  withoutAgreement: metric(2),
  noAgreementWorkdayRate: metric(0.04),
  workedDayRate: metric(0.9),
  orphanDays: metric(1),
  orphanRate: metric(0.01),
  orphansOpen: metric(1),
  orphansClosedUnresolved: metric(0),
  orphansResolved: null,
  ...overrides,
});

/** REP-019 of the month in progress, with its totals. */
const report = (
  quality: ReportRecordQualityView | null = recordQuality(),
  workerDays: number | string = 450,
): ReportView => ({
  reportCode: 'REP-019',
  alias: 'record-quality',
  metricVersion: 'met/v1',
  asOf: '2026-12-10T14:45:00Z',
  dataAsOf: '2026-12-10T14:40:00Z',
  from: '2026-12-01',
  to: '2026-12-10',
  granularity: 'period',
  groupBy: null,
  mode: 'current',
  view: 'summary',
  weekStart: null,
  filters: {
    employerId: null,
    workSiteId: null,
    departmentId: null,
    teamId: null,
    managerId: null,
    managerReach: null,
    employeeId: null,
    workMode: null,
  },
  notices: ['AuthorizedAbsencesNotRecorded', 'EnforceabilityNotEvaluated'],
  provisional: 0,
  disputed: 0,
  totals: {
    workers: 45,
    workerDays,
    attendance: null,
    workedTime: null,
    recordQuality: quality,
    flags: { provisional: 0, corrected: 3, disputed: 2, noAgreement: 18 },
  },
  highlights: [],
  legend: null,
  columns: null,
  rowCount: 1,
  rows: [],
  nextCursor: null,
});

describe('the row "Hoy" (UX-070)', () => {
  it('gives the tiles with a source, in the order of UX-070, and leaves out the counters the API gives as null (S2)', () => {
    expect(todayTiles(t, counters())).toEqual([
      {
        key: 'present',
        label: 'Presentes / Programados',
        value: '3/4',
        valueText: '3 de 4',
      },
      { key: 'notRegistered', label: 'Sin registrar', value: '1' },
      { key: 'underReview', label: 'En revisión', value: '1' },
    ]);
  });

  it('shows a counter that arrives, a zero as 0, and the counts of the API as text (int64) with thousands', () => {
    expect(
      todayTiles(
        t,
        counters({
          scheduled: '1250',
          present: '1204',
          notRegistered: 0,
          late: 14,
          underReview: null,
          kiosksOffline: '1',
        }),
      ).map((tile) => [tile.label, tile.value, tile.valueText]),
    ).toEqual([
      ['Presentes / Programados', '1,204/1,250', '1,204 de 1,250'],
      ['Sin registrar', '0', undefined],
      ['Retardos', '14', undefined],
      ['Kioscos sin conexión', '1', undefined],
    ]);
  });

  it('never has a tile "Ausentes" nor the word "Falta": the board has no source for them (BLK-F2-010)', () => {
    const labels = todayTiles(t, counters({ absentJustified: 3 })).map((tile) => tile.label);

    expect(labels).not.toContain('Ausentes');
    expect(labels.join(' ')).not.toMatch(/Falta/);
  });
});

describe('the row "Defendibilidad del registro" (UX-070, REP-019)', () => {
  it('gives % con convenio aceptado, jornadas en disputa and jornadas incompletas, in the order of UX-070', () => {
    expect(qualityTiles(t, recordQuality())).toEqual([
      { key: 'agreementRate', label: 'Convenio aceptado', value: '91.1%' },
      { key: 'disputedWorkdays', label: 'Jornadas en disputa', value: '2' },
      { key: 'incompleteWorkdays', label: 'Jornadas incompletas', value: '5' },
    ]);
  });

  it('leaves out a metric without a source, and shows a rate over an empty base as no value, never 0 %', () => {
    expect(
      qualityTiles(
        t,
        recordQuality({
          agreementRate: metric(null),
          disputedWorkdays: null,
          incompleteWorkdays: null,
        }),
      ),
    ).toEqual([{ key: 'agreementRate', label: 'Convenio aceptado', value: null }]);
    expect(qualityTiles(t, null)).toEqual([]);
  });

  it('is read by HR, the tenant admin, the auditor and the executive only (04 §4), whatever other roles the session has', () => {
    for (const role of ['HrGeneralist', 'TenantAdmin', 'Auditor', 'ExecutiveViewer']) {
      expect(readsRecordQuality([role])).toBe(true);
      expect(readsRecordQuality(['Manager', role])).toBe(true);
    }
    for (const role of ['Manager', 'Payroll', 'Employee', 'PlatformSupport', 'HR']) {
      expect(readsRecordQuality([role])).toBe(false);
    }
    expect(readsRecordQuality([])).toBe(false);
  });
});

describe('a new tenant (UX-070 "vacío")', () => {
  it('is empty without worker-days this month and without anybody today', () => {
    const zero = board({ counters: counters({ scheduled: 0, present: 0, notRegistered: 0 }) });

    expect(isEmptyTenant(report(recordQuality(), 0), zero)).toBe(true);
    expect(isEmptyTenant(report(recordQuality(), '0'), undefined)).toBe(true);
    expect(isEmptyTenant(report(recordQuality(), 0), board())).toBe(false);
    expect(isEmptyTenant(report(), zero)).toBe(false);
    // The board alone cannot tell a new tenant from a day of rest.
    expect(isEmptyTenant(undefined, zero)).toBe(false);
  });
});

describe('the board read again with its ETag', () => {
  const first = { notModified: false as const, body: board(), etag: 'W/"a"' };

  it('takes the moment of the counters from a 200 (asOf), and keeps the board with the moment of a 304', () => {
    const state = nextBoardState(undefined, first, Date.parse('2026-12-10T15:00:20Z'));
    expect(state).toEqual({
      board: board(),
      etag: 'W/"a"',
      updatedAt: Date.parse('2026-12-10T15:00:00Z'),
    });

    const kept = nextBoardState(
      state,
      { notModified: true, etag: 'W/"a"' },
      Date.parse('2026-12-10T15:00:50Z'),
    );
    expect(kept.board).toBe(state.board);
    expect(kept.updatedAt).toBe(Date.parse('2026-12-10T15:00:50Z'));
  });

  it('never invents a board from a 304 without one', () => {
    expect(() => nextBoardState(undefined, { notModified: true, etag: 'W/"a"' }, 0)).toThrow();
  });
});

describe('"Actualizado hace…" (09 §6.5)', () => {
  const at = Date.parse('2026-12-10T15:00:00Z');

  it('says a moment, seconds, minutes, and the time in Mexico City after an hour', () => {
    expect(updatedText(t, at, at - 2_000)).toBe('Actualizado hace un momento');
    expect(updatedText(t, at, at + 4_999)).toBe('Actualizado hace un momento');
    expect(updatedText(t, at, at + 20_000)).toBe('Actualizado hace 20 s');
    expect(updatedText(t, at, at + 59_999)).toBe('Actualizado hace 59 s');
    expect(updatedText(t, at, at + 125_000)).toBe('Actualizado hace 2 min');
    expect(updatedText(t, at, at + 3_600_000)).toBe('Actualizado a las 09:00');
  });
});

describe('the period of REP-019', () => {
  it('is the month in progress up to today in Mexico City, by the clock of the server', () => {
    expect(monthToDate(Date.parse('2026-12-10T15:00:00Z'))).toEqual({
      from: '2026-12-01',
      to: '2026-12-10',
    });
    // 23:30 of 30-nov in Mexico City is already 1-dic in UTC.
    expect(monthToDate(Date.parse('2026-12-01T05:30:00Z'))).toEqual({
      from: '2026-11-01',
      to: '2026-11-30',
    });
  });

  it('reads the counts of the API, as numbers or as text, and nothing else', () => {
    expect(countOf(3)).toBe(3);
    expect(countOf('1250')).toBe(1250);
    expect(countOf(null)).toBeNull();
    expect(countOf('')).toBeNull();
    expect(countOf('n/a')).toBeNull();
  });
});
