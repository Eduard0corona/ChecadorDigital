import type { EmployeeSummary, TeamMemberView, TeamView } from '@jornada/api-client';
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

const team = (
  id: string,
  name: string,
  leaderEmployeeId: string | null,
  status = 'Active',
): TeamView => ({ id, name, leaderEmployeeId, status, etag: `"etag-${id}"` });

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

/** The teams of the tests, by name: Calidad without a leader, and Soporte led by Ana. */
const teams = () => [team('cal', 'Calidad', null), team('sop', 'Soporte', 'emp-ana')];

const member = (employeeId: string, displayName: string, validTo: string | null = null) =>
  ({ employeeId, displayName, validFrom: '2020-01-01', validTo }) satisfies TeamMemberView;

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
 * The app at a path against a fake API of teams, their members and the summaries of the workers: the reads answer what is stored; the writes answer
 * the reply of `options` or do what the API does.
 */
function renderTeams(
  path: string,
  session: ReturnType<typeof tenantSession>,
  stored: TeamView[],
  options: {
    workers?: EmployeeSummary[];
    members?: TeamMemberView[];
    save?: (method: string, body: unknown) => Reply | undefined;
    add?: (body: unknown) => Reply | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  const members = [...(options.members ?? [])];
  const workers = options.workers ?? [ana, beto];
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
    const notFound = () => reply(problem(404, 'NotFound'));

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

    if (parsed.pathname === '/api/v1/teams' && method === 'GET') {
      return reply({ status: 200, body: { items: stored, nextCursor: null } });
    }

    const teamPath = /^\/api\/v1\/teams\/([^/]+)(\/.*)?$/.exec(parsed.pathname);
    const found = teamPath === null ? -1 : stored.findIndex((item) => item.id === teamPath[1]);
    const existing = stored[found];

    if (
      (parsed.pathname === '/api/v1/teams' && method === 'POST') ||
      (teamPath !== null && teamPath[2] === undefined && method === 'PUT')
    ) {
      const answer = options.save?.(method, body);
      if (answer !== undefined) {
        return reply(answer);
      }

      const draft = body as { name: string; leaderEmployeeId?: string | null };
      if (method === 'POST') {
        const created = team('nuevo', draft.name, draft.leaderEmployeeId ?? null);
        stored.push(created);
        return reply({ status: 201, body: created });
      }

      if (existing === undefined) {
        return notFound();
      }

      const saved = {
        ...existing,
        name: draft.name,
        leaderEmployeeId: draft.leaderEmployeeId ?? null,
        etag: '"etag-2"',
      };
      stored[found] = saved;
      return reply({ status: 200, body: saved });
    }

    if (teamPath === null || existing === undefined) {
      return notFound();
    }

    const rest = teamPath[2] ?? '';
    if (rest === '' && method === 'GET') {
      return reply({ status: 200, body: existing });
    }

    if (rest === '/members' && method === 'GET') {
      return reply({ status: 200, body: { items: members, nextCursor: null } });
    }

    if (rest === '/members' && method === 'POST') {
      const answer = options.add?.(body);
      if (answer !== undefined) {
        return reply(answer);
      }

      const draft = body as { employeeId: string; validFrom: string };
      const added = {
        employeeId: draft.employeeId,
        displayName: workers.find((item) => item.id === draft.employeeId)?.displayName ?? '',
        validFrom: draft.validFrom,
        validTo: null,
      };
      members.push(added);
      return reply({ status: 201, body: added });
    }

    const end = /^\/members\/([^/]+)\/end$/.exec(rest);
    if (end !== null && method === 'POST') {
      const index = members.findIndex(
        (item) => item.employeeId === end[1] && item.validTo === null,
      );
      const open = members[index];
      if (open === undefined) {
        return reply(problem(409, 'InvalidStateTransition'));
      }

      const ended = { ...open, validTo: (body as { validTo: string }).validTo };
      members[index] = ended;
      return reply({ status: 200, body: ended });
    }

    return notFound();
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

const TEAMS = '/configuracion/estructura/equipos';
const MEMBERS = `${TEAMS}/sop/miembros`;

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-094, the teams of the structure', () => {
  it('RF_ADM_005_lists_each_team_with_its_leader_and_its_state_and_without_the_writes_or_the_names_of_workers_to_whoever_only_reads_them', async () => {
    const { sent } = renderTeams(TEAMS, auditor, [
      ...teams(),
      team('arc', 'Archivo', null, 'Inactive'),
    ]);

    expect(cells(await screen.findByRole('row', { name: /Calidad/ }))).toEqual([
      'Calidad',
      'Sin responsable',
      'Activo',
    ]);
    // Reading the workers asks for Organization.Manage: the auditor learns only that the team has a leader.
    expect(cells(screen.getByRole('row', { name: /Soporte/ }))).toEqual([
      'Soporte',
      'Asignado',
      'Activo',
    ]);
    expect(cells(screen.getByRole('row', { name: /Archivo/ }))).toEqual([
      'Archivo',
      'Sin responsable',
      'Inactivo',
    ]);
    expect(screen.queryByRole('link', { name: 'Nuevo equipo' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /^Editar|^Miembros/ })).not.toBeInTheDocument();
    expect(requests(sent, 'GET', '/api/v1/employees')).toEqual([]);
  });

  it('names the leader of each team to whoever manages the organization, and offers its members and its form', async () => {
    renderTeams(TEAMS, hr, teams());

    await waitFor(() => {
      expect(cells(screen.getByRole('row', { name: /Soporte/ }))).toEqual([
        'Soporte',
        'Ana López',
        'Activo',
        'MiembrosEditar',
      ]);
    });
    expect(screen.getByRole('link', { name: 'Miembros de Soporte' })).toHaveAttribute(
      'href',
      MEMBERS,
    );
    expect(screen.getByRole('link', { name: 'Editar Soporte' })).toHaveAttribute(
      'href',
      `${TEAMS}/sop/editar`,
    );
    expect(screen.getByRole('link', { name: 'Nuevo equipo' })).toHaveAttribute(
      'href',
      `${TEAMS}/nuevo`,
    );
  });

  it('is a section of Estructura next to the departments', async () => {
    const user = userEvent.setup();
    const { router } = renderTeams('/configuracion/estructura', auditor, teams());

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de Estructura' });
    expect(within(tabs).getByRole('link', { name: 'Áreas' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    await user.click(within(tabs).getByRole('link', { name: 'Equipos' }));

    expect(router.state.location.pathname).toBe(TEAMS);
    expect(await screen.findByRole('heading', { level: 2, name: 'Equipos' })).toBeVisible();
    expect(
      within(screen.getByRole('navigation', { name: 'Secciones de Estructura' })).getByRole(
        'link',
        { name: 'Equipos' },
      ),
    ).toHaveAttribute('aria-current', 'page');
  });

  it('says that there are no teams yet', async () => {
    renderTeams(TEAMS, hr, []);

    expect(await screen.findByText('Aún no hay equipos')).toBeVisible();
  });

  it('never opens the form of a team to whoever only reads them', async () => {
    renderTeams(`${TEAMS}/nuevo`, auditor, teams());

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });
});

describe('UX-094, the form of a team', () => {
  it('RF_ADM_005_creates_a_team_with_a_leader_found_by_name_with_its_Idempotency_Key', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderTeams(TEAMS, hr, teams());

    await user.click(await screen.findByRole('link', { name: 'Nuevo equipo' }));
    expect(await screen.findByRole('heading', { name: 'Nuevo equipo' })).toBeVisible();
    expect(screen.getByRole('radio', { name: 'Sin responsable' })).toBeChecked();
    await user.type(screen.getByLabelText(/^Nombre/), 'Ventas norte');
    await user.type(screen.getByRole('searchbox', { name: 'Buscar trabajador' }), 'Beto');
    await user.click(await screen.findByRole('radio', { name: 'Beto Ruiz' }));
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Se agregó el equipo Ventas norte.',
    );
    expect(router.state.location.pathname).toBe(TEAMS);
    const [create] = requests(sent, 'POST', '/api/v1/teams');
    expect(create?.body).toEqual({ name: 'Ventas norte', leaderEmployeeId: 'emp-beto' });
    expect(create?.headers.get('Idempotency-Key')).toMatch(UUID);
    // The search reads only the summaries of the active workers, never one worker.
    const searches = requests(sent, 'GET', '/api/v1/employees').filter((request) =>
      request.search.has('search'),
    );
    expect(searches.at(-1)?.search.get('status')).toBe('Active');
    expect(sent.some((request) => request.path.startsWith('/api/v1/employees/'))).toBe(false);
  });

  it('creates a team without a leader', async () => {
    const user = userEvent.setup();
    const { sent } = renderTeams(`${TEAMS}/nuevo`, hr, teams());

    await user.type(await screen.findByLabelText(/^Nombre/), 'Mantenimiento');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Se agregó el equipo Mantenimiento.',
    );
    expect(requests(sent, 'POST', '/api/v1/teams')[0]?.body).toEqual({
      name: 'Mantenimiento',
      leaderEmployeeId: null,
    });
  });

  it('sends nothing without a name', async () => {
    const user = userEvent.setup();
    const { sent } = renderTeams(`${TEAMS}/nuevo`, hr, teams());

    await user.click(await screen.findByRole('button', { name: 'Guardar' }));

    const summary = await screen.findByRole('alert');
    expect(within(summary).getByRole('link')).toHaveTextContent(
      'Escribe el nombre del equipo (hasta 200 caracteres).',
    );
    expect(requests(sent, 'POST', '/api/v1/teams')).toEqual([]);
  });

  it('keeps the leader it has when only the name changes, on the version it read', async () => {
    const user = userEvent.setup();
    const { sent } = renderTeams(`${TEAMS}/sop/editar`, hr, teams());

    expect(await screen.findByRole('heading', { name: 'Editar Soporte' })).toBeVisible();
    expect(
      await screen.findByRole('radio', { name: 'Ana López, responsable actual' }),
    ).toBeChecked();
    await user.clear(screen.getByLabelText(/^Nombre/));
    await user.type(screen.getByLabelText(/^Nombre/), 'Soporte técnico');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Se guardaron los cambios de Soporte técnico.',
    );
    const [update] = requests(sent, 'PUT', '/api/v1/teams/sop');
    expect(update?.body).toEqual({ name: 'Soporte técnico', leaderEmployeeId: 'emp-ana' });
    expect(update?.headers.get('If-Match')).toBe('"etag-sop"');
  });

  it('leaves a team without a leader', async () => {
    const user = userEvent.setup();
    const { sent } = renderTeams(`${TEAMS}/sop/editar`, hr, teams());

    await user.click(await screen.findByRole('radio', { name: 'Sin responsable' }));
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Se guardaron los cambios de Soporte.',
    );
    expect(requests(sent, 'PUT', '/api/v1/teams/sop')[0]?.body).toEqual({
      name: 'Soporte',
      leaderEmployeeId: null,
    });
  });

  it('says that a new leader is terminated, or no longer exists, on the field of the leader', async () => {
    const user = userEvent.setup();
    let answer = problem(409, 'InvalidStateTransition');
    renderTeams(`${TEAMS}/cal/editar`, hr, teams(), { save: () => answer });

    await user.type(await screen.findByRole('searchbox', { name: 'Buscar trabajador' }), 'Beto');
    await user.click(await screen.findByRole('radio', { name: 'Beto Ruiz' }));
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText('La persona elegida está dada de baja: elige a alguien activo.'),
    ).not.toHaveLength(0);

    answer = problem(404, 'NotFound');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText('La persona elegida ya no existe: elige a otra.'),
    ).not.toHaveLength(0);
  });

  it('says that someone changed the team meanwhile, and reads it again', async () => {
    const user = userEvent.setup();
    const stored = teams();
    const { sent } = renderTeams(`${TEAMS}/cal/editar`, hr, stored, {
      save: () => problem(412, 'PreconditionFailed'),
    });

    await user.click(await screen.findByRole('button', { name: 'Guardar' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Alguien cambió este equipo mientras lo editabas.',
    );
    stored[0] = { ...team('cal', 'Calidad total', null), etag: '"etag-3"' };
    await user.click(screen.getByRole('button', { name: 'Volver a cargar' }));

    expect(await screen.findByRole('heading', { name: 'Editar Calidad total' })).toBeVisible();
    expect(screen.getByLabelText(/^Nombre/)).toHaveValue('Calidad total');
    expect(requests(sent, 'GET', '/api/v1/teams/cal')).toHaveLength(2);
  });

  it('says that a team is out of the scope of the person when the API answers 403', async () => {
    const user = userEvent.setup();
    renderTeams(`${TEAMS}/nuevo`, hr, teams(), { save: () => problem(403, 'Forbidden') });

    await user.type(await screen.findByLabelText(/^Nombre/), 'Planta');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByText('Fuera de tu alcance')).toBeVisible();
    expect(
      screen.getByText(/Crear un equipo pide alcance sobre toda la organización/),
    ).toBeVisible();
  });
});

describe('UX-094, the members of a team (D38)', () => {
  it('opens from the list of teams and shows each membership with its days and its state', async () => {
    const user = userEvent.setup();
    const { router } = renderTeams(TEAMS, hr, teams(), {
      members: [member('emp-ana', 'Ana López'), member('emp-beto', 'Beto Ruiz', '2021-04-01')],
    });

    await user.click(await screen.findByRole('link', { name: 'Miembros de Soporte' }));
    expect(router.state.location.pathname).toBe(MEMBERS);

    expect(await screen.findByRole('heading', { name: 'Miembros de Soporte' })).toBeVisible();
    expect(cells(await screen.findByRole('row', { name: /Ana López/ }))).toEqual([
      'Ana López',
      '01/01/2020',
      'Sin fin',
      'Vigente',
      'Terminar',
    ]);
    expect(cells(screen.getByRole('row', { name: /Beto Ruiz/ }))).toEqual([
      'Beto Ruiz',
      '01/01/2020',
      '31/03/2021',
      'Terminada',
      '',
    ]);
  });

  it('never shows the members to whoever only reads the structure (07: Organization.Manage)', async () => {
    const { sent } = renderTeams(MEMBERS, auditor, teams());

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(requests(sent, 'GET', '/api/v1/teams/sop/members')).toEqual([]);
  });

  it('does not offer adding a worker to an inactive team', async () => {
    renderTeams(`${TEAMS}/arc/miembros`, hr, [team('arc', 'Archivo', null, 'Inactive')]);

    expect(
      await screen.findByText('El equipo está inactivo: nadie nuevo entra a él.'),
    ).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Agregar trabajador' })).not.toBeInTheDocument();
  });

  it('adds a worker found by name from today, with its Idempotency-Key, and says so in the list', async () => {
    const user = userEvent.setup();
    const today = serverToday();
    const { sent, router } = renderTeams(MEMBERS, hr, teams());

    await user.click(await screen.findByRole('link', { name: 'Agregar trabajador' }));
    expect(
      await screen.findByRole('heading', { name: 'Agregar un trabajador a Soporte' }),
    ).toBeVisible();
    expect(screen.getByLabelText(/^Primer día en el equipo/)).toHaveValue(today);
    await user.type(screen.getByRole('searchbox', { name: 'Buscar trabajador' }), 'Ana');
    await user.click(await screen.findByRole('radio', { name: 'Ana López, número 0042' }));
    await user.click(screen.getByRole('button', { name: 'Agregar al equipo' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Agregaste a Ana López desde el ${formatLocalDate(today)}.`,
    );
    expect(router.state.location.pathname).toBe(MEMBERS);
    const [add] = requests(sent, 'POST', '/api/v1/teams/sop/members');
    expect(add?.body).toEqual({ employeeId: 'emp-ana', validFrom: today });
    expect(add?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(await screen.findByRole('row', { name: /Ana López/ })).toBeVisible();
  });

  it('puts a first day the worker was not working on its field, and an inactive team in words', async () => {
    const user = userEvent.setup();
    let answer = problem(409, 'EffectiveDateConflict');
    renderTeams(`${MEMBERS}/nuevo`, hr, teams(), { add: () => answer });

    await user.type(await screen.findByRole('searchbox', { name: 'Buscar trabajador' }), 'Ana');
    await user.click(await screen.findByRole('radio', { name: 'Ana López, número 0042' }));
    await user.click(screen.getByRole('button', { name: 'Agregar al equipo' }));
    expect(
      await screen.findAllByText(/^Ese día no es posible: el trabajador debe estar trabajando/),
    ).not.toHaveLength(0);

    answer = problem(409, 'ReferenceInactive');
    await user.click(screen.getByRole('button', { name: 'Agregar al equipo' }));
    expect(await screen.findByText('Equipo inactivo')).toBeVisible();
  });

  it('ends a membership in force on its last day: the API receives the first day out', async () => {
    const user = userEvent.setup();
    const { sent } = renderTeams(MEMBERS, hr, teams(), {
      members: [member('emp-ana', 'Ana López')],
    });

    await user.click(
      await screen.findByRole('link', { name: 'Terminar la membresía de Ana López' }),
    );
    expect(await screen.findByText('Ana López está en Soporte desde el 01/01/2020.')).toBeVisible();
    fireEvent.change(screen.getByLabelText(/^Último día en el equipo/), {
      target: { value: '2021-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar membresía' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Ana López sale del equipo después del 31/03/2021.',
    );
    const [end] = requests(sent, 'POST', '/api/v1/teams/sop/members/emp-ana/end');
    expect(end?.body).toEqual({ validTo: '2021-04-01' });
    expect(end?.headers.get('Idempotency-Key')).toMatch(UUID);
    await waitFor(() => {
      expect(cells(screen.getByRole('row', { name: /Ana López/ }))).toEqual([
        'Ana López',
        '01/01/2020',
        '31/03/2021',
        'Terminada',
        '',
      ]);
    });
  });

  it('says when the worker has no membership in force in the team', async () => {
    renderTeams(`${MEMBERS}/emp-beto/terminar`, hr, teams(), {
      members: [member('emp-beto', 'Beto Ruiz', '2021-04-01')],
    });

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Este trabajador no tiene una membresía vigente en el equipo.',
    );
  });
});
