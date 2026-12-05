import type { RoleAssignmentView, UserView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { formatLocalDate } from '@jornada/ui-web';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (roles: string[], permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles,
  permissions,
  permissionsOverOthers: permissions,
});
const admin = tenantSession(['ADM'], ['Role.Manage', 'Organization.View', 'Organization.Manage']);
const hr = tenantSession(['HR'], ['Organization.View', 'Organization.Manage']);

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

/**
 * The app at a path against a fake API of the people of the tenant, their roles and the units of the scopes. `/users` filters by `status` and by the
 * start of a word of the name, and gives two people a page when `paged`. The work sites answer 500 while `sites.down`.
 */
function renderRoles(
  path: string,
  session: ReturnType<typeof tenantSession>,
  options: { paged?: boolean; sites?: { down: boolean } } = {},
) {
  const sent: Sent[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    sent.push({ method, path: parsed.pathname, search: parsed.searchParams });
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
        return list([{ id: 'employer-pacifico', legalName: 'Comercializadora del Pacífico' }]);
      case '/api/v1/work-sites':
        if (options.sites?.down === true) {
          return reply(problem(500, 'InternalError'));
        }

        return list([{ id: 'site-norte', name: 'Planta Norte' }]);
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
        return list(parsed.searchParams.get('userId') === 'user-ana' ? anaHistory : []);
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

const requests = (sent: Sent[], path: string) => sent.filter((request) => request.path === path);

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
        ],
        [
          'Admin. de dispositivos',
          'Toda la organización',
          formatLocalDate('2025-02-01'),
          'Sin fecha de término',
          `Revocado el ${formatLocalDate('2025-08-15')}`,
        ],
        [
          'Nómina',
          'Razón social Comercializadora del Pacífico',
          formatLocalDate('2024-01-01'),
          formatLocalDate('2024-12-31'),
          'Terminado',
        ],
      ]);
    });
    expect(requests(sent, '/api/v1/role-assignments')[0]?.search.get('userId')).toBe('user-ana');
    expect(screen.queryByRole('button', { name: /Asignar|Revocar/ })).not.toBeInTheDocument();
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
