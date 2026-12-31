import type { ApprovalRouteView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { fireEvent } from '@testing-library/react';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (permissions: string[], tenantId = 't') => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId,
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: ['TenantAdmin'],
  permissions,
  permissionsOverOthers: permissions,
});
const CONFIGURES = ['Organization.View', 'Policy.View', 'Policy.Configure'];
/** Policy.Configure alone: it does not read the people (07: GET /users asks for Role.Manage). */
const configurer = tenantSession(CONFIGURES);
/** Policy.Configure and Role.Manage: the people are read and a specific user is offered. */
const manager = tenantSession([...CONFIGURES, 'Role.Manage']);

interface Reply {
  status: number;
  body?: unknown;
}

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', errors },
});

const LIST = '/api/v1/approval-routes';
const USERS = '/api/v1/users';
const NEW = '/configuracion/estructura/rutas/nueva';
const EDIT = '/configuracion/estructura/rutas/r1/version';

const person = (id: string, displayName: string) => ({
  id,
  displayName,
  status: 'Active',
  hasMfa: true,
  employeeId: null,
  roles: [],
});
const ANA = person('u-1', 'Ana Ruiz');
const BEATRIZ = person('u-2', 'Beatriz Soto');

/** The active people in two pages: Ana, then Beatriz. */
const twoPages = (cursor: string | null): Reply =>
  cursor === null
    ? { status: 200, body: { items: [ANA], nextCursor: 'p2' } }
    : { status: 200, body: { items: [BEATRIZ], nextCursor: null } };

const escalation = {
  mode: 'Escalation',
  window: 'PT1H30M',
  clock: 'Natural',
  destinations: ['HrOfScope'],
};

/** Version 1 of overtime at an employer whose optional level is Beatriz over 60 minutes, as the API answers it. */
const specific = {
  id: 'r1',
  subjectKind: 'Overtime',
  scopeType: 'Employer',
  scopeId: 'er-1',
  version: 1,
  validFrom: '2026-01-01',
  validTo: null,
  levels: [
    { level: 1, assignee: 'DirectManager' },
    { level: 2, assignee: 'SpecificUser', userId: 'u-2', when: { minutes: { gt: 60 } } },
  ],
  escalation,
  appliesAfterCutover: false,
  note: null,
  etag: 'W/"v1"',
} as unknown as ApprovalRouteView;

type Answer = Reply | Promise<Reply | undefined> | undefined;

/** The app against a fake API: the routes in `store`, an employer, the people (`users`) and the writes, which answer what `write` says, or 201 / 200. */
function renderApp(
  session: ReturnType<typeof tenantSession>,
  options: {
    path?: string;
    store?: ApprovalRouteView[];
    users?: (cursor: string | null, attempt: number) => Answer;
    write?: (attempt: number) => Answer;
  } = {},
) {
  const sent: { method: string; path: string; body: unknown; search: URLSearchParams }[] = [];
  const now = { session };
  const store = (options.store ?? []).map((one) => ({ ...one }));
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({ method, path: parsed.pathname, body, search: parsed.searchParams });
    const reply = (answer: Reply) => {
      const json = answer.body === undefined ? null : JSON.stringify(answer.body);
      const type = answer.status < 400 ? 'application/json' : 'application/problem+json';
      return new Response(json, {
        status: answer.status,
        headers: json === null ? {} : { 'content-type': type },
      });
    };
    const page = (items: unknown[]) => reply({ status: 200, body: { items, nextCursor: null } });
    if (method === 'GET' && parsed.pathname === USERS) {
      const attempt = sent.filter((one) => one.path === USERS).length;
      const cursor = parsed.searchParams.get('cursor');
      return reply((await options.users?.(cursor, attempt)) ?? twoPages(cursor));
    }

    if (method === 'POST' || method === 'PUT') {
      const answer = await options.write?.(sent.filter((one) => one.method === method).length);
      if (answer !== undefined) {
        return reply(answer);
      }

      return reply({
        status: method === 'POST' ? 201 : 200,
        body: { ...(body as object), id: 'r9', version: method === 'POST' ? 1 : 2 },
      });
    }

    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: now.session });
      case 'GET /api/v1/employers':
        return page([{ id: 'er-1', legalName: 'Comercial del Norte' }]);
      case `GET ${LIST}`:
        return page(store);
      default:
        return page([]);
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [options.path ?? NEW] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, now, queryClient };
}

type Sent = ReturnType<typeof renderApp>['sent'];
const userReads = (sent: Sent) => sent.filter((one) => one.path === USERS);
const writes = (sent: Sent) => sent.filter((one) => one.method === 'POST' || one.method === 'PUT');

type User = ReturnType<typeof userEvent.setup>;

const box = (name: RegExp) => screen.findByRole('combobox', { name });
const ASSIGNEE = /^Quién decide el nivel opcional/;
const PERSON = /^Usuario que decide el nivel opcional/;

/** Overtime of the employer from a day, with its optional level over 60 minutes and an escalation to HR; who decides it is left to the test. */
async function fillOvertime(user: User) {
  await user.selectOptions(await box(/^Tipo de solicitud/), 'Horas extra');
  await user.selectOptions(await box(/^Alcance/), 'Razón social');
  await user.selectOptions(
    await box(/^Razón social/),
    await screen.findByRole('option', { name: 'Comercial del Norte' }),
  );
  fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-03-01' } });
  await user.click(screen.getByRole('checkbox', { name: 'Agregar el nivel 2 opcional' }));
  await user.type(screen.getByRole('textbox', { name: /^Solo si son más de estos minutos/ }), '60');
  await user.type(screen.getByRole('textbox', { name: /^Plazo para decidir/ }), '1:30');
  await user.selectOptions(await box(/^Cómo se cuenta el plazo/), 'horas naturales');
  await user.selectOptions(await box(/^Primero/), 'RH del alcance');
}

const optionsOf = async (name: RegExp) =>
  within(await box(name))
    .getAllByRole('option')
    .map((option) => option.textContent);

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

/** What is said under the person: under its select, or under the notice of the people while they are not read whole. */
const personError = () => document.getElementById('ruta-editor-persona-error')?.textContent ?? '';

const GONE =
  'La persona elegida ya no aparece entre las personas activas de la organización. Elige a otra.';
const INCOMPLETE = 'No se pudo leer completa la lista de personas activas';

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-094, a specific user in the editor of a route (part 4k-2c)', () => {
  it('without Role.Manage, offers no specific user, says so neutrally and reads no people', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(configurer);
    await fillOvertime(user);

    expect(await optionsOf(ASSIGNEE)).toEqual(['Elige quién', 'Jefe del jefe', 'RH del alcance']);
    expect(
      screen.getByText(
        'Un usuario específico solo se puede elegir con el permiso para administrar los roles de las personas.',
      ),
    ).toBeVisible();
    expect(userReads(sent)).toHaveLength(0);
  });

  it('with Role.Manage, reads every active person once a specific user is chosen, and sends the one chosen', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(manager);
    await fillOvertime(user);
    expect(userReads(sent)).toHaveLength(0);

    await user.selectOptions(await box(ASSIGNEE), 'Usuario específico');
    expect(await optionsOf(PERSON)).toEqual(['Elige a la persona', 'Ana Ruiz', 'Beatriz Soto']);
    expect(
      userReads(sent).map((one) => [one.search.get('status'), one.search.get('cursor')]),
    ).toEqual([
      ['Active', null],
      ['Active', 'p2'],
    ]);
    await user.selectOptions(await box(PERSON), 'Beatriz Soto');
    await user.click(screen.getByRole('button', { name: 'Guardar la ruta' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect((writes(sent)[0]?.body as { levels: unknown[] }).levels[1]).toEqual({
      level: 2,
      assignee: 'SpecificUser',
      userId: 'u-2',
      policy: null,
      when: { minutes: { gt: 60 } },
    });
  });

  it('offers no partial list when a page of the people fails, sends nothing, and reads them whole again', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(manager, {
      users: (cursor, attempt) =>
        cursor !== null && attempt === 2 ? problem(503, 'Unavailable') : undefined,
    });
    await fillOvertime(user);
    await user.selectOptions(await box(ASSIGNEE), 'Usuario específico');

    expect(await screen.findByText(new RegExp(INCOMPLETE))).toBeVisible();
    expect(screen.queryByRole('combobox', { name: PERSON })).not.toBeInTheDocument();
    expect(screen.queryByText('Ana Ruiz')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar la ruta' }));
    await waitFor(() => {
      expect(personError()).toBe('Lee completa la lista de personas activas para elegir a una.');
    });
    expect(writes(sent)).toHaveLength(0);

    await user.click(screen.getByRole('button', { name: 'Leer otra vez las personas' }));
    expect(await optionsOf(PERSON)).toEqual(['Elige a la persona', 'Ana Ruiz', 'Beatriz Soto']);
    // The error said before the people were whole does not stay: the field says what is missing now.
    await waitFor(() => {
      expect(personError()).toBe('Elige a la persona que decide el nivel opcional.');
    });
    expect(
      screen.queryByText('Lee completa la lista de personas activas para elegir a una.'),
    ).not.toBeInTheDocument();
  });

  it('after a 404, reads the people again and keeps a chosen one that is no longer there, said as such and never sent', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(manager, {
      users: (cursor, attempt) =>
        attempt > 2
          ? { status: 200, body: { items: cursor === null ? [ANA] : [], nextCursor: null } }
          : undefined,
      write: () => problem(404, 'NotFound'),
    });
    await fillOvertime(user);
    await user.selectOptions(await box(ASSIGNEE), 'Usuario específico');
    await user.selectOptions(await box(PERSON), 'Beatriz Soto');
    await user.click(screen.getByRole('button', { name: 'Guardar la ruta' }));

    await waitFor(() => {
      expect(
        screen
          .getAllByRole('alert')
          .some((one) => one.textContent.includes('el usuario específico ya no está activo')),
      ).toBe(true);
    });
    await waitFor(() => {
      expect(userReads(sent)).toHaveLength(3);
    });
    const field = await box(PERSON);
    expect(within(field).getByRole('option', { selected: true })).toHaveTextContent(
      'Una persona que ya no aparece entre las activas',
    );
    await waitFor(() => {
      expect(personError()).toBe(GONE);
    });
    expect(screen.queryByText('Beatriz Soto')).not.toBeInTheDocument();
    expect(screen.queryByText('u-2')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Guardar la ruta' }));
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(writes(sent)).toHaveLength(1);
  });

  it('places the 400 of the user of a level under the person, with the focus there', async () => {
    const user = userEvent.setup();
    renderApp(manager, {
      write: () =>
        problem(400, 'ValidationFailed', {
          'levels[1].userId': ['Solo un nivel SpecificUser lleva userId, y siempre.'],
        }),
    });
    await fillOvertime(user);
    await user.selectOptions(await box(ASSIGNEE), 'Usuario específico');
    await user.selectOptions(await box(PERSON), 'Ana Ruiz');
    await user.click(screen.getByRole('button', { name: 'Guardar la ruta' }));

    await waitFor(() => {
      expect(personError()).toBe('Solo un nivel SpecificUser lleva userId, y siempre.');
    });
    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: PERSON })).toHaveFocus();
    });
  });

  it('asks no next page of the people once the epoch changed during the reading, and names nobody', async () => {
    const user = userEvent.setup();
    const gate = barrier();
    const { sent, now, queryClient } = renderApp(manager, {
      users: async (cursor) => {
        if (cursor === null) {
          await gate.held;
        }

        return undefined;
      },
    });
    await fillOvertime(user);
    await user.selectOptions(await box(ASSIGNEE), 'Usuario específico');
    await waitFor(() => {
      expect(userReads(sent)).toHaveLength(1);
    });

    // Another tenant, without Role.Manage: another epoch, whose editor offers no specific user.
    now.session = tenantSession(CONFIGURES, 't2');
    await queryClient.refetchQueries();
    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: /^Tipo de solicitud/ })).toHaveValue('');
    });
    gate.release();

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(userReads(sent).map((one) => one.search.get('cursor'))).toEqual([null]);
    expect(screen.queryByText('Ana Ruiz')).not.toBeInTheDocument();
  });
});

describe('UX-094, the next version of a route with a specific user (part 4k-2c)', () => {
  it('with Role.Manage, preloads the user of the version by name and sends it back as it is', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(manager, { path: EDIT, store: [specific] });
    const field = await box(PERSON);
    await waitFor(() => {
      expect(field).toHaveValue('u-2');
    });
    expect(within(field).getByRole('option', { selected: true })).toHaveTextContent('Beatriz Soto');
    fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-03-01' } });
    await user.click(screen.getByRole('button', { name: 'Guardar la versión' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect((writes(sent)[0]?.body as { levels: unknown }).levels).toEqual([
      { level: 1, assignee: 'DirectManager', userId: null, policy: null, when: null },
      {
        level: 2,
        assignee: 'SpecificUser',
        userId: 'u-2',
        policy: null,
        when: { minutes: { gt: 60 } },
      },
    ]);
  });

  it('after a 404, reads the people again without resetting what the person wrote', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(manager, {
      path: EDIT,
      store: [specific],
      write: () => problem(404, 'NotFound'),
    });
    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: PERSON })).toHaveValue('u-2');
    });
    fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-03-01' } });
    const window = screen.getByRole('textbox', { name: /^Plazo para decidir/ });
    await user.clear(window);
    await user.type(window, '2:00');
    await user.selectOptions(await box(PERSON), 'Ana Ruiz');
    await user.click(screen.getByRole('button', { name: 'Guardar la versión' }));

    await waitFor(() => {
      expect(userReads(sent)).toHaveLength(4);
    });
    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: PERSON })).toHaveValue('u-1');
    });
    expect(screen.getByRole('textbox', { name: /^Plazo para decidir/ })).toHaveValue('2:00');
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveValue('2027-03-01');
    expect(writes(sent)).toHaveLength(1);
  });

  it('without Role.Manage, does not preload it, says why neutrally and reads no people', async () => {
    const { sent } = renderApp(configurer, { path: EDIT, store: [specific] });
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Verlo y elegirlo pide el permiso para administrar los roles de las personas',
    );
    expect(screen.queryByRole('button', { name: 'Guardar la versión' })).not.toBeInTheDocument();
    expect(screen.queryByText('u-2')).not.toBeInTheDocument();
    expect(userReads(sent)).toHaveLength(0);
  });

  it('does not preload a version whose user is no longer among the active people, and offers to read them again', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(manager, {
      path: EDIT,
      store: [specific],
      users: (cursor, attempt) =>
        attempt === 1
          ? { status: 200, body: { items: cursor === null ? [ANA] : [], nextCursor: null } }
          : undefined,
    });
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'El usuario específico de esta versión ya no aparece entre las personas activas',
    );
    expect(screen.queryByRole('button', { name: 'Guardar la versión' })).not.toBeInTheDocument();
    expect(screen.queryByText('u-2')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Leer otra vez las personas' }));
    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: PERSON })).toHaveValue('u-2');
    });
    expect(writes(sent)).toHaveLength(0);
  });

  it('does not preload it while the people are read incompletely, and preloads it once read whole', async () => {
    const user = userEvent.setup();
    renderApp(manager, {
      path: EDIT,
      store: [specific],
      users: (cursor, attempt) =>
        cursor !== null && attempt === 2 ? problem(503, 'Unavailable') : undefined,
    });
    expect(await screen.findByRole('alert')).toHaveTextContent(INCOMPLETE);
    expect(screen.queryByRole('button', { name: 'Guardar la versión' })).not.toBeInTheDocument();
    expect(screen.queryByText('Ana Ruiz')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Leer otra vez las personas' }));
    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: PERSON })).toHaveValue('u-2');
    });
  });
});
