import type { ApprovalInboxItem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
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

/** The card of a correction as TimeTracking writes it (`CorrectionApprovalCard`): a change of the exit of Thursday 14/01/2027. */
const correctionCard = (overrides: Record<string, unknown> = {}) => ({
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
  ...overrides,
});

const step = (
  id: string,
  displayName: string | null,
  overrides: Partial<ApprovalInboxItem> = {},
): ApprovalInboxItem => ({
  stepId: id,
  subjectType: 'PunchCorrection',
  subjectId: `c-${id}`,
  level: 1,
  employee: { id: `emp-${id}`, displayName, initials: displayName === null ? null : 'XX' },
  summary: correctionCard(),
  context: [],
  dueAt: '2099-03-04T18:00:00Z',
  escalated: false,
  delegatedFrom: null,
  allowedActions: ['Approve', 'ApproveWithChanges', 'Reject'],
  batchApprovable: false,
  etag: `W/"${id}-1"`,
  ...overrides,
});

// In the order of the API (the one that escalates first at the top): overdue, due in 2 h, due in 2099, another type, an unreadable card.
const lupita = step('s1', 'Lupita García', {
  dueAt: at(-40 * MINUTE - 30_000),
  escalated: true,
  context: [
    { code: 'LateArrivals90Days', value: 3 },
    { code: 'SomethingNew', value: 'x' },
  ],
});
const beto = step('s2', 'Beto Ruiz', {
  dueAt: at(2 * 60 * MINUTE - 30_000),
  summary: correctionCard({
    kind: 'AddPunch',
    inForce: null,
    proposed: { punchType: 'ClockIn', occurredAt: '2027-01-13T15:00:00Z', workdayDate: null },
    proposedLocal: { referenceTime: '2027-01-13T09:00:00.000-06:00' },
    workdayDate: '2027-01-13',
    isExtemporaneous: true,
  }),
});
const carla = step('s3', null);
const vacation = step('s4', 'Diego Mora', { subjectType: 'Vacation', summary: { days: 3 } });
const broken = step('s5', 'Elena Vega', { summary: correctionCard({ workdayDate: '2027-02-30' }) });

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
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

/** The 409 `Conflict` of `IdempotencyKeyMiddleware` to the same key (07 §1.4): still running, with `Retry-After`; or done and its answer lost. */
const sameKeyRunning: Reply = {
  status: 409,
  body: { status: 409, code: 'Conflict' },
  headers: { 'Retry-After': '1' },
};
const sameKeyApplied: Reply = { status: 409, body: { status: 409, code: 'Conflict' } };

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const INBOX = '/api/v1/approvals/inbox';

/**
 * The app at a path against a fake API of the approvals: the inbox answers by pages of `pageSize` (the cursor is the index of the next step); a decision
 * answers what `decide` says for its attempt or does what the API does (with the etag the inbox read, the step leaves the inbox; 412 if not).
 */
function renderInbox(
  session: ReturnType<typeof tenantSession>,
  api: {
    steps?: ApprovalInboxItem[];
    pageSize?: number;
    inbox?: (attempt: number) => Reply | undefined;
    decide?: (attempt: number) => Reply | typeof LOST | undefined;
  } = {},
  path = '/aprobaciones',
) {
  const sent: Sent[] = [];
  const stored = [...(api.steps ?? [])];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const headers = new Headers(init.headers);
    const body: unknown = typeof init.body === 'string' ? JSON.parse(init.body) : null;
    sent.push({ method, path: parsed.pathname, search: parsed.searchParams, headers, body });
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
      const answer = api.inbox?.(requests(sent, 'GET', INBOX).length);
      if (answer !== undefined) {
        return reply(answer);
      }

      const size = api.pageSize ?? Number(parsed.searchParams.get('limit') ?? '50');
      const start = Number(parsed.searchParams.get('cursor') ?? '0');
      const next = start + size < stored.length ? String(start + size) : null;
      return reply({
        status: 200,
        body: { items: stored.slice(start, start + size), nextCursor: next },
      });
    }

    const decision = /^\/api\/v1\/approvals\/([^/]+)\/(approve|reject)$/.exec(parsed.pathname);
    if (decision?.[1] !== undefined && method === 'POST') {
      const answer = api.decide?.(decisions(sent).length);
      if (answer === LOST) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer !== undefined) {
        return reply(answer);
      }

      const index = stored.findIndex((item) => item.stepId === decision[1]);
      const found = stored[index];
      if (found === undefined) {
        return reply(problem(404, 'NotFound'));
      }

      if (headers.get('If-Match') !== found.etag) {
        return reply(problem(412, 'PreconditionFailed'));
      }

      stored.splice(index, 1);
      return reply({
        status: 200,
        body: {
          stepId: found.stepId,
          subjectType: found.subjectType,
          subjectId: found.subjectId,
          status: decision[2] === 'approve' ? 'Approved' : 'Rejected',
          decidedAt: at(0),
          withChanges: false,
          etag: `${found.etag}2`,
        },
      });
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const decisions = (sent: Sent[]) =>
  sent.filter((request) => /\/(approve|reject)$/.test(request.path));

const result = () => screen.getByRole('status', { name: 'Resultado de tu decisión' });
const card = (name: string) => screen.getByRole('region', { name });
const cardHeading = (name: string) => screen.getByRole('heading', { level: 3, name });
const listHeading = () =>
  screen.getByRole('heading', { level: 2, name: 'Solicitudes por decidir' });

const LUPITA = 'Lupita García · Corrección de registro';
const BETO = 'Beto Ruiz · Corrección de registro';
const APPROVE_LUPITA = 'Aprobar la corrección de Lupita García del jueves 14/01/2027';
const REJECT_LUPITA = 'Rechazar la corrección de Lupita García del jueves 14/01/2027';
const REJECT_BETO = 'Rechazar la corrección de Beto Ruiz del miércoles 13/01/2027';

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
  window.sessionStorage.clear();
});

describe('UX-051, the approvals inbox', () => {
  it('shows each step of every page as a card in the order of the API, with its datum, context, urgency and actions', async () => {
    const { sent } = renderInbox(manager, {
      steps: [lupita, beto, carla, vacation, broken],
      pageSize: 2,
    });

    expect(
      await screen.findByRole('region', { name: 'Elena Vega · Corrección de registro' }),
    ).toBeVisible();
    expect(requests(sent, 'GET', INBOX).map((request) => request.search.get('cursor'))).toEqual([
      null,
      '2',
      '4',
    ]);
    expect(
      screen.getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent),
    ).toEqual([
      LUPITA,
      BETO,
      'Sin nombre · Corrección de registro',
      'Diego Mora · Otra solicitud',
      'Elena Vega · Corrección de registro',
    ]);

    const first = card(LUPITA);
    expect(first).toHaveTextContent('Jueves 14/01/2027 · Cambiar la hora');
    expect(first).toHaveTextContent('Vigente: Salida 18:05 → Propuesto: Salida 18:00 (estimada)');
    expect(first).toHaveTextContent('Motivo: Se le olvidó registrar');
    expect(within(first).getByRole('list', { name: 'Contexto' })).toHaveTextContent(
      /^3 retardos en 90 días$/,
    );
    expect(first).toHaveTextContent('Venció hace 40 min');
    expect(first).toHaveTextContent('Escalada a ti');
    expect(within(first).getByRole('button', { name: APPROVE_LUPITA })).toBeVisible();
    expect(within(first).getByRole('button', { name: REJECT_LUPITA })).toBeVisible();

    const second = card(BETO);
    expect(second).toHaveTextContent('Miércoles 13/01/2027 · Agregar un registro');
    expect(second).toHaveTextContent(
      'Vigente: Sin registro (se agrega uno) → Propuesto: Entrada 09:00 (estimada)',
    );
    expect(second).toHaveTextContent('Corrige un periodo cerrado');
    expect(second).toHaveTextContent('Vence en 2 h 00 min');
    expect(second).not.toHaveTextContent('Escalada a ti');

    expect(card('Sin nombre · Corrección de registro')).toHaveTextContent(
      'Vence el 04/03/2099 a las 12:00',
    );
    expect(
      screen.getByRole('button', {
        name: 'Aprobar la corrección de una persona sin nombre del jueves 14/01/2027',
      }),
    ).toBeVisible();

    // Another type, and a card this web cannot read: a generic text and no actions.
    for (const name of ['Diego Mora · Otra solicitud', 'Elena Vega · Corrección de registro']) {
      expect(card(name)).toHaveTextContent('Esta web aún no muestra los datos de esta solicitud');
      expect(within(card(name)).queryByRole('button')).not.toBeInTheDocument();
    }
  });

  it('offers only the actions the API allows', async () => {
    renderInbox(manager, { steps: [step('s1', 'Lupita García', { allowedActions: ['Reject'] })] });

    expect(await screen.findByRole('button', { name: REJECT_LUPITA })).toBeVisible();
    expect(screen.queryByRole('button', { name: APPROVE_LUPITA })).not.toBeInTheDocument();
  });

  it('filters by type and by "Vencen hoy", each with the count it would show', async () => {
    const user = userEvent.setup();
    renderInbox(manager, { steps: [lupita, beto, carla, vacation] });
    const types = await screen.findByRole('group', { name: 'Filtrar por tipo' });

    expect(
      within(types)
        .getAllByRole('button')
        .map((button) => button.textContent),
    ).toEqual(['Todas 4', 'Correcciones 3', 'Otras 1']);
    expect(within(types).getByRole('button', { name: 'Todas 4' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    expect(screen.getByRole('button', { name: 'Vencen hoy 2' })).toHaveAttribute(
      'aria-pressed',
      'false',
    );

    await user.click(within(types).getByRole('button', { name: 'Otras 1' }));
    expect(screen.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual([
      'Diego Mora · Otra solicitud',
    ]);
    expect(screen.getByRole('button', { name: 'Vencen hoy 0' })).toBeVisible();

    await user.click(screen.getByRole('button', { name: 'Vencen hoy 0' }));
    expect(
      screen.getByRole('heading', { name: 'No hay solicitudes con estos filtros' }),
    ).toBeVisible();
    expect(
      within(types)
        .getAllByRole('button')
        .map((button) => button.textContent),
    ).toEqual(['Todas 2', 'Correcciones 2', 'Otras 0']);

    await user.click(within(types).getByRole('button', { name: 'Todas 2' }));
    expect(screen.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual([
      LUPITA,
      BETO,
    ]);
  });

  it('shows a step without a due time (a notice, NoticeOnly) as "Sin vencimiento", never overdue nor due today', async () => {
    const user = userEvent.setup();
    const notice = step('s6', 'Fernanda Soto', { dueAt: null });
    renderInbox(manager, { steps: [lupita, notice] });

    const last = await screen.findByRole('region', {
      name: 'Fernanda Soto · Corrección de registro',
    });
    expect(last).toHaveTextContent('Sin vencimiento');
    expect(last).not.toHaveTextContent(/Vence|Venció/);
    expect(within(last).getByText('Sin vencimiento')).not.toHaveClass('text-status-danger');
    expect(screen.getByRole('button', { name: 'Vencen hoy 1' })).toBeVisible();

    await user.click(screen.getByRole('button', { name: 'Vencen hoy 1' }));
    expect(screen.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual([
      LUPITA,
    ]);
  });

  it('says everything is up to date when nothing waits for a decision', async () => {
    renderInbox(manager, { steps: [] });

    expect(await screen.findByRole('heading', { name: 'Todo al día' })).toBeVisible();
    expect(screen.getByText('No tienes solicitudes pendientes.')).toBeVisible();
    expect(screen.queryByRole('group', { name: 'Filtrar por tipo' })).not.toBeInTheDocument();
  });

  it('is an entry of the menu for whoever decides approvals, and no page for anyone else', async () => {
    renderInbox(manager, {}, '/equipo');
    expect(await screen.findByRole('link', { name: 'Aprobaciones' })).toHaveAttribute(
      'href',
      '/aprobaciones',
    );

    cleanup();
    const { sent } = renderInbox(auditor);
    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Aprobaciones' })).not.toBeInTheDocument();
    expect(requests(sent, 'GET', INBOX)).toHaveLength(0);
  });

  it('asks to sign in again when the session of the inbox ended', async () => {
    renderInbox(manager, { inbox: () => problem(401, 'Unauthorized') });

    expect(await screen.findByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(screen.getByRole('button', { name: 'Volver a entrar' })).toBeVisible();
  });

  it('reads the inbox again from its error, with the focus on the title of the list', async () => {
    const user = userEvent.setup();
    renderInbox(manager, {
      steps: [lupita],
      inbox: (attempt) => (attempt === 1 ? problem(403, 'Forbidden') : undefined),
    });

    await user.click(await screen.findByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByRole('region', { name: LUPITA })).toBeVisible();
    expect(listHeading()).toHaveFocus();
  });
});

describe('UX-051, a decision from its card', () => {
  it('approves with one tap, If-Match and its Idempotency-Key, says so, and moves the focus to the next card', async () => {
    const user = userEvent.setup();
    const { sent } = renderInbox(manager, { steps: [lupita, beto] });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Aprobada: la corrección de Lupita García del jueves 14/01/2027.',
      );
    });
    expect(screen.queryByRole('region', { name: LUPITA })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(cardHeading(BETO)).toHaveFocus();
    });
    const [request] = decisions(sent);
    expect(request?.path).toBe('/api/v1/approvals/s1/approve');
    expect(request?.headers.get('If-Match')).toBe(lupita.etag);
    expect(request?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(request?.body).toEqual({ comment: null, changes: null });
    await waitFor(() => {
      expect(requests(sent, 'GET', INBOX)).toHaveLength(2);
    });
  });

  it('takes the card out at once, without waiting for the inbox read again', async () => {
    const user = userEvent.setup();
    renderInbox(manager, {
      steps: [lupita, beto],
      inbox: (attempt) => (attempt === 2 ? problem(403, 'Forbidden') : undefined),
    });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    // The inbox read again failed, so only the page can take the card out.
    expect(await screen.findByRole('button', { name: 'Reintentar' })).toBeVisible();
    expect(screen.queryByRole('region', { name: LUPITA })).not.toBeInTheDocument();
    expect(card(BETO)).toBeVisible();
  });

  it('rejects with its mandatory comment, trimmed, and moves the focus to the title of the list when no card is left', async () => {
    const user = userEvent.setup();
    const { sent } = renderInbox(manager, { steps: [lupita] });

    await user.click(await screen.findByRole('button', { name: REJECT_LUPITA }));
    const dialog = await screen.findByRole('dialog', { name: REJECT_LUPITA });
    expect(dialog).toHaveTextContent('La corrección no se aplica y el registro queda como está.');
    expect(within(dialog).getByRole('button', { name: 'Rechazar' })).toBeDisabled();
    await user.type(within(dialog).getByRole('textbox', { name: /Comentario/ }), '  Sí llegó  ');
    await user.click(within(dialog).getByRole('button', { name: 'Rechazar' }));

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Rechazada: la corrección de Lupita García del jueves 14/01/2027.',
      );
    });
    await waitFor(() => {
      expect(listHeading()).toHaveFocus();
    });
    const [request] = decisions(sent);
    expect(request?.path).toBe('/api/v1/approvals/s1/reject');
    expect(request?.headers.get('If-Match')).toBe(lupita.etag);
    expect(request?.body).toEqual({ comment: 'Sí llegó' });
    expect(await screen.findByRole('heading', { name: 'Todo al día' })).toBeVisible();
  });

  it.each([
    [
      'its answer was lost',
      LOST,
      'No sabemos si se registró tu decisión porque se perdió la respuesta. Intenta de nuevo: no se registrará dos veces.',
    ],
    [
      'its first request is still running',
      sameKeyRunning,
      'Tu decisión se sigue registrando. Intenta de nuevo en unos segundos.',
    ],
  ] as const)(
    'sends it again with the same key when %s, and the next decision takes a new key',
    async (_case, first, says) => {
      const user = userEvent.setup();
      const { sent } = renderInbox(manager, {
        steps: [lupita, beto],
        decide: (attempt) => (attempt === 1 ? first : undefined),
      });

      await rejectLupita(user, 'No hubo salida');
      const alert = await screen.findByRole('alert');
      expect(alert).toHaveTextContent(says);
      await user.click(within(alert).getByRole('button', { name: 'Intentar de nuevo' }));

      await waitFor(() => {
        expect(result()).toHaveTextContent('Rechazada: la corrección de Lupita García');
      });
      await waitFor(() => {
        expect(cardHeading(BETO)).toHaveFocus();
      });
      await user.click(
        screen.getByRole('button', {
          name: 'Aprobar la corrección de Beto Ruiz del miércoles 13/01/2027',
        }),
      );
      await waitFor(() => {
        expect(decisions(sent)).toHaveLength(3);
      });
      const [once, again, next] = decisions(sent).map((request) =>
        request.headers.get('Idempotency-Key'),
      );
      expect(again).toBe(once);
      expect(decisions(sent)[1]?.body).toEqual({ comment: 'No hubo salida' });
      expect(next).not.toBe(once);
    },
  );

  it.each([
    [
      '409 RequestAlreadyResolved',
      problem(409, 'RequestAlreadyResolved'),
      'Esta solicitud ya se resolvió o se canceló. La bandeja está actualizada.',
      true,
    ],
    [
      '404',
      problem(404, 'NotFound'),
      'Esta solicitud ya no está en tu bandeja: se canceló o quedó fuera de tu alcance.',
      true,
    ],
    [
      '412',
      problem(412, 'PreconditionFailed'),
      'La solicitud cambió mientras la veías. La bandeja está actualizada: revísala y vuelve a decidir.',
      false,
    ],
    [
      '403 ConflictOfInterest',
      problem(403, 'ConflictOfInterest'),
      'No puedes decidir una solicitud sobre tu propio registro.',
      false,
    ],
    [
      '403 Forbidden',
      problem(403, 'Forbidden'),
      'No tienes permiso para decidir esta solicitud.',
      false,
    ],
    [
      '422 with its detail',
      problem(422, 'BusinessRuleViolated', 'La persona ya no tiene relación laboral ese día.'),
      'La persona ya no tiene relación laboral ese día.',
      false,
    ],
    [
      '422 IdempotencyKeyReused',
      problem(422, 'IdempotencyKeyReused'),
      'No se pudo registrar la decisión.Código: 7F3K-2QXA',
      false,
    ],
  ] as const)(
    'says why a %s decided nothing, offers no retry, and the next attempt takes a new key',
    async (_case, answer, says, leaves) => {
      const user = userEvent.setup();
      const { sent } = renderInbox(manager, {
        steps: [lupita, beto],
        decide: (attempt) => (attempt === 1 ? answer : undefined),
      });

      await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

      expect(await screen.findByRole('alert')).toHaveTextContent(says);
      expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
      if (leaves) {
        expect(screen.queryByRole('region', { name: LUPITA })).not.toBeInTheDocument();
        await waitFor(() => {
          expect(cardHeading(BETO)).toHaveFocus();
        });
        await user.click(
          screen.getByRole('button', {
            name: 'Aprobar la corrección de Beto Ruiz del miércoles 13/01/2027',
          }),
        );
      } else {
        await user.click(screen.getByRole('button', { name: APPROVE_LUPITA }));
      }

      await waitFor(() => {
        expect(decisions(sent)).toHaveLength(2);
      });
      const [once, next] = decisions(sent).map((request) => request.headers.get('Idempotency-Key'));
      expect(next).not.toBe(once);
    },
  );

  it('keeps the focus on its card when the retry is refused, since the alert and its button go away', async () => {
    const user = userEvent.setup();
    renderInbox(manager, {
      steps: [lupita, beto],
      decide: (attempt) => (attempt === 1 ? LOST : problem(412, 'PreconditionFailed')),
    });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));
    await user.click(await screen.findByRole('button', { name: 'Intentar de nuevo' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('La solicitud cambió');
    expect(cardHeading(LUPITA)).toHaveFocus();
  });

  it('reads the inbox again after a refusal that may have changed it', async () => {
    const { sent } = renderInbox(manager, {
      steps: [lupita],
      decide: () => problem(412, 'PreconditionFailed'),
    });

    await userEvent.setup().click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    await screen.findByRole('alert');
    await waitFor(() => {
      expect(requests(sent, 'GET', INBOX)).toHaveLength(2);
    });
  });

  it('says it had been decided already when its answer was lost, and the card leaves', async () => {
    const user = userEvent.setup();
    const { sent } = renderInbox(manager, { steps: [lupita, beto], decide: () => sameKeyApplied });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Tu decisión ya se había registrado. La bandeja está actualizada.',
      );
    });
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.queryByRole('region', { name: LUPITA })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(requests(sent, 'GET', INBOX)).toHaveLength(2);
    });
  });

  it('asks to sign in again when the session ended, and offers no retry', async () => {
    const user = userEvent.setup();
    renderInbox(manager, { steps: [lupita], decide: () => problem(401, 'Unauthorized') });

    await user.click(await screen.findByRole('button', { name: APPROVE_LUPITA }));

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Intentar de nuevo' })).not.toBeInTheDocument();
    expect(card(LUPITA)).toBeVisible();
    // An approval has nothing written to keep.
    expect(drafted()).toBeNull();
  });

  it('keeps the comment of a rejection refused because the session ended for the way to the sign-in, and says so', async () => {
    const user = userEvent.setup();
    renderInbox(manager, { steps: [lupita], decide: () => problem(401, 'Unauthorized') });

    await rejectLupita(user, '  Sí llegó  ');

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(alert).toHaveTextContent(
      'Guardamos tu comentario solo en esta pestaña del navegador, por 15 minutos: al volver lo verás para rechazar la solicitud.',
    );
    expect(drafted()).toEqual({ stepId: 's1', comment: 'Sí llegó' });
    expect(card(LUPITA)).toBeVisible();
  });

  it('opens "Rechazar" again with the comment kept before signing in again, still unsent, and forgets the draft', async () => {
    const user = userEvent.setup();
    saveDraft(ME, 'approval.reject', { stepId: 's2', comment: 'Sí llegó' });
    const { sent } = renderInbox(manager, { steps: [lupita, beto] });

    const dialog = await screen.findByRole('dialog', { name: REJECT_BETO });
    expect(dialog).toHaveTextContent(
      'Recuperamos el comentario que escribiste antes de volver a entrar. Todavía no se envía.',
    );
    expect(within(dialog).getByRole('textbox', { name: /Comentario/ })).toHaveValue('Sí llegó');
    // Read once: the draft is out of the browser, and nothing was sent.
    expect(window.sessionStorage.length).toBe(0);
    expect(decisions(sent)).toHaveLength(0);

    await user.click(within(dialog).getByRole('button', { name: 'Rechazar' }));
    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Rechazada: la corrección de Beto Ruiz del miércoles 13/01/2027.',
      );
    });
    const [request] = decisions(sent);
    expect(request?.path).toBe('/api/v1/approvals/s2/reject');
    expect(request?.body).toEqual({ comment: 'Sí llegó' });
  });

  it.each([
    ['is no longer in the inbox', 's9', lupita],
    [
      'can no longer be rejected',
      's1',
      step('s1', 'Lupita García', { allowedActions: ['Approve'] }),
    ],
  ] as const)(
    'forgets without showing it a kept rejection whose step %s',
    async (_case, stepId, shown) => {
      saveDraft(ME, 'approval.reject', { stepId, comment: 'Sí llegó' });
      renderInbox(manager, { steps: [shown] });

      expect(await screen.findByRole('button', { name: APPROVE_LUPITA })).toBeVisible();
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
      expect(window.sessionStorage.length).toBe(0);
    },
  );
});
