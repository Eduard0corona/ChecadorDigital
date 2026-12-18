import type { ApprovalInboxItem } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { cleanup, render, screen, within } from '@testing-library/react';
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

/**
 * The app at a path against a fake API of the approvals: the inbox answers what `inbox` says for its attempt, or by pages of `pageSize` (the cursor is
 * the index of the next step).
 */
function renderInbox(
  session: ReturnType<typeof tenantSession>,
  api: {
    steps?: ApprovalInboxItem[];
    pageSize?: number;
    inbox?: (attempt: number) => Reply | undefined;
  } = {},
  path = '/aprobaciones',
) {
  const sent: Sent[] = [];
  const stored = [...(api.steps ?? [])];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const headers = new Headers(init.headers);
    sent.push({ method, path: parsed.pathname, search: parsed.searchParams, headers });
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

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const card = (name: string) => screen.getByRole('region', { name });
const listHeading = () =>
  screen.getByRole('heading', { level: 2, name: 'Solicitudes por decidir' });

const LUPITA = 'Lupita García · Corrección de registro';
const BETO = 'Beto Ruiz · Corrección de registro';

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-051, the approvals inbox', () => {
  it('shows each step of every page as a card in the order of the API, with its datum, context and urgency', async () => {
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

    expect(screen.getByText(/^Por ahora esta bandeja solo muestra las solicitudes/)).toBeVisible();
    const first = card(LUPITA);
    expect(first).toHaveTextContent('Jueves 14/01/2027 · Cambiar la hora');
    expect(first).toHaveTextContent('Vigente: Salida 18:05 → Propuesto: Salida 18:00 (estimada)');
    expect(first).toHaveTextContent('Motivo: Se le olvidó registrar');
    expect(within(first).getByRole('list', { name: 'Contexto' })).toHaveTextContent(
      /^3 retardos en 90 días$/,
    );
    expect(first).toHaveTextContent('Venció hace 40 min');
    expect(first).toHaveTextContent('Escalada a ti');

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

    // Another type, and a card this web cannot read: a generic text.
    for (const name of ['Diego Mora · Otra solicitud', 'Elena Vega · Corrección de registro']) {
      expect(card(name)).toHaveTextContent('Esta web aún no muestra los datos de esta solicitud');
    }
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
