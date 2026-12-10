import type {
  ReportMetricView,
  ReportRecordQualityView,
  ReportView,
  TodayBoardCounters,
  TodayBoardView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { TODAY_REFRESH_MS } from './dashboard';

const ME = '0190a000-0000-7000-8000-000000000001';

/** A session of the tenant with the permissions given, over others; `own` are the ones the person holds only for themselves. */
const tenantSession = (roles: string[], permissions: string[], own: string[] = []) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: '2999-01-01T00:00:00Z',
  roles,
  permissions: [...permissions, ...own],
  permissionsOverOthers: permissions,
});
// The permissions of each role that shape the start page (05 §8.5, PermissionMatrix).
const hr = tenantSession(['HrGeneralist'], ['Organization.View', 'Team.View', 'Report.View']);
// Support inside a tenant (a support grant, Support() in PermissionMatrix): Organization.View and Report.View, out of the audience of REP-019.
const support = tenantSession(['PlatformSupport'], ['Organization.View', 'Report.View']);
const admin = tenantSession(
  ['TenantAdmin'],
  ['Organization.View', 'Team.View', 'Report.View', 'Employer.Manage'],
);
const auditor = tenantSession(['Auditor'], ['Organization.View', 'Report.View']);
const manager = tenantSession(['Manager'], ['Team.View', 'Report.View']);
const platform = tenantSession(['PlatformSupport'], ['Platform.View', 'Organization.View']);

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

/** The board of 10-dic at 09:00 in Mexico City (15:00 UTC). */
const board = (overrides: Partial<TodayBoardCounters> = {}, asOf = '2026-12-10T15:00:00Z') =>
  ({
    asOf,
    date: '2026-12-10',
    metricVersion: 'met/v1',
    counters: counters(overrides),
    presenceRate: { value: 0.75, numerator: 3, denominator: 4 },
  }) satisfies TodayBoardView;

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

/** REP-019 of 1 to 10-dic, calculated at 08:45 in Mexico City (14:45 UTC). */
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

interface Sent {
  path: string;
  search: URLSearchParams;
  headers: Headers;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

interface Api {
  /** GET /dashboards/today, for each read (1, 2, …) with the If-None-Match it sent; by default the board with the ETag W/"a". */
  today?: (read: number, ifNoneMatch: string | null) => Reply;
  /** GET /reports/record-quality; by default REP-019 with its totals. */
  quality?: () => Reply;
}

const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const throttled: Reply = {
  status: 429,
  body: { status: 429, code: 'TooManyRequests', traceId: TRACE },
};

/** The app at `/` against a fake API of the session, the board of today and REP-019. */
function renderHome(session: ReturnType<typeof tenantSession>, api: Api = {}) {
  const sent: Sent[] = [];
  let reads = 0;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const parsed = new URL(url, 'https://web.test');
    const headers = new Headers(init.headers);
    sent.push({ path: parsed.pathname, search: parsed.searchParams, headers });
    const reply = ({ status, body, headers: extra = {} }: Reply) => {
      const json = body === undefined ? null : JSON.stringify(body);
      return Promise.resolve(
        new Response(json, {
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
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/dashboards/today') {
      reads += 1;
      return reply(
        api.today?.(reads, headers.get('if-none-match')) ?? {
          status: 200,
          body: board(),
          headers: { etag: 'W/"a"' },
        },
      );
    }

    if (parsed.pathname === '/api/v1/reports/record-quality') {
      return reply(api.quality?.() ?? { status: 200, body: report() });
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: ['/'] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const boardReads = (sent: Sent[]) =>
  sent.filter((request) => request.path === '/api/v1/dashboards/today');

const qualityReads = (sent: Sent[]) =>
  sent.filter((request) => request.path === '/api/v1/reports/record-quality');

/** The names of the tiles of a row, as a screen reader says them. */
const tileNames = (row: HTMLElement) =>
  within(row)
    .queryAllByRole('listitem')
    .map((item) => item.firstElementChild?.getAttribute('aria-label'));

/** 10-dic at 09:00:20 in Mexico City: the board of 09:00 is 20 s old. */
const NOW = new Date('2026-12-10T15:00:20Z');

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the start page of HR (UX-070, decision S19)', () => {
  it('shows the row "Hoy" and the row "Defendibilidad del registro" with the tiles the API gives a value for', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(NOW);
    const { sent } = renderHome(hr);

    expect(await screen.findByRole('heading', { level: 1, name: 'Inicio' })).toBeInTheDocument();
    const today = await screen.findByRole('region', { name: 'Hoy' });
    expect(await within(today).findByRole('list', { name: 'Hoy' })).toBeInTheDocument();
    expect(tileNames(today)).toEqual([
      'Presentes / Programados: 3 de 4',
      'Sin registrar: 1',
      'En revisión: 1',
    ]);
    expect(today).toHaveTextContent('10/12/2026 · Actualizado hace 20 s');

    const quality = screen.getByRole('region', { name: 'Defendibilidad del registro' });
    expect(await within(quality).findByRole('list')).toBeInTheDocument();
    expect(tileNames(quality)).toEqual([
      'Convenio aceptado: 91.1%',
      'Jornadas en disputa: 2',
      'Jornadas incompletas: 5',
    ]);
    expect(quality).toHaveTextContent('Del 01/12/2026 al 10/12/2026 · calculado 08:45');
    expect(screen.getByText('Las horas son de la Ciudad de México.')).toBeInTheDocument();

    // REP-019 of the month in progress up to today in Mexico City, asked for once (not polled, S1); no person in the address.
    expect(qualityReads(sent).map((request) => request.search.toString())).toEqual([
      'from=2026-12-01&to=2026-12-10',
    ]);
    expect(boardReads(sent)).toHaveLength(1);
    expect(boardReads(sent)[0]?.headers.get('if-none-match')).toBeNull();

    // SUPUESTO of part 32g-1: no tile is a link while its screen does not exist; the word "Falta" is never used.
    expect(within(today).queryAllByRole('link')).toEqual([]);
    expect(within(quality).queryAllByRole('link')).toEqual([]);
    expect(document.body).not.toHaveTextContent(/Falta/);
  });

  it('the auditor, without Team.View, has no row "Hoy" and never asks for the board', async () => {
    const { sent } = renderHome(auditor);

    const quality = await screen.findByRole('region', { name: 'Defendibilidad del registro' });
    expect(await within(quality).findByRole('list')).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Hoy' })).not.toBeInTheDocument();
    expect(boardReads(sent)).toEqual([]);
  });

  it('support, with Report.View but out of the audience of REP-019 (04 §4), has no row "Defendibilidad del registro" and never asks for it', async () => {
    const { sent } = renderHome(support);

    expect(await screen.findByText('Todavía no hay nada que mostrar')).toBeInTheDocument();
    expect(
      screen.queryByRole('region', { name: 'Defendibilidad del registro' }),
    ).not.toBeInTheDocument();
    expect(qualityReads(sent)).toEqual([]);
    expect(boardReads(sent)).toEqual([]);
  });

  it('a manager (Team.View without Organization.View) starts on UX-050 "Mi equipo hoy" (S19, part 32g-2), never on the board of HR', async () => {
    const { sent, router } = renderHome(manager);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Mi equipo hoy' }),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/equipo');
    expect(screen.queryByRole('region', { name: 'Hoy' })).not.toBeInTheDocument();
    expect(boardReads(sent)).toEqual([]);
    expect(qualityReads(sent)).toEqual([]);
  });

  it('the platform never lands on the board of a tenant', async () => {
    const { sent } = renderHome(platform);

    expect(await screen.findByText('Todavía no hay nada que mostrar')).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Hoy' })).not.toBeInTheDocument();
    expect(
      screen.queryByRole('region', { name: 'Defendibilidad del registro' }),
    ).not.toBeInTheDocument();
    expect(boardReads(sent)).toEqual([]);
    expect(qualityReads(sent)).toEqual([]);
  });

  it('leaves out the tiles without a source and shows a rate without a base as "—", never as 0', async () => {
    renderHome(hr, {
      today: () => ({
        status: 200,
        body: board({ late: 14, underReview: null, kiosksOffline: 0 }),
        headers: { etag: 'W/"a"' },
      }),
      quality: () => ({
        status: 200,
        body: report(
          recordQuality({
            agreementRate: metric(null),
            disputedWorkdays: null,
            incompleteWorkdays: metric(0),
          }),
        ),
      }),
    });

    const today = await screen.findByRole('region', { name: 'Hoy' });
    expect(await within(today).findByRole('list')).toBeInTheDocument();
    expect(tileNames(today)).toEqual([
      'Presentes / Programados: 3 de 4',
      'Sin registrar: 1',
      'Retardos: 14',
      'Kioscos sin conexión: 0',
    ]);

    const quality = screen.getByRole('region', { name: 'Defendibilidad del registro' });
    expect(await within(quality).findByRole('list')).toBeInTheDocument();
    expect(tileNames(quality)).toEqual(['Convenio aceptado: sin dato', 'Jornadas incompletas: 0']);
    expect(
      within(quality).getByRole('group', { name: 'Convenio aceptado: sin dato' }),
    ).toHaveTextContent('Convenio aceptado —');
    expect(within(quality).queryByText('0%')).not.toBeInTheDocument();
  });

  it('reads the board again every 30 s with its ETag: a 304 keeps the counters and only moves "Actualizado hace…"', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
    vi.setSystemTime(NOW);
    const { sent } = renderHome(hr, {
      today: (read, ifNoneMatch) => {
        if (read === 1) {
          return { status: 200, body: board(), headers: { etag: 'W/"a"' } };
        }

        if (read === 2 && ifNoneMatch === 'W/"a"') {
          return { status: 304, headers: { etag: 'W/"a"' } };
        }

        // The counters changed: a new body with a new tag.
        return {
          status: 200,
          body: board({ present: 4, notRegistered: 0 }, '2026-12-10T15:01:15Z'),
          headers: { etag: 'W/"b"' },
        };
      },
    });

    const today = await screen.findByRole('region', { name: 'Hoy' });
    expect(await within(today).findByText('Actualizado hace 20 s')).toBeInTheDocument();

    act(() => {
      vi.advanceTimersByTime(TODAY_REFRESH_MS - 1);
    });
    expect(boardReads(sent)).toHaveLength(1);
    expect(within(today).getByText('Actualizado hace 49 s')).toBeInTheDocument();

    act(() => {
      vi.advanceTimersByTime(1);
    });
    expect(await within(today).findByText('Actualizado hace un momento')).toBeInTheDocument();
    expect(boardReads(sent)).toHaveLength(2);
    expect(boardReads(sent)[1]?.headers.get('if-none-match')).toBe('W/"a"');
    expect(tileNames(today)).toEqual([
      'Presentes / Programados: 3 de 4',
      'Sin registrar: 1',
      'En revisión: 1',
    ]);

    act(() => {
      vi.advanceTimersByTime(10_000);
    });
    expect(within(today).getByText('Actualizado hace 10 s')).toBeInTheDocument();

    act(() => {
      vi.advanceTimersByTime(TODAY_REFRESH_MS - 10_000);
    });
    await waitFor(() => {
      expect(tileNames(today)).toEqual([
        'Presentes / Programados: 4 de 4',
        'Sin registrar: 0',
        'En revisión: 1',
      ]);
    });
    expect(boardReads(sent)[2]?.headers.get('if-none-match')).toBe('W/"a"');
    // The 200 brings the moment of its counters (asOf 09:01:15), 5 s before the answer.
    expect(within(today).getByText('Actualizado hace 5 s')).toBeInTheDocument();

    act(() => {
      vi.advanceTimersByTime(TODAY_REFRESH_MS);
    });
    await waitFor(() => {
      expect(boardReads(sent)).toHaveLength(4);
    });
    expect(boardReads(sent)[3]?.headers.get('if-none-match')).toBe('W/"b"');
  });

  it('keeps the counters on screen when a read again fails, and says so', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    renderHome(hr, {
      today: (read) =>
        read === 1 ? { status: 200, body: board(), headers: { etag: 'W/"a"' } } : throttled,
    });

    const today = await screen.findByRole('region', { name: 'Hoy' });
    expect(await within(today).findByRole('list')).toBeInTheDocument();

    act(() => {
      vi.advanceTimersByTime(TODAY_REFRESH_MS);
    });

    expect(await within(today).findByRole('status')).toHaveTextContent(
      'No pudimos actualizar estas cifras. Lo intentaremos de nuevo en 30 segundos.',
    );
    expect(tileNames(today)).toEqual([
      'Presentes / Programados: 3 de 4',
      'Sin registrar: 1',
      'En revisión: 1',
    ]);
  });

  it('an error with nothing to show is the standard error of its row, with the support code and "Reintentar"', async () => {
    const user = userEvent.setup();
    renderHome(hr, {
      today: (read) =>
        read === 1 ? throttled : { status: 200, body: board(), headers: { etag: 'W/"a"' } },
    });

    const today = await screen.findByRole('region', { name: 'Hoy' });
    expect(await within(today).findByText('Código: 4BF9-2F35')).toBeInTheDocument();
    // The other row does not depend on it.
    const quality = screen.getByRole('region', { name: 'Defendibilidad del registro' });
    expect(within(quality).getAllByRole('listitem')).toHaveLength(3);

    await user.click(within(today).getByRole('button', { name: 'Reintentar' }));

    expect(await within(today).findByRole('list')).toBeInTheDocument();
    expect(tileNames(today)).toHaveLength(3);
  });

  it('a new tenant sees the way to the assistant (UX-090) instead of rows of zeros; the link only for whoever can use it', async () => {
    const empty = {
      today: () => ({
        status: 200,
        body: board({ scheduled: 0, present: 0, notRegistered: 0, underReview: 0 }),
        headers: { etag: 'W/"a"' },
      }),
      quality: () => ({ status: 200, body: report(recordQuality(), 0) }),
    };
    renderHome(admin, empty);

    expect(
      await screen.findByRole('heading', { name: 'Aún no hay registros' }),
    ).toBeInTheDocument();
    expect(screen.getByText('Completa el asistente para empezar.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Ir al asistente' })).toHaveAttribute(
      'href',
      '/configuracion/asistente',
    );
    expect(screen.queryByRole('region', { name: 'Hoy' })).not.toBeInTheDocument();
  });

  it('HR without Employer.Manage sees the empty state without a link it could not open', async () => {
    renderHome(hr, {
      today: () => ({
        status: 200,
        body: board({ scheduled: 0, present: 0, notRegistered: 0 }),
        headers: { etag: 'W/"a"' },
      }),
      quality: () => ({ status: 200, body: report(recordQuality(), '0') }),
    });

    expect(
      await screen.findByRole('heading', { name: 'Aún no hay registros' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Ir al asistente' })).not.toBeInTheDocument();
  });
});
