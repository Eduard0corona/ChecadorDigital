import type { TimesheetProgressCounts, TimesheetProgressItem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

const ME = '0190a000-0000-7000-8000-000000000009';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const PATH = '/asistencia/resumenes-semanales';

const sessionOf = (overOthers: string[], own: string[] = []) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['HrGeneralist'],
  permissions: own,
  permissionsOverOthers: overOthers,
});
// PermissionMatrix: HR reads the summaries (Timesheet.View) and the reports (Report.View, which tells the first day of the week) over others.
const hr = sessionOf(['Timesheet.View', 'Report.View']);

/** Wednesday 16-dic-2026 at 12:00 in Mexico City: the last week that ended is the one of 7 to 13-dic. */
const NOW = new Date('2026-12-16T18:00:00Z');

const counts = (overrides: Partial<TimesheetProgressCounts> = {}): TimesheetProgressCounts => ({
  issued: 5,
  pending: 1,
  acknowledged: 2,
  objected: 1,
  noResponse: 1,
  closed: 4,
  acknowledgedAnyVersion: 3,
  objectedDates: 2,
  ...overrides,
});

const item = (
  name: string,
  overrides: Partial<TimesheetProgressItem> = {},
): TimesheetProgressItem => ({
  timesheetId: `ts-${name}`,
  employee: { employeeId: `emp-${name}`, displayName: name },
  version: 1,
  status: 'Acknowledged',
  deliveredAt: '2026-12-14T06:00:00.000Z',
  responseDueAt: '2026-12-20T05:59:59.999Z',
  objectionCaseId: null,
  ...overrides,
});

/** The week of 7 to 13-dic: Ana agreed, Beto objected with his case, Ciro did not answer, Dana waits, Eva's term ended without the job writing it. */
const WEEK = [
  item('Ana', { version: 2 }),
  item('Beto', { status: 'Objected', objectionCaseId: 'case-1' }),
  item('Ciro', { status: 'NoResponse', responseDueAt: '2026-12-15T05:59:59.999Z' }),
  item('Dana', { status: 'Pending' }),
  item('Eva', { status: 'Pending', responseDueAt: '2026-12-16T17:59:59.999Z' }),
];

interface Reply {
  status: number;
  body?: unknown;
}

interface Api {
  /** The answer to each read of `GET /timesheets`, by its query; the default is the week above in one page. */
  progress?: (search: URLSearchParams) => Reply | Promise<Reply>;
  /** The first day of the week a report says (RN-006), or a failure. */
  weekStart?: string | Reply;
}

function renderProgress(session: ReturnType<typeof sessionOf>, api: Api = {}, path = PATH) {
  const sent: { path: string; search: URLSearchParams }[] = [];
  vi.stubGlobal('fetch', (url: string) => {
    const parsed = new URL(url, 'https://web.test');
    sent.push({ path: parsed.pathname, search: parsed.searchParams });
    const reply = ({ status, body }: Reply) =>
      Promise.resolve(
        new Response(body === undefined ? null : JSON.stringify(body), {
          status,
          headers:
            body === undefined
              ? {}
              : { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' },
        }),
      );
    switch (parsed.pathname) {
      case '/api/v1/bff/session':
        return reply({ status: 200, body: session });
      case '/api/v1/reports/attendance': {
        const weekStart = api.weekStart ?? 'Monday';
        return reply(
          typeof weekStart === 'string'
            ? { status: 200, body: { weekStart, rows: [], nextCursor: null } }
            : weekStart,
        );
      }
      case '/api/v1/timesheets':
        return Promise.resolve(api.progress?.(parsed.searchParams)).then((answer) =>
          reply(
            answer ?? {
              status: 200,
              body: {
                weekStart: parsed.searchParams.get('weekStart'),
                counts: counts(),
                items: WEEK,
                nextCursor: null,
              },
            },
          ),
        );
      default:
        return reply({ status: 404, body: { status: 404, code: 'NotFound', traceId: TRACE } });
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const reads = (sent: { path: string; search: URLSearchParams }[]) =>
  sent.filter((each) => each.path === '/api/v1/timesheets').map((each) => each.search.toString());

const tile = (label: string) =>
  screen
    .getAllByRole('listitem')
    .find((each) => each.textContent.startsWith(label) && each.closest('main') !== null);

const statuses = () =>
  screen
    .getAllByRole('row')
    .slice(1)
    .map((row) => [
      within(row).getByRole('rowheader').textContent,
      within(row).getAllByRole('cell')[1]?.textContent,
    ]);

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-024 for HR and managers: the conformity of a week (07 GET /timesheets, MET-046; BLK-F1-028 part 28g-2a)', () => {
  it('opens on the last week that ended, from the menu, with the counts of the API and their rates over the answered or expired', async () => {
    const { sent } = renderProgress(hr);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Resúmenes semanales' }),
    ).toBeVisible();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).getByRole('link', { name: 'Resúmenes semanales' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    await screen.findByRole('table');
    expect(reads(sent)).toEqual(['weekStart=2026-12-07&limit=50']);
    expect(tile('Entregados')).toHaveTextContent(/^Entregados\s*5/);
    expect(tile('Esperando al trabajador')).toHaveTextContent(/Esperando al trabajador\s*1/);
    expect(tile('Conformes')).toHaveTextContent(/Conformes\s*2.*50%\sde 4 respondidos o vencidos/);
    expect(tile('Con objeciones')).toHaveTextContent(/1.*25%\sde 4/);
    expect(tile('Sin respuesta')).toHaveTextContent(/1.*25%\sde 4/);
    expect(tile('Confirmados en alguna versión')).toHaveTextContent(/3.*75%\sde 4/);
    expect(tile('Días objetados')).toHaveTextContent(/^Días objetados\s*2/);
  });

  it('lists the last version of each worker with its status, never a version without an answer as agreed (D14), and its instants with their offset', async () => {
    renderProgress(hr);

    await screen.findByRole('table', {
      name: 'Resúmenes de la semana del 07/12/2026 al 13/12/2026',
    });
    expect(statuses()).toEqual([
      ['Ana', 'Conforme'],
      ['Beto', 'Con objeciones'],
      ['Ciro', 'Sin respuesta'],
      ['Dana', 'Esperando al trabajador'],
      // Past its last instant, a Pending is "Sin respuesta", by the same instant as the worker's page.
      ['Eva', 'Sin respuesta'],
    ]);
    const beto = screen.getByRole('rowheader', { name: 'Beto' }).closest('tr');
    expect(beto).not.toBeNull();
    if (beto !== null) {
      expect(
        within(beto)
          .getAllByRole('cell')
          .map((cell) => cell.textContent),
      ).toEqual([
        '1',
        'Con objeciones',
        '14/12/2026 00:00 (UTC−06:00)',
        '19/12/2026 23:59 (UTC−06:00)',
        'Con caso para RH',
      ]);
    }
    expect(
      screen.getByText(/la de referencia: no es necesariamente la zona de cada trabajador/),
    ).toBeVisible();
  });

  it('says that a rate has no base yet instead of 0 %', async () => {
    renderProgress(hr, {
      progress: () => ({
        status: 200,
        body: {
          weekStart: '2026-12-07',
          counts: counts({
            issued: 2,
            pending: 2,
            acknowledged: 0,
            objected: 0,
            noResponse: 0,
            closed: 0,
            acknowledgedAnyVersion: 0,
            objectedDates: 0,
          }),
          items: [item('Dana', { status: 'Pending' }), item('Ana', { status: 'Pending' })],
          nextCursor: null,
        },
      }),
    });

    await screen.findByRole('table');
    expect(tile('Conformes')).toHaveTextContent('Sin respondidos ni vencidos todavía');
    expect(screen.queryByText(/\b0\s?%/)).toBeNull();
  });

  it('filters the list by a counter, which keeps the counts, and shows everybody again', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderProgress(hr, {
      progress: (search) => ({
        status: 200,
        body: {
          weekStart: '2026-12-07',
          counts: counts(),
          items: search.get('status') === 'Objected' ? [WEEK[1]] : WEEK,
          nextCursor: null,
        },
      }),
    });

    await screen.findByRole('table');
    await user.click(screen.getByRole('button', { name: /^Con objeciones/ }));
    expect(await screen.findByText('Solo «Con objeciones».')).toBeVisible();
    expect(screen.getAllByRole('row')).toHaveLength(2);
    expect(screen.getByRole('button', { name: /^Con objeciones/ })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    expect(tile('Entregados')).toHaveTextContent(/^Entregados\s*5/);
    expect(router.state.location.search).toBe('?semana=2026-12-07&estado=Objected');

    await user.click(screen.getByRole('button', { name: 'Mostrar todos' }));
    expect(await screen.findAllByRole('row')).toHaveLength(6);
    expect(reads(sent)).toEqual([
      'weekStart=2026-12-07&limit=50',
      'weekStart=2026-12-07&status=Objected&limit=50',
      'weekStart=2026-12-07&limit=50',
    ]);
  });

  it('keeps the focus on the counter while the filter loads, and on the list title after showing everybody', async () => {
    const user = userEvent.setup();
    let release: (reply: Reply) => void = () => undefined;
    renderProgress(hr, {
      progress: (search) =>
        search.get('status') === 'Objected'
          ? new Promise<Reply>((resolve) => {
              release = resolve;
            })
          : {
              status: 200,
              body: { weekStart: '2026-12-07', counts: counts(), items: WEEK, nextCursor: null },
            },
    });

    await screen.findByRole('table');
    const objected = screen.getByRole('button', { name: /^Con objeciones/ });
    objected.focus();
    await user.keyboard('{Enter}');
    // While the filter loads, the counters stay and the rows of everybody are not shown under the filter.
    expect(await screen.findByText('Solo «Con objeciones».')).toBeVisible();
    expect(screen.getByRole('button', { name: /^Con objeciones/ })).toHaveFocus();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
    expect(tile('Entregados')).toHaveTextContent(/^Entregados\s*5/);

    release({
      status: 200,
      body: { weekStart: '2026-12-07', counts: counts(), items: [WEEK[1]], nextCursor: null },
    });
    expect(await screen.findAllByRole('row')).toHaveLength(2);
    expect(screen.getByRole('button', { name: /^Con objeciones/ })).toHaveFocus();

    await user.click(screen.getByRole('button', { name: 'Mostrar todos' }));
    expect(await screen.findAllByRole('row')).toHaveLength(6);
    expect(screen.getByRole('heading', { level: 2, name: 'Trabajadores' })).toHaveFocus();
  });

  it('moves week by week and reads any day of the week in the address as its first day', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderProgress(hr, {}, `${PATH}?semana=2026-12-10`);

    await screen.findByRole('table', { name: /del 07\/12\/2026 al 13\/12\/2026/ });
    await user.click(screen.getByRole('button', { name: 'Periodo anterior' }));
    await screen.findByRole('table', { name: /del 30\/11\/2026 al 06\/12\/2026/ });
    expect(router.state.location.search).toBe('?semana=2026-11-30');
    expect(reads(sent)).toEqual(['weekStart=2026-12-07&limit=50', 'weekStart=2026-11-30&limit=50']);
  });

  it('takes the first day of the week of the tenant, never Monday as a constant (RN-006)', async () => {
    const { sent } = renderProgress(hr, { weekStart: 'Sunday' });

    await screen.findByRole('table', { name: /del 06\/12\/2026 al 12\/12\/2026/ });
    expect(reads(sent)).toEqual(['weekStart=2026-12-06&limit=50']);
  });

  it('reads the next page with the cursor of the API', async () => {
    const user = userEvent.setup();
    const { sent } = renderProgress(hr, {
      progress: (search) => ({
        status: 200,
        body: {
          weekStart: '2026-12-07',
          counts: counts(),
          items: search.get('cursor') === null ? WEEK.slice(0, 3) : WEEK.slice(3),
          nextCursor: search.get('cursor') === null ? 'c2' : null,
        },
      }),
    });

    await user.click(await screen.findByRole('button', { name: 'Ver más trabajadores' }));
    expect(await screen.findAllByRole('row')).toHaveLength(6);
    expect(reads(sent)).toEqual([
      'weekStart=2026-12-07&limit=50',
      'weekStart=2026-12-07&limit=50&cursor=c2',
    ]);
    expect(screen.queryByRole('button', { name: 'Ver más trabajadores' })).toBeNull();
  });

  it('says that the week has no summaries in the scope', async () => {
    renderProgress(hr, {
      progress: () => ({
        status: 200,
        body: {
          weekStart: '2026-12-07',
          counts: counts({
            issued: 0,
            pending: 0,
            acknowledged: 0,
            objected: 0,
            noResponse: 0,
            closed: 0,
            acknowledgedAnyVersion: 0,
            objectedDates: 0,
          }),
          items: [],
          nextCursor: null,
        },
      }),
    });

    expect(
      await screen.findByRole('heading', { name: 'No hay resúmenes de esta semana a tu alcance' }),
    ).toBeVisible();
    expect(screen.queryByRole('table')).toBeNull();
  });

  it('says when the first day of the week cannot be read, and reads it again', async () => {
    const user = userEvent.setup();
    let failing = true;
    const { sent } = renderProgress(hr, {
      get weekStart() {
        return failing
          ? { status: 403, body: { status: 403, code: 'Forbidden', traceId: TRACE } }
          : 'Monday';
      },
    });

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No pudimos saber en qué día empieza la semana en tu empresa.',
    );
    expect(reads(sent)).toEqual([]);
    failing = false;
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));
    expect(await screen.findByRole('table')).toBeVisible();
  });

  it('shows what the API refuses as such (403), and never offers the section to whoever reads only their own summaries', async () => {
    renderProgress(hr, {
      progress: () => ({ status: 403, body: { status: 403, code: 'Forbidden', traceId: TRACE } }),
    });
    expect(
      await screen.findByRole('heading', {
        name: 'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
      }),
    ).toBeVisible();
    vi.unstubAllGlobals();
    document.body.innerHTML = '';

    const { sent } = renderProgress(sessionOf([], ['Timesheet.View', 'Punch.Record']));
    expect(await screen.findByRole('heading', { level: 1, name: 'Sin acceso' })).toBeVisible();
    expect(
      within(screen.getByRole('navigation', { name: 'Menú principal' })).queryByRole('link', {
        name: 'Resúmenes semanales',
      }),
    ).toBeNull();
    expect(reads(sent)).toEqual([]);
  });
});
