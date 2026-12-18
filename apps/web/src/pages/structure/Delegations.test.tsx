import type { ApprovalDelegationParty, ApprovalDelegationView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { addDays, formatLocalDate } from '@jornada/ui-web';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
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
const auditor = tenantSession(['Auditor'], ['Organization.View']);

const person = (id: string, displayName: string | null): ApprovalDelegationParty => ({
  id,
  displayName,
});

const today = serverToday();

const delegation = (
  id: string,
  delegator: string,
  delegate: string | null,
  startDate: string,
  endDate: string,
  overrides: Partial<ApprovalDelegationView> = {},
): ApprovalDelegationView => ({
  id,
  delegator: person(`emp-${id}-1`, delegator),
  delegate: person(`emp-${id}-2`, delegate),
  startDate,
  endDate,
  subjectKinds: ['Vacation'],
  reassignPending: false,
  status: 'Active',
  etag: `W/"${id}-1"`,
  ...overrides,
});

/** Programmed, current from today, current until today, past, and ended before its first day: in the order of the API (07: newest first day first). */
const ended = delegation('d4', 'Diego Mora', 'Gabi Paz', addDays(today, 7), addDays(today, 12), {
  status: 'Ended',
});
const programmed = delegation('d2', 'Carla Díaz', null, addDays(today, 5), addDays(today, 9), {
  subjectKinds: ['NewKind', 'Leave'],
});
const current = delegation('d1', 'Ana López', 'Elena Vega', today, addDays(today, 3), {
  subjectKinds: ['Overtime', 'Vacation'],
  reassignPending: true,
});
const lastDay = delegation('d5', 'Hugo Sosa', 'Iris Luna', addDays(today, -3), today);
const past = delegation('d3', 'Beto Ruiz', 'Fer Gil', addDays(today, -10), addDays(today, -1));

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
  headers: Headers;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

/** An answer that never arrives (no connection), as `fetch` fails then. */
const LOST = 'lost';

const problem = (status: number, code: string): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000' },
});

/** The 409 `Conflict` of `IdempotencyKeyMiddleware` to the same key (07 §1.4): still running, with `Retry-After`; or done and its answer lost. */
const sameKeyRunning: Reply = {
  status: 409,
  body: { status: 409, code: 'Conflict' },
  headers: { 'Retry-After': '1' },
};
const sameKeyApplied: Reply = { status: 409, body: { status: 409, code: 'Conflict' } };

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const LIST = '/api/v1/approval-delegations';
const DELEGATIONS = '/configuracion/estructura/delegaciones';

/**
 * The app at a path against a fake API of the delegations: the list answers by pages of `pageSize` (the cursor is the index of the next item); an end
 * answers what `end` says for its attempt or does what the API does (with the etag the list read, the delegation ends and takes a new one; 412 if not).
 */
function renderDelegations(
  session: ReturnType<typeof tenantSession>,
  api: {
    delegations?: ApprovalDelegationView[];
    pageSize?: number;
    list?: (attempt: number) => Reply | undefined;
    end?: (attempt: number) => Reply | typeof LOST | undefined;
  } = {},
  path = DELEGATIONS,
) {
  const sent: Sent[] = [];
  const stored = [...(api.delegations ?? [])];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const headers = new Headers(init.headers);
    sent.push({ method, path: parsed.pathname, search: parsed.searchParams, headers });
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

    if (parsed.pathname === LIST && method === 'GET') {
      const answer = api.list?.(requests(sent, 'GET', LIST).length);
      if (answer !== undefined) {
        return reply(answer);
      }

      const size = api.pageSize ?? Number(parsed.searchParams.get('limit') ?? '50');
      const start = Number(parsed.searchParams.get('cursor') ?? '0');
      const next = start + size < stored.length ? String(start + size) : null;
      return reply({
        status: 200,
        body: { items: stored.slice(start, start + size), nextCursor: next },
      });
    }

    const endPath = /^\/api\/v1\/approval-delegations\/([^/]+)\/end$/.exec(parsed.pathname);
    if (endPath?.[1] !== undefined && method === 'POST') {
      const answer = api.end?.(sent.filter((request) => request.path === parsed.pathname).length);
      if (answer === LOST) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer !== undefined) {
        return reply(answer);
      }

      const index = stored.findIndex((item) => item.id === endPath[1]);
      const found = stored[index];
      if (found === undefined) {
        return reply(problem(404, 'NotFound'));
      }

      if (headers.get('If-Match') !== found.etag) {
        return reply(problem(412, 'PreconditionFailed'));
      }

      const done: ApprovalDelegationView = { ...found, status: 'Ended', etag: `${found.etag}2` };
      stored[index] = done;
      return reply({ status: 200, body: done });
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const ends = (sent: Sent[]) => sent.filter((request) => request.path.endsWith('/end'));

const cells = (row: HTMLElement) =>
  within(row)
    .getAllByRole('cell')
    .map((cell) => cell.textContent);

const range = (from: string, to: string) =>
  `Del ${formatLocalDate(from)} al ${formatLocalDate(to)}`;

const result = () => screen.getByRole('status', { name: 'Resultado de terminar la delegación' });

/** Asks to end the delegation of the delegator and the delegate named, and confirms it. */
async function endDelegation(
  user: ReturnType<typeof userEvent.setup>,
  delegator: string,
  delegate: string,
) {
  await user.click(
    await screen.findByRole('button', {
      name: `Terminar la delegación de ${delegator} en ${delegate}`,
    }),
  );
  const dialog = await screen.findByRole('dialog', {
    name: `¿Terminar la delegación de ${delegator} en ${delegate}?`,
  });
  await user.click(within(dialog).getByRole('button', { name: 'Terminar delegación' }));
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

describe('UX-094, the delegations of approvals', () => {
  it('shows the open delegations of every page with their days, kinds and pending, and the rest when asked', async () => {
    const user = userEvent.setup();
    const { sent } = renderDelegations(manager, {
      delegations: [ended, programmed, current, lastDay, past],
      pageSize: 1,
    });

    expect(await screen.findByRole('heading', { level: 2, name: 'Delegaciones' })).toBeVisible();
    expect(cells(await screen.findByRole('row', { name: /Ana López/ }))).toEqual([
      'Ana López',
      'Elena Vega',
      range(today, addDays(today, 3)),
      'Vacaciones, Horas extra',
      'También las pendientes',
      'Vigente',
      'Terminar',
    ]);
    expect(cells(await screen.findByRole('row', { name: /Carla Díaz/ }))).toEqual([
      'Carla Díaz',
      'Sin nombre',
      range(addDays(today, 5), addDays(today, 9)),
      'Permisos y licencias, NewKind',
      'Solo las nuevas',
      'Programada',
      'Terminar',
    ]);
    expect(cells(await screen.findByRole('row', { name: /Hugo Sosa/ }))).toContain('Vigente');
    expect(screen.queryByRole('row', { name: /Beto Ruiz/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('row', { name: /Diego Mora/ })).not.toBeInTheDocument();
    expect(requests(sent, 'GET', LIST).map((request) => request.search.get('cursor'))).toEqual([
      null,
      '1',
      '2',
      '3',
      '4',
    ]);

    await user.click(
      screen.getByRole('checkbox', { name: 'Ver también las concluidas y las terminadas' }),
    );

    expect(cells(screen.getByRole('row', { name: /Beto Ruiz/ }))).toEqual([
      'Beto Ruiz',
      'Fer Gil',
      range(addDays(today, -10), addDays(today, -1)),
      'Vacaciones',
      'Solo las nuevas',
      'Concluida',
      '',
    ]);
    expect(cells(screen.getByRole('row', { name: /Diego Mora/ })).slice(5)).toEqual([
      'Terminada',
      '',
    ]);
  });

  it('says there is no open delegation, and none at all once the rest is asked for', async () => {
    const user = userEvent.setup();
    renderDelegations(hr, { delegations: [] });

    expect(
      await screen.findByRole('heading', { name: 'No hay delegaciones activas ni programadas' }),
    ).toBeVisible();
    await user.click(
      screen.getByRole('checkbox', { name: 'Ver también las concluidas y las terminadas' }),
    );
    expect(screen.getByRole('heading', { name: 'Aún no hay delegaciones' })).toBeVisible();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('is a section of Estructura for whoever decides approvals over others', async () => {
    renderDelegations(hr);

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de Estructura' });
    expect(within(tabs).getByRole('link', { name: 'Delegaciones' })).toHaveAttribute(
      'aria-current',
      'page',
    );
  });

  it('is neither a section nor a page for whoever only reads the structure', async () => {
    renderDelegations(auditor, {}, '/configuracion/estructura');

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de Estructura' });
    expect(within(tabs).getByRole('link', { name: 'Equipos' })).toBeVisible();
    expect(within(tabs).queryByRole('link', { name: 'Delegaciones' })).not.toBeInTheDocument();

    cleanup();
    const { sent } = renderDelegations(auditor);
    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(requests(sent, 'GET', LIST)).toHaveLength(0);
  });

  it('asks to sign in again when the session of the list ended', async () => {
    renderDelegations(hr, { list: () => problem(401, 'Unauthorized') });

    expect(await screen.findByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(screen.getByRole('button', { name: 'Volver a entrar' })).toBeVisible();
  });

  it('reads the list again from its error, with the focus on the title of the section', async () => {
    const user = userEvent.setup();
    renderDelegations(hr, {
      delegations: [current],
      list: (attempt) => (attempt === 1 ? problem(403, 'Forbidden') : undefined),
    });

    await user.click(await screen.findByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByRole('row', { name: /Ana López/ })).toBeVisible();
    expect(screen.getByRole('heading', { level: 2, name: 'Delegaciones' })).toHaveFocus();
  });
});

describe('UX-094, the end of a delegation', () => {
  it('ends it after the confirmation with If-Match and its Idempotency-Key, and says so with the focus on the result', async () => {
    const user = userEvent.setup();
    const { sent } = renderDelegations(hr, { delegations: [programmed, current] });

    await endDelegation(user, 'Ana López', 'Elena Vega');

    await waitFor(() => {
      expect(result()).toHaveTextContent('Se terminó la delegación de Ana López en Elena Vega.');
    });
    await waitFor(() => {
      expect(result()).toHaveFocus();
    });
    const [request] = ends(sent);
    expect(request?.method).toBe('POST');
    expect(request?.path).toBe(`${LIST}/d1/end`);
    expect(request?.headers.get('If-Match')).toBe(current.etag);
    expect(request?.headers.get('Idempotency-Key')).toMatch(UUID);
    // The list is read again: the delegation ended is no longer open.
    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /Ana López/ })).not.toBeInTheDocument();
    });
    expect(screen.getByRole('row', { name: /Carla Díaz/ })).toBeVisible();
  });

  it('ends nothing when the confirmation is cancelled, and gives the focus back to its button', async () => {
    const user = userEvent.setup();
    const { sent } = renderDelegations(hr, { delegations: [current] });
    const button = await screen.findByRole('button', {
      name: 'Terminar la delegación de Ana López en Elena Vega',
    });

    await user.click(button);
    await user.click(await screen.findByRole('button', { name: 'Cancelar' }));

    await waitFor(() => {
      expect(button).toHaveFocus();
    });
    expect(ends(sent)).toHaveLength(0);
  });

  it.each([
    [
      'its answer was lost',
      LOST,
      'No sabemos si se terminó porque se perdió la respuesta. Intenta de nuevo: no se terminará dos veces.',
    ],
    [
      'its first request is still running',
      sameKeyRunning,
      'La delegación se sigue terminando. Intenta de nuevo en unos segundos.',
    ],
  ] as const)(
    'sends it again with the same key when %s, with the focus on the result, and the next end takes a new key',
    async (_case, first, says) => {
      const user = userEvent.setup();
      const { sent } = renderDelegations(hr, {
        delegations: [programmed, current],
        end: (attempt) => (attempt === 1 ? first : undefined),
      });

      await endDelegation(user, 'Ana López', 'Elena Vega');
      const alert = await screen.findByRole('alert');
      expect(alert).toHaveTextContent(says);
      await user.click(within(alert).getByRole('button', { name: 'Intentar de nuevo' }));

      await waitFor(() => {
        expect(result()).toHaveTextContent('Se terminó la delegación de Ana López en Elena Vega.');
      });
      expect(result()).toHaveFocus();
      await endDelegation(user, 'Carla Díaz', 'Sin nombre');
      await waitFor(() => {
        expect(ends(sent)).toHaveLength(3);
      });
      const [once, again, next] = ends(sent).map((request) =>
        request.headers.get('Idempotency-Key'),
      );
      expect(again).toBe(once);
      expect(ends(sent)[1]?.headers.get('If-Match')).toBe(current.etag);
      expect(next).not.toBe(once);
    },
  );

  it.each([
    [
      412,
      problem(412, 'PreconditionFailed'),
      'Alguien cambió esta delegación mientras la veías. La lista está actualizada: revísala y vuelve a intentarlo.',
      true,
    ],
    [
      409,
      problem(409, 'InvalidStateTransition'),
      'Esta delegación ya terminó o su último día ya pasó. La lista está actualizada.',
      true,
    ],
    [
      404,
      problem(404, 'NotFound'),
      'Esta delegación ya no existe o está fuera de tu alcance. La lista está actualizada.',
      true,
    ],
    [403, problem(403, 'Forbidden'), 'No tienes permiso para terminar delegaciones.', false],
    [
      422,
      problem(422, 'IdempotencyKeyReused'),
      'No se pudo terminar la delegación.Código: 7F3K-2QXA',
      false,
    ],
  ] as const)(
    'says why a %i did not end it, offers no retry, and the next attempt takes a new key',
    async (_status, answer, says, readsAgain) => {
      const user = userEvent.setup();
      const { sent } = renderDelegations(hr, {
        delegations: [current],
        end: (attempt) => (attempt === 1 ? answer : undefined),
      });

      await endDelegation(user, 'Ana López', 'Elena Vega');

      expect(await screen.findByRole('alert')).toHaveTextContent(says);
      expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
      await waitFor(() => {
        expect(result()).toHaveFocus();
      });
      await waitFor(() => {
        expect(requests(sent, 'GET', LIST)).toHaveLength(readsAgain ? 2 : 1);
      });
      await endDelegation(user, 'Ana López', 'Elena Vega');
      await waitFor(() => {
        expect(ends(sent)).toHaveLength(2);
      });
      const [once, next] = ends(sent).map((request) => request.headers.get('Idempotency-Key'));
      expect(next).not.toBe(once);
    },
  );

  it('says it had ended already when its answer was lost, and reads the list again', async () => {
    const user = userEvent.setup();
    const { sent } = renderDelegations(hr, {
      delegations: [current],
      end: () => sameKeyApplied,
    });

    await endDelegation(user, 'Ana López', 'Elena Vega');

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'La delegación ya se había terminado. La lista está actualizada.',
      );
    });
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    await waitFor(() => {
      expect(requests(sent, 'GET', LIST)).toHaveLength(2);
    });
  });

  it('asks to sign in again when the session ended, and offers no retry', async () => {
    const user = userEvent.setup();
    renderDelegations(hr, {
      delegations: [current],
      end: () => problem(401, 'Unauthorized'),
    });

    await endDelegation(user, 'Ana López', 'Elena Vega');

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(within(alert).getByRole('button', { name: 'Volver a entrar' })).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
  });
});
