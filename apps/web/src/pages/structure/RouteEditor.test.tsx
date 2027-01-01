import type { ApprovalRouteDraft, ApprovalRouteView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient } from '@tanstack/react-query';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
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
const admin = tenantSession(
  ['TenantAdmin'],
  ['Organization.View', 'Policy.View', 'Policy.Configure'],
);
const hr = tenantSession(['HR'], ['Organization.View', 'Policy.View', 'Approval.Reassign']);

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
const LIST = '/api/v1/approval-routes';
const ROUTES = '/configuracion/estructura/rutas';
const NEW = `${ROUTES}/nueva`;

/** The app at a path against a fake API: the routes it saved, an employer, the people, and the creation, which answers what `create` says. */
function renderEditor(
  session: ReturnType<typeof tenantSession>,
  create?: (attempt: number) => Reply | typeof LOST | Promise<undefined> | undefined,
  path = NEW,
  employers: (attempt: number) => Reply | undefined = () => undefined,
  listed: (search: URLSearchParams) => Reply | Promise<Reply | undefined> | undefined = () =>
    undefined,
) {
  const sent: Sent[] = [];
  const now = { session };
  const stored: ApprovalRouteView[] = [];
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
    const page = (items: unknown[]) => reply({ status: 200, body: { items, nextCursor: null } });

    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: now.session });
      case 'GET /api/v1/employers': {
        const answer = employers(sent.filter((one) => one.path === '/api/v1/employers').length);
        return answer === undefined
          ? page([{ id: 'er-1', legalName: 'Comercial del Norte' }])
          : reply(answer);
      }
      case `GET ${LIST}`: {
        const answer = await listed(parsed.searchParams);
        return answer === undefined ? page(stored) : reply(answer);
      }
      case `POST ${LIST}`: {
        // An answer held by the test (a promise) comes when the test releases it, and then does what the API does.
        const answer = await create?.(posts(sent).length);
        if (answer === LOST) {
          return Promise.reject(new TypeError('Failed to fetch'));
        }

        if (answer !== undefined) {
          return reply(answer);
        }

        const draft = body as ApprovalRouteDraft;
        const view = {
          ...draft,
          id: `r${String(stored.length + 1)}`,
          version: 1,
          validTo: null,
          appliesAfterCutover: false,
          note: null,
          etag: 'W/"1"',
        } as ApprovalRouteView;
        stored.push(view);
        return reply({ status: 201, body: view });
      }
      default:
        return page([]);
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, router, queryClient, now };
}

const posts = (sent: Sent[]) =>
  sent.filter((request) => request.method === 'POST' && request.path === LIST);

const keysOf = (sent: Sent[]) => posts(sent).map((post) => post.headers.get('Idempotency-Key'));

type User = ReturnType<typeof userEvent.setup>;

const choose = async (user: User, label: RegExp, option: string) => {
  await user.selectOptions(await screen.findByRole('combobox', { name: label }), option);
};

/** Overtime of an employer from a day, with its escalation of 1 h 30 min to the manager of the manager and then HR: a form ready to send. */
async function fillOvertime(user: User) {
  await choose(user, /^Tipo de solicitud/, 'Horas extra');
  await choose(user, /^Alcance/, 'Razón social');
  await user.selectOptions(
    await screen.findByRole('combobox', { name: /^Razón social/ }),
    await screen.findByRole('option', { name: 'Comercial del Norte' }),
  );
  firstDay('2027-03-01');
  await user.type(screen.getByRole('textbox', { name: /^Plazo para decidir/ }), '1:30');
  await choose(user, /^Cómo se cuenta el plazo/, 'horas naturales');
  await choose(user, /^Primero/, 'Jefe del jefe');
  await choose(user, /^Después/, 'RH del alcance');
}

const firstDay = (day: string) => {
  fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: day } });
};

const submit = async (user: User) => {
  await user.click(await screen.findByRole('button', { name: 'Guardar la ruta' }));
};

const result = () => screen.getByRole('status', { name: 'Resultado de guardar la ruta' });

/** Back at the list, which says what happened in its live region, with the focus. */
async function backAtList(router: ReturnType<typeof renderEditor>['router'], says: string) {
  const said = await screen.findByRole('status', { name: 'Resultado del último cambio' });
  expect(router.state.location.pathname).toBe(ROUTES);
  expect(said).toHaveTextContent(says);
  await waitFor(() => {
    expect(said).toHaveFocus();
  });
}

/** The notice of the list once a route is saved: neutral, with no name of the route (comment 8260033446 of #603). */
const SAVED = 'Se guardó la ruta; ya está en la lista.';

const escalation = {
  mode: 'Escalation',
  window: 'PT1H30M',
  clock: 'Natural',
  destinations: ['ManagerOfManager', 'HrOfScope'],
  leadBeforeStart: null,
  notify: null,
};

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-094, a new route of approval', () => {
  it('is offered from the list to whoever configures, and is neither offered nor opened to HR', async () => {
    const user = userEvent.setup();
    const { router } = renderEditor(admin, undefined, ROUTES);
    await user.click(await screen.findByRole('link', { name: 'Nueva ruta' }));
    expect(router.state.location.pathname).toBe(NEW);
    expect(await screen.findByRole('heading', { level: 1, name: 'Nueva ruta' })).toBeVisible();

    cleanup();
    const { sent } = renderEditor(hr);
    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(sent.filter((request) => request.path === LIST)).toHaveLength(0);
  });

  it('says what is missing under each field and in the summary, with the focus on the first, and sends nothing', async () => {
    const user = userEvent.setup();
    const { sent } = renderEditor(admin);
    await submit(user);

    expect(await screen.findByRole('alert')).toHaveTextContent('Elige el tipo de solicitud.');
    expect(screen.getByRole('combobox', { name: /^Tipo de solicitud/ })).toHaveFocus();
    expect(screen.getByRole('combobox', { name: /^Alcance/ })).toHaveAccessibleDescription(
      'Elige el alcance.',
    );
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveAccessibleDescription(
      /Escribe el primer día\.$/,
    );
    expect(posts(sent)).toHaveLength(0);
  });

  it('repeats the rules of the API for the optional level and the escalation of RN-203, and sends nothing', async () => {
    const user = userEvent.setup();
    const { sent } = renderEditor(admin);
    await fillOvertime(user);
    await user.click(screen.getByRole('checkbox', { name: 'Agregar el nivel 2 opcional' }));
    await user.type(
      screen.getByRole('textbox', { name: /^Solo si son más de estos minutos/ }),
      '1.5',
    );
    await user.clear(screen.getByRole('textbox', { name: /^Plazo para decidir/ }));
    await user.type(screen.getByRole('textbox', { name: /^Plazo para decidir/ }), '0:00');
    await choose(user, /^Después/, 'Jefe del jefe');
    await submit(user);

    const summary = await screen.findByRole('alert');
    expect(
      within(summary)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual([
      'Elige quién decide el nivel opcional.',
      'El umbral es un número entero de 0 a 2147483647.',
      'El plazo es de más de 0 minutos.',
      'Avisa a lo más a dos destinos, sin repetir: el jefe del jefe y RH del alcance.',
    ]);
    expect(screen.getByRole('combobox', { name: /^Quién decide el nivel opcional/ })).toHaveFocus();
    expect(posts(sent)).toHaveLength(0);
  });

  it('creates version 1 with its optional level and goes back to the list, which says it with the focus', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderEditor(admin);
    await fillOvertime(user);
    expect(screen.getByText('Nivel 1: Jefe directo')).toHaveTextContent('(obligatorio)');
    await user.click(screen.getByRole('checkbox', { name: 'Agregar el nivel 2 opcional' }));
    const assignee = screen.getByRole('combobox', { name: /^Quién decide el nivel opcional/ });
    // A specific user waits for the search of the people of the tenant (`SUPUESTO` 237).
    expect(
      within(assignee)
        .getAllByRole('option')
        .map((one) => one.textContent),
    ).toEqual(['Elige quién', 'Jefe del jefe', 'RH del alcance']);
    await user.selectOptions(assignee, 'RH del alcance');
    await user.type(
      screen.getByRole('textbox', { name: /^Solo si son más de estos minutos/ }),
      '120',
    );
    await submit(user);

    await backAtList(router, SAVED);
    const [post] = posts(sent);
    expect(post?.body).toEqual({
      subjectKind: 'Overtime',
      scopeType: 'Employer',
      scopeId: 'er-1',
      validFrom: '2027-03-01',
      levels: [
        { level: 1, assignee: 'DirectManager', userId: null, policy: null, when: null },
        {
          level: 2,
          assignee: 'HrOfScope',
          userId: null,
          policy: null,
          when: { minutes: { gt: 120 } },
        },
      ],
      escalation,
    });
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    // The list is read again, with the new series.
    expect(await screen.findByRole('article', { name: /^Horas extra/ })).toBeVisible();
  });

  it.each([
    [
      'the notice of a medical leave at the whole organization',
      'Incapacidad',
      'Toda la organización',
      { level: 1, assignee: 'HrOfScope', userId: null, policy: null, when: null },
      {
        mode: 'NoticeOnly',
        window: null,
        clock: null,
        destinations: null,
        leadBeforeStart: null,
        notify: 'HrOfScope',
      },
    ],
    [
      'the lead of a permission',
      'Permiso para llegar tarde',
      'Toda la organización',
      { level: 1, assignee: 'DirectManager', userId: null, policy: null, when: null },
      { ...escalation, window: 'PT48H', destinations: ['HrOfScope'], leadBeforeStart: 'PT30M' },
    ],
  ] as const)('sends %s as the API reads it', async (_case, kind, scope, level, sentEscalation) => {
    const user = userEvent.setup();
    const { sent } = renderEditor(admin, () => problem(403, 'Forbidden'));
    await choose(user, /^Tipo de solicitud/, kind);
    await choose(user, /^Alcance/, scope);
    firstDay('2027-03-01');
    if (kind !== 'Incapacidad') {
      await user.type(screen.getByRole('textbox', { name: /^Plazo para decidir/ }), '48:00');
      await choose(user, /^Cómo se cuenta el plazo/, 'horas naturales');
      await choose(user, /^Primero/, 'RH del alcance');
      await user.type(screen.getByRole('textbox', { name: /^Anticipación/ }), '30');
    } else {
      expect(
        screen.queryByRole('textbox', { name: /^Plazo para decidir/ }),
      ).not.toBeInTheDocument();
    }

    await submit(user);
    await waitFor(() => {
      expect(posts(sent)).toHaveLength(1);
    });
    expect(posts(sent)[0]?.body).toMatchObject({
      scopeType: 'Tenant',
      scopeId: null,
      levels: [level],
      escalation: sentEscalation,
    });
  });

  it('places each error of a 400 under its field, with the focus on the first of the page, and the next attempt takes a new key', async () => {
    const user = userEvent.setup();
    const { sent } = renderEditor(admin, (attempt) =>
      attempt === 1
        ? problem(400, 'ValidationFailed', {
            'escalation.window': ['El plazo es de minutos enteros.'],
            scopeId: ['Indica la razón social.'],
            'levels[0].assignee': ['El nivel 1 es obligatorio.'],
            body: ['Falta algo.'],
          })
        : undefined,
    );
    await fillOvertime(user);
    await submit(user);

    const scope = await screen.findByRole('combobox', { name: /^Razón social/ });
    await waitFor(() => {
      expect(scope).toHaveFocus();
    });
    expect(scope).toHaveAccessibleDescription('Indica la razón social.');
    expect(
      screen.getByRole('textbox', { name: /^Plazo para decidir/ }),
    ).toHaveAccessibleDescription(/El plazo es de minutos enteros\.$/);
    expect(screen.getByRole('group', { name: 'Niveles' })).toHaveTextContent(
      'El nivel 1 es obligatorio.',
    );
    expect(screen.getByText('Falta algo.')).toBeVisible();

    await submit(user);
    await waitFor(() => {
      expect(posts(sent)).toHaveLength(2);
    });
    const [once, next] = keysOf(sent);
    expect(next).not.toBe(once);
  });

  it.each([
    ['a 404', problem(404, 'NotFound'), 'ya no está activo en la organización'],
    ['a 403', problem(403, 'Forbidden'), 'No tienes permiso para crear rutas.'],
    [
      'a route that exists',
      problem(409, 'ApprovalRouteExists'),
      'ya tiene una ruta en ese alcance',
    ],
    [
      'routes not provisioned',
      problem(409, 'ApprovalRoutesNotProvisioned'),
      'todavía se están preparando',
    ],
    ['a 422', problem(422, 'IdempotencyKeyReused'), 'No se pudo guardar la ruta.Código: 7F3K-2QXA'],
  ] as const)(
    'says why %s did not save it, with the focus on the result, and offers no retry',
    async (_case, answer, says) => {
      const user = userEvent.setup();
      const { router } = renderEditor(admin, () => answer);
      await fillOvertime(user);
      await submit(user);

      expect(await screen.findByRole('alert')).toHaveTextContent(says);
      expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
      await waitFor(() => {
        expect(result()).toHaveFocus();
      });
      expect(router.state.location.pathname).toBe(NEW);
    },
  );

  it.each([
    ['its answer was lost', LOST, 'No sabemos si la ruta se guardó'],
    ['the API failed', problem(500, 'InternalError'), 'Código: 7F3K-2QXA'],
    [
      'its first request is still running',
      { status: 409, body: { status: 409, code: 'Conflict' }, headers: { 'Retry-After': '1' } },
      'La ruta todavía se está guardando.',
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
      const { sent, router } = renderEditor(admin, (attempt) => (attempt === 1 ? first : held));
      await fillOvertime(user);
      await submit(user);
      const alert = await screen.findByRole('alert');
      expect(alert).toHaveTextContent(says);
      await user.click(within(alert).getByRole('button', { name: 'Intentar de nuevo' }));

      await waitFor(() => {
        expect(result()).toHaveTextContent('Guardando la ruta…');
      });
      expect(result()).toHaveFocus();
      release();
      await backAtList(router, SAVED);
      const [once, again] = keysOf(sent);
      expect(once).toMatch(UUID);
      expect(again).toBe(once);
      expect(posts(sent)[1]?.body).toEqual(posts(sent)[0]?.body);
    },
  );

  it('locks the form while it is sent, so a double click sends one body with one key', async () => {
    const user = userEvent.setup();
    let release: () => void = () => undefined;
    const held = new Promise<undefined>((resolve) => {
      release = () => {
        resolve(undefined);
      };
    });
    const { sent, router } = renderEditor(admin, () => held);
    await fillOvertime(user);
    await user.dblClick(screen.getByRole('button', { name: 'Guardar la ruta' }));

    await waitFor(() => {
      expect(result()).toHaveTextContent('Guardando la ruta…');
    });
    expect(screen.getByRole('combobox', { name: /^Alcance/ })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Guardar la ruta' })).toBeDisabled();
    release();
    await backAtList(router, SAVED);
    expect(posts(sent)).toHaveLength(1);
  });

  it('keeps the attempt after a lost answer: nothing can be changed or sent anew, only the same body again', async () => {
    const user = userEvent.setup();
    const { sent } = renderEditor(admin, (attempt) =>
      attempt === 1 ? LOST : problem(403, 'Forbidden'),
    );
    await fillOvertime(user);
    await submit(user);
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('mientras tanto no se puede cambiar');

    const scope = screen.getByRole('combobox', { name: /^Alcance/ });
    expect(scope).toBeDisabled();
    await user.selectOptions(scope, 'Toda la organización').catch(() => undefined);
    expect(scope).toHaveValue('Employer');
    await user.click(screen.getByRole('button', { name: 'Guardar la ruta' }));
    expect(posts(sent)).toHaveLength(1);

    await user.click(within(alert).getByRole('button', { name: 'Intentar de nuevo' }));
    await waitFor(() => {
      expect(posts(sent)).toHaveLength(2);
    });
    expect(keysOf(sent)[1]).toBe(keysOf(sent)[0]);
    expect(posts(sent)[1]?.body).toEqual(posts(sent)[0]?.body);
    // A definite answer ends the attempt: the form can be changed again.
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No tienes permiso para crear rutas.',
    );
    expect(screen.getByRole('combobox', { name: /^Alcance/ })).toBeEnabled();
  });

  /** The version 1 the API keeps for the body of `fillOvertime`, as the list gives it (without the absent members). */
  const kept = (overrides: Partial<ApprovalRouteView> = {}): ApprovalRouteView =>
    ({
      id: 'r9',
      subjectKind: 'Overtime',
      scopeType: 'Employer',
      scopeId: 'er-1',
      version: 1,
      validFrom: '2027-03-01',
      validTo: null,
      levels: [{ level: 1, assignee: 'DirectManager' }],
      escalation: {
        mode: 'Escalation',
        window: 'PT1H30M',
        clock: 'Natural',
        destinations: ['ManagerOfManager', 'HrOfScope'],
      },
      appliesAfterCutover: false,
      note: null,
      etag: 'W/"9"',
      ...overrides,
    }) as ApprovalRouteView;

  it.each([
    ['an equivalent route', [kept()], 'equivalent'],
    [
      'another route',
      [kept({ validFrom: '2027-04-01' })],
      'Ya hay una ruta de ese tipo en ese alcance, distinta',
    ],
    ['no route yet', [], 'Todavía no aparece una ruta de ese tipo en ese alcance'],
    ['a failed reading', null, 'No se pudo revisar si la ruta se guardó.'],
  ] as const)(
    'reads every page of the series of that kind and scope after a lost answer, and finds %s',
    async (_case, series, says) => {
      const user = userEvent.setup();
      const reads: URLSearchParams[] = [];
      const { sent, router } = renderEditor(
        admin,
        () => LOST,
        NEW,
        undefined,
        (search) => {
          if (search.get('subjectKind') === null) {
            return undefined;
          }

          reads.push(search);
          if (series === null) {
            return problem(503, 'Unavailable');
          }

          // Two pages: the first one empty, with its cursor.
          return search.get('cursor') === null
            ? { status: 200, body: { items: [], nextCursor: 'p2' } }
            : { status: 200, body: { items: series, nextCursor: null } };
        },
      );
      await fillOvertime(user);
      await submit(user);
      await user.click(
        within(await screen.findByRole('alert')).getByRole('button', {
          name: 'Revisar si se guardó',
        }),
      );

      if (says === 'equivalent') {
        await backAtList(router, 'Ya existe una ruta equivalente; aquí está en la lista.');
        expect(reads.map((one) => one.get('cursor'))).toEqual([null, 'p2']);
        expect(reads[0]?.get('scopeType')).toBe('Employer');
        expect(reads[0]?.get('scopeId')).toBe('er-1');
        expect(reads[0]?.get('subjectKind')).toBe('Overtime');
        expect(reads[0]?.get('date')).toBeNull();
        return;
      }

      const alert = await screen.findByRole('alert');
      await waitFor(() => {
        expect(alert).toHaveTextContent(says);
      });
      const frozen = series === null || series.length === 0;
      // Without the route, or without reading it, the first request may still commit: only the same body again, never another one.
      const scope = screen.getByRole('combobox', { name: /^Alcance/ });
      if (frozen) {
        expect(scope).toBeDisabled();
      } else {
        expect(scope).toBeEnabled();
      }

      expect(within(alert).queryByRole('button', { name: 'Intentar de nuevo' }) !== null).toBe(
        frozen,
      );
      expect(posts(sent)).toHaveLength(1);
    },
  );

  it('says nothing of a late answer once the page was left', async () => {
    const user = userEvent.setup();
    let release: () => void = () => undefined;
    const held = new Promise<undefined>((resolve) => {
      release = () => {
        resolve(undefined);
      };
    });
    const { router, sent } = renderEditor(admin, () => held);
    await fillOvertime(user);
    await submit(user);
    await waitFor(() => {
      expect(posts(sent)).toHaveLength(1);
    });
    await router.navigate('/reportes/descargas');
    await waitFor(() => {
      expect(
        screen.queryByRole('heading', { level: 1, name: 'Nueva ruta' }),
      ).not.toBeInTheDocument();
    });
    release();

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(router.state.location.pathname).toBe('/reportes/descargas');
  });

  it('forgets the attempt when the session changes, and says nothing of its late answer', async () => {
    const user = userEvent.setup();
    let release: () => void = () => undefined;
    const held = new Promise<undefined>((resolve) => {
      release = () => {
        resolve(undefined);
      };
    });
    const { router, sent, queryClient, now } = renderEditor(admin, () => held);
    await fillOvertime(user);
    await submit(user);
    await waitFor(() => {
      expect(posts(sent)).toHaveLength(1);
    });
    now.session = { ...admin, tenantId: 't2' };
    await queryClient.refetchQueries();
    // A new session mounts a new, empty form.
    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: /^Tipo de solicitud/ })).toHaveValue('');
    });
    release();

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(router.state.location.pathname).toBe(NEW);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: /^Tipo de solicitud/ })).toBeEnabled();
  });

  /** A promise the test releases, and a way to release it. */
  const barrier = () => {
    let release: () => void = () => undefined;
    const held = new Promise<undefined>((resolve) => {
      release = () => {
        resolve(undefined);
      };
    });
    return { held, release };
  };

  /** Pauses the invalidation of the list of routes until the test releases it; the rest goes on as before. */
  function pauseInvalidation() {
    const gate = barrier();
    let paused = 0;
    // The method itself, taken before the spy replaces it, applied below with the client that calls it.
    const real = Object.getOwnPropertyDescriptor(QueryClient.prototype, 'invalidateQueries')
      ?.value as QueryClient['invalidateQueries'];
    vi.spyOn(QueryClient.prototype, 'invalidateQueries').mockImplementation(function (
      this: QueryClient,
      ...args: Parameters<QueryClient['invalidateQueries']>
    ) {
      if (JSON.stringify(args[0]?.queryKey) === JSON.stringify([LIST])) {
        paused += 1;
        return gate.held.then(() => real.apply(this, args));
      }

      return real.apply(this, args);
    });
    return { release: gate.release, paused: () => paused };
  }

  it.each([
    ['the same session, which goes back to the list', 'same'],
    ['the page left', 'left'],
    ['another permission', 'permission'],
  ] as const)(
    'checks the attempt and its epoch again after the list is invalidated, before navigating: %s',
    async (_case, change) => {
      const user = userEvent.setup();
      const pause = pauseInvalidation();
      const { sent, router, queryClient, now } = renderEditor(admin);
      await fillOvertime(user);
      await submit(user);
      await waitFor(() => {
        expect(pause.paused()).toBe(1);
      });
      // The answer arrived; the list is still being invalidated, and the form stays locked.
      expect(screen.getByRole('combobox', { name: /^Alcance/ })).toBeDisabled();
      const reads = () => sent.filter((one) => one.method === 'GET' && one.path === LIST).length;
      const before = reads();

      if (change === 'left') {
        await router.navigate('/reportes/descargas');
        await waitFor(() => {
          expect(
            screen.queryByRole('heading', { level: 1, name: 'Nueva ruta' }),
          ).not.toBeInTheDocument();
        });
      } else if (change === 'permission') {
        now.session = { ...admin, permissions: [...admin.permissions, 'Approval.Decide'] };
        await queryClient.refetchQueries();
        await waitFor(() => {
          expect(screen.getByRole('combobox', { name: /^Tipo de solicitud/ })).toHaveValue('');
        });
      }

      pause.release();
      if (change === 'same') {
        await backAtList(router, SAVED);
        return;
      }

      await new Promise((resolve) => setTimeout(resolve, 50));
      expect(router.state.location.pathname).toBe(change === 'left' ? '/reportes/descargas' : NEW);
      expect(router.state.location.state).toBeNull();
      expect(reads()).toBe(before);
      expect(
        screen.queryByRole('status', { name: 'Resultado del último cambio' }),
      ).not.toBeInTheDocument();
    },
  );

  it('asks no next page of the series once the page was left between two pages', async () => {
    const user = userEvent.setup();
    const gate = barrier();
    const cursors: (string | null)[] = [];
    const { router } = renderEditor(
      admin,
      () => LOST,
      NEW,
      undefined,
      async (search) => {
        if (search.get('subjectKind') === null) {
          return undefined;
        }

        cursors.push(search.get('cursor'));
        await gate.held;
        // Two pages: the first one has the cursor of the second.
        return {
          status: 200,
          body: { items: [], nextCursor: search.get('cursor') === null ? 'p2' : null },
        };
      },
    );
    await fillOvertime(user);
    await submit(user);
    await user.click(
      within(await screen.findByRole('alert')).getByRole('button', {
        name: 'Revisar si se guardó',
      }),
    );
    await waitFor(() => {
      expect(cursors).toEqual([null]);
    });
    await router.navigate('/reportes/descargas');
    await waitFor(() => {
      expect(
        screen.queryByRole('heading', { level: 1, name: 'Nueva ruta' }),
      ).not.toBeInTheDocument();
    });
    gate.release();

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(cursors).toEqual([null]);
    expect(router.state.location.pathname).toBe('/reportes/descargas');
  });

  it.each([
    ['Intentar de nuevo', 'POST'],
    ['Revisar si se guardó', 'GET'],
  ] as const)(
    'acts once on a double click of "%s" before the page renders again',
    async (name, method) => {
      const user = userEvent.setup();
      const gate = barrier();
      const { sent } = renderEditor(
        admin,
        (attempt) => (attempt === 1 ? LOST : gate.held),
        NEW,
        undefined,
        async (search) => {
          if (search.get('subjectKind') === null) {
            return undefined;
          }

          await gate.held;
          return { status: 200, body: { items: [], nextCursor: null } };
        },
      );
      await fillOvertime(user);
      await submit(user);
      const button = within(await screen.findByRole('alert')).getByRole('button', { name });
      const count = () => sent.filter((one) => one.method === method && one.path === LIST).length;
      const start = count();
      act(() => {
        button.click();
        button.click();
      });

      await waitFor(() => {
        expect(count()).toBe(start + 1);
      });
      await new Promise((resolve) => setTimeout(resolve, 50));
      expect(count()).toBe(start + 1);
      gate.release();
    },
  );

  it('goes back to the list when it had been saved already and its answer was lost', async () => {
    const user = userEvent.setup();
    const { router } = renderEditor(admin, () => ({
      status: 409,
      body: { status: 409, code: 'Conflict' },
    }));
    await fillOvertime(user);
    await submit(user);

    await backAtList(router, 'Ya existe una ruta equivalente; aquí está en la lista.');
  });

  it('says when the employers could not be read, and reads them again on retry', async () => {
    const user = userEvent.setup();
    // Review 5109460191 of #602: the first read of the employers is refused (a 4xx is never retried by the client; a 5xx is, twice, and then fails
    // the same way); usePages never asks again by itself, so the page offers it.
    const { sent } = renderEditor(admin, undefined, NEW, (attempt) =>
      attempt === 1 ? problem(403, 'Forbidden') : undefined,
    );
    await choose(user, /^Tipo de solicitud/, 'Horas extra');
    await choose(user, /^Alcance/, 'Razón social');
    const failure = await screen.findByRole('alert');
    expect(failure).toHaveTextContent('7F3K');
    expect(
      within(screen.getByRole('combobox', { name: /^Razón social/ }))
        .getAllByRole('option')
        .map((one) => one.textContent),
    ).toEqual(['Elige uno']);

    await user.click(within(failure).getByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByRole('option', { name: 'Comercial del Norte' })).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(sent.filter((one) => one.path === '/api/v1/employers')).toHaveLength(2);
    expect(posts(sent)).toHaveLength(0);
  });

  it('asks to sign in again when the session ended, and offers no retry', async () => {
    const user = userEvent.setup();
    renderEditor(admin, () => problem(401, 'Unauthenticated'));
    await fillOvertime(user);
    await submit(user);

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(result()).toHaveFocus();
    });
  });
});

describe('UX-094, the notice of a saved route and the epoch (part 4k-3, comment 8260033446 of #603)', () => {
  const said = () => screen.getByRole('status', { name: 'Resultado del último cambio' });

  it.each([
    ['another tenant', { ...admin, tenantId: 't2' }],
    ['another person', { ...admin, userId: '0190a000-0000-7000-8000-000000000002' }],
  ])(
    'never shows the notice to %s after the session changes on the list, nor back and forward',
    async (_, next) => {
      const user = userEvent.setup();
      // The list of the new session is its own, held by the test and then empty, so the assertions see the tree of the new epoch and not the one of
      // the session before (recomendación técnica del asistente autorizado por Eduardo, comentario 8275174704 de #608): the heading both lists
      // share does not prove it.
      let release: () => void = () => undefined;
      const held = new Promise<undefined>((resolve) => {
        release = () => {
          resolve(undefined);
        };
      });
      let changed = false;
      const { router, now, queryClient } = renderEditor(
        admin,
        undefined,
        NEW,
        undefined,
        async () => {
          if (!changed) {
            return undefined;
          }

          await held;
          return { status: 200, body: { items: [], nextCursor: null } };
        },
      );
      await fillOvertime(user);
      await submit(user);
      await backAtList(router, SAVED);
      expect(screen.getAllByRole('article')).toHaveLength(1);
      // Read once: the history keeps neither the notice nor a name.
      await waitFor(() => {
        expect(router.state.location.state).toBeNull();
      });

      changed = true;
      now.session = next;
      // Inside act, so React commits the new epoch (a new list) before the assertions (the Frontend of #607 failed on f9deb51f without it).
      await act(async () => {
        await queryClient.refetchQueries();
      });
      await waitFor(() => {
        expect(screen.queryAllByRole('article')).toHaveLength(0);
      });
      expect(screen.queryByRole('heading', { name: 'Aún no hay rutas' })).not.toBeInTheDocument();
      release();
      expect(await screen.findByRole('heading', { name: 'Aún no hay rutas' })).toBeVisible();
      expect(screen.queryAllByRole('article')).toHaveLength(0);
      expect(said()).toHaveTextContent(/^$/);

      await router.navigate(-1);
      expect(await screen.findByRole('heading', { level: 1, name: 'Nueva ruta' })).toBeVisible();
      await router.navigate(1);
      expect(
        await screen.findByRole('heading', { level: 3, name: 'Rutas configuradas' }),
      ).toBeVisible();
      expect(router.state.location.pathname).toBe(ROUTES);
      expect(said()).toHaveTextContent(/^$/);
      expect(screen.queryByText(SAVED)).not.toBeInTheDocument();
    },
  );

  it('keeps the notice while the epoch is the same, and shows it once: not again back and forward', async () => {
    const user = userEvent.setup();
    const { router, now, queryClient } = renderEditor(admin);
    await fillOvertime(user);
    await submit(user);
    await backAtList(router, SAVED);

    now.session = { ...admin };
    await queryClient.refetchQueries();
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(said()).toHaveTextContent(SAVED);

    await router.navigate(-1);
    expect(await screen.findByRole('heading', { level: 1, name: 'Nueva ruta' })).toBeVisible();
    await router.navigate(1);
    expect(
      await screen.findByRole('heading', { level: 3, name: 'Rutas configuradas' }),
    ).toBeVisible();
    expect(said()).toHaveTextContent(/^$/);
  });
});
