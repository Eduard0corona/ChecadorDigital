import type { RoleAssignmentView, UserView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { formatLocalDate } from '@jornada/ui-web';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { I18nextProvider } from 'react-i18next';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';
import { RoleChips } from './RoleChips';
import { rolesToday } from './roles';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (
  roles: string[],
  permissions: string[],
  reauthValidUntil: string | null = null,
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
const admin = tenantSession(['ADM'], ['Role.Manage', 'Organization.View', 'Organization.Manage']);
const hr = tenantSession(['HR'], ['Organization.View', 'Organization.Manage']);
/** The administrator who confirmed their identity a moment ago (05 §8.3): the changes of the roles go through. */
const adminNow = tenantSession(
  ['ADM'],
  ['Role.Manage', 'Organization.View', 'Organization.Manage'],
  '2999-01-01T00:00:00.000Z',
);
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

const role = (
  id: string,
  userId: string,
  code: string,
  scopeType: string,
  scopeId: string | null,
  validFrom: string,
  validTo: string | null,
  status: string,
  revokedAt: string | null = null,
): RoleAssignmentView => ({
  id,
  userId,
  role: code,
  scopeType,
  scopeId,
  validFrom,
  validTo,
  status,
  grantedByUserId: admin.userId,
  revokedAt,
  revokedByUserId: revokedAt === null ? null : admin.userId,
});

const person = (
  id: string,
  displayName: string,
  status: string,
  hasMfa: boolean,
  employeeId: string | null,
  roles: RoleAssignmentView[],
): UserView => ({ id, displayName, status, hasMfa, employeeId, roles });

const anaHr = role(
  'r-ana',
  'user-ana',
  'HrGeneralist',
  'WorkSite',
  'site-norte',
  '2026-01-05',
  '2027-03-31',
  'Active',
);
const ana = person('user-ana', 'Ana López', 'Active', false, 'emp-ana', [anaHr]);
const beto = person('user-beto', 'Beto Ruiz', 'Active', true, null, [
  role('r-beto', 'user-beto', 'Payroll', 'Tenant', null, '2027-01-10', null, 'Scheduled'),
]);
const carla = person('user-carla', 'Carla Díaz', 'Suspended', true, null, [
  role(
    'r-carla',
    'user-carla',
    'Auditor',
    'Employer',
    'emp-gone',
    '2026-06-01',
    '2026-12-31',
    'Active',
  ),
]);
const dora = person('user-dora', 'Dora Gil', 'Revoked', false, null, []);
const PEOPLE = [ana, beto, carla, dora];

const anaHistory = [
  role(
    'h-1',
    'user-ana',
    'Payroll',
    'Employer',
    'employer-pacifico',
    '2024-01-01',
    '2024-12-31',
    'Ended',
  ),
  role(
    'h-2',
    'user-ana',
    'DeviceAdmin',
    'Tenant',
    null,
    '2025-02-01',
    null,
    'Revoked',
    '2025-08-15T18:30:00.000Z',
  ),
  anaHr,
];

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
  headers: Headers;
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
}

const problem = (status: number, code: string): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000' },
});

const ROLES = '/configuracion/roles';

/** The assignment the fake API saves from a draft: in force from today, or to come. */
const saved = (draft: Record<string, unknown>): Reply => {
  const text = (key: string) => {
    const value = draft[key];
    return typeof value === 'string' ? value : null;
  };
  const validFrom = text('validFrom') ?? rolesToday();
  return {
    status: 201,
    body: role(
      'r-new',
      text('userId') ?? '',
      text('role') ?? '',
      text('scopeType') ?? '',
      text('scopeId'),
      validFrom,
      text('validTo'),
      validFrom > rolesToday() ? 'Scheduled' : 'Active',
    ),
  };
};

/**
 * The app at a path against a fake API of the people of the tenant, their roles and the units of the scopes. `/users` filters by `status` and by the
 * start of a word of the name, and gives two people a page when `paged`. The work sites answer 500 while `sites.down`. A new assignment is saved as
 * sent unless `assign` answers otherwise, and a revocation goes through unless `revoke` answers otherwise. `history` replaces the history of Ana.
 */
function renderRoles(
  path: string,
  session: ReturnType<typeof tenantSession>,
  options: {
    paged?: boolean;
    sites?: { down: boolean };
    assign?: () => Reply | undefined;
    revoke?: () => Reply | undefined;
    history?: RoleAssignmentView[];
  } = {},
) {
  const sent: Sent[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body: unknown = typeof init.body === 'string' ? JSON.parse(init.body) : undefined;
    sent.push({
      method,
      path: parsed.pathname,
      search: parsed.searchParams,
      headers: new Headers(init.headers),
      body,
    });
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
    const list = (items: unknown[]) => reply({ status: 200, body: { items, nextCursor: null } });

    switch (parsed.pathname) {
      case '/api/v1/bff/session':
        return reply({ status: 200, body: session });
      case '/api/v1/employers':
        return list([
          { id: 'employer-pacifico', legalName: 'Comercializadora del Pacífico', status: 'Active' },
        ]);
      case '/api/v1/work-sites':
        if (options.sites?.down === true) {
          return reply(problem(500, 'InternalError'));
        }

        return list([
          { id: 'site-norte', name: 'Planta Norte', status: 'Active' },
          { id: 'site-sur', name: 'Planta Sur', status: 'Inactive' },
        ]);
      case '/api/v1/departments':
      case '/api/v1/teams':
        return list([]);
      case '/api/v1/users': {
        const status = parsed.searchParams.get('status');
        const search = parsed.searchParams.get('search') ?? '';
        const items = PEOPLE.filter(
          (item) =>
            (status === null || item.status === status) &&
            (search === '' || item.displayName.split(' ').some((word) => word.startsWith(search))),
        );
        if (options.paged === true) {
          return parsed.searchParams.get('cursor') === 'page-2'
            ? reply({ status: 200, body: { items: items.slice(2), nextCursor: null } })
            : reply({ status: 200, body: { items: items.slice(0, 2), nextCursor: 'page-2' } });
        }

        return list(items);
      }
      case '/api/v1/role-assignments':
        if (method === 'POST') {
          const draft =
            typeof body === 'object' && body !== null
              ? Object.fromEntries(Object.entries(body))
              : {};
          return reply(options.assign?.() ?? saved(draft));
        }

        return list(
          parsed.searchParams.get('userId') === 'user-ana' ? (options.history ?? anaHistory) : [],
        );
    }

    const revoked = /^\/api\/v1\/role-assignments\/([^/]+)\/revoke$/.exec(parsed.pathname);
    if (revoked?.[1] !== undefined && method === 'POST') {
      const target = (options.history ?? anaHistory).find((item) => item.id === revoked[1]);
      return reply(
        options.revoke?.() ??
          (target === undefined
            ? problem(404, 'NotFound')
            : {
                status: 200,
                body: { ...target, status: 'Revoked', revokedAt: '2026-12-05T18:00:00.000Z' },
              }),
      );
    }

    const one = /^\/api\/v1\/users\/([^/]+)$/.exec(parsed.pathname);
    if (one?.[1] !== undefined) {
      const found = PEOPLE.find((item) => item.id === one[1]);
      return reply(found === undefined ? problem(404, 'NotFound') : { status: 200, body: found });
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const requests = (sent: Sent[], path: string, method = 'GET') =>
  sent.filter((request) => request.path === path && request.method === method);

const cells = (row: HTMLElement) =>
  within(row)
    .getAllByRole('cell')
    .map((cell) => cell.textContent);

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-098, the people and their roles (RF-ADM-011)', () => {
  it('RF_ADM_011_lists_the_people_with_their_roles_as_chips_with_their_scope_and_days_and_their_second_factor', async () => {
    const { sent } = renderRoles(ROLES, admin);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Roles y usuarios' }),
    ).toBeVisible();
    const anaRow = await screen.findByRole('row', { name: /Ana López/ });
    await waitFor(() => {
      expect(cells(anaRow)).toEqual([
        'Ana López',
        `RH · Centro Planta Norte · hasta el ${formatLocalDate('2027-03-31')}`,
        'Activa',
        'Sin segundo factor',
      ]);
    });
    expect(within(anaRow).getByRole('link', { name: 'Ana López' })).toHaveAttribute(
      'href',
      '/configuracion/roles/user-ana',
    );
    expect(cells(screen.getByRole('row', { name: /Beto Ruiz/ }))).toEqual([
      'Beto Ruiz',
      `Nómina · Toda la organización · desde el ${formatLocalDate('2027-01-10')}`,
      'Activa',
      'Activo',
    ]);
    expect(screen.queryByRole('row', { name: /Carla Díaz/ })).not.toBeInTheDocument();
    const [first] = requests(sent, '/api/v1/users');
    expect(first?.search.get('status')).toBe('Active');
    expect(first?.search.get('limit')).toBe('200');
    expect(first?.search.has('search')).toBe(false);
  });

  it('shows both days of a role still to come that also ends, so a temporary access never looks endless', () => {
    render(
      <I18nextProvider i18n={createI18n()}>
        <RoleChips
          roles={[
            role(
              'r-temp',
              'user-beto',
              'Auditor',
              'Tenant',
              null,
              '2027-01-10',
              '2027-02-10',
              'Scheduled',
            ),
            role('r-open', 'user-beto', 'Payroll', 'Tenant', null, '2027-01-10', null, 'Scheduled'),
          ]}
          scopeLabel={() => 'Toda la organización'}
        />
      </I18nextProvider>,
    );

    expect(screen.getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      `Auditor · Toda la organización · del ${formatLocalDate('2027-01-10')} al ${formatLocalDate('2027-02-10')}`,
      `Nómina · Toda la organización · desde el ${formatLocalDate('2027-01-10')}`,
    ]);
  });

  it('filters the people by the start of a name and by the state of their account', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoles(ROLES, admin);
    await screen.findByRole('row', { name: /Ana López/ });

    await user.selectOptions(screen.getByLabelText('Estado de la cuenta'), 'Todas');
    expect(await screen.findByRole('row', { name: /Dora Gil/ })).toBeVisible();
    expect(requests(sent, '/api/v1/users').at(-1)?.search.has('status')).toBe(false);
    // A role whose unit is no longer listed says so instead of showing an identifier, and a person without roles says it too.
    expect(cells(screen.getByRole('row', { name: /Carla Díaz/ }))).toEqual([
      'Carla Díaz',
      `Auditor · Razón social no disponible · hasta el ${formatLocalDate('2026-12-31')}`,
      'Suspendida',
      'Activo',
    ]);
    expect(cells(screen.getByRole('row', { name: /Dora Gil/ }))[1]).toBe('Sin roles');

    await user.type(screen.getByRole('searchbox', { name: 'Buscar persona' }), 'Ruiz');
    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /Ana López/ })).not.toBeInTheDocument();
    });
    expect(screen.getByRole('row', { name: /Beto Ruiz/ })).toBeVisible();
    expect(requests(sent, '/api/v1/users').at(-1)?.search.get('search')).toBe('Ruiz');

    await user.selectOptions(screen.getByLabelText('Estado de la cuenta'), 'Suspendidas');
    expect(
      await screen.findByRole('heading', { name: 'Nadie coincide con los filtros' }),
    ).toBeVisible();
    expect(requests(sent, '/api/v1/users').at(-1)?.search.get('status')).toBe('Suspended');
  });

  it('says that the names of the scopes could not be read, and reads them again', async () => {
    const user = userEvent.setup();
    const sites = { down: true };
    renderRoles(ROLES, admin, { sites });

    // An error of the server is retried twice (`createQueryClient`) before it shows.
    const alert = await screen.findByRole('alert', {}, { timeout: 5000 });
    expect(
      within(alert).getByRole('heading', { name: 'No pudimos leer los nombres de los alcances' }),
    ).toBeInTheDocument();
    expect(cells(screen.getByRole('row', { name: /Ana López/ }))[1]).toBe(
      `RH · Centro sin leer · hasta el ${formatLocalDate('2027-03-31')}`,
    );

    sites.down = false;
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => {
      expect(cells(screen.getByRole('row', { name: /Ana López/ }))[1]).toBe(
        `RH · Centro Planta Norte · hasta el ${formatLocalDate('2027-03-31')}`,
      );
    });
    expect(
      screen.queryByRole('heading', { name: 'No pudimos leer los nombres de los alcances' }),
    ).not.toBeInTheDocument();
  });

  it('reads the next page of people with its cursor', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoles(ROLES, admin, { paged: true });
    await screen.findByRole('row', { name: /Beto Ruiz/ });

    await user.selectOptions(screen.getByLabelText('Estado de la cuenta'), 'Todas');
    await user.click(await screen.findByRole('button', { name: 'Ver más personas' }));

    expect(await screen.findByRole('row', { name: /Dora Gil/ })).toBeVisible();
    expect(requests(sent, '/api/v1/users').at(-1)?.search.get('cursor')).toBe('page-2');
    expect(screen.queryByRole('button', { name: 'Ver más personas' })).not.toBeInTheDocument();
  });

  it('RF_ADM_011_shows_the_roles_of_a_person_and_their_history_with_the_ended_and_the_revoked_ones', async () => {
    const { sent } = renderRoles(`${ROLES}/user-ana`, admin);

    expect(await screen.findByRole('heading', { level: 1, name: 'Ana López' })).toBeVisible();
    expect(screen.getByText('Cuenta').nextElementSibling).toHaveTextContent('Activa');
    expect(screen.getByText('Segundo factor').nextElementSibling).toHaveTextContent(
      'Sin segundo factor',
    );
    expect(screen.getByRole('link', { name: 'Ver su ficha de trabajador' })).toHaveAttribute(
      'href',
      '/personas/emp-ana',
    );
    const current = screen.getByRole('region', { name: 'Roles vigentes y programados' });
    await waitFor(() => {
      expect(within(current).getByRole('listitem')).toHaveTextContent(
        `RH · Centro Planta Norte · hasta el ${formatLocalDate('2027-03-31')}`,
      );
    });

    const table = await screen.findByRole('table', { name: 'Historial de roles de Ana López' });
    const rows = within(table).getAllByRole('row').slice(1);
    await waitFor(() => {
      expect(rows.map(cells)).toEqual([
        [
          'RH',
          'Centro Planta Norte',
          formatLocalDate('2026-01-05'),
          formatLocalDate('2027-03-31'),
          'Vigente',
          'Revocar',
        ],
        [
          'Admin. de dispositivos',
          'Toda la organización',
          formatLocalDate('2025-02-01'),
          'Sin fecha de término',
          `Revocado el ${formatLocalDate('2025-08-15')}`,
          '',
        ],
        [
          'Nómina',
          'Razón social Comercializadora del Pacífico',
          formatLocalDate('2024-01-01'),
          formatLocalDate('2024-12-31'),
          'Terminado',
          '',
        ],
      ]);
    });
    expect(requests(sent, '/api/v1/role-assignments')[0]?.search.get('userId')).toBe('user-ana');
    // Only an assignment in force or to come may be revoked.
    expect(screen.getAllByRole('button', { name: /^Revocar/ })).toHaveLength(1);
  });

  it('says that a person has no worker linked and has had no roles', async () => {
    renderRoles(`${ROLES}/user-beto`, admin);
    expect(await screen.findByRole('heading', { level: 1, name: 'Beto Ruiz' })).toBeVisible();
    expect(screen.getByText('Sin trabajador vinculado')).toBeVisible();
    expect(await screen.findByText('Esta persona no ha tenido roles.')).toBeVisible();
  });

  it('says that a person of another organization is not found', async () => {
    renderRoles(`${ROLES}/user-elsewhere`, admin);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Esta persona no pertenece a tu organización.',
    );
    expect(screen.getByRole('link', { name: 'Volver a roles y usuarios' })).toHaveAttribute(
      'href',
      ROLES,
    );
  });

  it('offers "Roles y usuarios" in the settings only to whoever manages the roles', async () => {
    renderRoles('/configuracion', admin);
    expect(await screen.findByRole('link', { name: /Roles y usuarios/ })).toHaveAttribute(
      'href',
      ROLES,
    );
  });

  it('does not offer "Roles y usuarios" in the settings to human resources', async () => {
    renderRoles('/configuracion', hr);
    expect(await screen.findByRole('link', { name: /Estructura/ })).toBeVisible();
    expect(screen.queryByRole('link', { name: /Roles y usuarios/ })).not.toBeInTheDocument();
  });

  it('shows no access to human resources without asking the API for the people', async () => {
    const { sent } = renderRoles(ROLES, hr);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeVisible();
    expect(requests(sent, '/api/v1/users')).toHaveLength(0);
    expect(requests(sent, '/api/v1/role-assignments')).toHaveLength(0);
  });
});

/** The day after a given ISO day. */
const dayAfter = (day: string, days = 1) => {
  const date = new Date(`${day}T12:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
};

describe('UX-098, assigning and revoking a role (RF-ADM-011)', () => {
  it('RF_ADM_011_assigns_a_role_with_its_scope_and_days_with_a_recent_authentication_and_its_Idempotency_Key', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoles(`${ROLES}/user-beto`, adminNow);

    expect(await screen.findByRole('heading', { level: 2, name: 'Asignar un rol' })).toBeVisible();
    await user.selectOptions(screen.getByLabelText(/^Rol\b/), 'RH');
    const scope = screen.getByLabelText(/^Alcance/);
    expect(
      within(scope)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual([
      'Elige una opción',
      'Toda la organización',
      'Una razón social',
      'Un centro de trabajo',
      'Un área',
      'Un equipo',
    ]);
    await user.selectOptions(scope, 'Un centro de trabajo');
    await user.selectOptions(
      screen.getByLabelText(/^Centro de trabajo/),
      await screen.findByRole('option', { name: 'Planta Norte' }),
    );
    // Only an active unit is offered.
    expect(screen.queryByRole('option', { name: 'Planta Sur' })).not.toBeInTheDocument();
    expect(screen.getByLabelText(/^Primer día/)).toHaveValue(rolesToday());
    await user.type(screen.getByLabelText(/^Último día/), '2027-06-30');
    await user.click(screen.getByRole('button', { name: 'Asignar rol' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Asignaste RH · Centro Planta Norte a Beto Ruiz.',
    );
    const [create] = requests(sent, '/api/v1/role-assignments', 'POST');
    expect(create?.body).toEqual({
      userId: 'user-beto',
      role: 'HrGeneralist',
      scopeType: 'WorkSite',
      scopeId: 'site-norte',
      validFrom: rolesToday(),
      validTo: '2027-06-30',
    });
    expect(create?.headers.get('Idempotency-Key')).toMatch(UUID);
    // The roles of the person are read again, so the chips and the history show the new one.
    await waitFor(() => {
      expect(requests(sent, '/api/v1/users/user-beto')).toHaveLength(2);
    });
    expect(screen.getByLabelText(/^Rol\b/)).toHaveValue('');
  });

  it('says from which day a role to come counts, and sends a role without a unit nor a last day as such', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoles(`${ROLES}/user-beto`, adminNow);
    const later = dayAfter(rolesToday(), 10);

    await user.selectOptions(await screen.findByLabelText(/^Rol\b/), 'Nómina');
    await user.selectOptions(screen.getByLabelText(/^Alcance/), 'Toda la organización');
    expect(screen.queryByLabelText(/^Razón social/)).not.toBeInTheDocument();
    await user.clear(screen.getByLabelText(/^Primer día/));
    await user.type(screen.getByLabelText(/^Primer día/), later);
    await user.click(screen.getByRole('button', { name: 'Asignar rol' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Asignaste Nómina · Toda la organización a Beto Ruiz desde el ${formatLocalDate(later)}.`,
    );
    expect(requests(sent, '/api/v1/role-assignments', 'POST')[0]?.body).toEqual({
      userId: 'user-beto',
      role: 'Payroll',
      scopeType: 'Tenant',
      scopeId: null,
      validFrom: later,
      validTo: null,
    });
  });

  it('offers only the scopes a role takes, and asks for the unit, a first day from today and a last day for the auditor', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoles(`${ROLES}/user-beto`, adminNow);

    await user.selectOptions(await screen.findByLabelText(/^Rol\b/), 'Administrador');
    expect(screen.getByLabelText(/^Alcance/)).toHaveValue('Tenant');
    await user.selectOptions(screen.getByLabelText(/^Rol\b/), 'Trabajador');
    expect(screen.getByLabelText(/^Alcance/)).toHaveValue('Self');

    await user.selectOptions(screen.getByLabelText(/^Rol\b/), 'Auditor');
    expect(
      within(screen.getByLabelText(/^Alcance/))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual([
      'Elige una opción',
      'Toda la organización',
      'Una razón social',
      'Un centro de trabajo',
    ]);
    expect(screen.getByLabelText(/^Alcance/)).toHaveValue('');
    expect(screen.getByText('El auditor siempre lleva un último día.')).toBeVisible();
    await user.selectOptions(screen.getByLabelText(/^Alcance/), 'Una razón social');
    await user.clear(screen.getByLabelText(/^Primer día/));
    await user.type(screen.getByLabelText(/^Primer día/), dayAfter(rolesToday(), -1));
    await user.click(screen.getByRole('button', { name: 'Asignar rol' }));

    const summary = await screen.findByRole('alert');
    expect(
      within(summary)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual([
      'Elige la unidad del alcance.',
      'El primer día es hoy o después.',
      'El auditor lleva un último día.',
    ]);

    await user.clear(screen.getByLabelText(/^Primer día/));
    await user.type(screen.getByLabelText(/^Primer día/), dayAfter(rolesToday(), 5));
    await user.type(screen.getByLabelText(/^Último día/), dayAfter(rolesToday(), 2));
    await user.click(screen.getByRole('button', { name: 'Asignar rol' }));
    expect(
      await screen.findByText('El último día no va antes del primero.', { selector: 'a' }),
    ).toBeVisible();
    expect(requests(sent, '/api/v1/role-assignments', 'POST')).toEqual([]);
  });

  it('asks to confirm the identity before changing a role, and comes back to the page', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderRoles(`${ROLES}/user-ana`, admin);

    expect(
      await screen.findByRole('heading', { name: 'Confirma tu identidad para cambiar roles' }),
    ).toBeVisible();
    expect(screen.queryByLabelText(/^Rol\b/)).not.toBeInTheDocument();
    await user.click(
      await screen.findByRole('button', { name: 'Revocar RH · Centro Planta Norte' }),
    );
    expect(screen.queryByRole('button', { name: 'Revocar rol' })).not.toBeInTheDocument();
    await user.click(
      screen.getAllByRole('button', { name: 'Confirmar mi identidad' })[0] ?? document.body,
    );

    expect(assign).toHaveBeenCalledWith(
      '/api/v1/bff/login?returnUrl=%2Fconfiguracion%2Froles%2Fuser-ana&reauthenticate=true',
    );
  });

  it('asks to confirm the identity again when the API says it expired, and wrote nothing', async () => {
    const user = userEvent.setup();
    renderRoles(`${ROLES}/user-beto`, adminNow, {
      assign: () => problem(401, 'ReauthenticationRequired'),
    });

    await user.selectOptions(await screen.findByLabelText(/^Rol\b/), 'Administrador');
    await user.click(screen.getByRole('button', { name: 'Asignar rol' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu confirmación de identidad venció antes de guardar, así que no se cambió nada.',
    );
    expect(screen.queryByLabelText(/^Rol\b/)).not.toBeInTheDocument();
  });

  it('says that another change is in course, that the days overlap or the person or unit is gone, and reads the roles again', async () => {
    const user = userEvent.setup();
    let answer = problem(409, 'RoleAssignmentsBusy');
    const { sent } = renderRoles(`${ROLES}/user-beto`, adminNow, { assign: () => answer });

    await user.selectOptions(await screen.findByLabelText(/^Rol\b/), 'Administrador');
    await user.click(screen.getByRole('button', { name: 'Asignar rol' }));
    expect(
      await screen.findByText(/Otro cambio de roles de tu organización está en curso/),
    ).toBeVisible();

    answer = problem(409, 'EffectiveDateConflict');
    await user.click(screen.getByRole('button', { name: 'Asignar rol' }));
    expect(
      await screen.findAllByText(
        /Esa persona ya tiene ese rol con ese alcance en alguno de esos días/,
      ),
    ).not.toHaveLength(0);
    await waitFor(() => {
      expect(requests(sent, '/api/v1/users/user-beto')).toHaveLength(2);
    });

    answer = problem(404, 'NotFound');
    await user.click(screen.getByRole('button', { name: 'Asignar rol' }));
    expect(await screen.findByText('No se puede asignar')).toBeVisible();
    await waitFor(() => {
      expect(requests(sent, '/api/v1/users/user-beto')).toHaveLength(3);
    });
  });

  it('offers no new role to a person who left the organization', async () => {
    renderRoles(`${ROLES}/user-dora`, adminNow);

    expect(await screen.findByRole('heading', { level: 1, name: 'Dora Gil' })).toBeVisible();
    expect(screen.queryByRole('heading', { name: 'Asignar un rol' })).not.toBeInTheDocument();
  });

  it('RF_ADM_011_revokes_a_role_after_confirming_it_and_keeps_it_in_the_history', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoles(`${ROLES}/user-ana`, adminNow);

    await user.click(
      await screen.findByRole('button', { name: 'Revocar RH · Centro Planta Norte' }),
    );
    const question = await screen.findByRole('heading', {
      name: '¿Revocar RH · Centro Planta Norte?',
    });
    expect(question).toHaveFocus();
    expect(
      screen.getByText(/Desde este momento el rol deja de dar acceso a Ana López/),
    ).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Revocar rol' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Revocaste RH · Centro Planta Norte de Ana López.',
    );
    const [revoke] = requests(sent, '/api/v1/role-assignments/r-ana/revoke', 'POST');
    expect(revoke?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(screen.queryByRole('heading', { name: /^¿Revocar/ })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(requests(sent, '/api/v1/role-assignments')).toHaveLength(2);
    });
  });

  it('assigns again with a new Idempotency-Key the same role that went through, after revoking it, so the API does not repeat its first answer', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoles(`${ROLES}/user-ana`, adminNow);
    const assign = async () => {
      await user.selectOptions(await screen.findByLabelText(/^Rol\b/), 'Nómina');
      await user.selectOptions(screen.getByLabelText(/^Alcance/), 'Toda la organización');
      await user.click(screen.getByRole('button', { name: 'Asignar rol' }));
      expect(await screen.findByRole('status')).toHaveTextContent(
        'Asignaste Nómina · Toda la organización a Ana López.',
      );
    };

    await assign();
    await user.click(screen.getByRole('button', { name: 'Revocar RH · Centro Planta Norte' }));
    await user.click(await screen.findByRole('button', { name: 'Revocar rol' }));
    expect(await screen.findByRole('status')).toHaveTextContent(
      'Revocaste RH · Centro Planta Norte de Ana López.',
    );
    await assign();

    const [first, second] = requests(sent, '/api/v1/role-assignments', 'POST');
    expect(second?.body).toEqual(first?.body);
    expect(first?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(second?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(second?.headers.get('Idempotency-Key')).not.toBe(first?.headers.get('Idempotency-Key'));
  });

  it('refuses to revoke a role already revoked or the last administrator, and reads the history again', async () => {
    const user = userEvent.setup();
    const adminRole = role(
      'r-adm',
      'user-ana',
      'TenantAdmin',
      'Tenant',
      null,
      '2025-01-01',
      null,
      'Active',
    );
    const { sent } = renderRoles(`${ROLES}/user-ana`, adminNow, {
      history: [...anaHistory, adminRole],
      revoke: () => problem(409, 'InvalidStateTransition'),
    });

    await user.click(
      await screen.findByRole('button', { name: 'Revocar RH · Centro Planta Norte' }),
    );
    await user.click(screen.getByRole('button', { name: 'Revocar rol' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No se puede revocar: ya está revocado o ya terminó.',
    );
    expect(screen.queryByRole('button', { name: 'Revocar rol' })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(requests(sent, '/api/v1/role-assignments')).toHaveLength(2);
    });

    await user.click(
      screen.getByRole('button', { name: 'Revocar Administrador · Toda la organización' }),
    );
    await user.click(screen.getByRole('button', { name: 'Revocar rol' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'puede ser el único administrador vigente y con acceso de tu organización',
    );
  });
});
