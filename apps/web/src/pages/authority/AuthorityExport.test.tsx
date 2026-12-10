import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent, { type UserEvent } from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';

/** A session of the tenant with the permissions given, over others (the export is of a scope of the tenant, 07 §2.3). */
const tenantSession = (
  roles: string[],
  permissions: string[],
  reauthValidUntil: string | null = '2999-01-01T00:00:00Z',
) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil,
  roles,
  permissions,
  permissionsOverOthers: permissions,
});
const HR_PERMISSIONS = ['Organization.View', 'Organization.Manage', 'Export.Authority'];
const hr = tenantSession(['HR'], HR_PERMISSIONS);
const hrLongAgo = tenantSession(['HR'], HR_PERMISSIONS, '2020-01-01T00:00:00Z');
// The administrator exports without reading the workers (Organization.Manage is of HR): the export takes all of them.
const admin = tenantSession(['TenantAdmin'], ['Organization.View', 'Export.Authority']);
const payroll = tenantSession(['Payroll'], ['Organization.View', 'Report.View']);

const EMPLOYER = '0190a000-0000-7000-8000-0000000000e1';
const CLOSED_EMPLOYER = '0190a000-0000-7000-8000-0000000000e2';
const SITE = '0190a000-0000-7000-8000-0000000000aa';
const OTHER_SITE = '0190a000-0000-7000-8000-0000000000ab';
const SITE_OF_ANOTHER = '0190a000-0000-7000-8000-0000000000bb';
const WORKER = '0190a000-0000-7000-8000-0000000000c1';
const LEFT = '0190a000-0000-7000-8000-0000000000c2';
const EXPORT = '0190a000-0000-7000-8000-0000000000f1';
const EMPLOYER_NAME = 'Comercializadora del Norte, S.A. de C.V.';

const employers = [
  { id: EMPLOYER, legalName: EMPLOYER_NAME, status: 'Active' },
  { id: CLOSED_EMPLOYER, legalName: 'Servicios Antiguos, S.C.', status: 'Inactive' },
];
const workSites = [
  { id: SITE, code: 'MTY', name: 'Monterrey Centro', status: 'Active', employerIds: [EMPLOYER] },
  { id: OTHER_SITE, code: 'APO', name: 'Apodaca', status: 'Active', employerIds: [EMPLOYER] },
  {
    id: SITE_OF_ANOTHER,
    code: 'GDL',
    name: 'Guadalajara',
    status: 'Active',
    employerIds: [CLOSED_EMPLOYER],
  },
];
const employees = [
  { id: WORKER, displayName: 'Ana López', employeeNumber: '1001', status: 'Active' },
  { id: LEFT, displayName: 'Ana Martínez', employeeNumber: '1002', status: 'Terminated' },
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

/**
 * The app at `/autoridad` against a fake API: the employers, the work sites of an employer, the workers by the start of their name, and
 * POST /exports/authority, which answers `answer` for each attempt (`'offline'` when the network fails) or 202 by default.
 */
function renderExport(
  session: ReturnType<typeof tenantSession>,
  answer?: (attempt: number) => Reply | 'offline' | undefined,
  path = '/autoridad',
) {
  const sent: Sent[] = [];
  let attempts = 0;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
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
      const headers = new Headers(
        json === null
          ? reply.headers
          : {
              'content-type': reply.status < 400 ? 'application/json' : 'application/problem+json',
              ...reply.headers,
            },
      );
      return Promise.resolve(new Response(json, { status: reply.status, headers }));
    };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/employers' && method === 'GET') {
      return reply({ status: 200, body: { items: employers, nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/work-sites' && method === 'GET') {
      const employerId = parsed.searchParams.get('employerId');
      return reply({
        status: 200,
        body: {
          items: workSites.filter(
            (site) => employerId === null || site.employerIds.includes(employerId),
          ),
          nextCursor: null,
        },
      });
    }

    if (parsed.pathname === '/api/v1/employees' && method === 'GET') {
      const search = (parsed.searchParams.get('search') ?? '').toLowerCase();
      return reply({
        status: 200,
        body: {
          items: employees.filter(
            (worker) =>
              worker.displayName.toLowerCase().startsWith(search) ||
              worker.employeeNumber === search,
          ),
          nextCursor: null,
        },
      });
    }

    if (parsed.pathname === '/api/v1/exports/authority' && method === 'POST') {
      attempts += 1;
      const own = answer?.(attempts);
      if (own === 'offline') {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      return reply(own ?? { status: 202, body: { exportId: EXPORT, status: 'Queued' } });
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const requests = (sent: Sent[]) =>
  sent.filter((request) => request.path === '/api/v1/exports/authority');

const next = (user: UserEvent) => user.click(screen.getByRole('button', { name: 'Siguiente' }));

const generate = (user: UserEvent) =>
  user.click(screen.getByRole('button', { name: 'Generar exportación' }));

const stepHeading = (name: string) => screen.findByRole('heading', { level: 2, name });

async function fillScope(user: UserEvent, from = '2026-11-01', to = '2026-11-30') {
  await screen.findByRole('option', { name: EMPLOYER_NAME });
  await user.selectOptions(screen.getByLabelText(/^Razón social/), EMPLOYER_NAME);
  await user.type(screen.getByLabelText(/^Fecha inicial/), from);
  await user.type(screen.getByLabelText(/^Fecha final/), to);
}

async function fillReason(user: UserEvent, reference = 'Orden STPS/123/2026') {
  await user.click(screen.getByRole('radio', { name: 'Inspección' }));
  await user.type(screen.getByLabelText(/^Referencia/), reference);
}

/** From the first step to the summary, with the employer and the period only. */
async function toSummary(user: UserEvent) {
  await fillScope(user);
  await next(user);
  await stepHeading('Paso 2 de 4: Contenido');
  await next(user);
  await stepHeading('Paso 3 de 4: Motivo');
  await fillReason(user);
  await next(user);
  await stepHeading('Paso 4 de 4: Resumen');
}

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the menu of the tenant (09 §3.5)', () => {
  it('offers "Autoridad" to whoever exports for the authority, and it opens on the export', async () => {
    renderExport(hr);

    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).getByRole('link', { name: 'Autoridad' })).toHaveAttribute(
      'href',
      '/autoridad',
    );
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Exportación para la autoridad' }),
    ).toBeInTheDocument();
    // The exports already asked for are followed in the downloads center (UX-113).
    expect(screen.getByRole('link', { name: 'Ir al centro de descargas' })).toHaveAttribute(
      'href',
      '/reportes/descargas',
    );
  });

  it('never shows it to a role without the permission, and its page answers "Sin acceso"', async () => {
    const { sent } = renderExport(payroll);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).queryByRole('link', { name: 'Autoridad' })).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/^Razón social/)).not.toBeInTheDocument();
    expect(requests(sent)).toEqual([]);
  });
});

describe('UX-075, the export for the authority (RF-AUT-001, RF-AUT-002, RF-AUT-005)', () => {
  it('RF_AUT_001_asks_for_the_export_with_the_scope_the_content_and_the_reason_and_says_it_is_queued', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderExport(hr);

    expect(await stepHeading('Paso 1 de 4: Alcance')).toBeInTheDocument();
    await screen.findByRole('option', { name: EMPLOYER_NAME });
    // Every employer of the tenant, the inactive ones too: their record is still owed.
    expect(
      within(screen.getByLabelText(/^Razón social/))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Elige una razón social', EMPLOYER_NAME, 'Servicios Antiguos, S.C. (inactiva)']);
    await user.selectOptions(screen.getByLabelText(/^Razón social/), EMPLOYER_NAME);
    // Only the work sites of that employer.
    await user.click(await screen.findByRole('checkbox', { name: 'Monterrey Centro' }));
    expect(screen.getByRole('checkbox', { name: 'Apodaca' })).not.toBeChecked();
    expect(screen.queryByRole('checkbox', { name: 'Guadalajara' })).not.toBeInTheDocument();
    // The workers by the start of their name, the ones who left too.
    await user.type(screen.getByRole('searchbox', { name: 'Buscar trabajador' }), 'Ana');
    const results = await screen.findByRole('list', { name: 'Resultados de la búsqueda' });
    expect(await within(results).findByText('Ana Martínez · núm. 1002')).toBeInTheDocument();
    expect(within(results).getByText('Baja')).toBeInTheDocument();
    await user.click(
      within(results).getByRole('button', { name: 'Agregar a Ana Martínez · núm. 1002' }),
    );
    expect(screen.getByRole('list', { name: 'Elegidos: 1' })).toHaveTextContent(
      'Ana Martínez · núm. 1002',
    );
    await user.type(screen.getByLabelText(/^Fecha inicial/), '2026-11-01');
    await user.type(screen.getByLabelText(/^Fecha final/), '2026-11-30');
    await next(user);

    // Both switches start off: nothing sensitive goes in by default.
    await stepHeading('Paso 2 de 4: Contenido');
    expect(screen.getByRole('switch', { name: 'Incluir coordenadas exactas' })).not.toBeChecked();
    expect(screen.getByRole('switch', { name: 'Incluir fotos' })).not.toBeChecked();
    expect(screen.getByText('La vigente hoy')).toBeInTheDocument();
    expect(screen.queryByLabelText(/^Por qué las incluyes/)).not.toBeInTheDocument();
    await next(user);

    await stepHeading('Paso 3 de 4: Motivo');
    expect(screen.getAllByRole('radio').map((radio) => radio.parentElement?.textContent)).toEqual([
      'Inspección',
      'Juicio',
      'Auditoría interna',
      'Solicitud del trabajador',
      'Otro',
    ]);
    await fillReason(user, '  Orden STPS/123/2026 ');
    await next(user);

    await stepHeading('Paso 4 de 4: Resumen');
    const scope = screen.getByRole('region', { name: 'Alcance' });
    expect(scope).toHaveTextContent(EMPLOYER_NAME);
    expect(scope).toHaveTextContent('Monterrey Centro');
    expect(scope).toHaveTextContent('Ana Martínez · núm. 1002 · Baja');
    expect(scope).toHaveTextContent('Del 01/11/2026 al 30/11/2026');
    expect(screen.getByRole('region', { name: 'Contenido' })).toHaveTextContent(
      'Sin coordenadas exactas ni fotos',
    );
    const reason = screen.getByRole('region', { name: 'Motivo' });
    expect(reason).toHaveTextContent('Inspección');
    expect(reason).toHaveTextContent('Orden STPS/123/2026');
    expect(requests(sent)).toEqual([]);
    await generate(user);

    const done = await screen.findByRole('heading', { name: 'Pedimos tu exportación' });
    await waitFor(() => {
      expect(done).toHaveFocus();
    });
    const status = screen.getByRole('status');
    expect(status).toHaveTextContent(
      'Te avisaremos cuando esté lista; puedes cerrar esta ventana.',
    );
    expect(status).toHaveTextContent(EXPORT);
    expect(status).toHaveTextContent('En cola');
    // The export is followed in the downloads center, by its id only (UX-113).
    expect(
      within(status).getByRole('link', { name: 'Seguirla en el centro de descargas' }),
    ).toHaveAttribute('href', `/reportes/descargas/${EXPORT}`);
    const [request] = requests(sent);
    expect(requests(sent)).toHaveLength(1);
    expect(request?.method).toBe('POST');
    expect(request?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(request?.body).toEqual({
      employerId: EMPLOYER,
      workSiteIds: [SITE],
      employeeIds: [LEFT],
      from: '2026-11-01',
      to: '2026-11-30',
      template: null,
      reasonCode: 'Inspection',
      reference: 'Orden STPS/123/2026',
      includeSensitive: { coordinates: false, selfies: false },
      sensitiveJustification: null,
    });
    // No name and no reference in any address: neither in the page nor in the request.
    expect(request?.search.toString()).toBe('');
    expect(`${router.state.location.pathname}${router.state.location.search}`).toBe('/autoridad');
  });

  it('asks for the whole employer when the person chooses no work site and no worker', async () => {
    const user = userEvent.setup();
    const { sent } = renderExport(hr);

    await toSummary(user);
    const scope = screen.getByRole('region', { name: 'Alcance' });
    expect(scope).toHaveTextContent('Todos los de la razón social');
    expect(scope).toHaveTextContent('Todos los adscritos en el periodo, también los dados de baja');
    await generate(user);

    await screen.findByRole('heading', { name: 'Pedimos tu exportación' });
    expect(requests(sent)[0]?.body).toMatchObject({ workSiteIds: null, employeeIds: null });
  });

  it('takes every worker for whoever may not read them, without the search', async () => {
    const user = userEvent.setup();
    const { sent } = renderExport(admin);

    await stepHeading('Paso 1 de 4: Alcance');
    expect(
      screen.getByText(
        'Entran todos los trabajadores adscritos en el periodo, también los dados de baja.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('searchbox')).not.toBeInTheDocument();
    await toSummary(user);
    await generate(user);

    await screen.findByRole('heading', { name: 'Pedimos tu exportación' });
    expect(sent.some((request) => request.path === '/api/v1/employees')).toBe(false);
  });

  it('moves the focus to the heading of each step, and back', async () => {
    const user = userEvent.setup();
    renderExport(hr);

    await fillScope(user);
    await next(user);

    const content = await stepHeading('Paso 2 de 4: Contenido');
    await waitFor(() => {
      expect(content).toHaveFocus();
    });
    const steps = screen.getByRole('list', { name: 'Pasos de la exportación' });
    expect(within(steps).getAllByRole('listitem')[1]).toHaveAttribute('aria-current', 'step');
    expect(within(steps).getAllByRole('listitem')[0]).toHaveTextContent('Alcance completado');
    await user.click(screen.getByRole('button', { name: 'Anterior' }));

    const scope = await stepHeading('Paso 1 de 4: Alcance');
    await waitFor(() => {
      expect(scope).toHaveFocus();
    });
    // What was chosen stays.
    expect(screen.getByLabelText(/^Razón social/)).toHaveDisplayValue(EMPLOYER_NAME);
  });

  it('asks for the employer and the period before moving on, and goes to the first field missing', async () => {
    const user = userEvent.setup();
    renderExport(hr);

    await stepHeading('Paso 1 de 4: Alcance');
    await next(user);

    const summary = await screen.findByRole('alert');
    expect(
      within(summary)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Elige la razón social.', 'Escribe la fecha inicial.', 'Escribe la fecha final.']);
    await waitFor(() => {
      expect(screen.getByLabelText(/^Razón social/)).toHaveFocus();
    });
    expect(screen.getByRole('heading', { level: 2 })).toHaveTextContent('Paso 1 de 4: Alcance');
  });

  it('RF_AUT_005_CA1_never_asks_for_the_export_without_the_reason_and_the_reference', async () => {
    const user = userEvent.setup();
    const { sent } = renderExport(hr);

    await fillScope(user);
    await next(user);
    await stepHeading('Paso 2 de 4: Contenido');
    await next(user);
    await stepHeading('Paso 3 de 4: Motivo');
    await next(user);

    const summary = await screen.findByRole('alert');
    expect(
      within(summary)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual([
      'Elige el motivo de la exportación.',
      'Escribe la referencia: el número de expediente o de la orden de inspección.',
    ]);
    expect(screen.getByRole('group', { name: /^Motivo/ })).toHaveAccessibleDescription(
      'Elige el motivo de la exportación.',
    );
    await waitFor(() => {
      expect(screen.getByRole('group', { name: /^Motivo/ })).toHaveFocus();
    });
    expect(screen.queryByRole('button', { name: 'Generar exportación' })).not.toBeInTheDocument();
    // A reference of blanks is no reference.
    await user.click(screen.getByRole('radio', { name: 'Juicio' }));
    await user.type(screen.getByLabelText(/^Referencia/), '   ');
    await next(user);

    await waitFor(() => {
      expect(screen.getByLabelText(/^Referencia/)).toHaveFocus();
    });
    expect(screen.getByLabelText(/^Referencia/)).toHaveAccessibleDescription(
      expect.stringContaining(
        'Escribe la referencia: el número de expediente o de la orden de inspección.',
      ),
    );
    expect(requests(sent)).toEqual([]);
  });

  it('RF_AUT_002_CA2_asks_why_when_the_exact_coordinates_go_in_and_sends_the_justification', async () => {
    const user = userEvent.setup();
    const { sent } = renderExport(hr);

    await fillScope(user);
    await next(user);
    await stepHeading('Paso 2 de 4: Contenido');
    await user.click(screen.getByRole('switch', { name: 'Incluir coordenadas exactas' }));
    const justification = screen.getByLabelText(/^Por qué las incluyes/);
    await next(user);

    await waitFor(() => {
      expect(justification).toHaveFocus();
    });
    expect(justification).toHaveAccessibleDescription(
      expect.stringContaining(
        'Escribe por qué incluyes coordenadas exactas o fotos; queda en la bitácora.',
      ),
    );
    expect(screen.getByRole('heading', { level: 2 })).toHaveTextContent('Paso 2 de 4: Contenido');
    await user.type(justification, 'El juzgado pide dónde se marcó cada día.');
    await next(user);
    await stepHeading('Paso 3 de 4: Motivo');
    await fillReason(user);
    await next(user);
    await stepHeading('Paso 4 de 4: Resumen');
    const content = screen.getByRole('region', { name: 'Contenido' });
    expect(content).toHaveTextContent('Coordenadas exactas');
    expect(content).toHaveTextContent('El juzgado pide dónde se marcó cada día.');
    await generate(user);

    await screen.findByRole('heading', { name: 'Pedimos tu exportación' });
    expect(requests(sent)[0]?.body).toMatchObject({
      includeSensitive: { coordinates: true, selfies: false },
      sensitiveJustification: 'El juzgado pide dónde se marcó cada día.',
    });
  });

  it('sends no justification once both switches are off again', async () => {
    const user = userEvent.setup();
    const { sent } = renderExport(hr);

    await fillScope(user);
    await next(user);
    await stepHeading('Paso 2 de 4: Contenido');
    const selfies = screen.getByRole('switch', { name: 'Incluir fotos' });
    await user.click(selfies);
    await user.type(screen.getByLabelText(/^Por qué las incluyes/), 'Ya no hace falta.');
    await user.click(selfies);
    expect(screen.queryByLabelText(/^Por qué las incluyes/)).not.toBeInTheDocument();
    await next(user);
    await stepHeading('Paso 3 de 4: Motivo');
    await fillReason(user);
    await next(user);
    await stepHeading('Paso 4 de 4: Resumen');
    await generate(user);

    await screen.findByRole('heading', { name: 'Pedimos tu exportación' });
    expect(requests(sent)[0]?.body).toMatchObject({
      includeSensitive: { coordinates: false, selfies: false },
      sensitiveJustification: null,
    });
  });

  it('ends the period today in Mexico City at the latest, by the clock of the server', async () => {
    // 05:30 UTC of 10-dic is still 9-dic in Mexico City (UTC-6), where the API ends the period, whatever the zone of the browser.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-10T05:30:00Z'));
    const user = userEvent.setup();
    const { sent } = renderExport(hr);

    await stepHeading('Paso 1 de 4: Alcance');
    const to = screen.getByLabelText(/^Fecha final/);
    expect(to).toHaveAttribute('max', '2026-12-09');
    expect(screen.getByLabelText(/^Fecha inicial/)).toHaveAttribute('max', '2026-12-09');
    expect(to).toHaveAccessibleDescription(
      'El periodo termina hoy a más tardar: 09/12/2026, hora de la Ciudad de México.',
    );
    await fillScope(user, '2026-12-01', '2026-12-10');
    await next(user);

    await waitFor(() => {
      expect(to).toHaveFocus();
    });
    expect(to).toHaveAccessibleDescription(
      expect.stringContaining('El periodo termina hoy a más tardar.'),
    );
    await user.clear(to);
    await user.type(to, '2026-12-09');
    await next(user);
    expect(await stepHeading('Paso 2 de 4: Contenido')).toBeInTheDocument();
    expect(requests(sent)).toEqual([]);
  });
});

describe('the answers of the API', () => {
  it('sends the same Idempotency-Key when the person asks again after the network failed', async () => {
    const user = userEvent.setup();
    const { sent } = renderExport(hr, (attempt) => (attempt === 1 ? 'offline' : undefined));

    await toSummary(user);
    await generate(user);

    expect(await screen.findByRole('heading', { name: 'Sin conexión' })).toBeInTheDocument();
    await generate(user);

    await screen.findByRole('heading', { name: 'Pedimos tu exportación' });
    const [first, second] = requests(sent);
    expect(requests(sent)).toHaveLength(2);
    expect(first?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(second?.headers.get('Idempotency-Key')).toBe(first?.headers.get('Idempotency-Key'));
    expect(second?.body).toEqual(first?.body);
  });

  it('says that the organization reached the limit of exports, and the same request keeps its key', async () => {
    const user = userEvent.setup();
    const { sent } = renderExport(hr, (attempt) =>
      attempt === 1
        ? {
            status: 429,
            body: {
              status: 429,
              code: 'RateLimited',
              detail: 'There are already 3 authority exports in progress.',
            },
          }
        : undefined,
    );

    await toSummary(user);
    await generate(user);

    const alert = await screen.findByRole('alert');
    expect(
      within(alert).getByRole('heading', { name: 'Llegaste al límite de exportaciones' }),
    ).toBeInTheDocument();
    expect(alert).toHaveTextContent(
      'Tu organización pidió muchas exportaciones en la última hora o ya tiene varias en curso. No se pidió nada: espera unos minutos y vuelve a intentarlo.',
    );
    // The detail of the API, in English, never reaches the person.
    expect(screen.queryByText(/authority exports in progress/)).not.toBeInTheDocument();
    await generate(user);

    await screen.findByRole('heading', { name: 'Pedimos tu exportación' });
    const [first, second] = requests(sent);
    expect(second?.headers.get('Idempotency-Key')).toBe(first?.headers.get('Idempotency-Key'));
  });

  it('takes a new key for the next export once one was asked for', async () => {
    const user = userEvent.setup();
    const { sent } = renderExport(hr);

    await toSummary(user);
    await generate(user);
    await screen.findByRole('heading', { name: 'Pedimos tu exportación' });
    await user.click(screen.getByRole('button', { name: 'Pedir otra exportación' }));

    const scope = await stepHeading('Paso 1 de 4: Alcance');
    await waitFor(() => {
      expect(scope).toHaveFocus();
    });
    expect(screen.getByLabelText(/^Razón social/)).toHaveValue('');
    await toSummary(user);
    await generate(user);

    await screen.findByRole('heading', { name: 'Pedimos tu exportación' });
    const [first, second] = requests(sent);
    expect(requests(sent)).toHaveLength(2);
    expect(second?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(second?.headers.get('Idempotency-Key')).not.toBe(first?.headers.get('Idempotency-Key'));
  });

  it('puts an error of the API on the period back on the first step, on its field', async () => {
    const user = userEvent.setup();
    renderExport(hr, () => ({
      status: 400,
      body: {
        status: 400,
        code: 'ValidationFailed',
        errors: {
          reference: ['La referencia tiene a lo más 120 caracteres.'],
          to: ['El periodo termina hoy a más tardar.'],
        },
      },
    }));

    await toSummary(user);
    await generate(user);

    expect(await stepHeading('Paso 1 de 4: Alcance')).toBeInTheDocument();
    const to = screen.getByLabelText(/^Fecha final/);
    await waitFor(() => {
      expect(to).toHaveFocus();
    });
    expect(to).toHaveAccessibleDescription(
      expect.stringContaining('El periodo termina hoy a más tardar.'),
    );
    expect(within(screen.getByRole('alert')).getByRole('link')).toHaveTextContent(
      'El periodo termina hoy a más tardar.',
    );
  });

  it('puts an error of the API on the reference back on the step of the reason', async () => {
    const user = userEvent.setup();
    renderExport(hr, () => ({
      status: 400,
      body: {
        status: 400,
        code: 'ValidationFailed',
        errors: { reference: ['La referencia tiene a lo más 120 caracteres.'] },
      },
    }));

    await toSummary(user);
    await generate(user);

    expect(await stepHeading('Paso 3 de 4: Motivo')).toBeInTheDocument();
    const reference = screen.getByLabelText(/^Referencia/);
    await waitFor(() => {
      expect(reference).toHaveFocus();
    });
    expect(reference).toHaveAccessibleDescription(
      expect.stringContaining('La referencia tiene a lo más 120 caracteres.'),
    );
  });

  it('shows on the step of the content that there is no template in force', async () => {
    const user = userEvent.setup();
    renderExport(hr, () => ({
      status: 400,
      body: {
        status: 400,
        code: 'ValidationFailed',
        errors: { template: ['No hay una plantilla de formato vigente hoy.'] },
      },
    }));

    await toSummary(user);
    await generate(user);

    expect(await stepHeading('Paso 2 de 4: Contenido')).toBeInTheDocument();
    expect(within(screen.getByRole('alert')).getByRole('link')).toHaveTextContent(
      'No hay una plantilla de formato vigente hoy.',
    );
  });

  it('says when the scope of the person does not cover the request, with the way back to the scope', async () => {
    const user = userEvent.setup();
    renderExport(hr, () => ({ status: 403, body: { status: 403, code: 'Forbidden' } }));

    await toSummary(user);
    await generate(user);

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Fuera de tu alcance' })).toBeInTheDocument();
    await user.click(within(alert).getByRole('button', { name: 'Revisar el alcance' }));

    const scope = await stepHeading('Paso 1 de 4: Alcance');
    await waitFor(() => {
      expect(scope).toHaveFocus();
    });
  });

  it('says when part of the scope is gone', async () => {
    const user = userEvent.setup();
    renderExport(hr, () => ({ status: 404, body: { status: 404, code: 'NotFound' } }));

    await toSummary(user);
    await generate(user);

    const alert = await screen.findByRole('alert');
    expect(
      within(alert).getByRole('heading', { name: 'No encontramos parte del alcance' }),
    ).toBeInTheDocument();
  });

  it('says when the same request is still on its way (409 with Retry-After)', async () => {
    const user = userEvent.setup();
    renderExport(hr, () => ({
      status: 409,
      body: { status: 409, code: 'Conflict' },
      headers: { 'retry-after': '1' },
    }));

    await toSummary(user);
    await generate(user);

    const alert = await screen.findByRole('alert');
    expect(
      within(alert).getByRole('heading', { name: 'Esta solicitud ya está en camino' }),
    ).toBeInTheDocument();
    expect(
      within(alert).queryByRole('link', { name: 'Ir al centro de descargas' }),
    ).not.toBeInTheDocument();
  });

  it('sends to the downloads center when the request already happened and its answer was lost (409 without Retry-After)', async () => {
    // 07 §1.4: the same key answers 409 without Retry-After every time, so asking again never brings the 202 (finding of the review of #311).
    const user = userEvent.setup();
    const { sent } = renderExport(hr, () => ({
      status: 409,
      body: { status: 409, code: 'Conflict' },
    }));

    await toSummary(user);
    await generate(user);
    const alert = await screen.findByRole('alert');
    expect(
      within(alert).getByRole('heading', { name: 'Tu exportación quizá ya quedó pedida' }),
    ).toBeInTheDocument();
    expect(alert).toHaveTextContent(
      'Recibimos esta solicitud, pero no pudimos mostrarte su folio. Búscala en el centro de descargas antes de pedirla otra vez: si la pides de nuevo con otros datos, sería otra exportación.',
    );
    expect(within(alert).getByRole('link', { name: 'Ir al centro de descargas' })).toHaveAttribute(
      'href',
      '/reportes/descargas',
    );

    // Asking again with the same body keeps the key and gets the same answer: the notice never promises that a retry confirms it.
    await generate(user);
    await waitFor(() => {
      expect(requests(sent)).toHaveLength(2);
    });
    const [first, second] = requests(sent);
    expect(second?.headers.get('Idempotency-Key')).toBe(first?.headers.get('Idempotency-Key'));
    expect(
      await screen.findByRole('heading', { name: 'Tu exportación quizá ya quedó pedida' }),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole('heading', { name: 'Pedimos tu exportación' }),
    ).not.toBeInTheDocument();
  });
});

describe('the recent authentication (05 §8.3, 07 "reauth")', () => {
  it('asks to confirm the identity before the wizard when the authentication is not recent, and comes back here', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    const { sent } = renderExport(hrLongAgo);

    expect(
      await screen.findByRole('heading', { name: 'Confirma tu identidad' }),
    ).toBeInTheDocument();
    expect(screen.queryByLabelText(/^Razón social/)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Confirmar mi identidad' }));

    expect(assign).toHaveBeenCalledWith(
      '/api/v1/bff/login?returnUrl=%2Fautoridad&reauthenticate=true',
    );
    expect(requests(sent)).toEqual([]);
  });

  it('asks to confirm it again when the API says it expired, and nothing was asked for', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderExport(hr, () => ({
      status: 401,
      body: { status: 401, code: 'ReauthenticationRequired' },
    }));

    await toSummary(user);
    await generate(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu confirmación de identidad venció antes de generar la exportación, así que no se pidió nada.',
    );
    expect(screen.queryByRole('button', { name: 'Generar exportación' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Confirmar mi identidad' }));
    expect(assign).toHaveBeenCalledWith(
      '/api/v1/bff/login?returnUrl=%2Fautoridad&reauthenticate=true',
    );
  });
});
