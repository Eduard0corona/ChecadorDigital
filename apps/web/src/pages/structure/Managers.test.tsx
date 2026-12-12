import type { EmployeeSummary, ManagerAssignmentView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { formatLocalDate } from '@jornada/ui-web';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { serverToday } from '../policies/group';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Organization.Manage') ? ['HR'] : ['Auditor'],
  permissions,
  permissionsOverOthers: permissions,
});
const auditor = tenantSession(['Organization.View']);
const hr = tenantSession(['Organization.View', 'Organization.Manage']);

const worker = (
  id: string,
  displayName: string,
  employeeNumber: string | null,
): EmployeeSummary => ({
  id,
  displayName,
  givenNames: displayName.split(' ')[0] ?? '',
  familyName: displayName.split(' ')[1] ?? '',
  secondFamilyName: null,
  employeeNumber,
  employerId: null,
  workSiteId: null,
  departmentId: null,
  position: null,
  usesKioskOnly: false,
  status: 'Active',
  invitation: null,
});

const ana = worker('emp-ana', 'Ana López', '0042');
const beto = worker('emp-beto', 'Beto Ruiz', null);
const carla = worker('emp-carla', 'Carla Díaz', null);

const assignment = (
  id: string,
  managerEmployeeId: string,
  managerDisplayName: string | null,
  validFrom: string,
  validTo: string | null = null,
) =>
  ({
    id,
    managerEmployeeId,
    managerDisplayName,
    validFrom,
    validTo,
  }) satisfies ManagerAssignmentView;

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

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', errors },
});

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/**
 * The app at a path against a fake API of the summaries of the workers and their direct managers: the reads answer what is stored; a change answers
 * the reply of `assign` or does what the API does (the manager in force ends the day before the new one starts).
 */
function renderManagers(
  path: string,
  session: ReturnType<typeof tenantSession>,
  options: {
    history?: Record<string, ManagerAssignmentView[]>;
    assign?: (employeeId: string, body: unknown) => Reply | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  const workers = [ana, beto, carla];
  const history: Record<string, ManagerAssignmentView[]> = { ...(options.history ?? {}) };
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

    if (parsed.pathname === '/api/v1/departments' && method === 'GET') {
      return reply({ status: 200, body: { items: [], nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/employees' && method === 'GET') {
      const search = parsed.searchParams.get('search') ?? '';
      const items = workers.filter((item) => item.displayName.startsWith(search));
      return reply({ status: 200, body: { items, nextCursor: null } });
    }

    const managerPath = /^\/api\/v1\/employees\/([^/]+)\/manager$/.exec(parsed.pathname);
    if (managerPath?.[1] !== undefined) {
      const employeeId = managerPath[1];
      const items = history[employeeId] ?? [];
      if (method === 'GET') {
        return reply({ status: 200, body: { items } });
      }

      const answer = options.assign?.(employeeId, body);
      if (answer !== undefined) {
        return reply(answer);
      }

      const draft = body as { managerEmployeeId: string; validFrom: string };
      const saved = assignment(
        `asg-${String(items.length + 1)}`,
        draft.managerEmployeeId,
        workers.find((item) => item.id === draft.managerEmployeeId)?.displayName ?? null,
        draft.validFrom,
      );
      history[employeeId] = [
        ...items.map((item) =>
          item.validTo === null ? { ...item, validTo: draft.validFrom } : item,
        ),
        saved,
      ];
      return reply({ status: 201, body: saved });
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const cells = (row: HTMLElement) =>
  within(row)
    .getAllByRole('cell')
    .map((cell) => cell.textContent);

const MANAGERS = '/configuracion/estructura/jefes';

/** Finds the worker by name with the first search of the page and picks them. */
async function pickWorker(user: ReturnType<typeof userEvent.setup>, name: string, search: string) {
  await user.type(await screen.findByRole('searchbox', { name: 'Buscar trabajador' }), search);
  const found = screen.getByRole('group', { name: 'Trabajadores encontrados' });
  await user.click(await within(found).findByRole('radio', { name }));
}

/** Finds the new manager by name with the search of the form and picks them. */
async function pickManager(user: ReturnType<typeof userEvent.setup>, name: string, search: string) {
  const box = await screen.findByRole('searchbox', { name: 'Buscar al nuevo jefe' });
  await user.clear(box);
  await user.type(box, search);
  const found = screen.getByRole('group', { name: 'Personas encontradas' });
  await user.click(await within(found).findByRole('radio', { name }));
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

describe('UX-094, the direct managers of a worker', () => {
  it('shows the manager in force with their first day and the managers before, and a manager out of scope without their name', async () => {
    const user = userEvent.setup();
    const { sent } = renderManagers(MANAGERS, hr, {
      history: {
        'emp-beto': [
          assignment('a1', 'emp-x', null, '2023-02-01', '2024-03-01'),
          assignment('a2', 'emp-ana', 'Ana López', '2024-03-01'),
        ],
      },
    });

    expect(await screen.findByRole('heading', { level: 2, name: 'Jefes directos' })).toBeVisible();
    await pickWorker(user, 'Beto Ruiz', 'Beto');

    expect(
      await screen.findByRole('heading', { name: 'Jefes directos de Beto Ruiz' }),
    ).toBeVisible();
    expect(
      await screen.findByText(
        `Su jefe directo es Ana López desde el ${formatLocalDate('2024-03-01')}.`,
      ),
    ).toBeVisible();
    expect(cells(screen.getByRole('row', { name: /Fuera de tu alcance/ }))).toEqual([
      'Fuera de tu alcance',
      formatLocalDate('2023-02-01'),
      formatLocalDate('2024-02-29'),
      'Terminada',
    ]);
    expect(cells(screen.getByRole('row', { name: /Ana López/ }))).toEqual([
      'Ana López',
      formatLocalDate('2024-03-01'),
      'Sin fin',
      'Vigente',
    ]);
    // The page reads only the summaries of the search and the managers of the worker, never one worker.
    expect(
      sent.some(
        (request) =>
          request.path.startsWith('/api/v1/employees/') && !request.path.endsWith('/manager'),
      ),
    ).toBe(false);
  });

  it('says that the requests of a worker without a direct manager go to HR', async () => {
    const user = userEvent.setup();
    renderManagers(MANAGERS, hr);

    await pickWorker(user, 'Carla Díaz', 'Carla');

    expect(
      await screen.findByText('No tiene jefe directo: sus solicitudes van a RH.'),
    ).toBeVisible();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('says that the manager in force is out of scope without naming them', async () => {
    const user = userEvent.setup();
    renderManagers(MANAGERS, hr, {
      history: { 'emp-carla': [assignment('a1', 'emp-x', null, '2024-05-02')] },
    });

    await pickWorker(user, 'Carla Díaz', 'Carla');

    expect(
      await screen.findByText(
        `Tiene un jefe directo fuera de tu alcance desde el ${formatLocalDate('2024-05-02')}.`,
      ),
    ).toBeVisible();
  });

  it('is a section of Estructura for whoever reads the workers', async () => {
    const user = userEvent.setup();
    const { router } = renderManagers('/configuracion/estructura/equipos', hr);

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de Estructura' });
    await user.click(await within(tabs).findByRole('link', { name: 'Jefes' }));

    expect(router.state.location.pathname).toBe(MANAGERS);
    expect(
      within(screen.getByRole('navigation', { name: 'Secciones de Estructura' })).getByRole(
        'link',
        { name: 'Jefes' },
      ),
    ).toHaveAttribute('aria-current', 'page');
  });

  it('is neither a section nor a page for whoever only reads the structure', async () => {
    renderManagers('/configuracion/estructura/equipos', auditor);

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de Estructura' });
    expect(within(tabs).getByRole('link', { name: 'Equipos' })).toBeVisible();
    expect(within(tabs).queryByRole('link', { name: 'Jefes' })).not.toBeInTheDocument();
  });

  it('never opens the managers to whoever only reads the structure', async () => {
    const { sent } = renderManagers(MANAGERS, auditor);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(sent.some((request) => request.path.endsWith('/manager'))).toBe(false);
  });
});

describe('UX-094, the change of the direct manager', () => {
  it('changes the manager from today with its Idempotency-Key, and the history shows the end of the one before', async () => {
    const user = userEvent.setup();
    const today = serverToday();
    const { sent } = renderManagers(MANAGERS, hr, {
      history: { 'emp-beto': [assignment('a1', 'emp-ana', 'Ana López', '2024-03-01')] },
    });

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    await screen.findByText(
      `Su jefe directo es Ana López desde el ${formatLocalDate('2024-03-01')}.`,
    );
    expect(screen.getByLabelText(/^Primer día con el nuevo jefe/)).toHaveValue(today);
    await pickManager(user, 'Carla Díaz', 'Carla');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Desde el ${formatLocalDate(today)}, Carla Díaz es jefe directo de Beto Ruiz.`,
    );
    const [change] = requests(sent, 'POST', '/api/v1/employees/emp-beto/manager');
    expect(change?.body).toEqual({ managerEmployeeId: 'emp-carla', validFrom: today });
    expect(change?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(
      await screen.findByText(`Su jefe directo es Carla Díaz desde el ${formatLocalDate(today)}.`),
    ).toBeVisible();
    await waitFor(() => {
      expect(cells(screen.getByRole('row', { name: /Ana López/ }))[3]).toBe('Terminada');
    });
  });

  it('sends a retry with the same key, and another change with another', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent } = renderManagers(MANAGERS, hr, {
      assign: () => (++calls === 1 ? problem(503, 'Unavailable') : undefined),
    });

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    await pickManager(user, 'Carla Díaz', 'Carla');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));
    expect(await screen.findByRole('heading', { name: 'Algo salió mal' })).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));
    expect(await screen.findByRole('status')).toHaveTextContent('Carla Díaz es jefe directo');

    const changes = requests(sent, 'POST', '/api/v1/employees/emp-beto/manager');
    expect(changes).toHaveLength(2);
    expect(changes[1]?.headers.get('Idempotency-Key')).toBe(
      changes[0]?.headers.get('Idempotency-Key'),
    );

    await pickManager(user, 'Ana López, número 0042', 'Ana');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));
    await waitFor(() => {
      expect(requests(sent, 'POST', '/api/v1/employees/emp-beto/manager')).toHaveLength(3);
    });
    const third = requests(sent, 'POST', '/api/v1/employees/emp-beto/manager')[2];
    expect(third?.headers.get('Idempotency-Key')).not.toBe(
      changes[0]?.headers.get('Idempotency-Key'),
    );
  });

  it('RF_ADM_009_CA1_refuses_as_manager_of_a_worker_someone_the_worker_already_manages_and_says_why', async () => {
    const user = userEvent.setup();
    // Beto is the manager of Ana: making Ana the manager of Beto would close a cycle, and the API refuses it (07: 422 ManagerCycleDetected).
    const { sent } = renderManagers(MANAGERS, hr, {
      history: { 'emp-ana': [assignment('a1', 'emp-beto', 'Beto Ruiz', '2024-01-02')] },
      assign: (employeeId, body) =>
        employeeId === 'emp-beto' &&
        (body as { managerEmployeeId: string }).managerEmployeeId === 'emp-ana'
          ? problem(422, 'ManagerCycleDetected')
          : undefined,
    });

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    await pickManager(user, 'Ana López, número 0042', 'Ana');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));

    const message =
      'No se puede: Beto Ruiz ya es jefe de Ana López, número 0042, directo o en la cadena de jefes.';
    expect((await screen.findAllByText(message)).length).toBeGreaterThan(0);
    expect(screen.queryByRole('status')).not.toBeInTheDocument();
    expect(requests(sent, 'POST', '/api/v1/employees/emp-beto/manager')).toHaveLength(1);
    expect(screen.getByText('No tiene jefe directo: sus solicitudes van a RH.')).toBeVisible();
  });

  it('refuses the worker as their own manager without sending anything', async () => {
    const user = userEvent.setup();
    const { sent } = renderManagers(MANAGERS, hr);

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    await pickManager(user, 'Beto Ruiz', 'Beto');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));

    const summary = await screen.findByRole('alert');
    expect(within(summary).getByRole('link')).toHaveTextContent(
      'Nadie es su propio jefe directo: elige a otra persona.',
    );
    expect(requests(sent, 'POST', '/api/v1/employees/emp-beto/manager')).toEqual([]);
  });

  it('refuses the manager in force without sending anything', async () => {
    const user = userEvent.setup();
    const { sent } = renderManagers(MANAGERS, hr, {
      history: { 'emp-beto': [assignment('a1', 'emp-carla', 'Carla Díaz', '2024-03-01')] },
    });

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    await pickManager(user, 'Carla Díaz', 'Carla');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));

    const summary = await screen.findByRole('alert');
    expect(within(summary).getByRole('link')).toHaveTextContent(
      'Esa persona ya es su jefe directo.',
    );
    expect(requests(sent, 'POST', '/api/v1/employees/emp-beto/manager')).toEqual([]);
  });

  it('refuses a manager without a search and a day after today without sending anything', async () => {
    const user = userEvent.setup();
    const { sent } = renderManagers(MANAGERS, hr);

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    const day = await screen.findByLabelText(/^Primer día con el nuevo jefe/);
    fireEvent.change(day, { target: { value: '2999-01-01' } });
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));

    const summary = await screen.findByRole('alert');
    expect(
      within(summary)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual([
      'Elige al nuevo jefe de la búsqueda.',
      'Elige el primer día con el nuevo jefe, hoy o antes.',
    ]);
    expect(requests(sent, 'POST', '/api/v1/employees/emp-beto/manager')).toEqual([]);
  });

  it('says why the API refuses the day', async () => {
    const user = userEvent.setup();
    renderManagers(MANAGERS, hr, {
      assign: () => problem(409, 'EffectiveDateConflict'),
    });

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    await pickManager(user, 'Carla Díaz', 'Carla');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));

    expect(
      (
        await screen.findAllByText(
          'Ese día no es posible: el cambio va hoy o antes, después del primer día del jefe vigente, y en un día en que los dos trabajan sin interrupción.',
        )
      ).length,
    ).toBeGreaterThan(0);
  });

  it('asks to try again while another change of managers is in progress', async () => {
    const user = userEvent.setup();
    renderManagers(MANAGERS, hr, { assign: () => problem(409, 'ManagerTreeBusy') });

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    await pickManager(user, 'Carla Díaz', 'Carla');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Otro cambio de jefes está en curso. Intenta de nuevo en unos segundos.',
    );
  });

  it('says that the worker or the manager is out of scope', async () => {
    const user = userEvent.setup();
    renderManagers(MANAGERS, hr, { assign: () => problem(403, 'Forbidden') });

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    await pickManager(user, 'Carla Díaz', 'Carla');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));

    expect(await screen.findByRole('heading', { name: 'Fuera de tu alcance' })).toBeVisible();
    expect(screen.getByText('El trabajador o el jefe están fuera de tu alcance.')).toBeVisible();
  });

  it('reads the history again after a refusal of a state that changed, and says no cause for sure', async () => {
    const user = userEvent.setup();
    // Another person assigns Carla to Beto while this page still shows him without a manager: the API refuses the same assignment.
    const betoHistory: ManagerAssignmentView[] = [];
    const today = serverToday();
    const { sent } = renderManagers(MANAGERS, hr, {
      history: { 'emp-beto': betoHistory },
      assign: () => {
        betoHistory.push(assignment('asg-other', 'emp-carla', 'Carla Díaz', today));
        return problem(409, 'InvalidStateTransition');
      },
    });

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    expect(
      await screen.findByText('No tiene jefe directo: sus solicitudes van a RH.'),
    ).toBeVisible();
    await pickManager(user, 'Carla Díaz', 'Carla');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));

    expect(await screen.findByRole('heading', { name: 'No se puede cambiar' })).toBeVisible();
    expect(
      screen.getByText(
        'Alguien más pudo cambiar su jefe, o el trabajador o el jefe pudo darse de baja. Revisa el historial actualizado.',
      ),
    ).toBeVisible();
    expect(screen.queryByText(/dado de baja/)).not.toBeInTheDocument();
    expect(await screen.findByRole('row', { name: /Carla Díaz/ })).toBeVisible();
    expect(cells(screen.getByRole('row', { name: /Carla Díaz/ }))).toContain('Vigente');
    expect(requests(sent, 'GET', '/api/v1/employees/emp-beto/manager')).toHaveLength(2);
  });

  it('reads the history again after a cycle or a day that the history refuses', async () => {
    const user = userEvent.setup();
    let code = 'ManagerCycleDetected';
    const { sent } = renderManagers(MANAGERS, hr, {
      assign: () => problem(code === 'ManagerCycleDetected' ? 422 : 409, code),
    });

    await pickWorker(user, 'Beto Ruiz', 'Beto');
    await pickManager(user, 'Carla Díaz', 'Carla');
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));
    await screen.findAllByText(/ya es jefe de/);
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/employees/emp-beto/manager')).toHaveLength(2);
    });

    code = 'EffectiveDateConflict';
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));
    await screen.findAllByText(/Ese día no es posible/);
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/employees/emp-beto/manager')).toHaveLength(3);
    });

    code = 'ManagerTreeBusy';
    await user.click(screen.getByRole('button', { name: 'Cambiar jefe' }));
    await screen.findByText(/Otro cambio de jefes está en curso/);
    expect(requests(sent, 'GET', '/api/v1/employees/emp-beto/manager')).toHaveLength(3);
  });
});
