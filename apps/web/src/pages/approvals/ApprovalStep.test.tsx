import type { ApprovalStepDetail } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { draftKey, saveDraft } from '../../app/drafts';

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
  headers: Headers;
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

/** An answer that never arrives (no connection), as `fetch` fails then. */
const LOST = 'lost';

const problem = (status: number, code: string, detail?: string): Reply => ({
  status,
  body: { status, code, detail, traceId: '7f3k2qxa00000000' },
});

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const INBOX = '/api/v1/approvals/inbox';
const STEP = '/api/v1/approvals/s1';

type Store = Map<string, ApprovalStepDetail>;

/**
 * The app at a path against a fake API of the approvals: the inbox lists the pending steps of the store; the detail answers each step of the store
 * with its ETag, and 404 for any other; a decision answers what `decide` says for its attempt (which may change the store, as someone else deciding
 * first) or does what the API does: with the etag of the step, it decides it as the person who reads (a new etag, no actions, `byYou`); 412 if not.
 * A decision `hold` gives a promise for answers once that promise is kept.
 */
function renderStep(
  session: ReturnType<typeof tenantSession>,
  api: {
    steps?: ApprovalStepDetail[];
    read?: (attempt: number) => Reply | undefined;
    decide?: (attempt: number, store: Store) => Reply | typeof LOST | undefined;
    hold?: (attempt: number) => Promise<void> | undefined;
  } = {},
  path = '/aprobaciones/s1',
) {
  const sent: Sent[] = [];
  const store: Store = new Map((api.steps ?? [lupita]).map((step) => [step.stepId, step]));
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const headers = new Headers(init.headers);
    const body: unknown = typeof init.body === 'string' ? JSON.parse(init.body) : null;
    sent.push({ method, path: parsed.pathname, headers, body });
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

    // What `decide` says for its attempt, or what the API does.
    const decide = (stepId: string, verb: string): Promise<Response> => {
      const answer = api.decide?.(decisions(sent).length, store);
      if (answer === LOST) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer !== undefined) {
        return reply(answer);
      }

      const found = store.get(stepId);
      if (found === undefined) {
        return reply(problem(404, 'NotFound'));
      }

      if (found.status !== 'Pending') {
        return reply(problem(409, 'RequestAlreadyResolved'));
      }

      if (headers.get('If-Match') !== found.etag) {
        return reply(problem(412, 'PreconditionFailed'));
      }

      const status = verb === 'approve' ? 'Approved' : 'Rejected';
      store.set(found.stepId, {
        ...found,
        status,
        allowedActions: [],
        etag: `"${found.stepId}-2"`,
        resolution: { at: RESOLVED_AT, by: 'Ana Torres', byYou: true, withChanges: false },
      });
      return reply({
        status: 200,
        body: {
          stepId: found.stepId,
          subjectType: found.subjectType,
          subjectId: found.subjectId,
          status,
          decidedAt: RESOLVED_AT,
          withChanges: false,
          etag: `"${found.stepId}-2"`,
        },
      });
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

    const decision = /^\/api\/v1\/approvals\/([^/]+)\/(approve|reject)$/.exec(parsed.pathname);
    const [, stepId, verb] = decision ?? [];
    if (stepId !== undefined && verb !== undefined && method === 'POST') {
      const held = api.hold?.(decisions(sent).length);
      return held === undefined ? decide(stepId, verb) : held.then(() => decide(stepId, verb));
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router, store };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const decisions = (sent: Sent[]) =>
  sent.filter((request) => /\/(approve|reject)$/.test(request.path));

const LUPITA = 'Lupita García · Corrección de registro';
const APPROVE_LUPITA = 'Aprobar la corrección de Lupita García del jueves 14/01/2027';
const REJECT_LUPITA = 'Rechazar la corrección de Lupita García del jueves 14/01/2027';
const MORE_LUPITA = 'Ver más de la corrección de Lupita García del jueves 14/01/2027';

const title = (name = LUPITA) => screen.findByRole('heading', { level: 1, name });
const card = (name = LUPITA) => screen.getByRole('heading', { level: 3, name });
const result = () => screen.getByRole('status', { name: 'Resultado de tu decisión' });
const listHeading = () =>
  screen.getByRole('heading', { level: 2, name: 'Solicitudes por decidir' });
/** Where the draft of "Rechazar" is kept for the way to the sign-in (app/drafts.ts), and what it holds. */
const ME = { tenantId: 't', userId: manager.userId };
const DRAFT = draftKey(ME, 'approval.reject');
const drafted = () => {
  const text = window.sessionStorage.getItem(DRAFT);
  return text === null ? null : (JSON.parse(text) as { fields: unknown }).fields;
};

/** Rejects the step of Lupita with the comment given, through its dialog. */
async function rejectLupita(user: ReturnType<typeof userEvent.setup>, comment: string) {
  await user.click(await screen.findByRole('button', { name: REJECT_LUPITA }));
  const dialog = await screen.findByRole('dialog', { name: REJECT_LUPITA });
  await user.type(within(dialog).getByRole('textbox', { name: /Comentario/ }), comment);
  await user.click(within(dialog).getByRole('button', { name: 'Rechazar' }));
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-052, the page of a step', () => {
  it('shows a pending step with its person, type and status, its datum, when it began to wait and its actions', async () => {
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
    expect(screen.getByRole('button', { name: APPROVE_LUPITA })).toBeVisible();
    expect(screen.getByRole('button', { name: REJECT_LUPITA })).toBeVisible();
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

describe('UX-052, a decision from the page of its step', () => {
  it('approves with If-Match and its Idempotency-Key, reads the step again and says so with the focus on the result', async () => {
    const user = userEvent.setup();
    const { sent } = renderStep(manager);

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Aprobada: la corrección de Lupita García del jueves 14/01/2027.',
      );
    });
    expect(result()).toHaveFocus();
    const [request] = decisions(sent);
    expect(request?.path).toBe('/api/v1/approvals/s1/approve');
    expect(request?.headers.get('If-Match')).toBe(lupita.etag);
    expect(request?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(request?.body).toEqual({ comment: null, changes: null });
    expect(await screen.findByText(`Ya la resolviste tú ${WHEN}.`)).toBeVisible();
    expect(screen.getByText('Aprobada')).toBeVisible();
    expect(screen.queryByRole('button', { name: APPROVE_LUPITA })).not.toBeInTheDocument();
    expect(requests(sent, 'GET', STEP)).toHaveLength(2);
  });

  it('rejects with its mandatory comment, trimmed', async () => {
    const user = userEvent.setup();
    const { sent } = renderStep(manager);

    await rejectLupita(user, '  Sí llegó  ');

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Rechazada: la corrección de Lupita García del jueves 14/01/2027.',
      );
    });
    const [request] = decisions(sent);
    expect(request?.path).toBe('/api/v1/approvals/s1/reject');
    expect(request?.headers.get('If-Match')).toBe(lupita.etag);
    expect(request?.body).toEqual({ comment: 'Sí llegó' });
    expect(await screen.findByText('Rechazada')).toBeVisible();
  });

  it.each([
    [
      'its answer was lost',
      LOST,
      'No sabemos si se registró tu decisión porque se perdió la respuesta. Intenta de nuevo: no se registrará dos veces.',
    ],
    [
      'its first request is still running',
      { status: 409, body: { status: 409, code: 'Conflict' }, headers: { 'Retry-After': '1' } },
      'Tu decisión se sigue registrando. Intenta de nuevo en unos segundos.',
    ],
  ] as const)(
    'sends it again with the same key and comment when %s, with the focus on the result',
    async (_case, first, says) => {
      const user = userEvent.setup();
      const { sent } = renderStep(manager, {
        decide: (attempt) => (attempt === 1 ? first : undefined),
      });

      await rejectLupita(user, 'No hubo salida');
      const alert = await screen.findByRole('alert');
      expect(alert).toHaveTextContent(says);
      expect(result()).toHaveFocus();
      await user.click(within(alert).getByRole('button', { name: 'Intentar de nuevo' }));

      await waitFor(() => {
        expect(result()).toHaveTextContent('Rechazada: la corrección de Lupita García');
      });
      expect(result()).toHaveFocus();
      const [once, again] = decisions(sent);
      expect(again?.headers.get('Idempotency-Key')).toBe(once?.headers.get('Idempotency-Key'));
      expect(again?.headers.get('If-Match')).toBe(lupita.etag);
      expect(again?.body).toEqual({ comment: 'No hubo salida' });
    },
  );

  it('says the decision is on its way while it goes again, with the focus waiting on the result', async () => {
    const user = userEvent.setup();
    const gate = { open: (): void => undefined };
    const held = new Promise<void>((resolve) => {
      gate.open = resolve;
    });
    const { sent } = renderStep(manager, {
      decide: (attempt) => (attempt === 1 ? LOST : undefined),
      hold: (attempt) => (attempt === 2 ? held : undefined),
    });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));
    const alert = await screen.findByRole('alert');
    await user.click(within(alert).getByRole('button', { name: 'Intentar de nuevo' }));

    await waitFor(() => {
      expect(result()).toHaveTextContent('Registrando tu decisión…');
    });
    expect(result()).toHaveFocus();
    expect(screen.getByRole('button', { name: APPROVE_LUPITA })).toHaveAttribute(
      'aria-disabled',
      'true',
    );
    gate.open();
    await waitFor(() => {
      expect(result()).toHaveTextContent('Aprobada: la corrección de Lupita García');
    });
    expect(result()).toHaveFocus();
    expect(decisions(sent)).toHaveLength(2);
  });

  it('reads the step again after a 412, and the next attempt takes a new key', async () => {
    const user = userEvent.setup();
    const { sent } = renderStep(manager, {
      decide: (attempt) => (attempt === 1 ? problem(412, 'PreconditionFailed') : undefined),
    });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'La solicitud cambió mientras la veías. Ya está actualizada: revísala y vuelve a decidir.',
    );
    expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(requests(sent, 'GET', STEP)).toHaveLength(2);
    });
    await user.click(screen.getByRole('button', { name: APPROVE_LUPITA }));
    await waitFor(() => {
      expect(result()).toHaveTextContent('Aprobada: la corrección de Lupita García');
    });
    const [once, next] = decisions(sent).map((request) => request.headers.get('Idempotency-Key'));
    expect(next).not.toBe(once);
  });

  it('reads the step again after a 409 RequestAlreadyResolved and says who resolved it', async () => {
    const user = userEvent.setup();
    const { sent } = renderStep(manager, {
      decide: (_attempt, store) => {
        // Roberto decided it first.
        store.set('s1', resolved('Approved', { by: 'Roberto Ruiz' }));
        return problem(409, 'RequestAlreadyResolved');
      },
    });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent(
        `No se registró tu decisión. Esta solicitud ya la resolvió Roberto Ruiz ${WHEN}.`,
      );
    });
    expect(result()).toHaveFocus();
    expect(screen.getByText('Aprobada')).toBeVisible();
    expect(screen.queryByRole('button', { name: APPROVE_LUPITA })).not.toBeInTheDocument();
    expect(requests(sent, 'GET', STEP)).toHaveLength(2);
  });

  it.each([
    [
      '404',
      problem(404, 'NotFound'),
      'No se registró tu decisión: esta solicitud ya no está a tu alcance o se canceló.',
      2,
    ],
    [
      '403 ConflictOfInterest',
      problem(403, 'ConflictOfInterest'),
      'No puedes decidir una solicitud sobre tu propio registro.',
      1,
    ],
    [
      '422 IdempotencyKeyReused',
      problem(422, 'IdempotencyKeyReused'),
      'No se pudo registrar la decisión.Código: 7F3K-2QXA',
      1,
    ],
  ] as const)('says why a %s decided nothing', async (_case, answer, says, reads) => {
    const user = userEvent.setup();
    const { sent } = renderStep(manager, { decide: () => answer });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    expect(await screen.findByRole('alert')).toHaveTextContent(says);
    expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(requests(sent, 'GET', STEP)).toHaveLength(reads);
    });
  });

  it('says it had been decided already when its answer was lost, and reads the step again', async () => {
    const user = userEvent.setup();
    const { sent } = renderStep(manager, {
      decide: () => ({ status: 409, body: { status: 409, code: 'Conflict' } }),
    });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Tu decisión ya se había registrado. La solicitud está actualizada.',
      );
    });
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    await waitFor(() => {
      expect(requests(sent, 'GET', STEP)).toHaveLength(2);
    });
  });

  it('keeps the comment of a rejection refused because the session ended, and says so', async () => {
    const user = userEvent.setup();
    renderStep(manager, { decide: () => problem(401, 'Unauthorized') });

    await rejectLupita(user, '  Sí llegó  ');

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(alert).toHaveTextContent(
      'Guardamos tu comentario solo en esta pestaña del navegador, por 15 minutos',
    );
    expect(drafted()).toEqual({ stepId: 's1', comment: 'Sí llegó' });
    expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: REJECT_LUPITA })).toBeVisible();
  });

  it('forgets the comment it kept for its step once that step is decided again', async () => {
    const user = userEvent.setup();
    renderStep(manager, {
      decide: (attempt) => (attempt === 1 ? problem(401, 'Unauthorized') : undefined),
    });

    await rejectLupita(user, 'Sí llegó');
    expect(await screen.findByRole('alert')).toBeVisible();
    expect(drafted()).toEqual({ stepId: 's1', comment: 'Sí llegó' });
    await user.click(screen.getByRole('button', { name: APPROVE_LUPITA }));

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Aprobada: la corrección de Lupita García del jueves 14/01/2027.',
      );
    });
    expect(drafted()).toBeNull();
  });

  it('opens "Rechazar" again with the comment kept for its step, still unsent, and forgets the draft', async () => {
    const user = userEvent.setup();
    saveDraft(ME, 'approval.reject', { stepId: 's1', comment: 'Sí llegó' });
    const { sent } = renderStep(manager);

    const dialog = await screen.findByRole('dialog', { name: REJECT_LUPITA });
    expect(dialog).toHaveTextContent('Recuperamos el comentario que escribiste');
    expect(within(dialog).getByRole('textbox', { name: /Comentario/ })).toHaveValue('Sí llegó');
    expect(window.sessionStorage.length).toBe(0);
    expect(decisions(sent)).toHaveLength(0);

    await user.click(within(dialog).getByRole('button', { name: 'Rechazar' }));
    await waitFor(() => {
      expect(result()).toHaveTextContent('Rechazada: la corrección de Lupita García');
    });
    expect(decisions(sent)[0]?.body).toEqual({ comment: 'Sí llegó' });
  });

  it('forgets without showing it a comment kept for its step once the step no longer waits', async () => {
    saveDraft(ME, 'approval.reject', { stepId: 's1', comment: 'Sí llegó' });
    // Whatever its list of actions says.
    const step = { ...resolved('Approved', { by: 'Roberto Ruiz' }), allowedActions: ['Reject'] };
    renderStep(manager, { steps: [step] });

    expect(await title()).toBeVisible();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(window.sessionStorage.length).toBe(0);
  });

  it('leaves the comment kept for another step to the inbox', async () => {
    saveDraft(ME, 'approval.reject', { stepId: 's2', comment: 'Sí llegó' });
    renderStep(manager, { steps: [lupita, beto] });

    expect(await title()).toBeVisible();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(drafted()).toEqual({ stepId: 's2', comment: 'Sí llegó' });
  });

  it('keeps the comment kept for another step when its own step is decided', async () => {
    const user = userEvent.setup();
    saveDraft(ME, 'approval.reject', { stepId: 's2', comment: 'Sí llegó' });
    renderStep(manager, { steps: [lupita, beto] });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Aprobada: la corrección de Lupita García del jueves 14/01/2027.',
      );
    });
    expect(drafted()).toEqual({ stepId: 's2', comment: 'Sí llegó' });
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

  it('gives the focus to the title of the list once the step was decided from its page', async () => {
    const user = userEvent.setup();
    renderStep(manager, { steps: [lupita, beto] }, '/aprobaciones');

    await user.click(await screen.findByRole('link', { name: MORE_LUPITA }));
    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));
    await screen.findByText(`Ya la resolviste tú ${WHEN}.`);
    await user.click(screen.getByRole('link', { name: 'Volver a la bandeja' }));

    await waitFor(() => {
      expect(listHeading()).toHaveFocus();
    });
    expect(screen.queryByRole('heading', { level: 3, name: LUPITA })).not.toBeInTheDocument();
    expect(
      screen.getByRole('heading', { level: 3, name: 'Beto Ruiz · Corrección de registro' }),
    ).toBeVisible();
  });
});
