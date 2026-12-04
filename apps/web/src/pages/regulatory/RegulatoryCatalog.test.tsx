import type {
  RegulatoryParameterSetDetail,
  RegulatoryParameterSetDraft,
  RegulatoryParameterSetSummary,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { parseContent, serverErrors } from './NewRegulatoryVersionPage';
import { versionActions } from './RegulatoryCatalogPage';

const me = '0190a000-0000-7000-8000-000000000001';
const other = '0190a000-0000-7000-8000-000000000002';
const third = '0190a000-0000-7000-8000-000000000003';

/** A session of the platform: PLA holds Platform.View and Platform.Manage, SUP only Platform.View (07 §2.3). */
const platformSession = (permissions: string[]) => ({
  userId: me,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Platform.Manage') ? ['PlatformAdmin'] : ['PlatformSupport'],
  permissions,
  permissionsOverOthers: permissions,
});
const admin = platformSession(['Platform.View', 'Platform.Manage']);
const support = platformSession(['Platform.View']);

const summary = (
  id: string,
  code: string,
  overrides: Partial<RegulatoryParameterSetSummary> = {},
): RegulatoryParameterSetSummary => ({
  id,
  code,
  description: `Versión ${code}`,
  sourceRef: 'DOF 01/05/2026, art. 61 LFT',
  status: 'Draft',
  createdByUserId: other,
  firstApprovedByUserId: null,
  secondApprovedByUserId: null,
  publishedAt: null,
  parameterCount: 1,
  holidayCount: 1,
  ...overrides,
});

const detailOf = (set: RegulatoryParameterSetSummary): RegulatoryParameterSetDetail => ({
  set,
  parameters: [
    {
      id: `${set.id}-p`,
      key: 'weekly_max_ordinary_hours',
      value: 46,
      validFrom: '2027-01-01',
      validTo: '2028-01-01',
      level: 'M',
      improvementDirection: 'Lower',
      legalBasis: 'Art. 61 LFT',
      sourceRef: 'DOF 01/05/2026',
    },
  ],
  holidays: [
    {
      date: '2027-06-06',
      key: 'holiday.election',
      stateCode: '15',
      isElection: true,
      legalBasis: 'Art. 74 fr. IX LFT',
    },
  ],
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

/**
 * The app at a path against a fake catalogue that keeps its versions: GET lists them and reads one; approve and publish move the version as the API
 * does, unless `refuse` names the answer of the next action; POST creates by `create`.
 */
function renderCatalog(
  path: string,
  session: ReturnType<typeof platformSession>,
  versions: RegulatoryParameterSetSummary[],
  options: { refuse?: Reply; create?: (draft: RegulatoryParameterSetDraft) => Reply } = {},
) {
  const sent: Sent[] = [];
  const sets = new Map(versions.map((set) => [set.id, set]));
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

    const base = '/api/v1/platform/regulatory-parameter-sets';
    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (method === 'GET' && parsed.pathname === base) {
      return reply({ status: 200, body: { items: [...sets.values()] } });
    }

    const match = new RegExp(`^${base}/([^/]+)(?:/(approve|publish))?$`).exec(parsed.pathname);
    const set = match?.[1] === undefined ? undefined : sets.get(match[1]);
    if (method === 'GET' && match && match[2] === undefined) {
      return reply(
        set ? { status: 200, body: detailOf(set) } : { status: 404, body: { code: 'NotFound' } },
      );
    }

    if (method === 'POST' && set && match?.[2] !== undefined) {
      if (options.refuse) {
        const refusal = options.refuse;
        options.refuse = undefined;
        return reply(refusal);
      }

      const next: RegulatoryParameterSetSummary =
        match[2] === 'publish'
          ? { ...set, status: 'Published', publishedAt: '2026-12-03T18:00:00.000Z' }
          : set.status === 'Draft'
            ? { ...set, status: 'PendingSecondApproval', firstApprovedByUserId: session.userId }
            : { ...set, secondApprovedByUserId: session.userId };
      sets.set(set.id, next);
      return reply({ status: 200, body: next });
    }

    if (method === 'POST' && parsed.pathname === base && options.create) {
      return reply(options.create(body as RegulatoryParameterSetDraft));
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

beforeEach(() => {
  // jsdom lays nothing out: the area of the list of versions measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the menu of the platform (09 §3.6)', () => {
  it('shows the regulatory catalogue only to a session of the platform', async () => {
    renderCatalog('/', support, []);

    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).getByRole('link', { name: 'Catálogo normativo' })).toHaveAttribute(
      'href',
      '/plataforma/catalogo-normativo',
    );
  });
});

describe('UX-121, the versions of the catalogue', () => {
  it('lists each version with its state: draft, waiting for its second approval, approved and not published, published', async () => {
    renderCatalog('/plataforma/catalogo-normativo', support, [
      summary('a', 'LFT-2027-01'),
      summary('b', 'LFT-2027-02', {
        status: 'PendingSecondApproval',
        firstApprovedByUserId: third,
      }),
      summary('c', 'LFT-2027-03', {
        status: 'PendingSecondApproval',
        firstApprovedByUserId: third,
        secondApprovedByUserId: me,
      }),
      summary('d', 'LFT-2026-05', { status: 'Published', createdByUserId: null }),
    ]);

    const table = await screen.findByRole('table', {
      name: 'Versiones del catálogo normativo con su estado',
    });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(rows.map((row) => within(row).getAllByRole('cell')[2]?.textContent)).toEqual([
      'Borrador',
      'Falta la segunda aprobación',
      'Aprobada, sin publicar',
      'Publicada',
    ]);
    // Support reads the catalogue and never changes it: no new version.
    expect(screen.queryByRole('link', { name: 'Nueva versión' })).not.toBeInTheDocument();
  });

  it('says what to do when there is no version yet', async () => {
    renderCatalog('/plataforma/catalogo-normativo', admin, []);

    expect(await screen.findByText('Todavía no hay versiones del catálogo')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Nueva versión' })).toHaveAttribute(
      'href',
      '/plataforma/catalogo-normativo/nueva',
    );
  });

  it('shows the rows of the version chosen: the last day of the validity, the level in words and the days of rest', async () => {
    const user = userEvent.setup();
    const { router } = renderCatalog('/plataforma/catalogo-normativo', support, [
      summary('a', 'LFT-2027-01'),
    ]);

    await user.click(await screen.findByRole('cell', { name: 'LFT-2027-01' }));

    expect(router.state.location.search).toBe('?version=a');
    const parameters = await screen.findByRole('table', {
      name: 'Parámetros de la versión LFT-2027-01',
    });
    const cells = within(parameters).getAllByRole('cell');
    expect(cells.map((cell) => cell.textContent)).toEqual([
      'weekly_max_ordinary_hours',
      '46',
      // validTo is the first day without the value (half-open): the page shows the last day with it.
      'Del 01/01/2027 al 31/12/2027',
      'Mínimo',
      'Art. 61 LFT',
      'DOF 01/05/2026',
    ]);
    const holidays = screen.getByRole('table', {
      name: 'Días de descanso de la versión LFT-2027-01',
    });
    expect(within(holidays).getAllByRole('cell')[2]).toHaveTextContent(
      'Elección local de la entidad 15',
    );
    // Support sees the version and never approves it.
    expect(screen.queryByRole('button', { name: 'Aprobar' })).not.toBeInTheDocument();
  });

  it('answers a version that does not exist without breaking the list', async () => {
    renderCatalog('/plataforma/catalogo-normativo?version=zz', admin, [
      summary('a', 'LFT-2027-01'),
    ]);

    expect(
      await screen.findByText('Esa versión no existe. Elige otra de la lista.'),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('table', { name: 'Versiones del catálogo normativo con su estado' }),
    ).toBeInTheDocument();
  });
});

describe('UX-121, the two approvals (RF-PLT-008 CA2: "quien edita no puede aprobar")', () => {
  it('never offers its author to approve a version', async () => {
    renderCatalog('/plataforma/catalogo-normativo?version=a', admin, [
      summary('a', 'LFT-2027-01', { createdByUserId: me }),
    ]);

    expect(
      await screen.findByText('Creaste esta versión: la aprueban otras dos personas.'),
    ).toBeInTheDocument();
    expect(screen.getByText('La creaste tú')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Aprobar' })).not.toBeInTheDocument();
  });

  it('approves the draft of another person, then waits for the approval of a third one', async () => {
    const user = userEvent.setup();
    const { sent } = renderCatalog('/plataforma/catalogo-normativo?version=a', admin, [
      summary('a', 'LFT-2027-01'),
    ]);

    await user.click(await screen.findByRole('button', { name: 'Aprobar' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Aprobaste la versión LFT-2027-01.',
    );
    const approval = sent.find((request) => request.method === 'POST');
    expect(approval?.path).toBe('/api/v1/platform/regulatory-parameter-sets/a/approve');
    expect(approval?.headers.get('X-CSRF')).toBe('1');
    // Read again: the same person never approves twice, so the button goes and the page says why.
    expect(
      await screen.findByText('Ya aprobaste esta versión: falta la aprobación de otra persona.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Aprobar' })).not.toBeInTheDocument();
    expect(screen.getByText('1 de 2')).toBeInTheDocument();
  });

  it('publishes a version approved by two other people', async () => {
    const user = userEvent.setup();
    renderCatalog('/plataforma/catalogo-normativo?version=c', admin, [
      summary('c', 'LFT-2027-03', {
        status: 'PendingSecondApproval',
        firstApprovedByUserId: other,
        secondApprovedByUserId: third,
        createdByUserId: '0190a000-0000-7000-8000-000000000004',
      }),
    ]);

    await user.click(await screen.findByRole('button', { name: 'Publicar' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Publicaste la versión LFT-2027-03: aplica en las fechas de sus parámetros.',
    );
    const table = screen.getByRole('table', {
      name: 'Versiones del catálogo normativo con su estado',
    });
    await waitFor(() => {
      expect(within(table).getAllByRole('row')[1]).toHaveTextContent('Publicada');
    });
  });

  it('says why the API refused an approval, and reads the version again when it changed meanwhile', async () => {
    const user = userEvent.setup();
    const { sent } = renderCatalog(
      '/plataforma/catalogo-normativo?version=a',
      admin,
      [summary('a', 'LFT-2027-01')],
      { refuse: { status: 409, body: { status: 409, code: 'InvalidStateTransition' } } },
    );

    await user.click(await screen.findByRole('button', { name: 'Aprobar' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'La versión cambió mientras la revisabas. La volvimos a cargar; revísala de nuevo.',
    );
    await waitFor(() => {
      expect(
        sent.filter(
          (request) =>
            request.method === 'GET' &&
            request.path === '/api/v1/platform/regulatory-parameter-sets/a',
        ),
      ).toHaveLength(2);
    });
  });

  it('says that two other people approve it when the API answers ConflictOfInterest', async () => {
    const user = userEvent.setup();
    renderCatalog(
      '/plataforma/catalogo-normativo?version=a',
      admin,
      [summary('a', 'LFT-2027-01')],
      {
        refuse: { status: 403, body: { status: 403, code: 'ConflictOfInterest' } },
      },
    );

    await user.click(await screen.findByRole('button', { name: 'Aprobar' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No puedes aprobar esta versión: la aprueban dos personas distintas de quien la creó.',
    );
  });

  it('decides the actions as the API: never the author, never twice, publish only with both approvals', () => {
    const draft = summary('a', 'X');
    expect(versionActions(draft, me, true)).toMatchObject({ approve: true, publish: false });
    expect(versionActions(draft, me, false)).toMatchObject({ approve: false, publish: false });
    expect(versionActions({ ...draft, createdByUserId: me }, me, true)).toMatchObject({
      approve: false,
      isAuthor: true,
    });
    const once = { ...draft, status: 'PendingSecondApproval', firstApprovedByUserId: other };
    expect(versionActions(once, me, true)).toMatchObject({ approve: true, publish: false });
    expect(versionActions(once, other, true)).toMatchObject({
      approve: false,
      alreadyApproved: true,
    });
    const twice = { ...once, secondApprovedByUserId: third };
    expect(versionActions(twice, me, true)).toMatchObject({ approve: false, publish: true });
    expect(versionActions({ ...twice, status: 'Published' }, me, true)).toMatchObject({
      approve: false,
      publish: false,
    });
    expect(versionActions({ ...draft, status: 'Withdrawn' }, me, true)).toMatchObject({
      approve: false,
      publish: false,
      isAuthor: false,
    });
  });
});

describe('UX-121, a new version (a draft with its legal source)', () => {
  const rows = [
    {
      key: 'weekly_max_ordinary_hours',
      value: 46,
      validFrom: '2027-01-01',
      validTo: null,
      level: 'M',
      improvementDirection: 'Lower',
      legalBasis: 'Art. 61 LFT',
      sourceRef: 'DOF 01/05/2026',
    },
  ];
  const content = JSON.stringify({ parameters: rows });

  async function fill(user: ReturnType<typeof userEvent.setup>, code: string, json: string) {
    await user.type(await screen.findByLabelText(/^Código/), code);
    await user.type(screen.getByLabelText(/^Descripción/), 'Jornada de 46 horas en 2027');
    await user.type(screen.getByLabelText(/^Fuente legal/), 'DOF 01/05/2026');
    await user.click(screen.getByLabelText(/^Parámetros y días de descanso/));
    await user.paste(json);
    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));
  }

  it('is only for a session that manages the catalogue', async () => {
    renderCatalog('/plataforma/catalogo-normativo/nueva', support, []);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
  });

  it('checks the code and the rows before sending anything', async () => {
    const user = userEvent.setup();
    const { sent } = renderCatalog('/plataforma/catalogo-normativo/nueva', admin, []);

    await fill(user, 'lft 2027', '{"parameters": []}');

    expect(
      await screen.findAllByText(
        'Escribe de 1 a 64 mayúsculas, dígitos o guiones, empezando con letra o dígito.',
      ),
    ).not.toHaveLength(0);
    expect(
      screen.getAllByText('Escribe un objeto JSON con al menos un parámetro o un día de descanso.'),
    ).not.toHaveLength(0);
    expect(sent.some((request) => request.method === 'POST')).toBe(false);
  });

  it('creates the draft and opens it in the list', async () => {
    const user = userEvent.setup();
    let received: RegulatoryParameterSetDraft | null = null;
    const created = summary('n', 'LFT-2027-04', { createdByUserId: me });
    const { router, sent } = renderCatalog('/plataforma/catalogo-normativo/nueva', admin, [], {
      create: (draft) => {
        received = draft;
        return { status: 201, body: detailOf(created) };
      },
    });

    await fill(user, 'LFT-2027-04', content);

    await waitFor(() => {
      expect(router.state.location.search).toBe('?version=n');
    });
    expect(router.state.location.pathname).toBe('/plataforma/catalogo-normativo');
    expect(received).toEqual({
      code: 'LFT-2027-04',
      description: 'Jornada de 46 horas en 2027',
      sourceRef: 'DOF 01/05/2026',
      parameters: rows,
      holidays: [],
    });
    // 07 §1.4: a POST that creates carries its Idempotency-Key, or the API answers 428.
    expect(
      sent.find((request) => request.method === 'POST')?.headers.get('Idempotency-Key'),
    ).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/);
  });

  it('shows each error of the API under its field: the code taken on the code, a row by its path on the rows', async () => {
    const user = userEvent.setup();
    const answers: { status: number; body?: unknown }[] = [
      { status: 409, body: { status: 409, code: 'RegulatoryParameterSetCodeTaken' } },
      {
        status: 400,
        body: {
          status: 400,
          code: 'ValidationFailed',
          errors: { 'parameters[0].value': ['El valor no tiene la forma de su clave.'] },
        },
      },
    ];
    const { sent } = renderCatalog('/plataforma/catalogo-normativo/nueva', admin, [], {
      create: () => answers.shift() ?? { status: 500 },
    });

    await fill(user, 'LFT-2026-05', content);
    expect(
      await screen.findAllByText('Ya existe una versión con ese código. Usa otro.'),
    ).not.toHaveLength(0);

    await user.clear(screen.getByLabelText(/^Código/));
    await user.type(screen.getByLabelText(/^Código/), 'LFT-2027-05');
    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));
    expect(
      await screen.findAllByText('parameters[0].value: El valor no tiene la forma de su clave.'),
    ).not.toHaveLength(0);
    // Another body is another operation: a key reused with it would be a 422.
    const keys = sent
      .filter((request) => request.method === 'POST')
      .map((request) => request.headers.get('Idempotency-Key'));
    expect(keys).toHaveLength(2);
    expect(keys[1]).not.toBe(keys[0]);
  });
});

describe('the rows written as JSON', () => {
  it('take an object with parameters, holidays or both, and at least one row', () => {
    expect(parseContent('{"parameters": [{"key": "a"}]}')).toEqual({
      parameters: [{ key: 'a' }],
      holidays: [],
    });
    expect(parseContent('{"holidays": [{"key": "holiday.x"}]}')?.holidays).toHaveLength(1);
    for (const text of [
      '',
      'not json',
      '[]',
      'null',
      '{}',
      '{"parameters": {}}',
      '{"parameters": []}',
    ]) {
      expect(parseContent(text), text).toBeNull();
    }
  });

  it('put each error of the API on its field, and those of the rows with their path', () => {
    expect(
      serverErrors({
        code: ['Mal código.'],
        'parameters[2].value': ['Mal valor.'],
        'holidays[0]': ['Día repetido.'],
      }),
    ).toEqual([
      ['code', 'Mal código.'],
      ['content', 'parameters[2].value: Mal valor. holidays[0]: Día repetido.'],
    ]);
  });
});
