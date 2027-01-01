import type { ApprovalPreviewView, ApprovalRouteView, EmployeeSummary } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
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
  [
    'Organization.View',
    'Organization.Manage',
    'Policy.View',
    'Policy.Configure',
    'Approval.Reassign',
  ],
);
/** Reads the routes, but neither reassigns nor finds people: no simulator. */
const reader = tenantSession(['TenantAdmin'], ['Organization.View', 'Policy.Configure']);
/** Reads the routes and finds people, but does not reassign: no simulator. */
const readerFinder = tenantSession(
  ['TenantAdmin'],
  ['Organization.View', 'Organization.Manage', 'Policy.Configure'],
);
/** Reads the routes and reassigns, but does not find people: no simulator. */
const readerReassigner = tenantSession(
  ['TenantAdmin'],
  ['Organization.View', 'Policy.Configure', 'Approval.Reassign'],
);
/** HR with both permissions of the simulator, without Policy.Configure: the simulator alone (part 4k-3). */
const hr = tenantSession(
  ['HR'],
  ['Organization.View', 'Organization.Manage', 'Policy.View', 'Approval.Reassign'],
);
/** HR that finds people but does not reassign. */
const hrFinder = tenantSession(['HR'], ['Organization.View', 'Organization.Manage', 'Policy.View']);
/** HR that reassigns but does not find people. */
const hrReassigner = tenantSession(
  ['HR'],
  ['Organization.View', 'Policy.View', 'Approval.Reassign'],
);
/** HR with neither. */
const hrNeither = tenantSession(['HR'], ['Organization.View', 'Policy.View']);

const escalation = {
  mode: 'Escalation',
  window: 'PT48H',
  clock: 'Business',
  destinations: ['ManagerOfManager', 'HrOfScope'],
  leadBeforeStart: null,
  notify: null,
};

const level = (
  n: number,
  assignee: string,
  when: ApprovalRouteView['levels'][number]['when'] = null,
) => ({
  level: n,
  assignee,
  userId: null,
  policy: null,
  when,
});

const route = (
  id: string,
  subjectKind: string,
  overrides: Partial<ApprovalRouteView> = {},
): ApprovalRouteView => ({
  id,
  subjectKind,
  scopeType: 'Tenant',
  scopeId: null,
  version: 1,
  validFrom: '2027-01-01',
  validTo: null,
  levels: [level(1, 'DirectManager')],
  escalation,
  appliesAfterCutover: false,
  note: null,
  etag: `W/"${id}"`,
  ...overrides,
});

const CUTOVER_NOTE =
  'El nivel opcional se guarda en esta versión y se aplica solo a los flujos que se abran después del corte de aprobaciones de varios niveles.';

/** Vacations of the tenant in two versions, the medical leave with its notice, and the overtime of an employer: in the order of the API. */
const stored: ApprovalRouteView[] = [
  route('r1', 'Vacation', { validTo: '2027-02-01' }),
  route('r2', 'Vacation', {
    version: 2,
    validFrom: '2027-02-01',
    levels: [level(1, 'DirectManager'), level(2, 'HrOfScope', { days: { gt: 5 } })],
    appliesAfterCutover: true,
    note: CUTOVER_NOTE,
  }),
  route('r3', 'MedicalLeave', {
    levels: [level(1, 'HrOfScope')],
    escalation: {
      ...escalation,
      mode: 'NoticeOnly',
      window: null,
      clock: null,
      destinations: null,
      notify: 'HrOfScope',
    },
  }),
  route('r4', 'Overtime', {
    scopeType: 'Employer',
    scopeId: 'er-1',
    levels: [level(1, 'DirectManager'), level(2, 'ManagerOfManager', { minutes: { gt: 120 } })],
    escalation: {
      ...escalation,
      window: 'PT90M',
      clock: 'Natural',
      destinations: ['HrOfScope'],
      leadBeforeStart: 'PT60M',
    },
  }),
];

const worker = (id: string, displayName: string) =>
  ({
    id,
    displayName,
    givenNames: displayName.split(' ')[0] ?? '',
    familyName: displayName.split(' ')[1] ?? '',
    secondFamilyName: null,
    employeeNumber: '0042',
    employerId: null,
    workSiteId: null,
    departmentId: null,
    position: null,
    usesKioskOnly: false,
    status: 'Active',
    invitation: null,
  }) satisfies EmployeeSummary;

const ana = worker('emp-ana', 'Ana López');

const preview: ApprovalPreviewView = {
  potential: true,
  assumptions: [
    {
      code: 'ConditionalLevelsAssumedToApply',
      text: 'Cada nivel condicional se muestra como si su umbral se cumpliera.',
    },
    { code: 'DelegationsNotApplied', text: 'Las delegaciones no se aplican.' },
  ],
  employeeId: ana.id,
  subjectKind: 'Vacation',
  date: '2027-02-10',
  timeZone: 'America/Mexico_City',
  route: {
    id: 'r2',
    version: 2,
    scopeType: 'Tenant',
    scopeId: null,
    validFrom: '2027-02-01',
    validTo: null,
    appliesAfterCutover: true,
    note: CUTOVER_NOTE,
  },
  levels: [
    {
      configured: level(1, 'DirectManager'),
      assumedToApply: false,
      approver: {
        kind: 'DirectManager',
        employeeId: 'emp-beto',
        userId: null,
        displayName: 'Beto Ruiz',
      },
    },
    {
      configured: level(2, 'ManagerOfManager', { days: { gt: 5 } }),
      assumedToApply: true,
      approver: { kind: 'HrOfScope', employeeId: null, userId: null, displayName: null },
    },
  ],
  escalation,
};

interface Sent {
  path: string;
  search: URLSearchParams;
}

interface Reply {
  status: number;
  body?: unknown;
}

const problem = (status: number, code: string): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000' },
});

/** An answer that never arrives: the network failed. */
const LOST = Symbol('lost');

const LIST = '/api/v1/approval-routes';
const PREVIEW = `/api/v1/employees/${ana.id}/approval-preview`;
const ROUTES = '/configuracion/estructura/rutas';

/** The app at a path against a fake API: the routes answer by pages of `pageSize` (the cursor is the index of the next one). */
function renderRoutes(
  session: ReturnType<typeof tenantSession>,
  api: {
    routes?: ApprovalRouteView[];
    pageSize?: number;
    list?: (attempt: number) => Reply | undefined;
    preview?: (attempt: number) => Reply | typeof LOST | Promise<Reply> | undefined;
  } = {},
  path = ROUTES,
) {
  const sent: Sent[] = [];
  const now = { session };
  const all = api.routes ?? stored;
  vi.stubGlobal('fetch', async (url: string, init: RequestInit) => {
    const parsed = new URL(url, 'https://web.test');
    sent.push({ path: parsed.pathname, search: parsed.searchParams });
    const reply = (answer: Reply) =>
      Promise.resolve(
        new Response(answer.body === undefined ? null : JSON.stringify(answer.body), {
          status: answer.status,
          headers: {
            'content-type': answer.status < 400 ? 'application/json' : 'application/problem+json',
          },
        }),
      );
    const count = (pathname: string) => sent.filter((one) => one.path === pathname).length;
    if ((init.method ?? 'GET') !== 'GET') {
      return reply(problem(405, 'MethodNotAllowed'));
    }

    switch (parsed.pathname) {
      case '/api/v1/bff/session':
        return reply({ status: 200, body: now.session });
      case '/api/v1/employers':
        return reply({
          status: 200,
          body: { items: [{ id: 'er-1', legalName: 'Comercial del Norte' }], nextCursor: null },
        });
      case '/api/v1/employees': {
        const search = parsed.searchParams.get('search') ?? '';
        return reply({
          status: 200,
          body: {
            items: [ana].filter((one) => one.displayName.startsWith(search)),
            nextCursor: null,
          },
        });
      }
      case LIST: {
        const answer = api.list?.(count(LIST));
        if (answer !== undefined) {
          return reply(answer);
        }

        const size = api.pageSize ?? Number(parsed.searchParams.get('limit') ?? '50');
        const start = Number(parsed.searchParams.get('cursor') ?? '0');
        const next = start + size < all.length ? String(start + size) : null;
        return reply({
          status: 200,
          body: { items: all.slice(start, start + size), nextCursor: next },
        });
      }
      case PREVIEW: {
        // An answer held by the test (a promise) comes when the test releases it; a lost one is a failure of the network.
        const answer = await api.preview?.(count(PREVIEW));
        if (answer === LOST) {
          return Promise.reject(new TypeError('Failed to fetch'));
        }

        return reply(answer ?? { status: 200, body: preview });
      }
      default:
        return reply({ status: 200, body: { items: [], nextCursor: null } });
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, now, queryClient, router };
}

const ofPath = (sent: Sent[], path: string) => sent.filter((one) => one.path === path);

const series = (name: string) => screen.findByRole('article', { name });

const texts = (element: HTMLElement) =>
  within(element)
    .getAllByRole('listitem')
    .map((item) => item.textContent);

type User = ReturnType<typeof userEvent.setup>;

/** Finds Ana, picks the kind and asks. */
async function ask(user: User, kind = 'Vacaciones') {
  await user.type(await screen.findByRole('searchbox', { name: 'Buscar a la persona' }), 'Ana');
  await user.click(
    await within(screen.getByRole('group', { name: 'Persona' })).findByRole('radio', {
      name: /^Ana López/,
    }),
  );
  await user.selectOptions(screen.getByRole('combobox', { name: /^Tipo de solicitud/ }), kind);
  await user.click(screen.getByRole('button', { name: 'Ver a quién llegaría' }));
}

const resultHeading = () =>
  screen.findByRole('heading', { level: 4, name: /de Ana López, número/ });

/** The element that holds another one (the result holds its heading). */
function parentOf(element: HTMLElement): HTMLElement {
  if (element.parentElement === null) {
    throw new Error('The element has no parent.');
  }

  return element.parentElement;
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-094, the routes of approval', () => {
  it('lists every version of every page by kind and scope, with its days, levels, optional thresholds, escalation and cutover', async () => {
    const { sent } = renderRoutes(admin, { pageSize: 1 });

    const vacation = await series('Vacaciones · Toda la organización');
    const versions = within(vacation).getByRole('list', { name: 'Versiones' });
    expect(within(versions).getByText(/^Versión 1 ·/)).toHaveTextContent(
      'Versión 1 · Vigente del 01/01/2027 al 31/01/2027',
    );
    expect(within(versions).getByText(/^Versión 2 ·/)).toHaveTextContent(
      'Versión 2 · Vigente desde el 01/02/2027',
    );
    expect(within(versions).getAllByRole('list', { name: 'Niveles' }).map(texts)).toEqual([
      ['Nivel 1: Jefe directo'],
      ['Nivel 1: Jefe directo', 'Nivel 2: RH del alcance · Opcional: solo si son más de 5 días'],
    ]);
    expect(within(vacation).getAllByText(/^Si nadie decide:/)[0]?.parentElement).toHaveTextContent(
      'Si nadie decide: tras 48 h 00 min (horas laborables) avisa a Jefe del jefe y luego a RH del alcance.',
    );
    expect(within(vacation).getByText(CUTOVER_NOTE)).toHaveTextContent(
      `Después del corte: ${CUTOVER_NOTE}`,
    );

    expect(
      within(await series('Incapacidad · Toda la organización')).getByText(/^Si nadie decide:/)
        .parentElement,
    ).toHaveTextContent('Si nadie decide: no escala; al abrirse avisa a RH del alcance.');
    const overtime = await series('Horas extra · Razón social: Comercial del Norte');
    expect(texts(within(overtime).getByRole('list', { name: 'Niveles' }))).toEqual([
      'Nivel 1: Jefe directo',
      'Nivel 2: Jefe del jefe · Opcional: solo si son más de 120 minutos',
    ]);
    expect(within(overtime).getByText(/^Si nadie decide:/).parentElement).toHaveTextContent(
      'Si nadie decide: tras 1 h 30 min (horas naturales) avisa a RH del alcance. En un permiso, también avisa 1 h 00 min antes del inicio pedido.',
    );
    expect(ofPath(sent, LIST).map((one) => one.search.get('cursor'))).toEqual([
      null,
      '1',
      '2',
      '3',
    ]);
  });

  it('says there is no route yet', async () => {
    renderRoutes(admin, { routes: [] });

    expect(await screen.findByRole('heading', { name: 'Aún no hay rutas' })).toBeVisible();
  });

  it('is a section of Estructura for whoever reads the routes, with the list and the simulator', async () => {
    renderRoutes(admin);
    const tabs = await screen.findByRole('navigation', { name: 'Secciones de Estructura' });
    expect(within(tabs).getByRole('link', { name: 'Rutas' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(await series('Vacaciones · Toda la organización')).toBeVisible();
    expect(screen.getByRole('heading', { name: '¿A quién llegaría?' })).toBeVisible();
    expect(screen.getByRole('link', { name: 'Nueva ruta' })).toBeVisible();
  });

  it('asks to sign in again when the session of the list ended', async () => {
    renderRoutes(admin, { list: () => problem(401, 'Unauthorized') });

    expect(await screen.findByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(screen.getByRole('button', { name: 'Volver a entrar' })).toBeVisible();
  });

  it('reads the list again from its error, with the focus on the title of the section', async () => {
    const user = userEvent.setup();
    renderRoutes(admin, {
      list: (attempt) => (attempt === 1 ? problem(403, 'Forbidden') : undefined),
    });

    await user.click(await screen.findByRole('button', { name: 'Reintentar' }));

    expect(await series('Vacaciones · Toda la organización')).toBeVisible();
    expect(screen.getByRole('heading', { level: 2, name: 'Rutas' })).toHaveFocus();
  });

  it('has no simulator for whoever neither reassigns nor finds people', async () => {
    renderRoutes(reader);

    expect(await series('Vacaciones · Toda la organización')).toBeVisible();
    expect(screen.queryByRole('heading', { name: '¿A quién llegaría?' })).not.toBeInTheDocument();
  });

  it.each([
    ['finds people but does not reassign', readerFinder],
    ['reassigns but does not find people', readerReassigner],
  ])('has no simulator for whoever %s: it needs both permissions', async (_, session) => {
    renderRoutes(session);

    expect(await series('Vacaciones · Toda la organización')).toBeVisible();
    expect(screen.queryByRole('heading', { name: '¿A quién llegaría?' })).not.toBeInTheDocument();
  });
});

describe('UX-094, "¿A quién llegaría?"', () => {
  it('asks for the person and the kind before asking the API', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoutes(admin);

    await user.click(await screen.findByRole('button', { name: 'Ver a quién llegaría' }));

    expect(screen.getByText('Elige a la persona en la búsqueda.')).toBeVisible();
    expect(screen.getByText('Elige el tipo de solicitud.')).toBeVisible();
    expect(screen.getByRole('group', { name: 'Persona' })).toHaveFocus();
    expect(ofPath(sent, PREVIEW)).toHaveLength(0);
  });

  it('shows each level with who it would reach, a conditional one as if it held, one that falls to the next, and the assumptions', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoutes(admin);

    await ask(user);

    const heading = await resultHeading();
    expect(heading).toHaveTextContent('Vacaciones de Ana López, número 0042');
    await waitFor(() => {
      expect(heading).toHaveFocus();
    });
    expect(ofPath(sent, PREVIEW).map((one) => one.search.get('subjectKind'))).toEqual(['Vacation']);
    const result = parentOf(heading);
    expect(
      within(result).getByText(
        /^Con la ruta vigente el 10\/02\/2027 \(zona America\/Mexico_City\)/,
      ),
    ).toBeVisible();
    expect(within(result).getByText('Las delegaciones no se aplican.')).toBeVisible();
    expect(within(result).getByText(/^Ruta: versión 2 de Toda la organización/)).toHaveTextContent(
      'Ruta: versión 2 de Toda la organización · Vigente desde el 01/02/2027',
    );
    const [manager, second] = within(
      within(result).getByRole('list', { name: 'Niveles' }),
    ).getAllByRole('listitem');
    expect(manager).toHaveTextContent('Nivel 1: Jefe directoLlegaría a: Beto Ruiz (Jefe directo)');
    expect(second).toHaveTextContent('Nivel 2: Jefe del jefe');
    expect(second).toHaveTextContent('Llegaría a: RH del alcance');
    expect(second).toHaveTextContent(
      'No se resuelve como está configurado (Jefe del jefe): llegaría a quien sigue. La vista no dice el motivo.',
    );
    expect(second).toHaveTextContent(
      'Condicional: solo si son más de 5 días. Se muestra como si se cumpliera',
    );
    expect(within(result).getByText(CUTOVER_NOTE)).toBeVisible();
    expect(within(result).getByText(/^Si nadie decide:/).parentElement).toHaveTextContent(
      'tras 48 h 00 min (horas laborables)',
    );
  });

  it('says there is no route in force, with what the API assumes', async () => {
    const user = userEvent.setup();
    renderRoutes(admin, {
      preview: () => ({
        status: 200,
        body: {
          ...preview,
          assumptions: [
            { code: 'RoutesNotProvisioned', text: 'Las rutas todavía no están listas.' },
          ],
          route: null,
          levels: [],
          escalation: null,
        },
      }),
    });

    await ask(user, 'Incapacidad');

    const result = parentOf(await resultHeading());
    expect(
      await within(result).findByText(
        'No hay una ruta vigente hoy para este tipo de solicitud y esta persona.',
      ),
    ).toBeVisible();
    expect(within(result).getByText('Las rutas todavía no están listas.')).toBeVisible();
    expect(within(result).queryByRole('list', { name: 'Niveles' })).not.toBeInTheDocument();
  });

  it.each([
    [404, 'NotFound', 'Esta persona ya no existe o está fuera de tu alcance. Búscala de nuevo.'],
    [403, 'Forbidden', 'No tienes permiso para ver a quién llegaría una solicitud.'],
  ])('says why a %i gave no preview', async (status, code, said) => {
    const user = userEvent.setup();
    renderRoutes(admin, { preview: () => problem(status, code) });

    await ask(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(said);
    expect(screen.queryByRole('button', { name: 'Reintentar' })).not.toBeInTheDocument();
  });

  it('asks to sign in again when the session ended', async () => {
    const user = userEvent.setup();
    renderRoutes(admin, { preview: () => problem(401, 'Unauthorized') });

    await ask(user);

    expect(await screen.findByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
  });

  it('asks again from its error, with the focus on the result', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoutes(admin, {
      preview: (attempt) => (attempt === 1 ? problem(422, 'Unprocessable') : undefined),
    });

    await ask(user);
    await user.click(await screen.findByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByText(/^Llegaría a: Beto Ruiz/)).toBeVisible();
    expect(await resultHeading()).toHaveFocus();
    expect(ofPath(sent, PREVIEW)).toHaveLength(2);
  });
});

describe('UX-094, "¿A quién llegaría?" for HR (part 4k-3, PA-F2-004-68 (b))', () => {
  const STRUCTURE = '/configuracion/estructura';
  const NEW = `${ROUTES}/nueva`;

  it('has the tab, and the page holds the simulator alone: no list, no "Nueva ruta" and not one read of the routes', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoutes(hr, {}, STRUCTURE);
    await user.click(
      within(await screen.findByRole('navigation', { name: 'Secciones de Estructura' })).getByRole(
        'link',
        { name: 'Rutas' },
      ),
    );

    expect(await screen.findByRole('heading', { name: '¿A quién llegaría?' })).toBeVisible();
    expect(screen.getByRole('heading', { level: 2, name: 'Rutas' })).toBeVisible();
    expect(screen.queryByRole('heading', { name: 'Rutas configuradas' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Nueva ruta' })).not.toBeInTheDocument();
    expect(screen.queryByRole('article')).not.toBeInTheDocument();

    await ask(user);
    expect(await screen.findByText(/^Llegaría a: Beto Ruiz/)).toBeVisible();
    expect(ofPath(sent, PREVIEW).map((one) => one.search.get('subjectKind'))).toEqual(['Vacation']);
    expect(ofPath(sent, LIST)).toHaveLength(0);
  });

  it('holds the simulator alone by the address too, without one read of the routes', async () => {
    const { sent } = renderRoutes(hr);

    expect(await screen.findByRole('heading', { name: '¿A quién llegaría?' })).toBeVisible();
    expect(screen.queryByRole('heading', { name: 'Sin acceso' })).not.toBeInTheDocument();
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.queryByRole('article')).not.toBeInTheDocument();
    expect(ofPath(sent, LIST)).toHaveLength(0);
  });

  it('still gets "Sin acceso" for the editor, without one read of the routes', async () => {
    const { sent } = renderRoutes(hr, {}, NEW);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: '¿A quién llegaría?' })).not.toBeInTheDocument();
    expect(ofPath(sent, LIST)).toHaveLength(0);
  });

  it.each([
    ['finds people but does not reassign', hrFinder],
    ['reassigns but does not find people', hrReassigner],
    ['neither reassigns nor finds people', hrNeither],
  ])(
    'neither has the tab nor the page for HR that %s, and asks for nothing of the routes',
    async (_, session) => {
      renderRoutes(session, {}, STRUCTURE);
      const tabs = await screen.findByRole('navigation', { name: 'Secciones de Estructura' });
      expect(within(tabs).getByRole('link', { name: 'Equipos' })).toBeVisible();
      expect(within(tabs).queryByRole('link', { name: 'Rutas' })).not.toBeInTheDocument();

      cleanup();
      const { sent } = renderRoutes(session);
      expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
      expect(screen.queryByRole('heading', { name: '¿A quién llegaría?' })).not.toBeInTheDocument();
      expect(ofPath(sent, LIST)).toHaveLength(0);
      expect(ofPath(sent, PREVIEW)).toHaveLength(0);
    },
  );

  it.each([
    [404, 'NotFound', 'Esta persona ya no existe o está fuera de tu alcance. Búscala de nuevo.'],
    [403, 'Forbidden', 'No tienes permiso para ver a quién llegaría una solicitud.'],
  ])('says why a %i gave HR no preview, with nothing of the person', async (status, code, said) => {
    const user = userEvent.setup();
    const { sent } = renderRoutes(hr, { preview: () => problem(status, code) });

    await ask(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(said);
    const result = parentOf(await resultHeading());
    expect(within(result).queryByRole('list', { name: 'Niveles' })).not.toBeInTheDocument();
    expect(within(result).queryByText(/^Llegaría a:/)).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Reintentar' })).not.toBeInTheDocument();
    expect(ofPath(sent, LIST)).toHaveLength(0);
  });

  it('offers to ask again when the network fails, and then shows the answer', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoutes(hr, {
      preview: (attempt) => (attempt <= 3 ? LOST : undefined),
    });

    await ask(user);

    await user.click(await screen.findByRole('button', { name: 'Reintentar' }, { timeout: 6000 }));
    expect(await screen.findByText(/^Llegaría a: Beto Ruiz/)).toBeVisible();
    expect(await resultHeading()).toHaveFocus();
    expect(ofPath(sent, PREVIEW)).toHaveLength(4);
    expect(ofPath(sent, LIST)).toHaveLength(0);
  }, 10_000);

  /** A promise the test releases, and a way to release it. */
  const barrier = () => {
    let release: () => void = () => undefined;
    const held = new Promise<Reply>((resolve) => {
      release = () => {
        resolve({ status: 200, body: preview });
      };
    });
    return { held, release };
  };

  it('never shows the late answer of a question asked before another one', async () => {
    const user = userEvent.setup();
    const gate = barrier();
    renderRoutes(hr, {
      preview: (attempt) =>
        attempt === 1
          ? gate.held
          : {
              status: 200,
              body: { ...preview, subjectKind: 'MedicalLeave', route: null, levels: [] },
            },
    });

    await ask(user);
    await screen.findByRole('heading', { level: 4, name: /^Vacaciones de Ana López/ });
    await user.selectOptions(
      screen.getByRole('combobox', { name: /^Tipo de solicitud/ }),
      'Incapacidad',
    );
    await user.click(screen.getByRole('button', { name: 'Ver a quién llegaría' }));
    expect(
      await screen.findByText(
        'No hay una ruta vigente hoy para este tipo de solicitud y esta persona.',
      ),
    ).toBeVisible();
    gate.release();

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.getByRole('heading', { level: 4, name: /de Ana López/ })).toHaveTextContent(
      /^Incapacidad de Ana López/,
    );
    expect(screen.queryByText(/^Llegaría a:/)).not.toBeInTheDocument();
  });

  it.each([
    ['another tenant', { ...hr, tenantId: 't2' }],
    ['another person', { ...hr, userId: '0190a000-0000-7000-8000-000000000002' }],
    [
      'another role, as a change of scope shows in the session',
      { ...hr, roles: ['HR', 'Manager'] },
    ],
    ['another permission', { ...hr, permissions: [...hr.permissions, 'Approval.Decide'] }],
  ])(
    'forgets the question when the session changes to %s, and never shows its late answer',
    async (_, next) => {
      const user = userEvent.setup();
      const gate = barrier();
      const { sent, now, queryClient } = renderRoutes(hr, {
        preview: (attempt) => (attempt === 1 ? gate.held : undefined),
      });

      await ask(user);
      await screen.findByRole('heading', { level: 4, name: /^Vacaciones de Ana López/ });
      now.session = next;
      await queryClient.refetchQueries();
      // A new session mounts a new, empty simulator.
      await waitFor(() => {
        expect(screen.getByRole('combobox', { name: /^Tipo de solicitud/ })).toHaveValue('');
      });
      gate.release();

      await new Promise((resolve) => setTimeout(resolve, 50));
      expect(
        screen.queryByRole('heading', { level: 4, name: /de Ana López/ }),
      ).not.toBeInTheDocument();
      expect(screen.queryByText(/^Llegaría a:/)).not.toBeInTheDocument();
      expect(ofPath(sent, PREVIEW)).toHaveLength(1);
      expect(ofPath(sent, LIST)).toHaveLength(0);
    },
  );

  it('forgets the question and its late answer when the session loses a permission of the simulator', async () => {
    const user = userEvent.setup();
    const gate = barrier();
    const { now, queryClient, sent } = renderRoutes(hr, {
      preview: (attempt) => (attempt === 1 ? gate.held : undefined),
    });

    await ask(user);
    await screen.findByRole('heading', { level: 4, name: /^Vacaciones de Ana López/ });
    now.session = hrFinder;
    await queryClient.refetchQueries();
    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    gate.release();

    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.queryByRole('heading', { name: '¿A quién llegaría?' })).not.toBeInTheDocument();
    expect(screen.queryByText(/^Llegaría a:/)).not.toBeInTheDocument();
    expect(ofPath(sent, LIST)).toHaveLength(0);
  });
});

describe('UX-094, the minimal view of the simulator without Policy.Configure (PA-F2-004-71 (b), comment 8260033446 of #603)', () => {
  /** The preview of a route of an employer: the full view would read the names of the employers to say its scope. */
  const ofEmployer: ApprovalPreviewView = {
    ...preview,
    route: {
      id: 'r2',
      version: 2,
      scopeType: 'Employer',
      scopeId: 'er-1',
      validFrom: '2027-02-01',
      validTo: null,
      appliesAfterCutover: true,
      note: CUTOVER_NOTE,
    },
  };
  const EMPLOYERS = '/api/v1/employers';
  const GROUPS = '/api/v1/policy-groups';

  it('shows HR the chain alone, with the date, the zone, every assumption and every caution; nothing of the configuration and no read of names', async () => {
    const user = userEvent.setup();
    const { sent } = renderRoutes(hr, { preview: () => ({ status: 200, body: ofEmployer }) });

    await ask(user);

    const result = parentOf(await resultHeading());
    await within(result).findByText(/^Llegaría a: Beto Ruiz/);
    expect(
      within(result).getByText(
        /^Con la ruta vigente el 10\/02\/2027 \(zona America\/Mexico_City\)/,
      ),
    ).toBeVisible();
    expect(within(result).getByText('Las delegaciones no se aplican.')).toBeVisible();
    expect(
      within(result).getByText('Cada nivel condicional se muestra como si su umbral se cumpliera.'),
    ).toBeVisible();
    const [first, second] = within(
      within(result).getByRole('list', { name: 'Niveles' }),
    ).getAllByRole('listitem');
    expect(first).toHaveTextContent(/^Nivel 1Llegaría a: Beto Ruiz \(Jefe directo\)$/);
    expect(second).toHaveTextContent('Llegaría a: RH del alcance');
    expect(second).toHaveTextContent(
      'No se resuelve como está configurado: llegaría a quien sigue. La vista no dice el motivo.',
    );
    expect(second).toHaveTextContent(
      'Condicional: solo si son más de 5 días. Se muestra como si se cumpliera',
    );
    expect(within(result).getByText(CUTOVER_NOTE)).toBeVisible();
    expect(within(result).getByText(/se ven en la bandeja de aprobaciones\.$/)).toBeVisible();
    // Nothing of the configuration: no version, days, configured kind, scope nor escalation.
    expect(result).not.toHaveTextContent(/Ruta: versión|Vigente|Si nadie decide|Jefe del jefe/);
    expect(result).not.toHaveTextContent(/Razón social|Comercial del Norte|Toda la organización/);
    expect(ofPath(sent, EMPLOYERS)).toHaveLength(0);
    expect(ofPath(sent, GROUPS)).toHaveLength(0);
    expect(ofPath(sent, LIST)).toHaveLength(0);
  });

  it('keeps the full view for whoever also holds Policy.Configure', async () => {
    const user = userEvent.setup();
    renderRoutes(admin, { preview: () => ({ status: 200, body: ofEmployer }) });

    await ask(user);

    const result = parentOf(await resultHeading());
    expect(
      await within(result).findByText(/^Ruta: versión 2 de Razón social: Comercial del Norte/),
    ).toHaveTextContent('Vigente desde el 01/02/2027');
    expect(within(result).getByText('Nivel 1: Jefe directo')).toBeVisible();
    expect(within(result).getByText(/^Si nadie decide:/)).toBeVisible();
    expect(result).not.toHaveTextContent(/bandeja de aprobaciones/);
  });

  it('says there is no route, with what the API assumes', async () => {
    const user = userEvent.setup();
    renderRoutes(hr, {
      preview: () => ({
        status: 200,
        body: {
          ...preview,
          assumptions: [
            { code: 'RoutesNotProvisioned', text: 'Las rutas todavía no están listas.' },
          ],
          route: null,
          levels: [],
          escalation: null,
        },
      }),
    });

    await ask(user, 'Incapacidad');

    const result = parentOf(await resultHeading());
    expect(
      await within(result).findByText(
        'No hay una ruta vigente hoy para este tipo de solicitud y esta persona.',
      ),
    ).toBeVisible();
    expect(within(result).getByText('Las rutas todavía no están listas.')).toBeVisible();
    expect(within(result).queryByRole('list', { name: 'Niveles' })).not.toBeInTheDocument();
  });

  it.each([
    [
      'gains Policy.Configure: the full view',
      hr,
      tenantSession(['HR'], [...hr.permissions, 'Policy.Configure']),
      true,
    ],
    [
      'loses Policy.Configure: the minimal view',
      admin,
      tenantSession(
        ['TenantAdmin'],
        admin.permissions.filter((one) => one !== 'Policy.Configure'),
      ),
      false,
    ],
    ['moves to another tenant: the minimal view again', hr, { ...hr, tenantId: 't2' }, false],
  ])('forgets the answer when the session %s', async (_, first, next, full) => {
    const user = userEvent.setup();
    const { now, queryClient, sent } = renderRoutes(first, {
      preview: () => ({ status: 200, body: ofEmployer }),
    });
    await ask(user);
    await within(parentOf(await resultHeading())).findByText(/^Llegaría a: Beto Ruiz/);

    now.session = next;
    await queryClient.refetchQueries();
    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: /^Tipo de solicitud/ })).toHaveValue('');
    });
    expect(screen.queryByText(/^Llegaría a:/)).not.toBeInTheDocument();
    const employersBefore = ofPath(sent, EMPLOYERS).length;
    await ask(user);

    const result = parentOf(await resultHeading());
    await within(result).findByText(/^Llegaría a: Beto Ruiz/);
    if (full) {
      expect(
        await within(result).findByText(/^Ruta: versión 2 de Razón social: Comercial del Norte/),
      ).toBeVisible();
    } else {
      expect(result).not.toHaveTextContent(/Ruta: versión|Vigente|Si nadie decide|Razón social/);
      expect(ofPath(sent, EMPLOYERS)).toHaveLength(employersBefore);
      expect(screen.queryByRole('heading', { name: 'Rutas configuradas' })).not.toBeInTheDocument();
    }
  });
});
