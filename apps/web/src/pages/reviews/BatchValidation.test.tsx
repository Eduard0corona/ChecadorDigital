import type { PunchDetail, PunchReviewItem, PunchSummary } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

const ME = '0190a000-0000-7000-8000-000000000001';
const SITE_NORTE = '0190a000-0000-7000-8000-0000000000b1';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const BATCH = '/api/v1/punch-reviews/validate-batch';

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
// 07 §2.3: RH and a manager validate (PunchReview.Resolve); an auditor reads the inbox only; a role with the inbox and without Punch.View validates
// with what the list gave.
const hr = tenantSession(
  ['HrGeneralist'],
  ['PunchReview.View', 'PunchReview.Resolve', 'Punch.View', 'Organization.View'],
);
const auditor = tenantSession(['Auditor'], ['PunchReview.View', 'Punch.View']);
const inboxOnly = tenantSession(['Custom'], ['PunchReview.View', 'PunchReview.Resolve']);

/** A punch of the inbox as the API sends it (`PunchSummary`), in Mexico City. */
const summary = (n: number, overrides: Partial<PunchSummary> = {}): PunchSummary => {
  const id = String(n).padStart(3, '0');
  return {
    punchId: `0190a000-0000-7000-8000-000000000${id}`,
    clientPunchId: `0190a000-0000-7000-8000-100000000${id}`,
    folio: `J-7Q${id}-M9X${id}`,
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
    municipality: null,
    fingerprint: 'a'.repeat(64),
    evidenceUpload: { selfieRequired: false, uploadPath: null },
    ...overrides,
  };
};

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

/** A simulated location (High): only its own box puts it in a batch (UX-071). */
const ana = item('Ana López', summary(1), 'High', [
  { code: 'MockLocationDetected', category: 'LocationNotVerified', severity: 'High' },
]);
/** Sent after the time allowed offline (Medium). */
const bruno = item(
  'Bruno Díaz',
  summary(2, { type: 'ClockOut', statusReasonCategory: 'TimeNotVerified' }),
  'Medium',
  [{ code: 'OfflineDelayExceeded', category: 'TimeNotVerified', severity: 'Medium' }],
);
/** A location of low accuracy (Low). */
const carla = item('Carla Méndez', summary(3), 'Low', [
  { code: 'LowLocationAccuracy', category: 'LocationNotVerified', severity: 'Low' },
]);
/** A failed method without signals. */
const diego = item('Diego Ruiz', summary(4, { occurredAt: '2026-12-10T17:30:00Z' }), null, []);

const ITEMS = [ana, bruno, carla, diego];

interface Sent {
  method: string;
  path: string;
  key: string | null;
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

interface Api {
  /** GET /punch-reviews; by default `ITEMS`. */
  items?: PunchReviewItem[];
  /** POST /punch-reviews/validate-batch, by the punches sent and the attempt; by default every punch validated. */
  batch?: (punchIds: string[], attempt: number) => Reply | undefined;
  /**
   * POST /punch-reviews/validate-batch: whether the API validated the punches although its answer is another one (lost on the way back); by default only
   * when it answers 200, and only those it says `Validated`.
   */
  applied?: (attempt: number) => boolean;
  /** GET /punches/{punchId}; by default its detail, `Valid` once validated. */
  detail?: (punchId: string) => Reply | undefined;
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

const decision = (punchId: string) => ({
  punchId,
  changeId: '0190a000-0000-7000-8000-0000000000c1',
  fromStatus: 'UnderReview',
  status: 'Valid',
  statusReasonCategory: null,
  reason: 'ReviewValidated',
  recordedAt: '2026-12-10T18:00:00.000Z',
});

/** The answer of the batch with an outcome per punch, in the order of the request (07 §4.4). */
const results = (punchIds: string[], outcomes: Record<string, string> = {}): Reply => ({
  status: 200,
  body: {
    results: punchIds.map((punchId) => {
      const outcome = outcomes[punchId] ?? 'Validated';
      return { punchId, outcome, decision: outcome === 'Validated' ? decision(punchId) : null };
    }),
  },
});

/** The detail of 07 `GET /punches/{punchId}` of an item of the inbox. */
const detailOf = (of: PunchReviewItem): PunchDetail => ({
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
});

/** The app on the inbox against a fake API of the inbox, the punches and their validation in batch. */
function renderReviews(session: ReturnType<typeof tenantSession>, api: Api = {}) {
  const sent: Sent[] = [];
  const validated = new Set<string>();
  const items = api.items ?? ITEMS;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const path = parsed.pathname;
    const body: unknown = typeof init.body === 'string' ? JSON.parse(init.body) : undefined;
    sent.push({ method, path, key: new Headers(init.headers).get('Idempotency-Key'), body });
    const reply = ({ status, body: answer, headers }: Reply) => {
      if (status === 0) {
        // No answer at all (the network): the mutator makes it an ApiProblem of status 0.
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      const json = answer === undefined ? null : JSON.stringify(answer);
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
      return reply(page(items));
    }

    if (path === '/api/v1/work-sites' && method === 'GET') {
      return reply(page([{ id: SITE_NORTE, name: 'Planta Norte' }]));
    }

    if (path === BATCH && method === 'POST') {
      const punchIds = (body as { punchIds: string[] }).punchIds;
      const attempt = sent.filter((request) => request.path === BATCH).length;
      const answer = api.batch?.(punchIds, attempt) ?? results(punchIds);
      if (answer.status === 200) {
        const outcomes = (answer.body as { results: { punchId: string; outcome: string }[] })
          .results;
        for (const outcome of outcomes) {
          if (outcome.outcome === 'Validated') {
            validated.add(outcome.punchId);
          }
        }
      } else if (api.applied?.(attempt) === true) {
        punchIds.forEach((punchId) => validated.add(punchId));
      }

      return reply(answer);
    }

    if (path === '/api/v1/punches' && method === 'GET') {
      return reply(page([]));
    }

    const match = /^\/api\/v1\/punches\/([^/]+)(\/annotations)?$/.exec(path);
    const punchId = match?.[1];
    if (punchId !== undefined && method === 'GET') {
      if (match?.[2] === '/annotations') {
        return reply({ status: 200, body: { items: [] } });
      }

      const of = items.find((candidate) => candidate.punch.punchId === punchId);
      const own = api.detail?.(punchId);
      return reply(
        own ??
          (of === undefined
            ? problem(404, 'NotFound')
            : {
                status: 200,
                body: validated.has(punchId)
                  ? { ...detailOf(of), status: 'Valid', statusReasonCategory: null }
                  : detailOf(of),
              }),
      );
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: ['/asistencia'] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent };
}

const batches = (sent: Sent[]) =>
  sent.filter((request) => request.path === BATCH && request.method === 'POST');

const reviewsTable = () =>
  screen.findByRole('table', {
    name: 'Marcajes en revisión, del riesgo más alto al más bajo y, en cada nivel, del más antiguo al más reciente',
  });

const selectAll = () =>
  screen.getByRole('checkbox', { name: 'Seleccionar todos menos los de riesgo Alto, hasta 50' });

/** The box of the row of a punch. */
const box = (name: string, when = '10/12/2026, 08:57') =>
  screen.getByRole('checkbox', { name: `Incluir en el lote el marcaje de ${name} del ${when}` });

const validateSelected = (count: number) =>
  screen.getByRole('button', { name: `Validar seleccionados (${String(count)})` });

const dialog = () => screen.getByRole('dialog');

const announced = () => screen.getByRole('status', { name: 'Resultado de la validación en lote' });

const rowHeader = (name: string) => screen.getByRole('rowheader', { name: new RegExp(`^${name}`) });

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the validation in batch (09 UX-071: selección múltiple → "Validar seleccionados (12)" con confirmación; RN-206)', () => {
  it('RF_VER_014_validates_the_punches_marked_in_one_batch_after_a_confirmation_with_the_count_and_the_reasons_included', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await reviewsTable();

    // Nothing marked: the button says (0) and does nothing, but stays reachable (aria-disabled), with how the batch works.
    const button = validateSelected(0);
    expect(button).toHaveAttribute('aria-disabled', 'true');
    expect(button).toHaveAccessibleDescription(
      'Marca los marcajes que ya revisaste para validarlos juntos, hasta 50 por lote. «Seleccionar todos» deja fuera los de riesgo Alto: márcalos uno por uno.',
    );
    await user.click(button);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

    await user.click(box('Bruno Díaz'));
    await user.click(box('Diego Ruiz', '10/12/2026, 11:30'));
    await user.click(validateSelected(2));

    const confirmation = dialog();
    expect(confirmation).toHaveAccessibleName('¿Validar 2 marcajes en revisión?');
    expect(confirmation).toHaveAccessibleDescription(
      'Cada uno pasará a «Válido» y quedará registrado que tú lo validaste. El marcaje no cambia: ni su hora ni sus datos.',
    );
    const reasons = within(confirmation).getByRole('region', { name: 'Motivos incluidos' });
    expect(
      within(reasons)
        .getAllByRole('listitem')
        .map((reason) => reason.textContent),
    ).toEqual([
      'Se envió después del tiempo permitido sin conexión: 1 marcaje',
      'No se confirmó la ubicación: 1 marcaje',
    ]);
    expect(within(confirmation).queryByText(/riesgo Alto/)).not.toBeInTheDocument();
    expect(batches(sent)).toEqual([]);

    await user.type(
      within(confirmation).getByLabelText('Comentario para todos'),
      'Revisados con su jefe',
    );
    await user.click(within(confirmation).getByRole('button', { name: 'Validar 2 marcajes' }));

    await waitFor(() => {
      expect(announced()).toHaveTextContent('Se validaron los 2 marcajes del lote.');
    });
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(batches(sent)).toHaveLength(1);
    expect(batches(sent)[0]?.body).toEqual({
      punchIds: [bruno.punch.punchId, diego.punch.punchId],
      comment: 'Revisados con su jefe',
    });
    expect(batches(sent)[0]?.key).toMatch(UUID);
    // Each row keeps its place, says «Válido» and has no box any more; the list is not read again.
    for (const name of ['Bruno Díaz', 'Diego Ruiz']) {
      expect(within(rowHeader(name)).getByText('Válido')).toBeInTheDocument();
    }
    expect(screen.queryByRole('checkbox', { name: /Bruno Díaz/ })).not.toBeInTheDocument();
    expect(sent.filter((request) => request.path === '/api/v1/punch-reviews')).toHaveLength(1);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    // 09 §8.2: the focus goes back to the button that opened the confirmation.
    expect(validateSelected(0)).toHaveFocus();
  });

  it('RF_VER_014_leaves_the_punches_of_risk_Alto_out_of_select_all_unless_they_are_marked_one_by_one', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await reviewsTable();

    await user.click(selectAll());
    expect(selectAll()).toBeChecked();
    expect(box('Ana López')).not.toBeChecked();
    expect(box('Ana López')).toHaveAccessibleDescription(
      'Riesgo Alto: «Seleccionar todos» no lo incluye. Márcalo solo si ya revisaste su evidencia. Marca los marcajes que ya revisaste para validarlos juntos, hasta 50 por lote. «Seleccionar todos» deja fuera los de riesgo Alto: márcalos uno por uno.',
    );
    expect(validateSelected(3)).toBeInTheDocument();

    // Marked one by one, it goes in the batch, and the confirmation says so.
    await user.click(box('Ana López'));
    await user.click(validateSelected(4));
    const confirmation = dialog();
    expect(
      within(confirmation).getByText('Incluye 1 marcaje de riesgo Alto que marcaste tú.'),
    ).toBeInTheDocument();
    expect(
      within(within(confirmation).getByRole('region', { name: 'Motivos incluidos' }))
        .getAllByRole('listitem')
        .map((reason) => reason.textContent),
    ).toEqual([
      'Ubicación simulada detectada en el celular: 1 marcaje',
      'Se envió después del tiempo permitido sin conexión: 1 marcaje',
      'La ubicación llegó con poca precisión: 1 marcaje',
      'No se confirmó la ubicación: 1 marcaje',
    ]);
    await user.click(within(confirmation).getByRole('button', { name: 'Validar 4 marcajes' }));

    await waitFor(() => {
      expect(announced()).toHaveTextContent('Se validaron los 4 marcajes del lote.');
    });
    expect(batches(sent)[0]?.body).toEqual({
      punchIds: ITEMS.map((of) => of.punch.punchId),
      comment: null,
    });
  });

  it('says "Seleccionar todos" mixed, fills the batch from it and empties it when checked', async () => {
    const user = userEvent.setup();
    renderReviews(hr);
    await reviewsTable();

    expect(selectAll()).not.toBeChecked();
    await user.click(box('Carla Méndez'));
    expect(selectAll()).toBePartiallyChecked();

    await user.click(selectAll());
    expect(selectAll()).toBeChecked();
    expect(validateSelected(3)).toBeInTheDocument();
    await user.click(selectAll());
    expect(selectAll()).not.toBeChecked();
    expect(selectAll()).not.toBePartiallyChecked();
    expect(validateSelected(0)).toHaveAttribute('aria-disabled', 'true');
  });

  it('RF_VER_014_stops_a_batch_at_50_punches_and_says_why_the_other_boxes_wait', async () => {
    const user = userEvent.setup();
    const many = Array.from({ length: 55 }, (_, index) =>
      item(`Persona ${String(index + 1)}`, summary(index + 10), 'Low', [
        { code: 'LowLocationAccuracy', category: 'LocationNotVerified', severity: 'Low' },
      ]),
    );
    const { sent } = renderReviews(hr, { items: many });
    await reviewsTable();

    await user.click(selectAll());

    expect(validateSelected(50)).toBeInTheDocument();
    expect(box('Persona 50')).toBeChecked();
    const waiting = box('Persona 51');
    expect(waiting).not.toBeChecked();
    expect(waiting).toBeDisabled();
    expect(waiting).toHaveAccessibleDescription(
      'Llegaste al máximo de 50 marcajes por lote. Valida estos y después elige los demás.',
    );
    expect(
      screen.getByText(
        'Llegaste al máximo de 50 marcajes por lote. Valida estos y después elige los demás.',
      ),
    ).toBeInTheDocument();

    // One less, and the others can be marked again.
    await user.click(box('Persona 1'));
    expect(box('Persona 51')).toBeEnabled();
    await user.click(box('Persona 51'));
    await user.click(validateSelected(50));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 50 marcajes' }));

    await waitFor(() => {
      expect(announced()).toHaveTextContent('Se validaron los 50 marcajes del lote.');
    });
    const punchIds = (batches(sent)[0]?.body as { punchIds: string[] }).punchIds;
    expect(punchIds).toHaveLength(50);
    expect(punchIds).not.toContain(many[0]?.punch.punchId);
    expect(punchIds).toContain(many[50]?.punch.punchId);
    // The next ones under review can be marked now.
    await user.click(selectAll());
    expect(validateSelected(5)).toBeInTheDocument();
  });

  it('RF_VER_014_says_the_result_of_each_punch_with_its_folio_and_keeps_marked_only_the_ones_to_send_again', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      batch: (punchIds) =>
        results(punchIds, {
          [ana.punch.punchId]: 'ConflictOfInterest',
          [bruno.punch.punchId]: 'InvalidStateTransition',
          [carla.punch.punchId]: 'PunchBusy',
        }),
      // Bruno was validated by someone else meanwhile: his detail, read again, says so.
      detail: (punchId) =>
        punchId === bruno.punch.punchId && batches(sent).length > 0
          ? { status: 200, body: { ...detailOf(bruno), status: 'Valid' } }
          : undefined,
    });
    await reviewsTable();
    await user.click(selectAll());
    await user.click(box('Ana López'));
    await user.click(validateSelected(4));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 4 marcajes' }));

    await waitFor(() => {
      expect(announced()).toHaveTextContent('Se validó 1 de 4 marcajes.');
    });
    const alert = screen.getByRole('alert');
    expect(within(alert).getByText('No se validaron 3 marcajes:')).toBeInTheDocument();
    expect(
      within(alert)
        .getAllByRole('listitem')
        .map((failure) => failure.textContent),
    ).toEqual([
      'Marcaje J-7Q001-M9X001 de Ana López: nadie valida sus propios marcajes.',
      'Marcaje J-7Q002-M9X002 de Bruno Díaz: ya no estaba en revisión. Te mostramos su estado actual.',
      'Marcaje J-7Q003-M9X003 de Carla Méndez: se estaba registrando otro cambio de su trabajador. Sigue seleccionado para que lo intentes de nuevo.',
    ]);
    expect(within(rowHeader('Diego Ruiz')).getByText('Válido')).toBeInTheDocument();
    await waitFor(() => {
      expect(within(rowHeader('Bruno Díaz')).getByText('Válido')).toBeInTheDocument();
    });
    expect(within(rowHeader('Ana López')).queryByText('Válido')).toBeNull();
    // Only the punch to send again stays marked.
    expect(box('Ana López')).not.toBeChecked();
    expect(box('Carla Méndez')).toBeChecked();
    expect(validateSelected(1)).toHaveFocus();
  });

  it('never says "not validated" when the answer was lost: it reads the punches again and their rows say «Válido» if the API did it', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      batch: () => ({ status: 0 }),
      applied: () => true,
    });
    await reviewsTable();
    await user.click(box('Bruno Díaz'));
    await user.click(box('Carla Méndez'));
    await user.click(validateSelected(2));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 2 marcajes' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Sin conexión: no sabemos si se validaron los 2 marcajes del lote. Revisa la lista e intenta de nuevo con los que sigan seleccionados; ninguno se validará dos veces.',
    );
    await waitFor(() => {
      expect(within(rowHeader('Carla Méndez')).getByText('Válido')).toBeInTheDocument();
    });
    expect(within(rowHeader('Bruno Díaz')).getByText('Válido')).toBeInTheDocument();
    expect(
      sent.filter((request) => request.path === `/api/v1/punches/${bruno.punch.punchId}`),
    ).toHaveLength(1);
    // Validated: they leave the batch by themselves.
    expect(validateSelected(0)).toBeInTheDocument();
    expect(announced()).toBeEmptyDOMElement();
  });

  it('sends the same batch again with the same key after a lost answer, so nothing is validated twice (07 §1.4)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      batch: (punchIds, attempt) => (attempt === 1 ? { status: 0 } : results(punchIds)),
    });
    await reviewsTable();
    await user.click(box('Bruno Díaz'));
    await user.click(validateSelected(1));
    await user.type(within(dialog()).getByLabelText('Comentario para todos'), 'Visto');
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 1 marcaje' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Sin conexión: no sabemos si se validó el marcaje del lote. Revisa la lista e intenta de nuevo; no se validará dos veces.',
    );
    // Not validated after all (its detail says it is still under review): it stays marked, with its comment.
    await waitFor(() => {
      expect(
        sent.filter((request) => request.path === `/api/v1/punches/${bruno.punch.punchId}`),
      ).toHaveLength(1);
    });
    expect(box('Bruno Díaz')).toBeChecked();
    await user.click(validateSelected(1));
    expect(within(dialog()).getByLabelText('Comentario para todos')).toHaveValue('Visto');
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 1 marcaje' }));

    await waitFor(() => {
      expect(announced()).toHaveTextContent('Se validó el marcaje del lote.');
    });
    const keys = batches(sent).map((request) => request.key);
    expect(keys).toHaveLength(2);
    expect(keys[0]).toBe(keys[1]);
    expect(batches(sent)[1]?.body).toEqual(batches(sent)[0]?.body);

    // A final answer drops the key: the next batch is another operation.
    await user.click(box('Carla Méndez'));
    await user.click(validateSelected(1));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 1 marcaje' }));
    await waitFor(() => {
      expect(batches(sent)).toHaveLength(3);
    });
    expect(batches(sent)[2]?.key).not.toBe(keys[0]);
  });

  it('keeps the key while the same batch is still running (409 with Retry-After), and takes a new one after a 404', async () => {
    const user = userEvent.setup();
    const answers = [problem(409, 'Conflict', { 'Retry-After': '1' }), problem(404, 'NotFound')];
    const { sent } = renderReviews(hr, {
      batch: (punchIds, attempt) => answers[attempt - 1] ?? results(punchIds),
    });
    await reviewsTable();
    await user.click(box('Bruno Díaz'));

    await user.click(validateSelected(1));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 1 marcaje' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'La validación del lote sigue en proceso. Intenta de nuevo en unos segundos.',
    );

    await user.click(validateSelected(1));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 1 marcaje' }));
    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent(
        'No se validó ninguno: uno o más marcajes ya no están en tu bandeja (ya no existen o ya no están a tu alcance). Aplica los filtros de nuevo para ver la bandeja al día.',
      );
    });

    await user.click(validateSelected(1));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 1 marcaje' }));
    await waitFor(() => {
      expect(announced()).toHaveTextContent('Se validó el marcaje del lote.');
    });
    const keys = batches(sent).map((request) => request.key);
    expect(keys).toHaveLength(3);
    expect(keys[1]).toBe(keys[0]);
    expect(keys[2]).not.toBe(keys[0]);
  });

  it('shows the support code of any other failure, and reads nothing again for a role without Punch.View', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(inboxOnly, { batch: () => problem(503, 'ServiceUnavailable') });
    await reviewsTable();
    await user.click(box('Bruno Díaz'));
    await user.click(validateSelected(1));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 1 marcaje' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(
      'No sabemos si se validó el marcaje del lote: el servidor no respondió. Revisa la lista e intenta de nuevo; no se validará dos veces.',
    );
    expect(alert).toHaveTextContent('Código: 4BF9-2F35');
    expect(sent.filter((request) => request.path.startsWith('/api/v1/punches'))).toEqual([]);
    expect(box('Bruno Díaz')).toBeChecked();
  });

  it('drops the marks and asks to apply the filters again after a batch already applied (409 without Retry-After) for a role without Punch.View (MINOR 4908542219)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(inboxOnly, { batch: () => problem(409, 'Conflict') });
    await reviewsTable();
    await user.click(box('Bruno Díaz'));
    await user.click(box('Carla Méndez'));
    await user.click(validateSelected(2));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 2 marcajes' }));

    // Nothing can be read again, so no text says the list shows their state: the rows stay as the list gave them, without their marks.
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(
      'El lote ya se había aplicado, pero su respuesta se perdió. Quitamos sus marcas: aplica los filtros de nuevo para ver la bandeja al día.',
    );
    expect(alert).not.toHaveTextContent('Te mostramos');
    expect(sent.filter((request) => request.path.startsWith('/api/v1/punches'))).toEqual([]);
    expect(box('Bruno Díaz')).not.toBeChecked();
    expect(box('Carla Méndez')).not.toBeChecked();
    expect(validateSelected(0)).toHaveFocus();
  });

  it('keeps reading the punches again after a batch already applied for whoever reads them, and says so', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      batch: () => problem(409, 'Conflict'),
      applied: () => true,
    });
    await reviewsTable();
    await user.click(box('Bruno Díaz'));
    await user.click(validateSelected(1));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 1 marcaje' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'El lote ya se había aplicado, pero su respuesta se perdió. Te mostramos el estado de cada marcaje en la lista.',
    );
    await waitFor(() => {
      expect(within(rowHeader('Bruno Díaz')).getByText('Válido')).toBeInTheDocument();
    });
    expect(
      sent.filter((request) => request.path === `/api/v1/punches/${bruno.punch.punchId}`),
    ).toHaveLength(1);
  });

  it('says a punch no longer under review without promising its state to a role without Punch.View (MINOR 4908542219)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(inboxOnly, {
      batch: (punchIds) => results(punchIds, { [bruno.punch.punchId]: 'InvalidStateTransition' }),
    });
    await reviewsTable();
    await user.click(box('Bruno Díaz'));
    await user.click(box('Carla Méndez'));
    await user.click(validateSelected(2));
    await user.click(within(dialog()).getByRole('button', { name: 'Validar 2 marcajes' }));

    await waitFor(() => {
      expect(announced()).toHaveTextContent('Se validó 1 de 2 marcajes.');
    });
    expect(within(screen.getByRole('alert')).getByRole('listitem')).toHaveTextContent(
      'Marcaje J-7Q002-M9X002 de Bruno Díaz: ya no estaba en revisión. Aplica los filtros de nuevo para ver la bandeja al día.',
    );
    expect(sent.filter((request) => request.path.startsWith('/api/v1/punches'))).toEqual([]);
    expect(box('Bruno Díaz')).not.toBeChecked();
  });

  it('offers no boxes and no batch to an auditor, who reads the inbox only', async () => {
    renderReviews(auditor);
    await reviewsTable();

    expect(screen.queryByRole('checkbox', { name: /lote|Seleccionar todos/ })).toBeNull();
    expect(screen.queryByRole('button', { name: /^Validar seleccionados/ })).toBeNull();
  });

  it('never runs a shortcut of the panel while the confirmation is open, and cancelling gives the focus back', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await reviewsTable();
    await user.click(
      screen.getByRole('button', {
        name: 'Bruno Díaz: ver el detalle de su marcaje del 10/12/2026, 08:57',
      }),
    );
    const panel = screen.getByRole('region', { name: 'Detalle del marcaje' });
    await within(panel).findByText('App del celular');
    await user.click(box('Bruno Díaz'));
    await user.click(validateSelected(1));

    // The focus stayed on the button (jsdom does not move it into the dialog): J and V still do nothing.
    await user.keyboard('jv');
    await user.type(within(dialog()).getByLabelText('Comentario para todos'), 'v');
    expect(within(dialog()).getByLabelText('Comentario para todos')).toHaveValue('v');
    expect(within(panel).getByRole('heading', { level: 3 })).toHaveTextContent('Bruno Díaz');
    expect(sent.filter((request) => request.method === 'POST')).toEqual([]);

    // Escape on a modal <dialog>: the browser fires "cancel" on it.
    fireEvent(dialog(), new Event('cancel', { cancelable: true }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(validateSelected(1)).toHaveFocus();
    expect(box('Bruno Díaz')).toBeChecked();
  });
});
