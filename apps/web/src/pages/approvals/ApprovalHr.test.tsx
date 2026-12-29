import {
  getBffGetSessionQueryKey,
  type ApprovalStepDetail,
  type CorrectionDetail,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

/**
 * BLK-F2-004 part 4f-3b-2: the filter of scope of HR in the inbox, "Reasignar" (A-4; 07 `POST /approvals/{stepId}/reassign`), and the panel of context
 * by type and the whole timeline of the page of a step (UX-052), against a fake API.
 */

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
const hr = tenantSession(
  ['Hr'],
  [
    'Approval.Decide',
    'Approval.Reassign',
    'Correction.View',
    'Punch.View',
    'Organization.View',
    'Organization.Manage',
  ],
);
const manager = tenantSession(['Manager'], ['Team.View', 'Approval.Decide']);

const correctionCard = {
  correctionId: 'c-s1',
  workdayDate: '2027-01-14',
  kind: 'ChangeTime',
  punchId: 'p1',
  inForce: {
    punchType: 'ClockOut',
    occurredAt: '2027-01-15T00:05:00Z',
    referenceTime: '2027-01-14T18:05:00.000-06:00',
  },
  proposed: { punchType: null, occurredAt: '2027-01-15T00:00:00Z', workdayDate: null },
  proposedLocal: { referenceTime: '2027-01-14T18:00:00.000-06:00' },
  reasonCode: 'ForgotToPunch',
  isExtemporaneous: false,
};

const stepOf = (
  id: string,
  displayName: string,
  overrides: Partial<ApprovalStepDetail> = {},
): ApprovalStepDetail => ({
  stepId: id,
  subjectType: 'PunchCorrection',
  subjectId: `c-${id}`,
  level: 1,
  status: 'Pending',
  employee: { id: `emp-${id}`, displayName, initials: 'XX' },
  summary: { ...correctionCard, correctionId: `c-${id}` },
  context: [],
  // 2027-01-15T00:30Z is 14/01/2027 18:30 in Mexico City.
  openedAt: '2027-01-15T00:30:00.000Z',
  dueAt: '2099-03-04T18:00:00.000Z',
  escalated: true,
  delegatedFrom: null,
  allowedActions: ['Approve', 'ApproveWithChanges', 'Reject'],
  batchApprovable: false,
  resolution: null,
  etag: `"${id}-1"`,
  ...overrides,
});

const lupita = stepOf('s1', 'Lupita García');
const beto = stepOf('s2', 'Beto Ruiz');
const carla = stepOf('s3', 'Carla Soto');

/** 07 `GET /corrections/{correctionId}` of Lupita's request: her exit of 14/01, from 18:05 to 18:00, requested by her. */
const correction: CorrectionDetail = {
  correctionId: 'c-s1',
  employeeId: 'emp-s1',
  workdayDate: '2027-01-14',
  kind: 'ChangeTime',
  origin: 'Employee',
  status: 'PendingApproval',
  contentSha256: 'q'.repeat(43),
  punch: {
    punchId: 'p1',
    folio: 'J-1',
    original: {
      punchType: 'ClockOut',
      occurredAt: '2027-01-15T00:05:00.000Z',
      referenceTime: '2027-01-14T18:05:00.000-06:00',
    },
    inForce: {
      punchType: 'ClockOut',
      occurredAt: '2027-01-15T00:05:00.000Z',
      referenceTime: '2027-01-14T18:05:00.000-06:00',
    },
    workdayDate: '2027-01-14',
    status: 'Valid',
  },
  proposed: { punchType: null, occurredAt: '2027-01-15T00:00:00.000Z', workdayDate: null },
  proposedLocal: { referenceTime: '2027-01-14T18:00:00.000-06:00' },
  reason: { code: 'ForgotToPunch', text: 'Salí a las 18:00 y el lector falló.' },
  proposedBy: { kind: 'User', role: 'Employee', displayName: 'Lupita García' },
  proposedAt: '2027-01-15T00:20:00.000Z',
  statusChangedAt: '2027-01-15T00:20:00.000Z',
  responseDueAt: null,
  appliedAt: null,
  createdPunchId: null,
  parentCorrectionId: null,
  isExtemporaneous: false,
  timeline: [
    {
      eventId: 'e1',
      eventType: 'Requested',
      fromStatus: null,
      status: 'PendingApproval',
      actor: { kind: 'User', role: 'Employee', displayName: 'Lupita García' },
      // 14/01/2027 18:20 in Mexico City: before the step began to wait.
      recordedAt: '2027-01-15T00:20:00.000Z',
      contentSha256: 'q'.repeat(43),
      reauthenticatedAt: null,
      note: null,
      evidence: 'Foto del lector',
      ledgerSeq: 3,
    },
  ],
};

/** 07 `GET /punches/{punchId}`: the exit, observed by the server. */
const punch = {
  punchId: 'p1',
  folio: 'J-1',
  type: 'ClockOut',
  occurredAt: '2027-01-15T00:05:00.000Z',
  timeEvidenceStatus: 'ServerObserved',
  isEstimated: false,
  local: {
    referenceTime: '2027-01-14T18:05:00.000-06:00',
    referenceTimeZone: 'America/Mexico_City',
    captureTime: '2027-01-14T18:05:00.000-06:00',
    captureTimeZone: 'America/Mexico_City',
  },
  openCorrectionId: 'c-s1',
};

interface Sent {
  method: string;
  path: string;
  query: URLSearchParams;
  headers: Headers;
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

const LOST = 'lost';

const problem = (status: number, code: string): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000' },
});

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const REASSIGN = '/api/v1/approvals/s1/reassign';
const CORRECTION = '/api/v1/corrections/c-s1';

/**
 * The app at a path against a fake API: the inbox lists the pending steps of the store; the detail answers each step of the store; the correction and
 * its punch, by `correction`; the work sites and the people of each (Lupita and Beto at the Norte site, Carla at the Sur site), by `people`; a
 * reassignment answers what `reassign` says for its attempt or does what the API does: with the etag of the step, the old one is `Superseded` by the
 * person who reads and a new one waits for HR of the scope; 412 if not.
 */
function renderHr(
  session: ReturnType<typeof tenantSession>,
  path: string,
  api: {
    steps?: ApprovalStepDetail[];
    correction?: (attempt: number) => Reply | undefined;
    people?: (attempt: number, site: string | null) => Reply | Promise<Reply> | undefined;
    reassign?: (attempt: number) => Reply | typeof LOST | undefined;
    /** The size of a page of the inbox and of the people of a site (all in one page by default). */
    pageSize?: number;
    /** Holds every page of the inbox after the first until it settles. */
    laterPages?: Promise<void>;
  } = {},
) {
  const sent: Sent[] = [];
  let current = session;
  // One page of a list from its cursor (the index of its first item).
  const pageOf = <T,>(all: readonly T[], cursor: string | null) => {
    const size = api.pageSize ?? Math.max(all.length, 1);
    const from = cursor === null ? 0 : Number(cursor);
    const next = from + size;
    return { items: all.slice(from, next), nextCursor: next < all.length ? String(next) : null };
  };
  const store = new Map((api.steps ?? [lupita]).map((step) => [step.stepId, step]));
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const headers = new Headers(init.headers);
    const body: unknown = typeof init.body === 'string' ? JSON.parse(init.body) : null;
    sent.push({ method, path: parsed.pathname, query: parsed.searchParams, headers, body });
    const count = (path: string) => sent.filter((each) => each.path === path).length;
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

    const route = `${method} ${parsed.pathname}`;
    if (route === 'GET /api/v1/bff/session') {
      return reply({ status: 200, body: current });
    }

    if (route === 'GET /api/v1/approvals/inbox') {
      const items = [...store.values()]
        .filter((step) => step.status === 'Pending')
        .map(({ status: _status, openedAt: _openedAt, resolution: _resolution, ...item }) => item);
      const cursor = parsed.searchParams.get('cursor');
      const page = reply({ status: 200, body: pageOf(items, cursor) });
      return cursor === null || api.laterPages === undefined
        ? page
        : api.laterPages.then(() => page);
    }

    if (route === `GET ${CORRECTION}`) {
      return reply(api.correction?.(count(CORRECTION)) ?? { status: 200, body: correction });
    }

    if (route === 'GET /api/v1/punches/p1') {
      return reply({ status: 200, body: punch });
    }

    if (route === 'GET /api/v1/work-sites') {
      return reply({
        status: 200,
        body: {
          items: [
            { id: 'ws-sur', name: 'Sur' },
            { id: 'ws-norte', name: 'Norte' },
          ],
          nextCursor: null,
        },
      });
    }

    if (route === 'GET /api/v1/employees') {
      const site = parsed.searchParams.get('workSiteId');
      const answer = api.people?.(count('/api/v1/employees'), site);
      if (answer instanceof Promise) {
        return answer.then(reply);
      }

      if (answer !== undefined) {
        return reply(answer);
      }

      const ids = site === 'ws-norte' ? ['emp-s1', 'emp-s2'] : site === 'ws-sur' ? ['emp-s3'] : [];
      return reply({
        status: 200,
        body: pageOf(
          ids.map((id) => ({ id, displayName: id })),
          parsed.searchParams.get('cursor'),
        ),
      });
    }

    if (route === `POST ${REASSIGN}`) {
      const answer = api.reassign?.(count(REASSIGN));
      if (answer === LOST) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer !== undefined) {
        return reply(answer);
      }

      const found = store.get('s1');
      if (found?.status !== 'Pending') {
        return reply(problem(409, 'InvalidStateTransition'));
      }

      if (headers.get('If-Match') !== found.etag) {
        return reply(problem(412, 'PreconditionFailed'));
      }

      store.set('s1', {
        ...found,
        status: 'Superseded',
        allowedActions: [],
        etag: '"s1-2"',
        resolution: {
          at: '2027-01-16T03:30:00.000Z',
          by: 'Ana Torres',
          byYou: true,
          withChanges: false,
        },
      });
      store.set('s9', { ...found, stepId: 's9', etag: '"s9-1"' });
      return reply({
        status: 200,
        body: {
          stepId: 's9',
          supersededStepId: 's1',
          subjectType: found.subjectType,
          subjectId: found.subjectId,
          level: 1,
          assignee: 'HrOfScope',
          userId: null,
          status: 'Pending',
          dueAt: found.dueAt,
          reassignedAt: '2027-01-16T03:30:00.000Z',
          etag: '"s9-1"',
        },
      });
    }

    const read = /^\/api\/v1\/approvals\/([^/]+)$/.exec(parsed.pathname);
    if (read?.[1] !== undefined && method === 'GET') {
      const found = store.get(read[1]);
      return reply(
        found === undefined
          ? problem(404, 'NotFound')
          : { status: 200, body: found, headers: { ETag: found.etag } },
      );
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  /** Another session from now on (permissions taken away, another person or tenant), read again as the shell would. */
  const changeSession = async (next: ReturnType<typeof tenantSession>) => {
    current = next;
    await queryClient.invalidateQueries({ queryKey: getBffGetSessionQueryKey() });
  };
  return { sent, store, router, changeSession };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const LUPITA = 'Lupita García · Corrección de registro';
const REASSIGN_LUPITA = 'Reasignar la solicitud de Lupita García';
const reassignResult = () => screen.getByRole('status', { name: 'Resultado de la reasignación' });
const region = (name: string) => screen.getByRole('region', { name });

/** Opens "Reasignar", chooses the reason given and sends it. */
async function reassignLupita(user: ReturnType<typeof userEvent.setup>, reason: string) {
  await user.click(await screen.findByRole('button', { name: REASSIGN_LUPITA }));
  await user.click(screen.getByRole('radio', { name: reason }));
  await user.click(screen.getByRole('button', { name: 'Pasar a RH' }));
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-052, the panel of context by type and the whole timeline', () => {
  it('shows what was recorded against what the correction proposes, its reason with its text and the way to it, and the whole timeline in order', async () => {
    renderHr(hr, '/aprobaciones/s1');
    await screen.findByRole('heading', { level: 1, name: LUPITA });
    const context = region('Contexto');
    expect(await within(context).findByText(/Salida 18:05/)).toBeInTheDocument();
    expect(within(context).getByText('Registrado:').nextElementSibling).toHaveTextContent(
      'Salida 18:05',
    );
    expect(within(context).getByText('Propuesto:').nextElementSibling).toHaveTextContent(
      'Salida 18:00 (estimada)',
    );
    expect(
      within(context).getByText(
        'Motivo: Se le olvidó registrar. Salí a las 18:00 y el lector falló.',
      ),
    ).toBeInTheDocument();
    expect(
      within(context).getByRole('link', { name: 'Ver la corrección completa' }),
    ).toHaveAttribute('href', '/asistencia/correcciones/c-s1');

    const timeline = within(region('Línea de tiempo')).getByRole('list');
    const lines = within(timeline)
      .getAllByRole('listitem')
      .map((line) => line.textContent);
    expect(lines).toEqual([
      'Solicitada por el trabajadorLupita García, 14/01/2027 18:20Evidencia: Foto del lector',
      'Empezó a esperar una decisión (nivel 1)14/01/2027 18:30',
      'Se escalóLa hora del escalamiento todavía no se muestra.',
    ]);
  });

  it('ends the timeline with how the step was resolved, by whom and when, after the steps of its subject', async () => {
    renderHr(hr, '/aprobaciones/s1', {
      steps: [
        stepOf('s1', 'Lupita García', {
          status: 'Approved',
          escalated: false,
          allowedActions: [],
          resolution: {
            at: '2027-01-16T03:30:00.000Z',
            by: 'Roberto Ruiz',
            byYou: false,
            withChanges: false,
          },
        }),
      ],
    });
    await screen.findByRole('heading', { level: 1, name: LUPITA });
    const timeline = region('Línea de tiempo');
    await within(timeline).findByText('Solicitada por el trabajador');
    const lines = within(timeline)
      .getAllByRole('listitem')
      .map((line) => line.textContent);
    expect(lines).toEqual([
      'Solicitada por el trabajadorLupita García, 14/01/2027 18:20Evidencia: Foto del lector',
      'Empezó a esperar una decisión (nivel 1)14/01/2027 18:30',
      'Se aprobóRoberto Ruiz, 15/01/2027 21:30',
    ]);
    // Nothing is offered on a step that no longer waits: not even "Reasignar".
    expect(screen.queryByRole('button', { name: REASSIGN_LUPITA })).not.toBeInTheDocument();
  });

  it('reads no correction without Correction.View, nor for another type, and makes no context up', async () => {
    const { sent } = renderHr(manager, '/aprobaciones/s1');
    await screen.findByRole('heading', { level: 1, name: LUPITA });
    expect(
      within(region('Contexto')).getByText(
        'No tienes acceso a las correcciones de otras personas, así que aquí solo ves los datos de la solicitud.',
      ),
    ).toBeInTheDocument();
    expect(
      within(region('Línea de tiempo'))
        .getAllByRole('listitem')
        .map((line) => line.textContent),
    ).toEqual([
      'Empezó a esperar una decisión (nivel 1)14/01/2027 18:30',
      'Se escalóLa hora del escalamiento todavía no se muestra.',
    ]);
    expect(requests(sent, 'GET', CORRECTION)).toHaveLength(0);
    // A manager does not reassign (07: HR, ADM).
    expect(screen.queryByRole('button', { name: REASSIGN_LUPITA })).not.toBeInTheDocument();
    vi.unstubAllGlobals();
  });

  it('says another type has no context yet, without reading anything for it', async () => {
    const vacation = stepOf('s1', 'Diego Mora', { subjectType: 'Vacation', summary: { days: 3 } });
    const { sent } = renderHr(hr, '/aprobaciones/s1', { steps: [vacation] });
    await screen.findByRole('heading', { level: 1, name: 'Diego Mora · Otra solicitud' });
    expect(
      within(region('Contexto')).getByText(
        'Esta web aún no muestra el contexto de este tipo de solicitud.',
      ),
    ).toBeInTheDocument();
    expect(requests(sent, 'GET', CORRECTION)).toHaveLength(0);
    // "Reasignar" needs no card this web reads.
    expect(
      screen.getByRole('button', { name: 'Reasignar la solicitud de Diego Mora' }),
    ).toBeInTheDocument();
  });

  it('says a correction out of reach is not, and reads one that failed again', async () => {
    const user = userEvent.setup();
    renderHr(hr, '/aprobaciones/s1', {
      correction: (attempt) => (attempt === 1 ? problem(403, 'Forbidden') : undefined),
    });
    const context = await screen.findByRole('region', { name: 'Contexto' });
    expect(
      await within(context).findByText('No pudimos leer la corrección de esta solicitud.'),
    ).toBeInTheDocument();
    await user.click(within(context).getByRole('button', { name: 'Leer otra vez' }));
    expect(await within(context).findByText(/Salí a las 18:00/)).toBeInTheDocument();
  });

  it('says a correction the API does not give is out of reach, with no retry', async () => {
    renderHr(hr, '/aprobaciones/s1', { correction: () => problem(404, 'NotFound') });
    const context = await screen.findByRole('region', { name: 'Contexto' });
    expect(
      await within(context).findByText('La corrección de esta solicitud no está a tu alcance.'),
    ).toBeInTheDocument();
    expect(within(context).queryByRole('button')).not.toBeInTheDocument();
  });
});

describe('A-4, "Reasignar" from the page of a step', () => {
  it('passes a step to HR of the scope with its reason, If-Match and its key, says so with the focus on its result and leads to the new step', async () => {
    const user = userEvent.setup();
    const { sent } = renderHr(hr, '/aprobaciones/s1');
    await user.click(await screen.findByRole('button', { name: REASSIGN_LUPITA }));
    expect(screen.getByRole('button', { name: REASSIGN_LUPITA })).toHaveAttribute(
      'aria-expanded',
      'true',
    );
    expect(screen.getByRole('heading', { level: 2, name: 'Reasignar' })).toHaveFocus();
    expect(
      screen.getByText('La solicitud de Lupita García pasará a RH del alcance de la persona.'),
    ).toBeInTheDocument();

    // A reason is required: nothing goes without one, and the error takes the focus.
    await user.click(screen.getByRole('button', { name: 'Pasar a RH' }));
    expect(screen.getByText('Elige un motivo.')).toBeInTheDocument();
    expect(screen.getByRole('group', { name: /Motivo/ })).toHaveFocus();
    expect(requests(sent, 'POST', REASSIGN)).toHaveLength(0);

    await user.click(screen.getByRole('radio', { name: 'No le corresponde decidirla' }));
    await user.click(screen.getByRole('button', { name: 'Pasar a RH' }));
    await waitFor(() => {
      expect(reassignResult()).toHaveTextContent(
        'Reasignada: la solicitud de Lupita García ahora espera a RH del alcance de la persona.',
      );
    });
    await waitFor(() => {
      expect(reassignResult()).toHaveFocus();
    });
    const [sentReassign] = requests(sent, 'POST', REASSIGN);
    expect(sentReassign?.body).toEqual({
      assignee: 'HrOfScope',
      reasonCode: 'WrongApprover',
      userId: null,
    });
    expect(sentReassign?.headers.get('If-Match')).toBe('"s1-1"');
    expect(sentReassign?.headers.get('Idempotency-Key')).toMatch(UUID);

    // The step is read again: it was passed to another person, and nothing is offered on it.
    expect(
      await screen.findByText(
        'Pasaste tú esta solicitud a otra persona el 15/01/2027 a las 21:30. Solo puedes consultarla.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: REASSIGN_LUPITA })).not.toBeInTheDocument();
    expect(screen.queryByRole('heading', { level: 2, name: 'Reasignar' })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Ver la solicitud reasignada' })).toHaveAttribute(
      'href',
      '/aprobaciones/s9',
    );

    // Following it shows the new step on its own: no outcome, kept check or open form of s1, and its title takes focus.
    await user.click(screen.getByRole('link', { name: 'Ver la solicitud reasignada' }));
    expect(await screen.findByRole('button', { name: REASSIGN_LUPITA })).toBeInTheDocument();
    expect(
      screen.queryByRole('status', { name: 'Resultado de la reasignación' }),
    ).toHaveTextContent('');
    expect(screen.queryByText(/^Reasignada: /)).not.toBeInTheDocument();
    expect(
      screen.queryByRole('link', { name: 'Ver la solicitud reasignada' }),
    ).not.toBeInTheDocument();
    expect(screen.queryByText(/Pasaste tú esta solicitud a otra persona/)).not.toBeInTheDocument();
    await waitFor(() => {
      expect(screen.getByRole('heading', { level: 1 })).toHaveFocus();
    });
  });

  it('sends it again with the same key after an answer that was lost, and with a new key after a final answer', async () => {
    const user = userEvent.setup();
    const { sent } = renderHr(hr, '/aprobaciones/s1', {
      reassign: (attempt) =>
        attempt === 1 ? LOST : attempt === 2 ? problem(403, 'ConflictOfInterest') : undefined,
    });
    await reassignLupita(user, 'Quien la decide no está disponible');
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(
      'No sabemos si se registró la reasignación porque se perdió la respuesta.',
    );
    await user.click(within(alert).getByRole('button', { name: 'Intentar de nuevo' }));
    expect(
      await screen.findByText(
        'No se reasignó: no puedes reasignar una solicitud tuya ni pasarla a la persona de la que trata.',
      ),
    ).toBeInTheDocument();
    // A refusal keeps the form open, with no retry.
    expect(screen.getByRole('heading', { level: 2, name: 'Reasignar' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Pasar a RH' }));
    await waitFor(() => {
      expect(reassignResult()).toHaveTextContent('Reasignada');
    });
    const keys = requests(sent, 'POST', REASSIGN).map((each) =>
      each.headers.get('Idempotency-Key'),
    );
    expect(keys).toHaveLength(3);
    expect(keys[1]).toBe(keys[0]);
    expect(keys[2]).not.toBe(keys[1]);
  });

  it('says why a 409 InvalidStateTransition passed nothing, closes the form and reads the step again', async () => {
    const user = userEvent.setup();
    const { sent } = renderHr(hr, '/aprobaciones/s1', {
      reassign: () => problem(409, 'InvalidStateTransition'),
    });
    await reassignLupita(user, 'Otro motivo');
    expect(
      await screen.findByText(
        'No se reasignó: la solicitud ya no espera una decisión o ya espera a RH del alcance. Ya está actualizada.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('heading', { level: 2, name: 'Reasignar' })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/approvals/s1')).toHaveLength(2);
    });
    await waitFor(() => {
      expect(reassignResult()).toHaveFocus();
    });
  });

  it('says a step that changed meanwhile changed, and reads it again', async () => {
    const user = userEvent.setup();
    const { sent } = renderHr(hr, '/aprobaciones/s1', {
      reassign: () => problem(412, 'PreconditionFailed'),
    });
    await reassignLupita(user, 'Quien la decide tiene un conflicto');
    expect(
      await screen.findByText(
        'La solicitud cambió mientras la veías. Ya está actualizada: revísala y vuelve a reasignarla.',
      ),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/approvals/s1')).toHaveLength(2);
    });
  });

  it('closes without sending and gives the focus back to its button', async () => {
    const user = userEvent.setup();
    const { sent } = renderHr(hr, '/aprobaciones/s1');
    await user.click(await screen.findByRole('button', { name: REASSIGN_LUPITA }));
    await user.click(screen.getByRole('button', { name: 'Cancelar' }));
    expect(screen.queryByRole('heading', { level: 2, name: 'Reasignar' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: REASSIGN_LUPITA })).toHaveFocus();
    expect(requests(sent, 'POST', REASSIGN)).toHaveLength(0);
  });

  it('opens from "Reasignar" on a card of the inbox with its form open', async () => {
    const user = userEvent.setup();
    renderHr(hr, '/aprobaciones');
    await user.click(await screen.findByRole('link', { name: REASSIGN_LUPITA }));
    await screen.findByRole('heading', { level: 1, name: LUPITA });
    await waitFor(() => {
      expect(screen.getByRole('heading', { level: 2, name: 'Reasignar' })).toHaveFocus();
    });
  });

  it('is not on the cards of a person without Approval.Reassign', async () => {
    renderHr(manager, '/aprobaciones');
    await screen.findByRole('heading', { level: 3, name: LUPITA });
    expect(screen.queryByRole('link', { name: REASSIGN_LUPITA })).not.toBeInTheDocument();
  });
});

describe('UX-051, the filter of scope of HR', () => {
  const cardNames = () =>
    screen.queryAllByRole('heading', { level: 3 }).map((heading) => heading.textContent);

  it('shows only the steps of the people assigned today to the work site chosen, with its counters, and all the scope again', async () => {
    const user = userEvent.setup();
    const { sent } = renderHr(hr, '/aprobaciones', { steps: [lupita, beto, carla] });
    await screen.findByRole('heading', { level: 3, name: LUPITA });
    const select = screen.getByRole('combobox', { name: 'Centro actual del trabajador' });
    await waitFor(() => {
      expect(
        within(select)
          .getAllByRole('option')
          .map((option) => option.textContent),
      ).toEqual(['Todo mi alcance', 'Norte', 'Sur']);
    });
    expect(screen.getByRole('button', { name: 'Todas 3' })).toBeInTheDocument();

    await user.selectOptions(select, 'Sur');
    await waitFor(() => {
      expect(cardNames()).toEqual(['Carla Soto · Corrección de registro']);
    });
    expect(screen.getByRole('button', { name: 'Todas 1' })).toBeInTheDocument();
    const [read] = requests(sent, 'GET', '/api/v1/employees');
    expect(read?.query.get('workSiteId')).toBe('ws-sur');

    await user.selectOptions(select, 'Norte');
    await waitFor(() => {
      expect(cardNames()).toEqual([LUPITA, 'Beto Ruiz · Corrección de registro']);
    });

    await user.selectOptions(select, 'Todo mi alcance');
    expect(cardNames()).toHaveLength(3);
  });

  it('keeps the filter when the people of a site cannot be read, with no step, until they are read again or the whole scope is chosen', async () => {
    const user = userEvent.setup();
    let down = true;
    renderHr(hr, '/aprobaciones', {
      steps: [lupita, beto, carla],
      people: (_attempt, site) =>
        down && site === 'ws-norte' ? problem(503, 'Unavailable') : undefined,
    });
    await screen.findByRole('heading', { level: 3, name: LUPITA });
    const select = screen.getByRole('combobox', { name: 'Centro actual del trabajador' });
    await waitFor(() => {
      expect(within(select).getAllByRole('option')).toHaveLength(3);
    });
    // A site chosen and read, then another whose people cannot be read: the filter is not widened to the whole scope by itself.
    await user.selectOptions(select, 'Sur');
    await waitFor(() => {
      expect(cardNames()).toEqual(['Carla Soto · Corrección de registro']);
    });
    await user.selectOptions(select, 'Norte');
    // A 503 is asked for twice more by the query client before it is given up (`createQueryClient`).
    const alert = await screen.findByRole('alert', {}, { timeout: 6000 });
    expect(alert).toHaveTextContent(
      'No pudimos leer las personas de ese centro, así que no mostramos solicitudes con este filtro.',
    );
    expect(cardNames()).toEqual([]);
    expect(select).toHaveValue('ws-norte');
    expect(screen.getByRole('button', { name: 'Todas contando' })).toBeInTheDocument();
    expect(screen.queryByText('No hay solicitudes con estos filtros')).not.toBeInTheDocument();

    down = false;
    await user.click(within(alert).getByRole('button', { name: 'Leer otra vez' }));
    await waitFor(() => {
      expect(cardNames()).toEqual([LUPITA, 'Beto Ruiz · Corrección de registro']);
    });
    expect(screen.getByRole('button', { name: 'Todas 2' })).toBeInTheDocument();
  });

  it('shows the whole scope when it is chosen after the people of a site could not be read', async () => {
    const user = userEvent.setup();
    renderHr(hr, '/aprobaciones', {
      steps: [lupita, carla],
      people: () => problem(403, 'Forbidden'),
    });
    await screen.findByRole('heading', { level: 3, name: LUPITA });
    const select = screen.getByRole('combobox', { name: 'Centro actual del trabajador' });
    await waitFor(() => {
      expect(within(select).getAllByRole('option')).toHaveLength(3);
    });
    await user.selectOptions(select, 'Sur');
    const alert = await screen.findByRole('alert');
    expect(cardNames()).toEqual([]);
    await user.click(within(alert).getByRole('button', { name: 'Ver todo mi alcance' }));
    expect(select).toHaveValue('');
    expect(cardNames()).toHaveLength(2);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('gives no counter as a total and says no list is empty while pages of the inbox or of the site are still read', async () => {
    const user = userEvent.setup();
    let release: () => void = () => undefined;
    const laterPages = new Promise<void>((resolve) => {
      release = resolve;
    });
    // Two steps a page: Carla, the only one of Sur, is on the second page of the inbox, which waits.
    const { sent } = renderHr(hr, '/aprobaciones', {
      steps: [lupita, beto, carla],
      pageSize: 2,
      laterPages,
    });
    await screen.findByRole('heading', { level: 3, name: LUPITA });
    expect(screen.getByRole('status', { name: '' })).toHaveTextContent(
      'Todavía leemos más solicitudes; los números pueden cambiar.',
    );
    const select = screen.getByRole('combobox', { name: 'Centro actual del trabajador' });
    await waitFor(() => {
      expect(within(select).getAllByRole('option')).toHaveLength(3);
    });
    await user.selectOptions(select, 'Sur');
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/employees')).toHaveLength(1);
    });
    expect(cardNames()).toEqual([]);
    expect(screen.getByRole('button', { name: 'Todas contando' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Vencen hoy contando' })).toBeInTheDocument();
    expect(screen.queryByText('No hay solicitudes con estos filtros')).not.toBeInTheDocument();

    release();
    await waitFor(() => {
      expect(cardNames()).toEqual(['Carla Soto · Corrección de registro']);
    });
    expect(screen.getByRole('button', { name: 'Todas 1' })).toBeInTheDocument();
    expect(
      screen.queryByText('Todavía leemos más solicitudes; los números pueden cambiar.'),
    ).not.toBeInTheDocument();
  });

  it('reads every page of the people of a site before filtering by it', async () => {
    const user = userEvent.setup();
    // One person a page: Norte has two, so its set is whole only after the second page.
    const { sent } = renderHr(hr, '/aprobaciones', {
      steps: [lupita, beto, carla],
      pageSize: 1,
    });
    await waitFor(() => {
      expect(cardNames()).toHaveLength(3);
    });
    const select = screen.getByRole('combobox', { name: 'Centro actual del trabajador' });
    await waitFor(() => {
      expect(within(select).getAllByRole('option')).toHaveLength(3);
    });
    await user.selectOptions(select, 'Norte');
    await waitFor(() => {
      expect(cardNames()).toEqual([LUPITA, 'Beto Ruiz · Corrección de registro']);
    });
    expect(
      requests(sent, 'GET', '/api/v1/employees').map((each) => each.query.get('cursor')),
    ).toEqual([null, '1']);
  });

  it('follows a change of the work site of a person when the people of the site are read again', async () => {
    const user = userEvent.setup();
    let moved = false;
    renderHr(hr, '/aprobaciones', {
      steps: [lupita, beto, carla],
      // Lupita is moved from Norte to Sur.
      people: (_attempt, site) =>
        moved && site === 'ws-sur'
          ? {
              status: 200,
              body: {
                items: ['emp-s1', 'emp-s3'].map((id) => ({ id, displayName: id })),
                nextCursor: null,
              },
            }
          : undefined,
    });
    await screen.findByRole('heading', { level: 3, name: LUPITA });
    const select = screen.getByRole('combobox', { name: 'Centro actual del trabajador' });
    await waitFor(() => {
      expect(within(select).getAllByRole('option')).toHaveLength(3);
    });
    await user.selectOptions(select, 'Sur');
    await waitFor(() => {
      expect(cardNames()).toEqual(['Carla Soto · Corrección de registro']);
    });

    moved = true;
    await user.selectOptions(select, 'Norte');
    await user.selectOptions(select, 'Sur');
    await waitFor(() => {
      expect(cardNames()).toEqual([LUPITA, 'Carla Soto · Corrección de registro']);
    });
  });

  it('forgets the site chosen when the permissions of the filter are taken away', async () => {
    const user = userEvent.setup();
    const { changeSession } = renderHr(hr, '/aprobaciones', { steps: [lupita, beto, carla] });
    await screen.findByRole('heading', { level: 3, name: LUPITA });
    const select = screen.getByRole('combobox', { name: 'Centro actual del trabajador' });
    await waitFor(() => {
      expect(within(select).getAllByRole('option')).toHaveLength(3);
    });
    await user.selectOptions(select, 'Sur');
    await waitFor(() => {
      expect(cardNames()).toEqual(['Carla Soto · Corrección de registro']);
    });

    // Organization.Manage taken away: the inbox the API gives, whole, and no filter.
    await changeSession({
      ...hr,
      permissionsOverOthers: hr.permissionsOverOthers.filter(
        (permission) => permission !== 'Organization.Manage',
      ),
    });
    await waitFor(() => {
      expect(
        screen.queryByRole('combobox', { name: 'Centro actual del trabajador' }),
      ).not.toBeInTheDocument();
    });
    // Another authorization context is another epoch of the cache (`app/protectedCache.ts`): the inbox is read again for it.
    await waitFor(() => {
      expect(cardNames()).toHaveLength(3);
    });

    // Given back: the filter starts again from the whole scope, not from the site chosen before.
    await changeSession(hr);
    const again = await screen.findByRole('combobox', { name: 'Centro actual del trabajador' });
    expect(again).toHaveValue('');
    await waitFor(() => {
      expect(cardNames()).toHaveLength(3);
    });
  });

  it('forgets the site chosen, and the people read, for another tenant or person', async () => {
    const user = userEvent.setup();
    let otherTenant = false;
    let release: () => void = () => undefined;
    const held = new Promise<void>((resolve) => {
      release = resolve;
    });
    const { changeSession } = renderHr(hr, '/aprobaciones', {
      steps: [lupita, beto, carla],
      // In the other tenant only Lupita is of Sur, and its answer waits.
      people: (_attempt, site) =>
        otherTenant && site === 'ws-sur'
          ? held.then(() => ({
              status: 200,
              body: { items: [{ id: 'emp-s1', displayName: 'emp-s1' }], nextCursor: null },
            }))
          : undefined,
    });
    await screen.findByRole('heading', { level: 3, name: LUPITA });
    const select = screen.getByRole('combobox', { name: 'Centro actual del trabajador' });
    await waitFor(() => {
      expect(within(select).getAllByRole('option')).toHaveLength(3);
    });
    await user.selectOptions(select, 'Sur');
    await waitFor(() => {
      expect(cardNames()).toEqual(['Carla Soto · Corrección de registro']);
    });

    otherTenant = true;
    await changeSession({ ...hr, tenantId: 'tenant-otro' });
    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: 'Centro actual del trabajador' })).toHaveValue(
        '',
      );
    });
    expect(cardNames()).toHaveLength(3);
    // Sur again, for the other tenant: its people are read anew, and what the first tenant read is never shown meanwhile.
    await user.selectOptions(
      screen.getByRole('combobox', { name: 'Centro actual del trabajador' }),
      'Sur',
    );
    expect(cardNames()).toEqual([]);
    expect(screen.getByText('Leyendo las personas del centro…')).toBeInTheDocument();
    release();
    await waitFor(() => {
      expect(cardNames()).toEqual([LUPITA]);
    });
  });

  it('is not there for a manager, who reads no work sites', async () => {
    const { sent } = renderHr(manager, '/aprobaciones', { steps: [lupita, carla] });
    await screen.findByRole('heading', { level: 3, name: LUPITA });
    expect(
      screen.queryByRole('combobox', { name: 'Centro actual del trabajador' }),
    ).not.toBeInTheDocument();
    expect(requests(sent, 'GET', '/api/v1/work-sites')).toHaveLength(0);
    expect(requests(sent, 'GET', '/api/v1/employees')).toHaveLength(0);
  });
});
