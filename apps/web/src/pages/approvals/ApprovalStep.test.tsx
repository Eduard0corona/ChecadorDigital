import type { ApprovalStepDetail } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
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
const manager = tenantSession(['Manager'], ['Team.View', 'Approval.Decide']);
const auditor = tenantSession(['Auditor'], ['Organization.View']);

const MINUTE = 60_000;
const at = (offset: number) => new Date(Date.now() + offset).toISOString();

/** The card of a correction as TimeTracking writes it: a change of the exit of Thursday 14/01/2027, from 18:05 to 18:00. */
const correctionCard = {
  correctionId: 'c1',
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

/** 2027-01-16T03:30Z is 15/01/2027 21:30 in Mexico City; 2027-01-15T00:00Z, 14/01/2027 18:00. */
const RESOLVED_AT = '2027-01-16T03:30:00.000Z';
const WHEN = 'el 15/01/2027 a las 21:30';

const detailOf = (
  id: string,
  displayName: string | null,
  overrides: Partial<ApprovalStepDetail> = {},
): ApprovalStepDetail => ({
  stepId: id,
  subjectType: 'PunchCorrection',
  subjectId: `c-${id}`,
  level: 1,
  status: 'Pending',
  employee: { id: `emp-${id}`, displayName, initials: displayName === null ? null : 'LG' },
  summary: correctionCard,
  context: [{ code: 'LateArrivals90Days', value: 3 }],
  openedAt: '2027-01-15T00:00:00.000Z',
  dueAt: at(-40 * MINUTE - 30_000),
  escalated: true,
  delegatedFrom: null,
  allowedActions: ['Approve', 'ApproveWithChanges', 'Reject'],
  batchApprovable: false,
  resolution: null,
  etag: `"${id}-1"`,
  ...overrides,
});

const lupita = detailOf('s1', 'Lupita García');
const beto = detailOf('s2', 'Beto Ruiz', {
  summary: { ...correctionCard, workdayDate: '2027-01-13' },
});
const vacation = detailOf('s4', 'Diego Mora', { subjectType: 'Vacation', summary: { days: 3 } });

/** The step of Lupita once it no longer waits. */
const resolved = (status: string, resolution: Partial<ApprovalStepDetail['resolution']> = {}) =>
  detailOf('s1', 'Lupita García', {
    status,
    allowedActions: [],
    etag: '"s1-2"',
    resolution: { at: RESOLVED_AT, by: null, byYou: false, withChanges: false, ...resolution },
  });

interface Sent {
  method: string;
  path: string;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

const problem = (status: number, code: string): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000' },
});

const INBOX = '/api/v1/approvals/inbox';
const STEP = '/api/v1/approvals/s1';

/**
 * The app at a path against a fake API of the approvals: the inbox lists the pending steps of the store; the detail answers what `read` says for its
 * attempt, or each step of the store with its ETag, and 404 for any other. The store may change between two reads, as when someone else decides.
 */
function renderStep(
  session: ReturnType<typeof tenantSession>,
  api: { steps?: ApprovalStepDetail[]; read?: (attempt: number) => Reply | undefined } = {},
  path = '/aprobaciones/s1',
) {
  const sent: Sent[] = [];
  const store = new Map((api.steps ?? [lupita]).map((step) => [step.stepId, step]));
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    sent.push({ method, path: parsed.pathname });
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

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === INBOX && method === 'GET') {
      const items = [...store.values()]
        .filter((step) => step.status === 'Pending')
        .map(({ status: _status, openedAt: _openedAt, resolution: _resolution, ...item }) => item);
      return reply({ status: 200, body: { items, nextCursor: null } });
    }

    const read = /^\/api\/v1\/approvals\/([^/]+)$/.exec(parsed.pathname);
    if (read?.[1] !== undefined && method === 'GET') {
      const answer = api.read?.(requests(sent, 'GET', parsed.pathname).length);
      if (answer !== undefined) {
        return reply(answer);
      }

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
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router, store };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const LUPITA = 'Lupita García · Corrección de registro';
const MORE_LUPITA = 'Ver más de la corrección de Lupita García del jueves 14/01/2027';

const title = (name = LUPITA) => screen.findByRole('heading', { level: 1, name });
const card = (name = LUPITA) => screen.getByRole('heading', { level: 3, name });
const listHeading = () =>
  screen.getByRole('heading', { level: 2, name: 'Solicitudes por decidir' });

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-052, the page of a step', () => {
  it('shows a pending step with its person, type and status, its datum and when it began to wait, read only', async () => {
    const { sent } = renderStep(manager);

    expect(await title()).toBeVisible();
    expect(requests(sent, 'GET', STEP)).toHaveLength(1);
    expect(screen.getByText('Pendiente')).toBeVisible();
    const data = screen.getByRole('region', { name: 'Datos de la solicitud' });
    expect(data).toHaveTextContent('Jueves 14/01/2027 · Cambiar la hora');
    expect(data).toHaveTextContent('Vigente: Salida 18:05 → Propuesto: Salida 18:00 (estimada)');
    expect(data).toHaveTextContent('Motivo: Se le olvidó registrar');
    expect(within(data).getByRole('list', { name: 'Contexto' })).toHaveTextContent(
      '3 retardos en 90 días',
    );
    expect(data).toHaveTextContent('Empezó a esperar una decisión el 14/01/2027 a las 18:00.');
    expect(data).toHaveTextContent('Venció hace 40 min');
    expect(data).toHaveTextContent('Escalada a ti');
    expect(screen.queryByRole('button', { name: /^(Aprobar|Rechazar)/ })).not.toBeInTheDocument();
    expect(screen.getByRole('main')).toHaveTextContent(
      'Por ahora, esta solicitud se aprueba o se rechaza desde la bandeja.',
    );
    expect(screen.queryByText(/ya la resolvió|Solo puedes consultarla/)).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Volver a la bandeja' })).toHaveAttribute(
      'href',
      '/aprobaciones',
    );
  });

  it.each([
    [
      'resolved by someone else',
      resolved('Approved', { by: 'Roberto Ruiz' }),
      'Aprobada',
      `Esta solicitud ya la resolvió Roberto Ruiz ${WHEN}.`,
    ],
    [
      'resolved by whoever reads it, with changes',
      resolved('Approved', { by: 'Ana Torres', byYou: true, withChanges: true }),
      'Aprobada',
      `Ya la resolviste tú ${WHEN}.Se aprobó con cambios.`,
    ],
    [
      'rejected by someone who is no longer a member',
      resolved('Rejected'),
      'Rechazada',
      `Esta solicitud ya se resolvió ${WHEN}.`,
    ],
    [
      'passed to another person by the system',
      resolved('Superseded'),
      'Reasignada',
      `Esta solicitud pasó a otra persona ${WHEN}. Solo puedes consultarla.`,
    ],
    [
      'reassigned by HR',
      resolved('Superseded', { by: 'Ana Torres' }),
      'Reasignada',
      `Ana Torres pasó esta solicitud a otra persona ${WHEN}. Solo puedes consultarla.`,
    ],
    [
      // A list of actions on a step that no longer waits is not trusted: nothing is offered.
      'cancelled',
      { ...resolved('Cancelled'), allowedActions: ['Approve', 'Reject'] as string[] },
      'Cancelada',
      `Esta solicitud se canceló ${WHEN} y ya no espera una decisión. Solo puedes consultarla.`,
    ],
    [
      'cancelled without the time of its row',
      resolved('Cancelled', { at: null }),
      'Cancelada',
      'Esta solicitud se canceló y ya no espera una decisión. Solo puedes consultarla.',
    ],
  ] as const)(
    'says who resolved a step %s and when, and offers nothing',
    async (_case, step, badge, says) => {
      renderStep(manager, { steps: [step] });

      expect(await title()).toBeVisible();
      expect(screen.getByText(badge)).toBeVisible();
      expect(screen.getByRole('main')).toHaveTextContent(says);
      expect(screen.queryByRole('button', { name: /^(Aprobar|Rechazar)/ })).not.toBeInTheDocument();
      expect(screen.queryByRole('link', { name: 'Ir a su tarjeta' })).not.toBeInTheDocument();
      const data = screen.getByRole('region', { name: 'Datos de la solicitud' });
      expect(data).not.toHaveTextContent(/Vence|Venció|Escalada a ti/);
      // Nobody is named but the one the API names.
      if (step.resolution?.by == null) {
        expect(document.body).not.toHaveTextContent(/Roberto|Ana Torres/);
      }
    },
  );

  it('says it found no step, without saying whether it does not exist or is out of reach', async () => {
    renderStep(manager, { steps: [] });

    expect(
      await screen.findByRole('heading', {
        name: 'No encontramos esta solicitud o ya no está a tu alcance',
      }),
    ).toBeVisible();
    expect(screen.queryByRole('heading', { level: 1 })).not.toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Volver a la bandeja' })).toBeVisible();
  });

  it('asks to sign in again when the session ended', async () => {
    renderStep(manager, { read: () => problem(401, 'Unauthorized') });

    expect(await screen.findByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(screen.getByRole('button', { name: 'Volver a entrar' })).toBeVisible();
  });

  it('reads the step again from its error, with its support code, and moves the focus to its title', async () => {
    const user = userEvent.setup();
    renderStep(manager, {
      read: (attempt) => (attempt === 1 ? problem(403, 'Forbidden') : undefined),
    });

    expect(await screen.findByText('Código: 7F3K-2QXA')).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));

    expect(await title()).toHaveFocus();
  });

  it('is no page for whoever does not decide approvals', async () => {
    const { sent } = renderStep(auditor);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(requests(sent, 'GET', STEP)).toHaveLength(0);
  });
});

describe('UX-051, "Ver más" and the way back', () => {
  it('opens the page of a step from its card with the focus on its title, and gives the focus back to the card', async () => {
    const user = userEvent.setup();
    const { router, sent } = renderStep(
      manager,
      { steps: [lupita, beto, vacation] },
      '/aprobaciones',
    );

    expect(
      await screen.findByRole('link', { name: 'Ver más de la solicitud de Diego Mora' }),
    ).toHaveAttribute('href', '/aprobaciones/s4');
    await user.click(screen.getByRole('link', { name: MORE_LUPITA }));

    expect(await title()).toHaveFocus();
    expect(router.state.location.pathname).toBe('/aprobaciones/s1');
    await user.click(screen.getByRole('link', { name: 'Volver a la bandeja' }));

    await waitFor(() => {
      expect(card()).toHaveFocus();
    });
    // The inbox was read again before the focus went back.
    expect(requests(sent, 'GET', INBOX)).toHaveLength(2);
  });

  it('sends a step that waits to its card in the inbox, until its page can decide it', async () => {
    const user = userEvent.setup();
    const { router } = renderStep(manager, { steps: [lupita, beto] });

    await user.click(await screen.findByRole('link', { name: 'Ir a su tarjeta' }));

    await waitFor(() => {
      expect(card()).toHaveFocus();
    });
    expect(router.state.location.pathname).toBe('/aprobaciones');
    expect(
      within(card().closest('section') ?? document.body).getByRole('button', {
        name: 'Aprobar la corrección de Lupita García del jueves 14/01/2027',
      }),
    ).toBeVisible();
  });

  it('gives the focus to the title of the list when the card is no longer there', async () => {
    const user = userEvent.setup();
    const { store } = renderStep(manager, { steps: [lupita, beto] }, '/aprobaciones');

    await user.click(await screen.findByRole('link', { name: MORE_LUPITA }));
    expect(await title()).toBeVisible();
    // Roberto decided it meanwhile.
    store.set('s1', resolved('Approved', { by: 'Roberto Ruiz' }));
    await user.click(screen.getByRole('link', { name: 'Volver a la bandeja' }));

    await waitFor(() => {
      expect(listHeading()).toHaveFocus();
    });
    expect(screen.queryByRole('heading', { level: 3, name: LUPITA })).not.toBeInTheDocument();
    expect(card('Beto Ruiz · Corrección de registro')).toBeVisible();
  });

  it('hides what it read before when reading the step again fails, and reads it again from its error', async () => {
    const user = userEvent.setup();
    renderStep(
      manager,
      { read: (attempt) => (attempt === 2 ? problem(403, 'Forbidden') : undefined) },
      '/aprobaciones',
    );

    await user.click(await screen.findByRole('link', { name: MORE_LUPITA }));
    expect(await title()).toBeVisible();
    await user.click(screen.getByRole('link', { name: 'Volver a la bandeja' }));
    await user.click(await screen.findByRole('link', { name: MORE_LUPITA }));

    expect(await screen.findByText('Código: 7F3K-2QXA')).toBeVisible();
    // The step it read before may no longer wait: nothing of it is shown.
    expect(screen.queryByRole('heading', { level: 1 })).not.toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Datos de la solicitud' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));

    expect(await title()).toHaveFocus();
  });
});
