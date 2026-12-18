import type {
  CorrectionDetail,
  CorrectionSummary,
  CorrectionTimelineEntry,
  PunchDetail,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';
import { draftKey, saveDraft } from '../../app/drafts';

const ME = '0190a000-0000-7000-8000-000000000001';
const ANA = '0190b000-0000-7000-8000-0000000000a1';
const BRUNO = '0190b000-0000-7000-8000-0000000000b2';
const PUNCH = '0190a000-0000-7000-8000-00000000d001';
const REJECTED = '0190c000-0000-7000-8000-000000000001';
const COUNTER = '0190c000-0000-7000-8000-000000000002';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const JUSTIFICATION = 'La bitácora de la caseta registra su salida a las 19:00.';
const EVIDENCE = 'Bitácora de la caseta del 10/12/2026';

/** A session of the tenant with the permissions given over others; `reauthValidUntil` in the past when its authentication is old. */
const tenantSession = (permissions: string[], reauthValidUntil = '2999-01-01T00:00:00Z') => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil,
  roles: ['Custom'],
  permissions,
  permissionsOverOthers: permissions,
});
// PermissionMatrix: HR reads, proposes and resolves the corrections in its scope and reads the punches; payroll and the auditor only read; a manager
// reads and proposes over their team, never resolves.
const HR = [
  'Correction.View',
  'Correction.Propose',
  'Correction.Create',
  'Correction.Resolve',
  'Punch.View',
];
const hr = tenantSession(HR);
const hrStale = tenantSession(HR, '2000-01-01T00:00:00Z');
const payroll = tenantSession(['Correction.View', 'Punch.View', 'Report.View']);
const manager = tenantSession([
  'Correction.View',
  'Correction.Propose',
  'Correction.Create',
  'Team.View',
]);
const resolverOnly = tenantSession(['Correction.View', 'Correction.Resolve']);
const reviewer = tenantSession(['PunchReview.View']);
const viewerOnly = tenantSession(['Correction.View']);

const value = (punchType: string, time: string, date = '2026-12-10') => ({
  punchType,
  occurredAt: `${date}T${time}:00.000Z`,
  referenceTime: `${date}T${time}:00.000-06:00`,
});

/** A row of 07 `GET /corrections`: by default a proposal of HR to move Ana's exit of 10/12 from 18:00 to 19:00. */
const row = (overrides: Partial<CorrectionSummary> = {}): CorrectionSummary => ({
  correctionId: REJECTED,
  employee: { employeeId: ANA, displayName: 'Ana López' },
  workdayDate: '2026-12-10',
  kind: 'ChangeTime',
  origin: 'Hr',
  status: 'Rejected',
  targetPunchId: PUNCH,
  original: value('ClockOut', '18:00'),
  proposed: { punchType: null, occurredAt: '2026-12-11T01:00:00.000Z', workdayDate: null },
  proposedLocal: { referenceTime: '2026-12-10T19:00:00.000-06:00' },
  proposedBy: 'Rosa Méndez',
  proposedAt: '2026-12-10T19:30:00.000Z',
  statusChangedAt: '2026-12-11T15:00:00.000Z',
  responseDueAt: '2026-12-12T05:59:59.999Z',
  appliedAt: null,
  ...overrides,
});

const waiting = row({
  correctionId: '0190c000-0000-7000-8000-000000000003',
  status: 'PendingEmployee',
  statusChangedAt: '2026-12-10T19:30:00.000Z',
});
// An exit added past midnight, proposed by a manager and not answered in time.
const unanswered = row({
  correctionId: '0190c000-0000-7000-8000-000000000004',
  employee: { employeeId: BRUNO, displayName: 'Bruno Díaz' },
  kind: 'AddPunch',
  origin: 'Manager',
  status: 'NoResponse',
  targetPunchId: null,
  original: null,
  proposed: { punchType: 'ClockOut', occurredAt: '2026-12-11T12:10:00.000Z', workdayDate: null },
  proposedLocal: { referenceTime: '2026-12-11T06:10:00.000-06:00' },
  proposedBy: 'Luis Pérez',
});

const step = (
  eventType: string,
  status: string,
  who: string,
  recordedAt: string,
  extra: Partial<CorrectionTimelineEntry> = {},
): CorrectionTimelineEntry => ({
  eventId: `${eventType}-${recordedAt}`,
  eventType,
  fromStatus: null,
  status,
  actor: { kind: 'User', role: 'Hr', displayName: who },
  recordedAt,
  contentSha256: 'q'.repeat(43),
  reauthenticatedAt: null,
  note: null,
  evidence: null,
  ledgerSeq: 7,
  ...extra,
});

/** 07 `GET /corrections/{correctionId}` of the rejected proposal: the worker said why. */
const rejectedDetail = (overrides: Partial<CorrectionDetail> = {}): CorrectionDetail => ({
  correctionId: REJECTED,
  employeeId: ANA,
  workdayDate: '2026-12-10',
  kind: 'ChangeTime',
  origin: 'Hr',
  status: 'Rejected',
  contentSha256: 'q'.repeat(43),
  punch: {
    punchId: PUNCH,
    folio: 'J-7Q4K1-M9XA1',
    original: value('ClockOut', '18:00'),
    inForce: value('ClockOut', '18:00'),
    workdayDate: '2026-12-10',
    status: 'Valid',
  },
  proposed: { punchType: null, occurredAt: '2026-12-11T01:00:00.000Z', workdayDate: null },
  proposedLocal: { referenceTime: '2026-12-10T19:00:00.000-06:00' },
  reason: { code: 'ForgotToPunch', text: 'Salió más tarde por el inventario.' },
  proposedBy: { kind: 'User', role: 'Proposer', displayName: 'Rosa Méndez' },
  proposedAt: '2026-12-10T19:30:00.000Z',
  statusChangedAt: '2026-12-11T15:00:00.000Z',
  responseDueAt: '2026-12-12T05:59:59.999Z',
  appliedAt: null,
  createdPunchId: null,
  parentCorrectionId: null,
  isExtemporaneous: false,
  timeline: [
    step('Proposed', 'PendingEmployee', 'Rosa Méndez', '2026-12-10T19:30:00.000Z'),
    step('Rejected', 'Rejected', 'Ana López', '2026-12-11T15:00:00.000Z', {
      note: 'Salí a las 18:10, no a las 19:00.',
    }),
  ],
  ...overrides,
});

/** Her counterproposal: 18:10, waiting for approval, linked to the rejected proposal. */
const counterDetail = rejectedDetail({
  correctionId: COUNTER,
  origin: 'Employee',
  status: 'PendingApproval',
  parentCorrectionId: REJECTED,
  proposedLocal: { referenceTime: '2026-12-10T18:10:00.000-06:00' },
  reason: { code: 'Other', text: 'Salí a las 18:10.' },
});

/** 07 `GET /punches/{punchId}`: Ana's exit, recorded offline (its time is an estimate), held by her counterproposal. */
const punchDetail = {
  punchId: PUNCH,
  folio: 'J-7Q4K1-M9XA1',
  type: 'ClockOut',
  occurredAt: '2026-12-11T00:00:00.000Z',
  timeEvidenceStatus: 'AnchoredEstimate',
  isEstimated: true,
  local: {
    referenceTime: '2026-12-10T18:00:00.000-06:00',
    referenceTimeZone: 'America/Mexico_City',
    captureTime: '2026-12-10T18:00:00.000-06:00',
    captureTimeZone: 'America/Mexico_City',
  },
  openCorrectionId: COUNTER,
} as Partial<PunchDetail>;

interface Sent {
  method: string;
  path: string;
  query: Record<string, string[]>;
  key: string | null;
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

interface Api {
  /** The page of `GET /corrections` for a query; by default the rows of its status. */
  list?: (query: Record<string, string[]>) => Reply | undefined;
  detail?: Reply;
  /** `GET /punches/{punchId}`; `'hang'` never answers, as a read that is still loading or being retried. */
  punch?: Reply | 'hang';
  /** POST resolve and withdraw, by the attempt; by default what the API does. */
  resolve?: (attempt: number) => Reply | undefined;
  withdraw?: (attempt: number) => Reply | undefined;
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

const ROWS: Record<string, CorrectionSummary[]> = {
  PendingEmployee: [waiting],
  Rejected: [row()],
  NoResponse: [unanswered],
};

/** The app at `path` against a fake API of the corrections and the punches. */
function renderCorrections(session: ReturnType<typeof tenantSession>, path: string, api: Api = {}) {
  const sent: Sent[] = [];
  let status = 'Rejected';
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const query: Record<string, string[]> = {};
    parsed.searchParams.forEach((each, name) => {
      query[name] = [...(query[name] ?? []), each];
    });
    sent.push({
      method,
      path: parsed.pathname,
      query,
      key: new Headers(init.headers).get('Idempotency-Key'),
      body: typeof init.body === 'string' ? JSON.parse(init.body) : undefined,
    });
    const attempt = sent.filter((request) => request.path === parsed.pathname).length;
    const reply = ({ status: code, body, headers }: Reply) => {
      if (code === 0) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      const json = body === undefined ? null : JSON.stringify(body);
      const all = new Headers(headers);
      if (json !== null) {
        all.set('content-type', code < 400 ? 'application/json' : 'application/problem+json');
      }

      return Promise.resolve(new Response(json, { status: code, headers: all }));
    };

    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: session });
      case 'GET /api/v1/corrections':
        return reply(
          api.list?.(query) ??
            (query.employeeId === undefined
              ? page(ROWS[query.status?.[0] ?? ''] ?? [])
              : page([row()])),
        );
      case `GET /api/v1/corrections/${REJECTED}`:
        return reply(api.detail ?? { status: 200, body: rejectedDetail({ status }) });
      case `GET /api/v1/corrections/${COUNTER}`:
        return reply({ status: 200, body: counterDetail });
      case `GET /api/v1/punches/${PUNCH}`:
        if (api.punch === 'hang') {
          return new Promise<Response>(() => undefined);
        }

        return reply(api.punch ?? { status: 200, body: punchDetail });
      case `POST /api/v1/corrections/${REJECTED}/resolve`: {
        const answer = api.resolve?.(attempt) ?? {
          status: 200,
          body: {
            correctionId: REJECTED,
            eventId: 'e',
            fromStatus: 'Rejected',
            status: 'EmployerResolved',
            recordedAt: '2026-12-12T16:00:00.000Z',
            appliedAt: '2026-12-12T16:00:00.000Z',
            createdPunchId: null,
          },
        };
        if (answer.status === 200) {
          status = 'EmployerResolved';
        }

        return reply(answer);
      }
      case `POST /api/v1/corrections/${REJECTED}/withdraw`: {
        const answer = api.withdraw?.(attempt) ?? {
          status: 200,
          body: {
            correctionId: REJECTED,
            eventId: 'w',
            fromStatus: 'Rejected',
            status: 'Withdrawn',
            recordedAt: '2026-12-12T16:00:00.000Z',
          },
        };
        if (answer.status === 200) {
          status = 'Withdrawn';
        }

        return reply(answer);
      }
      default:
        return reply(problem(404, 'NotFound'));
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const LIST = '/asistencia/correcciones';
const DETAIL = `${LIST}/${REJECTED}`;
const posts = (sent: Sent[], action: 'resolve' | 'withdraw') =>
  sent.filter((request) => request.method === 'POST' && request.path.endsWith(`/${action}`));
const cells = (element: HTMLElement) =>
  within(element)
    .getAllByRole('cell')
    .map((cell) => cell.textContent);

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-072, the list by tab (09 UX-072)', () => {
  it('is in the menu for whoever reads the corrections of others, and "Sin acceso" without asking the API otherwise', async () => {
    const first = renderCorrections(hr, LIST);
    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).getByRole('link', { name: 'Correcciones y disputas' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Correcciones y disputas' }),
    ).toBeVisible();
    expect(first.sent.some((request) => request.path === '/api/v1/corrections')).toBe(true);
    vi.unstubAllGlobals();
    document.body.innerHTML = '';

    const second = renderCorrections(reviewer, LIST);
    expect(await screen.findByRole('heading', { level: 1, name: 'Sin acceso' })).toBeVisible();
    expect(
      within(screen.getByRole('navigation', { name: 'Menú principal' })).queryByRole('link', {
        name: 'Correcciones y disputas',
      }),
    ).not.toBeInTheDocument();
    expect(second.sent.some((request) => request.path.startsWith('/api/v1/corrections'))).toBe(
      false,
    );
  });

  it('asks each tab by its statuses and origins and counts what it brought, "50+" when there is more', async () => {
    const user = userEvent.setup();
    const many = Array.from({ length: 50 }, (_, n) =>
      row({
        correctionId: `0190c000-0000-7000-8000-0000000001${String(n).padStart(2, '0')}`,
        status: 'EmployerResolved',
      }),
    );
    const { sent, router } = renderCorrections(hr, LIST, {
      list: (query) => (query.status?.[0] === 'EmployerResolved' ? page(many, 'next') : undefined),
    });

    const tabs = await screen.findByRole('navigation', { name: 'Pestañas de correcciones' });
    await waitFor(() => {
      expect(within(tabs).getByRole('link', { name: /^En disputa/ })).toHaveAccessibleName(
        'En disputa 50 o más correcciones',
      );
    });
    expect(within(tabs).getAllByRole('link')).toHaveLength(5);
    for (const name of [
      'Esperando al trabajador 1 corrección',
      'No aceptadas 1 corrección',
      'Sin respuesta 1 corrección',
      'En disputa 50 o más correcciones',
      'Solicitadas por trabajadores 0 correcciones',
    ]) {
      expect(within(tabs).getByRole('link', { name })).toBeVisible();
    }
    expect(within(tabs).getByRole('link', { name: /^Esperando al trabajador/ })).toHaveAttribute(
      'aria-current',
      'page',
    );
    const queries = sent
      .filter((request) => request.path === '/api/v1/corrections')
      .map((request) => request.query);
    expect(queries).toEqual(
      expect.arrayContaining([
        { status: ['PendingEmployee'], limit: ['50'] },
        { status: ['Rejected'], origin: ['Manager', 'Hr', 'Objection'], limit: ['50'] },
        { status: ['NoResponse'], limit: ['50'] },
        { status: ['EmployerResolved'], limit: ['50'] },
        { status: ['PendingApproval'], origin: ['Employee'], limit: ['50'] },
      ]),
    );

    await user.click(within(tabs).getByRole('link', { name: /^No aceptadas/ }));

    expect(router.state.location.search).toBe('?pestana=no-aceptadas');
    expect(screen.getByRole('heading', { level: 2, name: 'No aceptadas' })).toBeVisible();
    expect(within(tabs).getByRole('link', { name: /^No aceptadas/ })).toHaveAttribute(
      'aria-current',
      'page',
    );
  });

  it('shows each row with its worker, workday, recorded → proposed with "(estimada)", author, state and dates, and no box to act in batch', async () => {
    renderCorrections(hr, `${LIST}?pestana=no-aceptadas`);

    const table = await screen.findByRole('table', {
      name: 'Correcciones: No aceptadas, de la propuesta más reciente a la más antigua',
    });
    const ana = within(table).getByRole('row', { name: /Ana López/ });
    expect(
      within(ana).getByRole('link', {
        name: 'Ver la corrección de Ana López de la jornada del 10/12/2026',
      }),
    ).toHaveAttribute('href', DETAIL);
    expect(cells(ana)).toEqual([
      '10/12/2026Cambiar la hora',
      'Registrado: Salida 18:00 → , Propuesto: Salida 19:00 (estimada)',
      'Rosa MéndezPropuesta por RH',
      'No aceptada por el trabajador',
      'Propuesta: 10/12/2026 13:30Último cambio: 11/12/2026 09:00',
    ]);
    expect(screen.getByRole('status', { name: '' })).toHaveTextContent('Se muestra 1 corrección.');
    expect(screen.getByText(/Una hora propuesta siempre dice «\(estimada\)»/)).toBeVisible();
    expect(screen.queryAllByRole('checkbox')).toEqual([]);
    expect(
      screen.queryByRole('button', { name: /seleccionad|todas|lote/i }),
    ).not.toBeInTheDocument();
  });

  it('says an added punch has no recorded value, and a proposed time of another day with its date', async () => {
    renderCorrections(hr, `${LIST}?pestana=sin-respuesta`);

    const bruno = await screen.findByRole('row', { name: /Bruno Díaz/ });
    expect(cells(bruno).slice(0, 3)).toEqual([
      '10/12/2026Agregar un registro',
      'Registrado: Sin registro (se agrega uno) → , Propuesto: Salida 06:10 del 11/12/2026 (estimada)',
      'Luis PérezPropuesta por el jefe',
    ]);
  });

  it('has an empty state of its own in each tab', async () => {
    const user = userEvent.setup();
    renderCorrections(hr, LIST, { list: () => page([]) });
    const tabs = await screen.findByRole('navigation', { name: 'Pestañas de correcciones' });
    const empties = [];
    for (const name of [
      'Esperando al trabajador',
      'No aceptadas',
      'Sin respuesta',
      'En disputa',
      'Solicitadas por trabajadores',
    ]) {
      await user.click(within(tabs).getByRole('link', { name: new RegExp(`^${name}`) }));
      empties.push((await screen.findByRole('heading', { level: 2, name: /^No hay/ })).textContent);
    }

    expect(empties).toEqual([
      'No hay correcciones esperando al trabajador.',
      'No hay correcciones no aceptadas.',
      'No hay correcciones sin respuesta.',
      'No hay disputas.',
      'No hay solicitudes de trabajadores pendientes.',
    ]);
  });
});

describe('a correction (07 GET /corrections/{correctionId})', () => {
  it('shows what was recorded (estimated, from its punch), what is proposed, the counterproposal of the worker and every step', async () => {
    renderCorrections(hr, DETAIL);

    expect(
      await screen.findByRole('heading', {
        level: 1,
        name: 'Corrección de Ana López, jornada del 10/12/2026',
      }),
    ).toBeVisible();
    expect(screen.getByRole('link', { name: 'Ver la jornada del 10/12/2026' })).toHaveAttribute(
      'href',
      `/personas/${ANA}/jornada/2026-12-10`,
    );
    const values = screen.getByRole('region', { name: 'Valores' });
    await waitFor(() => {
      expect(
        within(values).getByText('Salida 18:00 (estimada) · folio J-7Q4K1-M9XA1'),
      ).toBeVisible();
    });
    expect(within(values).getByText('Igual al registrado')).toBeVisible();
    expect(within(values).getByText('Salida 19:00 (estimada)')).toBeVisible();
    expect(
      screen.getByText('Se le olvidó registrar: Salió más tarde por el inventario.'),
    ).toBeVisible();
    const counter = await screen.findByRole('region', { name: 'Contrapropuesta del trabajador' });
    expect(counter).toHaveTextContent('Propone: Salida 18:10 (estimada). En aprobación');
    expect(counter).toHaveTextContent('Su motivo: Salí a las 18:10.');
    const steps = within(screen.getByRole('region', { name: 'Pasos' })).getAllByRole('listitem');
    expect(steps.map((item) => item.textContent)).toEqual([
      'Propuesta al trabajadorRosa Méndez, 10/12/2026 13:30',
      'No aceptadaAna López, 11/12/2026 09:00Comentario: Salí a las 18:10, no a las 19:00.',
    ]);
  });

  it('says it does not know the evidence of the time recorded without Punch.View, and offers no action to whoever only reads', async () => {
    const { sent } = renderCorrections(viewerOnly, DETAIL);
    const values = await screen.findByRole('region', { name: 'Valores' });

    expect(
      within(values).getByText(
        'Salida 18:00 · folio J-7Q4K1-M9XA1 · sin dato de si su hora es estimada',
      ),
    ).toBeVisible();
    expect(screen.queryByRole('region', { name: 'Acciones' })).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: /Retirar|Aplicar sin acuerdo/ }),
    ).not.toBeInTheDocument();
    expect(sent.some((request) => request.path.startsWith('/api/v1/punches'))).toBe(false);
    // The day of UX-055 asks for Punch.View too: no link to it.
    expect(screen.queryByRole('link', { name: /Ver la jornada/ })).not.toBeInTheDocument();
  });

  it('never shows the time recorded as certain while its punch is still read (RN-007, D50)', async () => {
    renderCorrections(hr, DETAIL, { punch: 'hang' });
    const values = await screen.findByRole('region', { name: 'Valores' });

    expect(
      within(values).getByText(
        'Salida 18:00 · folio J-7Q4K1-M9XA1 · verificando si su hora es estimada…',
      ),
    ).toBeVisible();
    expect(within(values).queryByText(/^Salida 18:00 · folio J-7Q4K1-M9XA1$/)).toBeNull();
  });

  it('says it does not know the evidence of the time recorded when its punch could not be read', async () => {
    renderCorrections(hr, DETAIL, { punch: problem(404, 'NotFound') });
    const values = await screen.findByRole('region', { name: 'Valores' });

    expect(
      await within(values).findByText(
        'Salida 18:00 · folio J-7Q4K1-M9XA1 · sin dato de si su hora es estimada',
      ),
    ).toBeVisible();
  });

  it('answers a correction out of scope as not found', async () => {
    renderCorrections(hr, DETAIL, { detail: problem(404, 'NotFound') });

    expect(
      await screen.findByRole('heading', { name: 'No encontrada o fuera de tu alcance' }),
    ).toBeVisible();
  });

  it('offers "Retirar" and "Aplicar sin acuerdo" only to whoever the API lets, and only while the correction waits for HR', async () => {
    const offered = async (
      session: ReturnType<typeof tenantSession>,
      detail?: CorrectionDetail,
    ) => {
      renderCorrections(
        session,
        DETAIL,
        detail === undefined ? {} : { detail: { status: 200, body: detail } },
      );
      await screen.findByRole('region', { name: 'Pasos' });
      const names = screen
        .queryAllByRole('button')
        .map((button) => button.textContent)
        .filter((name) => name === 'Retirar' || name === 'Aplicar sin acuerdo');
      vi.unstubAllGlobals();
      document.body.innerHTML = '';
      return names;
    };

    expect(await offered(hr)).toEqual(['Retirar', 'Aplicar sin acuerdo']);
    expect(await offered(hr, rejectedDetail({ status: 'NoResponse' }))).toEqual([
      'Retirar',
      'Aplicar sin acuerdo',
    ]);
    expect(await offered(resolverOnly)).toEqual(['Aplicar sin acuerdo']);
    expect(await offered(manager)).toEqual([]);
    expect(await offered(payroll)).toEqual([]);
    expect(await offered(hr, rejectedDetail({ status: 'PendingEmployee' }))).toEqual([]);
    expect(await offered(hr, rejectedDetail({ status: 'EmployerResolved' }))).toEqual([]);
    // A request of the worker rejected by whoever approves it is no disagreement of the worker.
    expect(await offered(hr, rejectedDetail({ origin: 'Employee' }))).toEqual([]);
  });

  it('offers "Nueva propuesta" between the other two, as the way to the sheet prefilled with this one, to HR that proposes and reads the day', async () => {
    renderCorrections(hr, DETAIL);
    const again = await screen.findByRole('link', { name: 'Nueva propuesta' });
    expect(again).toHaveAttribute(
      'href',
      `/personas/${ANA}/jornada/2026-12-10/proponer?reemplaza=${REJECTED}`,
    );
    const actions = screen.getByRole('region', { name: 'Acciones' });
    expect([...actions.querySelectorAll('a, button')].map((each) => each.textContent)).toEqual([
      'Retirar',
      'Nueva propuesta',
      'Aplicar sin acuerdo',
    ]);
    vi.unstubAllGlobals();
    document.body.innerHTML = '';

    // Whoever only resolves neither proposes nor reads the day: no link.
    renderCorrections(resolverOnly, DETAIL);
    expect(await screen.findByRole('button', { name: 'Aplicar sin acuerdo' })).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Nueva propuesta' })).toBeNull();
  });
});

describe('"Aplicar sin acuerdo" (RN-162, RN-164; 07 POST /corrections/{correctionId}/resolve)', () => {
  async function openDialog(user: ReturnType<typeof userEvent.setup>) {
    await user.click(await screen.findByRole('button', { name: 'Aplicar sin acuerdo' }));
    return screen.getByRole('dialog', { name: 'Aplicar sin acuerdo' });
  }

  async function fill(user: ReturnType<typeof userEvent.setup>, dialog: HTMLElement) {
    await user.type(within(dialog).getByLabelText(/^Justificación/), JUSTIFICATION);
    await user.type(within(dialog).getByLabelText(/^Evidencia/), EVIDENCE);
    await user.click(within(dialog).getByRole('checkbox', { name: 'Entiendo las consecuencias' }));
  }

  it('warns with the words of 09, asks for 30 characters, the evidence and the box, and sends once with its key', async () => {
    const user = userEvent.setup();
    const { sent } = renderCorrections(hr, DETAIL);
    const dialog = await openDialog(user);
    const button = within(dialog).getByRole('button', { name: 'Aplicar sin acuerdo' });
    expect(dialog).toHaveAccessibleDescription(
      'Corrección de Ana López: Salida 19:00 (estimada). Quedará marcada como en disputa / no aceptada por el trabajador en reportes, exportación a nómina y exportación para la autoridad. El trabajador recibirá tu justificación.',
    );

    await user.type(
      within(dialog).getByLabelText(/^Justificación/),
      'Veintinueve caracteres justos',
    );
    await user.type(within(dialog).getByLabelText(/^Evidencia/), EVIDENCE);
    await user.click(within(dialog).getByRole('checkbox'));
    expect(within(dialog).getByText('29 de al menos 30 caracteres y hasta 1,000')).toBeVisible();
    expect(button).toBeDisabled();
    await user.type(within(dialog).getByLabelText(/^Justificación/), '.');
    expect(button).toBeEnabled();
    await user.click(within(dialog).getByRole('checkbox'));
    expect(button).toBeDisabled();
    await user.click(within(dialog).getByRole('checkbox'));
    await user.clear(within(dialog).getByLabelText(/^Evidencia/));
    expect(button).toBeDisabled();
    await user.type(within(dialog).getByLabelText(/^Evidencia/), EVIDENCE);

    await user.click(button);

    expect(await screen.findByRole('status', { name: 'Resultado de la acción' })).toHaveTextContent(
      'Aplicada sin acuerdo: el registro con folio J-7Q4K1-M9XA1 queda en disputa. El trabajador recibirá tu justificación.',
    );
    expect(posts(sent, 'resolve')).toHaveLength(1);
    expect(posts(sent, 'resolve')[0]?.key).toMatch(UUID);
    expect(posts(sent, 'resolve')[0]?.body).toEqual({
      justification: 'Veintinueve caracteres justos.',
      evidenceText: EVIDENCE,
    });
    expect(await screen.findByText('Aplicada sin acuerdo (en disputa)')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Aplicar sin acuerdo' })).not.toBeInTheDocument();
  });

  it('asks to confirm the identity first when the authentication is not recent, without opening the dialog', async () => {
    const user = userEvent.setup();
    const { sent } = renderCorrections(hrStale, DETAIL);

    await user.click(await screen.findByRole('button', { name: 'Aplicar sin acuerdo' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Confirma tu identidad' })).toBeVisible();
    expect(posts(sent, 'resolve')).toEqual([]);
  });

  it.each([
    [
      problem(409, 'InvalidStateTransition'),
      'No se hizo: la corrección ya no espera una resolución (cambió de estado, o el trabajador contrapropuso y su solicitud espera aprobación). Mostramos la corrección al día.',
    ],
    [problem(409, 'CorrectionNotApplicable'), /no tenía relación laboral con este empleador/],
    [
      problem(403, 'ConflictOfInterest'),
      'No se hizo: nadie resuelve una corrección de su propio registro.',
    ],
    [problem(404, 'NotFound'), 'No se hizo: la corrección ya no existe o ya no está a tu alcance.'],
    [
      problem(422, 'IdempotencyKeyReused'),
      'No pudimos hacerlo. Intenta de nuevo.Código: 4BF9-2F35',
    ],
  ])('says why the API refused it (%#)', async (answer, text) => {
    const user = userEvent.setup();
    renderCorrections(hr, DETAIL, { resolve: () => answer });
    await fill(user, await openDialog(user));

    await user.click(
      within(screen.getByRole('dialog')).getByRole('button', { name: 'Aplicar sin acuerdo' }),
    );

    expect(await screen.findByRole('alert')).toHaveTextContent(text);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('says how to confirm the identity again when it expired on the way', async () => {
    const user = userEvent.setup();
    renderCorrections(hr, DETAIL, { resolve: () => problem(401, 'ReauthenticationRequired') });
    await fill(user, await openDialog(user));

    await user.click(
      within(screen.getByRole('dialog')).getByRole('button', { name: 'Aplicar sin acuerdo' }),
    );

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No se aplicó: tu confirmación de identidad venció. Vuelve a entrar y aplícala de nuevo.',
    );
  });

  /** Where the texts of "Aplicar sin acuerdo" are kept for the way to the sign-in (app/drafts.ts). */
  const DRAFT = draftKey({ tenantId: 't', userId: ME }, `correction.resolve:${REJECTED}`);
  const drafted = () => {
    const text = window.sessionStorage.getItem(DRAFT);
    return text === null ? null : (JSON.parse(text) as { fields: unknown }).fields;
  };

  it('says the session ended on the way, keeps the texts in this tab for the sign-in, and sends them again with the same key, the box unticked', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    const { sent } = renderCorrections(hr, DETAIL, {
      resolve: (attempt) => (attempt === 1 ? problem(401, 'Unauthenticated') : undefined),
    });
    await fill(user, await openDialog(user));
    const read = () =>
      sent.filter((each) => each.path === `/api/v1/corrections/${REJECTED}`).length;
    const readBefore = read();
    await user.click(
      within(screen.getByRole('dialog')).getByRole('button', { name: 'Aplicar sin acuerdo' }),
    );

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    // The correction is not read again: with the session ended it would answer 401 as well, and the page would hide this notice (TST-026, 22e-2).
    expect(read()).toBe(readBefore);
    expect(alert).toHaveTextContent(
      'No se hizo: tu sesión terminó. Vuelve a entrar para continuar.',
    );
    expect(alert).toHaveTextContent(
      'Guardamos la justificación y la evidencia solo en esta pestaña del navegador, por 15 minutos: al volver las verás en «Aplicar sin acuerdo», con la casilla sin marcar.',
    );
    expect(drafted()).toEqual({ justification: JUSTIFICATION, evidence: EVIDENCE });
    expect(window.localStorage.length).toBe(0);
    // "Aplicar sin acuerdo" needs a recent authentication anyway (07 §2.2): the sign-in that confirms it, back here.
    await user.click(within(alert).getByRole('button', { name: 'Volver a entrar' }));
    expect(assign).toHaveBeenCalledWith(
      `/api/v1/bff/login?returnUrl=${encodeURIComponent(DETAIL)}&reauthenticate=true`,
    );

    const again = await openDialog(user);
    expect(within(again).getByLabelText(/^Justificación/)).toHaveValue(JUSTIFICATION);
    expect(within(again).getByLabelText(/^Evidencia/)).toHaveValue(EVIDENCE);
    expect(within(again).getByRole('checkbox')).not.toBeChecked();
    await user.click(within(again).getByRole('checkbox'));
    await user.click(within(again).getByRole('button', { name: 'Aplicar sin acuerdo' }));

    await screen.findByText(/queda en disputa/);
    const [first, second] = posts(sent, 'resolve');
    expect(second?.key).toBe(first?.key);
    expect(drafted()).toBeNull();
  });

  it('brings back the texts kept before signing in again, says so, and keeps them again for a confirmation of the identity still pending', async () => {
    const user = userEvent.setup();
    saveDraft({ tenantId: 't', userId: ME }, `correction.resolve:${REJECTED}`, {
      justification: JUSTIFICATION,
      evidence: EVIDENCE,
    });
    renderCorrections(hr, DETAIL);

    expect(
      await screen.findByText(
        'Recuperamos la justificación y la evidencia que escribiste antes de volver a entrar: las verás al abrir «Aplicar sin acuerdo», con la casilla sin marcar. Todavía no se aplica.',
      ),
    ).toBeVisible();
    await waitFor(() => {
      expect(drafted()).toBeNull();
    });
    const dialog = await openDialog(user);
    expect(within(dialog).getByLabelText(/^Justificación/)).toHaveValue(JUSTIFICATION);
    expect(within(dialog).getByLabelText(/^Evidencia/)).toHaveValue(EVIDENCE);
    expect(within(dialog).getByRole('checkbox')).not.toBeChecked();
    vi.unstubAllGlobals();
    document.body.innerHTML = '';

    // Back with an authentication that is not recent (a sign-in that did not ask for the password): the texts wait again for that confirmation.
    saveDraft({ tenantId: 't', userId: ME }, `correction.resolve:${REJECTED}`, {
      justification: JUSTIFICATION,
      evidence: EVIDENCE,
    });
    renderCorrections(hrStale, DETAIL);
    await user.click(await screen.findByRole('button', { name: 'Aplicar sin acuerdo' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(screen.getByText(/^Guardamos la justificación y la evidencia/)).toBeVisible();
    expect(drafted()).toEqual({ justification: JUSTIFICATION, evidence: EVIDENCE });
  });

  it('keeps the texts and the key of an attempt whose answer was lost, and the box is ticked again', async () => {
    const user = userEvent.setup();
    const { sent } = renderCorrections(hr, DETAIL, {
      resolve: (attempt) => (attempt === 1 ? { status: 0 } : undefined),
    });
    await fill(user, await openDialog(user));
    await user.click(
      within(screen.getByRole('dialog')).getByRole('button', { name: 'Aplicar sin acuerdo' }),
    );
    expect(await screen.findByRole('alert')).toHaveTextContent(
      /No sabemos si se hizo: no hubo conexión/,
    );

    const again = await openDialog(user);
    expect(within(again).getByLabelText(/^Justificación/)).toHaveValue(JUSTIFICATION);
    expect(within(again).getByLabelText(/^Evidencia/)).toHaveValue(EVIDENCE);
    expect(within(again).getByRole('checkbox')).not.toBeChecked();
    await user.click(within(again).getByRole('checkbox'));
    await user.click(within(again).getByRole('button', { name: 'Aplicar sin acuerdo' }));

    await screen.findByText(/queda en disputa/);
    const [first, second] = posts(sent, 'resolve');
    expect(second?.key).toBe(first?.key);
  });
});

describe('"Retirar" (RN-187; 07 POST /corrections/{correctionId}/withdraw)', () => {
  it('confirms that nothing of the record changes and sends once with its key', async () => {
    const user = userEvent.setup();
    const { sent } = renderCorrections(hr, DETAIL);
    await user.click(await screen.findByRole('button', { name: 'Retirar' }));
    const dialog = screen.getByRole('dialog', { name: '¿Retirar la corrección?' });
    expect(dialog).toHaveAccessibleDescription(
      'Corrección de Ana López: Salida 19:00 (estimada). El registro y su valor vigente no cambian, y el registro queda libre para otra corrección.',
    );

    await user.click(within(dialog).getByRole('button', { name: 'Retirar' }));

    expect(await screen.findByRole('status', { name: 'Resultado de la acción' })).toHaveTextContent(
      'Retirada: el registro y su valor vigente no cambiaron.',
    );
    expect(posts(sent, 'withdraw')).toHaveLength(1);
    expect(posts(sent, 'withdraw')[0]?.key).toMatch(UUID);
    expect(await screen.findByText('Retirada')).toBeVisible();
  });

  it('says a refusal of the API in an alert', async () => {
    const user = userEvent.setup();
    renderCorrections(hr, DETAIL, { withdraw: () => problem(409, 'InvalidStateTransition') });
    await user.click(await screen.findByRole('button', { name: 'Retirar' }));

    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Retirar' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(/ya no espera una resolución/);
  });
});
