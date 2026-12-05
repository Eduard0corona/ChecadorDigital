import type {
  EmployerRegistrationDraft,
  EmployerRegistrationView,
  EmployerView,
  WorkSiteView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { isValidRegistrationNumber } from './employer';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Employer.Manage') ? ['TenantAdmin'] : ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const hr = tenantSession(['Organization.View', 'Organization.Manage']);
const admin = tenantSession(['Organization.View', 'Organization.Manage', 'Employer.Manage']);

const employer = (overrides: Partial<EmployerView> = {}): EmployerView => ({
  id: 'e',
  legalName: 'Comercial Andina',
  rfc: 'ACM010101AB1',
  personType: 'Moral',
  taxRegime: '601',
  fiscalAddress: {
    street: 'Av. Reforma',
    exteriorNumber: '120',
    interiorNumber: null,
    neighborhood: 'Juárez',
    postalCode: '06600',
    municipality: 'Cuauhtémoc',
    locality: null,
    stateCode: '09',
  },
  legalRepresentativeName: null,
  companySizeBand: null,
  scianCode: null,
  jurisdiction: 'Federal',
  registrationMandatoryFrom: null,
  status: 'Active',
  etag: '"etag-e"',
  ...overrides,
});

const registration = (
  id: string,
  registrationNumber: string,
  overrides: Partial<EmployerRegistrationView> = {},
): EmployerRegistrationView => ({
  id,
  employerId: 'e',
  registrationNumber,
  workSiteId: null,
  status: 'Active',
  etag: `"etag-${id}"`,
  ...overrides,
});

const site = (id: string, name: string, overrides: Partial<WorkSiteView> = {}): WorkSiteView => ({
  id,
  code: id.toUpperCase(),
  name,
  kind: 'Office',
  address: {
    street: 'Av. Juárez',
    exteriorNumber: '1',
    interiorNumber: null,
    neighborhood: 'Centro',
    postalCode: '64000',
    municipality: 'Monterrey',
    locality: null,
    stateCode: '19',
  },
  municipalityCode: null,
  latitude: null,
  longitude: null,
  timeZone: 'America/Monterrey',
  employerIds: ['e'],
  status: 'Active',
  etag: `"etag-${id}"`,
  ...overrides,
});

const sites = [
  site('mty', 'Planta Monterrey'),
  site('cdmx', 'Oficina CDMX'),
  site('gdl', 'Bodega Guadalajara', { status: 'Inactive' }),
  site('qro', 'Oficina Querétaro', { employerIds: ['otra'] }),
];

interface Sent {
  method: string;
  path: string;
  body: unknown;
  headers: Headers;
}

interface Reply {
  status: number;
  body?: unknown;
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/**
 * The app at a path against a fake API: the employer `e`, its registrations (one page), the work sites, and the writes on the registrations, which
 * answer with `create` or `deactivate` or do what the API would.
 */
function renderRegistrations(
  path: string,
  session: ReturnType<typeof tenantSession>,
  registrations: EmployerRegistrationView[],
  options: {
    employer?: EmployerView;
    create?: (draft: EmployerRegistrationDraft) => Reply | undefined;
    deactivate?: () => Reply | undefined;
    workSites?: () => Reply | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  const stored = [...registrations];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({ method, path: parsed.pathname, body, headers: new Headers(init.headers) });
    const reply = (answer: Reply) => {
      const json = answer.body === undefined ? null : JSON.stringify(answer.body);
      return Promise.resolve(
        new Response(json, {
          status: answer.status,
          headers:
            json === null
              ? {}
              : {
                  'content-type':
                    answer.status < 400 ? 'application/json' : 'application/problem+json',
                },
        }),
      );
    };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/employers/e' && method === 'GET') {
      return reply({ status: 200, body: options.employer ?? employer() });
    }

    if (parsed.pathname === '/api/v1/work-sites' && method === 'GET') {
      return reply(
        options.workSites?.() ?? { status: 200, body: { items: sites, nextCursor: null } },
      );
    }

    if (parsed.pathname === '/api/v1/employers/e/registrations' && method === 'GET') {
      return reply({ status: 200, body: { items: stored, nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/employers/e/registrations' && method === 'POST') {
      const draft = body as EmployerRegistrationDraft;
      const answer = options.create?.(draft);
      if (answer !== undefined) {
        return reply(answer);
      }

      const saved = registration('new', draft.registrationNumber ?? '', {
        workSiteId: draft.workSiteId,
      });
      stored.push(saved);
      return reply({ status: 201, body: saved });
    }

    const deactivated = /^\/api\/v1\/employers\/e\/registrations\/([^/]+)\/deactivate$/.exec(
      parsed.pathname,
    )?.[1];
    if (deactivated !== undefined && method === 'POST') {
      const answer = options.deactivate?.();
      if (answer !== undefined) {
        return reply(answer);
      }

      const index = stored.findIndex((item) => item.id === deactivated);
      const done = { ...stored[index], status: 'Inactive' } as EmployerRegistrationView;
      stored[index] = done;
      return reply({ status: 200, body: done });
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const writes = (sent: Sent[]) => sent.filter((request) => request.method !== 'GET');

const reads = (sent: Sent[], path: string) =>
  sent.filter((request) => request.method === 'GET' && request.path === path).length;

const LIST = '/configuracion/razones-sociales/e/registros-patronales';

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the number of a registration with the IMSS, as the API checks it', () => {
  it.each([
    ['A1234567890', true],
    ['01234567890', true],
    ['Y5412345105', true],
    ['A123456789', false],
    ['A12345678901', false],
    ['AB234567890', false],
    ['a1234567890', false],
    ['A12345-7890', false],
  ] as const)('%s is %s', (number, valid) => {
    expect(isValidRegistrationNumber(number)).toBe(valid);
  });
});

describe('UX-091, the registrations of an employer', () => {
  it('lists each registration with its work site or the whole employer and its state, without the writes to whoever only reads them', async () => {
    renderRegistrations(LIST, hr, [
      registration('r1', 'A1234567890'),
      registration('r2', 'B1234567890', { workSiteId: 'mty' }),
      registration('r3', 'C1234567890', { workSiteId: 'gone', status: 'Inactive' }),
    ]);

    expect(
      await screen.findByRole('heading', { name: 'Registros patronales de Comercial Andina' }),
    ).toBeInTheDocument();
    const table = await screen.findByRole('table', {
      name: 'Registros patronales de la razón social',
    });
    await waitFor(() => {
      expect(within(table).getByText('Planta Monterrey')).toBeInTheDocument();
    });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(
      rows.map((row) =>
        within(row)
          .getAllByRole('cell')
          .map((cell) => cell.textContent),
      ),
    ).toEqual([
      ['A1234567890', 'Toda la razón social', 'Activo'],
      ['B1234567890', 'Planta Monterrey', 'Activo'],
      ['C1234567890', 'Centro no disponible', 'Desactivado'],
    ]);
    expect(
      screen.queryByRole('link', { name: 'Agregar registro patronal' }),
    ).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Desactivar/ })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Volver a razones sociales' })).toHaveAttribute(
      'href',
      '/configuracion/razones-sociales',
    );
  });

  it('says that the work sites could not be read instead of calling them unavailable, and reads them again on retry', async () => {
    const user = userEvent.setup();
    let failing = true;
    renderRegistrations(
      LIST,
      hr,
      [registration('r1', 'A1234567890'), registration('r2', 'B1234567890', { workSiteId: 'mty' })],
      {
        workSites: () =>
          failing ? { status: 500, body: { status: 500, code: 'Unexpected' } } : undefined,
      },
    );

    // An error of the server is retried twice (`createQueryClient`) before it shows.
    const alert = await screen.findByRole('alert', {}, { timeout: 5000 });
    expect(
      within(alert).getByRole('heading', { name: 'No se pudieron leer los centros de trabajo' }),
    ).toBeInTheDocument();
    const table = await screen.findByRole('table', {
      name: 'Registros patronales de la razón social',
    });
    expect(within(table).getByText('Centro sin leer')).toBeInTheDocument();
    expect(within(table).queryByText('Centro no disponible')).not.toBeInTheDocument();

    failing = false;
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => {
      expect(within(table).getByText('Planta Monterrey')).toBeInTheDocument();
    });
    expect(
      screen.queryByRole('heading', { name: 'No se pudieron leer los centros de trabajo' }),
    ).not.toBeInTheDocument();
  });

  it('says that there is none yet, and offers the first to the administrator', async () => {
    renderRegistrations(LIST, admin, []);

    expect(await screen.findByText('Aún no hay registros patronales')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Agregar registro patronal' })).toHaveAttribute(
      'href',
      `${LIST}/nuevo`,
    );
  });

  it('offers no new registration for an inactive employer, and says why', async () => {
    renderRegistrations(LIST, admin, [registration('r1', 'A1234567890')], {
      employer: employer({ status: 'Inactive' }),
    });

    expect(
      await screen.findByText(
        'Esta razón social está desactivada: ya no se le agregan registros patronales.',
      ),
    ).toBeInTheDocument();
    expect(
      screen.queryByRole('link', { name: 'Agregar registro patronal' }),
    ).not.toBeInTheDocument();
  });

  it('deactivates a registration with its key and never deletes it', async () => {
    const user = userEvent.setup();
    const { sent } = renderRegistrations(LIST, admin, [
      registration('r1', 'A1234567890'),
      registration('r2', 'B1234567890', { status: 'Inactive' }),
    ]);

    await screen.findByRole('table', { name: 'Registros patronales de la razón social' });
    expect(screen.queryByRole('button', { name: /Eliminar|Borrar/ })).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Desactivar el registro patronal B1234567890' }),
    ).not.toBeInTheDocument();

    await user.click(
      screen.getByRole('button', { name: 'Desactivar el registro patronal A1234567890' }),
    );
    const panel = screen.getByRole('region', {
      name: '¿Desactivar el registro patronal A1234567890?',
    });
    expect(panel).toHaveTextContent('Un registro patronal nunca se elimina');
    expect(within(panel).getByRole('heading')).toHaveFocus();
    await user.click(within(panel).getByRole('button', { name: 'Desactivar' }));

    expect(
      await screen.findByText(
        'Se desactivó el registro patronal A1234567890. Conserva su historial.',
      ),
    ).toBeInTheDocument();
    const [post] = writes(sent);
    expect(post?.method).toBe('POST');
    expect(post?.path).toBe('/api/v1/employers/e/registrations/r1/deactivate');
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(sent.some((request) => request.method === 'DELETE')).toBe(false);
    await waitFor(() => {
      expect(
        screen.queryByRole('button', { name: 'Desactivar el registro patronal A1234567890' }),
      ).not.toBeInTheDocument();
    });
  });

  it('a deactivation of a registration that no longer exists says so and reads the list again', async () => {
    const user = userEvent.setup();
    const { sent } = renderRegistrations(LIST, admin, [registration('r1', 'A1234567890')], {
      deactivate: () => ({ status: 404, body: { status: 404, code: 'NotFound' } }),
    });

    await user.click(
      await screen.findByRole('button', { name: 'Desactivar el registro patronal A1234567890' }),
    );
    await user.click(screen.getByRole('button', { name: 'Desactivar' }));

    expect(await screen.findByText('Este registro patronal ya no existe.')).toBeInTheDocument();
    await waitFor(() => {
      expect(
        sent.filter(
          (request) =>
            request.method === 'GET' && request.path === '/api/v1/employers/e/registrations',
        ),
      ).toHaveLength(2);
    });
  });

  it('never opens the form to whoever does not manage the employers', async () => {
    renderRegistrations(`${LIST}/nuevo`, hr, []);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });

  it('adds a registration with its key, the number in upper case and one of the active work sites of the employer, and comes back to the list', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderRegistrations(`${LIST}/nuevo`, admin, []);

    expect(
      await screen.findByRole('heading', { name: 'Nuevo registro patronal de Comercial Andina' }),
    ).toBeInTheDocument();
    const choices = screen.getByLabelText(/^Centro de trabajo/);
    await waitFor(() => {
      expect(within(choices).getAllByRole('option')).toHaveLength(3);
    });
    expect(
      within(choices)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Toda la razón social', 'Oficina CDMX', 'Planta Monterrey']);

    await user.type(screen.getByLabelText(/^Registro patronal/), 'y5412345105');
    await user.selectOptions(choices, 'Planta Monterrey');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(
      await screen.findByText('Se agregó el registro patronal Y5412345105.'),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe(LIST);
    const [post] = writes(sent);
    expect(post?.body).toEqual({ registrationNumber: 'Y5412345105', workSiteId: 'mty' });
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
  });

  it('leaves the work site that became inactive while the form was open, and the next save goes with what the screen shows', async () => {
    const user = userEvent.setup();
    let inactive = false;
    const { sent } = renderRegistrations(`${LIST}/nuevo`, admin, [], {
      create: (draft) => {
        if (draft.workSiteId === 'mty') {
          inactive = true;
          return { status: 409, body: { status: 409, code: 'ReferenceInactive' } };
        }

        return undefined;
      },
      workSites: () => ({
        status: 200,
        body: {
          items: inactive
            ? sites.map((item) => (item.id === 'mty' ? { ...item, status: 'Inactive' } : item))
            : sites,
          nextCursor: null,
        },
      }),
    });

    await user.type(await screen.findByLabelText(/^Registro patronal/), 'A1234567890');
    const choices = screen.getByLabelText(/^Centro de trabajo/);
    await waitFor(() => {
      expect(within(choices).getAllByRole('option')).toHaveLength(3);
    });
    await user.selectOptions(choices, 'Planta Monterrey');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(within(choices).getAllByRole('option')).toHaveLength(2);
    });
    expect(choices).toHaveValue('');
    expect(choices).toHaveAccessibleDescription(
      expect.stringContaining(
        'El centro que elegiste se desactivó: elige otro o deja toda la razón social.',
      ),
    );

    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findByText('Se agregó el registro patronal A1234567890.'),
    ).toBeInTheDocument();
    const posts = writes(sent);
    expect(posts).toHaveLength(2);
    expect(posts[0]?.body).toEqual({ registrationNumber: 'A1234567890', workSiteId: 'mty' });
    expect(posts[1]?.body).toEqual({ registrationNumber: 'A1234567890', workSiteId: null });
  });

  it('a registration of the whole employer goes without a work site', async () => {
    const user = userEvent.setup();
    const { sent } = renderRegistrations(`${LIST}/nuevo`, admin, []);

    await user.type(await screen.findByLabelText(/^Registro patronal/), 'A1234567890');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect(writes(sent)[0]?.body).toEqual({ registrationNumber: 'A1234567890', workSiteId: null });
  });

  it('does not send a number that does not have the form of a registration', async () => {
    const user = userEvent.setup();
    const { sent } = renderRegistrations(`${LIST}/nuevo`, admin, []);

    await user.type(await screen.findByLabelText(/^Registro patronal/), 'A12345');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(
      await screen.findAllByText(
        'El registro patronal lleva 11 caracteres: una letra o un dígito, y diez dígitos.',
      ),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Registro patronal/)).toHaveAttribute('aria-invalid', 'true');
    expect(writes(sent)).toHaveLength(0);
  });

  it('shows on its field the number already taken and the work site the API rejects, and says when the employer became inactive', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent } = renderRegistrations(`${LIST}/nuevo`, admin, [], {
      create: () => {
        calls += 1;
        if (calls === 1) {
          return { status: 409, body: { status: 409, code: 'DuplicateRegistrationNumber' } };
        }

        return calls === 2
          ? {
              status: 400,
              body: {
                status: 400,
                code: 'ValidationFailed',
                errors: {
                  workSiteId: [
                    'La razón social no opera en ese centro de trabajo: agrégala primero al centro.',
                  ],
                },
              },
            }
          : { status: 409, body: { status: 409, code: 'ReferenceInactive' } };
      },
    });

    await user.type(await screen.findByLabelText(/^Registro patronal/), 'A1234567890');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText(
        'Ya existe un registro patronal con ese número en tu organización.',
      ),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Registro patronal/)).toHaveAttribute('aria-invalid', 'true');

    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText(
        'La razón social no opera en ese centro de trabajo: agrégala primero al centro.',
      ),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Centro de trabajo/)).toHaveAttribute('aria-invalid', 'true');

    const employerReads = reads(sent, '/api/v1/employers/e');
    const siteReads = reads(sent, '/api/v1/work-sites');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findByText(
        'La razón social o el centro de trabajo están desactivados: ya no se les agregan registros patronales.',
      ),
    ).toBeInTheDocument();
    // What became inactive is read again, so the choices and the list stop offering it.
    await waitFor(() => {
      expect(reads(sent, '/api/v1/employers/e')).toBeGreaterThan(employerReads);
    });
    await waitFor(() => {
      expect(reads(sent, '/api/v1/work-sites')).toBeGreaterThan(siteReads);
    });
  });
});
