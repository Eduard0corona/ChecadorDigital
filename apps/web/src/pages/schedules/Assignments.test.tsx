import {
  getScheduleAssignmentsListQueryKey,
  type ScheduleAssignmentDraft,
  type ScheduleAssignmentEnd,
  type ScheduleAssignmentView,
  type WorkScheduleSummary,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, type InitialEntry } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { pagesClientOf } from '../../app/protectedCache';
import { lastDayOf } from './AssignmentsPage';

/** A session of the tenant with the permissions given, over the whole tenant. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Policy.Manage') ? ['TenantAdmin'] : ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const manager = tenantSession([
  'Policy.View',
  'Policy.Manage',
  'Organization.View',
  'Organization.Manage',
]);
const reader = tenantSession(['Policy.View', 'Organization.View']);
/** Manages the policies and reads the structure, but not the workers (their list needs Organization.Manage). */
const withoutWorkers = tenantSession(['Policy.View', 'Policy.Manage', 'Organization.View']);

const schedule = (id: string, code: string, status = 'Active'): WorkScheduleSummary => ({
  id,
  code,
  name: `Horario ${code}`,
  kind: 'Fixed',
  status,
  lastVersion: {
    id: `${id}-v1`,
    versionNumber: 1,
    validFrom: '2027-01-04',
    validTo: null,
    definition: { days: {} },
    scheduledWorkdayType: 'Day',
    weeklyScheduledMinutes: 2400,
    dailyScheduledMinutes: {},
    warnings: [],
    warningsAcceptedBy: null,
  },
});

const assignment = (
  id: string,
  overrides: Partial<ScheduleAssignmentView> = {},
): ScheduleAssignmentView => ({
  id,
  targetType: 'Tenant',
  targetId: null,
  workScheduleId: 's-office',
  shiftRotationId: null,
  crewCode: null,
  validFrom: '2027-01-04',
  validTo: null,
  ...overrides,
});

interface Named {
  id: string;
  status: string;
  name?: string;
  legalName?: string;
  displayName?: string;
  employeeNumber?: string | null;
}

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

/** An answer that never arrives (no connection), as `fetch` fails then. */
const LOST = 'lost';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

interface Api {
  schedules?: WorkScheduleSummary[];
  assignments?: ScheduleAssignmentView[];
  employers?: Named[];
  workSites?: Named[];
  teams?: Named[];
  policyGroups?: Named[];
  employees?: Named[];
  /** The size of the pages of the lists of Organization; the API's `limit` when it is not given. */
  organizationPageSize?: number;
  /** The size of the pages of the assignments. */
  assignmentPageSize?: number;
  /** The size of the pages of the templates. */
  schedulePageSize?: number;
  /** An answer in place of a page of a list (its path and its cursor), as a failure on a page after the first. */
  fail?: (path: string, cursor: string | null) => Reply | undefined;
  /** The answer to a new assignment; `store` keeps it as the API would (saved, its answer lost). Without an answer, a 201 with it stored. */
  create?: (draft: ScheduleAssignmentDraft, store: () => void) => Reply | typeof LOST | undefined;
  /** The answer to an end; `apply` ends it as the API would (done, its answer lost). Without an answer, a 200 with it ended. */
  end?: (
    id: string,
    body: ScheduleAssignmentEnd,
    apply: () => void,
  ) => Reply | typeof LOST | undefined;
}

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', errors },
});

/**
 * The app at a path against a fake API: the lists answer by pages (the cursor is the index of the next item) and filter by `status`; the workers are
 * searched by the start of their name or their whole number; a new assignment or an end change what the list answers next. One sent again with the key
 * of one already done gets the answer of that key without doing anything, as `IdempotencyKeyMiddleware` (07 §1.4).
 */
function renderAssignments(
  entry: InitialEntry,
  session: ReturnType<typeof tenantSession>,
  api: Api = {},
) {
  const sent: Sent[] = [];
  const stored = [...(api.assignments ?? [])];
  /** The answer of each key whose operation was done. */
  const replays = new Map<string, Reply>();
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    const headers = new Headers(init.headers);
    sent.push({
      method,
      path: parsed.pathname,
      search: parsed.searchParams,
      body,
      headers,
    });
    const reply = (answer: Reply) => {
      const json = answer.body === undefined ? null : JSON.stringify(answer.body);
      return Promise.resolve(
        new Response(json, {
          status: answer.status,
          headers: {
            ...(json === null
              ? {}
              : {
                  'content-type':
                    answer.status < 400 ? 'application/json' : 'application/problem+json',
                }),
            ...answer.headers,
          },
        }),
      );
    };
    const page = (items: readonly unknown[], size: number | undefined) => {
      const limit = size ?? Number(parsed.searchParams.get('limit') ?? '50');
      const start = Number(parsed.searchParams.get('cursor') ?? '0');
      const end = start + limit;
      return reply({
        status: 200,
        body: {
          items: items.slice(start, end),
          nextCursor: end < items.length ? String(end) : null,
        },
      });
    };
    const byStatus = (items: Named[] = []) => {
      const status = parsed.searchParams.get('status');
      return status === null ? items : items.filter((item) => item.status === status);
    };

    const failure =
      method === 'GET' ? api.fail?.(parsed.pathname, parsed.searchParams.get('cursor')) : undefined;
    if (failure !== undefined) {
      return reply(failure);
    }

    const key = method === 'POST' ? (headers.get('Idempotency-Key') ?? '') : '';
    const replay = replays.get(key);
    if (replay !== undefined) {
      return reply(replay);
    }

    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: session });
      case 'GET /api/v1/work-schedules':
        return page(api.schedules ?? [], api.schedulePageSize);
      case 'GET /api/v1/schedule-assignments':
        return page(stored, api.assignmentPageSize);
      case 'GET /api/v1/employers':
        return page(byStatus(api.employers), api.organizationPageSize);
      case 'GET /api/v1/work-sites':
        return page(byStatus(api.workSites), api.organizationPageSize);
      case 'GET /api/v1/teams':
        return page(byStatus(api.teams), api.organizationPageSize);
      case 'GET /api/v1/policy-groups':
        return page(byStatus(api.policyGroups), api.organizationPageSize);
      case 'GET /api/v1/employees': {
        const search = parsed.searchParams.get('search');
        return page(
          byStatus(api.employees).filter(
            (worker) =>
              search === null ||
              (worker.displayName ?? '').startsWith(search) ||
              worker.employeeNumber === search,
          ),
          api.organizationPageSize,
        );
      }
      case 'POST /api/v1/schedule-assignments': {
        const draft = body as ScheduleAssignmentDraft;
        const saved = assignment(`new-${String(stored.length)}`, {
          targetType: draft.targetType ?? '',
          targetId: draft.targetId,
          workScheduleId: draft.workScheduleId ?? '',
          validFrom: draft.validFrom ?? '',
          validTo: draft.validTo ?? null,
        });
        const answer = api.create?.(draft, () => {
          stored.push(saved);
          replays.set(key, { status: 201, body: saved });
        }) ?? { status: 201, body: saved };
        if (answer === LOST) {
          return Promise.reject(new TypeError('Failed to fetch'));
        }

        if (answer.status === 201) {
          stored.push(answer.body as ScheduleAssignmentView);
          replays.set(key, answer);
        }

        return reply(answer);
      }
    }

    const one = /^\/api\/v1\/schedule-assignments\/([^/]+)(\/end)?$/.exec(parsed.pathname);
    const found = one === null ? undefined : stored.find((item) => item.id === one[1]);
    if (one !== null && method === 'GET' && one[2] === undefined) {
      return reply(found === undefined ? problem(404, 'NotFound') : { status: 200, body: found });
    }

    if (one !== null && method === 'POST' && one[2] === '/end' && found !== undefined) {
      const end = body as ScheduleAssignmentEnd;
      const ended = { ...found, validTo: end.validTo };
      const answer = api.end?.(found.id, end, () => {
        stored.splice(stored.indexOf(found), 1, ended);
        replays.set(key, { status: 200, body: ended });
      }) ?? { status: 200, body: ended };
      if (answer === LOST) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer.status === 200) {
        stored.splice(stored.indexOf(found), 1, answer.body as ScheduleAssignmentView);
        replays.set(key, answer);
      }

      return reply(answer);
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [entry] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, router, queryClient };
}

/** The 409 `Conflict` of `IdempotencyKeyMiddleware` to the same key (07 §1.4): still running, with `Retry-After`; or done and its answer lost. */
const sameKeyRunning: Reply = {
  status: 409,
  body: { status: 409, code: 'Conflict' },
  headers: { 'Retry-After': '1' },
};
const sameKeyApplied: Reply = { status: 409, body: { status: 409, code: 'Conflict' } };

/** Whether every list of assignments in the cache is marked to be read again (none is shown while they are). */
const listsInvalidated = (queryClient: ReturnType<typeof createQueryClient>) => {
  const lists = pagesClientOf(queryClient)
    .getQueryCache()
    .findAll({ queryKey: getScheduleAssignmentsListQueryKey() });
  return lists.length > 0 && lists.every((query) => query.state.isInvalidated);
};

/** Lets the pending effects and answers run: a page asked for again by itself would show up meanwhile. */
const settle = () =>
  new Promise((resolve) => {
    setTimeout(resolve, 200);
  });

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const office = schedule('s-office', 'OFICINA');
const night = schedule('s-night', 'NOCTURNO');
const retired = schedule('s-old', 'ANTERIOR', 'Inactive');
const sales: Named = { id: 'team-sales', name: 'Ventas', status: 'Active' };
const closedTeam: Named = { id: 'team-closed', name: 'Cerrado', status: 'Inactive' };
const stores: Named = { id: 'group-stores', name: 'Tiendas', status: 'Active' };
const closedGroup: Named = { id: 'group-closed', name: 'Temporada pasada', status: 'Inactive' };
const ana: Named = {
  id: 'emp-ana',
  displayName: 'Ana López',
  employeeNumber: '0042',
  status: 'Active',
};
const andres: Named = {
  id: 'emp-andres',
  displayName: 'Andrés Ruiz',
  employeeNumber: null,
  status: 'Active',
};

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the sections of Horarios (UX-095)', () => {
  it('goes from the templates to the assignments and marks the current one', async () => {
    const user = userEvent.setup();
    renderAssignments('/configuracion/horarios', reader, { schedules: [office] });

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de horarios' });
    expect(within(tabs).getByRole('link', { name: 'Plantillas' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    await user.click(within(tabs).getByRole('link', { name: 'Asignaciones' }));

    expect(
      await screen.findByText(/Qué plantilla aplica a quién y desde cuándo/),
    ).toBeInTheDocument();
    expect(
      within(screen.getByRole('navigation', { name: 'Secciones de horarios' })).getByRole('link', {
        name: 'Asignaciones',
      }),
    ).toHaveAttribute('aria-current', 'page');
  });
});

describe('the list of assignments (RF-TUR-010)', () => {
  it('shows each assignment with its level, the name of its target, its template and the days it covers', async () => {
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones', manager, {
      schedules: [office, night],
      assignments: [
        assignment('a-tenant'),
        assignment('a-team', {
          targetType: 'Team',
          targetId: sales.id,
          workScheduleId: night.id,
          validFrom: '2027-02-01',
          validTo: '2027-04-01',
        }),
        assignment('a-ana', { targetType: 'Employee', targetId: ana.id, validFrom: '2027-03-01' }),
      ],
      teams: [sales],
      employees: [ana],
    });

    const table = await screen.findByRole('table', {
      name: 'Asignaciones de horario con su destino, su plantilla y su vigencia',
    });
    const team = await within(table).findByRole('row', { name: /Ventas/ });
    expect(team).toHaveTextContent('Equipo');
    expect(team).toHaveTextContent('NOCTURNO · Horario NOCTURNO');
    expect(team).toHaveTextContent('01/02/2027');
    // The API gives the first day it no longer covers; the list shows the last one it covers.
    expect(team).toHaveTextContent('31/03/2027');
    const worker = await within(table).findByRole('row', { name: /Ana López/ });
    expect(worker).toHaveTextContent('Trabajador');
    expect(worker).toHaveTextContent('Sin fin');
    const tenant = within(table)
      .getAllByRole('row')
      .find((row) => row.textContent.includes('04/01/2027'));
    expect(tenant).toHaveTextContent('Toda la organización');
    expect(tenant).toHaveTextContent('OFICINA · Horario OFICINA');
    // The names come from the lists of the levels that appear, never from a worker's record (CURP, RFC, NSS).
    expect(requests(sent, 'GET', '/api/v1/employers')).toHaveLength(0);
    expect(requests(sent, 'GET', '/api/v1/work-sites')).toHaveLength(0);
    expect(sent.some((request) => request.path.startsWith('/api/v1/employees/'))).toBe(false);
  });

  it('reads the next page of a list of names only while a name is missing', async () => {
    const other: Named = { id: 'team-other', name: 'Almacén', status: 'Active' };
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones', manager, {
      schedules: [office],
      assignments: [assignment('a-team', { targetType: 'Team', targetId: sales.id })],
      teams: [other, sales, closedTeam],
      organizationPageSize: 1,
    });

    expect(await screen.findByRole('row', { name: /Ventas/ })).toBeInTheDocument();
    const teams = requests(sent, 'GET', '/api/v1/teams');
    expect(teams.map((request) => request.search.get('cursor'))).toEqual([null, '1']);
  });

  it('says that the name of a worker cannot be read without the list of workers', async () => {
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones', withoutWorkers, {
      schedules: [office],
      assignments: [assignment('a-ana', { targetType: 'Employee', targetId: ana.id })],
      employees: [ana],
    });

    const row = await screen.findByRole('row', { name: /Trabajador/ });
    expect(row).toHaveTextContent('Nombre no disponible');
    expect(row).not.toHaveTextContent('Ana');
    expect(requests(sent, 'GET', '/api/v1/employees')).toHaveLength(0);
  });

  it('stops at a page of names that fails instead of asking for it again (MAJOR of #136)', async () => {
    const other: Named = { id: 'team-other', name: 'Almacén', status: 'Active' };
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones', manager, {
      schedules: [office],
      assignments: [assignment('a-team', { targetType: 'Team', targetId: sales.id })],
      teams: [other, sales],
      organizationPageSize: 1,
      fail: (path, cursor) =>
        path === '/api/v1/teams' && cursor === '1' ? problem(403, 'Forbidden') : undefined,
    });

    expect(await screen.findByRole('row', { name: /Nombre no disponible/ })).toBeInTheDocument();
    await settle();
    expect(
      requests(sent, 'GET', '/api/v1/teams').filter(
        (request) => request.search.get('cursor') === '1',
      ),
    ).toHaveLength(1);
  });

  it('shows the empty state, and the next page when the person asks for it', async () => {
    const user = userEvent.setup();
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones', manager, {
      schedules: [office],
      assignments: [
        assignment('a-1'),
        assignment('a-2', { validFrom: '2027-06-01', workScheduleId: night.id }),
      ],
      assignmentPageSize: 1,
    });

    expect(await screen.findByRole('row', { name: /04\/01\/2027/ })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Ver más asignaciones' }));

    expect(await screen.findByRole('row', { name: /01\/06\/2027/ })).toBeInTheDocument();
    expect(screen.getByRole('row', { name: /04\/01\/2027/ })).toBeInTheDocument();
    expect(
      requests(sent, 'GET', '/api/v1/schedule-assignments').map((request) =>
        request.search.get('cursor'),
      ),
    ).toEqual([null, '1']);
    expect(screen.queryByRole('button', { name: 'Ver más asignaciones' })).not.toBeInTheDocument();
  });

  it('names the crew of an assignment of a rotation, which has no template (BLK-F2-003)', async () => {
    renderAssignments('/configuracion/horarios/asignaciones', manager, {
      schedules: [office],
      assignments: [
        assignment('a-1', { workScheduleId: null, shiftRotationId: 'r-plant', crewCode: 'B' }),
      ],
    });

    const row = await screen.findByRole('row', { name: /04\/01\/2027/ });
    expect(within(row).getByText('Rotación, cuadrilla B')).toBeInTheDocument();
    expect(within(row).queryByText('Plantilla no disponible')).not.toBeInTheDocument();
  });

  it('says when there is nothing assigned yet', async () => {
    renderAssignments('/configuracion/horarios/asignaciones', manager, { schedules: [office] });

    expect(await screen.findByText('Todavía no hay horarios asignados')).toBeInTheDocument();
  });

  it('offers neither a new assignment nor an end without Policy.Manage', async () => {
    renderAssignments('/configuracion/horarios/asignaciones', reader, {
      schedules: [office],
      assignments: [assignment('a-tenant')],
    });

    expect(await screen.findByRole('row', { name: /04\/01\/2027/ })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Nueva asignación' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /Terminar/ })).not.toBeInTheDocument();
  });

  it('keeps the new assignment and the end behind Policy.Manage', async () => {
    renderAssignments('/configuracion/horarios/asignaciones/nueva', reader, {
      schedules: [office],
    });

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });
});

/** Fills the template and the first day. */
async function fillSchedule(user: ReturnType<typeof userEvent.setup>, code = 'OFICINA') {
  const select = await screen.findByLabelText(/^Plantilla/);
  await waitFor(() => {
    expect(within(select).getByRole('option', { name: new RegExp(`^${code} `) })).toBeVisible();
  });
  await user.selectOptions(
    select,
    within(select).getByRole('option', { name: new RegExp(`^${code} `) }),
  );
  fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-02-01' } });
}

describe('a new assignment (RF-TUR-010)', () => {
  it('assigns a template to the whole tenant, with its key, and says so in the list', async () => {
    const user = userEvent.setup();
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [office, retired],
    });

    const select = await screen.findByLabelText(/^Plantilla/);
    await fillSchedule(user);
    // An inactive template is not offered: the API refuses it.
    expect(within(select).queryByRole('option', { name: /ANTERIOR/ })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Asignaste el horario OFICINA a toda la organización.',
    );
    const [post] = requests(sent, 'POST', '/api/v1/schedule-assignments');
    expect(post?.body).toEqual({
      targetType: 'Tenant',
      targetId: null,
      workScheduleId: office.id,
      validFrom: '2027-02-01',
      validTo: null,
    });
    expect(post?.headers.get('X-CSRF')).toBe('1');
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(await screen.findByRole('row', { name: /01\/02\/2027/ })).toHaveTextContent('Sin fin');
  });

  it('assigns a template to an active team until a last day, which the API receives as the day after', async () => {
    const user = userEvent.setup();
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [office],
      teams: [sales, closedTeam],
    });

    await user.selectOptions(await screen.findByLabelText(/^Aplica a/), 'Equipo');
    const target = screen.getByLabelText(/^Destino/);
    await waitFor(() => {
      expect(within(target).getByRole('option', { name: 'Ventas' })).toBeInTheDocument();
    });
    expect(within(target).queryByRole('option', { name: 'Cerrado' })).not.toBeInTheDocument();
    await user.selectOptions(target, 'Ventas');
    await fillSchedule(user);
    fireEvent.change(screen.getByLabelText(/^Último día/), { target: { value: '2027-03-31' } });
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Asignaste el horario OFICINA a Ventas.',
    );
    expect(requests(sent, 'POST', '/api/v1/schedule-assignments')[0]?.body).toEqual({
      targetType: 'Team',
      targetId: sales.id,
      workScheduleId: office.id,
      validFrom: '2027-02-01',
      validTo: '2027-04-01',
    });
    expect(requests(sent, 'GET', '/api/v1/teams')[0]?.search.get('status')).toBe('Active');
  });

  it('assigns a template to an active group of policies and names it in the list (BLK-F1-005)', async () => {
    const user = userEvent.setup();
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [office],
      policyGroups: [stores, closedGroup],
    });

    await user.selectOptions(await screen.findByLabelText(/^Aplica a/), 'Grupo de políticas');
    const target = screen.getByLabelText(/^Destino/);
    await waitFor(() => {
      expect(within(target).getByRole('option', { name: 'Tiendas' })).toBeInTheDocument();
    });
    expect(
      within(target).queryByRole('option', { name: 'Temporada pasada' }),
    ).not.toBeInTheDocument();
    await user.selectOptions(target, 'Tiendas');
    await fillSchedule(user);
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Asignaste el horario OFICINA a Tiendas.',
    );
    expect(requests(sent, 'POST', '/api/v1/schedule-assignments')[0]?.body).toEqual({
      targetType: 'PolicyGroup',
      targetId: stores.id,
      workScheduleId: office.id,
      validFrom: '2027-02-01',
      validTo: null,
    });
    expect(requests(sent, 'GET', '/api/v1/policy-groups')[0]?.search.get('status')).toBe('Active');
    const row = await screen.findByRole('row', { name: /Tiendas/ });
    expect(row).toHaveTextContent('Grupo de políticas');
  });

  it('finds a worker by name among the active ones and keeps the choice while searching another', async () => {
    const user = userEvent.setup();
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [office],
      employees: [
        ana,
        andres,
        { ...ana, id: 'emp-gone', displayName: 'Ana Baja', status: 'Terminated' },
      ],
    });

    await user.selectOptions(await screen.findByLabelText(/^Aplica a/), 'Trabajador');
    await user.type(screen.getByRole('searchbox', { name: 'Buscar trabajador' }), 'Ana');
    await user.click(await screen.findByRole('radio', { name: 'Ana López, número 0042' }));
    expect(screen.queryByRole('radio', { name: /Ana Baja/ })).not.toBeInTheDocument();
    await user.clear(screen.getByRole('searchbox', { name: 'Buscar trabajador' }));
    await user.type(screen.getByRole('searchbox', { name: 'Buscar trabajador' }), 'Andrés');
    expect(await screen.findByRole('radio', { name: 'Andrés Ruiz' })).not.toBeChecked();
    expect(screen.getByRole('radio', { name: 'Ana López, número 0042' })).toBeChecked();
    await fillSchedule(user);
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Asignaste el horario OFICINA a Ana López, número 0042.',
    );
    expect(requests(sent, 'POST', '/api/v1/schedule-assignments')[0]?.body).toMatchObject({
      targetType: 'Employee',
      targetId: ana.id,
    });
    // The searches (the list of assignments reads the names afterwards, without a search).
    const searches = requests(sent, 'GET', '/api/v1/employees').filter((request) =>
      request.search.has('search'),
    );
    expect(searches.at(-1)?.search.get('search')).toBe('Andrés');
    expect(searches.at(-1)?.search.get('status')).toBe('Active');
    expect(searches.at(-1)?.search.get('limit')).toBe('20');
    expect(sent.some((request) => request.path.startsWith('/api/v1/employees/'))).toBe(false);
  });

  it('sends nothing without a target, a template or a first day, or with a last day before the first', async () => {
    const user = userEvent.setup();
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [office],
      teams: [sales],
    });

    await user.selectOptions(await screen.findByLabelText(/^Aplica a/), 'Equipo');
    fireEvent.change(screen.getByLabelText(/^Último día/), { target: { value: '2027-01-31' } });
    fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-02-01' } });
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    const summary = await screen.findByRole('alert');
    expect(summary).toHaveTextContent('Elige a quién aplica.');
    expect(summary).toHaveTextContent('Elige una plantilla.');
    expect(summary).toHaveTextContent('El último día no puede ser anterior al primero.');
    expect(requests(sent, 'POST', '/api/v1/schedule-assignments')).toHaveLength(0);
  });

  it('stops at a page of templates that fails and lets the person retry it (MAJOR of #136)', async () => {
    const user = userEvent.setup();
    let failing = true;
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [office, night],
      schedulePageSize: 1,
      fail: (path, cursor) =>
        failing && path === '/api/v1/work-schedules' && cursor === '1'
          ? problem(403, 'Forbidden')
          : undefined,
    });

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('7F3K-2QXA');
    await settle();
    const secondPages = () =>
      requests(sent, 'GET', '/api/v1/work-schedules').filter(
        (request) => request.search.get('cursor') === '1',
      );
    expect(secondPages()).toHaveLength(1);
    const select = screen.getByLabelText(/^Plantilla/);
    expect(within(select).getByRole('option', { name: /^OFICINA / })).toBeInTheDocument();

    failing = false;
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => {
      expect(within(select).getByRole('option', { name: /^NOCTURNO / })).toBeInTheDocument();
    });
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('starts with the template of the link "Asignar este horario" of a new template', async () => {
    const user = userEvent.setup();
    renderAssignments(
      {
        pathname: '/configuracion/horarios',
        state: { created: { id: night.id, code: 'NOCTURNO' } },
      },
      manager,
      { schedules: [office, night] },
    );

    expect(await screen.findByText('Guardaste el horario NOCTURNO.')).toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Asignar este horario' }));

    const select = await screen.findByLabelText(/^Plantilla/);
    await waitFor(() => {
      expect(select).toHaveValue(night.id);
    });
  });

  it.each([
    [problem(409, 'ScheduleAssignmentOverlap'), 'Ese destino ya tiene un horario en esas fechas'],
    [problem(409, 'ScheduleAssignmentsBusy'), 'Otro cambio está en curso'],
    [problem(403, 'Forbidden'), 'No puedes asignar horarios'],
    [problem(404, 'NotFound'), 'El destino o la plantilla ya no existen'],
    // BLK-F2-003 part 3i: a schedule that programs for a minor what art. 177 and 178 forbid is never saved, warnings accepted or not.
    [problem(422, 'ScheduleViolatesLaw'), 'Este horario no se puede asignar a ese destino'],
  ])('explains a refusal of the API (%#)', async (answer, title) => {
    const user = userEvent.setup();
    renderAssignments('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [office],
      create: () => answer,
    });

    await fillSchedule(user);
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(title);
    expect(alert).toHaveTextContent('7F3K-2QXA');
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveValue('2027-02-01');
  });

  it('puts the errors of the API on their fields: the end on the last day', async () => {
    const user = userEvent.setup();
    renderAssignments('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [office],
      create: () =>
        problem(400, 'ValidationFailed', {
          validFrom: ['La asignación empieza antes que la primera versión de la plantilla.'],
          validTo: ['La fecha de fin es posterior a la de inicio.'],
        }),
    });

    await fillSchedule(user);
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    expect(await screen.findByLabelText(/^Vigente desde/)).toHaveAccessibleDescription(
      /antes que la primera versión/,
    );
    expect(screen.getByLabelText(/^Último día/)).toHaveAccessibleDescription(
      /posterior a la de inicio/,
    );
  });

  it('says it does not know whether the assignment was saved after an answer that never arrived, reads the list again, and assigning again sends the same body with the same key', async () => {
    const user = userEvent.setup();
    let saves = 0;
    const { sent, queryClient } = renderAssignments(
      '/configuracion/horarios/asignaciones',
      manager,
      {
        schedules: [office],
        create: (_draft, store) => {
          // The API saved it, and its answer never arrived.
          saves += 1;
          store();
          return LOST;
        },
      },
    );

    expect(await screen.findByText('Todavía no hay horarios asignados')).toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Nueva asignación' }));
    await fillSchedule(user);
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('No sabemos si se guardó la asignación');
    expect(alert).toHaveTextContent(
      'Se perdió la respuesta del servidor. Vuelve a asignarla: con los mismos datos no se guarda dos veces.',
    );
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    // The list, where the person would look for it, will be read again.
    expect(listsInvalidated(queryClient)).toBe(true);
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Asignaste el horario OFICINA a toda la organización.',
    );
    const [lost, again] = requests(sent, 'POST', '/api/v1/schedule-assignments');
    expect(again?.body).toEqual(lost?.body);
    expect(again?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    // The API answered the key again without saving it twice: the list has it once.
    expect(saves).toBe(1);
    expect(await screen.findAllByRole('row', { name: /01\/02\/2027/ })).toHaveLength(1);
  });

  it('says the assignment is still being saved when its key is still running, and assigning again sends the same body with the same key (07 §1.4)', async () => {
    const user = userEvent.setup();
    const answers: (Reply | typeof LOST)[] = [LOST, sameKeyRunning];
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [office],
      create: () => answers.shift(),
    });

    await fillSchedule(user);
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No sabemos si se guardó la asignación',
    );
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    expect(await screen.findByText('La asignación todavía se está guardando')).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent(
      'Espera unos segundos y vuelve a asignarla: con los mismos datos no se guarda dos veces.',
    );
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Asignaste el horario OFICINA a toda la organización.',
    );
    const [lost, running, again] = requests(sent, 'POST', '/api/v1/schedule-assignments');
    for (const request of [running, again]) {
      expect(request?.body).toEqual(lost?.body);
      expect(request?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    }
  });

  it('says the assignment was already saved when its key was applied, reads the list again and links to it, never the standard error', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent, router, queryClient } = renderAssignments(
      '/configuracion/horarios/asignaciones',
      manager,
      {
        schedules: [office],
        create: (_draft, store) => {
          calls += 1;
          if (calls === 1) {
            return LOST;
          }

          // The API saved it, and its answer was not kept: the same key gets the 409 without `Retry-After`.
          store();
          return sameKeyApplied;
        },
      },
    );

    expect(await screen.findByText('Todavía no hay horarios asignados')).toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Nueva asignación' }));
    await fillSchedule(user);
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No sabemos si se guardó la asignación',
    );
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    const notice = await screen.findByRole('status');
    expect(notice).toHaveTextContent(
      'La asignación ya se había guardado, pero se perdió su respuesta. Está en la lista de asignaciones.',
    );
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    // The page opens nothing it does not know: it stays, and the list it links to will be read again.
    expect(router.state.location.pathname).toBe('/configuracion/horarios/asignaciones/nueva');
    expect(listsInvalidated(queryClient)).toBe(true);
    const [lost, applied] = requests(sent, 'POST', '/api/v1/schedule-assignments');
    expect(applied?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    expect(requests(sent, 'POST', '/api/v1/schedule-assignments')).toHaveLength(2);

    await user.click(within(notice).getByRole('link', { name: 'Ir a las asignaciones' }));

    expect(await screen.findByRole('row', { name: /01\/02\/2027/ })).toHaveTextContent('Sin fin');
  });
});

describe('the end of an assignment', () => {
  const teamAssignment = assignment('a-team', {
    targetType: 'Team',
    targetId: sales.id,
    validFrom: '2027-01-04',
    validTo: '2027-07-01',
  });

  it('ends an assignment from the list on its last day, which the API receives as the day after', async () => {
    const user = userEvent.setup();
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones', manager, {
      schedules: [office],
      assignments: [teamAssignment],
      teams: [sales],
    });

    await user.click(
      await screen.findByRole('link', {
        name: 'Terminar la asignación de OFICINA · Horario OFICINA a Ventas',
      }),
    );
    expect(
      await screen.findByText(
        'Asignación de OFICINA · Horario OFICINA a Ventas, desde el 04/01/2027.',
      ),
    ).toBeInTheDocument();
    expect(screen.getByText('Hoy termina el 30/06/2027.')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/^Último día con este horario/), {
      target: { value: '2027-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Terminaste la asignación del horario OFICINA. Su último día es el 31/03/2027.',
    );
    const [post] = requests(sent, 'POST', '/api/v1/schedule-assignments/a-team/end');
    expect(post?.body).toEqual({ validTo: '2027-04-01' });
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    // The list is read again after the end: the row is there before and after, so it waits for its new end, not for the row.
    await waitFor(() => {
      expect(screen.getByRole('row', { name: /Ventas/ })).toHaveTextContent('31/03/2027');
    });
  });

  it('names the crew of an assignment of a rotation in its confirmation (MINOR of #406)', async () => {
    const user = userEvent.setup();
    renderAssignments('/configuracion/horarios/asignaciones', manager, {
      schedules: [office],
      assignments: [
        {
          ...teamAssignment,
          workScheduleId: null,
          shiftRotationId: 'r-plant',
          crewCode: 'B',
        },
      ],
      teams: [sales],
    });

    await user.click(
      await screen.findByRole('link', {
        name: 'Terminar la asignación de Rotación, cuadrilla B a Ventas',
      }),
    );

    expect(
      await screen.findByText('Asignación de Rotación, cuadrilla B a Ventas, desde el 04/01/2027.'),
    ).toBeInTheDocument();
    expect(screen.queryByText(/Plantilla no disponible/)).not.toBeInTheDocument();
  });

  it('names the crew of an ended assignment of a rotation in the message of the list (MINOR of #408)', async () => {
    const user = userEvent.setup();
    const { sent } = renderAssignments('/configuracion/horarios/asignaciones', manager, {
      schedules: [office],
      assignments: [
        {
          ...teamAssignment,
          workScheduleId: null,
          shiftRotationId: 'r-plant',
          crewCode: 'B',
        },
      ],
      teams: [sales],
    });

    await user.click(
      await screen.findByRole('link', {
        name: 'Terminar la asignación de Rotación, cuadrilla B a Ventas',
      }),
    );
    fireEvent.change(await screen.findByLabelText(/^Último día con este horario/), {
      target: { value: '2027-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Terminaste la asignación de la rotación, cuadrilla B. Su último día es el 31/03/2027.',
    );
    expect(screen.getByRole('status')).not.toHaveTextContent('del horario .');
    const [post] = requests(sent, 'POST', '/api/v1/schedule-assignments/a-team/end');
    expect(post?.body).toEqual({ validTo: '2027-04-01' });
  });

  it('opens "Terminar" again with the end it was just given, not the one it had before', async () => {
    const user = userEvent.setup();
    renderAssignments('/configuracion/horarios/asignaciones', manager, {
      schedules: [office],
      assignments: [teamAssignment],
      teams: [sales],
    });
    const endLink = 'Terminar la asignación de OFICINA · Horario OFICINA a Ventas';

    await user.click(await screen.findByRole('link', { name: endLink }));
    fireEvent.change(await screen.findByLabelText(/^Último día con este horario/), {
      target: { value: '2027-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));
    expect(await screen.findByRole('status')).toHaveTextContent('Su último día es el 31/03/2027.');
    // The row is there before and after the list is read again: wait for its new end, not for the row (as the test above).
    await waitFor(() => {
      expect(screen.getByRole('row', { name: /Ventas/ })).toHaveTextContent('31/03/2027');
    });
    // Every end the page shows from the first paint: never the one kept from before while it asks again.
    const shown: string[] = [];
    const watcher = new MutationObserver(() => {
      const end = /Hoy termina el [\d/]+/.exec(document.body.textContent)?.[0];
      if (end !== undefined && shown.at(-1) !== end) {
        shown.push(end);
      }
    });
    watcher.observe(document.body, { subtree: true, childList: true, characterData: true });
    await user.click(screen.getByRole('link', { name: endLink }));

    expect(await screen.findByText('Hoy termina el 31/03/2027.')).toBeInTheDocument();
    await settle();
    watcher.disconnect();
    expect(shown).toEqual(['Hoy termina el 31/03/2027']);
  });

  it('puts the conflict of an end that does not come earlier on its field', async () => {
    const user = userEvent.setup();
    renderAssignments('/configuracion/horarios/asignaciones/a-team/terminar', manager, {
      schedules: [office],
      assignments: [teamAssignment],
      teams: [sales],
      end: () => problem(409, 'EffectiveDateConflict'),
    });

    const field = await screen.findByLabelText(/^Último día con este horario/);
    fireEvent.change(field, { target: { value: '2027-08-31' } });
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));

    await waitFor(() => {
      expect(field).toHaveAccessibleDescription(/Una asignación solo se termina antes/);
    });
  });

  it('sends nothing with a last day before its first', async () => {
    const user = userEvent.setup();
    const { sent } = renderAssignments(
      '/configuracion/horarios/asignaciones/a-team/terminar',
      manager,
      { schedules: [office], assignments: [teamAssignment], teams: [sales] },
    );

    const field = await screen.findByLabelText(/^Último día con este horario/);
    fireEvent.change(field, { target: { value: '2027-01-03' } });
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));

    await waitFor(() => {
      expect(field).toHaveAccessibleDescription('Elige un último día desde el 04/01/2027.');
    });
    expect(sent.some((request) => request.path.endsWith('/end'))).toBe(false);
  });

  it('explains the 403 of a smaller scope and an assignment that does not exist', async () => {
    const user = userEvent.setup();
    renderAssignments('/configuracion/horarios/asignaciones/a-team/terminar', manager, {
      schedules: [office],
      assignments: [teamAssignment],
      teams: [sales],
      end: () => problem(403, 'Forbidden'),
    });

    fireEvent.change(await screen.findByLabelText(/^Último día con este horario/), {
      target: { value: '2027-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('No puedes terminar asignaciones');
  });

  it('says that an assignment does not exist', async () => {
    renderAssignments('/configuracion/horarios/asignaciones/missing/terminar', manager, {
      schedules: [office],
    });

    expect(await screen.findByRole('alert')).toHaveTextContent('Esa asignación no existe.');
  });

  it('says the end is still running when its key is still running, and ending it again sends the same body with the same key (07 §1.4)', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [sameKeyRunning];
    const { sent } = renderAssignments(
      '/configuracion/horarios/asignaciones/a-team/terminar',
      manager,
      {
        schedules: [office],
        assignments: [teamAssignment],
        teams: [sales],
        end: () => answers.shift(),
      },
    );

    fireEvent.change(await screen.findByLabelText(/^Último día con este horario/), {
      target: { value: '2027-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('La asignación todavía se está terminando');
    expect(alert).toHaveTextContent(
      'Espera unos segundos y vuelve a terminarla: con el mismo último día no se termina dos veces.',
    );
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Terminaste la asignación del horario OFICINA. Su último día es el 31/03/2027.',
    );
    const [running, again] = requests(sent, 'POST', '/api/v1/schedule-assignments/a-team/end');
    expect(running?.body).toEqual({ validTo: '2027-04-01' });
    expect(again?.body).toEqual(running?.body);
    expect(again?.headers.get('Idempotency-Key')).toBe(running?.headers.get('Idempotency-Key'));
  });

  it('says the assignment was already ended when its key was applied, reads it and the list again, never the standard error', async () => {
    const user = userEvent.setup();
    const { sent, router, queryClient } = renderAssignments(
      '/configuracion/horarios/asignaciones',
      manager,
      {
        schedules: [office],
        assignments: [teamAssignment],
        teams: [sales],
        end: (_id, _body, apply) => {
          // The API ended it, and its answer was not kept: the same key gets the 409 without `Retry-After`.
          apply();
          return sameKeyApplied;
        },
      },
    );

    await user.click(
      await screen.findByRole('link', {
        name: 'Terminar la asignación de OFICINA · Horario OFICINA a Ventas',
      }),
    );
    expect(await screen.findByText('Hoy termina el 30/06/2027.')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/^Último día con este horario/), {
      target: { value: '2027-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));

    const notice = await screen.findByRole('status');
    expect(notice).toHaveTextContent(
      'La asignación ya se había terminado, pero se perdió su respuesta. Volvimos a leerla: arriba está el día en que termina.',
    );
    // The assignment is read again, so the page shows the end the API kept.
    expect(await screen.findByText('Hoy termina el 31/03/2027.')).toBeInTheDocument();
    expect(requests(sent, 'GET', '/api/v1/schedule-assignments/a-team')).toHaveLength(2);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    expect(router.state.location.pathname).toBe(
      '/configuracion/horarios/asignaciones/a-team/terminar',
    );
    expect(listsInvalidated(queryClient)).toBe(true);
    expect(requests(sent, 'POST', '/api/v1/schedule-assignments/a-team/end')).toHaveLength(1);

    await user.click(within(notice).getByRole('link', { name: 'Ir a las asignaciones' }));

    await waitFor(() => {
      expect(screen.getByRole('row', { name: /Ventas/ })).toHaveTextContent('31/03/2027');
    });
  });

  it('says it does not know whether the assignment was ended after an answer that never arrived, reads it and the list again, and the same last day sends the same body with the same key', async () => {
    const user = userEvent.setup();
    let ends = 0;
    const { sent, queryClient } = renderAssignments(
      '/configuracion/horarios/asignaciones',
      manager,
      {
        schedules: [office],
        assignments: [teamAssignment],
        teams: [sales],
        end: (_id, _body, apply) => {
          // The API ended it, and its answer never arrived.
          ends += 1;
          apply();
          return LOST;
        },
      },
    );

    await user.click(
      await screen.findByRole('link', {
        name: 'Terminar la asignación de OFICINA · Horario OFICINA a Ventas',
      }),
    );
    expect(await screen.findByText('Hoy termina el 30/06/2027.')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/^Último día con este horario/), {
      target: { value: '2027-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('No sabemos si se terminó la asignación');
    expect(alert).toHaveTextContent(
      'Se perdió la respuesta del servidor. Vuelve a terminarla: con el mismo último día no se termina dos veces.',
    );
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    // The assignment is read again, so the page shows the end the API kept, and so will be the list.
    expect(await screen.findByText('Hoy termina el 31/03/2027.')).toBeInTheDocument();
    expect(requests(sent, 'GET', '/api/v1/schedule-assignments/a-team')).toHaveLength(2);
    expect(listsInvalidated(queryClient)).toBe(true);
    expect(screen.getByLabelText(/^Último día con este horario/)).toHaveValue('2027-03-31');
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Terminaste la asignación del horario OFICINA. Su último día es el 31/03/2027.',
    );
    const [lost, again] = requests(sent, 'POST', '/api/v1/schedule-assignments/a-team/end');
    expect(lost?.body).toEqual({ validTo: '2027-04-01' });
    expect(again?.body).toEqual(lost?.body);
    expect(again?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    // The API answered the key again without ending it twice.
    expect(ends).toBe(1);
  });

  it('keeps the form and what it says when reading the assignment again fails after an answer that never arrived', async () => {
    const user = userEvent.setup();
    let lost = false;
    const { sent } = renderAssignments(
      '/configuracion/horarios/asignaciones/a-team/terminar',
      manager,
      {
        schedules: [office],
        assignments: [teamAssignment],
        teams: [sales],
        // The server is still out of reach after the answer that was lost: reading the assignment again fails too, with its retries.
        fail: (path) =>
          lost && path === '/api/v1/schedule-assignments/a-team'
            ? problem(503, 'ServiceUnavailable')
            : undefined,
        end: () => {
          lost = true;
          return LOST;
        },
      },
    );

    const field = await screen.findByLabelText(/^Último día con este horario/);
    fireEvent.change(field, { target: { value: '2027-03-31' } });
    await user.click(screen.getByRole('button', { name: 'Terminar asignación' }));
    expect(await screen.findByText('No sabemos si se terminó la asignación')).toBeInTheDocument();
    await waitFor(
      () => {
        expect(requests(sent, 'GET', '/api/v1/schedule-assignments/a-team')).toHaveLength(4);
      },
      { timeout: 6000 },
    );
    await settle();

    // The assignment read stays on the page with its form: the person can still end it on the same day, with the same key.
    expect(screen.getByText('No sabemos si se terminó la asignación')).toBeInTheDocument();
    expect(screen.getByText('Hoy termina el 30/06/2027.')).toBeInTheDocument();
    expect(screen.getByLabelText(/^Último día con este horario/)).toHaveValue('2027-03-31');
    expect(screen.getByRole('button', { name: 'Terminar asignación' })).toBeEnabled();
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
  }, 15_000);
});

describe('lastDayOf', () => {
  it('is the day before the first day an assignment no longer covers', () => {
    expect(lastDayOf('2027-04-01')).toBe('2027-03-31');
    expect(lastDayOf('2028-03-01')).toBe('2028-02-29');
    expect(lastDayOf('2027-01-01')).toBe('2026-12-31');
  });
});
