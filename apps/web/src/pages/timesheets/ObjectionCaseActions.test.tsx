import type { ObjectionCaseDetail, ObjectionCaseSummary } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

const ME = '0190a000-0000-7000-8000-000000000009';
const OTHER = '0190a000-0000-7000-8000-000000000077';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const CASE = 'case-1';
const PATH = `/asistencia/casos-objecion/${CASE}`;

// PermissionMatrix: HR reads and manages the summaries over others.
const hr = {
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['HrGeneralist'],
  permissions: [],
  permissionsOverOthers: ['Timesheet.View', 'Timesheet.Manage'],
};

const summary = (overrides: Partial<ObjectionCaseSummary> = {}): ObjectionCaseSummary => ({
  objectionCaseId: CASE,
  timesheetId: 'ts-1',
  employee: { employeeId: 'emp-beto', displayName: 'Beto Ruiz' },
  weekStart: '2026-12-07',
  objectedDates: ['2026-12-08'],
  status: 'Open',
  assignedTo: null,
  openedAt: '2026-12-14T06:00:00.000Z',
  resolvedAt: null,
  resolutionCode: null,
  ...overrides,
});

const detailOf = (overrides: Partial<ObjectionCaseSummary> = {}): ObjectionCaseDetail => ({
  case: summary(overrides),
  timesheet: {
    timesheetId: 'ts-1',
    version: 1,
    status: 'Objected',
    contentSha256: 'abc',
    supersededById: null,
  },
  history: [],
  historyComplete: true,
});

const problem = (status: number, code: string) => ({
  status,
  body: { status, code, traceId: TRACE },
});

const transition = (status: string, resolutionCode: string | null = null) => ({
  status: 200,
  body: {
    objectionCaseId: CASE,
    eventId: 'ev-9',
    fromStatus: 'Open',
    status,
    recordedAt: '2026-12-15T16:00:00.000Z',
    resolutionCode,
  },
});

interface Reply {
  status: number;
  body?: unknown;
}

interface Sent {
  method: string;
  path: string;
  key: string | null;
  body: unknown;
}

interface Api {
  /** The detail of the case, read again after each transition. */
  detail: () => Reply;
  assign?: () => Reply;
  resolve?: () => Reply;
}

function renderCase(api: Api) {
  const sent: Sent[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit = {}) => {
    const parsed = new URL(url, 'https://web.test');
    const method = init.method ?? 'GET';
    sent.push({
      method,
      path: parsed.pathname,
      key: new Headers(init.headers).get('Idempotency-Key'),
      body: typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null,
    });
    const reply = ({ status, body }: Reply) =>
      Promise.resolve(
        new Response(body === undefined ? null : JSON.stringify(body), {
          status,
          headers:
            body === undefined
              ? {}
              : { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' },
        }),
      );
    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: hr });
    }

    if (parsed.pathname === `/api/v1/timesheet-objection-cases/${CASE}` && method === 'GET') {
      return reply(api.detail());
    }

    if (parsed.pathname === `/api/v1/timesheet-objection-cases/${CASE}/assign` && api.assign) {
      return reply(api.assign());
    }

    if (parsed.pathname === `/api/v1/timesheet-objection-cases/${CASE}/resolve` && api.resolve) {
      return reply(api.resolve());
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [PATH] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return sent;
}

const posts = (sent: Sent[]) => sent.filter((each) => each.method === 'POST');
const reads = (sent: Sent[]) =>
  sent.filter((each) => each.method === 'GET' && each.path.endsWith(`/${CASE}`)).length;

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('taking and closing a case of objection (BLK-F1-028 part 28g-2b-2b)', () => {
  it('takes an open case with its Idempotency-Key and shows the case as the API reads it again', async () => {
    let current = detailOf();
    const sent = renderCase({
      detail: () => ({ status: 200, body: current }),
      assign: () => {
        current = detailOf({
          status: 'InProgress',
          assignedTo: { userId: ME, displayName: 'Hilda Paz' },
        });
        return transition('InProgress');
      },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));

    expect(await screen.findByText('Tomaste el caso.')).toBeVisible();
    expect(await screen.findByText('Tú lo atiendes.')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Tomar el caso' })).toBeNull();
    const [post] = posts(sent);
    expect(post?.path).toBe(`/api/v1/timesheet-objection-cases/${CASE}/assign`);
    expect(post?.key).toMatch(UUID);
    expect(reads(sent)).toBe(2);
  });

  it('offers to take over a case someone else took, and closes it with the explanation, NoChangeNeeded and its key', async () => {
    let current = detailOf({
      status: 'InProgress',
      assignedTo: { userId: OTHER, displayName: 'Iván Sol' },
    });
    const sent = renderCase({
      detail: () => ({ status: 200, body: current }),
      resolve: () => {
        current = detailOf({
          status: 'Resolved',
          assignedTo: { userId: OTHER, displayName: 'Iván Sol' },
          resolvedAt: '2026-12-16T18:00:00.000Z',
          resolutionCode: 'NoChangeNeeded',
        });
        return transition('Resolved', 'NoChangeNeeded');
      },
    });

    expect(
      await screen.findByText('Otra persona de RH lo atiende. Si lo tomas, pasa a ti.'),
    ).toBeVisible();
    expect(screen.getByRole('button', { name: 'Tomar el caso' })).toBeVisible();
    await userEvent.type(
      screen.getByRole('textbox', { name: 'Explicación para el trabajador' }),
      'Los marcajes coinciden con la bitácora.',
    );
    await userEvent.click(
      screen.getByRole('button', { name: 'Cerrar sin cambios en el registro' }),
    );

    expect(await screen.findByText('Cerraste el caso.')).toBeVisible();
    expect(screen.queryByRole('textbox')).toBeNull();
    const [post] = posts(sent);
    expect(post?.path).toBe(`/api/v1/timesheet-objection-cases/${CASE}/resolve`);
    expect(post?.key).toMatch(UUID);
    expect(post?.body).toEqual({
      resolutionCode: 'NoChangeNeeded',
      explanation: 'Los marcajes coinciden con la bitácora.',
    });
  });

  it('does not send a close without an explanation, and offers no close before the case is taken', async () => {
    const sent = renderCase({
      detail: () => ({
        status: 200,
        body: detailOf({
          status: 'InProgress',
          assignedTo: { userId: ME, displayName: 'Hilda Paz' },
        }),
      }),
      resolve: () => transition('Resolved', 'NoChangeNeeded'),
    });

    await userEvent.type(
      await screen.findByRole('textbox', { name: 'Explicación para el trabajador' }),
      '   ',
    );
    await userEvent.click(
      screen.getByRole('button', { name: 'Cerrar sin cambios en el registro' }),
    );

    expect(screen.getByText('Escribe la explicación antes de cerrar el caso.')).toBeVisible();
    expect(screen.getByRole('textbox', { name: 'Explicación para el trabajador' })).toHaveAttribute(
      'aria-invalid',
      'true',
    );
    expect(posts(sent)).toEqual([]);
  });

  it('says that nobody acts on the case of their own objection (403 ConflictOfInterest), keeping the case', async () => {
    renderCase({
      detail: () => ({ status: 200, body: detailOf() }),
      assign: () => problem(403, 'ConflictOfInterest'),
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));

    expect(
      await screen.findByText('No puedes tomar ni cerrar el caso de tu propia objeción.'),
    ).toBeVisible();
    expect(
      screen.getByRole('heading', { level: 1, name: 'Caso de objeción de Beto Ruiz' }),
    ).toBeVisible();
  });

  it('says that the case changed (409 InvalidStateTransition) and shows it as the API reads it again', async () => {
    let current = detailOf();
    renderCase({
      detail: () => ({ status: 200, body: current }),
      assign: () => {
        current = detailOf({
          status: 'Resolved',
          resolvedAt: '2026-12-16T18:00:00.000Z',
          resolutionCode: 'NoChangeNeeded',
        });
        return problem(409, 'InvalidStateTransition');
      },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));

    expect(await screen.findByText('Resuelto')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Tomar el caso' })).toBeNull();
  });

  it('asks to try again when another change of the week was running (409 TimesheetBusy)', async () => {
    renderCase({
      detail: () => ({ status: 200, body: detailOf() }),
      assign: () => problem(409, 'TimesheetBusy'),
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));

    expect(
      await screen.findByText(
        'Otro cambio de esta semana del trabajador estaba en curso. Intenta de nuevo.',
      ),
    ).toBeVisible();
    expect(screen.getByRole('button', { name: 'Tomar el caso' })).toBeEnabled();
  });

  it.each([
    [403, 'Forbidden', 'No tienes acceso a esta sección. Si crees que es un error, habla con RH.'],
    [404, 'NotFound', 'No encontramos ese caso a tu alcance.'],
  ] as const)(
    'hides the case at once when the API refuses the person (%i), without its worker or its history',
    async (status, code, text) => {
      renderCase({
        detail: () => ({ status: 200, body: detailOf() }),
        assign: () => problem(status, code),
      });

      await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));

      expect(await screen.findByText(text)).toBeVisible();
      expect(
        screen.queryByRole('heading', { level: 1, name: 'Caso de objeción de Beto Ruiz' }),
      ).toBeNull();
      expect(screen.queryByRole('button', { name: 'Tomar el caso' })).toBeNull();
    },
  );

  it('keeps the key when an answer is lost, so asking again cannot take the case twice', async () => {
    let calls = 0;
    const sent = renderCase({
      detail: () => ({ status: 200, body: detailOf() }),
      assign: () => {
        calls += 1;
        return calls === 1 ? problem(502, 'BadGateway') : transition('InProgress');
      },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    expect(await screen.findByText(/^No supimos si se guardó\./)).toBeVisible();
    await userEvent.click(screen.getByRole('button', { name: 'Tomar el caso' }));
    await screen.findByText('Tomaste el caso.');

    const [first, second] = posts(sent);
    expect(first?.key).toMatch(UUID);
    expect(second?.key).toBe(first?.key);
  });
});
