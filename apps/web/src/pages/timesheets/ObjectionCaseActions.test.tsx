import type { ObjectionCaseDetail, ObjectionCaseSummary } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { act, fireEvent, render, screen } from '@testing-library/react';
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
  headers?: Record<string, string>;
}

type Answer = Reply | Promise<Reply>;

interface Sent {
  method: string;
  path: string;
  key: string | null;
  body: unknown;
}

interface Api {
  /** The detail of a case, read again after each transition. */
  detail: (caseId: string) => Answer;
  assign?: (caseId: string) => Answer;
  resolve?: (caseId: string) => Answer;
  /** The list of the cases, for the inbox. */
  list?: () => Answer;
}

function renderCase(api: Api, path = PATH) {
  const sent: Sent[] = [];
  vi.stubGlobal('fetch', async (url: string, init: RequestInit = {}) => {
    const parsed = new URL(url, 'https://web.test');
    const method = init.method ?? 'GET';
    sent.push({
      method,
      path: parsed.pathname,
      key: new Headers(init.headers).get('Idempotency-Key'),
      body: typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null,
    });
    const reply = async (answer: Answer) => {
      const { status, body, headers = {} } = await answer;
      return new Response(body === undefined ? null : JSON.stringify(body), {
        status,
        headers: {
          ...headers,
          ...(body === undefined
            ? {}
            : { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' }),
        },
      });
    };
    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: hr });
    }

    if (parsed.pathname === '/api/v1/timesheet-objection-cases') {
      return reply(api.list?.() ?? { status: 200, body: { items: [], nextCursor: null } });
    }

    const match = /^\/api\/v1\/timesheet-objection-cases\/([^/]+)(\/(assign|resolve))?$/.exec(
      parsed.pathname,
    );
    const id = decodeURIComponent(match?.[1] ?? '');
    if (match !== null && match[3] === undefined && method === 'GET') {
      return reply(api.detail(id));
    }

    if (match?.[3] === 'assign' && api.assign) {
      return reply(api.assign(id));
    }

    if (match?.[3] === 'resolve' && api.resolve) {
      return reply(api.resolve(id));
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

/** A reply the test lets go when it wants: a request held in flight. */
function held(): { promise: Promise<Reply>; release: (reply: Reply) => void } {
  let release: (reply: Reply) => void = () => undefined;
  const promise = new Promise<Reply>((resolve) => {
    release = resolve;
  });
  return { promise, release };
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
    const { sent } = renderCase({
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
    const { sent } = renderCase({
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
    const { sent } = renderCase({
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

  it('says that nobody acts on the case of their own objection (403 ConflictOfInterest), keeping the case while a new read allows it', async () => {
    const { sent } = renderCase({
      detail: () => ({ status: 200, body: detailOf() }),
      assign: () => problem(403, 'ConflictOfInterest'),
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));

    expect(
      await screen.findByText('No puedes tomar ni cerrar el caso de tu propia objeción.'),
    ).toBeVisible();
    // The case stays only because the read after the refusal still allows it.
    await vi.waitFor(() => {
      expect(reads(sent)).toBe(2);
    });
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
    // A new evaluation is offered once the read after the refusal arrives.
    await vi.waitFor(() => {
      expect(screen.getByRole('button', { name: 'Tomar el caso' })).toBeEnabled();
    });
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

  it('keeps one intent per case: a double click, Enter and the other action while a request is in flight send one POST', async () => {
    const assign = held();
    const { sent } = renderCase({
      detail: () => ({
        status: 200,
        body: detailOf({
          status: 'InProgress',
          assignedTo: { userId: OTHER, displayName: 'Iván Sol' },
        }),
      }),
      assign: () => assign.promise,
      resolve: () => transition('Resolved', 'NoChangeNeeded'),
    });

    const take = await screen.findByRole('button', { name: 'Tomar el caso' });
    const textbox = screen.getByRole('textbox', { name: 'Explicación para el trabajador' });
    await userEvent.type(textbox, 'Sin cambios.');
    await userEvent.dblClick(take);
    await userEvent.type(textbox, '{Enter}');
    const form = textbox.closest('form');
    if (form === null) {
      throw new Error('No form.');
    }

    fireEvent.submit(form);

    expect(posts(sent)).toHaveLength(1);
    expect(take).toBeDisabled();
    expect(textbox).toHaveAttribute('readonly');
    assign.release(transition('InProgress'));
    expect(await screen.findByText('Tomaste el caso.')).toBeVisible();
    expect(posts(sent)).toHaveLength(1);
  });

  it('keeps the same intent after a lost answer (502) and a read that still shows the case open: sending again repeats its text and key', async () => {
    let calls = 0;
    const { sent } = renderCase({
      detail: () => ({
        status: 200,
        body: detailOf({
          status: 'InProgress',
          assignedTo: { userId: ME, displayName: 'Hilda Paz' },
        }),
      }),
      resolve: () => {
        calls += 1;
        return calls === 1 ? problem(502, 'BadGateway') : transition('Resolved', 'NoChangeNeeded');
      },
    });

    const textbox = await screen.findByRole('textbox', { name: 'Explicación para el trabajador' });
    await userEvent.type(textbox, 'Coincide con la bitácora.');
    await userEvent.click(
      screen.getByRole('button', { name: 'Cerrar sin cambios en el registro' }),
    );

    expect(
      await screen.findByText(/^No supimos si tu (solicitud|cierre) se guardó\./),
    ).toBeVisible();
    // The read after the lost answer still shows the case open: that proves nothing, so the intent stays and nothing else can start.
    await vi.waitFor(() => {
      expect(reads(sent)).toBe(2);
    });
    expect(textbox).toHaveAttribute('readonly');
    expect(textbox).toHaveValue('Coincide con la bitácora.');
    expect(
      screen.getByRole('button', { name: 'Cerrar sin cambios en el registro' }),
    ).toBeDisabled();
    await userEvent.click(
      screen.getByRole('button', { name: 'Enviar otra vez la misma solicitud' }),
    );
    expect(await screen.findByText('Cerraste el caso.')).toBeVisible();

    const [first, second] = posts(sent);
    expect(first?.key).toMatch(UUID);
    expect(second?.key).toBe(first?.key);
    expect(second?.body).toEqual(first?.body);
  });

  it('offers nothing after a resend that went through until a read newer than the one shown after the lost answer', async () => {
    let calls = 0;
    let reads = 0;
    const { sent } = renderCase({
      detail: () => {
        reads += 1;
        return reads <= 2 ? { status: 200, body: detailOf() } : problem(503, 'Unavailable');
      },
      assign: () => {
        calls += 1;
        return calls === 1 ? problem(502, 'BadGateway') : transition('InProgress');
      },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    await screen.findByText(/^No supimos si tu (solicitud|cierre) se guardó\./);
    await vi.waitFor(() => {
      expect(reads).toBe(2);
    });
    await userEvent.click(
      screen.getByRole('button', { name: 'Enviar otra vez la misma solicitud' }),
    );

    expect(await screen.findByText('Tomaste el caso.')).toBeVisible();
    // The read after the resend failed: the case still shows Open from the read after the lost answer, and nothing is offered from it.
    expect(screen.getByRole('button', { name: 'Tomar el caso' })).toBeDisabled();
    await userEvent.click(screen.getByRole('button', { name: 'Tomar el caso' }));
    expect(posts(sent)).toHaveLength(2);
  });

  it('offers nothing after a transition from a read that was in flight before it and arrived before its answer', async () => {
    let reads = 0;
    const slowRead = held();
    const assign = held();
    const { sent, router } = renderCase({
      detail: () => {
        reads += 1;
        // The second read (on coming back to the case kept in the cache) is held; the read after the answer fails.
        return reads === 2
          ? slowRead.promise
          : reads === 1
            ? { status: 200, body: detailOf() }
            : problem(503, 'Unavailable');
      },
      assign: () => assign.promise,
    });

    await screen.findByRole('button', { name: 'Tomar el caso' });
    await act(() => router.navigate('/asistencia/casos-objecion'));
    await screen.findByRole('heading', { level: 1, name: 'Casos de objeción' });
    await act(() => router.navigate(PATH));
    await vi.waitFor(() => {
      expect(reads).toBe(2);
    });
    await userEvent.click(screen.getByRole('button', { name: 'Tomar el caso' }));
    // The read in flight answers before the take: it still shows the case Open, from before the transition.
    await act(async () => {
      slowRead.release({ status: 200, body: detailOf() });
      await Promise.resolve();
    });
    assign.release(transition('InProgress'));

    expect(await screen.findByText('Tomaste el caso.')).toBeVisible();
    await vi.waitFor(() => {
      expect(reads).toBe(3);
    });
    expect(screen.getByRole('button', { name: 'Tomar el caso' })).toBeDisabled();
    await userEvent.click(screen.getByRole('button', { name: 'Tomar el caso' }));
    expect(posts(sent)).toHaveLength(1);
  });

  it('offers the actions again on a newer read after the query of the case was reset by a refusal on another case', async () => {
    let caseB = detailOf({
      objectionCaseId: 'case-b',
      employee: { employeeId: 'emp-ana', displayName: 'Ana Gil' },
    });
    const { sent, router } = renderCase(
      {
        detail: (id) => ({ status: 200, body: id === 'case-b' ? caseB : detailOf() }),
        assign: (id) => {
          if (id === 'case-b') {
            caseB = detailOf({
              objectionCaseId: 'case-b',
              employee: { employeeId: 'emp-ana', displayName: 'Ana Gil' },
              status: 'InProgress',
              assignedTo: { userId: ME, displayName: 'Hilda Paz' },
            });
            return transition('InProgress');
          }

          return problem(403, 'Forbidden');
        },
      },
      '/asistencia/casos-objecion/case-b',
    );

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    await screen.findByText('Tú lo atiendes.');
    await act(() => router.navigate(PATH));
    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    await screen.findByText(
      'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
    );
    await act(() => router.navigate('/asistencia/casos-objecion/case-b'));

    expect(await screen.findByText('Tú lo atiendes.')).toBeVisible();
    await vi.waitFor(() => {
      expect(
        screen.getByRole('button', { name: 'Cerrar sin cambios en el registro' }),
      ).toBeEnabled();
    });
    expect(
      screen.queryByText('Leyendo el caso como quedó antes de ofrecerte otra acción.'),
    ).toBeNull();
    expect(posts(sent)).toHaveLength(2);
  });

  it('forgets an open intent when a read is refused, and back with access shows only that a request was not confirmed, sending nothing again', async () => {
    let denied = false;
    const { sent, router } = renderCase({
      detail: () => (denied ? problem(403, 'Forbidden') : { status: 200, body: detailOf() }),
      assign: () => problem(502, 'BadGateway'),
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    await screen.findByText(/^No supimos si tu (solicitud|cierre) se guardó\./);
    denied = true;
    await act(() => router.navigate('/asistencia/casos-objecion'));
    await screen.findByRole('heading', { level: 1, name: 'Casos de objeción' });
    await act(() => router.navigate(PATH));
    expect(
      await screen.findByText(
        'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
      ),
    ).toBeVisible();

    denied = false;
    await act(() => router.navigate('/asistencia/casos-objecion'));
    await screen.findByRole('heading', { level: 1, name: 'Casos de objeción' });
    await act(() => router.navigate(PATH));

    expect(
      await screen.findByText(/^Una solicitud anterior sobre este caso quedó sin confirmar/),
    ).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Enviar otra vez la misma solicitud' })).toBeNull();
    await vi.waitFor(() => {
      expect(screen.getByRole('button', { name: 'Tomar el caso' })).toBeEnabled();
    });
    expect(posts(sent)).toHaveLength(1);
  });

  it('writes nothing for a take answered after a refusal of the list forgot the cases', async () => {
    const assign = held();
    let listDenied = false;
    const { sent, router } = renderCase({
      detail: () => ({ status: 200, body: detailOf() }),
      list: () =>
        listDenied
          ? problem(403, 'Forbidden')
          : { status: 200, body: { items: [summary()], nextCursor: null } },
      assign: () => assign.promise,
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    listDenied = true;
    await act(() => router.navigate('/asistencia/casos-objecion'));
    await screen.findByText(
      'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
    );
    assign.release(transition('InProgress'));
    listDenied = false;
    await act(() => router.navigate(PATH));

    expect(
      await screen.findByText(/^Una solicitud anterior sobre este caso quedó sin confirmar/),
    ).toBeVisible();
    expect(screen.queryByText('Tomaste el caso.')).toBeNull();
    expect(posts(sent)).toHaveLength(1);
  });

  it('keeps the explanation being written for B when a late refusal of A resets the reads of the cases', async () => {
    const assignA = held();
    const rereadB = held();
    let readsB = 0;
    const caseB = detailOf({
      objectionCaseId: 'case-b',
      employee: { employeeId: 'emp-ana', displayName: 'Ana Gil' },
      status: 'InProgress',
      assignedTo: { userId: ME, displayName: 'Hilda Paz' },
    });
    const { router } = renderCase({
      detail: (id) => {
        if (id !== 'case-b') {
          return { status: 200, body: detailOf() };
        }

        readsB += 1;
        // The read of B after the reset is held, so its panel is gone (loading) until it answers.
        return readsB === 1 ? { status: 200, body: caseB } : rereadB.promise;
      },
      assign: () => assignA.promise,
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    await act(() => router.navigate('/asistencia/casos-objecion/case-b'));
    await userEvent.type(
      await screen.findByRole('textbox', { name: 'Explicación para el trabajador' }),
      'Explicación a medias.',
    );
    assignA.release(problem(404, 'NotFound'));
    await vi.waitFor(() => {
      expect(screen.queryByRole('textbox', { name: 'Explicación para el trabajador' })).toBeNull();
    });
    rereadB.release({ status: 200, body: caseB });

    // B reads again and its panel comes back with the text as it was left.
    expect(
      await screen.findByRole('textbox', { name: 'Explicación para el trabajador' }),
    ).toHaveValue('Explicación a medias.');
    expect(
      screen.getByRole('heading', { level: 1, name: 'Caso de objeción de Ana Gil' }),
    ).toBeVisible();
  });

  it('works the same with the id of the case in capitals in the address, as the API answers it in lower case', async () => {
    let current = detailOf();
    const { sent } = renderCase(
      {
        detail: () => ({ status: 200, body: current }),
        assign: () => {
          current = detailOf({
            status: 'InProgress',
            assignedTo: { userId: ME, displayName: 'Hilda Paz' },
          });
          return transition('InProgress');
        },
      },
      `/asistencia/casos-objecion/${CASE.toUpperCase()}`,
    );

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));

    expect(await screen.findByText('Tú lo atiendes.')).toBeVisible();
    await vi.waitFor(() => {
      expect(
        screen.getByRole('button', { name: 'Cerrar sin cambios en el registro' }),
      ).toBeEnabled();
    });
    expect(posts(sent)[0]?.path).toBe(`/api/v1/timesheet-objection-cases/${CASE}/assign`);
  });

  it('keeps the explanation after a close the API refused for now (409 TimesheetBusy), even after leaving the case and coming back', async () => {
    const { router } = renderCase({
      detail: () => ({
        status: 200,
        body: detailOf({
          status: 'InProgress',
          assignedTo: { userId: ME, displayName: 'Hilda Paz' },
        }),
      }),
      resolve: () => problem(409, 'TimesheetBusy'),
    });

    await userEvent.type(
      await screen.findByRole('textbox', { name: 'Explicación para el trabajador' }),
      'Coincide con la bitácora.',
    );
    await userEvent.click(
      screen.getByRole('button', { name: 'Cerrar sin cambios en el registro' }),
    );
    await screen.findByText(
      'Otro cambio de esta semana del trabajador estaba en curso. Intenta de nuevo.',
    );
    await act(() => router.navigate('/asistencia/casos-objecion'));
    await screen.findByRole('heading', { level: 1, name: 'Casos de objeción' });
    await act(() => router.navigate(PATH));

    expect(
      await screen.findByRole('textbox', { name: 'Explicación para el trabajador' }),
    ).toHaveValue('Coincide con la bitácora.');
  });

  it('leaves nothing "not confirmed" after the API refused the take itself (404), once the access is back', async () => {
    let denied = false;
    const { router } = renderCase({
      detail: () => (denied ? problem(404, 'NotFound') : { status: 200, body: detailOf() }),
      assign: () => {
        denied = true;
        return problem(404, 'NotFound');
      },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    await screen.findByText('No encontramos ese caso a tu alcance.');
    denied = false;
    await act(() => router.navigate('/asistencia/casos-objecion'));
    await screen.findByRole('heading', { level: 1, name: 'Casos de objeción' });
    await act(() => router.navigate(PATH));

    expect(await screen.findByRole('button', { name: 'Tomar el caso' })).toBeVisible();
    expect(
      screen.queryByText(/^Una solicitud anterior sobre este caso quedó sin confirmar/),
    ).toBeNull();
  });

  it('keeps the intent while the same key is still running (409 Conflict with Retry-After), and sends it again unchanged', async () => {
    let calls = 0;
    const { sent } = renderCase({
      detail: () => ({ status: 200, body: detailOf() }),
      assign: () => {
        calls += 1;
        return calls === 1
          ? { ...problem(409, 'Conflict'), headers: { 'Retry-After': '1' } }
          : transition('InProgress');
      },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    expect(await screen.findByText(/^Tu solicitud todavía se está procesando\./)).toBeVisible();
    await userEvent.click(
      screen.getByRole('button', { name: 'Enviar otra vez la misma solicitud' }),
    );
    await screen.findByText('Tomaste el caso.');

    const [first, second] = posts(sent);
    expect(second?.key).toBe(first?.key);
  });

  it('only reads again when the same key was already applied (409 Conflict without Retry-After), never asks again', async () => {
    const { sent } = renderCase({
      detail: () => ({ status: 200, body: detailOf() }),
      assign: () => problem(409, 'Conflict'),
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));

    expect(await screen.findByText('Tu solicitud anterior ya se había aplicado.')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Enviar otra vez la misma solicitud' })).toBeNull();
    await vi.waitFor(() => {
      expect(reads(sent)).toBe(2);
    });
    expect(posts(sent)).toHaveLength(1);
  });

  it('keeps the confirmed result and offers nothing from the old read when the read after a transition fails', async () => {
    let failing = false;
    const { sent } = renderCase({
      detail: () => (failing ? problem(503, 'Unavailable') : { status: 200, body: detailOf() }),
      assign: () => {
        failing = true;
        return transition('InProgress');
      },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));

    expect(await screen.findByText('Tomaste el caso.')).toBeVisible();
    // The read after the take fails for good once its retries end (two, as for every query): the case stays with its confirmed result and a notice.
    expect(
      await screen.findByText(
        'No pudimos actualizar el caso. Lo que ves puede estar desactualizado; intenta de nuevo.',
        undefined,
        { timeout: 8000 },
      ),
    ).toBeVisible();
    expect(screen.getByText('Tomaste el caso.')).toBeVisible();
    expect(
      screen.getByText('Leyendo el caso como quedó antes de ofrecerte otra acción.'),
    ).toBeVisible();
    expect(screen.getByRole('button', { name: 'Tomar el caso' })).toBeDisabled();
    expect(posts(sent)).toHaveLength(1);
  }, 15000);

  it('closes an uncertain take when a newer read shows the case is the person’s own, without sending it again', async () => {
    let current = detailOf();
    const { sent } = renderCase({
      detail: () => ({ status: 200, body: current }),
      assign: () => {
        current = detailOf({
          status: 'InProgress',
          assignedTo: { userId: ME, displayName: 'Hilda Paz' },
        });
        return problem(504, 'GatewayTimeout');
      },
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));

    expect(
      await screen.findByText('El caso ya muestra el cambio de tu solicitud anterior.'),
    ).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Enviar otra vez la misma solicitud' })).toBeNull();
    expect(posts(sent)).toHaveLength(1);
  });

  it('never takes a closed case for the effect of an uncertain close: someone else may have closed it, so only the same request settles it', async () => {
    let current = detailOf({
      status: 'InProgress',
      assignedTo: { userId: ME, displayName: 'Hilda Paz' },
    });
    let calls = 0;
    const { sent } = renderCase({
      detail: () => ({ status: 200, body: current }),
      resolve: () => {
        calls += 1;
        if (calls === 1) {
          // Our close never arrived; another person of HR closes the case meanwhile, with another explanation.
          current = detailOf({
            status: 'Resolved',
            assignedTo: { userId: OTHER, displayName: 'Iván Sol' },
            resolvedAt: '2026-12-16T18:00:00.000Z',
            resolutionCode: 'NoChangeNeeded',
          });
          return problem(504, 'GatewayTimeout');
        }

        return problem(409, 'InvalidStateTransition');
      },
    });

    await userEvent.type(
      await screen.findByRole('textbox', { name: 'Explicación para el trabajador' }),
      'Mi explicación.',
    );
    await userEvent.click(
      screen.getByRole('button', { name: 'Cerrar sin cambios en el registro' }),
    );
    await screen.findByText(/^No supimos si tu (solicitud|cierre) se guardó\./);
    await vi.waitFor(() => {
      expect(reads(sent)).toBe(2);
    });

    // Waiting for the case to show the change never settles a close: the notice asks for the same request again (review 5087416152).
    expect(screen.getByText(/^No supimos si tu cierre se guardó\./)).toBeVisible();
    expect(screen.queryByText(/espera a que el caso muestre el cambio/)).toBeNull();
    expect(screen.queryByText('El caso ya muestra el cambio de tu solicitud anterior.')).toBeNull();
    await userEvent.click(
      screen.getByRole('button', { name: 'Enviar otra vez la misma solicitud' }),
    );
    expect(
      await screen.findByText('El caso cambió y ya no permite eso. Te mostramos cómo está ahora.'),
    ).toBeVisible();
    const [first, second] = posts(sent);
    expect(second?.key).toBe(first?.key);
  });

  it('finds the open intent again after leaving the case and coming back in the same session', async () => {
    const { sent, router } = renderCase({
      detail: () => ({ status: 200, body: detailOf() }),
      assign: () => problem(502, 'BadGateway'),
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    await screen.findByText(/^No supimos si tu (solicitud|cierre) se guardó\./);
    await act(() => router.navigate('/asistencia/casos-objecion'));
    await screen.findByRole('heading', { level: 1, name: 'Casos de objeción' });
    await act(() => router.navigate(PATH));

    expect(
      await screen.findByText(/^No supimos si tu (solicitud|cierre) se guardó\./),
    ).toBeVisible();
    expect(screen.getByRole('button', { name: 'Tomar el caso' })).toBeDisabled();
    expect(posts(sent)).toHaveLength(1);
  });

  it('forgets every case kept when a refusal arrives after leaving the case, so neither the inbox nor coming back shows it', async () => {
    const assign = held();
    let denied = false;
    const { router } = renderCase({
      detail: () => (denied ? problem(403, 'Forbidden') : { status: 200, body: detailOf() }),
      list: () =>
        denied
          ? problem(403, 'Forbidden')
          : { status: 200, body: { items: [summary()], nextCursor: null } },
      assign: () => assign.promise,
    });

    await userEvent.click(await screen.findByRole('button', { name: 'Tomar el caso' }));
    await act(() => router.navigate('/asistencia/casos-objecion'));
    expect(await screen.findByRole('rowheader', { name: 'Beto Ruiz' })).toBeVisible();
    denied = true;
    assign.release(problem(403, 'Forbidden'));

    expect(
      await screen.findByText(
        'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
      ),
    ).toBeVisible();
    expect(screen.queryByRole('rowheader', { name: 'Beto Ruiz' })).toBeNull();
    await act(() => router.navigate(PATH));
    expect(
      await screen.findByText(
        'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
      ),
    ).toBeVisible();
    expect(
      screen.queryByRole('heading', { level: 1, name: 'Caso de objeción de Beto Ruiz' }),
    ).toBeNull();
  });

  it('keeps the cases apart: going from A to B carries no text, intent or notice of A, and a late refusal of A does not hide B', async () => {
    const assignA = held();
    let readsB = 0;
    const { router } = renderCase(
      {
        detail: (id) => {
          if (id === 'case-b') {
            readsB += 1;
          }

          return {
            status: 200,
            body:
              id === 'case-b'
                ? detailOf({
                    objectionCaseId: 'case-b',
                    employee: { employeeId: 'emp-ana', displayName: 'Ana Gil' },
                    status: 'InProgress',
                    assignedTo: { userId: ME, displayName: 'Hilda Paz' },
                  })
                : detailOf({
                    status: 'InProgress',
                    assignedTo: { userId: OTHER, displayName: 'Iván Sol' },
                  }),
          };
        },
        assign: () => assignA.promise,
      },
      '/asistencia/casos-objecion/case-b',
    );

    await screen.findByRole('heading', { level: 1, name: 'Caso de objeción de Ana Gil' });
    await act(() => router.navigate(PATH));
    await userEvent.type(
      await screen.findByRole('textbox', { name: 'Explicación para el trabajador' }),
      'Texto privado de A.',
    );
    await userEvent.click(screen.getByRole('button', { name: 'Tomar el caso' }));
    await act(() => router.navigate('/asistencia/casos-objecion/case-b'));

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Caso de objeción de Ana Gil' }),
    ).toBeVisible();
    expect(screen.getByRole('textbox', { name: 'Explicación para el trabajador' })).toHaveValue('');
    expect(screen.getByRole('button', { name: 'Cerrar sin cambios en el registro' })).toBeEnabled();
    const readsBeforeRefusal = readsB;
    assignA.release(problem(403, 'Forbidden'));
    // The refusal of A was processed: it reset the reads of the cases, so B was read again (review 5087382597).
    await vi.waitFor(() => {
      expect(readsB).toBeGreaterThan(readsBeforeRefusal);
    });
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Caso de objeción de Ana Gil' }),
    ).toBeVisible();
    expect(screen.queryByText(/^No tienes acceso/)).toBeNull();
    expect(screen.queryByText('Texto privado de A.')).toBeNull();
  });
});
