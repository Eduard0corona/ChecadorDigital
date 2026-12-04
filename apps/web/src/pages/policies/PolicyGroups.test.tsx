import { serverNow, type PolicyGroupDraft, type PolicyGroupView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { todayOf } from './PolicyGroupFormPage';

/** A session of the tenant with the permissions given, over the whole tenant (Policy.* are of the tenant, 07 §2.3). */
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
const reader = tenantSession(['Policy.View']);
const admin = tenantSession(['Policy.View', 'Policy.Configure']);

const group = (
  id: string,
  name: string,
  overrides: Partial<PolicyGroupView> = {},
): PolicyGroupView => ({
  id,
  name,
  priority: 10,
  membershipMode: 'Manual',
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
 * The app at a path against a fake API of groups: GET lists them (one page) or reads one, POST /impact answers `employees`, and POST and PUT answer with
 * `save`, or save the group as the API would.
 */
function renderGroups(
  path: string,
  session: ReturnType<typeof tenantSession>,
  groups: PolicyGroupView[],
  options: {
    employees?: number;
    save?: (
      method: string,
      draft: PolicyGroupDraft,
      stored: PolicyGroupView[],
    ) => Reply | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  const stored = [...groups];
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

    if (parsed.pathname === '/api/v1/policy-groups' && method === 'GET') {
      return reply({ status: 200, body: { items: stored, nextCursor: null } });
    }

    const impact = /^\/api\/v1\/policy-groups\/([^/]+)\/impact$/.exec(parsed.pathname)?.[1];
    if (impact !== undefined && method === 'POST') {
      return reply({
        status: 200,
        body: {
          policyGroupId: impact,
          date: (body as { date: string }).date,
          employees: options.employees ?? 0,
        },
      });
    }

    const id = /^\/api\/v1\/policy-groups\/([^/]+)$/.exec(parsed.pathname)?.[1];
    const found = stored.findIndex((item) => item.id === id);
    if (id !== undefined && method === 'GET') {
      return reply(
        found < 0
          ? { status: 404, body: { status: 404, code: 'NotFound' } }
          : { status: 200, body: stored[found] },
      );
    }

    if (
      (parsed.pathname === '/api/v1/policy-groups' && method === 'POST') ||
      (id !== undefined && method === 'PUT')
    ) {
      const draft = body as PolicyGroupDraft;
      const answer = options.save?.(method, draft, stored);
      if (answer !== undefined) {
        return reply(answer);
      }

      const saved = group(id ?? `id-${draft.name ?? ''}`, draft.name ?? '', {
        priority: draft.priority ?? 0,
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

const writes = (sent: Sent[]) =>
  sent.filter(
    (request) =>
      request.method === 'PUT' || (request.method === 'POST' && !request.path.endsWith('/impact')),
  );
const impacts = (sent: Sent[]) => sent.filter((request) => request.path.endsWith('/impact'));

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-096, the groups of policies', () => {
  it('opens from the tab of Políticas and lists each group with its priority, without the writes to whoever only reads', async () => {
    const user = userEvent.setup();
    const { router } = renderGroups('/configuracion/politicas', reader, [
      group('a', 'Vendedores', { priority: 20 }),
    ]);

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de Políticas' });
    await user.click(within(tabs).getByRole('link', { name: 'Grupos' }));

    expect(router.state.location.pathname).toBe('/configuracion/politicas/grupos');
    const row = await screen.findByRole('row', { name: /Vendedores/ });
    expect(
      within(row)
        .getAllByRole('cell')
        .map((cell) => cell.textContent),
    ).toEqual(['Vendedores', '20', 'Uno por uno', 'Activo']);
    // The tabs of the page of groups, which replaced the page of rules.
    const groupTabs = screen.getByRole('navigation', { name: 'Secciones de Políticas' });
    expect(within(groupTabs).getByRole('link', { name: 'Grupos' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(screen.queryByRole('link', { name: 'Nuevo grupo' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Editar Vendedores' })).not.toBeInTheDocument();
  });

  it('never opens the groups to whoever does not read the policies, nor the form to whoever only reads them', async () => {
    renderGroups('/configuracion/politicas/grupos', tenantSession(['Org.View']), []);
    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });

  it('never opens the form of a group to whoever only reads them', async () => {
    renderGroups('/configuracion/politicas/grupos/nuevo', reader, []);
    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });

  it('says what applies without groups', async () => {
    renderGroups('/configuracion/politicas/grupos', admin, []);

    expect(
      await screen.findByRole('heading', { name: 'Todavía no hay grupos' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Nuevo grupo' })).toHaveAttribute(
      'href',
      '/configuracion/politicas/grupos/nuevo',
    );
  });

  it('creates a group with its key, and the list says so', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderGroups('/configuracion/politicas/grupos/nuevo', admin, []);

    await user.type(await screen.findByLabelText(/^Nombre/), 'Tiendas');
    await user.type(screen.getByLabelText(/^Prioridad/), '30');
    await user.click(screen.getByRole('button', { name: 'Guardar grupo' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Creaste el grupo Tiendas.');
    expect(router.state.location.pathname).toBe('/configuracion/politicas/grupos');
    const [post] = writes(sent);
    expect(post?.body).toEqual({ name: 'Tiendas', priority: 30 });
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(impacts(sent)).toEqual([]);
    expect(await screen.findByRole('row', { name: /Tiendas/ })).toBeInTheDocument();
  });

  it.each([['-1'], ['1001'], ['2.5'], ['']])(
    'refuses the priority %j before asking the API',
    async (priority) => {
      const user = userEvent.setup();
      const { sent } = renderGroups('/configuracion/politicas/grupos/nuevo', admin, []);

      await user.type(await screen.findByLabelText(/^Nombre/), 'Tiendas');
      if (priority !== '') {
        await user.type(screen.getByLabelText(/^Prioridad/), priority);
      }
      await user.click(screen.getByRole('button', { name: 'Guardar grupo' }));

      expect(await screen.findByLabelText(/^Prioridad/)).toHaveAccessibleDescription(
        expect.stringContaining('Escribe un número entero de 0 a 1000.'),
      );
      expect(writes(sent)).toEqual([]);
    },
  );

  it('saves a change of name at once, with its ETag and without asking whom it reaches', async () => {
    const user = userEvent.setup();
    const { sent } = renderGroups('/configuracion/politicas/grupos', admin, [
      group('a', 'Vendedores'),
    ]);

    await user.click(await screen.findByRole('link', { name: 'Editar Vendedores' }));
    const name = await screen.findByLabelText(/^Nombre/);
    expect(screen.getByLabelText(/^Prioridad/)).toHaveValue('10');
    await user.clear(name);
    await user.type(name, 'Ventas');
    await user.click(screen.getByRole('button', { name: 'Guardar grupo' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Guardaste el grupo Ventas.');
    const [put] = writes(sent);
    expect(put?.path).toBe('/api/v1/policy-groups/a');
    expect(put?.headers.get('If-Match')).toBe('"etag-a"');
    expect(put?.body).toEqual({ name: 'Ventas', priority: 10 });
    expect(impacts(sent)).toEqual([]);
  });

  it('says whom a change of priority reaches today and saves it only when confirmed (RF-ADM-012 CA1)', async () => {
    const user = userEvent.setup();
    const { sent } = renderGroups(
      '/configuracion/politicas/grupos/a/editar',
      admin,
      [group('a', 'Tiendas')],
      {
        employees: 1240,
      },
    );

    const priority = await screen.findByLabelText(/^Prioridad/);
    await user.clear(priority);
    await user.type(priority, '50');
    await user.click(screen.getByRole('button', { name: 'Guardar grupo' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Este cambio afecta a 1,240 trabajadores: los miembros del grupo hoy.',
    );
    const [asked] = impacts(sent);
    expect(asked?.body).toEqual({ date: todayOf(new Date(serverNow())) });
    expect(writes(sent)).toEqual([]);

    await user.click(screen.getByRole('button', { name: 'Seguir editando' }));
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar grupo' }));
    await user.click(await screen.findByRole('button', { name: 'Guardar de todos modos' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Guardaste el grupo Tiendas.');
    const [put] = writes(sent);
    expect(put?.body).toEqual({ name: 'Tiendas', priority: 50 });
    expect(put?.headers.get('If-Match')).toBe('"etag-a"');
  });

  it('does not keep a confirmation about a priority the person changed again', async () => {
    const user = userEvent.setup();
    const { sent } = renderGroups(
      '/configuracion/politicas/grupos/a/editar',
      admin,
      [group('a', 'Tiendas')],
      {
        employees: 1,
      },
    );

    const priority = await screen.findByLabelText(/^Prioridad/);
    await user.clear(priority);
    await user.type(priority, '50');
    await user.click(screen.getByRole('button', { name: 'Guardar grupo' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Este cambio afecta a 1 trabajador: el miembro del grupo hoy.',
    );

    await user.type(priority, '0');

    expect(
      screen.queryByRole('button', { name: 'Guardar de todos modos' }),
    ).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Guardar grupo' })).toBeInTheDocument();
    expect(writes(sent)).toEqual([]);
  });

  it('says that a group without members today reaches nobody yet', async () => {
    const user = userEvent.setup();
    renderGroups('/configuracion/politicas/grupos/a/editar', admin, [group('a', 'Tiendas')]);

    const priority = await screen.findByLabelText(/^Prioridad/);
    await user.clear(priority);
    await user.type(priority, '5');
    await user.click(screen.getByRole('button', { name: 'Guardar grupo' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Hoy el grupo no tiene miembros: el cambio no afecta a nadie todavía.',
    );
  });

  it('says that someone else changed the group in between (412), and opens the version saved now', async () => {
    const user = userEvent.setup();
    renderGroups('/configuracion/politicas/grupos/a/editar', admin, [group('a', 'Tiendas')], {
      save: (_, __, stored) => {
        stored[0] = group('a', 'Tiendas norte', { etag: '"etag-other"' });
        return { status: 412, body: { status: 412, code: 'ConcurrencyConflict' } };
      },
    });

    const name = await screen.findByLabelText(/^Nombre/);
    await user.clear(name);
    await user.type(name, 'Mía');
    await user.click(screen.getByRole('button', { name: 'Guardar grupo' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Alguien cambió este grupo mientras lo editabas',
    );
    await user.click(screen.getByRole('button', { name: 'Abrir la versión actual' }));
    await waitFor(() => {
      expect(screen.getByLabelText(/^Nombre/)).toHaveValue('Tiendas norte');
    });
  });

  it('puts a name already taken on the name, and the errors of the API on their fields', async () => {
    const user = userEvent.setup();
    let answer: Reply = { status: 409, body: { status: 409, code: 'DuplicatePolicyGroupName' } };
    renderGroups('/configuracion/politicas/grupos/nuevo', admin, [], { save: () => answer });

    await user.type(await screen.findByLabelText(/^Nombre/), 'Tiendas');
    await user.type(screen.getByLabelText(/^Prioridad/), '30');
    await user.click(screen.getByRole('button', { name: 'Guardar grupo' }));
    expect(await screen.findByLabelText(/^Nombre/)).toHaveAccessibleDescription(
      'Ya hay un grupo con ese nombre. Elige otro.',
    );

    answer = {
      status: 400,
      body: {
        status: 400,
        code: 'ValidationFailed',
        errors: {
          priority: ['La prioridad va de 0 a 1000.'],
          membershipMode: ['El modo es Manual.'],
        },
      },
    };
    await user.clear(screen.getByLabelText(/^Nombre/));
    await user.type(screen.getByLabelText(/^Nombre/), 'Tiendas 2');
    await user.click(screen.getByRole('button', { name: 'Guardar grupo' }));

    await waitFor(() => {
      expect(screen.getByLabelText(/^Prioridad/)).toHaveAccessibleDescription(
        expect.stringContaining('La prioridad va de 0 a 1000.'),
      );
    });
    expect(screen.getByText('El modo es Manual.')).toBeInTheDocument();
  });

  it('says a group that does not exist instead of an empty form', async () => {
    renderGroups('/configuracion/politicas/grupos/otro/editar', admin, []);

    expect(await screen.findByRole('alert')).toHaveTextContent('Ese grupo no existe.');
    expect(screen.queryByLabelText(/^Nombre/)).not.toBeInTheDocument();
  });

  it('gives today in the zone of the browser as an ISO date', () => {
    expect(todayOf(new Date(2027, 0, 5, 23, 30))).toBe('2027-01-05');
  });
});
