import type { ApprovalRouteVersionDraft, ApprovalRouteView } from '@jornada/api-client';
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

interface Reply {
  status: number;
  body?: unknown;
}

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', errors },
});

const LIST = '/api/v1/approval-routes';
const ROUTES = '/configuracion/estructura/rutas';
const EDIT = `${ROUTES}/r1/version`;

const escalation = {
  mode: 'Escalation',
  window: 'PT1H30M',
  clock: 'Natural',
  destinations: ['ManagerOfManager', 'HrOfScope'],
};

/** Version 1 of overtime at an employer, as the API answers it (without its absent members), with its optional level of HR over 120 minutes. */
const v1: ApprovalRouteView = {
  id: 'r1',
  subjectKind: 'Overtime',
  scopeType: 'Employer',
  scopeId: 'er-1',
  version: 1,
  validFrom: '2026-01-01',
  validTo: null,
  levels: [
    { level: 1, assignee: 'DirectManager' },
    { level: 2, assignee: 'HrOfScope', when: { minutes: { gt: 120 } } },
  ],
  escalation,
  appliesAfterCutover: false,
  note: null,
  etag: 'W/"v1"',
} as unknown as ApprovalRouteView;

/** What the test sends: the first day, and a window of 2 h with the rest as it was. */
const sentDraft = {
  validFrom: '2027-03-01',
  levels: [
    { level: 1, assignee: 'DirectManager', userId: null, policy: null, when: null },
    { level: 2, assignee: 'HrOfScope', userId: null, policy: null, when: { minutes: { gt: 120 } } },
  ],
  escalation: { ...escalation, window: 'PT2H', leadBeforeStart: null, notify: null },
};

/** The successor the API writes for `draft` over `last`, which it closes that day (06 «Versiones y vigencias»). */
function successor(
  store: ApprovalRouteView[],
  draft: ApprovalRouteVersionDraft,
  id = `r${String(store.length + 1)}`,
): ApprovalRouteView {
  const [last] = store.slice(-1);
  if (last === undefined) {
    throw new Error('A series has a version.');
  }

  last.validTo = draft.validFrom;
  last.etag = `${last.etag}c`;
  const next = {
    ...last,
    id,
    version: Number(last.version) + 1,
    validFrom: draft.validFrom,
    validTo: null,
    levels: draft.levels,
    escalation: draft.escalation,
    etag: `W/"${id}"`,
  } as ApprovalRouteView;
  store.push(next);
  return next;
}

/** What a `PUT` does in the fake API: the API itself (`api`), the commit and then a lost answer, a lost answer before the commit, or another reply. */
type Put = 'api' | 'commitThenLose' | 'lose' | Reply | Promise<undefined>;

/**
 * The app at a path against a fake API with the series of `initial`: the employer, the reads of the routes (a filtered read in two pages, which
 * `series` may replace) and the `PUT`, which does what `put` says for each one, in order.
 */
function renderVersion(
  session: ReturnType<typeof tenantSession>,
  put: (attempt: number, store: ApprovalRouteView[]) => Put = () => 'api',
  options: {
    path?: string;
    initial?: ApprovalRouteView[];
    series?: (search: URLSearchParams) => Reply | Promise<Reply | undefined> | undefined;
  } = {},
) {
  const sent: {
    method: string;
    path: string;
    body: unknown;
    headers: Headers;
    search: URLSearchParams;
  }[] = [];
  const now = { session };
  const store = (options.initial ?? [v1]).map((one) => ({ ...one }));
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({
      method,
      path: parsed.pathname,
      body,
      headers: new Headers(init.headers),
      search: parsed.searchParams,
    });
    const reply = (answer: Reply) => {
      const json = answer.body === undefined ? null : JSON.stringify(answer.body);
      const type = answer.status < 400 ? 'application/json' : 'application/problem+json';
      return Promise.resolve(
        new Response(json, {
          status: answer.status,
          headers: json === null ? {} : { 'content-type': type },
        }),
      );
    };
    const page = (items: unknown[], nextCursor: string | null = null) =>
      reply({ status: 200, body: { items, nextCursor } });

    if (method === 'PUT' && parsed.pathname.startsWith(`${LIST}/`)) {
      const what = await put(puts(sent).length, store);
      const draft = body as ApprovalRouteVersionDraft;
      if (what === 'commitThenLose' || what === 'lose') {
        if (what === 'commitThenLose') {
          successor(store, draft);
        }

        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (what !== 'api' && what !== undefined) {
        return reply(what);
      }

      // The checks of `ApprovalRouteWriter.SaveAsync`, in its order.
      const last = store[store.length - 1] as ApprovalRouteView;
      if (parsed.pathname !== `${LIST}/${last.id}`) {
        return reply(problem(409, 'InvalidStateTransition'));
      }

      if (new Headers(init.headers).get('If-Match') !== last.etag) {
        return reply(problem(412, 'ConcurrencyConflict'));
      }

      return reply({ status: 200, body: successor(store, draft) });
    }

    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: now.session });
      case 'GET /api/v1/employers':
        return page([{ id: 'er-1', legalName: 'Comercial del Norte' }]);
      case `GET ${LIST}`: {
        if (parsed.searchParams.get('subjectKind') === null) {
          return page(store);
        }

        const answer = await options.series?.(parsed.searchParams);
        if (answer !== undefined) {
          return reply(answer);
        }

        // The series of the filters, in two pages: the first version alone, then the rest.
        const series = store.filter(
          (one) =>
            one.subjectKind === parsed.searchParams.get('subjectKind') &&
            one.scopeType === parsed.searchParams.get('scopeType') &&
            one.scopeId === parsed.searchParams.get('scopeId'),
        );
        return parsed.searchParams.get('cursor') === null
          ? page(series.slice(0, 1), 'p2')
          : page(series.slice(1));
      }
      default:
        return page([]);
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [options.path ?? EDIT] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, router, queryClient, now, store };
}

type Sent = ReturnType<typeof renderVersion>['sent'];

const puts = (sent: Sent) => sent.filter((one) => one.method === 'PUT');
const seriesReads = (sent: Sent) =>
  sent.filter(
    (one) => one.method === 'GET' && one.path === LIST && one.search.get('subjectKind') !== null,
  );

type User = ReturnType<typeof userEvent.setup>;

/** The new version: from a day, with a window of 2 h. */
async function fill(user: User) {
  const window = await screen.findByRole('textbox', { name: /^Plazo para decidir/ });
  fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-03-01' } });
  await user.clear(window);
  await user.type(window, '2:00');
}

const submit = async (user: User) => {
  await user.click(screen.getByRole('button', { name: 'Guardar la versión' }));
};

const windowBox = () => screen.getByRole('textbox', { name: /^Plazo para decidir/ });

/** Back at the list, which says it in its live region, with the focus. */
async function backAtList(router: ReturnType<typeof renderVersion>['router'], says: string) {
  const said = await screen.findByRole('status', { name: 'Resultado del último cambio' });
  expect(router.state.location.pathname).toBe(ROUTES);
  expect(said).toHaveTextContent(says);
  await waitFor(() => {
    expect(said).toHaveFocus();
  });
}

const SAVED = 'Se guardó la ruta; ya está en la lista.';
const EQUIVALENT = 'La versión equivalente ya existe; aquí está en la lista.';
const NOT_YET = 'No sabemos si la versión se guardó: no llegó la respuesta y todavía no aparece';
const DIFFERENT = 'La ruta ya tiene otra versión después de la que reemplazabas';
const STALE = 'La ruta cambió desde que la abriste.';

const alertButton = async (name: string) =>
  within(await screen.findByRole('alert')).getByRole('button', { name });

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

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-094, the next version of a route (part 4k-2b)', () => {
  it('opens from its series in the list, preloaded with the last version, and sends one PUT with its etag', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderVersion(admin, undefined, { path: ROUTES });
    await user.click(
      await screen.findByRole('link', {
        name: 'Nueva versión de Horas extra · Razón social: Comercial del Norte',
      }),
    );
    expect(router.state.location.pathname).toBe(EDIT);
    expect(await screen.findByText(/^Reemplaza a la versión 1/)).toBeVisible();
    // The kind and the scope are not controls: they do not change.
    expect(screen.queryByRole('combobox', { name: /^Tipo de solicitud/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('combobox', { name: /^Alcance/ })).not.toBeInTheDocument();
    expect(windowBox()).toHaveValue('1:30');
    expect(screen.getByRole('checkbox', { name: 'Agregar el nivel 2 opcional' })).toBeChecked();
    expect(screen.getByRole('textbox', { name: /^Solo si son más de estos minutos/ })).toHaveValue(
      '120',
    );
    expect(screen.getByRole('combobox', { name: /^Después/ })).toHaveValue('HrOfScope');
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveValue('');
    await fill(user);
    await submit(user);

    await backAtList(router, SAVED);
    const [only] = puts(sent);
    expect(puts(sent)).toHaveLength(1);
    expect(only?.path).toBe(`${LIST}/r1`);
    expect(only?.headers.get('If-Match')).toBe('W/"v1"');
    expect(only?.headers.get('Idempotency-Key')).toBeNull();
    expect(only?.body).toEqual(sentDraft);
  });

  it('replaces the last version of the series even when the address names an older one', async () => {
    const user = userEvent.setup();
    const v2 = { ...v1, id: 'r2', version: 2, validFrom: '2026-06-01', etag: 'W/"r2"' };
    const { sent, router } = renderVersion(admin, undefined, {
      initial: [{ ...v1, validTo: '2026-06-01' }, v2],
    });
    expect(await screen.findByText(/^Reemplaza a la versión 2/)).toBeVisible();
    await fill(user);
    await submit(user);

    await backAtList(router, SAVED);
    expect(puts(sent).map((one) => [one.path, one.headers.get('If-Match')])).toEqual([
      [`${LIST}/r2`, 'W/"r2"'],
    ]);
  });

  it('is neither offered nor opened to whoever does not configure', async () => {
    const { sent } = renderVersion(hr);
    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(sent.filter((one) => one.path === LIST)).toHaveLength(0);
  });

  it('does not offer a form for a version this editor cannot write back as it is (a policy it does not edit)', async () => {
    // The users of a `SpecificUser` level are part 4k-2c (`RouteSpecificUser.test.tsx`); a member this form does not write stays as it is.
    const other = {
      ...v1,
      levels: [{ ...v1.levels[0], policy: 'Other.policy' }, v1.levels[1]],
    } as ApprovalRouteView;
    renderVersion(admin, undefined, { initial: [other] });
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Esta versión tiene algo que este editor todavía no cambia.',
    );
    expect(screen.queryByRole('button', { name: 'Guardar la versión' })).not.toBeInTheDocument();
  });

  it.each([
    ['the answer lost after the commit', 'commitThenLose', EQUIVALENT],
    [
      'the answer lost after the commit, once a later version followed it',
      'later',
      'La versión equivalente ya existe, y la ruta ya tiene versiones posteriores',
    ],
    ['a 503 after another administrator saved the same version', 'same', EQUIVALENT],
  ] as const)(
    'reads the whole series again after %s, and says the equivalent version exists',
    async (_case, what, says) => {
      const user = userEvent.setup();
      const { sent, router } = renderVersion(admin, (_n, store) => {
        if (what === 'commitThenLose') {
          return 'commitThenLose';
        }

        successor(store, sentDraft);
        if (what === 'later') {
          // The successor is already superseded by a version 3.
          successor(store, { ...sentDraft, validFrom: '2027-06-01' });
          return 'lose';
        }

        return problem(503, 'Unavailable');
      });
      await fill(user);
      await submit(user);

      await backAtList(router, says);
      expect(puts(sent)).toHaveLength(1);
      const reads = seriesReads(sent);
      expect(reads.map((one) => one.search.get('cursor'))).toEqual([null, 'p2']);
      expect(reads[0]?.search.get('subjectKind')).toBe('Overtime');
      expect(reads[0]?.search.get('scopeType')).toBe('Employer');
      expect(reads[0]?.search.get('scopeId')).toBe('er-1');
      expect(reads.some((one) => one.search.get('date') !== null)).toBe(false);
    },
  );

  it('says the answer is unknown when the version is not there yet, keeps the form locked and sends nothing again', async () => {
    const user = userEvent.setup();
    const { sent } = renderVersion(admin, () => 'lose');
    await fill(user);
    await submit(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
    expect(windowBox()).toBeDisabled();
    expect(
      within(screen.getByRole('alert')).queryByRole('button', { name: /Intentar/ }),
    ).toBeNull();
    await user.click(await alertButton('Revisar otra vez'));
    expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
    expect(puts(sent)).toHaveLength(1);
  });

  it('finds the version of a request still on its way when it is checked again', async () => {
    const user = userEvent.setup();
    const { sent, router, store } = renderVersion(admin, () => 'lose');
    await fill(user);
    await submit(user);
    expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
    // The first request commits later.
    successor(store, sentDraft);
    await user.click(await alertButton('Revisar otra vez'));

    await backAtList(router, EQUIVALENT);
    expect(puts(sent)).toHaveLength(1);
  });

  it('lets a new explicit intent go only after "Recargar", with the etag read then', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderVersion(admin, (n) => (n === 1 ? 'lose' : 'api'));
    await fill(user);
    await submit(user);
    await user.click(await alertButton('Recargar'));
    await waitFor(() => {
      expect(windowBox()).toBeEnabled();
    });
    // Read again: the form starts over from the last version, without the day of before.
    expect(windowBox()).toHaveValue('1:30');
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveValue('');
    await fill(user);
    await submit(user);

    await backAtList(router, SAVED);
    expect(puts(sent).map((one) => one.headers.get('If-Match'))).toEqual(['W/"v1"', 'W/"v1"']);
  });

  it.each([
    [
      'confirmed late, then a 409 EffectiveDateConflict',
      true,
      problem(409, 'EffectiveDateConflict'),
    ],
    [
      'confirmed late, then a 400',
      true,
      problem(400, 'ValidationFailed', { validFrom: ['Mañana o después.'] }),
    ],
    [
      'never confirmed, then a 409 EffectiveDateConflict',
      false,
      problem(409, 'EffectiveDateConflict'),
    ],
    [
      'never confirmed, then a 400',
      false,
      problem(400, 'ValidationFailed', { validFrom: ['Mañana o después.'] }),
    ],
  ] as const)(
    '"Recargar" resolves the uncertain intent before with the series read then: %s',
    async (_case, confirmed, reply) => {
      const user = userEvent.setup();
      const { sent, store } = renderVersion(admin, (n) => (n === 1 ? 'lose' : reply));
      await fill(user);
      await submit(user);
      expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
      if (confirmed) {
        successor(store, sentDraft);
      }

      await user.click(await alertButton('Recargar'));
      await waitFor(() => {
        expect(windowBox()).toBeEnabled();
      });
      // The page shows the route as it is now: version 2, the one sent, when it was confirmed.
      expect(windowBox()).toHaveValue(confirmed ? '2:00' : '1:30');
      const found = 'Ya existe una versión equivalente a tu envío anterior';
      if (confirmed) {
        expect(screen.getByText(/^Reemplaza a la versión 2/)).toBeVisible();
        expect(
          screen.getByRole('status', { name: 'Resultado de guardar la versión' }),
        ).toHaveTextContent(found);
      }

      await fill(user);
      await submit(user);
      await waitFor(() => {
        expect(puts(sent)).toHaveLength(2);
      });
      const uncertain = 'todavía no sabemos si tu envío anterior se guardó';
      if (reply.status === 409) {
        expect(await screen.findByText(/Elige otro día\./)).toBeVisible();
      } else {
        await waitFor(() => {
          expect(screen.getByLabelText(/^Vigente desde/)).toHaveAccessibleDescription(
            /Mañana o después\.$/,
          );
        });
      }

      await new Promise((resolve) => setTimeout(resolve, 50));
      if (confirmed) {
        expect(screen.queryByText(new RegExp(uncertain))).not.toBeInTheDocument();
      } else {
        expect(screen.getByText(new RegExp(uncertain))).toBeVisible();
      }
    },
  );

  it.each([
    ['confirmed while "Recargar" reads, between the list and the series', 'between'],
    ['confirmed before "Recargar" (the usual order)', 'before'],
  ] as const)(
    'takes the base and the judgement of "Recargar" from one reading: %s',
    async (_case, when) => {
      const user = userEvent.setup();
      const gate = barrier();
      let reads = 0;
      const { sent, router, store } = renderVersion(admin, (n) => (n === 1 ? 'lose' : 'api'), {
        series: async () => {
          reads += 1;
          if (when === 'between' && reads === 3) {
            // The list was read again, with version 1 alone; the first request commits now, before the series is read (finding 5112441091 of #604).
            await gate.held;
          }

          return undefined;
        },
      });
      await fill(user);
      await submit(user);
      expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
      if (when === 'before') {
        successor(store, sentDraft);
      }

      await user.click(await alertButton('Recargar'));
      if (when === 'between') {
        await waitFor(() => {
          expect(reads).toBe(3);
        });
        successor(store, sentDraft);
        gate.release();
      }

      await waitFor(() => {
        expect(windowBox()).toBeEnabled();
      });
      // The base is the last version of that same reading: version 2, the one sent, with its etag.
      expect(screen.getByText(/^Reemplaza a la versión 2/)).toBeVisible();
      expect(windowBox()).toHaveValue('2:00');
      expect(
        screen.getByRole('status', { name: 'Resultado de guardar la versión' }),
      ).toHaveTextContent('Ya existe una versión equivalente a tu envío anterior');
      // B, explicit, with another window, on the last version and its etag.
      await fill(user);
      await user.clear(windowBox());
      await user.type(windowBox(), '3:00');
      await submit(user);

      await backAtList(router, SAVED);
      expect(puts(sent).map((one) => [one.path, one.headers.get('If-Match')])).toEqual([
        [`${LIST}/r1`, 'W/"v1"'],
        [`${LIST}/r2`, 'W/"r2"'],
      ]);
    },
  );

  it.each([
    ['still not there', 'notYet'],
    ['another version followed the one it replaced', 'different'],
  ] as const)(
    'says, without locking, what "Recargar" learnt of the uncertain intent before: %s',
    async (_case, what) => {
      const user = userEvent.setup();
      const { sent, store } = renderVersion(admin, (n) =>
        n === 1 ? 'lose' : problem(409, 'EffectiveDateConflict'),
      );
      await fill(user);
      await submit(user);
      expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
      if (what === 'different') {
        successor(store, { ...sentDraft, validFrom: '2027-02-01' });
      }

      await user.click(await alertButton('Recargar'));
      await waitFor(() => {
        expect(windowBox()).toBeEnabled();
      });
      const status = screen.getByRole('status', { name: 'Resultado de guardar la versión' });
      expect(status).toHaveTextContent(
        what === 'notYet'
          ? 'Todavía no sabemos si tu envío anterior se guardó'
          : 'Tu envío anterior no se guardó: la ruta ya tiene otra versión',
      );
      expect(screen.queryByRole('alert')).not.toBeInTheDocument();
      // The notice that asks to read again has its "Recargar", without locking (finding 5112724228 of the review of #604); the other one asks nothing.
      const again = screen.queryByRole('button', { name: 'Recargar' });
      expect(again !== null).toBe(what === 'notYet');
      if (again !== null) {
        const reads = seriesReads(sent).length;
        await user.click(again);
        await waitFor(() => {
          expect(seriesReads(sent).length).toBe(reads + 2);
        });
        await waitFor(() => {
          expect(
            screen.getByRole('status', { name: 'Resultado de guardar la versión' }),
          ).toHaveTextContent('Todavía no sabemos si tu envío anterior se guardó');
        });
        expect(windowBox()).toBeEnabled();
      }

      // The next refusal says the one before only while it is still uncertain.
      await fill(user);
      await submit(user);
      expect(await screen.findByText(/Elige otro día\./)).toBeVisible();
      expect(screen.queryByText(/todavía no sabemos si tu envío anterior se guardó/) !== null).toBe(
        what === 'notYet',
      );
      expect(puts(sent)).toHaveLength(2);
    },
  );

  /** Readings that conclude nothing of the intent (comment 8265059810 of #604): empty, without the version replaced, or with it closed and alone. */
  const inconclusive = {
    empty: [],
    withoutPredecessor: [{ ...v1, id: 'r7', version: 7, validFrom: '2026-09-01' }],
    closedAlone: [{ ...v1, validTo: '2027-03-01' }],
  } as const;
  const pageOf = (items: readonly unknown[]): Reply => ({
    status: 200,
    body: { items, nextCursor: null },
  });

  it.each(Object.keys(inconclusive) as (keyof typeof inconclusive)[])(
    'keeps the uncertain intent when "Revisar otra vez" reads a series that concludes nothing: %s',
    async (which) => {
      const user = userEvent.setup();
      let reads = 0;
      const { sent } = renderVersion(admin, () => 'lose', {
        series: () => {
          reads += 1;
          return reads > 2 ? pageOf(inconclusive[which]) : undefined;
        },
      });
      await fill(user);
      await submit(user);
      expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
      await user.click(await alertButton('Revisar otra vez'));

      // Not a conflict: the answer is still unknown, with "Revisar otra vez" and the form locked.
      const alert = await screen.findByRole('alert');
      await waitFor(() => {
        expect(alert).toHaveTextContent('no se pudo leer completa la ruta');
      });
      expect(alert).not.toHaveTextContent(DIFFERENT);
      expect(within(alert).getByRole('button', { name: 'Revisar otra vez' })).toBeVisible();
      expect(windowBox()).toBeDisabled();
      expect(puts(sent)).toHaveLength(1);
    },
  );

  it.each(Object.keys(inconclusive) as (keyof typeof inconclusive)[])(
    'keeps the base and the uncertain intent when "Recargar" reads a series that concludes nothing: %s',
    async (which) => {
      const user = userEvent.setup();
      let reads = 0;
      const { sent } = renderVersion(admin, () => 'lose', {
        series: () => {
          reads += 1;
          return reads > 2 ? pageOf(inconclusive[which]) : undefined;
        },
      });
      await fill(user);
      await submit(user);
      expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
      await user.click(await alertButton('Recargar'));

      const alert = await screen.findByRole('alert');
      await waitFor(() => {
        expect(alert).toHaveTextContent('No se pudo leer completa la ruta');
      });
      expect(alert).toHaveTextContent('todavía no sabemos si tu envío anterior se guardó');
      expect(screen.getByText(/^Reemplaza a la versión 1/)).toBeVisible();
      expect(windowBox()).toBeDisabled();
      expect(screen.queryByText(/Tu envío anterior no se guardó/)).toBeNull();
      expect(puts(sent)).toHaveLength(1);
    },
  );

  it('keeps the base when "Recargar" reads a series without the version the page had, with no uncertain intent', async () => {
    const user = userEvent.setup();
    const { sent } = renderVersion(admin, () => problem(409, 'EffectiveDateConflict'), {
      series: () => pageOf(inconclusive.withoutPredecessor),
    });
    await fill(user);
    await submit(user);
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Elige otro día.');
    await user.click(within(alert).getByRole('button', { name: 'Recargar' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('No se pudo leer completa la ruta');
    expect(screen.getByText(/^Reemplaza a la versión 1/)).toBeVisible();
    expect(puts(sent)).toHaveLength(1);
  });

  it('keeps the base and the uncertain intent before when "Recargar" cannot read the series whole', async () => {
    const user = userEvent.setup();
    let failing = false;
    const { sent, store } = renderVersion(admin, () => 'lose', {
      series: (search) =>
        failing && search.get('cursor') !== null ? problem(503, 'Unavailable') : undefined,
    });
    await fill(user);
    await submit(user);
    expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
    successor(store, sentDraft);
    failing = true;
    await user.click(await alertButton('Recargar'));

    // Nothing is promised: the form keeps the version it had, locked, and nothing of before is said as resolved.
    expect(await screen.findByRole('alert')).toHaveTextContent('No se pudo leer completa la ruta');
    expect(screen.getByRole('alert')).toHaveTextContent(
      'todavía no sabemos si tu envío anterior se guardó',
    );
    expect(screen.getByText(/^Reemplaza a la versión 1/)).toBeVisible();
    expect(windowBox()).toBeDisabled();
    expect(screen.queryByText(/Ya existe una versión equivalente a tu envío anterior/)).toBeNull();
    // Read whole the next time, it is resolved.
    failing = false;
    await user.click(await alertButton('Recargar'));
    expect(await screen.findByText(/^Reemplaza a la versión 2/)).toBeVisible();
    expect(
      screen.getByRole('status', { name: 'Resultado de guardar la versión' }),
    ).toHaveTextContent('Ya existe una versión equivalente a tu envío anterior');
    expect(puts(sent)).toHaveLength(1);
  });

  it('says nothing of a "Recargar" whose reading ends in another epoch', async () => {
    const user = userEvent.setup();
    const gate = barrier();
    let reads = 0;
    const { sent, store, queryClient, now } = renderVersion(admin, () => 'lose', {
      series: async () => {
        reads += 1;
        if (reads === 3) {
          await gate.held;
        }

        return undefined;
      },
    });
    await fill(user);
    await submit(user);
    expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
    await user.click(await alertButton('Recargar'));
    await waitFor(() => {
      expect(reads).toBe(3);
    });
    successor(store, sentDraft);
    now.session = { ...admin, permissions: [...admin.permissions, 'Approval.Decide'] };
    await queryClient.refetchQueries();
    await waitFor(() => {
      expect(windowBox()).toBeEnabled();
    });
    gate.release();

    await new Promise((resolve) => setTimeout(resolve, 50));
    // The new epoch reads the route as it is, on its own: nothing of the intent before, which it never had.
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.queryByText(/Ya existe una versión equivalente a tu envío anterior/)).toBeNull();
    expect(reads).toBe(3);
    expect(puts(sent)).toHaveLength(1);
  });

  it('does not say a new intent with another body was saved because the one before was', async () => {
    const user = userEvent.setup();
    const { sent, router, store } = renderVersion(admin, (n) => (n === 1 ? 'lose' : 'api'));
    await fill(user);
    await submit(user);
    await user.click(await alertButton('Recargar'));
    await waitFor(() => {
      expect(windowBox()).toBeEnabled();
    });
    // The first one commits late; the new one, with another window, gets 409 InvalidStateTransition.
    successor(store, sentDraft);
    await fill(user);
    await user.clear(windowBox());
    await user.type(windowBox(), '3:00');
    await submit(user);

    const alert = await screen.findByRole('alert');
    await waitFor(() => {
      expect(alert).toHaveTextContent(
        'Ya existe una versión equivalente a tu envío anterior; esta, distinta, no se guardó.',
      );
    });
    expect(router.state.location.pathname).toBe(EDIT);
    expect(windowBox()).toBeDisabled();
    expect(within(alert).getByRole('button', { name: 'Recargar' })).toBeVisible();
    expect(puts(sent)).toHaveLength(2);
  });

  it.each([
    ['the version it replaced, the same day and body (nothing written)', 'unchanged'],
    ['a shape it did not expect', 'unexpected'],
  ] as const)('reads a 200 with %s without saying it saved a version', async (_case, what) => {
    const user = userEvent.setup();
    const { sent, router } = renderVersion(admin, () => ({
      status: 200,
      body:
        what === 'unchanged'
          ? { ...v1, ...sentDraft }
          : { ...v1, ...sentDraft, id: 'r9', version: 5 },
    }));
    await fill(user);
    await submit(user);

    if (what === 'unchanged') {
      await backAtList(router, 'No hubo cambios; la versión ya existe.');
      expect(seriesReads(sent)).toHaveLength(0);
    } else {
      // Nothing written there: the series read for the frozen intent says it is not known.
      expect(await screen.findByRole('alert')).toHaveTextContent(NOT_YET);
      expect(router.state.location.pathname).toBe(EDIT);
      expect(seriesReads(sent)).toHaveLength(2);
    }

    expect(puts(sent)).toHaveLength(1);
  });

  /** Vacation of the whole organization: another series. */
  const t1 = {
    ...v1,
    id: 't1',
    subjectKind: 'Vacation',
    scopeType: 'Tenant',
    scopeId: null,
    levels: [{ level: 1, assignee: 'DirectManager' }],
    escalation: {
      mode: 'Escalation',
      window: 'PT48H',
      clock: 'Business',
      destinations: ['HrOfScope'],
    },
    etag: 'W/"t1"',
  } as unknown as ApprovalRouteView;

  it.each([
    ['with the base read', 'read'],
    ['with the PUT of the first one still pending', 'put'],
    ['with the reading of its series still pending', 'series'],
  ] as const)('starts over when the address names another route, %s', async (_case, pending) => {
    const user = userEvent.setup();
    const gate = barrier();
    const { sent, router } = renderVersion(
      admin,
      (n) =>
        n > 1 ? 'api' : pending === 'put' ? gate.held : pending === 'series' ? 'lose' : 'api',
      {
        initial: [v1, t1],
        series: async (search) => {
          if (pending === 'series' && search.get('subjectKind') === 'Overtime') {
            await gate.held;
          }

          return undefined;
        },
      },
    );
    expect(await screen.findByText(/^Horas extra/)).toBeVisible();
    if (pending !== 'read') {
      await fill(user);
      await submit(user);
      await waitFor(() => {
        expect(puts(sent)).toHaveLength(1);
      });
    }

    await router.navigate(`${ROUTES}/t1/version`);
    expect(await screen.findByText(/^Vacaciones · Toda la organización/)).toBeVisible();
    await waitFor(() => {
      expect(windowBox()).toHaveValue('48:00');
    });
    expect(windowBox()).toBeEnabled();
    gate.release();
    await new Promise((resolve) => setTimeout(resolve, 50));
    // The answer of the first route says nothing here and navigates nowhere.
    expect(router.state.location.pathname).toBe(`${ROUTES}/t1/version`);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();

    fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-03-01' } });
    await submit(user);
    await backAtList(router, SAVED);
    expect(puts(sent).map((one) => one.path)).toEqual([
      ...(pending === 'read' ? [] : [`${LIST}/r1`]),
      `${LIST}/t1`,
    ]);
  });

  it('reads the series for the uncertain intent when the new one gets a 409 or 412', async () => {
    const user = userEvent.setup();
    const { sent, router, store } = renderVersion(admin, (n) => (n === 1 ? 'lose' : 'api'));
    await fill(user);
    await submit(user);
    await user.click(await alertButton('Recargar'));
    await waitFor(() => {
      expect(windowBox()).toBeEnabled();
    });
    // The first request commits after the reload: the new intent is on a version that has a later one.
    successor(store, sentDraft);
    await fill(user);
    await submit(user);

    await backAtList(router, EQUIVALENT);
    expect(puts(sent)).toHaveLength(2);
  });

  it.each([
    ['409 EffectiveDateConflict', problem(409, 'EffectiveDateConflict'), false],
    [
      '400 under its field',
      problem(400, 'ValidationFailed', { validFrom: ['Mañana o después.'] }),
      false,
    ],
    ['403', problem(403, 'Forbidden'), false],
    ['404', problem(404, 'NotFound'), false],
    ['409 ApprovalRoutesNotProvisioned', problem(409, 'ApprovalRoutesNotProvisioned'), false],
    ['409 InvalidStateTransition', problem(409, 'InvalidStateTransition'), true],
    ['412', problem(412, 'ConcurrencyConflict'), true],
  ] as const)(
    'an uncertain intent that never commits, then "Recargar" and a new one with %s: reads the series only for a later version or a 412',
    async (_case, reply, reconciles) => {
      const user = userEvent.setup();
      const { sent } = renderVersion(admin, (n) => (n === 1 ? 'lose' : reply));
      await fill(user);
      await submit(user);
      await user.click(await alertButton('Recargar'));
      await waitFor(() => {
        expect(windowBox()).toBeEnabled();
      });
      const reads = seriesReads(sent).length;
      await fill(user);
      await submit(user);

      await waitFor(() => {
        expect(puts(sent)).toHaveLength(2);
      });
      if (reconciles) {
        // The earlier intent may have gone through: its series is read again, and it is still not there. The new one is said refused for sure, with
        // its own text, and the one before as uncertain (finding 5112552423 of the review of #604), never "no llegó la respuesta".
        const alert = await screen.findByRole('alert');
        await waitFor(() => {
          expect(alert).toHaveTextContent(
            reply.status === 412 ? STALE : 'Esta versión ya tiene una posterior.',
          );
        });
        expect(alert).toHaveTextContent('todavía no sabemos si tu envío anterior se guardó');
        expect(alert).not.toHaveTextContent(NOT_YET);
        expect(within(alert).getByRole('button', { name: 'Recargar' })).toBeVisible();
        expect(seriesReads(sent).length - reads).toBe(2);
        expect(windowBox()).toBeDisabled();
        return;
      }

      // A definite refusal of the new intent is said as it is and unlocks the form, without reading the series; the uncertain intent before is
      // never hidden and "Recargar" is always the way out (comment 8263284424 and finding 5112220832 of the review of #604).
      const says: Record<number, string> = {
        403: 'No tienes permiso para cambiar rutas.',
        404: 'La ruta o el usuario específico de un nivel ya no existe',
        409:
          (reply.body as { code: string }).code === 'EffectiveDateConflict'
            ? 'Elige otro día.'
            : 'No se pudo guardar la versión.',
      };
      if (reply.status === 400) {
        await waitFor(() => {
          expect(screen.getByLabelText(/^Vigente desde/)).toHaveAccessibleDescription(
            /Mañana o después\.$/,
          );
        });
        expect(screen.getByLabelText(/^Vigente desde/)).toHaveFocus();
      }

      // The alert of the result (a 400 also has the summary of its fields).
      const notice = await screen.findByText(/todavía no sabemos si tu envío anterior se guardó/);
      const alert = notice.closest<HTMLElement>('[role="alert"]');
      if (alert === null) {
        throw new Error('The notice is in an alert.');
      }
      if (reply.status !== 400) {
        expect(alert).toHaveTextContent(says[reply.status] ?? '');
      }

      expect(windowBox()).toBeEnabled();
      expect(seriesReads(sent).length).toBe(reads);
      await user.click(within(alert).getByRole('button', { name: 'Recargar' }));
      await waitFor(() => {
        expect(windowBox()).toHaveValue('1:30');
      });
    },
  );

  it.each([
    ['another administrator saved a version from another day', 'otherDay'],
    ['another administrator saved other levels', 'otherLevels'],
    ['another administrator saved another escalation', 'otherEscalation'],
    ['a 412 with no uncertain send before', 'stale'],
  ] as const)(
    '%s: says it, keeps the form locked and offers only "Recargar"',
    async (_case, what) => {
      const user = userEvent.setup();
      const { sent } = renderVersion(admin, (_n, store) => {
        if (what !== 'stale') {
          successor(store, {
            ...sentDraft,
            ...(what === 'otherDay' ? { validFrom: '2027-02-01' } : {}),
            ...(what === 'otherLevels' ? { levels: sentDraft.levels.slice(0, 1) } : {}),
            ...(what === 'otherEscalation'
              ? { escalation: { ...sentDraft.escalation, clock: 'Business' } }
              : {}),
          });
          return problem(502, 'BadGateway');
        }

        return problem(412, 'ConcurrencyConflict');
      });
      await fill(user);
      await submit(user);

      const alert = await screen.findByRole('alert');
      await waitFor(() => {
        expect(alert).toHaveTextContent(what === 'stale' ? STALE : DIFFERENT);
      });
      expect(windowBox()).toBeDisabled();
      expect(within(alert).queryByRole('button', { name: 'Revisar otra vez' })).toBeNull();
      expect(within(alert).getByRole('button', { name: 'Recargar' })).toBeVisible();
      expect(puts(sent)).toHaveLength(1);
      expect(seriesReads(sent)).toHaveLength(what === 'stale' ? 0 : 2);
    },
  );

  it.each([
    [
      'a second page that fails',
      (search: URLSearchParams) =>
        search.get('cursor') === null ? undefined : problem(503, 'Unavailable'),
    ],
    ['a reading refused with 403', () => problem(403, 'Forbidden')],
  ])('says the answer is unknown after %s, and sends nothing again', async (_case, series) => {
    const user = userEvent.setup();
    const { sent } = renderVersion(admin, () => 'commitThenLose', {
      series,
    });
    await fill(user);
    await submit(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No sabemos si la versión se guardó: no se pudo leer completa la ruta.',
    );
    expect(windowBox()).toBeDisabled();
    expect(puts(sent)).toHaveLength(1);
  });

  it.each([
    [
      '409 EffectiveDateConflict',
      problem(409, 'EffectiveDateConflict'),
      'debe empezar después del primer día',
    ],
    [
      '409 InvalidStateTransition',
      problem(409, 'InvalidStateTransition'),
      'Esta versión ya tiene una posterior.',
    ],
  ] as const)('says %s without reading the series', async (_case, reply, says) => {
    const user = userEvent.setup();
    const { sent } = renderVersion(admin, () => reply);
    await fill(user);
    await submit(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(says);
    // A first day refused leaves the form to change it; a later version locks it until "Recargar".
    if (reply.body && (reply.body as { code: string }).code === 'EffectiveDateConflict') {
      expect(windowBox()).toBeEnabled();
    } else {
      expect(windowBox()).toBeDisabled();
    }

    expect(seriesReads(sent)).toHaveLength(0);
  });

  it('places a 400 under its field and unlocks the form', async () => {
    const user = userEvent.setup();
    renderVersion(admin, () =>
      problem(400, 'ValidationFailed', { validFrom: ['Una versión empieza mañana o después.'] }),
    );
    await fill(user);
    await submit(user);

    await waitFor(() => {
      expect(screen.getByLabelText(/^Vigente desde/)).toHaveAccessibleDescription(
        /Una versión empieza mañana o después\.$/,
      );
    });
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveFocus();
    expect(windowBox()).toBeEnabled();
  });

  it('forgets the intent when the tenant changes: its late answer says nothing and nothing is sent again', async () => {
    const user = userEvent.setup();
    const gate = barrier();
    const { sent, router, queryClient, now } = renderVersion(admin, () => gate.held);
    await fill(user);
    await submit(user);
    await waitFor(() => {
      expect(puts(sent)).toHaveLength(1);
    });
    now.session = { ...admin, tenantId: 't2' };
    await queryClient.refetchQueries();
    await waitFor(() => {
      expect(windowBox()).toHaveValue('1:30');
    });
    gate.release();

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(router.state.location.pathname).toBe(EDIT);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(puts(sent)).toHaveLength(1);
    expect(seriesReads(sent)).toHaveLength(0);
  });

  it('keeps the form locked while the list is invalidated, and does not navigate if a permission changed meanwhile', async () => {
    const user = userEvent.setup();
    const gate = barrier();
    const real = Object.getOwnPropertyDescriptor(QueryClient.prototype, 'invalidateQueries')
      ?.value as QueryClient['invalidateQueries'];
    let paused = 0;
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
    const { router, queryClient, now } = renderVersion(admin);
    await fill(user);
    await submit(user);
    await waitFor(() => {
      expect(paused).toBe(1);
    });
    expect(windowBox()).toBeDisabled();
    now.session = { ...admin, permissions: [...admin.permissions, 'Approval.Decide'] };
    await queryClient.refetchQueries();
    // Another epoch mounts a new form, without the intent: unlocked, on the version read now.
    await waitFor(() => {
      expect(windowBox()).toBeEnabled();
    });
    gate.release();

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(router.state.location.pathname).toBe(EDIT);
    expect(router.state.location.state).toBeNull();
  });

  it('asks no next page of the series once the page was left between two pages', async () => {
    const user = userEvent.setup();
    const gate = barrier();
    const cursors: (string | null)[] = [];
    const { router } = renderVersion(admin, () => 'lose', {
      series: async (search) => {
        cursors.push(search.get('cursor'));
        await gate.held;
        return undefined;
      },
    });
    await fill(user);
    await submit(user);
    await waitFor(() => {
      expect(cursors).toEqual([null]);
    });
    await router.navigate('/reportes/descargas');
    await waitFor(() => {
      expect(
        screen.queryByRole('heading', { level: 1, name: 'Nueva versión' }),
      ).not.toBeInTheDocument();
    });
    gate.release();

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(cursors).toEqual([null]);
  });

  it.each(['Revisar otra vez', 'Recargar'])(
    'takes a double click on "%s" before the next render as one',
    async (name) => {
      const user = userEvent.setup();
      const { sent } = renderVersion(admin, () => 'lose');
      await fill(user);
      await submit(user);
      const button = await alertButton(name);
      await waitFor(() => {
        expect(screen.getByRole('alert')).toHaveTextContent(NOT_YET);
      });
      const reads = sent.filter((one) => one.method === 'GET' && one.path === LIST).length;
      act(() => {
        button.click();
        button.click();
      });

      await waitFor(() => {
        expect(
          sent.filter((one) => one.method === 'GET' && one.path === LIST).length,
        ).toBeGreaterThan(reads);
      });
      await new Promise((resolve) => setTimeout(resolve, 50));
      // One read: two pages of the series, or one of every route and the two pages of the series of the uncertain intent.
      expect(sent.filter((one) => one.method === 'GET' && one.path === LIST).length - reads).toBe(
        name === 'Recargar' ? 3 : 2,
      );
      expect(puts(sent)).toHaveLength(1);
    },
  );

  it('sends one PUT for a double click on "Guardar la versión"', async () => {
    const user = userEvent.setup();
    const gate = barrier();
    const { sent } = renderVersion(admin, () => gate.held);
    await fill(user);
    const button = screen.getByRole('button', { name: 'Guardar la versión' });
    act(() => {
      button.click();
      button.click();
    });
    await waitFor(() => {
      expect(puts(sent)).toHaveLength(1);
    });
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(puts(sent)).toHaveLength(1);
    gate.release();
    cleanup();
  });
});
