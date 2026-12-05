import type { AllowedIpRangeDraft, AllowedIpRangeView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';

/** A session of the tenant with the permissions given, over the whole tenant (the networks are of the tenant, 07 §2.3). */
const tenantSession = (permissions: string[], reauthValidUntil: string | null = null) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil,
  roles: permissions.includes('AllowedIpRange.Manage') ? ['TenantAdmin'] : ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const hr = tenantSession(['Organization.View', 'Organization.Manage']);
const admin = tenantSession(['Organization.View', 'AllowedIpRange.Manage'], '2999-01-01T00:00:00Z');
const adminLongAgo = tenantSession(
  ['Organization.View', 'AllowedIpRange.Manage'],
  '2020-01-01T00:00:00Z',
);

const SITE = '0190a000-0000-7000-8000-0000000000aa';
const CLOSED_SITE = '0190a000-0000-7000-8000-0000000000bb';
const workSites = [
  { id: SITE, code: 'MTY', name: 'Monterrey Centro', status: 'Active' },
  { id: CLOSED_SITE, code: 'GDL', name: 'Guadalajara', status: 'Inactive' },
];

const range = (id: string, overrides: Partial<AllowedIpRangeView> = {}): AllowedIpRangeView => ({
  id,
  scopeType: 'Tenant',
  scopeId: null,
  cidr: '201.150.10.0/24',
  family: 4,
  label: 'Oficina piso 3',
  validFrom: '2027-01-01',
  validTo: null,
  status: 'Active',
  etag: `"etag-${id}"`,
  ...overrides,
});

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
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/**
 * The app at a path against a fake API of networks: GET lists them (one page, filtered by `status`), POST adds one or answers with `answer`, and the
 * deactivation deactivates one or answers with `answer`. The current address is whatever `answer` gives. The work sites list the active ones with
 * `status=Active`.
 */
function renderNetwork(
  path: string,
  session: ReturnType<typeof tenantSession>,
  ranges: AllowedIpRangeView[],
  answer?: (method: string, path: string, body: unknown) => Reply | undefined,
) {
  const sent: Sent[] = [];
  const stored = [...ranges];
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
          ? {}
          : {
              'content-type': reply.status < 400 ? 'application/json' : 'application/problem+json',
            },
      );
      return Promise.resolve(new Response(json, { status: reply.status, headers }));
    };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/work-sites' && method === 'GET') {
      const status = parsed.searchParams.get('status');
      return reply({
        status: 200,
        body: {
          items: workSites.filter((site) => status === null || site.status === status),
          nextCursor: null,
        },
      });
    }

    if (method !== 'GET') {
      const own = answer?.(method, parsed.pathname, body);
      if (own !== undefined) {
        return reply(own);
      }
    }

    if (parsed.pathname === '/api/v1/allowed-ip-ranges/current-address') {
      return reply(
        answer?.(method, parsed.pathname, body) ?? { status: 404, body: { status: 404 } },
      );
    }

    if (parsed.pathname === '/api/v1/allowed-ip-ranges' && method === 'GET') {
      const status = parsed.searchParams.get('status');
      return reply({
        status: 200,
        body: {
          items: stored.filter((item) => status === null || item.status === status),
          nextCursor: null,
        },
      });
    }

    if (parsed.pathname === '/api/v1/allowed-ip-ranges' && method === 'POST') {
      const draft = body as AllowedIpRangeDraft;
      const saved = range(`id-${String(sent.length)}`, {
        scopeType: draft.scopeType ?? 'Tenant',
        scopeId: draft.scopeId ?? null,
        cidr: draft.cidr ?? '',
        label: draft.label ?? '',
        validFrom: draft.validFrom ?? '',
        validTo: draft.validTo ?? null,
      });
      stored.push(saved);
      return reply({ status: 201, body: saved });
    }

    const id = /^\/api\/v1\/allowed-ip-ranges\/([^/]+)\/deactivate$/.exec(parsed.pathname)?.[1];
    const found = stored.findIndex((item) => item.id === id);
    if (id !== undefined && method === 'POST' && found >= 0) {
      const done = {
        ...stored[found],
        status: 'Inactive',
        etag: '"etag-done"',
      } as AllowedIpRangeView;
      stored[found] = done;
      return reply({ status: 200, body: done });
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const writes = (sent: Sent[]) => sent.filter((request) => request.method === 'POST');

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the menu of the tenant (09 §3.5)', () => {
  it('offers the network of the office on the page of the settings to the administrator', async () => {
    renderNetwork('/configuracion', admin, []);

    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    expect(within(screens).getByRole('link', { name: /Red de la oficina/ })).toHaveAttribute(
      'href',
      '/configuracion/red',
    );
  });

  it('never shows it, nor its pages, to whoever does not manage the networks', async () => {
    renderNetwork('/configuracion/red', hr, [range('a')]);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).queryByRole('link', { name: 'Red de la oficina' })).not.toBeInTheDocument();
  });

  it('never opens the form to whoever does not manage them', async () => {
    renderNetwork('/configuracion/red/nueva', hr, []);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });
});

describe('UX-092, the network of the office (RF-VER-009)', () => {
  it('RF_VER_009_lists_the_active_networks_of_the_organization_and_of_each_work_site_with_their_days', async () => {
    const { sent } = renderNetwork('/configuracion/red', admin, [
      range('a'),
      range('b', {
        scopeType: 'WorkSite',
        scopeId: SITE,
        cidr: '2001:db8:10::/48',
        family: 6,
        label: 'Planta Monterrey',
        validTo: '2027-07-01',
      }),
    ]);

    const tenantRow = await screen.findByRole('row', { name: /Oficina piso 3/ });
    expect(
      within(tenantRow)
        .getAllByRole('cell')
        .map((cell) => cell.textContent),
    ).toEqual([
      '201.150.10.0/24',
      'Oficina piso 3',
      'Toda la organización',
      '01/01/2027',
      'Sin fin',
      'Activa',
      'Desactivar',
    ]);
    const siteRow = screen.getByRole('row', { name: /Planta Monterrey/ });
    await waitFor(() => {
      expect(within(siteRow).getAllByRole('cell')[2]).toHaveTextContent('Monterrey Centro');
    });
    // The last day is the day before the first day it no longer counts (half-open, 06 §1.4).
    expect(within(siteRow).getAllByRole('cell')[4]).toHaveTextContent('30/06/2027');
    const lists = sent.filter((request) => request.path === '/api/v1/allowed-ip-ranges');
    expect(lists.at(-1)?.search.get('status')).toBe('Active');
  });

  it('shows the deactivated networks too when the person asks for them, without the action', async () => {
    const user = userEvent.setup();
    const { sent } = renderNetwork('/configuracion/red', admin, [
      range('a'),
      range('b', { cidr: '198.51.100.0/24', label: 'Sucursal anterior', status: 'Inactive' }),
    ]);

    await screen.findByRole('row', { name: /Oficina piso 3/ });
    expect(screen.queryByRole('row', { name: /Sucursal anterior/ })).not.toBeInTheDocument();
    await user.click(
      screen.getByRole('checkbox', { name: 'Mostrar también las redes desactivadas' }),
    );

    const row = await screen.findByRole('row', { name: /Sucursal anterior/ });
    expect(within(row).getByRole('cell', { name: 'Desactivada' })).toBeInTheDocument();
    expect(within(row).queryByRole('button')).not.toBeInTheDocument();
    const lists = sent.filter((request) => request.path === '/api/v1/allowed-ip-ranges');
    expect(lists.at(-1)?.search.has('status')).toBe(false);
  });

  it('says that, without networks, a punch that asks for one stays under review', async () => {
    renderNetwork('/configuracion/red', admin, []);

    expect(
      await screen.findByRole('heading', { name: 'Todavía no hay redes' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Agregar red' })).toHaveAttribute(
      'href',
      '/configuracion/red/nueva',
    );
  });

  it('RF_VER_009_adds_a_network_of_a_work_site_with_its_last_day_and_says_so_in_the_list', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderNetwork('/configuracion/red/nueva', admin, []);

    await user.type(await screen.findByLabelText(/^Red \(CIDR\)/), ' 201.150.10.0/24 ');
    await user.type(screen.getByLabelText(/^Descripción/), 'Oficina piso 3');
    await user.selectOptions(screen.getByLabelText(/^Dónde cuenta/), 'En un centro de trabajo');
    const site = await screen.findByLabelText(/^Centro de trabajo/);
    // Only the active work sites are offered.
    await waitFor(() => {
      expect(
        within(site)
          .getAllByRole('option')
          .map((option) => option.textContent),
      ).toEqual(['Elige un centro', 'Monterrey Centro']);
    });
    await user.selectOptions(site, 'Monterrey Centro');
    await user.type(screen.getByLabelText(/^Primer día/), '2027-01-01');
    await user.type(screen.getByLabelText(/^Último día/), '2027-06-30');
    await user.click(screen.getByRole('button', { name: 'Agregar red' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Agregaste la red 201.150.10.0/24.',
    );
    expect(router.state.location.pathname).toBe('/configuracion/red');
    const [create] = writes(sent);
    expect(create?.path).toBe('/api/v1/allowed-ip-ranges');
    expect(create?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(create?.body).toEqual({
      cidr: '201.150.10.0/24',
      label: 'Oficina piso 3',
      scopeType: 'WorkSite',
      scopeId: SITE,
      validFrom: '2027-01-01',
      validTo: '2027-07-01',
    });
    expect(await screen.findByRole('row', { name: /Oficina piso 3/ })).toBeInTheDocument();
  });

  it('starts with the work site whose row led here (UX-092: the list of work sites), which the person may change', async () => {
    const user = userEvent.setup();
    const { sent } = renderNetwork(`/configuracion/red/nueva?centro=${SITE}`, admin, []);

    await user.type(await screen.findByLabelText(/^Red \(CIDR\)/), '201.150.10.0/24');
    await user.type(screen.getByLabelText(/^Descripción/), 'Oficina piso 3');
    expect(screen.getByLabelText(/^Dónde cuenta/)).toHaveDisplayValue('En un centro de trabajo');
    const site = await screen.findByLabelText(/^Centro de trabajo/);
    await waitFor(() => {
      expect(site).toHaveDisplayValue('Monterrey Centro');
    });
    await user.type(screen.getByLabelText(/^Primer día/), '2027-01-01');
    await user.click(screen.getByRole('button', { name: 'Agregar red' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect(writes(sent)[0]?.body).toMatchObject({ scopeType: 'WorkSite', scopeId: SITE });
  });

  it('leaves out a work site of the link that is not among the active ones, and asks for one instead of sending it', async () => {
    const user = userEvent.setup();
    const { sent } = renderNetwork('/configuracion/red/nueva?centro=desactivado', admin, []);

    await user.type(await screen.findByLabelText(/^Red \(CIDR\)/), '201.150.10.0/24');
    await user.type(screen.getByLabelText(/^Descripción/), 'Oficina piso 3');
    const site = await screen.findByLabelText(/^Centro de trabajo/);
    await screen.findByRole('option', { name: 'Monterrey Centro' });
    expect(site).toHaveValue('');
    await user.type(screen.getByLabelText(/^Primer día/), '2027-01-01');
    await user.click(screen.getByRole('button', { name: 'Agregar red' }));

    await waitFor(() => {
      expect(site).toHaveAccessibleDescription(/Elige el centro de trabajo\./);
    });
    expect(writes(sent)).toHaveLength(0);
    await user.selectOptions(site, 'Monterrey Centro');
    await user.click(screen.getByRole('button', { name: 'Agregar red' }));
    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect(writes(sent)[0]?.body).toMatchObject({ scopeType: 'WorkSite', scopeId: SITE });
  });

  it('adds a network of the whole organization without a work site and without an end', async () => {
    const user = userEvent.setup();
    const { sent } = renderNetwork('/configuracion/red/nueva', admin, []);

    await user.type(await screen.findByLabelText(/^Red \(CIDR\)/), '2001:db8:10::/48');
    await user.type(screen.getByLabelText(/^Descripción/), 'Corporativo');
    await user.type(screen.getByLabelText(/^Primer día/), '2027-01-01');
    expect(screen.queryByLabelText(/^Centro de trabajo/)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Agregar red' }));

    await screen.findByRole('status');
    expect(writes(sent)[0]?.body).toEqual({
      cidr: '2001:db8:10::/48',
      label: 'Corporativo',
      scopeType: 'Tenant',
      scopeId: null,
      validFrom: '2027-01-01',
      validTo: null,
    });
  });

  it('checks what it can before sending, and sends nothing then', async () => {
    const user = userEvent.setup();
    const { sent } = renderNetwork('/configuracion/red/nueva', admin, []);

    await user.type(await screen.findByLabelText(/^Red \(CIDR\)/), '201.150.10.45');
    await user.selectOptions(screen.getByLabelText(/^Dónde cuenta/), 'En un centro de trabajo');
    await user.type(screen.getByLabelText(/^Primer día/), '2027-02-01');
    await user.type(screen.getByLabelText(/^Último día/), '2027-01-31');
    await user.click(screen.getByRole('button', { name: 'Agregar red' }));

    const summary = await screen.findByRole('alert');
    expect(
      within(summary)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual([
      'Escribe la red con su prefijo, por ejemplo 201.150.10.0/24.',
      'Escribe una descripción de 1 a 100 caracteres.',
      'Elige el centro de trabajo.',
      'El último día no puede ser antes del primero.',
    ]);
    expect(writes(sent)).toEqual([]);
  });

  it('RF_VER_009_shows_the_reason_of_the_API_on_the_field_it_is_about', async () => {
    const user = userEvent.setup();
    const reason =
      'La dirección tiene bits después del prefijo. La red de ese prefijo empieza en 201.150.10.0.';
    renderNetwork('/configuracion/red/nueva', admin, [], () => ({
      status: 400,
      body: { status: 400, code: 'ValidationFailed', errors: { cidr: [reason] } },
    }));

    await user.type(await screen.findByLabelText(/^Red \(CIDR\)/), '201.150.10.45/24');
    await user.type(screen.getByLabelText(/^Descripción/), 'Oficina');
    await user.type(screen.getByLabelText(/^Primer día/), '2027-01-01');
    await user.click(screen.getByRole('button', { name: 'Agregar red' }));

    await waitFor(() => {
      expect(screen.getByLabelText(/^Red \(CIDR\)/)).toHaveAccessibleDescription(
        expect.stringContaining(reason),
      );
    });
    expect(screen.getByLabelText(/^Red \(CIDR\)/)).toHaveFocus();
  });

  it.each([
    [
      'the same network already active there',
      { status: 409, body: { status: 409, code: 'DuplicateAllowedIpRange' } },
      /^Red \(CIDR\)/,
      'Esa red ya está activa en el mismo lugar',
    ],
    [
      'a work site that became inactive',
      { status: 409, body: { status: 409, code: 'ReferenceInactive' } },
      /^Centro de trabajo/,
      'Ese centro está inactivo',
    ],
    [
      'a work site that no longer exists',
      { status: 404, body: { status: 404, code: 'NotFound' } },
      /^Centro de trabajo/,
      'Ese centro ya no existe',
    ],
  ])('explains %s on its field', async (_, answer, field, text) => {
    const user = userEvent.setup();
    renderNetwork('/configuracion/red/nueva', admin, [], () => answer);

    await user.type(await screen.findByLabelText(/^Red \(CIDR\)/), '201.150.10.0/24');
    await user.type(screen.getByLabelText(/^Descripción/), 'Oficina');
    await user.selectOptions(screen.getByLabelText(/^Dónde cuenta/), 'En un centro de trabajo');
    const site = await screen.findByLabelText(/^Centro de trabajo/);
    await waitFor(() => {
      expect(within(site).getAllByRole('option')).toHaveLength(2);
    });
    await user.selectOptions(site, 'Monterrey Centro');
    await user.type(screen.getByLabelText(/^Primer día/), '2027-01-01');
    await user.click(screen.getByRole('button', { name: 'Agregar red' }));

    await waitFor(() => {
      expect(screen.getByLabelText(field)).toHaveAccessibleDescription(
        expect.stringContaining(text),
      );
    });
  });

  it('asks to confirm the identity before the form when the authentication is not recent, and comes back to it', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderNetwork('/configuracion/red/nueva', adminLongAgo, []);

    expect(
      await screen.findByRole('heading', { name: 'Confirma tu identidad' }),
    ).toBeInTheDocument();
    expect(screen.queryByLabelText(/^Red \(CIDR\)/)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Confirmar mi identidad' }));

    expect(assign).toHaveBeenCalledWith(
      '/api/v1/bff/login?returnUrl=%2Fconfiguracion%2Fred%2Fnueva&reauthenticate=true',
    );
  });

  it('asks to confirm the identity again when the server says it expired, and wrote nothing', async () => {
    const user = userEvent.setup();
    renderNetwork('/configuracion/red/nueva', admin, [], () => ({
      status: 401,
      body: { status: 401, code: 'ReauthenticationRequired' },
    }));

    await user.type(await screen.findByLabelText(/^Red \(CIDR\)/), '201.150.10.0/24');
    await user.type(screen.getByLabelText(/^Descripción/), 'Oficina');
    await user.type(screen.getByLabelText(/^Primer día/), '2027-01-01');
    await user.click(screen.getByRole('button', { name: 'Agregar red' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu confirmación de identidad venció',
    );
  });

  it('RF_VER_009_deactivates_a_network_with_its_version_and_keeps_it_out_of_the_active_list', async () => {
    const user = userEvent.setup();
    const { sent } = renderNetwork('/configuracion/red', admin, [
      range('a'),
      range('b', { cidr: '10.8.0.0/16', label: 'VPN' }),
    ]);

    await user.click(
      await screen.findByRole('button', {
        name: 'Desactivar la red 201.150.10.0/24 (Oficina piso 3)',
      }),
    );
    const panel = screen.getByRole('region', { name: 'Desactivar la red 201.150.10.0/24' });
    expect(
      within(panel).getByRole('heading', { name: 'Desactivar la red 201.150.10.0/24' }),
    ).toHaveFocus();
    expect(panel).toHaveTextContent(
      'Desde ese momento ningún marcaje coincide con «Oficina piso 3»',
    );
    await user.click(within(panel).getByRole('button', { name: 'Desactivar red' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Desactivaste la red 201.150.10.0/24.',
    );
    const [deactivate] = writes(sent);
    expect(deactivate?.path).toBe('/api/v1/allowed-ip-ranges/a/deactivate');
    expect(deactivate?.headers.get('If-Match')).toBe('"etag-a"');
    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /Oficina piso 3/ })).not.toBeInTheDocument();
    });
    expect(screen.getByRole('row', { name: /VPN/ })).toBeInTheDocument();
  });

  it('does not deactivate a network someone else changed, and reads the list again', async () => {
    const user = userEvent.setup();
    const { sent } = renderNetwork('/configuracion/red', admin, [range('a')], () => ({
      status: 412,
      body: { status: 412, code: 'PreconditionFailed' },
    }));

    await user.click(
      await screen.findByRole('button', {
        name: 'Desactivar la red 201.150.10.0/24 (Oficina piso 3)',
      }),
    );
    const lists = () =>
      sent.filter((request) => request.path === '/api/v1/allowed-ip-ranges').length;
    const before = lists();
    await user.click(screen.getByRole('button', { name: 'Desactivar red' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Alguien cambió esta red');
    expect(screen.queryByRole('button', { name: 'Desactivar red' })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(lists()).toBeGreaterThan(before);
    });
  });

  it('says that a network no longer exists when the deactivation finds none, and reads the list again', async () => {
    const user = userEvent.setup();
    const { sent } = renderNetwork('/configuracion/red', admin, [range('a')], () => ({
      status: 404,
      body: { status: 404, code: 'NotFound' },
    }));

    await user.click(
      await screen.findByRole('button', {
        name: 'Desactivar la red 201.150.10.0/24 (Oficina piso 3)',
      }),
    );
    const lists = () =>
      sent.filter((request) => request.path === '/api/v1/allowed-ip-ranges').length;
    const before = lists();
    await user.click(screen.getByRole('button', { name: 'Desactivar red' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Esa red ya no existe');
    expect(screen.queryByRole('button', { name: 'Desactivar red' })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(lists()).toBeGreaterThan(before);
    });
  });

  it('asks to confirm the identity again when the server says it expired during a deactivation', async () => {
    const user = userEvent.setup();
    renderNetwork('/configuracion/red', admin, [range('a')], () => ({
      status: 401,
      body: { status: 401, code: 'ReauthenticationRequired' },
    }));

    await user.click(
      await screen.findByRole('button', {
        name: 'Desactivar la red 201.150.10.0/24 (Oficina piso 3)',
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Desactivar red' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu confirmación de identidad venció',
    );
    expect(screen.queryByRole('button', { name: 'Desactivar red' })).not.toBeInTheDocument();
  });

  it('says that deactivating is not for the person when the server refuses it with a 403', async () => {
    const user = userEvent.setup();
    renderNetwork('/configuracion/red', admin, [range('a')], () => ({
      status: 403,
      body: { status: 403, code: 'Forbidden' },
    }));

    await user.click(
      await screen.findByRole('button', {
        name: 'Desactivar la red 201.150.10.0/24 (Oficina piso 3)',
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Desactivar red' }));

    const panel = screen.getByRole('region', { name: 'Desactivar la red 201.150.10.0/24' });
    expect(
      await within(panel).findByRole('heading', { name: 'No puedes desactivar redes' }),
    ).toBeInTheDocument();
    expect(within(panel).queryByText('No puedes agregar redes')).not.toBeInTheDocument();
  });

  it('asks to confirm the identity before a deactivation when the authentication is not recent', async () => {
    const user = userEvent.setup();
    const { sent } = renderNetwork('/configuracion/red', adminLongAgo, [range('a')]);

    await user.click(
      await screen.findByRole('button', {
        name: 'Desactivar la red 201.150.10.0/24 (Oficina piso 3)',
      }),
    );

    expect(screen.getByRole('heading', { name: 'Confirma tu identidad' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Desactivar red' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cancelar' }));
    expect(
      screen.queryByRole('heading', { name: 'Confirma tu identidad' }),
    ).not.toBeInTheDocument();
    expect(writes(sent)).toEqual([]);
  });
});

describe('"Probar mi IP actual" (UX-092, RF-VER-009)', () => {
  const probe = () => screen.getByRole('region', { name: 'Probar mi IP actual' });
  const asked = (sent: Sent[]) =>
    sent.filter((request) => request.path === '/api/v1/allowed-ip-ranges/current-address');

  it('RF_VER_009_says_from_where_the_server_sees_the_browser_and_the_active_networks_that_hold_it_the_chosen_one_first', async () => {
    const user = userEvent.setup();
    const office = range('b', {
      scopeType: 'WorkSite',
      scopeId: SITE,
      label: 'Oficina Monterrey',
      validTo: '2028-01-01',
    });
    const corporate = range('a', { cidr: '201.150.0.0/16', label: 'Red corporativa' });
    const { sent } = renderNetwork(
      '/configuracion/red',
      admin,
      [corporate, office],
      (method, path) =>
        method === 'GET' && path.endsWith('/current-address')
          ? { status: 200, body: { address: '201.150.10.45', matches: [office, corporate] } }
          : undefined,
    );

    await screen.findByRole('row', { name: /Red corporativa/ });
    expect(asked(sent)).toEqual([]);
    await user.click(within(probe()).getByRole('button', { name: 'Probar mi IP actual' }));

    expect(await within(probe()).findByText('201.150.10.45')).toBeInTheDocument();
    expect(within(probe()).getByText(/El servidor ve tu conexión desde/)).toBeInTheDocument();
    const items = within(probe()).getAllByRole('listitem');
    expect(items.map((item) => item.textContent)).toEqual([
      expect.stringContaining('Oficina Monterrey (201.150.10.0/24)'),
      'Red corporativa (201.150.0.0/16), Toda la organización, desde el 01/01/2027',
    ]);
    await waitFor(() => {
      expect(items[0]).toHaveTextContent(
        'Oficina Monterrey (201.150.10.0/24), Monterrey Centro, del 01/01/2027 al 31/12/2027',
      );
    });
    expect(asked(sent)).toHaveLength(1);
  });

  it('says that a punch from a network outside the list would stay under review', async () => {
    const user = userEvent.setup();
    renderNetwork('/configuracion/red', admin, [range('a')], (method, path) =>
      method === 'GET' && path.endsWith('/current-address')
        ? { status: 200, body: { address: '2001:db8::7', matches: [] } }
        : undefined,
    );

    await user.click(await screen.findByRole('button', { name: 'Probar mi IP actual' }));

    expect(await within(probe()).findByText('2001:db8::7')).toBeInTheDocument();
    expect(within(probe()).getByText(/No está en ninguna red activa/)).toBeInTheDocument();
    expect(within(probe()).queryByRole('listitem')).not.toBeInTheDocument();
  });

  it('says so when the server cannot tell from where the browser calls', async () => {
    const user = userEvent.setup();
    renderNetwork('/configuracion/red', admin, [], (method, path) =>
      method === 'GET' && path.endsWith('/current-address')
        ? { status: 200, body: { address: null, matches: [] } }
        : undefined,
    );

    await user.click(await screen.findByRole('button', { name: 'Probar mi IP actual' }));

    expect(
      await within(probe()).findByText(/El servidor no pudo saber desde qué dirección/),
    ).toBeInTheDocument();
    expect(within(probe()).queryByText(/El servidor ve tu conexión/)).not.toBeInTheDocument();
  });

  it('shows the error with its support code when the API fails, and asks again on the next press', async () => {
    const user = userEvent.setup();
    const { sent } = renderNetwork('/configuracion/red', admin, [], (method, path) =>
      method === 'GET' && path.endsWith('/current-address')
        ? { status: 500, body: { status: 500, traceId: '7f3k2qxa0000000000000000000000ab' } }
        : undefined,
    );

    await user.click(await screen.findByRole('button', { name: 'Probar mi IP actual' }));

    expect(await within(probe()).findByText(/7F3K-2QXA/)).toBeInTheDocument();
    await user.click(within(probe()).getByRole('button', { name: 'Probar mi IP actual' }));
    await waitFor(() => {
      expect(asked(sent)).toHaveLength(2);
    });
  });

  it('forgets its answer when the person deactivates a network, so it never names one that no longer counts', async () => {
    const user = userEvent.setup();
    const office = range('a');
    const { sent } = renderNetwork('/configuracion/red', admin, [office], (method, path) =>
      method === 'GET' && path.endsWith('/current-address')
        ? { status: 200, body: { address: '201.150.10.45', matches: [office] } }
        : undefined,
    );

    await user.click(await screen.findByRole('button', { name: 'Probar mi IP actual' }));
    expect(await within(probe()).findByText('201.150.10.45')).toBeInTheDocument();
    expect(within(probe()).getByRole('listitem')).toHaveTextContent('Oficina piso 3');
    await user.click(
      screen.getByRole('button', { name: 'Desactivar la red 201.150.10.0/24 (Oficina piso 3)' }),
    );
    await user.click(screen.getByRole('button', { name: 'Desactivar red' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Desactivaste la red 201.150.10.0/24.',
    );
    await waitFor(() => {
      expect(within(probe()).queryByText('201.150.10.45')).not.toBeInTheDocument();
    });
    expect(within(probe()).queryByRole('listitem')).not.toBeInTheDocument();
    expect(asked(sent)).toHaveLength(1);
  });

  it('forgets its answer too when the deactivation finds the network changed by someone else', async () => {
    const user = userEvent.setup();
    const office = range('a');
    renderNetwork('/configuracion/red', admin, [office], (method, path) =>
      method === 'GET' && path.endsWith('/current-address')
        ? { status: 200, body: { address: '201.150.10.45', matches: [office] } }
        : method === 'POST' && path.endsWith('/deactivate')
          ? { status: 412, body: { status: 412, code: 'PreconditionFailed' } }
          : undefined,
    );

    await user.click(await screen.findByRole('button', { name: 'Probar mi IP actual' }));
    expect(await within(probe()).findByText('201.150.10.45')).toBeInTheDocument();
    await user.click(
      screen.getByRole('button', { name: 'Desactivar la red 201.150.10.0/24 (Oficina piso 3)' }),
    );
    await user.click(screen.getByRole('button', { name: 'Desactivar red' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Alguien cambió esta red');
    await waitFor(() => {
      expect(within(probe()).queryByText('201.150.10.45')).not.toBeInTheDocument();
    });
  });
});
