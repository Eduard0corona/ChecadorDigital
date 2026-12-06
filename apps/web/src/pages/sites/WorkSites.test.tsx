import type { EmployerView, WorkSiteDraft, WorkSiteView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import type * as JornadaMap from '@jornada/map';
import type { ZonesMapProps } from '@jornada/map';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent, { type UserEvent } from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { STATE_CODES } from '../address';
import { ZONES, isValidSiteCode, suggestedZone } from './site';

// jsdom has no WebGL: the map where the point is picked is a stand-in that keeps what the form gives it, or fails as a map that cannot open.
const map = vi.hoisted(() => ({ props: undefined as ZonesMapProps | undefined, fails: false }));

vi.mock('@jornada/map', async (importOriginal) => {
  const actual = await importOriginal<typeof JornadaMap>();
  return {
    ...actual,
    ZonesMap: (props: ZonesMapProps) => {
      if (map.fails) {
        throw new Error('Failed to initialize WebGL');
      }
      map.props = props;
      return <div aria-label={props.label} role="region" />;
    },
  };
});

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
const auditor = tenantSession(['Organization.View']);
const hr = tenantSession(['Organization.View', 'Organization.Manage']);
const admin = tenantSession([
  'Organization.View',
  'Organization.Manage',
  'Employer.Manage',
  'AllowedIpRange.Manage',
]);

const employer = (id: string, legalName: string, status = 'Active'): EmployerView => ({
  id,
  legalName,
  rfc: 'ACM010101AB1',
  personType: 'Moral',
  taxRegime: null,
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
  status,
  etag: `"etag-${id}"`,
});

const employers = [
  employer('andina', 'Comercial Andina'),
  employer('norte', 'Servicios del Norte'),
  employer('vieja', 'Distribuidora Vieja', 'Inactive'),
];

const site = (id: string, name: string, overrides: Partial<WorkSiteView> = {}): WorkSiteView => ({
  id,
  code: id.toUpperCase(),
  name,
  kind: 'Office',
  address: {
    street: 'Blvd. Kino',
    exteriorNumber: '300',
    interiorNumber: null,
    neighborhood: 'Pitic',
    postalCode: '83150',
    municipality: 'Hermosillo',
    locality: null,
    stateCode: '26',
  },
  municipalityCode: '26030',
  latitude: '29.0948',
  longitude: '-110.9656',
  timeZone: 'America/Hermosillo',
  employerIds: ['andina'],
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
 * The app at a path against a fake API of work sites and employers: GET lists them (one page) or reads one, POST and PUT answer with `save` or save
 * the work site as the API would (the zone of its state when none comes), and the deactivation answers with `deactivate` or deactivates it.
 */
function renderSites(
  path: string,
  session: ReturnType<typeof tenantSession>,
  sites: WorkSiteView[],
  options: {
    save?: (method: string, draft: WorkSiteDraft) => Reply | undefined;
    deactivate?: () => Reply | undefined;
    employers?: () => Reply | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  const stored = [...sites];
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
      return reply(
        options.employers?.() ?? { status: 200, body: { items: employers, nextCursor: null } },
      );
    }

    if (parsed.pathname === '/api/v1/work-sites' && method === 'GET') {
      return reply({ status: 200, body: { items: stored, nextCursor: null } });
    }

    const deactivated = /^\/api\/v1\/work-sites\/([^/]+)\/deactivate$/.exec(parsed.pathname)?.[1];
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
      } as WorkSiteView;
      stored[index] = done;
      return reply({ status: 200, body: done });
    }

    const id = /^\/api\/v1\/work-sites\/([^/]+)$/.exec(parsed.pathname)?.[1];
    const found = stored.findIndex((item) => item.id === id);
    if (id !== undefined && method === 'GET') {
      return reply(
        found < 0
          ? { status: 404, body: { status: 404, code: 'NotFound' } }
          : { status: 200, body: stored[found] },
      );
    }

    if (
      (parsed.pathname === '/api/v1/work-sites' && method === 'POST') ||
      (id !== undefined && method === 'PUT')
    ) {
      const draft = body as WorkSiteDraft;
      const answer = options.save?.(method, draft);
      if (answer !== undefined) {
        return reply(answer);
      }

      const saved = site(id ?? 'new', draft.name ?? '', {
        code: draft.code ?? '',
        timeZone:
          draft.timeZone ??
          suggestedZone(draft.address?.stateCode ?? '', draft.municipalityCode) ??
          '',
        employerIds: draft.employerIds ?? [],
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

const reads = (sent: Sent[], path: string) =>
  sent.filter((request) => request.method === 'GET' && request.path === path).length;

/** Fills the form of a new work site with valid data in the state given, and ticks the employer given. */
async function fillNew(user: UserEvent, state: string, employerName = 'Comercial Andina') {
  await user.type(await screen.findByLabelText(/^Nombre/), 'Planta Hermosillo');
  await user.type(screen.getByLabelText(/^Clave/), 'hmo-01');
  await user.selectOptions(screen.getByLabelText(/^Tipo/), 'Planta');
  await user.type(screen.getByLabelText(/^Calle/), 'Blvd. Kino');
  await user.type(screen.getByLabelText(/^Número exterior/), '300');
  await user.type(screen.getByLabelText(/^Colonia/), 'Pitic');
  await user.type(screen.getByLabelText(/^Código postal/), '83150');
  await user.type(screen.getByLabelText(/^Municipio o alcaldía/), 'Hermosillo');
  await user.selectOptions(screen.getByLabelText(/^Entidad federativa/), state);
  await user.click(await screen.findByRole('checkbox', { name: employerName }));
}

const SITES = '/configuracion/centros';

beforeEach(() => {
  map.props = undefined;
  map.fails = false;
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the rules of a work site, as the API checks them', () => {
  it('suggests a zone of Mexico for every state, and none before a state is chosen', () => {
    for (const code of STATE_CODES) {
      expect(ZONES).toContain(suggestedZone(code));
    }
    expect(suggestedZone('26')).toBe('America/Hermosillo');
    expect(suggestedZone('23')).toBe('America/Cancun');
    expect(suggestedZone('')).toBeNull();
    expect(suggestedZone('33')).toBeNull();
  });

  it.each([
    ['08', '08037', 'America/Ciudad_Juarez'],
    ['08', '08052', 'America/Ojinaga'],
    ['08', '08019', 'America/Chihuahua'],
    ['28', '28022', 'America/Matamoros'],
    ['19', '19005', 'America/Matamoros'],
    ['18', '18020', 'America/Bahia_Banderas'],
    ['26', '26030', 'America/Hermosillo'],
    ['19', '08037', 'America/Monterrey'],
    ['08', null, 'America/Chihuahua'],
    ['', '08037', null],
  ] as const)(
    'in the state %s, the municipality %s suggests %s, as the API does',
    (state, municipality, zone) => {
      expect(suggestedZone(state, municipality)).toBe(zone);
    },
  );

  it.each([
    ['HMO-01', true],
    ['A', true],
    ['9_PLANTA', true],
    ['X'.repeat(32), true],
    ['X'.repeat(33), false],
    ['-HMO', false],
    ['hmo-01', false],
    ['HMO 01', false],
    ['', false],
  ] as const)('the code %s is %s', (code, valid) => {
    expect(isValidSiteCode(code)).toBe(valid);
  });
});

describe('UX-092, the work sites', () => {
  it('lists each work site with its code, kind, zone, employers and state, without the writes to whoever only reads them', async () => {
    renderSites(SITES, auditor, [
      site('hmo', 'Planta Hermosillo', { kind: 'Plant', employerIds: ['andina', 'norte'] }),
      site('cdmx', 'Oficina CDMX', {
        timeZone: 'America/Mexico_City',
        employerIds: ['vieja', 'gone'],
        status: 'Inactive',
      }),
    ]);

    const table = await screen.findByRole('table', {
      name: 'Centros de trabajo de la organización',
    });
    await waitFor(() => {
      expect(within(table).getByText('Comercial Andina, Servicios del Norte')).toBeInTheDocument();
    });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(
      rows.map((row) =>
        within(row)
          .getAllByRole('cell')
          .map((cell) => cell.textContent),
      ),
    ).toEqual([
      [
        'Planta Hermosillo',
        'HMO',
        'Planta',
        'America/Hermosillo',
        'Comercial Andina, Servicios del Norte',
        'Activo',
      ],
      [
        'Oficina CDMX',
        'CDMX',
        'Oficina',
        'America/Mexico_City',
        'Distribuidora Vieja, Razón social no disponible',
        'Desactivado',
      ],
    ]);
    expect(screen.queryByRole('link', { name: 'Nuevo centro de trabajo' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /^Editar/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Desactivar/ })).not.toBeInTheDocument();
  });

  it('says that the employers could not be read instead of calling them unavailable, and reads them again on retry', async () => {
    const user = userEvent.setup();
    let failing = true;
    renderSites(SITES, auditor, [site('hmo', 'Planta Hermosillo', { employerIds: ['andina'] })], {
      employers: () =>
        failing ? { status: 500, body: { status: 500, code: 'Unexpected' } } : undefined,
    });

    // An error of the server is retried twice (`createQueryClient`) before it shows.
    const alert = await screen.findByRole('alert', {}, { timeout: 5000 });
    expect(
      within(alert).getByRole('heading', { name: 'No se pudieron leer las razones sociales' }),
    ).toBeInTheDocument();
    const table = await screen.findByRole('table', {
      name: 'Centros de trabajo de la organización',
    });
    expect(within(table).getByText('Razón social sin leer')).toBeInTheDocument();
    expect(within(table).queryByText('Razón social no disponible')).not.toBeInTheDocument();

    failing = false;
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => {
      expect(within(table).getByText('Comercial Andina')).toBeInTheDocument();
    });
    expect(
      screen.queryByRole('heading', { name: 'No se pudieron leer las razones sociales' }),
    ).not.toBeInTheDocument();
  });

  it('is offered on the page of the settings to whoever manages the organization', async () => {
    renderSites('/configuracion', hr, []);

    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    expect(within(screens).getByRole('link', { name: /Centros de trabajo/ })).toHaveAttribute(
      'href',
      SITES,
    );
  });

  it('says what to do when there is none yet', async () => {
    renderSites(SITES, hr, []);

    expect(await screen.findByText('Aún no hay centros de trabajo')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Nuevo centro de trabajo' })).toHaveAttribute(
      'href',
      `${SITES}/nuevo`,
    );
  });

  it('leads whoever manages the networks of the office to a new one for an active work site', async () => {
    renderSites(SITES, admin, [
      site('hmo', 'Planta Hermosillo'),
      site('cdmx', 'Oficina CDMX', { status: 'Inactive' }),
    ]);

    expect(
      await screen.findByRole('link', {
        name: 'Agregar red de la oficina a Planta Hermosillo',
      }),
    ).toHaveAttribute('href', '/configuracion/red/nueva?centro=hmo');
    expect(
      screen.queryByRole('link', { name: 'Agregar red de la oficina a Oficina CDMX' }),
    ).not.toBeInTheDocument();
  });

  it('does not lead human resources to the networks, which are of the administrator', async () => {
    renderSites(SITES, hr, [site('hmo', 'Planta Hermosillo')]);

    expect(
      await screen.findByRole('link', { name: 'Editar Planta Hermosillo' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /red de la oficina/ })).not.toBeInTheDocument();
  });

  it('never opens the form to whoever does not manage the organization', async () => {
    renderSites(`${SITES}/nuevo`, auditor, []);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });

  it('RF_ADM_003_CA1_an_address_in_sonora_suggests_america_hermosillo_and_the_api_keeps_it', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderSites(`${SITES}/nuevo`, hr, []);

    const zone = await screen.findByLabelText(/^Zona horaria/);
    expect(zone).toHaveDisplayValue('La sugerida por la entidad (elige la entidad)');
    await fillNew(user, 'Sonora');
    expect(zone).toHaveDisplayValue('La sugerida por la entidad: Sonora (America/Hermosillo)');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(
      await screen.findByText('Se agregó el centro de trabajo Planta Hermosillo.'),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe(SITES);
    const [post] = writes(sent);
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(post?.body).toEqual({
      code: 'HMO-01',
      name: 'Planta Hermosillo',
      kind: 'Plant',
      address: {
        street: 'Blvd. Kino',
        exteriorNumber: '300',
        interiorNumber: null,
        neighborhood: 'Pitic',
        postalCode: '83150',
        municipality: 'Hermosillo',
        locality: null,
        stateCode: '26',
      },
      municipalityCode: null,
      latitude: null,
      longitude: null,
      timeZone: null,
      employerIds: ['andina'],
    });
    expect(
      await screen.findByRole('row', { name: /Planta Hermosillo.*America\/Hermosillo/ }),
    ).toBeInTheDocument();
  });

  it('sends the zone the person chooses instead of the suggested one', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/nuevo`, hr, []);

    await fillNew(user, 'Chihuahua');
    await user.selectOptions(
      screen.getByLabelText(/^Zona horaria/),
      'Chihuahua (frontera con EE. UU., oeste) (America/Ciudad_Juarez)',
    );
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect(writes(sent)[0]?.body).toMatchObject({
      timeZone: 'America/Ciudad_Juarez',
      address: { stateCode: '08' },
    });
  });

  it('offers only the active employers, and asks for one before sending', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/nuevo`, hr, []);

    await screen.findByRole('checkbox', { name: 'Comercial Andina' });
    expect(screen.getAllByRole('checkbox').map((box) => box.getAttribute('value'))).toEqual([
      'andina',
      'norte',
    ]);
    await user.type(screen.getByLabelText(/^Nombre/), 'Planta');
    await user.type(screen.getByLabelText(/^Clave/), 'P1');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findAllByText('Elige al menos una razón social.')).not.toHaveLength(0);
    expect(writes(sent)).toHaveLength(0);
  });

  it('does not send a code that does not have the form the API accepts', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/nuevo`, hr, []);

    await fillNew(user, 'Sonora');
    await user.clear(screen.getByLabelText(/^Clave/));
    await user.type(screen.getByLabelText(/^Clave/), 'HMO 01');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(
      await screen.findAllByText(
        'La clave lleva de 1 a 32 mayúsculas, dígitos, - o _, y empieza con letra o dígito.',
      ),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Clave/)).toHaveAttribute('aria-invalid', 'true');
    expect(writes(sent)).toHaveLength(0);
  });

  it('shows on its field the code already taken and the error the API gives to the address, and says when an employer is inactive', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent } = renderSites(`${SITES}/nuevo`, hr, [], {
      save: () => {
        calls += 1;
        if (calls === 1) {
          return { status: 409, body: { status: 409, code: 'DuplicateWorkSiteCode' } };
        }

        return calls === 2
          ? {
              status: 400,
              body: {
                status: 400,
                code: 'ValidationFailed',
                errors: { 'address.postalCode': ['El código postal lleva cinco dígitos.'] },
              },
            }
          : { status: 409, body: { status: 409, code: 'ReferenceInactive' } };
      },
    });

    await fillNew(user, 'Sonora');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText(
        'Ya existe un centro de trabajo con esa clave en tu organización.',
      ),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Clave/)).toHaveAttribute('aria-invalid', 'true');

    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(await screen.findAllByText('El código postal lleva cinco dígitos.')).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Código postal/)).toHaveAttribute('aria-invalid', 'true');

    const employerReads = reads(sent, '/api/v1/employers');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findByText(
        'Una de las razones sociales o el centro están desactivados: ninguna razón social empieza a operar ahí.',
      ),
    ).toBeInTheDocument();
    // The employers are read again, so the one that became inactive stops being offered.
    await waitFor(() => {
      expect(reads(sent, '/api/v1/employers')).toBeGreaterThan(employerReads);
    });
  });

  it('drops from what it sends an employer that became inactive while the form was open, and says so', async () => {
    const user = userEvent.setup();
    let inactive = false;
    const { sent } = renderSites(`${SITES}/nuevo`, hr, [], {
      save: (_method, draft) => {
        if (draft.employerIds?.includes('norte') === true) {
          inactive = true;
          return { status: 409, body: { status: 409, code: 'ReferenceInactive' } };
        }

        return undefined;
      },
      employers: () => ({
        status: 200,
        body: {
          items: inactive
            ? [
                employer('andina', 'Comercial Andina'),
                employer('norte', 'Servicios del Norte', 'Inactive'),
              ]
            : employers,
          nextCursor: null,
        },
      }),
    });

    await fillNew(user, 'Sonora');
    await user.click(screen.getByRole('checkbox', { name: 'Servicios del Norte' }));
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    // Read again, the employer is no longer offered, and it leaves the value with its box.
    await waitFor(() => {
      expect(
        screen.queryByRole('checkbox', { name: /Servicios del Norte/ }),
      ).not.toBeInTheDocument();
    });
    expect(
      await screen.findAllByText(
        'Se quitaron las razones sociales que se desactivaron: revisa las que operan aquí.',
      ),
    ).not.toHaveLength(0);
    expect(screen.getByRole('checkbox', { name: 'Comercial Andina' })).toBeChecked();

    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findByText('Se agregó el centro de trabajo Planta Hermosillo.'),
    ).toBeInTheDocument();
    const posts = writes(sent);
    expect(posts).toHaveLength(2);
    expect(posts[0]?.body).toMatchObject({ employerIds: ['andina', 'norte'] });
    expect(posts[1]?.body).toMatchObject({ employerIds: ['andina'] });
  });

  it('keeps an employer of the work site whose page could not be read when another box changes', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(
      `${SITES}/hmo/editar`,
      hr,
      [site('hmo', 'Planta Hermosillo', { employerIds: ['andina', 'lejana'] })],
      {
        employers: () => ({
          status: 200,
          body: { items: employers, nextCursor: 'pagina-2' },
        }),
      },
    );
    // The second page of the employers fails, so `lejana` has no box.
    vi.stubGlobal(
      'fetch',
      ((inner: typeof fetch) => (url: string, init: RequestInit) =>
        new URL(url, 'https://web.test').searchParams.get('cursor') === 'pagina-2'
          ? Promise.resolve(
              new Response(JSON.stringify({ status: 403, code: 'Forbidden' }), {
                status: 403,
                headers: { 'content-type': 'application/problem+json' },
              }),
            )
          : inner(url, init))(fetch),
    );

    await user.click(await screen.findByRole('checkbox', { name: 'Servicios del Norte' }));
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(
      await screen.findByText('Se guardaron los cambios de Planta Hermosillo.'),
    ).toBeInTheDocument();
    const [put] = writes(sent);
    expect(put?.body).toMatchObject({ employerIds: ['andina', 'lejana', 'norte'] });
  });

  it('changes a work site with its ETag and keeps its zone, its coordinates, its municipality and an inactive employer it already had', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/hmo/editar`, hr, [
      site('hmo', 'Planta Hermosillo', { employerIds: ['andina', 'vieja'] }),
    ]);

    const name = await screen.findByLabelText(/^Nombre/);
    expect(screen.getByLabelText(/^Zona horaria/)).toHaveDisplayValue(
      'Sonora (America/Hermosillo)',
    );
    expect(
      await screen.findByRole('checkbox', { name: 'Distribuidora Vieja (desactivada)' }),
    ).toBeChecked();
    await user.clear(name);
    await user.type(name, 'Planta Kino');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByText('Se guardaron los cambios de Planta Kino.')).toBeInTheDocument();
    const [put] = writes(sent);
    expect(put?.method).toBe('PUT');
    expect(put?.path).toBe('/api/v1/work-sites/hmo');
    expect(put?.headers.get('If-Match')).toBe('"etag-hmo"');
    expect(put?.body).toMatchObject({
      name: 'Planta Kino',
      timeZone: 'America/Hermosillo',
      municipalityCode: '26030',
      latitude: '29.0948',
      longitude: '-110.9656',
      employerIds: ['andina', 'vieja'],
    });
  });

  it('suggests the zone of the municipality the API holds where it differs from the state, and the one of the state once the state changes', async () => {
    const user = userEvent.setup();
    renderSites(`${SITES}/cjs/editar`, hr, [
      site('cjs', 'Planta Juárez', {
        address: {
          street: 'Av. Tecnológico',
          exteriorNumber: '1340',
          interiorNumber: null,
          neighborhood: 'El Paso del Norte',
          postalCode: '32320',
          municipality: 'Juárez',
          locality: null,
          stateCode: '08',
        },
        municipalityCode: '08037',
        timeZone: 'America/Ciudad_Juarez',
      }),
    ]);

    const zone = await screen.findByLabelText(/^Zona horaria/);
    expect(within(zone).getByRole('option', { name: /^La sugerida/ })).toHaveTextContent(
      'La sugerida por el municipio: Chihuahua (frontera con EE. UU., oeste) (America/Ciudad_Juarez)',
    );
    await user.selectOptions(screen.getByLabelText(/^Entidad federativa/), 'Coahuila de Zaragoza');
    expect(within(zone).getByRole('option', { name: /^La sugerida/ })).toHaveTextContent(
      /^La sugerida por la entidad: .*\(America\/Monterrey\)$/,
    );
  });

  it('says that someone changed the work site meanwhile, and starts again from what is saved now', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/hmo/editar`, hr, [site('hmo', 'Planta Hermosillo')], {
      save: () => ({ status: 412, body: { status: 412, code: 'PreconditionFailed' } }),
    });

    await screen.findByLabelText(/^Nombre/);
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findByText(
        'Alguien cambió este centro mientras lo editabas. Vuelve a cargarlo para ver la versión actual.',
      ),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Volver a cargar' }));

    await waitFor(() => {
      expect(
        sent.filter(
          (request) => request.method === 'GET' && request.path === '/api/v1/work-sites/hmo',
        ),
      ).toHaveLength(2);
    });
  });

  it('deactivates a work site with its ETag and never deletes it', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(SITES, hr, [
      site('hmo', 'Planta Hermosillo'),
      site('cdmx', 'Oficina CDMX', { status: 'Inactive' }),
    ]);

    await screen.findByRole('table', { name: 'Centros de trabajo de la organización' });
    expect(screen.queryByRole('button', { name: /Eliminar|Borrar/ })).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Desactivar Oficina CDMX' }),
    ).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Desactivar Planta Hermosillo' }));
    const panel = screen.getByRole('region', { name: '¿Desactivar Planta Hermosillo?' });
    expect(panel).toHaveTextContent('Un centro de trabajo nunca se elimina');
    await user.click(within(panel).getByRole('button', { name: 'Desactivar' }));

    expect(
      await screen.findByText(
        'Se desactivó el centro de trabajo Planta Hermosillo. Conserva su historial.',
      ),
    ).toBeInTheDocument();
    const [post] = writes(sent);
    expect(post?.path).toBe('/api/v1/work-sites/hmo/deactivate');
    expect(post?.headers.get('If-Match')).toBe('"etag-hmo"');
    expect(sent.some((request) => request.method === 'DELETE')).toBe(false);
  });

  it('a deactivation that finds the work site changed says so and reads the list again', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(SITES, hr, [site('hmo', 'Planta Hermosillo')], {
      deactivate: () => ({ status: 412, body: { status: 412, code: 'PreconditionFailed' } }),
    });

    await user.click(await screen.findByRole('button', { name: 'Desactivar Planta Hermosillo' }));
    await user.click(screen.getByRole('button', { name: 'Desactivar' }));

    expect(
      await screen.findByText(
        'Alguien cambió este centro mientras lo veías. Ya mostramos la versión actual; revísala y vuelve a intentarlo.',
      ),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(
        sent.filter((request) => request.method === 'GET' && request.path === '/api/v1/work-sites'),
      ).toHaveLength(2);
    });
  });
});

describe('UX-092, the point of a work site (BLK-F1-010 part 10g-3)', () => {
  const MAP = 'Mapa para elegir el punto del centro: haz clic donde está.';

  it('sends the coordinates written for a new work site as written, without a municipality, and says the zone comes from the point', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/nuevo`, hr, []);

    await fillNew(user, 'Sonora');
    await user.type(screen.getByLabelText(/^Latitud/), '29.072967');
    await user.type(screen.getByLabelText(/^Longitud/), '-110.955919');
    expect(screen.getByLabelText(/^Zona horaria/)).toHaveDisplayValue(
      'La sugerida por el municipio del punto (se busca al guardar)',
    );
    // Whoever only writes the coordinates never loads the map.
    expect(map.props).toBeUndefined();
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect(writes(sent)[0]?.body).toMatchObject({
      municipalityCode: null,
      latitude: '29.072967',
      longitude: '-110.955919',
      timeZone: null,
    });
  });

  it('a point moved sends no municipality, so the API looks for the one of the new point, and keeps the zone saved', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/hmo/editar`, hr, [site('hmo', 'Planta Hermosillo')]);

    const latitude = await screen.findByLabelText(/^Latitud/);
    expect(latitude).toHaveValue('29.0948');
    expect(screen.getByLabelText(/^Longitud/)).toHaveValue('-110.9656');
    await user.clear(latitude);
    await user.type(latitude, '28.9');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect(writes(sent)[0]?.body).toMatchObject({
      municipalityCode: null,
      latitude: '28.9',
      longitude: '-110.9656',
      timeZone: 'America/Hermosillo',
    });
  });

  it('asks for both coordinates or neither, inside Mexico and with at most six decimals, before asking the API', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/nuevo`, hr, []);

    await fillNew(user, 'Sonora');
    await user.type(screen.getByLabelText(/^Latitud/), '29.07');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText('Escribe la latitud y la longitud, o ninguna.'),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Longitud/)).toHaveAttribute('aria-invalid', 'true');

    await user.clear(screen.getByLabelText(/^Latitud/));
    await user.type(screen.getByLabelText(/^Latitud/), '40.5');
    await user.type(screen.getByLabelText(/^Longitud/), '-110.1234567');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText(
        'La latitud queda dentro de México (14 a 33) con hasta seis decimales.',
      ),
    ).not.toHaveLength(0);
    expect(
      screen.getAllByText(
        'La longitud queda dentro de México (-119 a -86) con hasta seis decimales.',
      ),
    ).not.toHaveLength(0);
    expect(writes(sent)).toHaveLength(0);
  });

  it('picks the point with a click on a map opened on demand, which shows it, and sends it with six decimals', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/nuevo`, hr, []);

    await fillNew(user, 'Sonora');
    const toggle = screen.getByRole('button', { name: 'Elegir en el mapa' });
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    await user.click(toggle);
    expect(toggle).toHaveAttribute('aria-expanded', 'true');
    await screen.findByRole('region', { name: MAP });
    expect(map.props?.point).toBeNull();
    expect(map.props?.zones).toEqual([]);

    act(() => {
      map.props?.onPick?.({ lat: 29.0729673, lon: -110.9559192 });
    });

    expect(screen.getByLabelText(/^Latitud/)).toHaveValue('29.072967');
    expect(screen.getByLabelText(/^Longitud/)).toHaveValue('-110.955919');
    expect(map.props?.point).toEqual({ lat: 29.072967, lon: -110.955919 });
    expect(map.props?.center).toEqual({ lat: 29.072967, lon: -110.955919 });
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect(writes(sent)[0]?.body).toMatchObject({
      latitude: '29.072967',
      longitude: '-110.955919',
    });
  });

  it('a map that cannot open leaves a notice in its place and the form with what was written, so the coordinates are written and saved', async () => {
    // React reports the error the notice caught to the console: kept quiet so that the output of the tests shows only failures.
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    map.fails = true;
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/nuevo`, hr, []);

    await fillNew(user, 'Sonora');
    await user.click(screen.getByRole('button', { name: 'Elegir en el mapa' }));

    const notice = await screen.findByRole('alert');
    expect(notice).toHaveTextContent('No se pudo abrir el mapa');
    expect(notice).toHaveTextContent('Escribe la latitud y la longitud en sus campos.');
    expect(screen.queryByRole('region', { name: MAP })).not.toBeInTheDocument();
    expect(screen.getByLabelText(/^Nombre/)).toHaveValue('Planta Hermosillo');
    expect(screen.getByLabelText(/^Clave/)).toHaveValue('hmo-01');
    await user.type(screen.getByLabelText(/^Latitud/), '29.072967');
    await user.type(screen.getByLabelText(/^Longitud/), '-110.955919');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect(writes(sent)[0]?.body).toMatchObject({
      name: 'Planta Hermosillo',
      latitude: '29.072967',
      longitude: '-110.955919',
    });
  });

  it('removes the point of a work site, which sends neither its coordinates nor its municipality', async () => {
    const user = userEvent.setup();
    const { sent } = renderSites(`${SITES}/hmo/editar`, hr, [site('hmo', 'Planta Hermosillo')]);

    await user.click(await screen.findByRole('button', { name: 'Quitar la ubicación' }));
    expect(screen.getByLabelText(/^Latitud/)).toHaveValue('');
    expect(screen.getByLabelText(/^Longitud/)).toHaveValue('');
    expect(screen.queryByRole('button', { name: 'Quitar la ubicación' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect(writes(sent)[0]?.body).toMatchObject({
      municipalityCode: null,
      latitude: null,
      longitude: null,
      timeZone: 'America/Hermosillo',
    });
  });
});
