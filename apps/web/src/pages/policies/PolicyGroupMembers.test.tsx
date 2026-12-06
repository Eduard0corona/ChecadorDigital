import type {
  EmployeeSummary,
  PolicyGroupMemberDraft,
  PolicyGroupMemberEnd,
  PolicyGroupMemberView,
  PolicyGroupView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { formatLocalDate } from '@jornada/ui-web';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { serverToday } from './group';
import { membershipStatus } from './PolicyGroupMembersPage';

/** A session of the tenant with the permissions given, over the whole tenant. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Policy.Configure') ? ['TenantAdmin'] : ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const admin = tenantSession(['Policy.View', 'Policy.Configure', 'Organization.Manage']);
const hr = tenantSession(['Policy.View', 'Organization.Manage']);
const policyReader = tenantSession(['Policy.View']);

const sellers: PolicyGroupView = {
  id: 'grp-a',
  name: 'Vendedores',
  priority: 10,
  membershipMode: 'Manual',
  status: 'Active',
  etag: '"etag-a"',
};

const member = (
  employeeId: string,
  displayName: string,
  validFrom: string,
  validTo: string | null = null,
): PolicyGroupMemberView => ({ employeeId, displayName, validFrom, validTo });

const ana = member('emp-ana', 'Ana López', '2020-01-01');
const beto = member('emp-beto', 'Beto Ruiz', '2020-01-01', '2021-01-01');
const carla = member('emp-carla', 'Carla Díaz', '2099-01-01');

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
 * The app at a path against a fake API of a group and its members: the members answer by pages (the cursor is the index of the next one), the workers
 * are searched by the start of their name, and adding or ending a membership changes what the members answer next, as the API would.
 */
function renderMembers(
  path: string,
  session: ReturnType<typeof tenantSession>,
  options: {
    group?: PolicyGroupView | null;
    members?: PolicyGroupMemberView[];
    workers?: EmployeeSummary[];
    pageSize?: number;
    add?: (draft: PolicyGroupMemberDraft) => Reply | undefined;
    end?: (employeeId: string, body: PolicyGroupMemberEnd) => Reply | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  // While `members` is set, the members answer only when it resolves: what a page shows before its list arrives. While `failing` is set, they fail
  // with it.
  const held: { members: Promise<void> | null; failing: Reply | null } = {
    members: null,
    failing: null,
  };
  const group = options.group === undefined ? sellers : options.group;
  const stored = [...(options.members ?? [])];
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

    if (parsed.pathname === '/api/v1/policy-groups' && method === 'GET') {
      return reply({
        status: 200,
        body: { items: group === null ? [] : [group], nextCursor: null },
      });
    }

    if (parsed.pathname === '/api/v1/employees' && method === 'GET') {
      const search = parsed.searchParams.get('search') ?? '';
      const items = (options.workers ?? []).filter((item) => item.displayName.startsWith(search));
      return reply({ status: 200, body: { items, nextCursor: null } });
    }

    const groupPath = /^\/api\/v1\/policy-groups\/([^/]+)(\/.*)?$/.exec(parsed.pathname);
    if (groupPath === null || group === null || groupPath[1] !== group.id) {
      return notFound();
    }

    const rest = groupPath[2] ?? '';
    if (rest === '' && method === 'GET') {
      return reply({ status: 200, body: group });
    }

    if (rest === '/members' && method === 'GET') {
      const size = options.pageSize ?? 200;
      const from = Number(parsed.searchParams.get('cursor') ?? '0');
      const answer = () => {
        const next = from + size < stored.length ? String(from + size) : null;
        return reply({
          status: 200,
          body: { items: stored.slice(from, from + size), nextCursor: next },
        });
      };
      if (held.failing !== null) {
        return reply(held.failing);
      }

      return held.members === null ? answer() : held.members.then(answer);
    }

    if (rest === '/members' && method === 'POST') {
      const draft = body as PolicyGroupMemberDraft;
      const answer = options.add?.(draft);
      if (answer !== undefined) {
        return reply(answer);
      }

      const found = (options.workers ?? []).find((item) => item.id === draft.employeeId);
      const added = member(draft.employeeId ?? '', found?.displayName ?? '', draft.validFrom ?? '');
      stored.push(added);
      return reply({ status: 201, body: added });
    }

    const ending = /^\/members\/([^/]+)\/end$/.exec(rest)?.[1];
    if (ending !== undefined && method === 'POST') {
      const draft = body as PolicyGroupMemberEnd;
      const answer = options.end?.(ending, draft);
      if (answer !== undefined) {
        return reply(answer);
      }

      const index = stored.findIndex((item) => item.employeeId === ending && item.validTo === null);
      const current = stored[index];
      if (current === undefined) {
        return reply(problem(409, 'InvalidStateTransition'));
      }

      const ended = { ...current, validTo: draft.validTo };
      stored[index] = ended;
      return reply({ status: 200, body: ended });
    }

    return notFound();
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router, held };
}

const MEMBERS = '/configuracion/politicas/grupos/grp-a/miembros';

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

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

describe('UX-096, the members of a group of policies (RF-ADM-012)', () => {
  it('opens from the list of groups and shows each membership with its days and its state', async () => {
    const user = userEvent.setup();
    const { router } = renderMembers('/configuracion/politicas/grupos', admin, {
      members: [ana, beto, carla],
    });

    await user.click(await screen.findByRole('link', { name: 'Miembros de Vendedores' }));

    expect(router.state.location.pathname).toBe(MEMBERS);
    expect(await screen.findByRole('heading', { name: 'Miembros de Vendedores' })).toBeVisible();
    expect(cells(await screen.findByRole('row', { name: /Ana López/ }))).toEqual([
      'Ana López',
      '01/01/2020',
      'Sin fin',
      'Vigente',
      'Terminar',
    ]);
    // An ended membership shows its last day (the day before the first day out) and cannot be ended again.
    expect(cells(screen.getByRole('row', { name: /Beto Ruiz/ }))).toEqual([
      'Beto Ruiz',
      '01/01/2020',
      '31/12/2020',
      'Terminada',
      '',
    ]);
    expect(cells(screen.getByRole('row', { name: /Carla Díaz/ }))).toEqual([
      'Carla Díaz',
      '01/01/2099',
      'Sin fin',
      'Por empezar',
      'Terminar',
    ]);
    expect(
      screen.getByRole('link', { name: 'Terminar la membresía de Ana López' }),
    ).toHaveAttribute('href', `${MEMBERS}/emp-ana/terminar`);
    expect(screen.getByRole('link', { name: 'Agregar trabajador' })).toHaveAttribute(
      'href',
      `${MEMBERS}/nuevo`,
    );
  });

  it('shows the members without the writes to whoever does not configure the policies', async () => {
    renderMembers(MEMBERS, hr, { members: [ana] });

    expect(cells(await screen.findByRole('row', { name: /Ana López/ }))).toEqual([
      'Ana López',
      '01/01/2020',
      'Sin fin',
      'Vigente',
    ]);
    expect(screen.queryByRole('link', { name: 'Agregar trabajador' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /Terminar/ })).not.toBeInTheDocument();
  });

  it('never shows the members to whoever does not manage the organization (07: Organization.Manage)', async () => {
    const { sent } = renderMembers('/configuracion/politicas/grupos', policyReader, {
      members: [ana],
    });

    expect(await screen.findByRole('row', { name: /Vendedores/ })).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Miembros de Vendedores' })).not.toBeInTheDocument();
    expect(sent.some((request) => request.path.endsWith('/members'))).toBe(false);
  });

  it.each([
    ['the members', MEMBERS, policyReader],
    ['a new member', `${MEMBERS}/nuevo`, hr],
    ['the end of a membership', `${MEMBERS}/emp-ana/terminar`, hr],
  ])('never opens %s without its permissions', async (_, path, session) => {
    const { sent } = renderMembers(path, session, { members: [ana] });

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(sent.some((request) => request.path.startsWith('/api/v1/policy-groups'))).toBe(false);
  });

  it('says that a group without members has none yet', async () => {
    renderMembers(MEMBERS, admin);

    expect(
      await screen.findByRole('heading', { name: 'Este grupo todavía no tiene miembros' }),
    ).toBeVisible();
  });

  it('does not offer adding a worker to an inactive group', async () => {
    renderMembers(MEMBERS, admin, { group: { ...sellers, status: 'Inactive' }, members: [ana] });

    expect(
      await screen.findByText('El grupo está inactivo: nadie nuevo entra a él.'),
    ).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Agregar trabajador' })).not.toBeInTheDocument();
  });

  it('says that a group that does not exist does not', async () => {
    renderMembers(MEMBERS, admin, { group: null });

    expect(await screen.findByRole('alert')).toHaveTextContent('Ese grupo no existe.');
    expect(screen.getByRole('link', { name: 'Volver a los grupos' })).toBeVisible();
  });

  it('adds a worker found by name from today, with its Idempotency-Key, and says so in the list', async () => {
    const user = userEvent.setup();
    const today = serverToday();
    const { sent, router } = renderMembers(MEMBERS, admin, {
      members: [beto],
      workers: [worker('emp-ana', 'Ana López', '0042'), worker('emp-andres', 'Andrés Ruiz', null)],
    });

    await user.click(await screen.findByRole('link', { name: 'Agregar trabajador' }));
    expect(
      await screen.findByRole('heading', { name: 'Agregar un trabajador a Vendedores' }),
    ).toBeVisible();
    expect(screen.getByLabelText(/^Primer día en el grupo/)).toHaveValue(today);
    await user.type(screen.getByRole('searchbox', { name: 'Buscar trabajador' }), 'Ana');
    await user.click(await screen.findByRole('radio', { name: 'Ana López, número 0042' }));
    // The worker chosen stays while the person searches another.
    await user.clear(screen.getByRole('searchbox', { name: 'Buscar trabajador' }));
    await user.type(screen.getByRole('searchbox', { name: 'Buscar trabajador' }), 'Andrés');
    expect(await screen.findByRole('radio', { name: 'Andrés Ruiz' })).not.toBeChecked();
    expect(screen.getByRole('radio', { name: 'Ana López, número 0042' })).toBeChecked();
    await user.click(screen.getByRole('button', { name: 'Agregar al grupo' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Agregaste a Ana López desde el ${formatLocalDate(today)}.`,
    );
    expect(router.state.location.pathname).toBe(MEMBERS);
    const [add] = requests(sent, 'POST', '/api/v1/policy-groups/grp-a/members');
    expect(add?.body).toEqual({ employeeId: 'emp-ana', validFrom: today });
    expect(add?.headers.get('Idempotency-Key')).toMatch(UUID);
    // The search reads only the summaries of the active workers, never one worker.
    const searches = requests(sent, 'GET', '/api/v1/employees');
    expect(searches.at(-1)?.search.get('status')).toBe('Active');
    expect(searches.at(-1)?.search.get('limit')).toBe('20');
    expect(sent.some((request) => request.path.startsWith('/api/v1/employees/'))).toBe(false);
    // The list is read again with the new member.
    expect(await screen.findByRole('row', { name: /Ana López/ })).toBeVisible();
  });

  it('sends nothing without a worker or a first day', async () => {
    const user = userEvent.setup();
    const { sent } = renderMembers(`${MEMBERS}/nuevo`, admin);

    fireEvent.change(await screen.findByLabelText(/^Primer día en el grupo/), {
      target: { value: '' },
    });
    await user.click(screen.getByRole('button', { name: 'Agregar al grupo' }));

    const summary = await screen.findByRole('alert');
    expect(
      within(summary)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Elige un trabajador de la búsqueda.', 'Elige el primer día en el grupo.']);
    expect(requests(sent, 'POST', '/api/v1/policy-groups/grp-a/members')).toHaveLength(0);
  });

  it.each([
    [
      'a first day before the worker works without interruption',
      problem(409, 'EffectiveDateConflict'),
      'Ese día no es posible: el trabajador debe estar trabajando sin interrupción desde ese día y, si ya estuvo en el grupo, después de su último día en él.',
    ],
    [
      'a first day the API does not take',
      problem(400, 'ValidationFailed', { validFrom: ['El primer día es una fecha ISO.'] }),
      'El primer día es una fecha ISO.',
    ],
  ])('puts %s under the first day', async (_, answer, message) => {
    const user = userEvent.setup();
    renderMembers(`${MEMBERS}/nuevo`, admin, {
      workers: [worker('emp-ana', 'Ana López', null)],
      add: () => answer,
    });

    await user.type(await screen.findByRole('searchbox', { name: 'Buscar trabajador' }), 'Ana');
    await user.click(await screen.findByRole('radio', { name: 'Ana López' }));
    await user.click(screen.getByRole('button', { name: 'Agregar al grupo' }));

    await waitFor(() => {
      expect(screen.getByLabelText(/^Primer día en el grupo/)).toHaveAccessibleDescription(
        expect.stringContaining(message) as string,
      );
    });
  });

  it.each([
    [problem(409, 'InvalidStateTransition'), 'No se puede agregar'],
    [problem(409, 'ReferenceInactive'), 'Grupo inactivo'],
    [problem(403, 'Forbidden'), 'Fuera de tu alcance'],
    [problem(404, 'NotFound'), 'Ya no existe'],
  ])('says why the API refused a member (%j)', async (answer, title) => {
    const user = userEvent.setup();
    renderMembers(`${MEMBERS}/nuevo`, admin, {
      workers: [worker('emp-ana', 'Ana López', null)],
      add: () => answer,
    });

    await user.type(await screen.findByRole('searchbox', { name: 'Buscar trabajador' }), 'Ana');
    await user.click(await screen.findByRole('radio', { name: 'Ana López' }));
    await user.click(screen.getByRole('button', { name: 'Agregar al grupo' }));

    expect(await screen.findByRole('heading', { name: title })).toBeVisible();
  });

  it('ends a membership in force on its last day: the API receives the first day out', async () => {
    const user = userEvent.setup();
    const { sent } = renderMembers(MEMBERS, admin, { members: [ana] });

    await user.click(
      await screen.findByRole('link', { name: 'Terminar la membresía de Ana López' }),
    );
    expect(
      await screen.findByText('Ana López está en Vendedores desde el 01/01/2020.'),
    ).toBeVisible();
    fireEvent.change(screen.getByLabelText(/^Último día en el grupo/), {
      target: { value: '2021-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar membresía' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Ana López sale del grupo después del 31/03/2021.',
    );
    const [end] = requests(sent, 'POST', '/api/v1/policy-groups/grp-a/members/emp-ana/end');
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

  it('ends again the membership of a worker added again, never the one that ended before', async () => {
    const user = userEvent.setup();
    const { sent, held } = renderMembers(MEMBERS, admin, {
      members: [ana],
      workers: [worker('emp-ana', 'Ana López', null)],
    });
    const endLink = () => screen.findByRole('link', { name: 'Terminar la membresía de Ana López' });

    await user.click(await endLink());
    fireEvent.change(await screen.findByLabelText(/^Último día en el grupo/), {
      target: { value: '2021-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar membresía' }));
    expect(await screen.findByRole('status')).toHaveTextContent(
      'Ana López sale del grupo después del 31/03/2021.',
    );

    await user.click(await screen.findByRole('link', { name: 'Agregar trabajador' }));
    fireEvent.change(await screen.findByLabelText(/^Primer día en el grupo/), {
      target: { value: '2021-04-01' },
    });
    await user.type(screen.getByRole('searchbox', { name: 'Buscar trabajador' }), 'Ana');
    await user.click(await screen.findByRole('radio', { name: 'Ana López' }));
    await user.click(screen.getByRole('button', { name: 'Agregar al grupo' }));
    expect(await screen.findByRole('status')).toHaveTextContent(
      'Agregaste a Ana López desde el 01/04/2021.',
    );

    // The list read after the add shows her new membership, the only one with its link; only then is the next read of the members held, or the list
    // itself could wait for it and never show the link.
    const again = await endLink();
    // The members cached by the first end still hold the membership from 2020 in force: the form waits for the list read now.
    let release: () => void = () => undefined;
    held.members = new Promise((resolve) => {
      release = resolve;
    });
    await user.click(again);
    expect(await screen.findByRole('heading', { name: 'Terminar una membresía' })).toBeVisible();
    expect(screen.queryByText(/desde el 01\/01\/2020/)).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/^Último día en el grupo/)).not.toBeInTheDocument();
    held.members = null;
    release();

    expect(
      await screen.findByText('Ana López está en Vendedores desde el 01/04/2021.'),
    ).toBeVisible();
    const field = screen.getByLabelText(/^Último día en el grupo/);
    expect(field).toHaveAttribute('min', '2021-04-01');
    fireEvent.change(field, { target: { value: '2021-06-30' } });
    await user.click(screen.getByRole('button', { name: 'Terminar membresía' }));
    expect(await screen.findByRole('status')).toHaveTextContent(
      'Ana López sale del grupo después del 30/06/2021.',
    );
    expect(
      requests(sent, 'POST', '/api/v1/policy-groups/grp-a/members/emp-ana/end').map(
        (request) => request.body,
      ),
    ).toEqual([{ validTo: '2021-04-01' }, { validTo: '2021-07-01' }]);
  });

  it('says the error when the members fail to read again, never the membership of the cache', async () => {
    const user = userEvent.setup();
    const { held } = renderMembers(MEMBERS, admin, { members: [ana] });
    const endLink = () => screen.findByRole('link', { name: 'Terminar la membresía de Ana López' });

    await user.click(await endLink());
    expect(
      await screen.findByText('Ana López está en Vendedores desde el 01/01/2020.'),
    ).toBeVisible();
    await user.click(screen.getByRole('link', { name: 'Cancelar' }));

    held.failing = problem(403, 'Forbidden');
    await user.click(await endLink());

    expect(await screen.findByRole('alert')).toHaveTextContent('Código: 7F3K-2QXA');
    expect(screen.queryByText(/desde el 01\/01\/2020/)).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/^Último día en el grupo/)).not.toBeInTheDocument();
  });

  it('refuses a last day before the first day, as the API does', async () => {
    const user = userEvent.setup();
    const { sent } = renderMembers(`${MEMBERS}/emp-ana/terminar`, admin, {
      members: [ana],
      end: () => problem(409, 'EffectiveDateConflict'),
    });

    const field = await screen.findByLabelText(/^Último día en el grupo/);
    expect(field).toHaveAttribute('min', '2020-01-01');
    fireEvent.change(field, { target: { value: '2019-12-31' } });
    await user.click(screen.getByRole('button', { name: 'Terminar membresía' }));
    expect(field).toHaveAccessibleDescription(
      expect.stringContaining('Elige un día desde el 01/01/2020.') as string,
    );
    expect(requests(sent, 'POST', '/api/v1/policy-groups/grp-a/members/emp-ana/end')).toHaveLength(
      0,
    );

    fireEvent.change(field, { target: { value: '2020-01-01' } });
    await user.click(screen.getByRole('button', { name: 'Terminar membresía' }));
    await waitFor(() => {
      expect(field).toHaveAccessibleDescription(
        expect.stringContaining('El último día es el 01/01/2020 o después.') as string,
      );
    });
  });

  it('finds the membership in force on a later page of the members', async () => {
    const { sent } = renderMembers(`${MEMBERS}/emp-carla/terminar`, admin, {
      members: [ana, beto, carla],
      pageSize: 1,
    });

    expect(
      await screen.findByText('Carla Díaz está en Vendedores desde el 01/01/2099.'),
    ).toBeVisible();
    expect(
      requests(sent, 'GET', '/api/v1/policy-groups/grp-a/members').map((request) =>
        request.search.get('cursor'),
      ),
    ).toEqual([null, '1', '2']);
  });

  it('says when the worker has no membership in force in the group', async () => {
    renderMembers(`${MEMBERS}/emp-beto/terminar`, admin, { members: [ana, beto] });

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Este trabajador no tiene una membresía vigente en el grupo.',
    );
  });

  it('says that the membership ended meanwhile when the API answers so', async () => {
    const user = userEvent.setup();
    renderMembers(`${MEMBERS}/emp-ana/terminar`, admin, {
      members: [ana],
      end: () => problem(409, 'InvalidStateTransition'),
    });

    fireEvent.change(await screen.findByLabelText(/^Último día en el grupo/), {
      target: { value: '2021-03-31' },
    });
    await user.click(screen.getByRole('button', { name: 'Terminar membresía' }));

    expect(await screen.findByRole('heading', { name: 'Ya terminó' })).toBeVisible();
  });
});

describe('membershipStatus', () => {
  it('tells a membership that has not started, one in force and one that ended', () => {
    expect(membershipStatus({ validFrom: '2027-01-02', validTo: null }, '2027-01-01')).toBe(
      'Upcoming',
    );
    expect(membershipStatus({ validFrom: '2027-01-01', validTo: null }, '2027-01-01')).toBe(
      'Active',
    );
    expect(membershipStatus({ validFrom: '2027-01-01', validTo: '2027-01-02' }, '2027-01-01')).toBe(
      'Active',
    );
    // `validTo` is the first day out of the group.
    expect(membershipStatus({ validFrom: '2026-01-01', validTo: '2027-01-01' }, '2027-01-01')).toBe(
      'Ended',
    );
  });
});
