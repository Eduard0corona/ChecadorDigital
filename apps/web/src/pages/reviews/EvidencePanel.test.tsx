import type {
  PunchAnnotationView,
  PunchDetail,
  PunchReviewItem,
  PunchSummary,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

const ME = '0190a000-0000-7000-8000-000000000001';
const SITE_NORTE = '0190a000-0000-7000-8000-0000000000b1';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/** 12:00 in Mexico City, by the clock of the device and of the server. */
const NOW = new Date('2026-12-10T18:00:00Z');

/** A session of the tenant with the permissions given, over others. */
const tenantSession = (roles: string[], permissions: string[]) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: '2999-01-01T00:00:00Z',
  roles,
  permissions,
  permissionsOverOthers: permissions,
});
// 05 §4.6 and 07 §2.3: RH and a manager review and read the punches of others; an auditor reads them and does not resolve; a role with the inbox and
// without Punch.View sees the list only.
const hr = tenantSession(
  ['HrGeneralist'],
  ['PunchReview.View', 'PunchReview.Resolve', 'Punch.View', 'Organization.View'],
);
const manager = tenantSession(
  ['Manager'],
  ['PunchReview.View', 'PunchReview.Resolve', 'Punch.View'],
);
const auditor = tenantSession(['Auditor'], ['PunchReview.View', 'Punch.View']);
const inboxOnly = tenantSession(['Custom'], ['PunchReview.View', 'PunchReview.Resolve']);

/** A punch of the inbox as the API sends it (`PunchSummary`), in Mexico City. */
const summary = (n: number, overrides: Partial<PunchSummary> = {}): PunchSummary => ({
  punchId: `0190a000-0000-7000-8000-00000000d00${String(n)}`,
  clientPunchId: `0190a000-0000-7000-8000-10000000d00${String(n)}`,
  folio: `J-7Q4K${String(n)}-M9XA${String(n)}`,
  type: 'ClockIn',
  breakType: null,
  occurredAt: '2026-12-10T14:57:00Z',
  occurredAtSource: 'Server',
  timeEvidenceStatus: 'ServerObserved',
  isEstimated: false,
  timeBound: { notBefore: null, notAfter: '2026-12-10T14:57:00Z' },
  timeUncertaintyReason: null,
  local: {
    referenceTime: '2026-12-10T08:57:00',
    referenceTimeZone: 'America/Mexico_City',
    captureTime: '2026-12-10T08:57:00',
    captureTimeZone: 'America/Mexico_City',
  },
  status: 'UnderReview',
  statusReasonCategory: 'LocationNotVerified',
  verification: { outcome: 'Failed', methods: [{ method: 'Geofence', result: 'Outside' }] },
  workSite: { id: SITE_NORTE, name: 'Planta Norte' },
  municipality: 'Culiacán, Sin.',
  fingerprint: 'a'.repeat(64),
  evidenceUpload: { selfieRequired: false, uploadPath: null },
  ...overrides,
});

const item = (
  name: string,
  punch: PunchSummary,
  maxSeverity: string | null,
  signals: PunchReviewItem['signals'],
): PunchReviewItem => ({
  punch,
  employee: { employeeId: punch.punchId.replace('0190a000', '0190b000'), displayName: name },
  maxSeverity,
  riskScore: signals.length * 10,
  signals,
  statusSince: punch.occurredAt,
});

/** A simulated location (High), by the app, online. */
const ana = item('Ana López', summary(1), 'High', [
  { code: 'MockLocationDetected', category: 'LocationNotVerified', severity: 'High' },
]);
/** An offline punch of the app whose time is an estimate (RN-007). */
const bruno = item(
  'Bruno Díaz',
  summary(2, {
    type: 'ClockOut',
    occurredAt: '2026-12-07T23:30:00Z',
    occurredAtSource: 'Device',
    timeEvidenceStatus: 'UnanchoredEstimate',
    isEstimated: true,
    statusReasonCategory: 'TimeNotVerified',
    verification: { outcome: 'NotRequired', methods: [] },
    municipality: null,
  }),
  'Medium',
  [{ code: 'OfflineDelayExceeded', category: 'TimeNotVerified', severity: 'Medium' }],
);
/** A failed method without signals. */
const carla = item('Carla Méndez', summary(3, { occurredAt: '2026-12-10T17:30:00Z' }), null, []);

const ITEMS = [ana, bruno, carla];

/** The exit of Ana the same day, from a kiosk: her mini history is the same 14 days as the one of her entry. */
const anaOut: PunchReviewItem = {
  ...item(
    'Ana López',
    summary(4, {
      type: 'ClockOut',
      occurredAt: '2026-12-10T17:40:00Z',
      local: {
        referenceTime: '2026-12-10T11:40:00',
        referenceTimeZone: 'America/Mexico_City',
        captureTime: '2026-12-10T11:40:00',
        captureTimeZone: 'America/Mexico_City',
      },
    }),
    'Medium',
    [{ code: 'LowLocationAccuracy', category: 'LocationNotVerified', severity: 'Medium' }],
  ),
  employee: ana.employee,
};

/** The detail of 07 `GET /punches/{punchId}` of an item of the inbox, with how it arrived. */
const detailOf = (of: PunchReviewItem, overrides: Partial<PunchDetail> = {}): PunchDetail => ({
  ...of.punch,
  channel: 'App',
  receivedAt: of.punch.occurredAt,
  deviceWallClock: null,
  offline: false,
  workdayDate: null,
  effective: { type: of.punch.type, occurredAt: of.punch.occurredAt },
  isCorrected: false,
  isDisputed: false,
  openCorrectionId: null,
  signals: of.signals,
  ...overrides,
});

const DETAILS: Record<string, PunchDetail> = {
  [ana.punch.punchId]: detailOf(ana),
  [bruno.punch.punchId]: detailOf(bruno, {
    offline: true,
    receivedAt: '2026-12-10T15:10:00Z',
    deviceWallClock: '2026-12-07T17:30:00.000-06:00',
  }),
  [carla.punch.punchId]: detailOf(carla, { channel: 'Web' }),
  [anaOut.punch.punchId]: detailOf(anaOut, { channel: 'Kiosk' }),
};

/** The note of Ana on her punch (D30), and one whose text the retention removed. */
const NOTES: Record<string, PunchAnnotationView[]> = {
  [ana.punch.punchId]: [
    {
      annotationId: '0190a000-0000-7000-8000-0000000000e1',
      punchId: ana.punch.punchId,
      text: 'Estacioné en la otra calle, el GPS tardó',
      recordedAt: '2026-12-10T15:05:00Z',
    },
  ],
  [bruno.punch.punchId]: [
    {
      annotationId: '0190a000-0000-7000-8000-0000000000e2',
      punchId: bruno.punch.punchId,
      text: null,
      recordedAt: '2026-12-08T01:00:00Z',
    },
  ],
};

/** The last 14 days of Ana: her punch under review, two valid ones the day before and an estimated one two weeks before. */
const ANA_HISTORY: PunchSummary[] = [
  { ...ana.punch },
  summary(5, { occurredAt: '2026-12-10T00:02:00Z', type: 'ClockOut', status: 'Valid' }),
  summary(6, { occurredAt: '2026-12-09T14:58:00Z', status: 'Valid' }),
  summary(7, {
    occurredAt: '2026-11-27T15:01:00Z',
    status: 'Valid',
    timeEvidenceStatus: 'AnchoredEstimate',
    isEstimated: true,
  }),
];

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
  key: string | null;
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
  /** POST /validate: the API validated it although the answer is the one above (status 0: lost on the way back). */
  applied?: boolean;
}

interface Api {
  /** GET /punches/{punchId}; by default its detail, `Valid` once validated. */
  detail?: (punchId: string) => Reply | undefined;
  /** GET /punches/{punchId}: a promise holds its answer until it settles; by default it is answered at once. */
  detailHeld?: (punchId: string) => Promise<void> | undefined;
  /** GET /punches?employeeId= (the mini history); by default the history of Ana, and nothing for the others. */
  history?: () => Reply | undefined;
  /** GET /punches?employeeId=: a promise holds its answer until it settles; by default it is answered at once. */
  historyHeld?: () => Promise<void> | undefined;
  /** POST /punches/{punchId}/validate; by default the decision. */
  validate?: (punchId: string, attempt: number) => Reply | undefined;
  /** POST /punches/{punchId}/validate: a promise holds its answer until it settles; by default it is answered at once. */
  validateHeld?: () => Promise<void> | undefined;
  /** GET /punches?folio=. */
  folio?: (folio: string) => Reply;
  /** GET /punches/{punchId}/annotations. */
  notes?: (punchId: string) => Reply | undefined;
  /** GET /punch-reviews: a promise holds its answer until it settles; by default it is answered at once. */
  inbox?: () => Promise<void> | undefined;
  /** The punches of the inbox; by default Ana, Bruno and Carla. */
  items?: PunchReviewItem[];
}

const page = (items: unknown[], nextCursor: string | null = null): Reply => ({
  status: 200,
  body: { items, nextCursor },
});

const problem = (status: number, code: string, headers?: Record<string, string>): Reply => ({
  status,
  body: { status, code, traceId: TRACE },
  ...(headers === undefined ? {} : { headers }),
});

const decision = (punchId: string): Reply => ({
  status: 200,
  body: {
    punchId,
    changeId: '0190a000-0000-7000-8000-0000000000c1',
    fromStatus: 'UnderReview',
    status: 'Valid',
    statusReasonCategory: null,
    reason: 'ReviewValidated',
    recordedAt: '2026-12-10T18:00:00.000Z',
  },
});

/** The app on the inbox against a fake API of the inbox, the punches, their notes and their validation. */
function renderReviews(session: ReturnType<typeof tenantSession>, api: Api = {}) {
  const sent: Sent[] = [];
  const validated = new Set<string>();
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const path = parsed.pathname;
    sent.push({
      method,
      path,
      search: parsed.searchParams,
      key: new Headers(init.headers).get('Idempotency-Key'),
      body: typeof init.body === 'string' ? JSON.parse(init.body) : undefined,
    });
    const reply = ({ status, body, headers }: Reply) => {
      if (status === 0) {
        // No answer at all (the network): the mutator makes it an ApiProblem of status 0.
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      const json = body === undefined ? null : JSON.stringify(body);
      const all = new Headers(headers);
      if (json !== null) {
        all.set('content-type', status < 400 ? 'application/json' : 'application/problem+json');
      }

      return Promise.resolve(new Response(json, { status, headers: all }));
    };

    if (path === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (path === '/api/v1/punch-reviews' && method === 'GET') {
      const items = api.items ?? ITEMS;
      const held = api.inbox?.();
      return held === undefined ? reply(page(items)) : held.then(() => reply(page(items)));
    }

    if (path === '/api/v1/work-sites' && method === 'GET') {
      return reply(page([{ id: SITE_NORTE, name: 'Planta Norte' }]));
    }

    if (path === '/api/v1/punches' && method === 'GET') {
      const folio = parsed.searchParams.get('folio');
      if (folio !== null) {
        return reply(api.folio?.(folio) ?? page([]));
      }

      const history = api.history?.();
      if (history !== undefined) {
        return reply(history);
      }

      const send = () =>
        reply(
          parsed.searchParams.get('employeeId') === ana.employee.employeeId
            ? page(
                ANA_HISTORY.map((punch) =>
                  validated.has(punch.punchId) ? { ...punch, status: 'Valid' } : punch,
                ),
              )
            : page([]),
        );
      const held = api.historyHeld?.();
      return held === undefined ? send() : held.then(send);
    }

    const match = /^\/api\/v1\/punches\/([^/]+)(\/annotations|\/validate)?$/.exec(path);
    const punchId = match?.[1];
    if (punchId !== undefined) {
      if (match?.[2] === '/annotations' && method === 'GET') {
        return reply(
          api.notes?.(punchId) ?? { status: 200, body: { items: NOTES[punchId] ?? [] } },
        );
      }

      if (match?.[2] === '/validate' && method === 'POST') {
        const attempt = sent.filter((request) => request.path === path).length;
        const answer = api.validate?.(punchId, attempt) ?? decision(punchId);
        const send = () => {
          if (answer.status === 200 || answer.applied === true) {
            validated.add(punchId);
          }

          return reply(answer);
        };
        const held = api.validateHeld?.();
        return held === undefined ? send() : held.then(send);
      }

      if (match?.[2] === undefined && method === 'GET') {
        const own = api.detail?.(punchId);
        const detail = DETAILS[punchId];
        const send = () =>
          reply(
            own ??
              (detail === undefined
                ? problem(404, 'NotFound')
                : {
                    status: 200,
                    body: validated.has(punchId)
                      ? { ...detail, status: 'Valid', statusReasonCategory: null }
                      : detail,
                  }),
          );
        const held = api.detailHeld?.(punchId);
        return held === undefined ? send() : held.then(send);
      }
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: ['/asistencia'] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent };
}

/** An answer held until `release` lets it go, so a test does not depend on how fast the fake API answers. */
function heldAnswer() {
  let resolve: (() => void) | undefined;
  const gate = new Promise<void>((settle) => {
    resolve = settle;
  });
  return {
    gate,
    release: () => {
      resolve?.();
    },
  };
}

const requestsTo = (sent: Sent[], path: string, method = 'GET') =>
  sent.filter((request) => request.path === path && request.method === method);

const reviewsTable = () =>
  screen.findByRole('table', {
    name: 'Marcajes en revisión, del riesgo más alto al más bajo y, en cada nivel, del más antiguo al más reciente',
  });

const panel = () => screen.getByRole('region', { name: 'Detalle del marcaje' });

const openButton = (name: string, when: string) =>
  screen.getByRole('button', { name: `${name}: ver el detalle de su marcaje del ${when}` });

/** Opens Ana's punch from the list and waits for its detail. */
async function openAna(user: ReturnType<typeof userEvent.setup>) {
  await reviewsTable();
  await user.click(openButton('Ana López', '10/12/2026, 08:57'));
  await within(panel()).findByText('App del celular');
}

const validateButton = (name = 'Ana López') =>
  within(panel()).getByRole('button', { name: `Validar el marcaje de ${name}` });

const announced = () => within(panel()).getByRole('status', { name: 'Resultado de la revisión' });

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the panel of the punch open (09 UX-071, right side, without the exact location)', () => {
  it('RF_VER_014_opens_a_punch_from_the_list_with_why_it_is_under_review_its_methods_how_it_arrived_and_the_note_of_the_worker', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await reviewsTable();

    expect(
      within(panel()).getByText(/Elige un marcaje de la lista para ver por qué está en revisión/),
    ).toBeInTheDocument();
    expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}`)).toEqual([]);

    await user.click(openButton('Ana López', '10/12/2026, 08:57'));

    // 09 §8.2: the focus goes to the title of what opened; the row says which one is open.
    const title = within(panel()).getByRole('heading', {
      level: 3,
      name: 'Ana López Entrada del 10/12/2026, 08:57',
    });
    expect(title).toHaveFocus();
    expect(openButton('Ana López', '10/12/2026, 08:57')).toHaveAttribute('aria-current', 'true');
    expect(openButton('Bruno Díaz', '07/12/2026, 17:30 (estimada)')).not.toHaveAttribute(
      'aria-current',
    );
    expect(within(panel()).getByText('Marcaje 1 de 3 cargados.')).toBeInTheDocument();

    const box = panel();
    await within(box).findByText('App del celular');
    const facts = (label: string) => within(box).getByText(label).nextElementSibling?.textContent;
    expect(facts('Folio')).toBe('J-7Q4K1-M9XA1');
    expect(facts('Estado')).toBe('En revisión');
    expect(facts('Centro')).toBe('Planta Norte');
    expect(facts('Municipio del registro')).toBe('Culiacán, Sin.');
    expect(facts('Riesgo')).toBe('Alto');
    expect(facts('Canal')).toBe('App del celular');
    expect(facts('Conexión')).toBe('En línea');
    expect(facts('Recibido por el servidor')).toBe('10/12/2026, 08:57');

    const reasons = within(box).getByRole('region', { name: 'Motivo y señales' });
    expect(within(reasons).getByRole('listitem')).toHaveTextContent(
      'Ubicación simulada detectada en el celular · riesgo Alto',
    );
    const methods = within(box).getByRole('region', { name: 'Verificación' });
    expect(within(methods).getByRole('listitem')).toHaveTextContent(
      'Ubicación en la zona del centro: fuera de la zona',
    );

    const note = within(box).getByRole('region', { name: 'Nota del trabajador' });
    expect(
      await within(note).findByText('Estacioné en la otra calle, el GPS tardó'),
    ).toBeInTheDocument();
    expect(within(note).getByText('Escrita el 10/12/2026 a las 09:05.')).toBeInTheDocument();

    expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}`)).toHaveLength(1);
    expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}/annotations`)).toHaveLength(1);
  });

  it('RF_VER_014_shows_the_last_14_days_of_the_worker_with_their_states_and_each_day_on_demand', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await openAna(user);

    const history = within(panel()).getByRole('region', { name: 'Últimos 14 días' });
    expect(
      await within(history).findByText('Del 27/11/2026 al 10/12/2026: 3 válidos · 1 en revisión.'),
    ).toBeInTheDocument();
    // 07 GET /punches of that worker, the 14 business days that end on the day of the punch.
    const asked = requestsTo(sent, '/api/v1/punches');
    expect(asked).toHaveLength(1);
    expect(Object.fromEntries(asked[0]?.search.entries() ?? [])).toEqual({
      employeeId: ana.employee.employeeId,
      from: '2026-11-27',
      to: '2026-12-10',
      limit: '200',
    });

    // The days unfold on demand.
    const days = within(history).getByText('Ver día por día');
    expect(days.closest('details')).not.toHaveAttribute('open');
    await user.click(days);
    expect(days.closest('details')).toHaveAttribute('open');
    const table = within(history).getByRole('table', {
      name: 'Registros de Ana López del 27/11/2026 al 10/12/2026, del día más reciente al más antiguo',
    });
    const rows = within(table)
      .getAllByRole('row')
      .slice(1)
      .map((row) => row.textContent);
    expect(rows).toHaveLength(14);
    expect(rows[0]).toBe('Jueves 10/12/2026Entrada 08:57En revisióneste marcaje');
    expect(rows[1]).toBe('Miércoles 09/12/2026Salida 18:02VálidoEntrada 08:58Válido');
    expect(rows[2]).toBe('Martes 08/12/2026Sin registros');
    // RN-007: an estimated time says so wherever it is shown.
    expect(rows[13]).toBe('Viernes 27/11/2026Entrada 09:01 (estimada)Válido');
  });

  it('says how an offline punch arrived and that the text of a note was removed by retention', async () => {
    const user = userEvent.setup();
    renderReviews(hr);
    await reviewsTable();

    await user.click(openButton('Bruno Díaz', '07/12/2026, 17:30 (estimada)'));
    const box = panel();
    expect(
      within(box).getByRole('heading', {
        level: 3,
        name: 'Bruno Díaz Salida del 07/12/2026, 17:30 (estimada)',
      }),
    ).toHaveFocus();
    await within(box).findByText('Se registró sin conexión y se envió después');
    expect(within(box).getByText('Recibido por el servidor').nextElementSibling).toHaveTextContent(
      '10/12/2026, 09:10',
    );
    expect(within(box).getByText('Su regla no pidió ningún método.')).toBeInTheDocument();
    expect(
      await within(box).findByText(
        'El texto de esta nota ya se borró al vencer su plazo de conservación.',
      ),
    ).toBeInTheDocument();
    expect(
      await within(box).findByText('Del 24/11/2026 al 07/12/2026: sin registros.'),
    ).toBeInTheDocument();
  });

  it('never asks for or shows the exact location, a distance or the photo (D31): not even its manager', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(manager);
    await openAna(user);
    await within(panel()).findByText('Del 27/11/2026 al 10/12/2026: 3 válidos · 1 en revisión.');

    expect(sent.some((request) => /\/(location|selfie)$/.test(request.path))).toBe(false);
    expect(screen.queryByRole('img')).not.toBeInTheDocument();
    expect(panel().textContent).not.toMatch(/\d+\.\d{4,}|\d+ ?m\b|Ver foto|mapa/i);
    expect(validateButton()).toBeEnabled();
  });
});

describe('"Validar" (07 POST /punches/{punchId}/validate; RN-170: a change of state, not a correction)', () => {
  it('RF_VER_014_validates_the_punch_open_with_V_says_so_with_its_folio_and_its_row_keeps_its_place_marked_valid', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await openAna(user);
    expect(validateButton()).toHaveAttribute('aria-keyshortcuts', 'V');

    // The focus is on the title of the panel: V acts.
    await user.keyboard('v');

    await waitFor(() => {
      expect(announced()).toHaveTextContent(
        'Validaste el marcaje J-7Q4K1-M9XA1 de Ana López. Ahora está «Válido».',
      );
    });
    const validations = requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}/validate`, 'POST');
    expect(validations).toHaveLength(1);
    expect(validations[0]?.body).toEqual({ comment: null });
    expect(validations[0]?.key).toMatch(UUID);

    // The row stays where it was (the list is not read again) and says its new state; the detail, read again, too.
    expect(requestsTo(sent, '/api/v1/punch-reviews')).toHaveLength(1);
    const row = screen.getByRole('rowheader', { name: /^Ana López/ });
    expect(within(row).getByText('Válido')).toBeInTheDocument();
    await waitFor(() => {
      expect(within(panel()).getByText('Estado').nextElementSibling).toHaveTextContent('Válido');
    });
    expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}`)).toHaveLength(2);
    expect(validateButton()).toBeDisabled();
    expect(
      within(panel()).getByText('Ya no está en revisión: no hay nada que validar.'),
    ).toBeInTheDocument();

    // Nothing validates it twice: V again does nothing.
    await user.keyboard('v');
    expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}/validate`, 'POST')).toHaveLength(
      1,
    );
  });

  it('sends the comment written with the button, and V typed in the comment is text, not a shortcut', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await openAna(user);

    await user.type(
      within(panel()).getByLabelText('Comentario de la validación'),
      'Verificado con su jefe: visita a proveedor',
    );
    expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}/validate`, 'POST')).toEqual([]);
    await user.click(validateButton());

    await waitFor(() => {
      expect(announced()).toHaveTextContent(/^Validaste el marcaje J-7Q4K1-M9XA1/);
    });
    expect(
      requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}/validate`, 'POST')[0]?.body,
    ).toEqual({ comment: 'Verificado con su jefe: visita a proveedor' });
  });

  it('reads the punch again when it was no longer under review (409) and says so in its row', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      validate: () => problem(409, 'InvalidStateTransition'),
      detail: (punchId) =>
        requestsTo(sent, `/api/v1/punches/${punchId}/validate`, 'POST').length > 0
          ? {
              status: 200,
              body: { ...DETAILS[punchId], status: 'Valid', statusReasonCategory: null },
            }
          : undefined,
    });
    await openAna(user);

    await user.click(validateButton());

    expect(await within(panel()).findByRole('alert')).toHaveTextContent(
      'El marcaje J-7Q4K1-M9XA1 ya no estaba en revisión. Te mostramos su estado actual.',
    );
    await waitFor(() => {
      expect(
        within(screen.getByRole('rowheader', { name: /^Ana López/ })).getByText('Válido'),
      ).toBeInTheDocument();
    });
    expect(validateButton()).toBeDisabled();
  });

  it('says that nobody validates their own punch (403 ConflictOfInterest), and keeps it under review', async () => {
    const user = userEvent.setup();
    renderReviews(hr, { validate: () => problem(403, 'ConflictOfInterest') });
    await openAna(user);

    await user.click(validateButton());

    expect(await within(panel()).findByRole('alert')).toHaveTextContent(
      'No puedes validar el marcaje J-7Q4K1-M9XA1: nadie valida sus propios marcajes. Pide a otra persona que lo revise.',
    );
    expect(within(panel()).getByText('Estado').nextElementSibling).toHaveTextContent('En revisión');
    expect(validateButton()).toBeEnabled();
  });

  it('says that the punch left the inbox (404) and shows it gone', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      validate: () => problem(404, 'NotFound'),
      detail: (punchId) =>
        requestsTo(sent, `/api/v1/punches/${punchId}/validate`, 'POST').length > 0
          ? problem(404, 'NotFound')
          : undefined,
    });
    await openAna(user);

    await user.click(validateButton());

    expect(await within(panel()).findByRole('alert')).toHaveTextContent(
      'El marcaje J-7Q4K1-M9XA1 ya no está en tu bandeja: ya no existe o ya no está a tu alcance.',
    );
    expect(
      await within(panel()).findByText('Este marcaje ya no está en tu bandeja'),
    ).toBeInTheDocument();
  });

  it('keeps the same key when it retries after no connection, so the API never validates twice (07 §1.4)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      validate: (_punchId, attempt) => (attempt === 1 ? { status: 0 } : undefined),
    });
    await openAna(user);

    await user.click(validateButton());
    expect(await within(panel()).findByRole('alert')).toHaveTextContent(
      'Sin conexión: no sabemos si el marcaje J-7Q4K1-M9XA1 se validó. Intenta de nuevo; no se validará dos veces.',
    );
    await user.click(validateButton());

    await waitFor(() => {
      expect(announced()).toHaveTextContent(/^Validaste el marcaje J-7Q4K1-M9XA1/);
    });
    const keys = requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}/validate`, 'POST').map(
      (request) => request.key,
    );
    expect(keys).toHaveLength(2);
    expect(keys[0]).toBe(keys[1]);
  });

  it('reads the punch again when the answer was lost, and its row says «Válido» when the API did validate it (MINOR 4901712352)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      validate: () => ({ status: 0, applied: true }),
    });
    await openAna(user);

    await user.click(validateButton());

    // Not "no se validó": nobody knows yet (07 §1.4). The punch is read again, and the API says it was validated.
    expect(await within(panel()).findByRole('alert')).toHaveTextContent(
      'Sin conexión: no sabemos si el marcaje J-7Q4K1-M9XA1 se validó. Intenta de nuevo; no se validará dos veces.',
    );
    await waitFor(() => {
      expect(
        within(screen.getByRole('rowheader', { name: /^Ana López/ })).getByText('Válido'),
      ).toBeInTheDocument();
    });
    expect(within(panel()).getByText('Estado').nextElementSibling).toHaveTextContent('Válido');
    expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}`)).toHaveLength(2);
    expect(validateButton()).toBeDisabled();
    expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}/validate`, 'POST')).toHaveLength(
      1,
    );
  });

  it('keeps "Validar" with the same key when the punch cannot be read again after a lost answer (the network is still down)', async () => {
    const user = userEvent.setup();
    const validatePath = `/api/v1/punches/${ana.punch.punchId}/validate`;
    const lost = () => requestsTo(sent, validatePath, 'POST').length === 1;
    const { sent } = renderReviews(hr, {
      validate: (_punchId, attempt) => (attempt === 1 ? { status: 0 } : undefined),
      detail: () => (lost() ? { status: 0 } : undefined),
      history: () => (lost() ? { status: 0 } : undefined),
    });
    await openAna(user);
    await within(panel()).findByText('Del 27/11/2026 al 10/12/2026: 3 válidos · 1 en revisión.');

    await user.click(validateButton());
    // The reads again also find no connection (with their retries): the panel keeps what it read, and "Validar" stays.
    expect(
      await within(panel()).findByText(
        'No pudimos cargar sus últimos 14 días.',
        {},
        { timeout: 6000 },
      ),
    ).toBeInTheDocument();
    expect(within(panel()).getByText('Estado').nextElementSibling).toHaveTextContent('En revisión');
    expect(validateButton()).toBeEnabled();

    await user.click(validateButton());
    await waitFor(() => {
      expect(announced()).toHaveTextContent(/^Validaste el marcaje J-7Q4K1-M9XA1/);
    });
    const keys = requestsTo(sent, validatePath, 'POST').map((request) => request.key);
    expect(keys).toHaveLength(2);
    expect(keys[0]).toBe(keys[1]);
  }, 15_000);

  it('never says a 5xx as not validated: it may have validated (07 §1.4), so it keeps its key, reads the punch again and shows the support code', async () => {
    const user = userEvent.setup();
    const validatePath = `/api/v1/punches/${ana.punch.punchId}/validate`;
    const { sent } = renderReviews(hr, {
      validate: (_punchId, attempt) =>
        attempt === 1 ? problem(503, 'ServiceUnavailable') : undefined,
    });
    await openAna(user);

    await user.click(validateButton());

    const alert = await within(panel()).findByRole('alert');
    expect(alert).toHaveTextContent(
      'No sabemos si el marcaje J-7Q4K1-M9XA1 se validó: el servidor no respondió. Intenta de nuevo; no se validará dos veces.',
    );
    expect(alert).not.toHaveTextContent('No pudimos validar');
    expect(alert).toHaveTextContent('Código: 4BF9-2F35');
    await waitFor(() => {
      expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}`)).toHaveLength(2);
    });

    await user.click(validateButton());
    await waitFor(() => {
      expect(announced()).toHaveTextContent(/^Validaste el marcaje J-7Q4K1-M9XA1/);
    });
    const keys = requestsTo(sent, validatePath, 'POST').map((request) => request.key);
    expect(keys).toHaveLength(2);
    expect(keys[0]).toBe(keys[1]);
  });

  it('says a 5xx after which the API did validate with the row at «Válido» (07 §1.4)', async () => {
    const user = userEvent.setup();
    renderReviews(hr, { validate: () => ({ ...problem(500, 'InternalError'), applied: true }) });
    await openAna(user);

    await user.click(validateButton());

    expect(await within(panel()).findByRole('alert')).toHaveTextContent(
      'No sabemos si el marcaje J-7Q4K1-M9XA1 se validó: el servidor no respondió.',
    );
    await waitFor(() => {
      expect(
        within(screen.getByRole('rowheader', { name: /^Ana López/ })).getByText('Válido'),
      ).toBeInTheDocument();
    });
    expect(validateButton()).toBeDisabled();
  });

  it('shows the support code of any other failure', async () => {
    const user = userEvent.setup();
    renderReviews(hr, { validate: () => problem(422, 'IdempotencyKeyReused') });
    await openAna(user);

    await user.click(validateButton());

    const alert = await within(panel()).findByRole('alert');
    expect(alert).toHaveTextContent(
      'No pudimos validar el marcaje J-7Q4K1-M9XA1. Intenta de nuevo.',
    );
    expect(alert).toHaveTextContent('Código: 4BF9-2F35');
  });

  it('says the answer of a validation with its folio even when J opened the next punch before it came (09 §2.5)', async () => {
    const user = userEvent.setup();
    const { gate, release } = heldAnswer();
    renderReviews(hr, {
      validate: () => problem(500, 'InternalError'),
      validateHeld: () => gate,
    });
    await openAna(user);

    await user.keyboard('v');
    await user.keyboard('j');
    expect(within(panel()).getByRole('heading', { level: 3 })).toHaveTextContent('Bruno Díaz');
    release();

    const alert = await within(panel()).findByRole('alert');
    expect(alert).toHaveTextContent(
      'No sabemos si el marcaje J-7Q4K1-M9XA1 se validó: el servidor no respondió. Intenta de nuevo; no se validará dos veces.',
    );
    expect(alert).toHaveTextContent('Código: 4BF9-2F35');
    expect(
      within(screen.getByRole('rowheader', { name: /^Ana López/ })).queryByText('Válido'),
    ).toBeNull();
  });

  it('says in its row that a punch was no longer under review (409) when J opened the next one before the answer', async () => {
    const user = userEvent.setup();
    const { gate, release } = heldAnswer();
    const { sent } = renderReviews(hr, {
      validate: () => problem(409, 'InvalidStateTransition'),
      validateHeld: () => gate,
      detail: (punchId) =>
        requestsTo(sent, `/api/v1/punches/${punchId}/validate`, 'POST').length > 0
          ? {
              status: 200,
              body: { ...DETAILS[punchId], status: 'Valid', statusReasonCategory: null },
            }
          : undefined,
    });
    await openAna(user);

    await user.keyboard('v');
    await user.keyboard('j');
    expect(within(panel()).getByRole('heading', { level: 3 })).toHaveTextContent('Bruno Díaz');
    release();

    expect(await within(panel()).findByRole('alert')).toHaveTextContent(
      'El marcaje J-7Q4K1-M9XA1 ya no estaba en revisión. Te mostramos su estado actual.',
    );
    // Its panel is closed, so its detail has no observer: it is read all the same, and its row says what the API holds.
    await waitFor(() => {
      expect(
        within(screen.getByRole('rowheader', { name: /^Ana López/ })).getByText('Válido'),
      ).toBeInTheDocument();
    });
    expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}`)).toHaveLength(2);
  });

  it('validates the next punch with V while the previous one is still being read again (MINOR 4901712106)', async () => {
    const user = userEvent.setup();
    const { gate, release } = heldAnswer();
    const anaValidated = () =>
      requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}/validate`, 'POST').length > 0;
    const historyReads = () =>
      requestsTo(sent, '/api/v1/punches').filter(
        (request) => request.search.get('employeeId') === ana.employee.employeeId,
      );
    const { sent } = renderReviews(hr, {
      items: [ana, anaOut, bruno],
      // The 14 days of Ana read again after the validation of her entry are held. Her exit shows the same 14 days, so J does not cancel that read:
      // the validation is over when its answer arrives, not when the reads end.
      historyHeld: () => (anaValidated() ? gate : undefined),
    });
    await openAna(user);

    await user.keyboard('v');
    await waitFor(() => {
      expect(announced()).toHaveTextContent(/^Validaste el marcaje J-7Q4K1-M9XA1 de Ana López/);
    });
    expect(historyReads()).toHaveLength(2);

    await user.keyboard('j');
    await within(panel()).findByText('Kiosco');
    expect(validateButton()).toBeEnabled();
    await user.keyboard('v');

    await waitFor(() => {
      expect(
        requestsTo(sent, `/api/v1/punches/${anaOut.punch.punchId}/validate`, 'POST'),
      ).toHaveLength(1);
    });
    await waitFor(() => {
      expect(announced()).toHaveTextContent(/^Validaste el marcaje J-7Q4K4-M9XA4 de Ana López/);
    });
    release();
    await waitFor(() => {
      for (const row of screen.getAllByRole('rowheader', { name: /^Ana López/ })) {
        expect(within(row).getByText('Válido')).toBeInTheDocument();
      }
    });
  });

  it('keeps the comment written for the next punch when the validation of the previous one succeeds', async () => {
    const user = userEvent.setup();
    const { gate, release } = heldAnswer();
    renderReviews(hr, { validateHeld: () => gate });
    await openAna(user);

    await user.keyboard('v');
    await user.click(within(panel()).getByRole('button', { name: 'Siguiente' }));
    expect(within(panel()).getByRole('heading', { level: 3 })).toHaveTextContent('Bruno Díaz');
    await user.type(
      within(panel()).getByLabelText('Comentario de la validación'),
      'Salida estimada: confirmar con su jefe',
    );
    release();

    await waitFor(() => {
      expect(announced()).toHaveTextContent(/^Validaste el marcaje J-7Q4K1-M9XA1 de Ana López/);
    });
    expect(within(panel()).getByLabelText('Comentario de la validación')).toHaveValue(
      'Salida estimada: confirmar con su jefe',
    );
  });

  it('offers no "Validar" to an auditor, who reads the inbox only, and V does nothing', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(auditor);
    await openAna(user);

    expect(within(panel()).queryByRole('button', { name: /^Validar/ })).not.toBeInTheDocument();
    expect(
      within(panel()).getByText('Solo lectura: tu rol no valida marcajes.'),
    ).toBeInTheDocument();
    await user.keyboard('v');
    expect(sent.filter((request) => request.method === 'POST')).toEqual([]);
  });
});

describe('"Siguiente" (J) and "Anterior" (K), announced and that can be turned off (WCAG 2.1.4)', () => {
  it('RF_VER_014_moves_through_the_punches_loaded_with_J_and_K_and_says_which_one_opened', async () => {
    const user = userEvent.setup();
    renderReviews(hr);
    await reviewsTable();
    const moves = within(panel()).getByRole('status', { name: 'Marcaje abierto' });
    expect(
      within(panel()).getByText(
        /^V valida el marcaje abierto, J abre el siguiente y K el anterior/,
      ),
    ).toBeInTheDocument();
    expect(within(panel()).getByRole('button', { name: 'Siguiente' })).toHaveAttribute(
      'aria-keyshortcuts',
      'J',
    );
    expect(within(panel()).getByRole('button', { name: 'Anterior' })).toHaveAttribute(
      'aria-keyshortcuts',
      'K',
    );

    await user.keyboard('j');
    expect(moves).toHaveTextContent('Marcaje 1 de 3: Ana López, Entrada del 10/12/2026, 08:57.');
    await user.keyboard('j');
    expect(moves).toHaveTextContent(
      'Marcaje 2 de 3: Bruno Díaz, Salida del 07/12/2026, 17:30 (estimada).',
    );
    expect(openButton('Bruno Díaz', '07/12/2026, 17:30 (estimada)')).toHaveAttribute(
      'aria-current',
      'true',
    );
    await user.keyboard('k');
    expect(moves).toHaveTextContent('Marcaje 1 de 3: Ana López, Entrada del 10/12/2026, 08:57.');
    // At the first one, "Anterior" stops: the list does not wrap around.
    expect(within(panel()).getByRole('button', { name: 'Anterior' })).toBeDisabled();
    await user.keyboard('k');
    expect(openButton('Ana López', '10/12/2026, 08:57')).toHaveAttribute('aria-current', 'true');

    await user.click(within(panel()).getByRole('button', { name: 'Siguiente' }));
    await user.click(within(panel()).getByRole('button', { name: 'Siguiente' }));
    expect(moves).toHaveTextContent('Marcaje 3 de 3: Carla Méndez, Entrada del 10/12/2026, 11:30.');
    expect(within(panel()).getByRole('button', { name: 'Siguiente' })).toBeDisabled();
  });

  it('turns the shortcuts off: J, K and V do nothing, and the buttons still work', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await reviewsTable();

    await user.click(within(panel()).getByRole('checkbox', { name: 'Usar atajos de teclado' }));
    expect(
      within(panel()).getByRole('checkbox', { name: 'Usar atajos de teclado' }),
    ).toHaveAccessibleDescription(
      'Los atajos están desactivados. Usa los botones «Validar», «Siguiente» y «Anterior».',
    );
    await user.keyboard('j');
    expect(
      within(panel()).getByText(/Elige un marcaje de la lista para ver por qué está en revisión/),
    ).toBeInTheDocument();

    const next = within(panel()).getByRole('button', { name: 'Siguiente' });
    expect(next).not.toHaveAttribute('aria-keyshortcuts');
    await user.click(next);
    await within(panel()).findByText('App del celular');
    expect(validateButton()).not.toHaveAttribute('aria-keyshortcuts');
    await user.keyboard('v');
    expect(sent.filter((request) => request.method === 'POST')).toEqual([]);
  });

  it('keeps the shortcuts off after the inbox is read again (the panel unmounts while it is empty; WCAG 2.1.4)', async () => {
    const user = userEvent.setup();
    // The inbox read again is held until the panel is seen gone, so the test does not depend on how fast the answer comes.
    let gate: Promise<void> | undefined;
    const { sent } = renderReviews(hr, { inbox: () => gate });
    await reviewsTable();
    await user.click(within(panel()).getByRole('checkbox', { name: 'Usar atajos de teclado' }));

    // "Aplicar filtros" and "Limpiar filtros" read the inbox from nothing: the list empties and the panel goes, then comes back with the answer.
    for (const action of ['Aplicar filtros', 'Limpiar filtros']) {
      let release: () => void = () => undefined;
      gate = new Promise<void>((resolve) => {
        release = resolve;
      });
      await user.click(screen.getByRole('button', { name: action }));
      await waitFor(() => {
        expect(screen.queryByRole('region', { name: 'Detalle del marcaje' })).toBeNull();
      });
      gate = undefined;
      release();
      await reviewsTable();
      expect(
        within(panel()).getByRole('checkbox', { name: 'Usar atajos de teclado' }),
      ).not.toBeChecked();
    }

    await user.click(openButton('Ana López', '10/12/2026, 08:57'));
    await within(panel()).findByText('App del celular');
    expect(validateButton()).toBeEnabled();
    expect(validateButton()).not.toHaveAttribute('aria-keyshortcuts');
    await user.keyboard('v');
    expect(requestsTo(sent, `/api/v1/punches/${ana.punch.punchId}/validate`, 'POST')).toEqual([]);
  });

  it('never acts while the person writes in a field of the page', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await openAna(user);

    await user.type(screen.getByLabelText('Folio'), 'vjk');
    expect(screen.getByLabelText('Folio')).toHaveValue('vjk');
    expect(openButton('Ana López', '10/12/2026, 08:57')).toHaveAttribute('aria-current', 'true');
    expect(sent.filter((request) => request.method === 'POST')).toEqual([]);
  });
});

describe('what the panel shows when the detail cannot be read', () => {
  it('reads nothing more for a role without Punch.View, and keeps what the list gave', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(inboxOnly);
    await reviewsTable();

    await user.click(openButton('Ana López', '10/12/2026, 08:57'));

    const box = panel();
    expect(
      within(box).getByText(
        'Tu rol no permite ver el detalle de los marcajes. La lista muestra su motivo y su riesgo.',
      ),
    ).toBeInTheDocument();
    expect(
      within(box).getByText('Ubicación en la zona del centro: fuera de la zona'),
    ).toBeInTheDocument();
    expect(sent.filter((request) => request.path.startsWith('/api/v1/punches'))).toEqual([]);
    // No folio search either: it reads the punches of others.
    expect(screen.queryByLabelText('Folio')).not.toBeInTheDocument();
  });

  it('says that a punch out of reach or gone left the inbox (404), and offers no "Validar"', async () => {
    const user = userEvent.setup();
    renderReviews(hr, { detail: () => problem(404, 'NotFound') });
    await reviewsTable();

    await user.click(openButton('Ana López', '10/12/2026, 08:57'));

    expect(
      await within(panel()).findByText('Este marcaje ya no está en tu bandeja'),
    ).toBeInTheDocument();
    expect(validateButton()).toBeDisabled();
  });

  it('says "Sin acceso" to the detail when the API refuses it (403), whatever the session said', async () => {
    const user = userEvent.setup();
    renderReviews(hr, {
      detail: () => problem(403, 'Forbidden'),
      notes: () => problem(403, 'Forbidden'),
    });
    await reviewsTable();

    await user.click(openButton('Ana López', '10/12/2026, 08:57'));

    expect(
      await within(panel()).findAllByText('No tienes acceso al detalle de este marcaje.'),
    ).not.toHaveLength(0);
    expect(validateButton()).toBeDisabled();
  });
});

describe('the search by folio (RF-MAR-012 CA1: "RH puede buscar el marcaje por ese folio")', () => {
  it('finds a punch of the inbox by its folio written in any way and opens it in the panel', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      folio: () => page([bruno.punch]),
    });
    await reviewsTable();

    await user.type(screen.getByLabelText('Folio'), ' j-7q4k2 m9xa2 ');
    await user.click(screen.getByRole('button', { name: 'Buscar' }));

    expect(
      await screen.findByText('Folio J-7Q4K2-M9XA2: Salida del 07/12/2026, 17:30 (estimada)'),
    ).toBeInTheDocument();
    expect(
      Object.fromEntries(
        requestsTo(sent, '/api/v1/punches')
          .find((request) => request.search.has('folio'))
          ?.search.entries() ?? [],
      ),
    ).toEqual({ folio: 'j-7q4k2 m9xa2', limit: '1' });

    await user.click(
      screen.getByRole('button', { name: 'Ver el detalle del marcaje J-7Q4K2-M9XA2' }),
    );
    expect(
      within(panel()).getByRole('heading', {
        level: 3,
        name: 'Bruno Díaz Salida del 07/12/2026, 17:30 (estimada)',
      }),
    ).toHaveFocus();
  });

  it('checks the shape of the folio before asking, and says when no punch in reach has it', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await reviewsTable();

    await user.type(screen.getByLabelText('Folio'), 'J-7Q4K');
    await user.click(screen.getByRole('button', { name: 'Buscar' }));
    expect(screen.getByLabelText('Folio')).toHaveAccessibleDescription(
      /Escribe un folio como J-7K3P9-Q2D4X\./,
    );
    expect(screen.getByLabelText('Folio')).toHaveFocus();
    expect(sent.some((request) => request.search.has('folio'))).toBe(false);

    await user.clear(screen.getByLabelText('Folio'));
    await user.type(screen.getByLabelText('Folio'), 'J-ZZZZZ-ZZZZZ');
    await user.click(screen.getByRole('button', { name: 'Buscar' }));
    expect(
      await screen.findByText('Ningún marcaje a tu alcance tiene ese folio.'),
    ).toBeInTheDocument();
  });

  it('says the state of a punch that is not in the list, and how to find one under review', async () => {
    const user = userEvent.setup();
    const outside = summary(8, { status: 'UnderReview' });
    const valid = summary(9, { status: 'Valid' });
    renderReviews(hr, {
      folio: (folio) => page([folio.includes('8') ? outside : valid]),
    });
    await reviewsTable();

    await user.type(screen.getByLabelText('Folio'), outside.folio);
    await user.click(screen.getByRole('button', { name: 'Buscar' }));
    expect(
      await screen.findByText(/^Está en revisión, pero no entre los marcajes cargados/),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Ver el detalle/ })).not.toBeInTheDocument();

    await user.clear(screen.getByLabelText('Folio'));
    await user.type(screen.getByLabelText('Folio'), valid.folio);
    await user.click(screen.getByRole('button', { name: 'Buscar' }));
    const found = await screen.findByText(`Folio ${valid.folio}: Entrada del 10/12/2026, 08:57`);
    expect(found.parentElement).toHaveTextContent('Válido');
    expect(screen.queryByText(/^Está en revisión, pero no/)).not.toBeInTheDocument();
  });
});
