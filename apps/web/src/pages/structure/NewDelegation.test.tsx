import type {
  ApprovalDelegationDraft,
  ApprovalDelegationView,
  EmployeeSummary,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { addDays } from '@jornada/ui-web';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { serverToday } from '../policies/group';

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
const hr = tenantSession(['HR'], ['Organization.View', 'Organization.Manage', 'Approval.Decide']);
const manager = tenantSession(['Manager'], ['Approval.Decide']);

const worker = (id: string, displayName: string, employeeNumber: string | null) =>
  ({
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
  }) satisfies EmployeeSummary;

/** Ana is the person of the session (the own record the API reads without a delegator); Carla, a manager of her scope; Beto decides in their place. */
const workers = [
  worker('emp-ana', 'Ana López', '0042'),
  worker('emp-beto', 'Beto Ruiz', null),
  worker('emp-carla', 'Carla Díaz', null),
];

const today = serverToday();

interface Sent {
  method: string;
  path: string;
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

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', errors },
});

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const LIST = '/api/v1/approval-delegations';
const DELEGATIONS = '/configuracion/estructura/delegaciones';
const NEW = `${DELEGATIONS}/nueva`;

/**
 * The app at a path against a fake API: the summaries of the workers (by the start of their name), the list of the delegations, and their creation,
 * which answers what `create` says for its attempt or does what the API does (the delegation, with the names, first in the list; without a delegator,
 * the own record of Ana).
 */
function renderNew(
  session: ReturnType<typeof tenantSession>,
  create?: (attempt: number) => Reply | typeof LOST | Promise<undefined> | undefined,
  path = NEW,
) {
  const sent: Sent[] = [];
  const stored: ApprovalDelegationView[] = [];
  const party = (id: string) => ({
    id,
    displayName: workers.find((item) => item.id === id)?.displayName ?? null,
  });
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({ method, path: parsed.pathname, body, headers: new Headers(init.headers) });
    const reply = (answer: Reply) => {
      const json = answer.body === undefined ? null : JSON.stringify(answer.body);
      const type = answer.status < 400 ? 'application/json' : 'application/problem+json';
      return Promise.resolve(
        new Response(json, {
          status: answer.status,
          headers: { ...(json === null ? {} : { 'content-type': type }), ...answer.headers },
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

    if (parsed.pathname === LIST && method === 'GET') {
      return reply({ status: 200, body: { items: stored, nextCursor: null } });
    }

    if (parsed.pathname === LIST && method === 'POST') {
      // An answer held by the test (a promise) comes when the test releases it, and then does what the API does.
      const answer = await create?.(requests(sent, 'POST', LIST).length);
      if (answer === LOST) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer !== undefined) {
        return reply(answer);
      }

      const draft = body as ApprovalDelegationDraft;
      const created: ApprovalDelegationView = {
        id: `d${String(stored.length + 1)}`,
        delegator: party(draft.delegatorEmployeeId ?? 'emp-ana'),
        delegate: party(draft.delegateEmployeeId ?? ''),
        startDate: draft.startDate ?? '',
        endDate: draft.endDate ?? '',
        subjectKinds: draft.subjectKinds ?? [],
        reassignPending: draft.reassignPending ?? false,
        status: 'Active',
        etag: 'W/"1"',
      };
      stored.unshift(created);
      return reply({ status: 201, body: created });
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const posts = (sent: Sent[]) => requests(sent, 'POST', LIST);

const keysOf = (sent: Sent[]) => posts(sent).map((post) => post.headers.get('Idempotency-Key'));

type User = ReturnType<typeof userEvent.setup>;

/** Finds a person with one of the two searches of the form and picks them. */
async function pick(user: User, search: string, results: string, name: string) {
  const box = await screen.findByRole('searchbox', { name: search });
  await user.clear(box);
  await user.type(box, name.split(' ')[0] ?? name);
  const found = screen.getByRole('group', { name: results });
  await user.click(await within(found).findByRole('radio', { name: new RegExp(`^${name}`) }));
}

const pickDelegate = (user: User, name: string) =>
  pick(user, 'Buscar a quien aprueba en su lugar', 'Aprueba en su lugar', name);

const lastDay = (day: string) => {
  fireEvent.change(screen.getByLabelText(/^Último día/), { target: { value: day } });
};

/** The own approvals of Ana to Beto, for two days from today, of vacations: a form ready to send. */
async function fillMine(user: User) {
  await user.click(await screen.findByRole('radio', { name: 'Las mías' }));
  await pickDelegate(user, 'Beto Ruiz');
  lastDay(addDays(today, 1));
  await user.click(screen.getByRole('checkbox', { name: 'Vacaciones' }));
}

const submit = async (user: User) => {
  await user.click(await screen.findByRole('button', { name: 'Registrar delegación' }));
};

const result = () => screen.getByRole('status', { name: 'Resultado de registrar la delegación' });

/** Back at the list, which says what happened in its live region, with the focus. */
async function backAtList(router: ReturnType<typeof renderNew>['router'], says: string) {
  const said = await screen.findByRole('status', { name: 'Resultado del último cambio' });
  expect(router.state.location.pathname).toBe(DELEGATIONS);
  expect(said).toHaveTextContent(says);
  await waitFor(() => {
    expect(said).toHaveFocus();
  });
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

describe('UX-094, the form of a new delegation', () => {
  it('is offered from the list to whoever also finds people', async () => {
    const user = userEvent.setup();
    const { router } = renderNew(hr, undefined, DELEGATIONS);

    await user.click(await screen.findByRole('link', { name: 'Nueva delegación' }));

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Nueva delegación' }),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe(NEW);
    expect(screen.getByLabelText(/^Primer día/)).toHaveValue(today);
  });

  it('is neither offered nor opened to a manager who does not find people, and asks nothing', async () => {
    const first = renderNew(manager, undefined, DELEGATIONS);
    expect(await screen.findByRole('heading', { level: 2, name: 'Delegaciones' })).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Nueva delegación' })).not.toBeInTheDocument();
    expect(requests(first.sent, 'GET', LIST)).toHaveLength(1);

    cleanup();
    const { sent } = renderNew(manager);
    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(
      sent.filter((request) => request.path !== '/api/v1/bff/session').map((r) => r.path),
    ).toEqual([]);
  });

  it('says what is missing under each field and in the summary, with the focus on the first, and sends nothing', async () => {
    const user = userEvent.setup();
    const { sent } = renderNew(hr);

    await submit(user);

    expect(await screen.findByText('Revisa 4 campos:')).toBeVisible();
    expect(screen.getByRole('radio', { name: 'Las mías' })).toHaveFocus();
    expect(screen.getByRole('radio', { name: 'Las mías' })).toHaveAccessibleDescription(
      'Elige de quién son las aprobaciones.',
    );
    expect(screen.getByRole('group', { name: 'Aprueba en su lugar' })).toHaveAccessibleDescription(
      'Elige en la búsqueda a quien aprueba en su lugar.',
    );
    const last = screen.getByLabelText(/^Último día/);
    expect(last).toHaveAttribute('aria-invalid', 'true');
    expect(last).toHaveAccessibleDescription('Ese día también se incluye. Elige el último día.');
    const vacation = screen.getByRole('checkbox', { name: 'Vacaciones' });
    expect(vacation).toHaveAttribute('aria-invalid', 'true');
    expect(vacation).toHaveAccessibleDescription('Elige al menos un tipo de solicitud.');
    expect(screen.getByLabelText(/^Primer día/)).toHaveAttribute('aria-invalid', 'false');
    expect(posts(sent)).toHaveLength(0);
  });

  it('refuses the manager as their own delegate and a last day before the first, as the API does', async () => {
    const user = userEvent.setup();
    const { sent } = renderNew(hr);

    await user.click(await screen.findByRole('radio', { name: 'Las de un jefe de mi alcance' }));
    await submit(user);
    expect(
      await screen.findByRole('group', { name: 'Jefe que delega' }),
    ).toHaveAccessibleDescription('Elige al jefe en la búsqueda.');

    await pick(user, 'Buscar al jefe', 'Jefe que delega', 'Carla Díaz');
    await pickDelegate(user, 'Carla Díaz');
    lastDay(addDays(today, -1));
    await user.click(screen.getByRole('checkbox', { name: 'Horas extra' }));
    await submit(user);

    const delegate = screen.getByRole('group', { name: 'Aprueba en su lugar' });
    await waitFor(() => {
      expect(within(delegate).getByRole('radio', { name: 'Carla Díaz' })).toHaveFocus();
    });
    expect(delegate).toHaveAccessibleDescription(
      'Elige a otra persona: nadie aprueba en su propio lugar.',
    );
    expect(screen.getByLabelText(/^Último día/)).toHaveAccessibleDescription(
      'Ese día también se incluye. El último día es el primero o uno posterior.',
    );
    expect(screen.getByText('Revisa 2 campos:')).toBeVisible();
    expect(posts(sent)).toHaveLength(0);
  });
});

describe('UX-094, registering a delegation', () => {
  it('sends the own approvals without a delegator and goes back to the list, which says it with the focus', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderNew(hr);

    await user.click(await screen.findByRole('radio', { name: 'Las mías' }));
    await pickDelegate(user, 'Beto Ruiz');
    lastDay(addDays(today, 3));
    // Checked out of order: the body keeps the order of the kinds.
    await user.click(screen.getByRole('checkbox', { name: 'Vacaciones' }));
    await user.click(screen.getByRole('checkbox', { name: 'Permiso para llegar tarde' }));
    await user.click(screen.getByRole('checkbox', { name: 'Pasarle también las pendientes' }));
    await submit(user);

    await backAtList(router, 'Se registró la delegación de Ana López en Beto Ruiz.');
    const [post] = posts(sent);
    expect(post?.body).toEqual({
      delegatorEmployeeId: null,
      delegateEmployeeId: 'emp-beto',
      startDate: today,
      endDate: addDays(today, 3),
      subjectKinds: ['LateArrivalPermission', 'Vacation'],
      reassignPending: true,
    });
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(await screen.findByRole('row', { name: /Ana López/ })).toHaveTextContent('Beto Ruiz');
  });

  it('sends the approvals of a manager of the scope found in the search', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderNew(hr);

    await user.click(await screen.findByRole('radio', { name: 'Las de un jefe de mi alcance' }));
    await pick(user, 'Buscar al jefe', 'Jefe que delega', 'Carla Díaz');
    await pickDelegate(user, 'Beto Ruiz');
    fireEvent.change(screen.getByLabelText(/^Primer día/), {
      target: { value: addDays(today, 2) },
    });
    lastDay(addDays(today, 2));
    await user.click(screen.getByRole('checkbox', { name: 'Viaje o comisión' }));
    await submit(user);

    await backAtList(router, 'Se registró la delegación de Carla Díaz en Beto Ruiz.');
    expect(posts(sent)[0]?.body).toEqual({
      delegatorEmployeeId: 'emp-carla',
      delegateEmployeeId: 'emp-beto',
      startDate: addDays(today, 2),
      endDate: addDays(today, 2),
      subjectKinds: ['BusinessTrip'],
      reassignPending: false,
    });
  });

  it('forgets the manager chosen before "Las mías", so coming back asks for one again and sends nothing unseen', async () => {
    const user = userEvent.setup();
    const { sent } = renderNew(hr);

    await user.click(await screen.findByRole('radio', { name: 'Las de un jefe de mi alcance' }));
    await pick(user, 'Buscar al jefe', 'Jefe que delega', 'Carla Díaz');
    await user.click(screen.getByRole('radio', { name: 'Las mías' }));
    await user.click(screen.getByRole('radio', { name: 'Las de un jefe de mi alcance' }));
    await pickDelegate(user, 'Beto Ruiz');
    lastDay(addDays(today, 2));
    await user.click(screen.getByRole('checkbox', { name: 'Viaje o comisión' }));
    await submit(user);

    expect(await screen.findByText('Revisa 1 campo:')).toBeVisible();
    expect(screen.getByRole('searchbox', { name: 'Buscar al jefe' })).toHaveValue('');
    expect(screen.getByRole('group', { name: 'Jefe que delega' })).toHaveAccessibleDescription(
      'Elige al jefe en la búsqueda.',
    );
    expect(posts(sent)).toHaveLength(0);
  });

  it('places each error of a 400 under its field, with the focus on the first of the page, and the next attempt takes a new key', async () => {
    const user = userEvent.setup();
    const { sent } = renderNew(hr, (attempt) =>
      attempt === 1
        ? problem(400, 'ValidationFailed', {
            startDate: [
              'La delegación empieza hoy o después, en la zona del centro de trabajo del jefe.',
            ],
            delegateEmployeeId: ['Delega en otra persona: nadie es su propio delegado.'],
          })
        : undefined,
    );

    await fillMine(user);
    await submit(user);

    await waitFor(() => {
      expect(screen.getByRole('radio', { name: 'Beto Ruiz' })).toHaveFocus();
    });
    expect(screen.getByRole('group', { name: 'Aprueba en su lugar' })).toHaveAccessibleDescription(
      'Delega en otra persona: nadie es su propio delegado.',
    );
    const first = screen.getByLabelText(/^Primer día/);
    expect(first).toHaveAttribute('aria-invalid', 'true');
    expect(first).toHaveAccessibleDescription(
      'Hoy o después, en la zona del centro de trabajo del jefe. La delegación empieza hoy o después, en la zona del centro de trabajo del jefe.',
    );
    expect(screen.getByText('Revisa 2 campos:')).toBeVisible();
    expect(screen.queryByRole('alert', { name: /No se pudo/ })).not.toBeInTheDocument();

    await submit(user);
    await waitFor(() => {
      expect(posts(sent)).toHaveLength(2);
    });
    const [once, next] = keysOf(sent);
    expect(next).not.toBe(once);
  });

  it('places the error of the own record of the person on whose approvals they are', async () => {
    const user = userEvent.setup();
    renderNew(hr, () =>
      problem(400, 'ValidationFailed', {
        delegatorEmployeeId: [
          'No tienes un expediente de trabajador: indica de qué jefe es la delegación.',
        ],
      }),
    );

    await fillMine(user);
    await submit(user);

    await waitFor(() => {
      expect(screen.getByRole('radio', { name: 'Las mías' })).toHaveFocus();
    });
    expect(screen.getByRole('radio', { name: 'Las mías' })).toHaveAccessibleDescription(
      'No tienes un expediente de trabajador: indica de qué jefe es la delegación.',
    );
  });

  it.each([
    [
      'an overlap',
      problem(409, 'ApprovalDelegationOverlap'),
      'El jefe ya delega uno de esos tipos en alguno de esos días. Termina esa delegación en la lista, o elige otros días o tipos.',
    ],
    [
      'a person without a labour relation in force',
      problem(409, 'InvalidStateTransition'),
      'El jefe o quien aprueba en su lugar no tiene una relación laboral vigente. Elige a otra persona.',
    ],
    [
      'a 404',
      problem(404, 'NotFound'),
      'El jefe o quien aprueba en su lugar ya no existe o está fuera de tu alcance. Búscalos de nuevo.',
    ],
    ['a 403', problem(403, 'Forbidden'), 'No tienes permiso para registrar delegaciones.'],
    [
      'a 422',
      problem(422, 'IdempotencyKeyReused'),
      'No se pudo registrar la delegación.Código: 7F3K-2QXA',
    ],
  ] as const)(
    'says why %s did not register it, with the focus on the result, offers no retry, and the next attempt takes a new key',
    async (_case, answer, says) => {
      const user = userEvent.setup();
      const { sent, router } = renderNew(hr, (attempt) => (attempt === 1 ? answer : undefined));

      await fillMine(user);
      await submit(user);

      expect(await screen.findByRole('alert')).toHaveTextContent(says);
      expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
      await waitFor(() => {
        expect(result()).toHaveFocus();
      });
      expect(router.state.location.pathname).toBe(NEW);

      await submit(user);
      await waitFor(() => {
        expect(posts(sent)).toHaveLength(2);
      });
      const [once, next] = keysOf(sent);
      expect(posts(sent)[1]?.body).toEqual(posts(sent)[0]?.body);
      expect(next).not.toBe(once);
    },
  );

  it.each([
    [
      'its answer was lost',
      LOST,
      'No sabemos si se registró porque se perdió la respuesta. Intenta de nuevo: no se registrará dos veces.',
    ],
    [
      'the API failed',
      problem(500, 'InternalError'),
      'No sabemos si se registró porque se perdió la respuesta. Intenta de nuevo: no se registrará dos veces.Código: 7F3K-2QXA',
    ],
    [
      'its first request is still running',
      { status: 409, body: { status: 409, code: 'Conflict' }, headers: { 'Retry-After': '1' } },
      'La delegación se sigue registrando. Intenta de nuevo en unos segundos.',
    ],
  ] as const)(
    'sends it again with the same key when %s, with the focus on the result while it is sent',
    async (_case, first, says) => {
      const user = userEvent.setup();
      let release: () => void = () => undefined;
      const held = new Promise<undefined>((resolve) => {
        release = () => {
          resolve(undefined);
        };
      });
      const { sent, router } = renderNew(hr, (attempt) => (attempt === 1 ? first : held));

      await fillMine(user);
      await submit(user);
      const alert = await screen.findByRole('alert');
      expect(alert).toHaveTextContent(says);
      await waitFor(() => {
        expect(result()).toHaveFocus();
      });
      await user.click(within(alert).getByRole('button', { name: 'Intentar de nuevo' }));

      // The button went away with the failure it retried: the focus waits in the result, which says it is being sent.
      await waitFor(() => {
        expect(result()).toHaveTextContent('Registrando la delegación…');
      });
      expect(result()).toHaveFocus();
      expect(screen.queryByRole('alert')).not.toBeInTheDocument();
      release();
      await backAtList(router, 'Se registró la delegación de Ana López en Beto Ruiz.');
      const [once, again] = keysOf(sent);
      expect(once).toMatch(UUID);
      expect(again).toBe(once);
      expect(posts(sent)[1]?.body).toEqual(posts(sent)[0]?.body);
    },
  );

  it('goes back to the list when it had been registered already and its answer was lost', async () => {
    const user = userEvent.setup();
    const { router } = renderNew(hr, () => ({
      status: 409,
      body: { status: 409, code: 'Conflict' },
    }));

    await fillMine(user);
    await submit(user);

    await backAtList(router, 'La delegación ya se había registrado. La lista está actualizada.');
  });

  it('asks to sign in again when the session ended, and offers no retry', async () => {
    const user = userEvent.setup();
    renderNew(hr, () => problem(401, 'Unauthenticated'));

    await fillMine(user);
    await submit(user);

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(within(alert).getByRole('button', { name: 'Volver a entrar' })).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(result()).toHaveFocus();
    });
  });
});
