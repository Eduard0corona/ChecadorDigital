import type { EmployerDraft, EmployerView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent, { type UserEvent } from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { isValidRfc } from './employer';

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

const employer = (
  id: string,
  legalName: string,
  overrides: Partial<EmployerView> = {},
): EmployerView => ({
  id,
  legalName,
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
  companySizeBand: 'pequena',
  scianCode: '4611',
  jurisdiction: 'Federal',
  registrationMandatoryFrom: null,
  status: 'Active',
  etag: `"etag-${id}"`,
  ...overrides,
});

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
 * The app at a path against a fake API of employers: GET lists them (one page) or reads one, POST and PUT answer with `save` or save the employer as
 * the API would, and the deactivation answers with `deactivate` or deactivates it.
 */
function renderEmployers(
  path: string,
  session: ReturnType<typeof tenantSession>,
  employers: EmployerView[],
  options: {
    save?: (method: string, draft: EmployerDraft) => Reply | undefined;
    deactivate?: () => Reply | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  const stored = [...employers];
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

    if (parsed.pathname === '/api/v1/employers' && method === 'GET') {
      return reply({ status: 200, body: { items: stored, nextCursor: null } });
    }

    const deactivated = /^\/api\/v1\/employers\/([^/]+)\/deactivate$/.exec(parsed.pathname)?.[1];
    if (deactivated !== undefined && method === 'POST') {
      const answer = options.deactivate?.();
      if (answer !== undefined) {
        return reply(answer);
      }

      const index = stored.findIndex((item) => item.id === deactivated);
      const done = {
        ...stored[index],
        status: 'Inactive',
        etag: '"etag-inactive"',
      } as EmployerView;
      stored[index] = done;
      return reply({ status: 200, body: done });
    }

    const id = /^\/api\/v1\/employers\/([^/]+)$/.exec(parsed.pathname)?.[1];
    const found = stored.findIndex((item) => item.id === id);
    if (id !== undefined && method === 'GET') {
      return reply(
        found < 0
          ? { status: 404, body: { status: 404, code: 'NotFound' } }
          : { status: 200, body: stored[found] },
      );
    }

    if (
      (parsed.pathname === '/api/v1/employers' && method === 'POST') ||
      (id !== undefined && method === 'PUT')
    ) {
      const draft = body as EmployerDraft;
      const answer = options.save?.(method, draft);
      if (answer !== undefined) {
        return reply(answer);
      }

      const saved = employer(id ?? 'new', draft.legalName ?? '', {
        rfc: draft.rfc ?? '',
        etag: `"etag-${String(sent.length)}"`,
      });
      if (found < 0) {
        stored.push(saved);
      } else {
        stored[found] = saved;
      }

      return reply({ status: method === 'POST' ? 201 : 200, body: saved });
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const writes = (sent: Sent[]) => sent.filter((request) => request.method !== 'GET');

/** Fills the form of a new employer with valid data, the RFC as given. */
async function fillNew(user: UserEvent, rfc: string) {
  await user.type(await screen.findByLabelText(/^Razón social/), 'Comercial Andina');
  await user.type(screen.getByLabelText(/^RFC/), rfc);
  await user.type(screen.getByLabelText(/^Calle/), 'Av. Juárez');
  await user.type(screen.getByLabelText(/^Número exterior/), 'S/N');
  await user.type(screen.getByLabelText(/^Colonia/), 'Centro');
  await user.type(screen.getByLabelText(/^Código postal/), '64000');
  await user.type(screen.getByLabelText(/^Municipio o alcaldía/), 'Monterrey');
  await user.selectOptions(screen.getByLabelText(/^Entidad federativa/), 'Nuevo León');
}

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the RFC of an employer (RF-ADM-002 CA1), as the API checks it', () => {
  it.each([
    ['ACM010101AB1', 'Moral', true],
    ['&ÑA991231Z9Z', 'Moral', true],
    ['GODE561231GR8', 'Physical', true],
    ['XAXX010101000', 'Physical', true],
    ['ACM000229AB1', 'Moral', true],
    ['ACM010229AB1', 'Moral', false],
    ['ACM011301AB1', 'Moral', false],
    ['ACM010101AB', 'Moral', false],
    ['GODE561231GR8', 'Moral', false],
    ['ACM010101AB1', 'Physical', false],
    ['AC1010101AB1', 'Moral', false],
    ['ACM010101A-1', 'Moral', false],
    ['acm010101ab1', 'Moral', false],
  ] as const)('%s as %s is %s', (rfc, personType, valid) => {
    expect(isValidRfc(rfc, personType)).toBe(valid);
  });
});

describe('UX-091, the employers', () => {
  it('lists each employer with its RFC, type of person, jurisdiction and state, without the writes to whoever only reads them', async () => {
    renderEmployers('/configuracion/razones-sociales', hr, [
      employer('a', 'Comercial Andina'),
      employer('b', 'Servicios del Norte', {
        rfc: 'GODE561231GR8',
        personType: 'Physical',
        jurisdiction: 'Local',
        status: 'Inactive',
      }),
    ]);

    const table = await screen.findByRole('table', { name: 'Razones sociales de la organización' });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(
      rows.map((row) =>
        within(row)
          .getAllByRole('cell')
          .map((cell) => cell.textContent),
      ),
    ).toEqual([
      ['Comercial Andina', 'ACM010101AB1', 'Moral', 'Federal', 'Activa', 'Registros patronales'],
      [
        'Servicios del Norte',
        'GODE561231GR8',
        'Física',
        'Local',
        'Desactivada',
        'Registros patronales',
      ],
    ]);
    expect(
      screen.getByRole('link', { name: 'Registros patronales de Servicios del Norte' }),
    ).toHaveAttribute('href', '/configuracion/razones-sociales/b/registros-patronales');
    expect(screen.queryByRole('link', { name: 'Nueva razón social' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /^Editar/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Desactivar/ })).not.toBeInTheDocument();
  });

  it('says what to do when there is none yet', async () => {
    renderEmployers('/configuracion/razones-sociales', admin, []);

    expect(await screen.findByText('Aún no hay razones sociales')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Nueva razón social' })).toHaveAttribute(
      'href',
      '/configuracion/razones-sociales/nueva',
    );
  });

  it('is offered on the page of the settings to the administrator only (07: "ADM")', async () => {
    renderEmployers('/configuracion', admin, []);

    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    expect(within(screens).getByRole('link', { name: /Razones sociales/ })).toHaveAttribute(
      'href',
      '/configuracion/razones-sociales',
    );
  });

  it('never opens the form to whoever does not manage the employers', async () => {
    renderEmployers('/configuracion/razones-sociales/nueva', hr, []);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });

  it('creates an employer with its key, the RFC in upper case and nothing in the optional fields, and comes back to the list', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderEmployers('/configuracion/razones-sociales/nueva', admin, []);

    await fillNew(user, 'acm010101ab1');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(
      await screen.findByText('Se agregó la razón social Comercial Andina.'),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/configuracion/razones-sociales');
    const [post] = writes(sent);
    expect(post?.path).toBe('/api/v1/employers');
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(post?.body).toEqual({
      legalName: 'Comercial Andina',
      rfc: 'ACM010101AB1',
      personType: 'Moral',
      taxRegime: null,
      fiscalAddress: {
        street: 'Av. Juárez',
        exteriorNumber: 'S/N',
        interiorNumber: null,
        neighborhood: 'Centro',
        postalCode: '64000',
        municipality: 'Monterrey',
        locality: null,
        stateCode: '19',
      },
      legalRepresentativeName: null,
      companySizeBand: null,
      scianCode: null,
      jurisdiction: 'Federal',
    } satisfies EmployerDraft);
  });

  it('RF_ADM_002_CA1_an_rfc_with_an_invalid_format_is_not_saved', async () => {
    const user = userEvent.setup();
    const { sent } = renderEmployers('/configuracion/razones-sociales/nueva', admin, []);

    // A legal person with the thirteen characters of a natural one, then a date that does not exist.
    await fillNew(user, 'GODE561231GR8');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('RFC con formato inválido.');
    expect(screen.getByLabelText(/^RFC/)).toHaveAttribute('aria-invalid', 'true');
    await user.clear(screen.getByLabelText(/^RFC/));
    await user.type(screen.getByLabelText(/^RFC/), 'ACM010230AB1');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(screen.getByLabelText(/^RFC/)).toHaveAttribute('aria-invalid', 'true');
    expect(writes(sent)).toHaveLength(0);

    // The type of person decides the length: the same thirteen characters are a valid RFC of a natural person.
    await user.click(screen.getByRole('radio', { name: 'Física' }));
    await user.clear(screen.getByLabelText(/^RFC/));
    await user.type(screen.getByLabelText(/^RFC/), 'GODE561231GR8');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect((writes(sent)[0]?.body as EmployerDraft).personType).toBe('Physical');
  });

  it('shows on its field the error the API gives to the RFC, and the RFC already taken', async () => {
    const user = userEvent.setup();
    let calls = 0;
    renderEmployers('/configuracion/razones-sociales/nueva', admin, [], {
      save: () => {
        calls += 1;
        return calls === 1
          ? {
              status: 400,
              body: {
                status: 400,
                code: 'ValidationFailed',
                errors: {
                  rfc: ['El RFC de una persona moral lleva 12 caracteres.'],
                  'fiscalAddress.postalCode': ['El código postal lleva cinco dígitos.'],
                },
              },
            }
          : { status: 409, body: { status: 409, code: 'DuplicateEmployerRfc' } };
      },
    });

    await fillNew(user, 'ACM010101AB1');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    // The message shows twice: under its field and in the summary of the form.
    expect(
      await screen.findAllByText('El RFC de una persona moral lleva 12 caracteres.'),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^RFC/)).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByLabelText(/^Código postal/)).toHaveAttribute('aria-invalid', 'true');

    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText('Ya existe una razón social con ese RFC en tu organización.'),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^RFC/)).toHaveAttribute('aria-invalid', 'true');
  });

  it('changes an employer with its ETag and keeps the size band and the SCIAN code the screen does not show', async () => {
    const user = userEvent.setup();
    const { sent } = renderEmployers('/configuracion/razones-sociales/a/editar', admin, [
      employer('a', 'Comercial Andina'),
    ]);

    const name = await screen.findByLabelText(/^Razón social/);
    expect(screen.getByLabelText(/^Entidad federativa/)).toHaveDisplayValue('Ciudad de México');
    await user.clear(name);
    await user.type(name, 'Comercial Andina del Centro');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(
      await screen.findByText('Se guardaron los cambios de Comercial Andina del Centro.'),
    ).toBeInTheDocument();
    const [put] = writes(sent);
    expect(put?.method).toBe('PUT');
    expect(put?.path).toBe('/api/v1/employers/a');
    expect(put?.headers.get('If-Match')).toBe('"etag-a"');
    expect(put?.body).toMatchObject({
      legalName: 'Comercial Andina del Centro',
      taxRegime: '601',
      companySizeBand: 'pequena',
      scianCode: '4611',
    });
  });

  it('says that someone changed the employer meanwhile, and starts again from what is saved now', async () => {
    const user = userEvent.setup();
    renderEmployers(
      '/configuracion/razones-sociales/a/editar',
      admin,
      [employer('a', 'Comercial Andina')],
      {
        save: () => ({ status: 412, body: { status: 412, code: 'PreconditionFailed' } }),
      },
    );

    await screen.findByLabelText(/^Razón social/);
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Alguien cambió esta razón social');
    expect(screen.getByRole('button', { name: 'Volver a cargar' })).toBeInTheDocument();
  });

  it('RF_ADM_002_CA2_an_employer_is_only_deactivated_never_deleted', async () => {
    const user = userEvent.setup();
    const { sent } = renderEmployers('/configuracion/razones-sociales', admin, [
      employer('a', 'Comercial Andina'),
      employer('b', 'Servicios del Norte', { status: 'Inactive' }),
    ]);

    await screen.findByRole('table', { name: 'Razones sociales de la organización' });
    expect(screen.queryByRole('button', { name: /Eliminar|Borrar/ })).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Desactivar Servicios del Norte' }),
    ).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Desactivar Comercial Andina' }));
    const panel = screen.getByRole('region', { name: '¿Desactivar Comercial Andina?' });
    expect(panel).toHaveTextContent('Una razón social nunca se elimina');
    await user.click(within(panel).getByRole('button', { name: 'Desactivar' }));

    expect(
      await screen.findByText(
        'Se desactivó la razón social Comercial Andina. Conserva su historial.',
      ),
    ).toBeInTheDocument();
    const [post] = writes(sent);
    expect(post?.path).toBe('/api/v1/employers/a/deactivate');
    expect(post?.headers.get('If-Match')).toBe('"etag-a"');
    expect(sent.some((request) => request.method === 'DELETE')).toBe(false);
  });

  it('a deactivation that finds the employer changed says so and reads the list again', async () => {
    const user = userEvent.setup();
    const { sent } = renderEmployers(
      '/configuracion/razones-sociales',
      admin,
      [employer('a', 'Comercial Andina')],
      {
        deactivate: () => ({ status: 412, body: { status: 412, code: 'PreconditionFailed' } }),
      },
    );

    await user.click(await screen.findByRole('button', { name: 'Desactivar Comercial Andina' }));
    await user.click(
      within(screen.getByRole('region', { name: '¿Desactivar Comercial Andina?' })).getByRole(
        'button',
        {
          name: 'Desactivar',
        },
      ),
    );

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Alguien cambió esta razón social mientras la veías',
    );
    await waitFor(() => {
      expect(
        sent.filter((request) => request.method === 'GET' && request.path === '/api/v1/employers'),
      ).toHaveLength(2);
    });
  });
});
