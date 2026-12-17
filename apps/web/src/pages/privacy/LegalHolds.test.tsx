import type { LegalHoldView, PlaceLegalHoldDraft } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';

const ME = '0190a000-0000-7000-8000-000000000001';
const OTHER_ADMIN = '0190a000-0000-7000-8000-000000000002';
const WORKER = '0190a000-0000-7000-8000-0000000000c1';
const FORMER = '0190a000-0000-7000-8000-0000000000c2';
const SITE = '0190a000-0000-7000-8000-0000000000aa';
const CLOSED_SITE = '0190a000-0000-7000-8000-0000000000bb';
const EMPLOYER = '0190a000-0000-7000-8000-0000000000e1';
const ELSEWHERE = '0190a000-0000-7000-8000-0000000000ff';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (
  permissions: string[],
  roles: string[],
  reauthValidUntil: string | null = '2999-01-01T00:00:00Z',
) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil,
  roles,
  permissions,
  permissionsOverOthers: permissions,
});
const ADMIN = [
  'Organization.View',
  'Organization.Manage',
  'Employer.Manage',
  'Role.Manage',
  'Retention.View',
  'Retention.Manage',
  'LegalHold.Manage',
];
const admin = tenantSession(ADMIN, ['TenantAdmin']);
const adminLongAgo = tenantSession(ADMIN, ['TenantAdmin'], '2020-01-01T00:00:00Z');
// HR holds LegalHold.Manage only with an explicit grant, which the session does not tell apart (33d).
const hr = tenantSession(
  ['Organization.View', 'Organization.Manage', 'Retention.View', 'LegalHold.Manage'],
  ['HrGeneralist'],
);
const auditor = tenantSession(['Retention.View', 'Audit.View'], ['Auditor']);
const payroll = tenantSession(['Organization.View'], ['Payroll']);

const hold = (id: string, overrides: Partial<LegalHoldView> = {}): LegalHoldView => ({
  id,
  scopeType: 'Employee',
  scopeId: WORKER,
  categories: ['TimeRecord', 'Location'],
  periodFrom: '2026-01-01',
  periodTo: '2026-06-30',
  caseReference: 'JL-123/2026',
  reason: 'Demanda por despido ante el tribunal laboral.',
  status: 'Active',
  placedByUserId: ME,
  placedAt: '2026-12-10T16:30:00Z',
  releasedByUserId: null,
  releasedAt: null,
  releaseReason: null,
  etag: `"etag-${id}"`,
  ...overrides,
});

const workSites = [
  { id: SITE, code: 'MTY', name: 'Monterrey Centro', status: 'Active' },
  { id: CLOSED_SITE, code: 'GDL', name: 'Guadalajara', status: 'Inactive' },
];
const employers = [{ id: EMPLOYER, legalName: 'Comercial del Norte', status: 'Active' }];
const employees = [
  { id: WORKER, displayName: 'Ana López', employeeNumber: '0007', status: 'Active' },
  { id: FORMER, displayName: 'Beto Ruiz', employeeNumber: null, status: 'Terminated' },
];
const users = [
  {
    id: ME,
    displayName: 'Carla Admin',
    status: 'Active',
    hasMfa: true,
    employeeId: null,
    roles: [],
  },
  {
    id: OTHER_ADMIN,
    displayName: 'Diego Admin',
    status: 'Active',
    hasMfa: true,
    employeeId: null,
    roles: [],
  },
];

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
  body: unknown;
  headers: Headers;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/** The subjects of the tenant the fake API knows: any other one is 404 in a filter, as the API answers (07 §1.3). */
const KNOWN = new Set([WORKER, FORMER, SITE, CLOSED_SITE, EMPLOYER]);

/**
 * The app at a path against a fake API of legal holds: GET lists them (filtered by `status`, `scopeType` and `scopeId`, `pageSize` a page, the cursor
 * the index of the next one), POST places one and the release releases one, unless `answer` says otherwise (`'network'` for no answer at all). The
 * lists of Organization and of the users give the names.
 */
function renderHolds(
  path: string,
  session: ReturnType<typeof tenantSession>,
  holds: LegalHoldView[],
  options: {
    pageSize?: number;
    /** GET /legal-holds answers 403 with a trace (a 5xx would be retried first). */
    listFails?: boolean;
    answer?: (method: string, path: string, body: unknown) => Reply | 'network' | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  const stored = [...holds];
  vi.stubGlobal('fetch', (url: string, init: RequestInit = {}) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({
      method,
      path: parsed.pathname,
      search: parsed.searchParams,
      body,
      headers: new Headers(init.headers),
    });
    const reply = (reply: Reply) => {
      const json = reply.body === undefined ? null : JSON.stringify(reply.body);
      const headers = new Headers({
        ...(json === null
          ? {}
          : {
              'content-type': reply.status < 400 ? 'application/json' : 'application/problem+json',
            }),
        ...reply.headers,
      });
      return Promise.resolve(new Response(json, { status: reply.status, headers }));
    };
    const list = (items: unknown[]) => reply({ status: 200, body: { items, nextCursor: null } });

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (method !== 'GET') {
      const own = options.answer?.(method, parsed.pathname, body);
      if (own === 'network') {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (own !== undefined) {
        return reply(own);
      }
    }

    if (parsed.pathname === '/api/v1/work-sites') {
      const status = parsed.searchParams.get('status');
      return list(workSites.filter((site) => status === null || site.status === status));
    }

    if (parsed.pathname === '/api/v1/employers') {
      return list(employers);
    }

    if (parsed.pathname === '/api/v1/employees') {
      const search = (parsed.searchParams.get('search') ?? '').toLowerCase();
      const status = parsed.searchParams.get('status');
      return list(
        employees.filter(
          (employee) =>
            (status === null || employee.status === status) &&
            employee.displayName.toLowerCase().includes(search),
        ),
      );
    }

    if (parsed.pathname === '/api/v1/users') {
      return list(users);
    }

    if (parsed.pathname === '/api/v1/legal-holds' && method === 'GET' && options.listFails) {
      return reply({
        status: 403,
        body: { status: 403, code: 'Forbidden', traceId: '7f3k2qxa000000000000000000000000' },
      });
    }

    if (parsed.pathname === '/api/v1/legal-holds' && method === 'GET') {
      const status = parsed.searchParams.get('status');
      const scopeType = parsed.searchParams.get('scopeType');
      const scopeId = parsed.searchParams.get('scopeId');
      if (scopeId !== null && !KNOWN.has(scopeId)) {
        return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
      }

      const matching = stored.filter(
        (item) =>
          (status === null || item.status === status) &&
          (scopeType === null || item.scopeType === scopeType) &&
          (scopeId === null || item.scopeId === scopeId),
      );
      const start = Number(parsed.searchParams.get('cursor') ?? '0');
      const size = options.pageSize ?? matching.length;
      const end = start + size;
      return reply({
        status: 200,
        body: {
          items: matching.slice(start, end),
          nextCursor: end < matching.length ? String(end) : null,
        },
      });
    }

    if (parsed.pathname === '/api/v1/legal-holds' && method === 'POST') {
      const draft = body as PlaceLegalHoldDraft;
      const placed = hold(`placed-${String(sent.length)}`, {
        scopeType: draft.scopeType ?? '',
        scopeId: draft.scopeId ?? 'tenant',
        categories: draft.categories ?? [],
        periodFrom: draft.periodFrom,
        periodTo: draft.periodTo,
        caseReference: draft.caseReference ?? '',
        reason: draft.reason ?? '',
        placedAt: '2026-12-14T18:00:00Z',
      });
      stored.unshift(placed);
      return reply({ status: 201, body: placed });
    }

    const id = /^\/api\/v1\/legal-holds\/([^/]+)\/release$/.exec(parsed.pathname)?.[1];
    const found = stored.findIndex((item) => item.id === id);
    if (id !== undefined && method === 'POST' && found >= 0) {
      const released = {
        ...stored[found],
        status: 'Released',
        releasedByUserId: ME,
        releasedAt: '2026-12-14T19:15:00Z',
        releaseReason: (body as { reason: string }).reason,
        etag: '"etag-released"',
      } as LegalHoldView;
      stored[found] = released;
      return reply({ status: 200, body: released });
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router, stored };
}

const writes = (sent: Sent[]) => sent.filter((request) => request.method === 'POST');
const lists = (sent: Sent[]) =>
  sent.filter((request) => request.path === '/api/v1/legal-holds' && request.method === 'GET');

const LIST = '/configuracion/privacidad/retencion-por-litigio';
const FORM = `${LIST}/nuevo`;

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the way to the legal holds (09 §3.5, UX-090)', () => {
  it('offers "Privacidad" on the page of the settings to the administrator and opens its tab of the legal holds', async () => {
    const user = userEvent.setup();
    const { router } = renderHolds('/configuracion', admin, []);

    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    const entry = within(screens).getByRole('link', { name: /Privacidad/ });
    expect(entry).toHaveAttribute('href', '/configuracion/privacidad');
    await user.click(entry);

    expect(await screen.findByRole('heading', { name: 'Privacidad', level: 1 })).toBeVisible();
    expect(router.state.location.pathname).toBe(LIST);
    const tabs = screen.getByRole('navigation', { name: 'Secciones de privacidad' });
    expect(within(tabs).getByRole('link', { name: 'Retención por litigio' })).toHaveAttribute(
      'aria-current',
      'page',
    );
  });

  it('never offers it to the auditor, who has no settings, but lets the auditor read the list without its actions', async () => {
    renderHolds(LIST, auditor, [hold('a')]);

    expect(await screen.findByRole('row', { name: /JL-123\/2026/ })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Nuevo congelamiento' })).not.toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).queryByRole('link', { name: 'Configuración' })).not.toBeInTheDocument();
    // Without Organization.Manage nor Role.Manage, neither the worker nor who placed it has a name: never more than the API gives.
    const row = screen.getByRole('row', { name: /JL-123\/2026/ });
    expect(within(row).getAllByRole('cell')[0]).toHaveTextContent('Nombre no disponible');
    expect(within(row).getAllByRole('cell')[4]).toHaveTextContent('Tú');
    await userEvent.setup().click(row);
    expect(screen.queryByRole('button', { name: 'Levantar' })).not.toBeInTheDocument();
  });

  it('shows neither the list nor the form to whoever does not read the holds', async () => {
    renderHolds(LIST, payroll, []);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });

  it('never opens the form to whoever cannot place a hold', async () => {
    renderHolds(FORM, auditor, []);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });

  it('leads from the assistant of the administrator to the legal holds, apart from the steps to operate', async () => {
    renderHolds('/configuracion/asistente', admin, []);

    const section = await screen.findByRole('region', { name: 'Retención por litigio' });
    expect(
      within(section).getByRole('link', { name: 'Ir a retención por litigio' }),
    ).toHaveAttribute('href', LIST);
    expect(
      within(screen.getByRole('list', { name: 'Pasos para operar' })).queryByText(
        'Retención por litigio',
      ),
    ).not.toBeInTheDocument();
  });
});

describe('UX-099, the list of the legal holds', () => {
  it('lists the holds, active and released, with their scope, case and reason, period, state and who placed them when', async () => {
    renderHolds(LIST, admin, [
      hold('a'),
      hold('b', {
        scopeType: 'WorkSite',
        scopeId: CLOSED_SITE,
        caseReference: 'INSP-77',
        periodFrom: null,
        periodTo: null,
        status: 'Released',
        placedByUserId: OTHER_ADMIN,
        placedAt: '2026-11-02T01:05:00Z',
      }),
      hold('c', {
        scopeType: 'Tenant',
        scopeId: 't',
        caseReference: 'AUD-2026',
        periodFrom: '2025-01-01',
        periodTo: null,
      }),
    ]);

    const worker = await screen.findByRole('row', { name: /JL-123\/2026/ });
    await waitFor(() => {
      expect(within(worker).getAllByRole('cell')[0]).toHaveTextContent('TrabajadorAna López');
    });
    expect(
      within(worker)
        .getAllByRole('cell')
        .slice(1)
        .map((cell) => cell.textContent),
    ).toEqual([
      'JL-123/2026Demanda por despido ante el tribunal laboral.',
      'Del 01/01/2026 al 30/06/2026',
      'Activo',
      '10/12/2026 a las 10:30Tú',
    ]);
    const site = screen.getByRole('row', { name: /INSP-77/ });
    await waitFor(() => {
      expect(within(site).getAllByRole('cell')[0]).toHaveTextContent(
        'Centro de trabajoGuadalajara',
      );
    });
    expect(within(site).getAllByRole('cell')[2]).toHaveTextContent('Todos los días');
    expect(within(site).getAllByRole('cell')[3]).toHaveTextContent('Levantado');
    // The time of Mexico City: 01:05 UTC of the 2nd is 19:05 of the 1st.
    await waitFor(() => {
      expect(within(site).getAllByRole('cell')[4]).toHaveTextContent(
        '01/11/2026 a las 19:05Diego Admin',
      );
    });
    const tenant = screen.getByRole('row', { name: /AUD-2026/ });
    expect(within(tenant).getAllByRole('cell')[0]).toHaveTextContent(
      'OrganizaciónToda la organización',
    );
    expect(within(tenant).getAllByRole('cell')[2]).toHaveTextContent('Desde el 01/01/2025');
    expect(screen.getByText('Las fechas y horas son de la Ciudad de México.')).toBeVisible();
  });

  it('filters by state and by kind of scope in the address and asks the API for exactly that', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderHolds(LIST, admin, [
      hold('a'),
      hold('b', { scopeType: 'WorkSite', scopeId: SITE, caseReference: 'INSP-77' }),
      hold('c', { status: 'Released', caseReference: 'JL-9/2025' }),
    ]);

    await screen.findByRole('row', { name: /JL-9\/2025/ });
    expect(lists(sent).at(-1)?.search.has('status')).toBe(false);
    await user.selectOptions(screen.getByLabelText('Estado'), 'Activo');

    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /JL-9\/2025/ })).not.toBeInTheDocument();
    });
    expect(lists(sent).at(-1)?.search.get('status')).toBe('Active');
    expect(router.state.location.search).toBe('?estado=activos');
    await user.selectOptions(screen.getByLabelText('Alcance'), 'Centro de trabajo');

    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /JL-123\/2026/ })).not.toBeInTheDocument();
    });
    expect(screen.getByRole('row', { name: /INSP-77/ })).toBeInTheDocument();
    expect(lists(sent).at(-1)?.search.get('scopeType')).toBe('WorkSite');
    expect(router.state.location.search).toBe('?estado=activos&alcance=centro');
  });

  it('says when no hold matches the filters, apart from a tenant without holds', async () => {
    const user = userEvent.setup();
    renderHolds(LIST, admin, [hold('a')]);

    await screen.findByRole('row', { name: /JL-123\/2026/ });
    await user.selectOptions(screen.getByLabelText('Estado'), 'Levantado');

    expect(
      await screen.findByRole('heading', { name: 'Ningún congelamiento coincide con los filtros' }),
    ).toBeVisible();
  });

  it('says that there are no holds yet, with the action to place one', async () => {
    renderHolds(LIST, admin, []);

    expect(
      await screen.findByRole('heading', { name: 'Todavía no hay congelamientos' }),
    ).toBeVisible();
    expect(screen.getByRole('link', { name: 'Nuevo congelamiento' })).toHaveAttribute('href', FORM);
  });

  it('reads the next page with its cursor when the person asks for it', async () => {
    const user = userEvent.setup();
    const { sent } = renderHolds(
      LIST,
      admin,
      [hold('a'), hold('b', { caseReference: 'JL-2' }), hold('c', { caseReference: 'JL-3' })],
      { pageSize: 2 },
    );

    await screen.findByRole('row', { name: /JL-2/ });
    expect(screen.queryByRole('row', { name: /JL-3/ })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cargar más' }));

    expect(await screen.findByRole('row', { name: /JL-3/ })).toBeInTheDocument();
    expect(lists(sent).at(-1)?.search.get('cursor')).toBe('2');
    expect(lists(sent).at(-1)?.search.get('limit')).toBe('200');
    expect(screen.queryByRole('button', { name: 'Cargar más' })).not.toBeInTheDocument();
  });

  it('shows the detail of a hold with everything the list answers, and the holds of its subject only', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderHolds(LIST, admin, [
      hold('a', { categories: ['TimeRecord', 'Location', 'Selfie'] }),
      hold('b', {
        scopeId: FORMER,
        caseReference: 'JL-9/2025',
        status: 'Released',
        releasedByUserId: OTHER_ADMIN,
        releasedAt: '2026-12-01T17:00:00Z',
        releaseReason: 'Sentencia firme.',
      }),
    ]);

    await user.click(await screen.findByRole('row', { name: /JL-9\/2025/ }));

    const detail = screen.getByRole('region', { name: 'Congelamiento del expediente JL-9/2025' });
    expect(
      within(detail).getByRole('heading', { name: 'Congelamiento del expediente JL-9/2025' }),
    ).toHaveFocus();
    await waitFor(() => {
      expect(detail).toHaveTextContent('Levantado porDiego Admin');
    });
    expect(detail).toHaveTextContent('Motivo del levantamientoSentencia firme.');
    expect(detail).toHaveTextContent('Levantado01/12/2026 a las 11:00');
    expect(detail).toHaveTextContent('MotivoDemanda por despido ante el tribunal laboral.');
    expect(within(detail).queryByRole('button', { name: 'Levantar' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('row', { name: /JL-123\/2026/ }));
    const other = screen.getByRole('region', { name: 'Congelamiento del expediente JL-123/2026' });
    expect(
      within(other)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual(['Registros de jornada', 'Ubicación de los registros', 'Fotos de verificación']);
    await user.click(
      within(other).getByRole('button', { name: 'Ver solo los congelamientos de este alcance' }),
    );

    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /JL-9\/2025/ })).not.toBeInTheDocument();
    });
    expect(lists(sent).at(-1)?.search.get('scopeType')).toBe('Employee');
    expect(lists(sent).at(-1)?.search.get('scopeId')).toBe(WORKER);
    expect(router.state.location.search).toBe(`?alcance=trabajador&sujeto=${WORKER}`);
    expect(screen.getByText('Solo los congelamientos de este alcance:')).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Ver los de todos' }));

    expect(await screen.findByRole('row', { name: /JL-9\/2025/ })).toBeInTheDocument();
    expect(router.state.location.search).toBe('');
  });

  it('says that a subject of the address is not in reach (404) and leads back to every hold', async () => {
    const user = userEvent.setup();
    renderHolds(`${LIST}?alcance=trabajador&sujeto=${ELSEWHERE}`, hr, [hold('a')]);

    expect(
      await screen.findByRole('heading', { name: 'No encontramos ese alcance' }),
    ).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Ver los de todos' }));

    expect(await screen.findByRole('row', { name: /JL-123\/2026/ })).toBeInTheDocument();
  });

  it('shows the error state with its support code when the list fails', async () => {
    renderHolds(LIST, admin, [], { listFails: true });

    expect(await screen.findByText('Código: 7F3K-2QXA')).toBeVisible();
    expect(screen.getByRole('button', { name: 'Reintentar' })).toBeVisible();
  });
});

describe('UX-099, "Nuevo congelamiento"', () => {
  it('places the hold of a worker found by name, terminated or not, with its categories, period, case and reason', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderHolds(LIST, admin, []);

    await user.click(await screen.findByRole('link', { name: 'Nuevo congelamiento' }));
    expect(router.state.location.pathname).toBe(FORM);
    await user.type(await screen.findByLabelText(/^Buscar trabajador/), 'r');
    const results = await screen.findByRole('group', { name: 'Trabajadores encontrados' });
    await waitFor(() => {
      expect(
        within(results)
          .getAllByRole('radio')
          .map((radio) => radio.closest('label')?.textContent),
      ).toEqual(['Beto Ruiz, con baja']);
    });
    // Every worker, terminated included: the search asks for no status.
    const search = sent.filter((request) => request.path === '/api/v1/employees').at(-1);
    expect(search?.search.has('status')).toBe(false);
    await user.clear(screen.getByLabelText(/^Buscar trabajador/));
    await user.type(screen.getByLabelText(/^Buscar trabajador/), 'ana');
    await user.click(await within(results).findByRole('radio', { name: 'Ana López (núm. 0007)' }));
    // No category is chosen beforehand (D56).
    expect(screen.getAllByRole('checkbox').every((box) => !(box as HTMLInputElement).checked)).toBe(
      true,
    );
    await user.click(screen.getByRole('checkbox', { name: /^Registros de jornada/ }));
    await user.click(screen.getByRole('checkbox', { name: /^Ubicación de los registros/ }));
    await user.type(screen.getByLabelText(/^Primer día de los datos/), '2026-01-01');
    await user.type(screen.getByLabelText(/^Último día de los datos/), '2026-06-30');
    await user.type(screen.getByLabelText(/^Expediente/), ' JL-123/2026 ');
    await user.type(screen.getByLabelText(/^Motivo/), 'Demanda por despido.');
    await user.click(screen.getByRole('button', { name: 'Colocar congelamiento' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Colocaste el congelamiento del expediente JL-123/2026. La depuración ya omite lo que cubre.',
    );
    expect(router.state.location.pathname).toBe(LIST);
    const [place] = writes(sent);
    expect(place?.path).toBe('/api/v1/legal-holds');
    expect(place?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(place?.body).toEqual({
      scopeType: 'Employee',
      scopeId: WORKER,
      categories: ['TimeRecord', 'Location'],
      periodFrom: '2026-01-01',
      periodTo: '2026-06-30',
      caseReference: 'JL-123/2026',
      reason: 'Demanda por despido.',
    });
    expect(await screen.findByRole('row', { name: /JL-123\/2026/ })).toBeInTheDocument();
  });

  it('places a hold of a closed work site and one of the whole organization, which names no subject', async () => {
    const user = userEvent.setup();
    const { sent } = renderHolds(FORM, admin, []);

    await user.selectOptions(await screen.findByLabelText(/^Alcance/), 'Un centro de trabajo');
    const site = await screen.findByLabelText(/^Centro de trabajo/);
    await waitFor(() => {
      expect(
        within(site)
          .getAllByRole('option')
          .map((option) => option.textContent),
      ).toEqual(['Elige un centro', 'Monterrey Centro', 'Guadalajara (inactivo)']);
    });
    await user.selectOptions(site, 'Guadalajara (inactivo)');
    await user.selectOptions(screen.getByLabelText(/^Alcance/), 'Toda la organización');
    expect(screen.queryByLabelText(/^Centro de trabajo/)).not.toBeInTheDocument();
    await user.click(screen.getByRole('checkbox', { name: /^Bitácora de auditoría/ }));
    await user.type(screen.getByLabelText(/^Expediente/), 'AUD-2026');
    await user.type(screen.getByLabelText(/^Motivo/), 'Auditoría de la STPS.');
    await user.click(screen.getByRole('button', { name: 'Colocar congelamiento' }));

    await screen.findByRole('status');
    expect(writes(sent)[0]?.body).toEqual({
      scopeType: 'Tenant',
      scopeId: null,
      categories: ['Audit'],
      periodFrom: null,
      periodTo: null,
      caseReference: 'AUD-2026',
      reason: 'Auditoría de la STPS.',
    });
  });

  it('asks for the subject, a category, the case and the reason, and a period in order, before sending anything', async () => {
    const user = userEvent.setup();
    const { sent } = renderHolds(FORM, admin, []);

    await user.type(await screen.findByLabelText(/^Primer día de los datos/), '2026-06-30');
    await user.type(screen.getByLabelText(/^Último día de los datos/), '2026-01-01');
    await user.type(screen.getByLabelText(/^Expediente/), '   ');
    await user.click(screen.getByRole('button', { name: 'Colocar congelamiento' }));

    const summary = await screen.findByRole('alert');
    expect(summary).toHaveTextContent('Revisa 5 campos:');
    expect(
      within(summary)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual([
      'Elige a quién o a qué cubre el congelamiento.',
      'Elige al menos una categoría: un congelamiento sin categorías no congela nada.',
      'Escribe una fecha válida, no anterior al primer día, o déjala vacía.',
      'Escribe el expediente, de hasta 120 caracteres.',
      'Escribe el motivo, de hasta 400 caracteres.',
    ]);
    expect(writes(sent)).toEqual([]);
  });

  /** Fills a valid hold of the whole organization. */
  async function fillTenantHold(user: ReturnType<typeof userEvent.setup>) {
    await user.selectOptions(await screen.findByLabelText(/^Alcance/), 'Toda la organización');
    await user.click(screen.getByRole('checkbox', { name: /^Registros de jornada/ }));
    await user.type(screen.getByLabelText(/^Expediente/), 'JL-1');
    await user.type(screen.getByLabelText(/^Motivo/), 'Juicio.');
  }

  it.each([
    [
      'busy',
      { status: 409, body: { status: 409, code: 'RetentionBusy' } },
      'Otra operación de retención de tu organización está en curso, así que no se colocó.',
    ],
    [
      'still running',
      { status: 409, body: { status: 409, code: 'Conflict' }, headers: { 'Retry-After': '1' } },
      'Tu solicitud anterior para colocarlo sigue en curso.',
    ],
    [
      'without If-Match or key',
      { status: 428, body: { status: 428, code: 'IdempotencyKeyRequired' } },
      'No pudimos enviar la clave de la operación.',
    ],
    [
      'out of reach',
      { status: 404, body: { status: 404, code: 'NotFound' } },
      'No encontramos ese trabajador, centro de trabajo, razón social u organización en tu alcance',
    ],
    [
      'forbidden',
      { status: 403, body: { status: 403, code: 'Forbidden' } },
      'Colocar un congelamiento es del administrador de la organización, o de RH con una concesión explícita.',
    ],
  ])('says in its words why a placement did not go through: %s', async (_, answer, text) => {
    const user = userEvent.setup();
    const { router } = renderHolds(FORM, hr, [], { answer: () => answer });

    await fillTenantHold(user);
    await user.click(screen.getByRole('button', { name: 'Colocar congelamiento' }));

    await waitFor(() => {
      expect(
        screen.getByText(new RegExp(text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'))),
      ).toBeVisible();
    });
    expect(router.state.location.pathname).toBe(FORM);
  });

  it('says on the subject that a worker out of reach was not found (404), the same as one that does not exist', async () => {
    const user = userEvent.setup();
    renderHolds(FORM, hr, [], {
      answer: () => ({ status: 404, body: { status: 404, code: 'NotFound' } }),
    });

    await user.type(await screen.findByLabelText(/^Buscar trabajador/), 'ana');
    await user.click(await screen.findByRole('radio', { name: 'Ana López (núm. 0007)' }));
    await user.click(screen.getByRole('checkbox', { name: /^Señales de riesgo/ }));
    await user.type(screen.getByLabelText(/^Expediente/), 'JL-1');
    await user.type(screen.getByLabelText(/^Motivo/), 'Juicio.');
    await user.click(screen.getByRole('button', { name: 'Colocar congelamiento' }));

    await waitFor(() => {
      expect(
        screen.getByRole('group', { name: 'Trabajadores encontrados' }),
      ).toHaveAccessibleDescription(expect.stringContaining('No encontramos ese trabajador'));
    });
  });

  it('puts what the API refused on its fields (400)', async () => {
    const user = userEvent.setup();
    renderHolds(FORM, admin, [], {
      answer: () => ({
        status: 400,
        body: {
          status: 400,
          code: 'ValidationFailed',
          errors: { caseReference: ['El expediente tiene más de 120 caracteres.'] },
        },
      }),
    });

    await fillTenantHold(user);
    await user.click(screen.getByRole('button', { name: 'Colocar congelamiento' }));

    await waitFor(() => {
      expect(screen.getByLabelText(/^Expediente/)).toHaveAccessibleDescription(
        expect.stringContaining('El expediente tiene más de 120 caracteres.'),
      );
    });
  });

  it('sends a placement whose answer was lost again with the same key, and leads to the holds of its subject when it was already done', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent } = renderHolds(FORM, admin, [], {
      answer: () => {
        calls += 1;
        return calls === 1 ? 'network' : { status: 409, body: { status: 409, code: 'Conflict' } };
      },
    });

    await fillTenantHold(user);
    await user.click(screen.getByRole('button', { name: 'Colocar congelamiento' }));

    expect(await screen.findByText(/No sabemos si se colocó/)).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Colocar congelamiento' }));

    expect(await screen.findByText(/Este congelamiento ya se había colocado/)).toBeVisible();
    expect(
      screen.getByRole('link', { name: 'Ver los congelamientos de este alcance' }),
    ).toHaveAttribute('href', `${LIST}?alcance=organizacion`);
    const [first, second] = writes(sent);
    expect(first?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(second?.headers.get('Idempotency-Key')).toBe(first?.headers.get('Idempotency-Key'));
  });

  it('asks to confirm the identity before the form when the authentication is not recent, and comes back to it', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderHolds(FORM, adminLongAgo, []);

    expect(await screen.findByRole('heading', { name: 'Confirma tu identidad' })).toBeVisible();
    expect(screen.queryByLabelText(/^Expediente/)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Confirmar mi identidad' }));

    expect(assign).toHaveBeenCalledWith(
      `/api/v1/bff/login?returnUrl=${encodeURIComponent(FORM)}&reauthenticate=true`,
    );
  });

  it('asks to confirm the identity again when the server says it expired, and placed nothing', async () => {
    const user = userEvent.setup();
    renderHolds(FORM, admin, [], {
      answer: () => ({ status: 401, body: { status: 401, code: 'ReauthenticationRequired' } }),
    });

    await fillTenantHold(user);
    await user.click(screen.getByRole('button', { name: 'Colocar congelamiento' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu confirmación de identidad venció antes de guardar, así que no se cambió nada.',
    );
  });
});

describe('UX-099, "Levantar"', () => {
  /** Opens the release of the hold of a case from its row. */
  async function openRelease(user: ReturnType<typeof userEvent.setup>, caseReference: RegExp) {
    await user.click(await screen.findByRole('row', { name: caseReference }));
    await user.click(screen.getByRole('button', { name: 'Levantar' }));
    return screen.getByRole('region', { name: /^Levantar el congelamiento del expediente/ });
  }

  it('releases an active hold with its reason, its version and its key, and keeps it in the list as released', async () => {
    const user = userEvent.setup();
    const { sent } = renderHolds(LIST, admin, [hold('a')]);

    const panel = await openRelease(user, /JL-123\/2026/);
    expect(
      within(panel).getByRole('heading', {
        name: 'Levantar el congelamiento del expediente JL-123/2026',
      }),
    ).toHaveFocus();
    await user.type(
      within(panel).getByLabelText(/^Motivo del levantamiento/),
      ' Sentencia firme. ',
    );
    await user.click(within(panel).getByRole('button', { name: 'Levantar congelamiento' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Levantaste el congelamiento del expediente JL-123/2026.',
    );
    const [release] = writes(sent);
    expect(release?.path).toBe('/api/v1/legal-holds/a/release');
    expect(release?.headers.get('If-Match')).toBe('"etag-a"');
    expect(release?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(release?.body).toEqual({ reason: 'Sentencia firme.' });
    const row = screen.getByRole('row', { name: /JL-123\/2026/ });
    await waitFor(() => {
      expect(within(row).getAllByRole('cell')[3]).toHaveTextContent('Levantado');
    });
    expect(screen.queryByRole('button', { name: 'Levantar' })).not.toBeInTheDocument();
  });

  it('asks for the reason before sending anything', async () => {
    const user = userEvent.setup();
    const { sent } = renderHolds(LIST, admin, [hold('a')]);

    const panel = await openRelease(user, /JL-123\/2026/);
    await user.type(within(panel).getByLabelText(/^Motivo del levantamiento/), '   ');
    await user.click(within(panel).getByRole('button', { name: 'Levantar congelamiento' }));

    expect(within(panel).getByLabelText(/^Motivo del levantamiento/)).toHaveAccessibleDescription(
      expect.stringContaining('Escribe el motivo, de hasta 400 caracteres.'),
    );
    expect(writes(sent)).toEqual([]);
  });

  it.each([
    [
      'changed (412)',
      { status: 412, body: { status: 412, code: 'ConcurrencyConflict' } },
      'El congelamiento cambió desde que lo leíste, así que no se levantó.',
      true,
    ],
    [
      'already released (409 InvalidStateTransition)',
      { status: 409, body: { status: 409, code: 'InvalidStateTransition' } },
      'No se levantó: el congelamiento ya no está activo',
      true,
    ],
    [
      'gone (404)',
      { status: 404, body: { status: 404, code: 'NotFound' } },
      'Ese congelamiento ya no existe o no está en tu alcance.',
      true,
    ],
    [
      'without If-Match (428)',
      { status: 428, body: { status: 428, code: 'PreconditionRequired' } },
      'No pudimos enviar la versión del congelamiento que leíste.',
      true,
    ],
    [
      'busy (409 RetentionBusy)',
      { status: 409, body: { status: 409, code: 'RetentionBusy' } },
      'Otra operación de retención de tu organización está en curso, así que no se levantó.',
      false,
    ],
    [
      'forbidden (403)',
      { status: 403, body: { status: 403, code: 'Forbidden' } },
      'Levantar un congelamiento es del administrador de la organización.',
      false,
    ],
  ])(
    'says in its words why a release did not go through: %s',
    async (_, answer, text, readsAgain) => {
      const user = userEvent.setup();
      const { sent } = renderHolds(LIST, admin, [hold('a')], { answer: () => answer });

      const panel = await openRelease(user, /JL-123\/2026/);
      await user.type(within(panel).getByLabelText(/^Motivo del levantamiento/), 'Fin del juicio.');
      const before = lists(sent).length;
      await user.click(within(panel).getByRole('button', { name: 'Levantar congelamiento' }));

      expect(
        await within(panel).findByText(new RegExp(text.replace(/[.()]/g, '\\$&'))),
      ).toBeVisible();
      await waitFor(() => {
        expect(lists(sent).length > before).toBe(readsAgain);
      });
    },
  );

  it('offers to send again a release that is still running or whose answer was lost, with the same key', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent } = renderHolds(LIST, admin, [hold('a')], {
      answer: () => {
        calls += 1;
        return calls === 1
          ? 'network'
          : {
              status: 409,
              body: { status: 409, code: 'Conflict' },
              headers: { 'Retry-After': '1' },
            };
      },
    });

    const panel = await openRelease(user, /JL-123\/2026/);
    await user.type(within(panel).getByLabelText(/^Motivo del levantamiento/), 'Fin del juicio.');
    await user.click(within(panel).getByRole('button', { name: 'Levantar congelamiento' }));

    expect(await within(panel).findByText(/No sabemos si se levantó/)).toBeVisible();
    await user.click(within(panel).getByRole('button', { name: 'Levantar congelamiento' }));

    expect(await within(panel).findByText(/sigue en curso/)).toBeVisible();
    const [first, second] = writes(sent);
    expect(second?.headers.get('Idempotency-Key')).toBe(first?.headers.get('Idempotency-Key'));
    expect(second?.headers.get('If-Match')).toBe('"etag-a"');
  });

  it('asks to confirm the identity before releasing when the authentication is not recent', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    const { sent } = renderHolds(LIST, adminLongAgo, [hold('a')]);

    const panel = await openRelease(user, /JL-123\/2026/);
    expect(within(panel).getByRole('heading', { name: 'Confirma tu identidad' })).toBeVisible();
    expect(within(panel).queryByLabelText(/^Motivo del levantamiento/)).not.toBeInTheDocument();
    await user.click(within(panel).getByRole('button', { name: 'Confirmar mi identidad' }));

    expect(assign).toHaveBeenCalledWith(
      `/api/v1/bff/login?returnUrl=${encodeURIComponent(LIST)}&reauthenticate=true`,
    );
    expect(writes(sent)).toEqual([]);
  });

  it('asks to confirm the identity again when the server says it expired', async () => {
    const user = userEvent.setup();
    renderHolds(LIST, admin, [hold('a')], {
      answer: () => ({ status: 401, body: { status: 401, code: 'ReauthenticationRequired' } }),
    });

    const panel = await openRelease(user, /JL-123\/2026/);
    await user.type(within(panel).getByLabelText(/^Motivo del levantamiento/), 'Fin del juicio.');
    await user.click(within(panel).getByRole('button', { name: 'Levantar congelamiento' }));

    expect(await within(panel).findByRole('alert')).toHaveTextContent(
      'Tu confirmación de identidad venció antes de guardar, así que no se cambió nada.',
    );
  });

  it('is not offered to HR, who places holds only with an explicit grant and never releases them', async () => {
    const user = userEvent.setup();
    renderHolds(LIST, hr, [hold('a')]);

    await user.click(await screen.findByRole('row', { name: /JL-123\/2026/ }));

    expect(screen.queryByRole('button', { name: 'Levantar' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Nuevo congelamiento' })).toBeVisible();
  });
});
