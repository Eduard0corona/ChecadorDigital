import type { PunchDetail, PunchReviewItem, PunchSummary } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

const ME = '0190a000-0000-7000-8000-000000000001';
const SITE_NORTE = '0190a000-0000-7000-8000-0000000000b1';
const CORRECTION = '0190a000-0000-7000-8000-0000000000f1';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const REASON = 'Registró desde su casa con la ubicación simulada; lo confirmó su jefe.';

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
// 05 §4.6 and 07 §2.3: RH reviews, reads the punches of others and proposes corrections (Correction.Propose, the permission of 07
// POST /punches/{punchId}/request-invalidation); a role may review without proposing, or propose without validating; an auditor does neither.
const REVIEWS = ['PunchReview.View', 'PunchReview.Resolve', 'Punch.View', 'Organization.View'];
const hr = tenantSession(['HrGeneralist'], [...REVIEWS, 'Correction.Propose']);
const reviewerOnly = tenantSession(['Custom'], REVIEWS);
const proposerOnly = tenantSession(
  ['Custom'],
  ['PunchReview.View', 'Punch.View', 'Correction.Propose'],
);
const auditor = tenantSession(['Auditor'], ['PunchReview.View', 'Punch.View']);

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
  municipality: null,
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
/** Sent after the time allowed offline (Medium). */
const bruno = item(
  'Bruno Díaz',
  summary(2, { type: 'ClockOut', occurredAt: '2026-12-10T17:30:00Z' }),
  'Medium',
  [{ code: 'OfflineDelayExceeded', category: 'TimeNotVerified', severity: 'Medium' }],
);

const ITEMS = [ana, bruno];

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
  /** POST /request-invalidation: the API made the proposal although the answer is the one above (lost on the way back). */
  applied?: boolean;
}

interface Api {
  /** POST /punches/{punchId}/request-invalidation, by the attempt; by default the proposal (201). */
  propose?: (attempt: number) => Reply | undefined;
  /** GET /punches/{punchId}; by default its detail, with its open correction once proposed. */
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

/** 07 POST /corrections, 201: the proposal waits for the worker until the end of 15 December in Mexico City. */
const proposal: Reply = {
  status: 201,
  body: {
    correctionId: CORRECTION,
    status: 'PendingEmployee',
    responseDueAt: '2026-12-16T05:59:59.999Z',
    contentSha256: 'q'.repeat(43),
    proposedLocal: null,
  },
  headers: { Location: `/api/v1/corrections/${CORRECTION}` },
};

/** The app on the inbox against a fake API of the inbox, the punches and the proposal of their invalidation. */
function renderReviews(session: ReturnType<typeof tenantSession>, api: Api = {}) {
  const sent: Sent[] = [];
  const proposed = new Set<string>();
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const path = new URL(url, 'https://web.test').pathname;
    sent.push({
      method,
      path,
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
      return reply(page(ITEMS));
    }

    if (path === '/api/v1/work-sites' && method === 'GET') {
      return reply(page([{ id: SITE_NORTE, name: 'Planta Norte' }]));
    }

    if (path === '/api/v1/punches' && method === 'GET') {
      return reply(page([]));
    }

    const match = /^\/api\/v1\/punches\/([^/]+)(\/annotations|\/request-invalidation)?$/.exec(path);
    const punchId = match?.[1];
    if (punchId !== undefined) {
      if (match?.[2] === '/annotations' && method === 'GET') {
        return reply({ status: 200, body: { items: [] } });
      }

      if (match?.[2] === '/request-invalidation' && method === 'POST') {
        const attempt = sent.filter((request) => request.path === path).length;
        const answer = api.propose?.(attempt) ?? proposal;
        if (answer.status === 201 || answer.applied === true) {
          proposed.add(punchId);
        }

        return reply(answer);
      }

      const of = ITEMS.find((candidate) => candidate.punch.punchId === punchId);
      if (match?.[2] === undefined && method === 'GET' && of !== undefined) {
        // RN-170: a proposal leaves the punch under review, now with its open correction.
        return reply(
          api.detail?.(punchId) ?? {
            status: 200,
            body: {
              ...detailOf(of),
              openCorrectionId: proposed.has(punchId) ? CORRECTION : null,
            },
          },
        );
      }
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: ['/asistencia'] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent };
}

const ANA_PROPOSE = `/api/v1/punches/${ana.punch.punchId}/request-invalidation`;

const proposals = (sent: Sent[]) =>
  sent.filter((request) => request.path === ANA_PROPOSE && request.method === 'POST');

const detailReads = (sent: Sent[]) =>
  sent.filter(
    (request) =>
      request.path === `/api/v1/punches/${ana.punch.punchId}` && request.method === 'GET',
  );

const panel = () => screen.getByRole('region', { name: 'Detalle del marcaje' });

/** Opens Ana's punch from the list and waits for its detail. */
async function openAna(user: ReturnType<typeof userEvent.setup>) {
  await screen.findByRole('table', {
    name: 'Marcajes en revisión, del riesgo más alto al más bajo y, en cada nivel, del más antiguo al más reciente',
  });
  await user.click(
    screen.getByRole('button', {
      name: 'Ana López: ver el detalle de su marcaje del 10/12/2026, 08:57',
    }),
  );
  await within(panel()).findByText('App del celular');
}

const proposeButton = () =>
  within(panel()).getByRole('button', {
    name: 'Proponer invalidación del marcaje de Ana López',
  });

const dialog = () =>
  screen.getByRole('dialog', { name: 'Proponer la invalidación del marcaje J-7Q4K1-M9XA1' });

const confirmButton = () => within(dialog()).getByRole('button', { name: 'Proponer invalidación' });

/** Chooses the reason of the catalogue and writes its text in the dialog open. */
async function writeReason(user: ReturnType<typeof userEvent.setup>, label = 'Otro') {
  await user.selectOptions(within(dialog()).getByLabelText('Tipo de motivo (obligatorio)'), label);
  await user.type(within(dialog()).getByLabelText('Motivo (obligatorio)'), REASON);
}

const announced = () =>
  within(panel()).getByRole('status', { name: 'Resultado de la propuesta de invalidación' });

const rowHeader = () => screen.getByRole('rowheader', { name: /^Ana López/ });

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('"Proponer invalidación" (09 UX-071, atajo I; 07 POST /punches/{punchId}/request-invalidation; RN-170)', () => {
  it('RF_VER_014_proposes_the_invalidation_of_the_punch_open_to_the_worker_and_says_with_its_folio_that_it_stays_under_review', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await openAna(user);
    expect(proposeButton()).toHaveAttribute('aria-keyshortcuts', 'I');

    await user.click(proposeButton());

    // The dialog says what happens before anything is sent (RN-170: a proposal, never a direct invalidation).
    expect(dialog()).toHaveAccessibleDescription(
      'Es una propuesta a Ana López, no una invalidación: el marcaje sigue en revisión y cuenta en su jornada hasta que acepte. Si no acepta o no responde, no cambia nada. Verá el motivo que escribas.',
    );
    expect(
      within(within(dialog()).getByLabelText('Tipo de motivo (obligatorio)'))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual([
      'Elige uno',
      'Se le olvidó registrar',
      'No tenía señal',
      'Falló la app',
      'Falló el kiosco',
      'Otro',
    ]);
    await writeReason(user);
    expect(proposals(sent)).toEqual([]);
    await user.click(confirmButton());

    await waitFor(() => {
      expect(announced()).toHaveTextContent(
        'Propusiste a Ana López invalidar el marcaje J-7Q4K1-M9XA1. Sigue en revisión y cuenta en su jornada hasta que acepte la propuesta; si no la acepta, no cambia nada. Tiene hasta el 15/12/2026 para responder.',
      );
    });
    expect(proposals(sent)).toHaveLength(1);
    expect(proposals(sent)[0]?.body).toEqual({ reasonCode: 'Other', reasonText: REASON });
    expect(proposals(sent)[0]?.key).toMatch(UUID);
    // 09 §8.2: the dialog closed and the focus went back to the button that opened it.
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(proposeButton()).toHaveFocus();

    // Read again: still under review (its row has no other state), now with its open correction; nothing says it was invalidated.
    await waitFor(() => {
      expect(within(panel()).getByText('Tiene una corrección abierta.')).toBeInTheDocument();
    });
    expect(detailReads(sent)).toHaveLength(2);
    expect(within(panel()).getByText('Estado').nextElementSibling).toHaveTextContent('En revisión');
    expect(within(rowHeader()).queryByText(/Válido|Invalidado/)).toBeNull();
    expect(panel().textContent).not.toMatch(/Invalidado|se invalidó/);
    expect(within(panel()).queryByRole('alert')).not.toBeInTheDocument();
  });

  it('says before proposing again that a new proposal withdraws the open correction when its proposer or HR makes it (RN-160, RN-187)', async () => {
    const user = userEvent.setup();
    renderReviews(hr);
    await openAna(user);
    await user.click(proposeButton());
    expect(dialog()).not.toHaveAccessibleDescription(/corrección sin resolver/);
    await writeReason(user);
    await user.click(confirmButton());
    await waitFor(() => {
      expect(within(panel()).getByText('Tiene una corrección abierta.')).toBeInTheDocument();
    });

    await user.click(proposeButton());

    expect(dialog()).toHaveAccessibleDescription(
      'Es una propuesta a Ana López, no una invalidación: el marcaje sigue en revisión y cuenta en su jornada hasta que acepte. Si no acepta o no responde, no cambia nada. Verá el motivo que escribas. Ya tiene una corrección sin resolver: si la propusiste tú o eres de RH, esta propuesta la retira y toma su lugar; si no, no se propondrá nada.',
    );
  });

  it('RF_VER_014_asks_for_a_reason_of_the_catalogue_and_its_text_before_proposing_and_opens_with_I', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await openAna(user);
    const title = within(panel()).getByRole('heading', { level: 3 });
    expect(title).toHaveFocus();

    await user.keyboard('i');

    const button = confirmButton();
    expect(button).toBeDisabled();
    expect(within(dialog()).getByLabelText('Motivo (obligatorio)')).toBeRequired();
    expect(within(dialog()).getByLabelText('Motivo (obligatorio)')).toHaveAttribute(
      'maxLength',
      '1000',
    );
    await user.type(within(dialog()).getByLabelText('Motivo (obligatorio)'), 'Simulada');
    expect(
      within(dialog()).getByText('8 de al menos 10 caracteres y hasta 1,000'),
    ).toBeInTheDocument();
    await user.selectOptions(
      within(dialog()).getByLabelText('Tipo de motivo (obligatorio)'),
      'Otro',
    );
    expect(button).toBeDisabled();
    await user.type(within(dialog()).getByLabelText('Motivo (obligatorio)'), ' GPS');
    expect(button).toBeEnabled();
    await user.selectOptions(
      within(dialog()).getByLabelText('Tipo de motivo (obligatorio)'),
      'Elige uno',
    );
    expect(button).toBeDisabled();

    // Escape on a modal <dialog>: the browser fires "cancel" on it. Nothing is sent, and the focus goes back where it was when I opened it.
    fireEvent(dialog(), new Event('cancel', { cancelable: true }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(title).toHaveFocus();
    expect(proposals(sent)).toEqual([]);
  });

  it('says that the punch was no longer under review (409) without proposing anything, and its row says its state', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      propose: () => problem(409, 'InvalidStateTransition'),
      detail: (punchId) =>
        punchId === ana.punch.punchId && proposals(sent).length > 0
          ? { status: 200, body: { ...detailOf(ana), status: 'Valid', statusReasonCategory: null } }
          : undefined,
    });
    await openAna(user);

    await user.click(proposeButton());
    await writeReason(user);
    await user.click(confirmButton());

    expect(await within(panel()).findByRole('alert')).toHaveTextContent(
      'No se propuso nada: el marcaje J-7Q4K1-M9XA1 ya no estaba en revisión.',
    );
    await waitFor(() => {
      expect(within(rowHeader()).getByText('Válido')).toBeInTheDocument();
    });
    expect(proposeButton()).toBeDisabled();
  });

  it('keeps the same key and the reason when the answer was lost, reads the punch again, and never says "not proposed" (07 §1.4)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      propose: (attempt) => (attempt === 1 ? { status: 0 } : undefined),
    });
    await openAna(user);

    await user.click(proposeButton());
    await writeReason(user, 'Falló la app');
    await user.click(confirmButton());

    const alert = await within(panel()).findByRole('alert');
    expect(alert).toHaveTextContent(
      'Sin conexión: no sabemos si se propuso la invalidación del marcaje J-7Q4K1-M9XA1. Vuelve a enviarla: conservamos tu motivo y no se propondrá dos veces.',
    );
    expect(alert).not.toHaveTextContent(/No pudimos|No se propuso/);
    await waitFor(() => {
      expect(detailReads(sent)).toHaveLength(2);
    });

    // The dialog opens again with the same reason, and the same body goes with the same key.
    await user.click(proposeButton());
    expect(within(dialog()).getByLabelText('Tipo de motivo (obligatorio)')).toHaveValue(
      'AppFailure',
    );
    expect(within(dialog()).getByLabelText('Motivo (obligatorio)')).toHaveValue(REASON);
    await user.click(confirmButton());

    await waitFor(() => {
      expect(announced()).toHaveTextContent(/^Propusiste a Ana López invalidar el marcaje/);
    });
    const attempts = proposals(sent);
    expect(attempts).toHaveLength(2);
    expect(attempts[1]?.key).toBe(attempts[0]?.key);
    expect(attempts[1]?.body).toEqual(attempts[0]?.body);

    // A proposal made drops the key and the reason: the next one is another operation.
    await user.click(proposeButton());
    expect(within(dialog()).getByLabelText('Motivo (obligatorio)')).toHaveValue('');
    await writeReason(user);
    await user.click(confirmButton());
    await waitFor(() => {
      expect(proposals(sent)).toHaveLength(3);
    });
    expect(proposals(sent)[2]?.key).not.toBe(attempts[0]?.key);
  });

  it('never says a 5xx as not proposed: it shows the support code, reads the punch again (which may show the proposal made) and keeps the key', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      propose: (attempt) =>
        attempt === 1 ? { ...problem(503, 'ServiceUnavailable'), applied: true } : undefined,
    });
    await openAna(user);

    await user.click(proposeButton());
    await writeReason(user);
    await user.click(confirmButton());

    const alert = await within(panel()).findByRole('alert');
    expect(alert).toHaveTextContent(
      'No sabemos si se propuso la invalidación del marcaje J-7Q4K1-M9XA1: el servidor no respondió. Vuelve a enviarla: conservamos tu motivo y no se propondrá dos veces.',
    );
    expect(alert).toHaveTextContent('Código: 4BF9-2F35');
    expect(alert).not.toHaveTextContent(/No pudimos|No se propuso/);
    // The API did make it: the punch read again says so.
    await waitFor(() => {
      expect(within(panel()).getByText('Tiene una corrección abierta.')).toBeInTheDocument();
    });

    await user.click(proposeButton());
    await user.click(confirmButton());
    await waitFor(() => {
      expect(proposals(sent)).toHaveLength(2);
    });
    expect(proposals(sent)[1]?.key).toBe(proposals(sent)[0]?.key);
  });

  it('says a proposal already made with that key whose answer was lost (409 without Retry-After) as a result, still under review', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      propose: () => ({ ...problem(409, 'Conflict'), applied: true }),
    });
    await openAna(user);

    await user.click(proposeButton());
    await writeReason(user);
    await user.click(confirmButton());

    await waitFor(() => {
      expect(announced()).toHaveTextContent(
        'La propuesta de invalidar el marcaje J-7Q4K1-M9XA1 ya se había enviado, pero su respuesta se perdió. Sigue en revisión y cuenta en su jornada hasta que Ana López acepte.',
      );
    });
    expect(within(panel()).queryByRole('alert')).not.toBeInTheDocument();
    await waitFor(() => {
      expect(detailReads(sent)).toHaveLength(2);
    });
  });

  it.each([
    [
      '403 ConflictOfInterest (RN-170: nobody proposes on their own punch)',
      problem(403, 'ConflictOfInterest'),
      'No puedes proponer la invalidación del marcaje J-7Q4K1-M9XA1: nadie propone correcciones a su propio registro. Pide a otra persona que lo revise.',
    ],
    [
      '409 CorrectionAlreadyOpen (RN-160)',
      problem(409, 'CorrectionAlreadyOpen'),
      'No se propuso la invalidación del marcaje J-7Q4K1-M9XA1: ya tiene una corrección sin resolver que no puedes reemplazar. Solo quien la propuso o RH pueden hacerlo.',
    ],
    [
      '409 PunchBusy',
      problem(409, 'PunchBusy'),
      'No se propuso la invalidación del marcaje J-7Q4K1-M9XA1: se estaba registrando otro cambio de su trabajador. Intenta de nuevo; conservamos tu motivo.',
    ],
    [
      '409 with Retry-After (the same key still running)',
      problem(409, 'Conflict', { 'Retry-After': '1' }),
      'La propuesta de invalidar el marcaje J-7Q4K1-M9XA1 sigue en proceso. Intenta de nuevo en unos segundos.',
    ],
    [
      '404 (gone, or out of the reach of Correction.Propose)',
      problem(404, 'NotFound'),
      'No se propuso la invalidación del marcaje J-7Q4K1-M9XA1: ya no existe o no puedes proponer correcciones a su trabajador. Un jefe las propone solo si la política de su empresa lo permite.',
    ],
    [
      '422 CorrectionInvalidSequence (RN-022)',
      problem(422, 'CorrectionInvalidSequence'),
      'No se propuso la invalidación del marcaje J-7Q4K1-M9XA1: sin él, otro marcaje de la jornada quedaría fuera de orden (por ejemplo, una salida sin su entrada).',
    ],
    [
      '403 without permission',
      problem(403, 'Forbidden'),
      'No tienes permiso para proponer la invalidación del marcaje J-7Q4K1-M9XA1.',
    ],
    [
      'any other answer, with its support code',
      problem(400, 'ValidationFailed'),
      'No pudimos proponer la invalidación del marcaje J-7Q4K1-M9XA1. Intenta de nuevo.Código: 4BF9-2F35',
    ],
  ])('says the answer %s by its code, never by its detail', async (_case, answer, text) => {
    const user = userEvent.setup();
    renderReviews(hr, { propose: () => answer });
    await openAna(user);

    await user.click(proposeButton());
    await writeReason(user);
    await user.click(confirmButton());

    expect(await within(panel()).findByRole('alert')).toHaveTextContent(text);
    expect(within(panel()).getByText('Estado').nextElementSibling).toHaveTextContent('En revisión');
  });
});

describe('who sees "Proponer invalidación", and its shortcut I (announced and that can be turned off, WCAG 2.1.4)', () => {
  it('announces I with the other shortcuts, and turned off, I does nothing while the button still works', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await openAna(user);
    const shortcuts = within(panel()).getByRole('checkbox', { name: 'Usar atajos de teclado' });
    expect(shortcuts).toHaveAccessibleDescription(
      'V valida el marcaje abierto, I propone invalidarlo, J abre el siguiente y K el anterior. No funcionan mientras escribes en un campo.',
    );

    await user.click(shortcuts);
    expect(shortcuts).toHaveAccessibleDescription(
      'Los atajos están desactivados. Usa los botones «Validar», «Proponer invalidación», «Siguiente» y «Anterior».',
    );
    expect(proposeButton()).not.toHaveAttribute('aria-keyshortcuts');
    await user.keyboard('i');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

    await user.click(proposeButton());
    expect(dialog()).toBeInTheDocument();
    expect(proposals(sent)).toEqual([]);
  });

  it('offers no "Proponer invalidación" without Correction.Propose, and I does nothing (who cannot propose does not see it, RF-COR-002)', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(reviewerOnly);
    await openAna(user);

    expect(
      within(panel()).queryByRole('button', { name: /^Proponer invalidación/ }),
    ).not.toBeInTheDocument();
    expect(
      within(panel()).getByRole('checkbox', { name: 'Usar atajos de teclado' }),
    ).toHaveAccessibleDescription(
      'V valida el marcaje abierto, J abre el siguiente y K el anterior. No funcionan mientras escribes en un campo.',
    );
    expect(
      within(panel()).queryByRole('status', { name: 'Resultado de la propuesta de invalidación' }),
    ).not.toBeInTheDocument();
    await user.keyboard('i');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(sent.filter((request) => request.method === 'POST')).toEqual([]);
  });

  it('offers only "Proponer invalidación" to whoever proposes corrections and does not validate', async () => {
    const user = userEvent.setup();
    renderReviews(proposerOnly);
    await openAna(user);

    expect(proposeButton()).toBeEnabled();
    expect(within(panel()).queryByRole('button', { name: /^Validar/ })).not.toBeInTheDocument();
    expect(within(panel()).queryByText(/^Solo lectura/)).not.toBeInTheDocument();
  });

  it('offers nothing to an auditor, who reads the inbox only', async () => {
    const user = userEvent.setup();
    renderReviews(auditor);
    await openAna(user);

    expect(
      within(panel()).queryByRole('button', { name: /^Proponer invalidación/ }),
    ).not.toBeInTheDocument();
    expect(
      within(panel()).getByText('Solo lectura: tu rol no valida marcajes.'),
    ).toBeInTheDocument();
  });
});
