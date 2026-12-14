import type { PunchReviewItem, PunchSummary } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

const ME = '0190a000-0000-7000-8000-000000000001';
const SITE_NORTE = '0190a000-0000-7000-8000-0000000000b1';
const SITE_CENTRO = '0190a000-0000-7000-8000-0000000000b2';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';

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
// RH reviews the whole tenant and reads its work sites; a manager reviews their team and does not read the catalogue (07 §2.3).
const hr = tenantSession(
  ['HrGeneralist'],
  ['PunchReview.View', 'PunchReview.Resolve', 'Organization.View'],
);
const manager = tenantSession(['Manager'], ['PunchReview.View', 'PunchReview.Resolve']);
const payroll = tenantSession(['Payroll'], ['Report.View']);

/** A punch of the inbox as the API sends it (`PunchSummary`), in Mexico City. */
const punch = (n: number, overrides: Partial<PunchSummary> = {}): PunchSummary => ({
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
  summary: PunchSummary,
  maxSeverity: string | null,
  signals: PunchReviewItem['signals'],
): PunchReviewItem => ({
  punch: summary,
  employee: { employeeId: summary.punchId.replace('0190a000', '0190b000'), displayName: name },
  maxSeverity,
  riskScore: signals.length * 10,
  signals,
  statusSince: summary.occurredAt,
});

/** A simulated location (High): 08:57, three hours ago. */
const mocked = item('Ana López', punch(1), 'High', [
  { code: 'MockLocationDetected', category: 'LocationNotVerified', severity: 'High' },
]);
/** An offline punch without a usable anchor (Medium): its time is an estimate (RN-007), two days and a half ago, with no method. */
const estimated = item(
  'Bruno Díaz',
  punch(2, {
    type: 'ClockOut',
    occurredAt: '2026-12-07T23:30:00Z',
    occurredAtSource: 'Device',
    timeEvidenceStatus: 'UnanchoredEstimate',
    isEstimated: true,
    statusReasonCategory: 'TimeNotVerified',
    verification: { outcome: 'NotRequired', methods: [] },
  }),
  'Medium',
  [
    { code: 'OfflineDelayExceeded', category: 'TimeNotVerified', severity: 'Medium' },
    { code: 'TimeUnverifiable', category: 'TimeNotVerified', severity: 'Medium' },
  ],
);
/** A signal this web does not know yet (Low), a minute and a half ago, with two methods. */
const unknownSignal = item(
  'Carla Méndez',
  punch(3, {
    type: 'BreakStart',
    occurredAt: '2026-12-10T17:58:30Z',
    statusReasonCategory: 'DeviceNotVerified',
    verification: {
      outcome: 'Failed',
      methods: [
        { method: 'Geofence', result: 'Inside' },
        { method: 'SelfieEvidence', result: 'Missing' },
      ],
    },
  }),
  'Low',
  [{ code: 'SignalOfTheFuture', category: 'DeviceNotVerified', severity: 'Low' }],
);
/** A failed method without signals: the reason is the category of its status, and its risk "Sin señales". */
const noSignals = item('Diego Ruiz', punch(4, { occurredAt: '2026-12-10T17:30:00Z' }), null, []);

const ITEMS = [mocked, estimated, unknownSignal, noSignals];

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
}

interface Reply {
  status: number;
  body?: unknown;
}

interface Api {
  /** GET /punch-reviews, by its query; by default every item in one page. */
  reviews?: (search: URLSearchParams) => Reply;
  /** GET /work-sites, by its query; by default `WORK_SITES` in one page. */
  workSites?: (search: URLSearchParams) => Reply;
}

const page = (items: unknown[], nextCursor: string | null = null): Reply => ({
  status: 200,
  body: { items, nextCursor },
});

const problem = (status: number, code: string): Reply => ({
  status,
  body: { status, code, traceId: TRACE },
});

/** The work sites of the tenant (07 GET /work-sites), out of order: the filter sorts them by name. */
const WORK_SITES = [
  { id: SITE_NORTE, name: 'Planta Norte' },
  { id: SITE_CENTRO, name: 'Oficina Centro' },
];

/** The app at `path` against a fake API of the inbox and the work sites. */
function renderReviews(
  session: ReturnType<typeof tenantSession>,
  api: Api = {},
  path = '/asistencia',
) {
  const sent: Sent[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    sent.push({ method, path: parsed.pathname, search: parsed.searchParams });
    const reply = ({ status, body }: Reply) => {
      const json = body === undefined ? null : JSON.stringify(body);
      const headers = new Headers(
        json === null
          ? {}
          : { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' },
      );
      return Promise.resolve(new Response(json, { status, headers }));
    };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/punch-reviews' && method === 'GET') {
      return reply(api.reviews?.(parsed.searchParams) ?? page(ITEMS));
    }

    if (parsed.pathname === '/api/v1/work-sites' && method === 'GET') {
      return reply(api.workSites?.(parsed.searchParams) ?? page(WORK_SITES));
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const reviewRequests = (sent: Sent[]) =>
  sent.filter((request) => request.path === '/api/v1/punch-reviews');

/** The query of a request as a plain object, to compare it whole. */
const query = (request: Sent | undefined) =>
  Object.fromEntries(request === undefined ? [] : request.search.entries());

const reviewsTable = () =>
  screen.findByRole('table', {
    name: 'Marcajes en revisión, del riesgo más alto al más bajo y, en cada nivel, del más antiguo al más reciente',
  });

/** The cells of the row of a worker after its header, as their text (the box of the batch before it is part 26f's, `BatchValidation.test.tsx`). */
const rowOf = (name: string) => {
  const header = screen.getByRole('rowheader', { name: new RegExp(`^${name}`) });
  const row = header.closest('tr');
  if (row === null) {
    throw new Error(`No row for ${name}`);
  }

  return within(row)
    .getAllByRole('cell')
    .filter((cell) => header.compareDocumentPosition(cell) & Node.DOCUMENT_POSITION_FOLLOWING)
    .map((cell) => cell.textContent);
};

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the menu (09 §3.5: "Asistencia — Revisión de marcajes (UX-071)")', () => {
  it('RF_VER_014_opens_the_inbox_on_its_first_page_of_punches_under_review_for_whoever_reviews_them', async () => {
    const { sent } = renderReviews(hr);

    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    const entryOfMenu = within(nav).getByRole('link', { name: 'Asistencia' });
    expect(entryOfMenu).toHaveAttribute('href', '/asistencia');
    expect(entryOfMenu).toHaveAttribute('aria-current', 'page');
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Revisión de marcajes' }),
    ).toBeInTheDocument();

    await reviewsTable();
    expect(reviewRequests(sent)).toHaveLength(1);
    expect(query(reviewRequests(sent)[0])).toEqual({ status: 'UnderReview', limit: '50' });
    expect(screen.getByRole('status', { name: '' })).toHaveTextContent(
      'Se muestran 4 marcajes en revisión.',
    );
  });

  it('never shows it without PunchReview.View, and the address answers "Sin acceso" without asking the API', async () => {
    const { sent } = renderReviews(payroll);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).queryByRole('link', { name: 'Asistencia' })).not.toBeInTheDocument();
    expect(reviewRequests(sent)).toEqual([]);
  });
});

describe('the list (09 UX-071: trabajador, fecha y hora, tipo, método, motivo en lenguaje claro, riesgo con icono y palabra, antigüedad)', () => {
  it('RF_VER_014_shows_each_punch_with_its_reasons_in_plain_words_its_risk_and_its_age_in_the_order_of_the_API', async () => {
    renderReviews(hr);
    const table = await reviewsTable();

    // UX-071: "columnas: casilla, trabajador, …": the box of the batch first, for whoever validates (26f), named for a screen reader and with
    // "Seleccionar todos" in its header.
    const headers = within(table).getAllByRole('columnheader');
    expect(headers.map((header) => header.textContent)).toEqual([
      'Lote',
      'Trabajador',
      'Fecha y hora',
      'Tipo',
      'Método',
      'Motivo',
      'Riesgo',
      'Antigüedad',
    ]);
    expect(
      within(headers[0] ?? table).getByRole('checkbox', {
        name: 'Seleccionar todos menos los de riesgo Alto, hasta 50',
      }),
    ).toBeInTheDocument();
    // The order of the API (highest risk first, then the oldest), never sorted again by the browser.
    expect(
      within(table)
        .getAllByRole('rowheader')
        .map((header) => header.textContent),
    ).toEqual([
      'Ana LópezFolio J-7Q4K1-M9XA1',
      'Bruno DíazFolio J-7Q4K2-M9XA2',
      'Carla MéndezFolio J-7Q4K3-M9XA3',
      'Diego RuizFolio J-7Q4K4-M9XA4',
    ]);
    expect(rowOf('Ana López')).toEqual([
      '10/12/2026, 08:57',
      'Entrada',
      'Ubicación en la zona del centro',
      'Ubicación simulada detectada en el celular',
      'Alto',
      'hace 3 h',
    ]);
  });

  it('RF_VER_014_says_that_an_estimated_time_is_an_estimate_and_lists_every_signal_of_a_punch', async () => {
    renderReviews(hr);
    await reviewsTable();

    // RN-007, "Presentación": a time the server did not observe is never shown as certified.
    expect(rowOf('Bruno Díaz')).toEqual([
      '07/12/2026, 17:30 (estimada)',
      'Salida',
      'Ninguno',
      'Se envió después del tiempo permitido sin conexiónNo se pudo confirmar la hora del dispositivo',
      'Medio',
      'hace 2 días',
    ]);
    expect(
      screen.getByText(/Una hora «\(estimada\)» se registró sin conexión/),
    ).toBeInTheDocument();
  });

  it('RF_VER_014_names_a_signal_it_does_not_know_generically_and_explains_a_punch_without_signals_by_its_category', async () => {
    renderReviews(hr);
    await reviewsTable();

    expect(rowOf('Carla Méndez')).toEqual([
      '10/12/2026, 11:58',
      'Inicio de comida',
      'Ubicación en la zona del centro + Foto de evidencia',
      'Otra señal de riesgo',
      'Bajo',
      'hace 1 min',
    ]);
    expect(rowOf('Diego Ruiz')).toEqual([
      '10/12/2026, 11:30',
      'Entrada',
      'Ubicación en la zona del centro',
      'No se confirmó la ubicación',
      'Sin señales',
      'hace 30 min',
    ]);
    // Nothing of the evidence reaches the list (D31): no coordinates, no photo.
    expect(screen.queryByRole('img')).not.toBeInTheDocument();
  });

  it('says that the inbox is up to date when nothing is under review (09 UX-071, empty state)', async () => {
    renderReviews(hr, { reviews: () => page([]) });

    expect(
      await screen.findByRole('heading', { name: 'No hay marcajes en revisión. ¡Todo al día!' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('reads the next page with "Cargar más" over the cursor of the API, and keeps the rows read', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr, {
      reviews: (search) =>
        search.get('cursor') === 'c2' ? page([noSignals]) : page([mocked, estimated], 'c2'),
    });
    await reviewsTable();

    expect(screen.getByRole('status', { name: '' })).toHaveTextContent(
      'Se muestran 2 marcajes en revisión. Hay más: usa «Cargar más» al final de la lista.',
    );
    await user.click(screen.getByRole('button', { name: 'Cargar más' }));

    expect(await screen.findByRole('rowheader', { name: /^Diego Ruiz/ })).toBeInTheDocument();
    expect(screen.getAllByRole('rowheader')).toHaveLength(3);
    expect(query(reviewRequests(sent).at(-1))).toEqual({
      status: 'UnderReview',
      limit: '50',
      cursor: 'c2',
    });
    expect(screen.queryByRole('button', { name: 'Cargar más' })).not.toBeInTheDocument();
  });
});

describe('the filters (RF-VER-014: "Lista filtrable por centro, motivo, fecha y riesgo")', () => {
  it('RF_VER_014_sends_the_filters_chosen_together_and_clearing_them_reads_the_whole_inbox_again', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await reviewsTable();

    const site = screen.getByRole('combobox', { name: 'Centro' });
    // The work sites by name, after "Todos los centros".
    await waitFor(() => {
      expect(
        within(site)
          .getAllByRole('option')
          .map((option) => option.textContent),
      ).toEqual(['Todos los centros', 'Oficina Centro', 'Planta Norte']);
    });
    expect(
      within(screen.getByRole('combobox', { name: 'Riesgo' }))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Todos los riesgos', 'Alto', 'Medio', 'Bajo']);

    await user.selectOptions(screen.getByRole('combobox', { name: 'Riesgo' }), 'Alto');
    await user.selectOptions(
      screen.getByRole('combobox', { name: 'Motivo' }),
      'Ubicación simulada detectada en el celular',
    );
    await user.selectOptions(site, 'Planta Norte');
    await user.type(screen.getByLabelText('Desde'), '2026-12-01');
    await user.type(screen.getByLabelText('Hasta'), '2026-12-10');
    // Nothing is asked while the filters are being chosen.
    expect(reviewRequests(sent)).toHaveLength(1);
    await user.click(screen.getByRole('button', { name: 'Aplicar filtros' }));

    await waitFor(() => {
      expect(reviewRequests(sent)).toHaveLength(2);
    });
    expect(query(reviewRequests(sent)[1])).toEqual({
      status: 'UnderReview',
      severity: 'High',
      signal: 'MockLocationDetected',
      workSiteId: SITE_NORTE,
      from: '2026-12-01',
      to: '2026-12-10',
      limit: '50',
    });

    await user.click(screen.getByRole('button', { name: 'Limpiar filtros' }));
    await waitFor(() => {
      expect(reviewRequests(sent)).toHaveLength(3);
    });
    expect(query(reviewRequests(sent)[2])).toEqual({ status: 'UnderReview', limit: '50' });
    expect(screen.getByRole('combobox', { name: 'Riesgo' })).toHaveValue('');
    expect(screen.getByLabelText('Desde')).toHaveValue('');
  });

  it('says under "Hasta" that it cannot be before "Desde", moves the focus there and asks nothing', async () => {
    const user = userEvent.setup();
    const { sent } = renderReviews(hr);
    await reviewsTable();

    await user.type(screen.getByLabelText('Desde'), '2026-12-10');
    await user.type(screen.getByLabelText('Hasta'), '2026-12-01');
    await user.click(screen.getByRole('button', { name: 'Aplicar filtros' }));

    const to = screen.getByLabelText('Hasta');
    expect(to).toHaveAccessibleDescription('«Hasta» no puede ser antes de «Desde».');
    expect(to).toHaveFocus();
    expect(reviewRequests(sent)).toHaveLength(1);
  });

  it('tells a filtered empty inbox apart from an empty one', async () => {
    const user = userEvent.setup();
    renderReviews(hr, {
      reviews: (search) => (search.has('severity') ? page([]) : page(ITEMS)),
    });
    await reviewsTable();

    await user.selectOptions(screen.getByRole('combobox', { name: 'Riesgo' }), 'Bajo');
    await user.click(screen.getByRole('button', { name: 'Aplicar filtros' }));

    expect(
      await screen.findByRole('heading', { name: 'Ningún marcaje en revisión con estos filtros' }),
    ).toBeInTheDocument();
  });

  it('offers no work site to a manager, who does not read the catalogue, and never asks for it; the API keeps the inbox in their team', async () => {
    const { sent } = renderReviews(manager);
    await reviewsTable();

    expect(screen.queryByRole('combobox', { name: 'Centro' })).not.toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Riesgo' })).toBeInTheDocument();
    expect(sent.filter((request) => request.path === '/api/v1/work-sites')).toEqual([]);
  });

  it('stops waiting for the work sites when a page after the first fails, says so, and keeps the ones read', async () => {
    // The second page of GET /work-sites fails (here, a cursor no longer valid: 07 §1.5, a 400 that is not asked for again).
    const { sent } = renderReviews(hr, {
      workSites: (search) =>
        search.get('cursor') === 'w2'
          ? problem(400, 'ValidationFailed')
          : page([WORK_SITES[0]], 'w2'),
    });
    await reviewsTable();

    const site = screen.getByRole('combobox', { name: 'Centro' });
    await waitFor(() => {
      expect(site).toHaveAccessibleDescription(
        'No pudimos cargar los centros. Puedes filtrar por lo demás.',
      );
    });
    expect(site).toHaveAttribute('aria-busy', 'false');
    expect(
      within(site)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Todos los centros', 'Planta Norte']);
    expect(screen.queryByText('Cargando los centros…')).not.toBeInTheDocument();
    expect(
      sent
        .filter((request) => request.path === '/api/v1/work-sites')
        .map((request) => request.search.get('cursor')),
    ).toEqual([null, 'w2']);
    expect(screen.getByRole('button', { name: 'Aplicar filtros' })).toBeEnabled();
  });
});

describe('what the API answers instead of a page', () => {
  it('says that the work site of the filters no longer exists (404)', async () => {
    const user = userEvent.setup();
    renderReviews(hr, {
      reviews: (search) => (search.has('workSiteId') ? problem(404, 'NotFound') : page(ITEMS)),
    });
    await reviewsTable();
    const site = screen.getByRole('combobox', { name: 'Centro' });
    await waitFor(() => {
      expect(within(site).getAllByRole('option')).toHaveLength(3);
    });

    await user.selectOptions(site, 'Oficina Centro');
    await user.click(screen.getByRole('button', { name: 'Aplicar filtros' }));

    expect(
      await screen.findByRole('heading', { name: 'El centro elegido ya no existe' }),
    ).toBeInTheDocument();
  });

  it('answers "Sin acceso" when the API refuses (403), whatever the menu showed', async () => {
    renderReviews(hr, { reviews: () => problem(403, 'Forbidden') });

    expect(
      await screen.findByRole('heading', {
        name: 'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
      }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('shows the support code of any other failure, with a retry', async () => {
    renderReviews(hr, { reviews: () => problem(429, 'TooManyRequests') });

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Código: 4BF9-2F35');
    expect(within(alert).getByRole('button', { name: 'Reintentar' })).toBeInTheDocument();
  });
});
