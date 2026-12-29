import type {
  CaseTransitionView,
  ObjectionCaseDetail,
  ObjectionCaseSummary,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

const ME = '0190a000-0000-7000-8000-000000000009';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const PATH = '/asistencia/casos-objecion';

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
// PermissionMatrix: HR reads and manages the summaries over others; a manager only reads them (Timesheet.View).
const hr = sessionOf(['Timesheet.View', 'Timesheet.Manage']);
const manager = sessionOf(['Timesheet.View']);

const summary = (overrides: Partial<ObjectionCaseSummary> = {}): ObjectionCaseSummary => ({
  objectionCaseId: 'case-1',
  timesheetId: 'ts-1',
  employee: { employeeId: 'emp-beto', displayName: 'Beto Ruiz' },
  weekStart: '2026-12-07',
  objectedDates: ['2026-12-08', '2026-12-10'],
  status: 'Open',
  assignedTo: null,
  openedAt: '2026-12-14T06:00:00.000Z',
  resolvedAt: null,
  resolutionCode: null,
  ...overrides,
});

const step = (overrides: Partial<CaseTransitionView> = {}): CaseTransitionView => ({
  eventId: 'ev-1',
  eventType: 'Assigned',
  fromStatus: 'Open',
  toStatus: 'InProgress',
  recordedAt: '2026-12-15T16:00:00.000Z',
  actorKind: 'User',
  actorDisplayName: 'Hilda Paz',
  explanation: null,
  ...overrides,
});

const detailOf = (overrides: Partial<ObjectionCaseDetail> = {}): ObjectionCaseDetail => ({
  case: summary({
    status: 'Resolved',
    assignedTo: { userId: 'user-ivan', displayName: null },
    resolvedAt: '2026-12-16T18:00:00.000Z',
    resolutionCode: 'NoChangeNeeded',
  }),
  timesheet: {
    timesheetId: 'ts-1',
    version: 1,
    status: 'Objected',
    contentSha256: 'abc',
    supersededById: null,
  },
  history: [
    step(),
    step({ eventId: 'ev-2', fromStatus: 'InProgress', actorDisplayName: null }),
    step({
      eventId: 'ev-3',
      eventType: 'NoChangeNeeded',
      fromStatus: 'InProgress',
      toStatus: 'Resolved',
      recordedAt: '2026-12-16T18:00:00.000Z',
      explanation: { state: 'Available', text: 'Los marcajes coinciden con la bitácora.' },
    }),
  ],
  historyComplete: true,
  ...overrides,
});

interface Reply {
  status: number;
  body?: unknown;
}

interface Api {
  /** The answer to each read of the list, by its query; the default is one page with Beto's open case. */
  list?: (search: URLSearchParams) => Reply;
  /** The answer to the detail of a case; the default is Beto's closed case. */
  detail?: (caseId: string) => Reply;
}

function renderCases(session: ReturnType<typeof sessionOf>, api: Api = {}, path = PATH) {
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
    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/timesheet-objection-cases') {
      return reply(
        api.list?.(parsed.searchParams) ?? {
          status: 200,
          body: { items: [summary()], nextCursor: null },
        },
      );
    }

    const detail = /^\/api\/v1\/timesheet-objection-cases\/([^/]+)$/.exec(parsed.pathname);
    if (detail !== null) {
      return reply(
        api.detail?.(decodeURIComponent(detail[1] ?? '')) ?? { status: 200, body: detailOf() },
      );
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound', traceId: TRACE } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, router, queryClient };
}

const listReads = (sent: { path: string; search: URLSearchParams }[]) =>
  sent
    .filter((each) => each.path === '/api/v1/timesheet-objection-cases')
    .map((each) => each.search.toString());

/** An element the test needs to be there. */
function defined(element: HTMLElement | undefined): HTMLElement {
  if (element === undefined) {
    throw new Error('Missing element.');
  }

  return element;
}

/** The row of a worker in the table. */
async function rowOf(name: string): Promise<HTMLElement> {
  const row = (await screen.findByRole('rowheader', { name })).closest('tr');
  if (row === null) {
    throw new Error(`No row for ${name}.`);
  }

  return row;
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('the inbox of the cases of objection (BLK-F1-028 part 28g-2b-2)', () => {
  it('opens on the cases still waiting, from the menu, with the worker, the week, the dates, the status and who took it', async () => {
    const { sent } = renderCases(hr, {}, '/');
    await userEvent.click(await screen.findByRole('link', { name: 'Casos de objeción' }));

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Casos de objeción' }),
    ).toBeVisible();
    const row = await rowOf('Beto Ruiz');
    const cells = within(row)
      .getAllByRole('cell')
      .map((cell) => cell.textContent);
    expect(cells.slice(0, 4)).toEqual([
      '07/12/2026',
      '08/12/2026, 10/12/2026',
      'Abierto',
      'Sin asignar',
    ]);
    expect(listReads(sent)).toEqual(['status=Open&status=InProgress&limit=50']);
    expect(screen.getByRole('link', { name: 'Pendientes' })).toHaveAttribute(
      'aria-current',
      'page',
    );
  });

  it('says "Identidad no disponible" for who took a case and left the tenant, never their account', async () => {
    renderCases(hr, {
      list: () => ({
        status: 200,
        body: {
          items: [
            summary({
              status: 'InProgress',
              assignedTo: { userId: 'user-ivan', displayName: null },
            }),
          ],
          nextCursor: null,
        },
      }),
    });

    const row = await rowOf('Beto Ruiz');
    expect(within(row).getByText('Identidad no disponible')).toBeVisible();
    expect(row.textContent).not.toContain('user-ivan');
  });

  it('reads another tab with its statuses, and the next page with the cursor of the API', async () => {
    const { sent } = renderCases(hr, {
      list: (search) =>
        search.has('cursor')
          ? {
              status: 200,
              body: {
                items: [
                  summary({
                    objectionCaseId: 'case-2',
                    employee: { employeeId: 'e2', displayName: 'Ana Gil' },
                  }),
                ],
                nextCursor: null,
              },
            }
          : { status: 200, body: { items: [summary()], nextCursor: 'next-page' } },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Ver más casos' }));
    expect(await screen.findByRole('rowheader', { name: 'Ana Gil' })).toBeVisible();
    await userEvent.click(screen.getByRole('link', { name: 'Resueltos' }));
    await screen.findByRole('heading', { level: 2, name: 'Resueltos' });
    await userEvent.click(screen.getByRole('link', { name: 'Todos' }));
    await screen.findByRole('heading', { level: 2, name: 'Todos' });

    expect(listReads(sent)).toEqual([
      'status=Open&status=InProgress&limit=50',
      'status=Open&status=InProgress&limit=50&cursor=next-page',
      'status=Resolved&limit=50',
      'limit=50',
    ]);
  });

  it('says when a tab has no case', async () => {
    renderCases(hr, { list: () => ({ status: 200, body: { items: [], nextCursor: null } }) });
    expect(await screen.findByText('No hay casos pendientes a tu alcance.')).toBeVisible();
  });

  it('shows what the API refuses as such (403): the API decides the scope', async () => {
    renderCases(hr, {
      list: () => ({ status: 403, body: { status: 403, code: 'Forbidden', traceId: TRACE } }),
    });
    expect(
      await screen.findByText(
        'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
      ),
    ).toBeVisible();
  });

  it('is not in the menu of a manager, who reads summaries but no case, and the page says "Sin acceso" without reading anything', async () => {
    const { sent } = renderCases(manager, {}, PATH);

    expect(await screen.findByText('Sin acceso')).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Casos de objeción' })).toBeNull();
    expect(listReads(sent)).toEqual([]);
  });
});

describe('the detail of a case of objection (BLK-F1-028 part 28g-2b-2)', () => {
  it('opens from the inbox and shows the case, the version and its transitions with who acted and the explanation of the close', async () => {
    renderCases(hr);
    await userEvent.click(await screen.findByRole('link', { name: 'Beto Ruiz' }));

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Caso de objeción de Beto Ruiz' }),
    ).toBeVisible();
    expect(screen.getByText('Resuelto')).toBeVisible();
    expect(screen.getByText('Versión 1, objetada')).toBeVisible();
    const steps = within(
      screen.getByRole('region', { name: 'Lo que ha pasado con el caso' }),
    ).getAllByRole('listitem');
    const [first, second, third] = steps.map((each) => each);
    expect(steps.map((each) => within(each).getByText(/^(Lo tomó|Lo cerró)/).textContent)).toEqual([
      'Lo tomó',
      'Lo tomó',
      'Lo cerró sin cambios en el registro',
    ]);
    expect(within(defined(first)).getByText('Quién: Hilda Paz')).toBeVisible();
    // Iván left the tenant: his transition stays, without a name, and so does the assignee of the case.
    expect(within(defined(second)).getByText('Quién: Identidad no disponible')).toBeVisible();
    expect(screen.getAllByText('Identidad no disponible').length).toBeGreaterThan(0);
    expect(
      within(defined(third)).getByText('Los marcajes coinciden con la bitácora.'),
    ).toBeVisible();
    expect(screen.queryByRole('note')).toBeNull();
  });

  it('says when earlier transitions were left out, and the explanation erased by the retention or missing, never "sin explicación"', async () => {
    renderCases(
      hr,
      {
        detail: () => ({
          status: 200,
          body: detailOf({
            historyComplete: false,
            history: [
              step({
                eventId: 'ev-a',
                eventType: 'NoChangeNeeded',
                toStatus: 'Resolved',
                explanation: { state: 'Suppressed', text: null },
              }),
              step({
                eventId: 'ev-b',
                eventType: 'NoChangeNeeded',
                toStatus: 'Resolved',
                explanation: { state: 'Missing', text: null },
              }),
            ],
          }),
        }),
      },
      `${PATH}/case-1`,
    );

    expect(
      await screen.findByText(
        'Se muestran las 2 acciones más recientes; hay anteriores que no aparecen aquí.',
      ),
    ).toBeVisible();
    expect(
      screen.getByText('La explicación se borró al terminar su plazo de conservación.'),
    ).toBeVisible();
    expect(
      screen.getByText(
        /La explicación de este cierre no está disponible: los datos están incompletos/,
      ),
    ).toBeVisible();
    expect(screen.queryByText(/sin explicación/i)).toBeNull();
  });

  it('says that a superseded version was replaced, and that nobody took a case without transitions', async () => {
    renderCases(
      hr,
      {
        detail: () => ({
          status: 200,
          body: detailOf({
            case: summary(),
            timesheet: {
              timesheetId: 'ts-1',
              version: 2,
              status: 'Superseded',
              contentSha256: 'abc',
              supersededById: 'ts-2',
            },
            history: [],
          }),
        }),
      },
      `${PATH}/case-1`,
    );

    expect(await screen.findByText('Versión 2, reemplazada por una versión nueva')).toBeVisible();
    expect(screen.getByText('Nadie de RH ha tomado el caso todavía.')).toBeVisible();
    expect(screen.getByText('Sin asignar')).toBeVisible();
  });

  it('says that a case out of reach or that does not exist was not found (the same 404)', async () => {
    renderCases(
      hr,
      { detail: () => ({ status: 404, body: { status: 404, code: 'NotFound', traceId: TRACE } }) },
      `${PATH}/case-ajeno`,
    );

    expect(await screen.findByText('No encontramos ese caso a tu alcance.')).toBeVisible();
    expect(screen.getByRole('link', { name: 'Volver a los casos de objeción' })).toHaveAttribute(
      'href',
      PATH,
    );
  });
});

const FORBIDDEN_TEXT = 'No tienes acceso a esta sección. Si crees que es un error, habla con RH.';
const problem = (status: number): Reply => ({
  status,
  body: {
    status,
    code: status === 401 ? 'Unauthenticated' : status === 403 ? 'Forbidden' : 'NotFound',
    traceId: TRACE,
  },
});

/** What the web keeps of the cases in its cache: nothing after a refusal of the API. */
const casesKept = (queryClient: ReturnType<typeof renderCases>['queryClient']) =>
  queryClient
    .getQueryCache()
    .findAll()
    .filter((query) => String(query.queryKey[0]).startsWith('/api/v1/timesheet-objection-cases'));

describe('a refusal of the API hides what was read before (recommendation 8185955527)', () => {
  it.each([
    [403, FORBIDDEN_TEXT],
    [401, null],
  ] as const)(
    'a refetch the API refuses (%i) hides the table read before and forgets every case kept, even on coming back',
    async (status, text) => {
      const api: Api = {};
      const { queryClient } = renderCases(hr, api);
      expect(await screen.findByRole('rowheader', { name: 'Beto Ruiz' })).toBeVisible();
      await userEvent.click(screen.getByRole('link', { name: 'Resueltos' }));
      await screen.findByRole('heading', { level: 2, name: 'Resueltos' });

      // The scope of the person changes in the same session: coming back to "Pendientes" refetches, and the API refuses it.
      api.list = () => problem(status);
      await userEvent.click(screen.getByRole('link', { name: 'Pendientes' }));
      if (text !== null) {
        expect(await screen.findByText(text)).toBeVisible();
      } else {
        await vi.waitFor(() => {
          expect(screen.queryByRole('table')).toBeNull();
        });
      }

      expect(screen.queryByRole('rowheader', { name: 'Beto Ruiz' })).toBeNull();
      expect(screen.queryByText('08/12/2026, 10/12/2026')).toBeNull();
      await vi.waitFor(() => {
        expect(casesKept(queryClient)).toEqual([]);
      });
    },
  );

  it('a next page the API refuses (403) hides the pages already read, not as an empty list', async () => {
    const { queryClient } = renderCases(hr, {
      list: (search) =>
        search.has('cursor')
          ? problem(403)
          : { status: 200, body: { items: [summary()], nextCursor: 'next-page' } },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Ver más casos' }));

    expect(await screen.findByText(FORBIDDEN_TEXT)).toBeVisible();
    expect(screen.queryByRole('rowheader', { name: 'Beto Ruiz' })).toBeNull();
    expect(screen.queryByText('No hay casos pendientes a tu alcance.')).toBeNull();
    await vi.waitFor(() => {
      expect(casesKept(queryClient)).toEqual([]);
    });
  });

  it('an error of the server on the next page keeps the pages already allowed, with a notice', async () => {
    renderCases(hr, {
      list: (search) =>
        search.has('cursor')
          ? problem(500)
          : { status: 200, body: { items: [summary()], nextCursor: 'next-page' } },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Ver más casos' }));

    expect(
      await screen.findByText(
        'No pudimos cargar más casos. Lo que ya ves sigue aquí; intenta de nuevo.',
        undefined,
        { timeout: 8000 },
      ),
    ).toBeVisible();
    expect(screen.getByRole('rowheader', { name: 'Beto Ruiz' })).toBeVisible();
  }, 15000);

  it('a refetch that fails on the server keeps the table already allowed and says it may be out of date', async () => {
    const api: Api = {};
    renderCases(hr, api);
    expect(await screen.findByRole('rowheader', { name: 'Beto Ruiz' })).toBeVisible();
    await userEvent.click(screen.getByRole('link', { name: 'Resueltos' }));
    await screen.findByRole('heading', { level: 2, name: 'Resueltos' });

    api.list = () => problem(503);
    await userEvent.click(screen.getByRole('link', { name: 'Pendientes' }));

    expect(
      await screen.findByText(
        'No pudimos actualizar los casos. Lo que ves puede estar desactualizado; intenta de nuevo.',
        undefined,
        { timeout: 8000 },
      ),
    ).toBeVisible();
    expect(screen.getByRole('rowheader', { name: 'Beto Ruiz' })).toBeVisible();
  }, 15000);

  it('a case the API no longer gives (200, then 404) shows neither its worker nor its history on coming back', async () => {
    const api: Api = {};
    const { queryClient } = renderCases(hr, api);
    await userEvent.click(await screen.findByRole('link', { name: 'Beto Ruiz' }));
    expect((await screen.findAllByText('Quién: Hilda Paz')).length).toBeGreaterThan(0);
    await userEvent.click(screen.getByRole('link', { name: 'Volver a los casos de objeción' }));
    await screen.findByRole('rowheader', { name: 'Beto Ruiz' });

    api.detail = () => problem(404);
    await userEvent.click(screen.getByRole('link', { name: 'Beto Ruiz' }));

    expect(await screen.findByText('No encontramos ese caso a tu alcance.')).toBeVisible();
    expect(
      screen.queryByRole('heading', { level: 1, name: 'Caso de objeción de Beto Ruiz' }),
    ).toBeNull();
    expect(screen.queryByText('Quién: Hilda Paz')).toBeNull();
    await vi.waitFor(() => {
      expect(casesKept(queryClient)).toEqual([]);
    });
  });
});
