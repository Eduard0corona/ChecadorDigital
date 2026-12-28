import type {
  ReportAttendanceView,
  ReportFiguresView,
  ReportHighlightView,
  ReportMatrixCellView,
  ReportMetricView,
  ReportRecordQualityView,
  ReportRowView,
  ReportView,
  ReportWorkedTimeView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';
import { bytesOf } from '../../test/bytesOf';
import { savedFiltersKey } from './savedFilters';

const ME = '0190a000-0000-7000-8000-000000000001';

/** A session of the tenant with the permissions given, over others; `own` are the ones the person holds only for themselves. */
const tenantSession = (roles: string[], permissions: string[], own: string[] = []) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles,
  permissions: [...permissions, ...own],
  permissionsOverOthers: permissions,
});
// The permissions of each role that shape the page (05 §8.5, PermissionMatrix): Report.View for all of them; Report.Export for the manager, HR, payroll
// and the auditor; Organization.View (the catalog of units) for HR, the auditor and support, never for the manager nor payroll.
const hr = tenantSession(
  ['HrGeneralist'],
  ['Organization.View', 'Organization.Manage', 'Report.View', 'Report.Export'],
);
const manager = tenantSession(
  ['Manager', 'Employee'],
  ['Team.View', 'Team.Export', 'Report.View', 'Report.Export'],
  ['Punch.Record'],
);
const payroll = tenantSession(['Payroll'], ['PayPeriod.View', 'Report.View', 'Report.Export']);
const auditor = tenantSession(['Auditor'], ['Organization.View', 'Report.View', 'Report.Export']);
const support = tenantSession(['Support'], ['Organization.View', 'Report.View']);
const executive = tenantSession(['ExecutiveViewer'], ['Report.View']);

const EMPLOYER = '0190a000-0000-7000-8000-0000000001e1';
const SITE_NORTE = '0190a000-0000-7000-8000-0000000002a1';
const SITE_SUR = '0190a000-0000-7000-8000-0000000002a2';
const DEPARTMENT = '0190a000-0000-7000-8000-0000000003d1';
const TEAM = '0190a000-0000-7000-8000-0000000004c1';
const ANA = '0190a000-0000-7000-8000-000000000101';
const BRUNO = '0190a000-0000-7000-8000-000000000102';
const CARLA = '0190a000-0000-7000-8000-000000000103';

const metric = (
  value: number | null,
  numerator: number | null = null,
  denominator: number | null = null,
): ReportMetricView => ({ value, numerator, denominator, provisional: 0, disputed: 0 });

const attendanceOf = (overrides: Partial<ReportAttendanceView> = {}): ReportAttendanceView => ({
  scheduledDays: metric(44),
  // MET-003 has no source yet (S3): no tile, no column, never 0.
  expectedDays: null,
  attendanceRate: metric(0.9545454545, 42, 44),
  daysWithoutRecord: metric(2),
  workedDayRate: metric(0.9545454545, 42, 44),
  orphanDays: metric(0),
  orphanRate: metric(0, 0, 44),
  ...overrides,
});

const workedOf = (): ReportWorkedTimeView => ({
  scheduledHours: metric(40),
  expectedHours: null,
  workedHours: metric(41.5),
  provisionalHours: metric(0),
  disputedHours: metric(0),
  hoursPerWorkedDay: metric(8.3),
  differenceHours: 1.5,
  incompleteWorkdays: metric(1),
});

const qualityOf = (): ReportRecordQualityView => ({
  incompleteWorkdays: metric(2),
  daysWithPunches: metric(40),
  incompleteRate: metric(0.05, 2, 40),
  overdueIncomplete: metric(1),
  punches: metric(160),
  validRate: metric(0.95, 152, 160),
  underReviewRate: metric(0.025, 4, 160),
  enteredUnderReviewRate: metric(0.03125, 5, 160),
  invalidatedRate: metric(0.0125, 2, 160),
  byCorrectionRate: metric(0.00625, 1, 160),
  rejectedAttempts: metric(0),
  correctedWorkdayRate: metric(0.025, 1, 40),
  disputedWorkdays: metric(1),
  disputedRate: metric(0.025, 1, 40),
  disputedMinutes: metric(45),
  withoutConsent: metric(0),
  agreementCut: '2026-12-10',
  agreementRate: metric(0.82, 41, 50),
  pendingReacceptance: metric(2),
  withoutAgreement: metric(9),
  noAgreementWorkdayRate: metric(0.1, 4, 40),
  workedDayRate: metric(0.95, 38, 40),
  orphanDays: metric(0),
  orphanRate: metric(0, 0, 40),
  orphansOpen: metric(0),
  orphansClosedUnresolved: metric(0),
  orphansResolved: metric(0),
});

const figures = (overrides: Partial<ReportFiguresView> = {}): ReportFiguresView => ({
  workers: 6,
  workerDays: 60,
  attendance: attendanceOf(),
  workedTime: null,
  recordQuality: null,
  flags: { provisional: 3, corrected: 1, disputed: 1, noAgreement: null },
  ...overrides,
});

const row = (overrides: Partial<ReportRowView> = {}): ReportRowView => ({
  groupId: null,
  groupName: null,
  periodStart: '2026-12-01',
  periodEnd: '2026-12-10',
  figures: figures(),
  matrix: null,
  ...overrides,
});

/** Attendance of 1–10 dic (the month in progress up to today), as 07 answers it. */
const view = (overrides: Partial<ReportView> = {}): ReportView => ({
  reportCode: 'REP-005',
  alias: 'attendance',
  metricVersion: 'met/v1',
  asOf: '2026-12-10T17:58:00Z',
  dataAsOf: '2026-12-10T17:55:00Z',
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
  notices: ['AuthorizedAbsencesNotRecorded'],
  provisional: 3,
  disputed: 1,
  totals: figures(),
  highlights: null,
  legend: null,
  columns: null,
  rowCount: 1,
  rows: [row()],
  nextCursor: null,
  ...overrides,
});

interface Sent {
  path: string;
  search: URLSearchParams;
  headers: Headers;
  method: string;
  /** The JSON of a request with a body (the export in the background), parsed. */
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
  /** A body sent as it is (the bytes of a CSV), instead of JSON. */
  raw?: Uint8Array<ArrayBuffer>;
  headers?: Record<string, string>;
}

interface Api {
  /** GET /reports/{code}, for each read (1, 2, …) with its query, but the one that reads the first day of the week; attendance by default. */
  report?: (read: number, code: string, search: URLSearchParams) => Reply;
  /** The read of the first day of the week (a report of today by week with one row); Monday by default. */
  weekStart?: (read: number) => Reply;
  /** GET /reports/{code}/export, for each attempt (1, 2, …); by default the CSV of attendance. */
  export?: (attempt: number, code: string, search: URLSearchParams) => Reply;
  /** POST /exports/reports, for each attempt (1, 2, …); by default 202 with the export in the queue. */
  background?: (attempt: number) => Reply;
}

const ok = (body: unknown): Reply => ({ status: 200, body });

/** The export of a report in the background that the API accepts (07 `POST /exports/reports`, `202 ExportAccepted`). */
const EXPORT_ID = '0190a000-0000-7000-8000-0000000e0001';

const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';

/** The CSV the API writes (32e-1): UTF-8 with its BOM, CR LF, the accents of es-MX. */
const CSV = new Uint8Array([
  0xef,
  0xbb,
  0xbf,
  ...new TextEncoder().encode('Id del grupo,Grupo,Desde,Hasta\r\n,Total,2026-12-01,2026-12-10\r\n'),
]);

const csvReply = (name: string): Reply => ({
  status: 200,
  raw: CSV,
  headers: {
    'content-type': 'text/csv; charset=utf-8',
    'content-disposition': `attachment; filename=${name}; filename*=UTF-8''${name}`,
    'cache-control': 'no-store',
  },
});

/** The catalog of the organization (07 GET /employers, /work-sites, /departments, /teams), one page each. */
const lists: Record<string, unknown> = {
  '/api/v1/employers': {
    items: [{ id: EMPLOYER, legalName: 'Industrias del Norte, S.A. de C.V.' }],
    nextCursor: null,
  },
  '/api/v1/work-sites': {
    items: [
      { id: SITE_SUR, name: 'Planta Sur' },
      { id: SITE_NORTE, name: 'Planta Norte' },
    ],
    nextCursor: null,
  },
  '/api/v1/departments': { items: [{ id: DEPARTMENT, name: 'Producción' }], nextCursor: null },
  '/api/v1/teams': { items: [{ id: TEAM, name: 'Turno noche' }], nextCursor: null },
};

const isWeekStartRead = (search: URLSearchParams) =>
  search.get('limit') === '1' && search.get('granularity') === 'week';

/** The app at a path against a fake API of the session, the reports, their CSV and the catalog of the organization. */
function renderReports(
  session: ReturnType<typeof tenantSession>,
  api: Api = {},
  path = '/reportes',
) {
  const sent: Sent[] = [];
  let reads = 0;
  let weekReads = 0;
  let exports = 0;
  let backgrounds = 0;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const parsed = new URL(url, 'https://web.test');
    const headers = new Headers(init.headers);
    sent.push({
      path: parsed.pathname,
      search: parsed.searchParams,
      headers,
      method: init.method ?? 'GET',
      body: typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null,
    });
    const reply = ({ status, body, raw, headers: extra = {} }: Reply) => {
      const json = body === undefined ? null : JSON.stringify(body);
      return Promise.resolve(
        new Response(raw ?? json, {
          status,
          headers: new Headers({
            ...(json === null
              ? {}
              : { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' }),
            ...extra,
          }),
        }),
      );
    };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply(ok(session));
    }

    if (parsed.pathname === '/api/v1/exports/reports' && init.method === 'POST') {
      backgrounds += 1;
      return reply(
        api.background?.(backgrounds) ?? {
          status: 202,
          body: { exportId: EXPORT_ID, status: 'Queued' },
          headers: { location: `/api/v1/exports/${EXPORT_ID}` },
        },
      );
    }

    const exported = /^\/api\/v1\/reports\/([^/]+)\/export$/.exec(parsed.pathname);
    if (exported !== null) {
      exports += 1;
      return reply(
        api.export?.(exports, exported[1] ?? '', parsed.searchParams) ??
          csvReply('REP-005_2026-12-01_2026-12-10.csv'),
      );
    }

    const report = /^\/api\/v1\/reports\/([^/]+)$/.exec(parsed.pathname);
    if (report !== null) {
      if (isWeekStartRead(parsed.searchParams)) {
        weekReads += 1;
        return reply(
          api.weekStart?.(weekReads) ??
            ok(
              view({
                granularity: 'week',
                weekStart: 'Monday',
                from: '2026-12-10',
                to: '2026-12-10',
              }),
            ),
        );
      }

      reads += 1;
      return reply(api.report?.(reads, report[1] ?? '', parsed.searchParams) ?? ok(view()));
    }

    const list = lists[parsed.pathname];
    if (list !== undefined) {
      return reply(ok(list));
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const rendered = render(
    <App i18n={createI18n()} queryClient={createQueryClient()} router={router} />,
  );
  return { sent, router, unmount: rendered.unmount };
}

const reportReads = (sent: Sent[]) =>
  sent.filter(
    (request) =>
      /^\/api\/v1\/reports\/[^/]+$/.test(request.path) && !isWeekStartRead(request.search),
  );
const weekReads = (sent: Sent[]) =>
  sent.filter(
    (request) =>
      /^\/api\/v1\/reports\/[^/]+$/.test(request.path) && isWeekStartRead(request.search),
  );
const exportReads = (sent: Sent[]) => sent.filter((request) => request.path.endsWith('/export'));
const backgroundRequests = (sent: Sent[]) =>
  sent.filter((request) => request.path === '/api/v1/exports/reports');

/** The nearest element around `element` that matches `selector`; the test fails without one. */
const around = (element: Element, selector: string): HTMLElement => {
  const found = element.closest<HTMLElement>(selector);
  if (found === null) {
    throw new Error(`Nothing ${selector} around the element`);
  }

  return found;
};
const catalogReads = (sent: Sent[]) =>
  sent.filter((request) => Object.keys(lists).includes(request.path));
const lastRead = (sent: Sent[]) => {
  const reads = reportReads(sent);
  return `${reads.at(-1)?.path ?? ''}?${reads.at(-1)?.search.toString() ?? ''}`;
};

/** The names of the totals, as a screen reader says them. */
const tileNames = () =>
  within(screen.getByRole('list', { name: 'Totales del periodo' }))
    .getAllByRole('group')
    .map((tile) => tile.getAttribute('aria-label'));

/** The rows of a table: each header of row and cell, as text. */
const rowsOf = (table: HTMLElement) =>
  within(table)
    .getAllByRole('row')
    .filter((element) => element.querySelector('td, th[scope="row"]') !== null)
    .map((element) => [...element.querySelectorAll('th, td')].map((cell) => cell.textContent));

/** 10-dic at 12:00 in Mexico City: the month in progress is 1–10 dic. */
const NOW = new Date('2026-12-10T18:00:00Z');

beforeEach(() => {
  // jsdom lays nothing out: the area of the table measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(1200);
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  window.localStorage.clear();
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-111 "Reportes" in the web (BLK-F1-032 part 32g-3)', () => {
  it('opens attendance of the month in progress up to today, with its dates, definitions, provisional days, notices, totals and a table whose first column names the row', async () => {
    const { sent } = renderReports(hr);

    expect(await screen.findByRole('heading', { level: 1, name: 'Reportes' })).toBeInTheDocument();
    const table = await screen.findByRole('table', {
      name: 'Asistencia, del 01/12/2026 al 10/12/2026',
    });
    expect(reportReads(sent).map((request) => [request.path, request.search.toString()])).toEqual([
      ['/api/v1/reports/attendance', 'from=2026-12-01&to=2026-12-10&limit=100'],
    ]);
    // A month never needs the first day of the week.
    expect(weekReads(sent)).toEqual([]);
    expect(screen.getByRole('heading', { level: 2, name: 'Asistencia' })).toBeInTheDocument();
    expect(
      screen.getByText(
        'Del 01/12/2026 al 10/12/2026 (hasta hoy) · Definiciones met/v1 · calculado a las 11:58',
      ),
    ).toBeInTheDocument();
    expect(
      screen.getByText(
        'Incluye 3 días provisionales: pueden cambiar mientras sus jornadas no cierren.',
      ),
    ).toBeInTheDocument();
    expect(screen.getByText('Incluye 1 día en disputa.')).toBeInTheDocument();
    expect(
      within(screen.getByRole('list', { name: 'Avisos del reporte' })).getByText(
        'Las ausencias autorizadas aún no se registran: un día programado sin marcaje aparece como «Sin registro».',
      ),
    ).toBeInTheDocument();
    expect(tileNames()).toEqual([
      'Personas: 6',
      'Días-trabajador: 60',
      'Días programados: 44',
      'Tasa de asistencia: 95.5%, 42 de 44',
      'Días sin registro: 2',
      'Tasa de días trabajados: 95.5%, 42 de 44',
      'Días con marcajes huérfanos: 0',
      'Tasa de huérfanos: 0%, 0 de 44',
    ]);
    // S2: a metric without a source is neither a tile nor a column, never 0.
    expect(screen.queryByText('Días esperados')).not.toBeInTheDocument();
    expect(
      within(table)
        .getAllByRole('columnheader')
        .map((header) => header.textContent),
    ).toEqual([
      'Periodo',
      'Personas',
      'Días-trabajador',
      'Días programados',
      'Tasa de asistencia',
      'Días sin registro',
      'Tasa de días trabajados',
      'Días con marcajes huérfanos',
      'Tasa de huérfanos',
    ]);
    expect(rowsOf(table)).toEqual([
      ['Todo tu alcance01/12/2026 – 10/12/2026', '6', '60', '44', '95.5%', '2', '95.5%', '0', '0%'],
    ]);
    expect(within(table).getAllByRole('rowheader')[0]).toHaveClass('sticky', 'left-0');
    expect(screen.getByText('Reporte listo: 1 fila.')).toBeInTheDocument();
    expect(screen.getByText('Mostrando 1 de 1 fila.')).toBeInTheDocument();
    // S3: a scheduled day without a punch is "Sin registro", never an absence.
    expect(document.body.textContent).not.toMatch(/\bFalta\b/);
  });

  it('groups and splits the report from its selectors, with the choice in the address, and names the rows without a unit or a name', async () => {
    const user = userEvent.setup();
    const grouped = view({
      granularity: 'week',
      groupBy: 'workSite',
      rowCount: 3,
      rows: [
        row({ groupId: SITE_NORTE, groupName: 'Planta Norte', periodEnd: '2026-12-06' }),
        row({
          groupId: SITE_SUR,
          groupName: null,
          periodStart: '2026-12-07',
          figures: figures({
            attendance: attendanceOf({ attendanceRate: metric(null, 0, 0), orphanRate: null }),
          }),
        }),
        row({ periodEnd: '2026-12-06' }),
      ],
    });
    const { sent, router } = renderReports(hr, {
      report: (_, __, search) => ok(search.get('groupBy') === 'workSite' ? grouped : view()),
    });

    await user.selectOptions(
      await screen.findByRole('combobox', { name: 'Agrupar por' }),
      'workSite',
    );
    await user.selectOptions(screen.getByRole('combobox', { name: 'Desglose' }), 'week');

    expect(router.state.location.search).toBe('?desglose=semana&agrupar=centro');
    await waitFor(() => {
      expect(lastRead(sent)).toBe(
        '/api/v1/reports/attendance?from=2026-12-01&to=2026-12-10&granularity=week&groupBy=workSite&limit=100',
      );
    });
    const table = await screen.findByRole('table', {
      name: 'Asistencia, del 01/12/2026 al 10/12/2026',
    });
    await waitFor(() => {
      expect(within(table).getAllByRole('rowheader')).toHaveLength(3);
    });
    expect(within(table).getAllByRole('columnheader')[0]).toHaveTextContent('Centro de trabajo');
    expect(rowsOf(table)).toEqual([
      ['Planta Norte01/12/2026 – 06/12/2026', '6', '60', '44', '95.5%', '2', '95.5%', '0', '0%'],
      // A rate over an empty base is "—" (said "Sin dato"); a metric the row has no source for is "No disponible".
      [
        'Nombre no disponible07/12/2026 – 10/12/2026',
        '6',
        '60',
        '44',
        '—Sin dato',
        '2',
        '95.5%',
        '0',
        'No disponible',
      ],
      [
        'Sin centro de trabajo01/12/2026 – 06/12/2026',
        '6',
        '60',
        '44',
        '95.5%',
        '2',
        '95.5%',
        '0',
        '0%',
      ],
    ]);
  });

  it('opens the report a link says: worked vs. scheduled hours of a past week of the tenant, filtered by a work site', async () => {
    const user = userEvent.setup();
    const worked = (from: string, to: string) =>
      view({
        reportCode: 'REP-010',
        alias: 'worked-vs-scheduled',
        from,
        to,
        notices: ['AuthorizedAbsencesNotRecorded', 'AuthorizedOvertimeNotRecorded'],
        totals: figures({ attendance: null, workedTime: workedOf() }),
        rows: [
          row({
            periodStart: from,
            periodEnd: to,
            figures: figures({ attendance: null, workedTime: workedOf() }),
          }),
        ],
      });
    const { sent, router } = renderReports(
      hr,
      {
        // A tenant whose week starts on Sunday (week_start_day of the regulatory catalog).
        weekStart: () =>
          ok(
            view({
              granularity: 'week',
              weekStart: 'Sunday',
              from: '2026-12-10',
              to: '2026-12-10',
            }),
          ),
        report: (_, __, search) => ok(worked(search.get('from') ?? '', search.get('to') ?? '')),
      },
      `/reportes?reporte=horas&periodo=semana&fecha=2026-11-18&centro=${SITE_NORTE}`,
    );

    expect(
      await screen.findByRole('heading', { level: 2, name: 'Horas trabajadas vs. programadas' }),
    ).toBeInTheDocument();
    expect(weekReads(sent).map((request) => request.search.toString())).toEqual([
      'from=2026-12-10&to=2026-12-10&granularity=week&limit=1',
    ]);
    await waitFor(() => {
      expect(lastRead(sent)).toBe(
        `/api/v1/reports/worked-vs-scheduled?from=2026-11-15&to=2026-11-21&workSiteId=${SITE_NORTE}&limit=100`,
      );
    });
    expect(screen.getByRole('group', { name: 'Periodo' })).toHaveTextContent('15/11 – 21/11/2026');
    const site = screen.getByRole('combobox', { name: 'Centro de trabajo' });
    await waitFor(() => {
      expect(within(site).getByRole('option', { selected: true })).toHaveTextContent(
        'Planta Norte',
      );
    });
    await screen.findByRole('list', { name: 'Totales del periodo' });
    expect(tileNames()).toEqual([
      'Personas: 6',
      'Días-trabajador: 60',
      'Horas programadas: 40 h 00 min',
      'Horas trabajadas: 41 h 30 min',
      'Diferencia (trabajadas menos programadas): +1 h 30 min',
      'Horas provisionales: 0 min',
      'Horas en disputa: 0 min',
      'Horas por día trabajado: 8 h 18 min',
      'Jornadas incompletas: 1',
    ]);
    expect(
      screen.getByText(
        'Las horas extra autorizadas aún no se registran: la diferencia es lo trabajado menos lo programado.',
      ),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Periodo siguiente' }));

    expect(router.state.location.search).toBe(
      `?reporte=horas&periodo=semana&fecha=2026-11-25&centro=${SITE_NORTE}`,
    );
    await waitFor(() => {
      expect(lastRead(sent)).toBe(
        `/api/v1/reports/worked-vs-scheduled?from=2026-11-22&to=2026-11-28&workSiteId=${SITE_NORTE}&limit=100`,
      );
    });
    // The first day of the week is read once.
    expect(weekReads(sent)).toHaveLength(1);
  });

  it('waits for the first day of the week, and says so when the API could not tell it', async () => {
    const user = userEvent.setup();
    const { sent } = renderReports(
      hr,
      {
        weekStart: (read) =>
          read === 1
            ? { status: 400, body: { status: 400, code: 'ValidationFailed' } }
            : ok(view({ granularity: 'week', weekStart: 'Monday' })),
      },
      '/reportes?periodo=semana',
    );

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('No pudimos saber en qué día empieza la semana de tu empresa.');
    expect(reportReads(sent)).toEqual([]);

    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));

    await waitFor(() => {
      expect(lastRead(sent)).toBe(
        '/api/v1/reports/attendance?from=2026-12-07&to=2026-12-10&limit=100',
      );
    });
  });

  it('shows the matrix of REP-004 with icon, abbreviation and word, its legend, the marks and the totals by date, never "Falta"', async () => {
    const user = userEvent.setup();
    const dates = Array.from(
      { length: 10 },
      (_, index) => `2026-12-${String(index + 1).padStart(2, '0')}`,
    );
    const cell = (
      date: string,
      status: string | null,
      extra: Partial<ReportMatrixCellView> = {},
    ): ReportMatrixCellView => ({
      date,
      status,
      worked: status === 'Attended' || status === 'Remote',
      provisional: false,
      corrected: false,
      disputed: false,
      noAgreement: false,
      ...extra,
    });
    const anaStatuses = [
      'Attended',
      'Attended',
      'Attended',
      'Attended',
      'Rest',
      'Rest',
      'Attended',
      'Attended',
      'WithoutRecord',
      'Pending',
    ];
    const brunoStatuses = [
      'NotInForce',
      'NotInForce',
      'NotInForce',
      'Remote',
      'Remote',
      'Rest',
      'Remote',
      'Holiday',
      'Remote',
      null,
    ];
    const matrix = view({
      reportCode: 'REP-004',
      view: 'matrix',
      granularity: 'day',
      groupBy: 'employee',
      legend: [
        'Attended',
        'Incomplete',
        'UnderReview',
        'WithoutRecord',
        'Pending',
        'Rest',
        'Holiday',
        'Remote',
        'NoSchedule',
        'Exempt',
        'NotInForce',
      ],
      columns: dates.map((date) => ({
        date,
        scheduled: 2,
        present: 1,
        withoutRecord: date === '2026-12-09' ? 1 : 0,
      })),
      rowCount: 2,
      rows: [
        row({
          groupId: ANA,
          groupName: 'Ana López',
          matrix: {
            cells: dates.map((date, index) =>
              cell(
                date,
                anaStatuses[index] ?? null,
                date === '2026-12-02' ? { provisional: true, corrected: true } : {},
              ),
            ),
            statusCounts: [
              { status: 'Attended', days: 6 },
              { status: 'Rest', days: 2 },
              { status: 'WithoutRecord', days: 1 },
              { status: 'Pending', days: 1 },
              { status: 'Holiday', days: 0 },
            ],
          },
        }),
        row({
          groupId: BRUNO,
          groupName: 'Bruno Sánchez',
          figures: figures({ attendance: attendanceOf({ attendanceRate: metric(null, 0, 0) }) }),
          matrix: {
            cells: dates.map((date, index) =>
              cell(
                date,
                brunoStatuses[index] ?? null,
                date === '2026-12-06' ? { worked: true, disputed: true } : {},
              ),
            ),
            statusCounts: [
              { status: 'Remote', days: 4 },
              { status: 'NotInForce', days: 3 },
            ],
          },
        }),
      ],
    });
    const { sent, router } = renderReports(hr, {
      report: (_, __, search) => ok(search.get('view') === 'matrix' ? matrix : view()),
    });

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Vista' }), 'matrix');

    expect(router.state.location.search).toBe('?vista=matriz');
    await waitFor(() => {
      expect(lastRead(sent)).toBe(
        '/api/v1/reports/attendance?from=2026-12-01&to=2026-12-10&view=matrix&limit=100',
      );
    });
    // 07: the matrix takes neither a split nor a grouping.
    expect(screen.queryByRole('combobox', { name: 'Desglose' })).not.toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: 'Agrupar por' })).not.toBeInTheDocument();
    const table = await screen.findByRole('table', {
      name: 'Estado de cada persona en cada día, del 01/12/2026 al 10/12/2026',
    });
    await waitFor(() => {
      expect(
        within(table)
          .getAllByRole('rowheader')
          .map((header) => header.textContent),
      ).toEqual(['Ana López', 'Bruno Sánchez']);
    });
    expect(
      screen.getByRole('heading', { level: 2, name: 'Matriz por persona y día' }),
    ).toBeInTheDocument();
    expect(
      within(table).getByRole('columnheader', { name: 'martes, 1 de diciembre de 2026' }),
    ).toBeInTheDocument();
    expect(
      within(table).getAllByRole('cell', { name: 'Asistió, Provisional, Corregido' }),
    ).toHaveLength(1);
    expect(within(table).getByRole('cell', { name: 'Sin registro' })).toBeInTheDocument();
    expect(within(table).getByRole('cell', { name: 'Pendiente' })).toBeInTheDocument();
    expect(
      within(table).getByRole('cell', {
        name: 'Descanso, En disputa, Trabajó en un día sin programar',
      }),
    ).toHaveTextContent('D⚖+');
    expect(within(table).getAllByRole('cell', { name: 'Remoto' })).toHaveLength(4);
    // A cell without a status, and a rate over an empty base.
    expect(within(table).getAllByRole('cell', { name: 'Sin dato' })).toHaveLength(2);
    expect(
      within(table).getByRole('cell', {
        name: 'Asistió: 6, Descanso: 2, Sin registro: 1, Pendiente: 1',
      }),
    ).toHaveTextContent('A 6 · D 2 · SR 1 · … 1');
    const legend = screen.getByRole('list', { name: 'Leyenda' });
    expect(
      within(legend)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'AAsistió',
      'IIncompleta',
      '?Cálculo provisional o marcaje en revisión',
      'SRSin registro',
      '…Pendiente',
      'DDescanso',
      'FeFestivo',
      'RmRemoto',
      'SHSin horario',
      'ExExento',
      '—No vigente',
    ]);
    expect(
      within(screen.getByRole('list', { name: 'Marcas' }))
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual(['*Provisional', '✎Corregido', '⚖En disputa', '+Trabajó en un día sin programar']);
    const totals = screen.getByRole('table', {
      name: 'Programados, presentes y sin registro de cada fecha',
    });
    expect(rowsOf(totals)[8]).toEqual(['09/12/2026', '2', '1', '1']);
    // D54 (DD-2): the matrix carries the legend too, until BLK-F2-010 records the authorized absences.
    expect(
      within(screen.getByRole('list', { name: 'Avisos del reporte' })).getByText(
        'Las ausencias autorizadas aún no se registran: un día programado sin marcaje aparece como «Sin registro».',
      ),
    ).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/\bFalta\b/);
  });

  it('names the status UnderReview of REP-004 by both facts it still joins, «Cálculo provisional o marcaje en revisión», in its cell, its count and its legend', async () => {
    // BLK-F1-016 16d (review of #579, answer 2): 07 still gives one status for a provisional calculation and for a punch under review, so the web
    // never says «En revisión» alone for it; the status, its abbreviation and the CSV stay as they are until the cut of Reporting separates them.
    const user = userEvent.setup();
    const dates = Array.from(
      { length: 10 },
      (_, index) => `2026-12-${String(index + 1).padStart(2, '0')}`,
    );
    const matrix = view({
      reportCode: 'REP-004',
      view: 'matrix',
      granularity: 'day',
      groupBy: 'employee',
      legend: ['Attended', 'Incomplete', 'UnderReview', 'WithoutRecord'],
      columns: dates.map((date) => ({ date, scheduled: 1, present: 1, withoutRecord: 0 })),
      rowCount: 1,
      rows: [
        row({
          groupId: ANA,
          groupName: 'Ana López',
          matrix: {
            cells: dates.map((date): ReportMatrixCellView => ({
              date,
              status: date === '2026-12-03' ? 'UnderReview' : 'Attended',
              worked: true,
              provisional: date === '2026-12-03',
              corrected: false,
              disputed: false,
              noAgreement: false,
            })),
            statusCounts: [
              { status: 'Attended', days: 9 },
              { status: 'UnderReview', days: 1 },
            ],
          },
        }),
      ],
    });
    renderReports(hr, {
      report: (_, __, search) => ok(search.get('view') === 'matrix' ? matrix : view()),
    });

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Vista' }), 'matrix');

    const table = await screen.findByRole('table', {
      name: 'Estado de cada persona en cada día, del 01/12/2026 al 10/12/2026',
    });
    expect(
      await within(table).findByRole('cell', {
        name: 'Cálculo provisional o marcaje en revisión, Provisional',
      }),
    ).toHaveTextContent('?*');
    expect(
      within(table).getByRole('cell', {
        name: 'Asistió: 9, Cálculo provisional o marcaje en revisión: 1',
      }),
    ).toHaveTextContent('A 9 · ? 1');
    expect(
      within(screen.getByRole('list', { name: 'Leyenda' }))
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'AAsistió',
      'IIncompleta',
      '?Cálculo provisional o marcaje en revisión',
      'SRSin registro',
    ]);
    expect(screen.queryByText('En revisión')).toBeNull();
  });

  it('shows the work sites under 95 % of accepted agreements of REP-019 with their people, and says the report does not evaluate enforceability', async () => {
    const user = userEvent.setup();
    const highlights: ReportHighlightView[] = [
      {
        workSiteId: SITE_NORTE,
        workSiteName: 'Planta Norte',
        reasons: ['AgreementBelowThreshold'],
        agreementRate: metric(0.82, 41, 50),
        withoutAcceptedAgreement: 9,
        workers: [
          { employeeId: ANA, displayName: 'Ana López', agreementStatus: 'WithoutAgreement' },
          { employeeId: BRUNO, displayName: null, agreementStatus: 'Declined' },
          { employeeId: CARLA, displayName: 'Carla Ruiz', agreementStatus: 'PendingReacceptance' },
        ],
      },
      {
        workSiteId: SITE_SUR,
        workSiteName: null,
        reasons: ['AgreementBelowThreshold', 'SomethingNew'],
        agreementRate: metric(0.9, 9, 10),
        withoutAcceptedAgreement: 1,
        workers: [],
      },
    ];
    const quality = view({
      reportCode: 'REP-019',
      alias: 'record-quality',
      notices: ['AuthorizedAbsencesNotRecorded', 'EnforceabilityNotEvaluated', 'SomethingNew'],
      totals: figures({ attendance: null, recordQuality: qualityOf() }),
      rows: [row({ figures: figures({ attendance: null, recordQuality: qualityOf() }) })],
      highlights,
    });
    const { sent, router } = renderReports(hr, {
      report: (_, code) => ok(code === 'record-quality' ? quality : view()),
    });

    await user.selectOptions(
      await screen.findByRole('combobox', { name: 'Reporte' }),
      'record-quality',
    );

    expect(router.state.location.search).toBe('?reporte=calidad');
    await waitFor(() => {
      expect(lastRead(sent)).toBe(
        '/api/v1/reports/record-quality?from=2026-12-01&to=2026-12-10&limit=100',
      );
    });
    const section = (
      await screen.findByRole('heading', { name: 'Centros con menos de 95 % de convenio aceptado' })
    ).closest('section');
    if (section === null) {
      throw new Error('The highlights are a section.');
    }

    expect(within(section).getByText('Al corte del 10/12/2026.')).toBeInTheDocument();
    const norte = within(section)
      .getByRole('heading', { level: 4, name: 'Planta Norte' })
      .closest('li');
    expect(norte).toHaveTextContent('Convenio aceptado: 82% (41 de 50)');
    expect(norte).toHaveTextContent('9 personas sin convenio aceptado');
    expect(norte).toHaveTextContent('Menos de 95 % de convenio aceptado');
    expect(
      within(screen.getByRole('list', { name: 'Personas sin convenio aceptado en Planta Norte' }))
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'Ana LópezSin convenio',
      'Nombre no disponibleRechazó el convenio',
      'Carla RuizPendiente de volver a aceptar',
    ]);
    const sur = within(section)
      .getByRole('heading', { level: 4, name: 'Centro sin nombre disponible' })
      .closest('li');
    expect(sur).toHaveTextContent('1 persona sin convenio aceptado');
    expect(within(section).getByText(/^Se muestran 3 de 10 personas/)).toBeInTheDocument();
    const notices = within(screen.getByRole('list', { name: 'Avisos del reporte' })).getAllByRole(
      'listitem',
    );
    // A notice this web does not know yet is left out.
    expect(notices.map((notice) => notice.textContent)).toEqual([
      'Las ausencias autorizadas aún no se registran: un día programado sin marcaje aparece como «Sin registro».',
      'Aún no evaluamos la exigibilidad del convenio en cada razón social.',
    ]);
    expect(tileNames()).toContain('Tasa de convenio aceptado: 82%, 41 de 50');
    expect(tileNames()).toContain('Tiempo en disputa: 45 min');
  });

  it('says when no work site is under 95 %', async () => {
    renderReports(
      hr,
      {
        report: () =>
          ok(
            view({
              alias: 'record-quality',
              totals: figures({ attendance: null, recordQuality: qualityOf() }),
              rows: [row({ figures: figures({ attendance: null, recordQuality: qualityOf() }) })],
              highlights: [],
            }),
          ),
      },
      '/reportes?reporte=calidad',
    );

    expect(
      await screen.findByText(
        'Ningún centro de tu alcance está por debajo de 95 % de convenio aceptado.',
      ),
    ).toBeInTheDocument();
  });

  it('says there is nothing for the period and the filters', async () => {
    renderReports(hr, {
      report: () => ok(view({ rowCount: 0, rows: [], provisional: 0, disputed: 0 })),
    });

    expect(
      await screen.findByRole('heading', {
        name: 'No hay datos para este periodo y estos filtros.',
      }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
    expect(screen.queryByText(/^Incluye/)).not.toBeInTheDocument();
  });

  it('reads more rows with "Cargar más filas" and then moves the focus to the count', async () => {
    const user = userEvent.setup();
    const { sent } = renderReports(
      hr,
      {
        report: (_, __, search) =>
          search.get('cursor') === 'c2'
            ? ok(
                view({
                  groupBy: 'workSite',
                  rowCount: 2,
                  rows: [row({ groupId: SITE_SUR, groupName: 'Planta Sur' })],
                }),
              )
            : ok(
                view({
                  groupBy: 'workSite',
                  rowCount: 2,
                  rows: [row({ groupId: SITE_NORTE, groupName: 'Planta Norte' })],
                  nextCursor: 'c2',
                }),
              ),
      },
      '/reportes?agrupar=centro',
    );

    expect(await screen.findByText('Mostrando 1 de 2 filas.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cargar más filas' }));

    const count = await screen.findByText('Mostrando 2 de 2 filas.');
    await waitFor(() => {
      expect(count).toHaveFocus();
    });
    expect(screen.queryByRole('button', { name: 'Cargar más filas' })).not.toBeInTheDocument();
    expect(lastRead(sent)).toBe(
      '/api/v1/reports/attendance?from=2026-12-01&to=2026-12-10&groupBy=workSite&limit=100&cursor=c2',
    );
    expect(screen.getAllByRole('rowheader').map((header) => header.textContent)).toEqual([
      'Planta Norte',
      'Planta Sur',
    ]);
  });

  it('leaves the focus on the selector when a report of a single page comes after "Cargar más filas" of another one (WCAG 3.2.2)', async () => {
    const user = userEvent.setup();
    renderReports(
      hr,
      {
        report: (_, __, search) =>
          search.get('groupBy') === 'department'
            ? ok(view({ groupBy: 'department', rowCount: 1, rows: [row()] }))
            : search.get('cursor') === 'c2'
              ? ok(
                  view({
                    groupBy: 'workSite',
                    rowCount: 3,
                    rows: [row({ groupId: SITE_SUR, groupName: 'Planta Sur' })],
                    nextCursor: 'c3',
                  }),
                )
              : ok(
                  view({
                    groupBy: 'workSite',
                    rowCount: 3,
                    rows: [row({ groupId: SITE_NORTE, groupName: 'Planta Norte' })],
                    nextCursor: 'c2',
                  }),
                ),
      },
      '/reportes?agrupar=centro',
    );

    expect(await screen.findByText('Mostrando 1 de 3 filas.')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cargar más filas' }));
    expect(await screen.findByText('Mostrando 2 de 3 filas.')).toBeInTheDocument();

    const group = screen.getByRole('combobox', { name: 'Agrupar por' });
    await user.selectOptions(group, 'department');

    const count = await screen.findByText('Mostrando 1 de 1 fila.');
    expect(screen.queryByRole('button', { name: 'Cargar más filas' })).not.toBeInTheDocument();
    expect(group).toHaveFocus();
    expect(count).not.toHaveFocus();
  });
});

describe('what the API answers instead of a report', () => {
  it('says "Sin acceso" on a 403', async () => {
    renderReports(hr, {
      report: () => ({ status: 403, body: { status: 403, code: 'Forbidden' } }),
    });

    expect(
      await screen.findByText(
        'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
      ),
    ).toBeInTheDocument();
  });

  it('offers to clear the filters when a unit of the address does not exist (404), and then reads the whole scope', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderReports(
      hr,
      {
        report: (_, __, search) =>
          search.has('workSiteId')
            ? { status: 404, body: { status: 404, code: 'NotFound' } }
            : ok(view()),
      },
      `/reportes?centro=${SITE_NORTE}&modalidad=remoto`,
    );

    const empty = (
      await screen.findByRole('heading', { name: 'No encontramos alguno de los filtros' })
    ).closest('section');
    if (empty === null) {
      throw new Error('The empty state is a section.');
    }

    await user.click(within(empty).getByRole('button', { name: 'Limpiar filtros' }));

    expect(router.state.location.search).toBe('');
    await waitFor(() => {
      expect(lastRead(sent)).toBe(
        '/api/v1/reports/attendance?from=2026-12-01&to=2026-12-10&limit=100',
      );
    });
    const heading = screen.getByRole('heading', { level: 2, name: /^Asistencia/ });
    await waitFor(() => {
      expect(heading).toHaveFocus();
    });
  });

  it('asks to narrow a report of more than 10,000 rows (422 ReportTooLarge), without a retry', async () => {
    renderReports(
      hr,
      {
        report: () => ({
          status: 422,
          body: { status: 422, code: 'ReportTooLarge', traceId: TRACE },
        }),
      },
      '/reportes?agrupar=persona&desglose=dia',
    );

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('El reporte es demasiado grande');
    expect(alert).toHaveTextContent(
      'Pasa de 10,000 filas. Acota el periodo, los filtros o la agrupación.',
    );
    expect(within(alert).queryByRole('button', { name: 'Reintentar' })).not.toBeInTheDocument();
  });

  it('shows any other failure with its support code and reads again on "Reintentar"', async () => {
    const user = userEvent.setup();
    const { sent } = renderReports(hr, {
      report: (read) =>
        read === 1
          ? { status: 400, body: { status: 400, code: 'ValidationFailed', traceId: TRACE } }
          : ok(view()),
    });

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Algo salió mal');
    expect(alert).toHaveTextContent('Código: 4BF9-2F35');
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));

    expect(
      await screen.findByRole('table', { name: 'Asistencia, del 01/12/2026 al 10/12/2026' }),
    ).toBeInTheDocument();
    expect(reportReads(sent)).toHaveLength(2);
  });
});

describe('RF-REP-011: each role reads its scope (the API decides; the page only follows)', () => {
  it.each([
    ['a manager', manager],
    ['payroll', payroll],
  ])(
    'RF_REP_011 %s, without the catalog of the organization, filters by work mode only and reads the rows the API gives',
    async (_, session) => {
      const { sent } = renderReports(
        session,
        {
          report: () =>
            ok(
              view({ groupBy: 'employee', rows: [row({ groupId: ANA, groupName: 'Ana López' })] }),
            ),
        },
        '/reportes?agrupar=persona',
      );

      expect(await screen.findByRole('rowheader', { name: 'Ana López' })).toBeInTheDocument();
      expect(screen.getByRole('combobox', { name: 'Modalidad' })).toBeInTheDocument();
      expect(screen.queryByRole('combobox', { name: 'Razón social' })).not.toBeInTheDocument();
      expect(screen.queryByRole('combobox', { name: 'Centro de trabajo' })).not.toBeInTheDocument();
      expect(catalogReads(sent)).toEqual([]);
      expect(lastRead(sent)).toBe(
        '/api/v1/reports/attendance?from=2026-12-01&to=2026-12-10&groupBy=employee&limit=100',
      );
      expect(screen.getByRole('button', { name: 'Exportar CSV' })).toBeInTheDocument();
    },
  );

  it('RF_REP_011 a manager opening a link filtered by a unit is told the report is narrowed, and the API decides', async () => {
    const { sent } = renderReports(manager, {}, `/reportes?centro=${SITE_NORTE}`);

    expect(
      await screen.findByText(
        'Este reporte está filtrado por una unidad de la organización cuyo nombre no puedes ver.',
      ),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(lastRead(sent)).toBe(
        `/api/v1/reports/attendance?from=2026-12-01&to=2026-12-10&workSiteId=${SITE_NORTE}&limit=100`,
      );
    });
    expect(screen.getByRole('button', { name: 'Limpiar filtros' })).toBeInTheDocument();
  });

  it.each([
    ['a manager', manager],
    ['payroll', payroll],
    ['support', support],
  ])(
    'REP-019 is of HR, the admin, the auditor and the executive (04 §4): %s is not offered it, and a link to it opens attendance with its filters',
    async (_, session) => {
      const { sent } = renderReports(session, {}, '/reportes?reporte=calidad&modalidad=campo');

      const select = await screen.findByRole('combobox', { name: 'Reporte' });
      expect(
        within(select)
          .getAllByRole('option')
          .map((option) => option.getAttribute('value')),
      ).toEqual(['attendance', 'worked-vs-scheduled']);
      expect(select).toHaveValue('attendance');
      await waitFor(() => {
        expect(reportReads(sent).at(-1)?.path).toBe('/api/v1/reports/attendance');
      });
      expect(reportReads(sent).at(-1)?.search.get('workMode')).toBe('field');
      expect(reportReads(sent).some((request) => request.path.endsWith('/record-quality'))).toBe(
        false,
      );
    },
  );

  it.each([
    ['HR', hr],
    ['the auditor', auditor],
    ['the executive', executive],
  ])('REP-019 is offered to %s, and a link to it reads it', async (_, session) => {
    const { sent } = renderReports(session, {}, '/reportes?reporte=calidad');

    const select = await screen.findByRole('combobox', { name: 'Reporte' });
    expect(
      within(select).getByRole('option', { name: 'Calidad y defendibilidad del registro' }),
    ).toBeInTheDocument();
    expect(select).toHaveValue('record-quality');
    await waitFor(() => {
      expect(reportReads(sent).at(-1)?.path).toBe('/api/v1/reports/record-quality');
    });
  });

  it('RF_REP_011 HR filters by a unit of the catalog: its id in the address and in the request, never its name', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderReports(hr);

    await screen.findByRole('option', { name: 'Planta Norte' });
    expect(
      screen.getByText(
        'Las listas muestran las unidades de toda la empresa; una unidad fuera de tu alcance da un reporte vacío.',
      ),
    ).toBeInTheDocument();
    // The units by name, every page of 200.
    expect(
      within(screen.getByRole('combobox', { name: 'Centro de trabajo' }))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Todos', 'Planta Norte', 'Planta Sur']);
    expect(catalogReads(sent).map((request) => request.search.get('limit'))).toEqual([
      '200',
      '200',
      '200',
      '200',
    ]);
    await user.selectOptions(
      screen.getByRole('combobox', { name: 'Centro de trabajo' }),
      SITE_NORTE,
    );
    await user.selectOptions(screen.getByRole('combobox', { name: 'Modalidad' }), 'remote');

    expect(router.state.location.search).toBe(`?centro=${SITE_NORTE}&modalidad=remoto`);
    expect(router.state.location.search).not.toContain('Planta');
    await waitFor(() => {
      expect(lastRead(sent)).toBe(
        `/api/v1/reports/attendance?from=2026-12-01&to=2026-12-10&workSiteId=${SITE_NORTE}&workMode=remote&limit=100`,
      );
    });
  });

  it.each([
    ['support, without Report.Export, does not', support, false],
    ['the auditor, with Report.Export, does', auditor, true],
  ])('RF_REP_012 %s see "Exportar CSV"', async (_, session, sees) => {
    renderReports(session);

    await screen.findByRole('table', { name: 'Asistencia, del 01/12/2026 al 10/12/2026' });
    expect(screen.queryByRole('button', { name: 'Exportar CSV' }) !== null).toBe(sees);
  });
});

describe('the saved filters (S14; RF-REP-011 CA2)', () => {
  it('RF_REP_011_CA2_saves_Planta_turno_noche_in_this_browser_and_reuses_it_then_deletes_it', async () => {
    const user = userEvent.setup();
    const first = renderReports(
      hr,
      {},
      `/reportes?periodo=semana&fecha=2026-12-02&centro=${SITE_NORTE}&equipo=${TEAM}`,
    );

    await user.type(
      await screen.findByRole('textbox', { name: 'Nombre del filtro' }),
      'Planta — turno noche',
    );
    await user.click(screen.getByRole('button', { name: 'Guardar filtros' }));

    expect(
      await screen.findByText('Guardamos el filtro «Planta — turno noche».'),
    ).toBeInTheDocument();
    // Ids and codes only, without the date: applied later, it shows the period in progress.
    expect(JSON.parse(window.localStorage.getItem(savedFiltersKey('t', ME)) ?? 'null')).toEqual([
      {
        name: 'Planta — turno noche',
        search: `periodo=semana&centro=${SITE_NORTE}&equipo=${TEAM}`,
      },
    ]);
    first.unmount();

    // Another day, the page opened without filters.
    const { sent, router } = renderReports(hr);
    const apply = await screen.findByRole('button', {
      name: 'Aplicar el filtro «Planta — turno noche»',
    });
    await user.click(apply);

    expect(router.state.location.search).toBe(
      `?periodo=semana&centro=${SITE_NORTE}&equipo=${TEAM}`,
    );
    expect(screen.getByText('Aplicamos el filtro «Planta — turno noche».')).toBeInTheDocument();
    await waitFor(() => {
      expect(lastRead(sent)).toBe(
        `/api/v1/reports/attendance?from=2026-12-07&to=2026-12-10&workSiteId=${SITE_NORTE}&teamId=${TEAM}&limit=100`,
      );
    });

    await user.click(
      screen.getByRole('button', { name: 'Borrar el filtro «Planta — turno noche»' }),
    );

    expect(screen.getByText('Borramos el filtro «Planta — turno noche».')).toBeInTheDocument();
    expect(screen.getByText('Aún no tienes filtros guardados.')).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Filtros guardados' })).toHaveFocus();
    });
    expect(window.localStorage.getItem(savedFiltersKey('t', ME))).toBeNull();
  });

  it('asks for a name, replaces a filter of the same name, and never shows the filters of another person', async () => {
    const user = userEvent.setup();
    window.localStorage.setItem(
      savedFiltersKey('t', 'someone-else'),
      JSON.stringify([{ name: 'De otra persona', search: 'reporte=calidad' }]),
    );
    window.localStorage.setItem(
      savedFiltersKey('t', ME),
      JSON.stringify([{ name: 'Mi filtro', search: 'reporte=horas' }]),
    );
    renderReports(hr, {}, '/reportes?modalidad=campo');

    await user.click(await screen.findByRole('button', { name: 'Guardar filtros' }));
    expect(screen.getByRole('textbox', { name: 'Nombre del filtro' })).toHaveAccessibleDescription(
      'Escribe un nombre para el filtro.',
    );
    expect(screen.queryByText('De otra persona')).not.toBeInTheDocument();

    await user.type(screen.getByRole('textbox', { name: 'Nombre del filtro' }), 'MI FILTRO');
    await user.click(screen.getByRole('button', { name: 'Guardar filtros' }));

    expect(await screen.findByText('Actualizamos el filtro «MI FILTRO».')).toBeInTheDocument();
    expect(JSON.parse(window.localStorage.getItem(savedFiltersKey('t', ME)) ?? 'null')).toEqual([
      { name: 'MI FILTRO', search: 'modalidad=campo' },
    ]);
  });

  it('says when the browser does not let the page keep filters', async () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new DOMException('blocked', 'SecurityError');
    });
    renderReports(hr);

    expect(
      await screen.findByText(/^Este navegador no permite guardar filtros/),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Guardar filtros' })).not.toBeInTheDocument();
  });
});

describe('"Exportar CSV" (07 GET /reports/{reportCode}/export, RF-REP-012)', () => {
  it('saves the CSV of the report and its filters, byte for byte with its BOM, under the name the API gives it', async () => {
    const user = userEvent.setup();
    const save = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    const { sent } = renderReports(hr, {}, '/reportes?agrupar=centro');

    await user.click(await screen.findByRole('button', { name: 'Exportar CSV' }));

    expect(
      await screen.findByText('Descargamos REP-005_2026-12-01_2026-12-10.csv.'),
    ).toBeInTheDocument();
    expect(exportReads(sent).map((request) => [request.path, request.search.toString()])).toEqual([
      ['/api/v1/reports/attendance/export', 'from=2026-12-01&to=2026-12-10&groupBy=workSite'],
    ]);
    expect(exportReads(sent)[0]?.headers.get('accept')).toBe('text/csv, application/problem+json');
    expect(save).toHaveBeenCalledTimes(1);
    const [name, blob] = save.mock.calls[0] ?? [];
    expect(name).toBe('REP-005_2026-12-01_2026-12-10.csv');
    expect(await bytesOf(blob ?? new Blob())).toEqual([...CSV]);
  });

  it('asks to confirm the identity on 401 ReauthenticationRequired, back to the same filters, and nothing was saved', async () => {
    const user = userEvent.setup();
    const save = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderReports(
      hr,
      {
        export: () => ({
          status: 401,
          body: { status: 401, code: 'ReauthenticationRequired' },
          headers: {
            'www-authenticate': 'Bearer error="insufficient_user_authentication", max_age=600',
          },
        }),
      },
      '/reportes?agrupar=centro',
    );

    await user.click(await screen.findByRole('button', { name: 'Exportar CSV' }));

    expect(
      await screen.findByRole('heading', { name: 'Confirma tu identidad para exportar' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent(
      'Exportar un reporte pide que hayas iniciado sesión hace poco, así que no se descargó nada.',
    );
    await user.click(screen.getByRole('button', { name: 'Confirmar mi identidad' }));
    expect(assign).toHaveBeenCalledWith(
      '/api/v1/bff/login?returnUrl=%2Freportes%3Fagrupar%3Dcentro&reauthenticate=true',
    );
    expect(save).not.toHaveBeenCalled();
  });

  it('offers a report of more than 10,000 lines (422 ReportTooLarge) in the background, without a retry and without asking for it by itself', async () => {
    const user = userEvent.setup();
    const save = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    const { sent } = renderReports(hr, {
      export: () => ({
        status: 422,
        body: { status: 422, code: 'ReportTooLarge', traceId: TRACE },
      }),
    });

    await user.click(await screen.findByRole('button', { name: 'Exportar CSV' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('El reporte es demasiado grande para descargarlo aquí');
    expect(alert).toHaveTextContent(
      'Pasa de 10,000 filas. Podemos generarlo en segundo plano, con todas sus filas, y dejarlo en el centro de descargas. También puedes acotar el periodo, los filtros o la agrupación y volver a exportar.',
    );
    expect(within(alert).queryByRole('button', { name: 'Reintentar' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Generar en segundo plano' })).toBeEnabled();
    // The quota of exports is shared with the authority: nothing goes to the queue until the person asks.
    expect(backgroundRequests(sent)).toEqual([]);
    expect(save).not.toHaveBeenCalled();
  });

  it('drops the result of the last export when the filters change, so it never speaks of another report (WCAG 3.3.1)', async () => {
    const user = userEvent.setup();
    vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    renderReports(hr, {
      export: () => ({
        status: 422,
        body: { status: 422, code: 'ReportTooLarge', traceId: TRACE },
      }),
    });

    await user.click(await screen.findByRole('button', { name: 'Exportar CSV' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'El reporte es demasiado grande para descargarlo aquí',
    );

    await user.selectOptions(screen.getByRole('combobox', { name: 'Agrupar por' }), 'workSite');

    await waitFor(() => {
      expect(
        screen.queryByText('El reporte es demasiado grande para descargarlo aquí'),
      ).not.toBeInTheDocument();
    });
    expect(
      screen.queryByRole('button', { name: 'Generar en segundo plano' }),
    ).not.toBeInTheDocument();
    expect(await screen.findByRole('button', { name: 'Exportar CSV' })).toBeEnabled();
  });

  it('says how long to wait on a 429, and "Reintentar" exports again', async () => {
    const user = userEvent.setup();
    const save = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    renderReports(hr, {
      export: (attempt) =>
        attempt === 1
          ? {
              status: 429,
              body: { status: 429, code: 'RateLimited' },
              headers: { 'retry-after': '30' },
            }
          : csvReply('REP-005_2026-12-01_2026-12-10.csv'),
    });

    await user.click(await screen.findByRole('button', { name: 'Exportar CSV' }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Espera un momento');
    expect(alert).toHaveTextContent('Vuelve a intentarlo en 30 segundos.');

    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));

    expect(
      await screen.findByText('Descargamos REP-005_2026-12-01_2026-12-10.csv.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(save).toHaveBeenCalledTimes(1);
  });
});

describe('"Generar en segundo plano" (07 POST /exports/reports, RF-REP-012, D54; BLK-F1-032 part 32i-2)', () => {
  const tooLarge = (): Reply => ({
    status: 422,
    body: { status: 422, code: 'ReportTooLarge', traceId: TRACE },
  });

  /** Exports the report, which is too large, and asks for it in the background. */
  async function askInBackground(user: ReturnType<typeof userEvent.setup>) {
    await user.click(await screen.findByRole('button', { name: 'Exportar CSV' }));
    await user.click(await screen.findByRole('button', { name: 'Generar en segundo plano' }));
  }

  const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

  it('asks for the same report and its filters with an Idempotency-Key, says it was asked for and links to it in the downloads center, without promising a notice', async () => {
    const user = userEvent.setup();
    const { sent } = renderReports(
      manager,
      { export: tooLarge },
      `/reportes?desglose=semana&agrupar=equipo&centro=${SITE_NORTE}&modalidad=campo`,
    );

    await askInBackground(user);

    const heading = await screen.findByRole('heading', { name: 'Pedimos tu reporte' });
    await waitFor(() => {
      expect(heading).toHaveFocus();
    });
    const done = around(heading, '[role="status"]');
    expect(done).toHaveTextContent(
      'Se genera en segundo plano con el periodo y los filtros elegidos. Búscalo en el centro de descargas: ahí verás cuándo está listo y lo descargarás. El archivo se conserva 7 días.',
    );
    expect(done).toHaveTextContent('EstadoEn cola');
    expect(
      within(done).getByRole('link', { name: 'Seguirlo en el centro de descargas' }),
    ).toHaveAttribute('href', `/reportes/descargas/${EXPORT_ID}`);
    // N-29 is not connected yet (PREGUNTA ABIERTA 9): the page promises no notice.
    expect(screen.queryByText(/avisaremos/i)).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Generar en segundo plano' }),
    ).not.toBeInTheDocument();

    const [request, ...others] = backgroundRequests(sent);
    expect(others).toEqual([]);
    expect(request?.method).toBe('POST');
    expect(request?.headers.get('idempotency-key')).toMatch(UUID);
    expect(request?.body).toEqual({
      reportCode: 'attendance',
      from: '2026-12-01',
      to: '2026-12-10',
      granularity: 'week',
      groupBy: 'team',
      mode: null,
      view: null,
      employerId: null,
      workSiteId: SITE_NORTE,
      departmentId: null,
      teamId: null,
      managerId: null,
      managerReach: null,
      employeeId: null,
      workMode: 'field',
      format: 'csv',
      separator: 'comma',
    });
  });

  it('asks again with the same key after no answer or a 5xx, so it is never queued twice, and with a new one once it was accepted', async () => {
    const user = userEvent.setup();
    const { sent } = renderReports(hr, {
      export: tooLarge,
      background: (attempt) =>
        attempt === 1
          ? { status: 502, body: { status: 502, code: 'BadGateway', traceId: TRACE } }
          : {
              status: 202,
              body: { exportId: EXPORT_ID, status: 'Queued' },
            },
    });

    await askInBackground(user);
    const failure = around(
      await screen.findByRole('heading', { level: 3, name: 'No pudimos pedir el reporte' }),
      '[role="alert"]',
    );
    expect(failure).toHaveTextContent(
      'Vuelve a intentarlo: si la solicitud ya había llegado, no se pide dos veces.',
    );
    expect(failure).toHaveTextContent('Código: 4BF9-2F35');

    await user.click(screen.getByRole('button', { name: 'Generar en segundo plano' }));
    expect(await screen.findByRole('heading', { name: 'Pedimos tu reporte' })).toBeInTheDocument();

    const keys = backgroundRequests(sent).map((request) => request.headers.get('idempotency-key'));
    expect(keys).toHaveLength(2);
    expect(keys[0]).toMatch(UUID);
    expect(keys[1]).toBe(keys[0]);

    // Another export of the same report, once this one was accepted, is another request with its own key.
    await user.click(screen.getByRole('button', { name: 'Exportar CSV' }));
    await user.click(await screen.findByRole('button', { name: 'Generar en segundo plano' }));
    await waitFor(() => {
      expect(backgroundRequests(sent)).toHaveLength(3);
    });
    expect(backgroundRequests(sent)[2]?.headers.get('idempotency-key')).not.toBe(keys[0]);
  });

  it('offers CSV, as before, or XLSX, and asks for the same report in XLSX when it is chosen (32j-2)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReports(
      manager,
      { export: tooLarge },
      `/reportes?desglose=semana&agrupar=equipo&centro=${SITE_NORTE}&modalidad=campo`,
    );

    await user.click(await screen.findByRole('button', { name: 'Exportar CSV' }));
    const formats = await screen.findByRole('group', { name: 'Formato del archivo' });
    expect(
      within(formats)
        .getAllByRole('radio')
        .map((radio) => radio.getAttribute('value')),
    ).toEqual(['csv', 'xlsx']);
    expect(within(formats).getByRole('radio', { name: 'CSV' })).toBeChecked();
    expect(within(formats).getByRole('radio', { name: 'XLSX (Excel)' })).not.toBeChecked();
    // The PDF waits for QuestPDF (D62): the API answers it with 422, so it is not offered.
    expect(within(formats).queryByRole('radio', { name: /PDF/ })).not.toBeInTheDocument();

    await user.click(within(formats).getByRole('radio', { name: 'XLSX (Excel)' }));
    await user.click(screen.getByRole('button', { name: 'Generar en segundo plano' }));
    expect(await screen.findByRole('heading', { name: 'Pedimos tu reporte' })).toBeInTheDocument();

    const [request, ...others] = backgroundRequests(sent);
    expect(others).toEqual([]);
    expect(request?.headers.get('idempotency-key')).toMatch(UUID);
    expect(request?.body).toEqual({
      reportCode: 'attendance',
      from: '2026-12-01',
      to: '2026-12-10',
      granularity: 'week',
      groupBy: 'team',
      mode: null,
      view: null,
      employerId: null,
      workSiteId: SITE_NORTE,
      departmentId: null,
      teamId: null,
      managerId: null,
      managerReach: null,
      employeeId: null,
      workMode: 'field',
      format: 'xlsx',
      separator: 'comma',
    });
  });

  it('asks for another format with its own key, and for a format whose answer was lost again with its first key, so it is never queued twice (32j-2)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReports(hr, {
      export: tooLarge,
      background: (attempt) =>
        attempt < 3
          ? { status: 502, body: { status: 502, code: 'BadGateway', traceId: TRACE } }
          : { status: 202, body: { exportId: EXPORT_ID, status: 'Queued' } },
    });

    await askInBackground(user);
    await screen.findByRole('heading', { level: 3, name: 'No pudimos pedir el reporte' });
    await user.click(screen.getByRole('radio', { name: 'XLSX (Excel)' }));
    await user.click(screen.getByRole('button', { name: 'Generar en segundo plano' }));
    await waitFor(() => {
      expect(backgroundRequests(sent)).toHaveLength(2);
    });
    await screen.findByRole('heading', { level: 3, name: 'No pudimos pedir el reporte' });
    await user.click(screen.getByRole('radio', { name: 'CSV' }));
    await user.click(screen.getByRole('button', { name: 'Generar en segundo plano' }));
    expect(await screen.findByRole('heading', { name: 'Pedimos tu reporte' })).toBeInTheDocument();

    const requests = backgroundRequests(sent);
    expect(requests.map((request) => (request.body as { format: string }).format)).toEqual([
      'csv',
      'xlsx',
      'csv',
    ]);
    const keys = requests.map((request) => request.headers.get('idempotency-key'));
    expect(keys[0]).toMatch(UUID);
    expect(keys[1]).toMatch(UUID);
    expect(keys[1]).not.toBe(keys[0]);
    expect(keys[2]).toBe(keys[0]);
  });

  it('keeps the first key of a format whose answer was lost when the block is rebuilt by another "Exportar CSV" and its 422 (review of #495)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReports(hr, {
      export: tooLarge,
      background: (attempt) =>
        attempt < 3
          ? { status: 502, body: { status: 502, code: 'BadGateway', traceId: TRACE } }
          : { status: 202, body: { exportId: EXPORT_ID, status: 'Queued' } },
    });

    await askInBackground(user);
    await screen.findByRole('heading', { level: 3, name: 'No pudimos pedir el reporte' });
    await user.click(screen.getByRole('radio', { name: 'XLSX (Excel)' }));
    await user.click(screen.getByRole('button', { name: 'Generar en segundo plano' }));
    await waitFor(() => {
      expect(backgroundRequests(sent)).toHaveLength(2);
    });
    await screen.findByRole('heading', { level: 3, name: 'No pudimos pedir el reporte' });
    // Another "Exportar CSV" answers 422 again and rebuilds the block, with CSV chosen.
    await askInBackground(user);
    expect(await screen.findByRole('heading', { name: 'Pedimos tu reporte' })).toBeInTheDocument();

    expect(exportReads(sent)).toHaveLength(2);
    const requests = backgroundRequests(sent);
    expect(requests.map((request) => (request.body as { format: string }).format)).toEqual([
      'csv',
      'xlsx',
      'csv',
    ]);
    const keys = requests.map((request) => request.headers.get('idempotency-key'));
    expect(keys[1]).not.toBe(keys[0]);
    expect(keys[2]).toBe(keys[0]);
  });

  it('forgets only the key of the format accepted, so another format whose answer was lost goes again with its first key (review of #495)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReports(hr, {
      export: tooLarge,
      background: (attempt) =>
        attempt < 2
          ? { status: 502, body: { status: 502, code: 'BadGateway', traceId: TRACE } }
          : { status: 202, body: { exportId: EXPORT_ID, status: 'Queued' } },
    });

    await askInBackground(user);
    await screen.findByRole('heading', { level: 3, name: 'No pudimos pedir el reporte' });
    await user.click(screen.getByRole('radio', { name: 'XLSX (Excel)' }));
    await user.click(screen.getByRole('button', { name: 'Generar en segundo plano' }));
    expect(await screen.findByRole('heading', { name: 'Pedimos tu reporte' })).toBeInTheDocument();
    // The CSV whose answer was lost may have been queued: asked for again, it goes with its first key.
    await askInBackground(user);
    await waitFor(() => {
      expect(backgroundRequests(sent)).toHaveLength(3);
    });

    const requests = backgroundRequests(sent);
    expect(requests.map((request) => (request.body as { format: string }).format)).toEqual([
      'csv',
      'xlsx',
      'csv',
    ]);
    const keys = requests.map((request) => request.headers.get('idempotency-key'));
    expect(keys[1]).not.toBe(keys[0]);
    expect(keys[2]).toBe(keys[0]);
  });

  it('keeps "Exportar CSV" disabled while the request in the background has no answer, so the same report is not asked for again with another key (review of #430)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReports(hr, { export: tooLarge });
    const stubbed = globalThis.fetch;
    const held: { answer?: () => void } = {};
    vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
      if (
        new URL(url, 'https://web.test').pathname === '/api/v1/exports/reports' &&
        held.answer === undefined
      ) {
        return new Promise<Response>((resolve) => {
          held.answer = () => {
            resolve(stubbed(url, init));
          };
        });
      }

      return stubbed(url, init);
    });

    await askInBackground(user);
    expect(await screen.findByRole('button', { name: 'Pidiendo el reporte…' })).toBeDisabled();
    // Nor does the format change while the request has no answer (32j-2).
    expect(screen.getByRole('radio', { name: 'XLSX (Excel)' })).toBeDisabled();
    const exportButton = screen.getByRole('button', { name: 'Exportar CSV' });
    expect(exportButton).toBeDisabled();
    await user.click(exportButton);
    expect(exportReads(sent)).toHaveLength(1);

    await waitFor(() => {
      expect(held.answer).toBeDefined();
    });
    held.answer?.();
    expect(await screen.findByRole('heading', { name: 'Pedimos tu reporte' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Exportar CSV' })).toBeEnabled();
    expect(backgroundRequests(sent)).toHaveLength(1);
  });

  it('keeps the key without a connection, and says it may have arrived', async () => {
    const user = userEvent.setup();
    let attempt = 0;
    const { sent } = renderReports(hr, { export: tooLarge });
    const stubbed = globalThis.fetch;
    vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
      if (new URL(url, 'https://web.test').pathname === '/api/v1/exports/reports') {
        attempt += 1;
        if (attempt === 1) {
          sent.push({
            path: '/api/v1/exports/reports',
            search: new URLSearchParams(),
            headers: new Headers(init.headers),
            method: init.method ?? 'GET',
            body: null,
          });
          return Promise.reject(new TypeError('Failed to fetch'));
        }
      }

      return stubbed(url, init);
    });

    await askInBackground(user);
    expect(await screen.findByText('Sin conexión')).toBeInTheDocument();
    expect(
      screen.getByText(
        'No sabemos si la solicitud llegó. Vuelve a intentarlo cuando tengas conexión: si ya había llegado, no se pide dos veces.',
      ),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Generar en segundo plano' }));
    expect(await screen.findByRole('heading', { name: 'Pedimos tu reporte' })).toBeInTheDocument();
    const keys = backgroundRequests(sent).map((request) => request.headers.get('idempotency-key'));
    expect(keys).toHaveLength(2);
    expect(keys[1]).toBe(keys[0]);
  });

  it('asks to confirm the identity on 401 ReauthenticationRequired, back to the same filters, and nothing was asked for', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderReports(
      hr,
      {
        export: tooLarge,
        background: () => ({
          status: 401,
          body: { status: 401, code: 'ReauthenticationRequired' },
          headers: {
            'www-authenticate': 'Bearer error="insufficient_user_authentication", max_age=600',
          },
        }),
      },
      '/reportes?agrupar=centro',
    );

    await askInBackground(user);

    expect(
      await screen.findByRole('heading', { name: 'Confirma tu identidad para generarlo' }),
    ).toBeInTheDocument();
    expect(
      screen.getByText(
        'Generar un reporte en segundo plano pide que hayas iniciado sesión hace poco, así que no se pidió nada. Confirma tu identidad y vuelve a esta página, con los mismos filtros, para pedirlo.',
      ),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Confirmar mi identidad' }));
    expect(assign).toHaveBeenCalledWith(
      '/api/v1/bff/login?returnUrl=%2Freportes%3Fagrupar%3Dcentro&reauthenticate=true',
    );
  });

  it.each([
    [
      'an option the file in the background does not have yet (422 ReportOptionNotAvailable)',
      { status: 422, body: { status: 422, code: 'ReportOptionNotAvailable' } },
      'Este reporte todavía no se genera en segundo plano',
      'Una de sus opciones aún no está disponible para los archivos en segundo plano. No se pidió nada: cambia la vista o acota el reporte para descargarlo aquí.',
    ],
    [
      'no permission (403)',
      { status: 403, body: { status: 403, code: 'Forbidden' } },
      'Sin permiso para exportar',
      'No tienes permiso para generar este reporte en segundo plano. No se pidió nada. Si crees que es un error, habla con RH.',
    ],
    [
      'a report or a filter out of reach (404)',
      { status: 404, body: { status: 404, code: 'NotFound' } },
      'No encontramos el reporte o uno de sus filtros',
      'El reporte o una de las unidades del filtro ya no está disponible para ti. No se pidió nada: revisa los filtros y vuelve a intentarlo.',
    ],
    [
      'the same key still running (409 with Retry-After)',
      {
        status: 409,
        body: { status: 409, code: 'Conflict' },
        headers: { 'retry-after': '1' },
      },
      'Esta solicitud ya está en camino',
      'La enviaste hace un momento y todavía se procesa. Espera unos segundos y vuelve a intentarlo: no se pide dos veces.',
    ],
    [
      'the quota of exports of the tenant (429 with Retry-After)',
      {
        status: 429,
        body: { status: 429, code: 'RateLimited' },
        headers: { 'retry-after': '60' },
      },
      'Llegaste al límite de exportaciones',
      'Tu organización pidió muchas exportaciones en la última hora o ya tiene varias en curso. No se pidió nada: vuelve a intentarlo en 60 segundos.',
    ],
  ] satisfies [string, Reply, string, string][])(
    'says what happened on %s, and nothing else is shown as asked for',
    async (_case, answer, title, body) => {
      const user = userEvent.setup();
      renderReports(hr, { export: tooLarge, background: () => answer });

      await askInBackground(user);

      const heading = await screen.findByRole('heading', { level: 3, name: title });
      expect(around(heading, '[role="alert"]')).toHaveTextContent(body);
      expect(screen.queryByRole('heading', { name: 'Pedimos tu reporte' })).not.toBeInTheDocument();
      expect(screen.getByRole('button', { name: 'Generar en segundo plano' })).toBeEnabled();
    },
  );

  it('sends the person to the downloads center when the same key was already done and its answer lost (409 without Retry-After)', async () => {
    const user = userEvent.setup();
    renderReports(hr, {
      export: tooLarge,
      background: () => ({ status: 409, body: { status: 409, code: 'Conflict' } }),
    });

    await askInBackground(user);

    const heading = await screen.findByRole('heading', {
      level: 3,
      name: 'Tu reporte quizá ya quedó pedido',
    });
    const alert = around(heading, '[role="alert"]');
    expect(alert).toHaveTextContent(
      'Recibimos esta solicitud, pero se perdió su respuesta. Búscalo en el centro de descargas antes de pedirlo otra vez.',
    );
    expect(within(alert).getByRole('link', { name: 'Ir al centro de descargas' })).toHaveAttribute(
      'href',
      '/reportes/descargas',
    );
  });
});
