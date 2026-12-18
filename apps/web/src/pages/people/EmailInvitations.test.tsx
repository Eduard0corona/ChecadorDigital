import type { EmployeeSummary, EmployeeView, InvitationView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Organization.Manage') ? ['HR'] : ['Auditor'],
  permissions,
  permissionsOverOthers: permissions,
});
const auditor = tenantSession(['Organization.View']);
const hr = tenantSession(['Organization.View', 'Organization.Manage']);

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
/** The printed form of an activation code (05 §8.4): the page never shows one, since the API never answers one. */
const CODE = /\b[0-9A-Z]{4}-[0-9A-Z]{4}\b/;
const DAY_MS = 24 * 60 * 60 * 1000;

/** A relation in force, with no termination on any day. */
const JOB = {
  id: 'job-1',
  employerId: 'andina',
  employeeNumber: '0042',
  hireDate: '2024-03-01',
  seniorityDate: '2024-03-01',
  terminationDate: null,
  terminationReasonCode: null,
  isTrustedPosition: false,
  payPeriodFrequency: 'Weekly',
} satisfies EmployeeView['employment'];

const ana = (overrides: Partial<EmployeeView> = {}): EmployeeView => ({
  id: 'emp-ana',
  givenNames: 'Ana',
  familyName: 'López',
  secondFamilyName: null,
  displayName: 'Ana López',
  email: 'ana@andina.mx',
  phone: null,
  usesKioskOnly: false,
  curp: null,
  rfc: null,
  nss: null,
  age16Date: null,
  majorityDate: null,
  overtimeRestricted: false,
  status: 'Active',
  employment: JOB,
  assignment: null,
  etag: '"etag-1"',
  ...overrides,
});

const summary = (
  id: string,
  displayName: string,
  overrides: Partial<EmployeeSummary> = {},
): EmployeeSummary => ({
  id,
  displayName,
  givenNames: displayName.split(' ')[0] ?? '',
  familyName: displayName.split(' ')[1] ?? '',
  secondFamilyName: null,
  employeeNumber: null,
  employerId: 'andina',
  workSiteId: null,
  departmentId: null,
  position: null,
  usesKioskOnly: false,
  status: 'Active',
  invitation: null,
  ...overrides,
});

const people = () => [
  summary('emp-gus', 'Gus Ríos'),
  summary('emp-beto', 'Beto Ruiz', { usesKioskOnly: true }),
  summary('emp-eli', 'Eli Mora', {
    invitation: { status: 'Activated', sentAt: '2026-12-01T15:00:00Z' },
  }),
];

/** An invitation sent `daysAgo` whole days and an hour ago, by e-mail unless said otherwise. */
const invitation = (
  employeeId: string,
  displayName: string,
  status: string,
  daysAgo: number,
  overrides: Partial<InvitationView> = {},
): InvitationView => ({
  id: `inv-${employeeId}`,
  employeeId,
  displayName,
  channel: 'Email',
  status,
  sentAt: new Date(Date.now() - daysAgo * DAY_MS - 60 * 60 * 1000).toISOString(),
  expiresAt: '2026-12-12T15:00:00Z',
  activatedAt: status === 'Activated' ? '2026-12-04T15:00:00Z' : null,
  reminderCount: 1,
  ...overrides,
});

const waiting = () => [
  invitation('emp-dora', 'Dora Paz', 'Expired', 9),
  invitation('emp-ana', 'Ana López', 'Sent', 4),
  invitation('emp-fer', 'Fer Gil', 'Sent', 5, { channel: 'Printed' }),
];

interface Sent {
  method: string;
  path: string;
  body: unknown;
  headers: Headers;
}

/** An answer of the fake API; `network` when no answer arrives (the fetch rejects). */
type Reply = { status: number; body?: unknown; headers?: Record<string, string> } | 'network';

const TRACE = '7f3k2qxa00000000';

const problem = (status: number, code: string, extra: Record<string, unknown> = {}): Reply => ({
  status,
  body: { status, code, traceId: TRACE, ...extra },
});

/** The 409 `Conflict` of a key whose first request is still running (07 §1.4: with `Retry-After`). */
const stillRunning: Reply = {
  status: 409,
  body: { status: 409, code: 'Conflict', traceId: TRACE },
  headers: { 'retry-after': '2' },
};

const accepted = (employeeIds: string[]): Reply => ({
  status: 202,
  body: { channel: 'Email', employeeIds },
});

/**
 * The app at a path against a fake API of the workers and their invitations: the record of `emp-ana`, the list of the workers, the invitations, and the
 * two requests by e-mail, which answer `invite` and `resend` (202 by default) with the number of the attempt; an invitation may answer later (a promise).
 */
function renderApp(
  path: string,
  session: ReturnType<typeof tenantSession>,
  options: {
    employee?: EmployeeView;
    stored?: EmployeeSummary[];
    invitations?: () => InvitationView[];
    invite?: (attempt: number, employeeId: string) => Reply | Promise<Reply>;
    resend?: (attempt: number, body: { invitationIds: string[] }) => Reply;
  } = {},
) {
  const sent: Sent[] = [];
  let invites = 0;
  let resends = 0;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({ method, path: parsed.pathname, body, headers: new Headers(init.headers) });
    const reply = (answer: Reply) => {
      if (answer === 'network') {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      const json = answer.body === undefined ? null : JSON.stringify(answer.body);
      return Promise.resolve(
        new Response(json, {
          status: answer.status,
          headers: {
            ...(json === null
              ? {}
              : {
                  'content-type':
                    answer.status < 400 ? 'application/json' : 'application/problem+json',
                }),
            ...answer.headers,
          },
        }),
      );
    };
    const all = (items: unknown[]) => reply({ status: 200, body: { items, nextCursor: null } });

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (method === 'GET') {
      switch (parsed.pathname) {
        case '/api/v1/employees/emp-ana':
          return reply({ status: 200, body: options.employee ?? ana() });
        case '/api/v1/employees':
          return all(options.stored ?? people());
        case '/api/v1/invitations':
          return all(options.invitations?.() ?? waiting());
        case '/api/v1/work-sites':
        case '/api/v1/departments':
        case '/api/v1/employers':
          return all([]);
        default:
          return reply(problem(404, 'NotFound'));
      }
    }

    const invited = /^\/api\/v1\/employees\/([^/]+)\/invitations$/.exec(parsed.pathname)?.[1];
    if (method === 'POST' && invited !== undefined) {
      invites += 1;
      return Promise.resolve(options.invite?.(invites, invited) ?? accepted([invited])).then(reply);
    }

    if (method === 'POST' && parsed.pathname === '/api/v1/invitations/resend') {
      resends += 1;
      const draft = body as { invitationIds: string[] };
      return reply(
        options.resend?.(resends, draft) ??
          accepted(draft.invitationIds.map((id) => id.replace('inv-', ''))),
      );
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const requests = (sent: Sent[], method: string, path: string | RegExp) =>
  sent.filter(
    (request) =>
      request.method === method &&
      (typeof path === 'string' ? request.path === path : path.test(request.path)),
  );
const invitesOf = (sent: Sent[]) =>
  requests(sent, 'POST', /^\/api\/v1\/employees\/[^/]+\/invitations$/);
const resendsOf = (sent: Sent[]) => requests(sent, 'POST', '/api/v1/invitations/resend');
const reads = (sent: Sent[]) => sent.filter((request) => request.method === 'GET').length;

const cells = (row: HTMLElement) =>
  within(row)
    .getAllByRole('cell')
    .map((cell) => cell.textContent);

/** The live region of the result: it exists from the first confirmation, so a screen reader hears what it says once the dialog closes. */
const result = () => screen.getByRole('status', { name: 'Resultado del envío por correo' });

const RECORD = '/personas/emp-ana';
const PEOPLE = '/personas';
const INVITATIONS = '/personas/invitaciones';
const PRINT = '/personas/invitaciones/imprimir';

/** Opens the confirmation from the button named, and confirms it with the verb of its button. */
async function confirm(
  user: ReturnType<typeof userEvent.setup>,
  trigger: HTMLElement,
  title: string,
  verb: string,
) {
  await user.click(trigger);
  const dialog = await screen.findByRole('dialog', { name: title });
  await user.click(within(dialog).getByRole('button', { name: verb }));
  await waitFor(() => {
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });
}

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-078, "Invitar por correo" in the record (BLK-F1-009 part 9e-2)', () => {
  it('asks for the e-mail of the worker with its key after a confirmation, says so without any code, and reads the worker again', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(RECORD, hr);

    const trigger = await screen.findByRole('button', { name: 'Invitar por correo' });
    await user.click(trigger);
    // The confirmation says what follows: a new code by e-mail, and the code before stops working.
    const dialog = await screen.findByRole('dialog', { name: '¿Invitar por correo a Ana López?' });
    expect(dialog).toHaveAccessibleDescription(
      expect.stringContaining('código de activación nuevo, personal y de un solo uso'),
    );
    expect(dialog).toHaveAccessibleDescription(expect.stringContaining('deja de servir'));
    expect(invitesOf(sent)).toHaveLength(0);

    const before = reads(sent);
    await user.click(within(dialog).getByRole('button', { name: 'Enviar invitación' }));

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Listo: pedimos el correo de invitación de Ana López. Debería llegarle en unos minutos.',
      );
    });
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(CODE);
    const [request] = invitesOf(sent);
    expect(request?.path).toBe('/api/v1/employees/emp-ana/invitations');
    expect(request?.body).toEqual({ channel: 'Email' });
    expect(request?.headers.get('Idempotency-Key')).toMatch(UUID);
    // The record and the lists that show the invitation are read again.
    await waitFor(() => {
      expect(reads(sent)).toBeGreaterThan(before);
    });
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/employees/emp-ana')).toHaveLength(2);
    });
    // The focus is back on the button that opened the confirmation.
    expect(trigger).toHaveFocus();

    // Another invitation afterwards is another operation: another key.
    await confirm(user, trigger, '¿Invitar por correo a Ana López?', 'Enviar invitación');
    await waitFor(() => {
      expect(invitesOf(sent)).toHaveLength(2);
    });
    expect(invitesOf(sent)[1]?.headers.get('Idempotency-Key')).not.toBe(
      request?.headers.get('Idempotency-Key'),
    );
  });

  it('sends nothing when the confirmation is cancelled', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(RECORD, hr);

    await user.click(await screen.findByRole('button', { name: 'Invitar por correo' }));
    const dialog = await screen.findByRole('dialog', { name: '¿Invitar por correo a Ana López?' });
    await user.click(within(dialog).getByRole('button', { name: 'Cancelar' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(invitesOf(sent)).toHaveLength(0);
  });

  it('says that e-mail is not available yet with the 422 of the API (D58), and offers to print the invitation instead', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderApp(RECORD, hr, {
      invite: () => problem(422, 'InvitationChannelUnavailable'),
    });

    await confirm(
      user,
      await screen.findByRole('button', { name: 'Invitar por correo' }),
      '¿Invitar por correo a Ana López?',
      'Enviar invitación',
    );

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(
      'No se envió: el envío por correo todavía no está disponible. Imprime la invitación: el trabajador escanea la hoja o escribe el código en la app.',
    );
    // Never as an error without words, nor with a support code to call about: it is a rule of the environment.
    expect(alert).not.toHaveTextContent('Intenta de nuevo más tarde');
    expect(alert).not.toHaveTextContent('Código:');
    expect(within(alert).queryByRole('button', { name: 'Intentar de nuevo' })).toBeNull();
    // The page keeps working: the record and its button are still there.
    expect(screen.getByRole('heading', { level: 1, name: 'Ana López' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Invitar por correo' })).toBeEnabled();

    await user.click(within(alert).getByRole('link', { name: 'Imprimir su invitación' }));
    expect(router.state.location.pathname).toBe(PRINT);
    const who = within(await screen.findByRole('list', { name: 'Para quién' }));
    expect(who.getAllByRole('listitem').map((item) => item.textContent)).toEqual(['Ana López']);
    // The sheets are issued only with their own button.
    expect(requests(sent, 'POST', '/api/v1/invitations/print')).toHaveLength(0);
  });

  it('sends the same request with the same key after a lost answer, an error of the server or a request still running', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(RECORD, hr, {
      invite: (attempt, id) =>
        attempt === 1
          ? 'network'
          : attempt === 2
            ? problem(503, 'ServiceUnavailable')
            : attempt === 3
              ? stillRunning
              : accepted([id]),
    });

    await confirm(
      user,
      await screen.findByRole('button', { name: 'Invitar por correo' }),
      '¿Invitar por correo a Ana López?',
      'Enviar invitación',
    );
    const offline = await screen.findByRole('alert');
    expect(offline).toHaveTextContent(
      'No sabemos si se pidió: no hubo conexión. Intenta de nuevo; se enviará lo mismo y no se pedirá dos veces.',
    );
    const before = reads(sent);

    await user.click(within(offline).getByRole('button', { name: 'Intentar de nuevo' }));
    const server = await screen.findByText(/el servidor no respondió bien/);
    expect(server.closest('[role="alert"]')).toHaveTextContent('Código: 7F3K-2QXA');
    await user.click(screen.getByRole('button', { name: 'Intentar de nuevo' }));
    await screen.findByText('Todavía se está procesando. Intenta de nuevo en unos segundos.');
    // While it may have arrived, nothing is read again: the answer that matters is the one of the same key.
    expect(reads(sent)).toBe(before);
    await user.click(screen.getByRole('button', { name: 'Intentar de nuevo' }));

    await waitFor(() => {
      expect(result()).toHaveTextContent('Listo: pedimos el correo de invitación de Ana López.');
    });
    const keys = invitesOf(sent).map((request) => request.headers.get('Idempotency-Key'));
    expect(keys).toHaveLength(4);
    expect(new Set(keys).size).toBe(1);
    expect(
      invitesOf(sent).every((request) => JSON.stringify(request.body) === '{"channel":"Email"}'),
    ).toBe(true);
  });

  it('keeps the focus in the result while the same request goes again and once it is answered, and says each answer anew', async () => {
    const user = userEvent.setup();
    const later: ((answer: Reply) => void)[] = [];
    const { sent } = renderApp(RECORD, hr, {
      invite: (attempt) =>
        attempt === 1
          ? 'network'
          : new Promise<Reply>((resolve) => {
              later.push(resolve);
            }),
    });

    await confirm(
      user,
      await screen.findByRole('button', { name: 'Invitar por correo' }),
      '¿Invitar por correo a Ana López?',
      'Enviar invitación',
    );
    const first = await screen.findByRole('alert');
    // WCAG 2.4.3: "Intentar de nuevo" goes away with the failure it tries again; the focus waits in the result, where the answer is said.
    await user.click(within(first).getByRole('button', { name: 'Intentar de nuevo' }));
    await waitFor(() => {
      expect(invitesOf(sent)).toHaveLength(2);
    });
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(document.activeElement).not.toBe(document.body);
    expect(result()).toHaveFocus();

    // The same failure again is a new alert, so a screen reader says it again; the focus stays in the result.
    later[0]?.('network');
    const again = await screen.findByRole('alert');
    expect(again).toHaveTextContent('No sabemos si se pidió: no hubo conexión.');
    expect(again).not.toBe(first);
    expect(result()).toHaveFocus();

    await user.click(within(again).getByRole('button', { name: 'Intentar de nuevo' }));
    await waitFor(() => {
      expect(invitesOf(sent)).toHaveLength(3);
    });
    expect(result()).toHaveFocus();
    later[1]?.(accepted(['emp-ana']));
    await waitFor(() => {
      expect(result()).toHaveTextContent('Listo: pedimos el correo de invitación de Ana López.');
    });
    expect(document.activeElement).not.toBe(document.body);
    expect(result()).toHaveFocus();
    expect(
      new Set(invitesOf(sent).map((request) => request.headers.get('Idempotency-Key'))).size,
    ).toBe(1);
  });

  it('says that the request had already gone when the same key answers that it was done', async () => {
    const user = userEvent.setup();
    renderApp(RECORD, hr, { invite: () => problem(409, 'Conflict') });

    await confirm(
      user,
      await screen.findByRole('button', { name: 'Invitar por correo' }),
      '¿Invitar por correo a Ana López?',
      'Enviar invitación',
    );

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Ya se había pedido el correo, pero su respuesta se perdió. Mostramos los datos al día.',
      );
    });
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('says how to sign in again when the session ended, and reads nothing that would answer 401 too', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    const { sent } = renderApp(RECORD, hr, { invite: () => problem(401, 'Unauthenticated') });

    await confirm(
      user,
      await screen.findByRole('button', { name: 'Invitar por correo' }),
      '¿Invitar por correo a Ana López?',
      'Enviar invitación',
    );
    const before = reads(sent);

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Tu sesión terminó' })).toBeInTheDocument();
    expect(alert).toHaveTextContent(
      'No se pidió el correo: tu sesión terminó. Vuelve a entrar; regresarás a esta página.',
    );
    // Neither the record nor the lists are read again: with the session ended, they would answer 401 and hide this way to sign in.
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(reads(sent)).toBe(before);
    expect(screen.getByRole('heading', { level: 1, name: 'Ana López' })).toBeInTheDocument();

    // A plain sign-in back to the record (09 §2.5 "Sesión vencida"), not the one that confirms the identity.
    await user.click(within(alert).getByRole('button', { name: 'Volver a entrar' }));
    expect(assign).toHaveBeenCalledWith(
      `/api/v1/bff/login?returnUrl=${encodeURIComponent(RECORD)}`,
    );
  });

  it('says to confirm the identity when the API asks for it', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderApp(RECORD, hr, { invite: () => problem(401, 'ReauthenticationRequired') });

    await confirm(
      user,
      await screen.findByRole('button', { name: 'Invitar por correo' }),
      '¿Invitar por correo a Ana López?',
      'Enviar invitación',
    );

    const alert = await screen.findByRole('alert');
    expect(
      within(alert).getByRole('heading', { name: 'Confirma tu identidad' }),
    ).toBeInTheDocument();
    expect(alert).toHaveTextContent(
      'No se pidió el correo: tu confirmación de identidad venció. Confírmala y vuelve a pedirlo.',
    );
    await user.click(within(alert).getByRole('button', { name: 'Confirmar mi identidad' }));
    expect(assign).toHaveBeenCalledWith(
      `/api/v1/bff/login?returnUrl=${encodeURIComponent(RECORD)}&reauthenticate=true`,
    );
  });

  it('says in words that the worker already activated, left, or is out of reach, and reads the record again', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      problem(409, 'InvalidStateTransition', { reason: 'AccountActivated', employeeId: 'emp-ana' }),
      problem(409, 'InvalidStateTransition', {
        reason: 'EmployeeTerminated',
        employeeId: 'emp-ana',
      }),
      problem(403, 'Forbidden'),
      problem(404, 'NotFound'),
    ];
    const texts = [
      'No se envió: Ana López ya activó su cuenta y no necesita invitación.',
      'No se envió: Ana López tiene la baja registrada y no recibe invitación.',
      'No se envió: Ana López no está en tu alcance, o no tienes permiso para invitar.',
      'No se envió: el trabajador o la invitación ya no existe. Mostramos los datos al día.',
    ];
    const { sent } = renderApp(RECORD, hr, {
      invite: (attempt) => answers[attempt - 1] ?? accepted([]),
    });
    const trigger = await screen.findByRole('button', { name: 'Invitar por correo' });

    for (const text of texts) {
      const before = requests(sent, 'GET', '/api/v1/employees/emp-ana').length;
      await confirm(user, trigger, '¿Invitar por correo a Ana López?', 'Enviar invitación');
      expect(await screen.findByRole('alert')).toHaveTextContent(text);
      expect(screen.getByRole('alert')).not.toHaveTextContent('Código:');
      await waitFor(() => {
        expect(requests(sent, 'GET', '/api/v1/employees/emp-ana').length).toBeGreaterThan(before);
      });
    }

    // Each final answer forgets its key: the next request was another operation.
    expect(
      new Set(invitesOf(sent).map((request) => request.headers.get('Idempotency-Key'))).size,
    ).toBe(4);
  });

  it('says a request the API refused as invalid with its support code, and the agreement not accepted with its notice', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      problem(400, 'ValidationFailed', { errors: { channel: ['El canal es Email o Sms.'] } }),
      problem(409, 'DpaNotAccepted'),
    ];
    renderApp(RECORD, hr, { invite: (attempt) => answers[attempt - 1] ?? accepted([]) });
    const trigger = await screen.findByRole('button', { name: 'Invitar por correo' });

    await confirm(user, trigger, '¿Invitar por correo a Ana López?', 'Enviar invitación');
    const invalid = await screen.findByRole('alert');
    expect(invalid).toHaveTextContent(
      'No se envió: la solicitud no es válida. Recarga la página e intenta de nuevo.',
    );
    expect(invalid).toHaveTextContent('Código: 7F3K-2QXA');
    // The text of the API never reaches the page.
    expect(invalid).not.toHaveTextContent('El canal es Email o Sms.');

    await confirm(user, trigger, '¿Invitar por correo a Ana López?', 'Enviar invitación');
    expect(
      await screen.findByRole('heading', { name: /contrato de encargo/i }),
    ).toBeInTheDocument();
  });

  it('is offered only to a worker in force with an e-mail who does not mark only at a kiosk', async () => {
    renderApp(RECORD, hr, { employee: ana({ email: null }) });
    expect(
      await screen.findByText(
        'No tiene correo en sus datos: agrégalo en Datos para invitarlo por correo, o imprime su invitación desde Personas.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Invitar por correo' })).not.toBeInTheDocument();
  });

  it('is not offered to whoever marks only at a kiosk or is leaving', async () => {
    for (const employee of [
      ana({ usesKioskOnly: true }),
      ana({ employment: { ...JOB, terminationDate: '2099-01-31' } }),
      ana({ status: 'Terminated' }),
    ]) {
      renderApp(RECORD, hr, { employee });
      expect(
        await screen.findByRole('heading', { level: 1, name: 'Ana López' }),
      ).toBeInTheDocument();
      expect(screen.queryByRole('button', { name: 'Invitar por correo' })).not.toBeInTheDocument();
      expect(screen.queryByText(/No tiene correo en sus datos/)).not.toBeInTheDocument();
      cleanup();
    }
  });

  it('is never shown to whoever does not manage the organization, nor in the list', async () => {
    const { sent } = renderApp(RECORD, auditor);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Invitar/ })).not.toBeInTheDocument();
    expect(invitesOf(sent)).toHaveLength(0);
  });
});

describe('UX-077, "Invitar por correo" in the list of the workers (BLK-F1-009 part 9e-2)', () => {
  it('offers it, one worker at a time, to whoever can get an invitation, with the visible words at the start of its name', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(PEOPLE, hr);

    await screen.findByRole('row', { name: /Gus Ríos/ });
    expect(screen.getByRole('columnheader', { name: 'Invitar por correo' })).toBeInTheDocument();
    expect(cells(screen.getByRole('row', { name: /Beto Ruiz/ })).at(-1)).toBe('No aplica');
    // Who already activated needs no invitation.
    expect(cells(screen.getByRole('row', { name: /Eli Mora/ })).at(-1)).toBe('No aplica');
    const invite = screen.getByRole('button', { name: 'Invitar por correo a Gus Ríos' });
    // WCAG 2.5.3 (axe label-content-name-mismatch): the name starts with the visible words.
    expect(invite.getAttribute('aria-label')).toMatch(new RegExp(`^${invite.textContent}`));
    expect(screen.getAllByRole('button', { name: /^Invitar por correo a/ })).toHaveLength(1);

    const before = requests(sent, 'GET', '/api/v1/employees').length;
    await confirm(user, invite, '¿Invitar por correo a Gus Ríos?', 'Enviar invitación');

    await waitFor(() => {
      expect(result()).toHaveTextContent('Listo: pedimos el correo de invitación de Gus Ríos.');
    });
    expect(invitesOf(sent).map((request) => request.path)).toEqual([
      '/api/v1/employees/emp-gus/invitations',
    ]);
    // The column "Cuenta" is read again.
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/employees').length).toBeGreaterThan(before);
    });
    expect(document.body.textContent).not.toMatch(CODE);
  });

  it('says why the API did not invite the worker: no e-mail, a recent e-mail, e-mail off, the kiosk', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      problem(422, 'EmployeeWithoutEmail', { employeeId: 'emp-gus' }),
      problem(422, 'InvitationSentRecently', { employeeId: 'emp-gus' }),
      problem(422, 'EmployeeKioskOnly', { employeeId: 'emp-gus' }),
      problem(422, 'InvitationChannelUnavailable'),
    ];
    const texts = [
      'No se envió: Gus Ríos no tiene correo en sus datos. Agrégalo en su ficha o imprime su invitación.',
      'No se envió: Gus Ríos recibió un correo de invitación hace unos minutos. Espera a que le llegue antes de pedir otro.',
      'No se envió: Gus Ríos marca solo en el kiosco, sin correo ni celular, así que no tiene cuenta que activar.',
      'No se envió: el envío por correo todavía no está disponible.',
    ];
    renderApp(PEOPLE, hr, { invite: (attempt) => answers[attempt - 1] ?? accepted([]) });

    for (const text of texts) {
      await confirm(
        user,
        await screen.findByRole('button', { name: 'Invitar por correo a Gus Ríos' }),
        '¿Invitar por correo a Gus Ríos?',
        'Enviar invitación',
      );
      expect(await screen.findByRole('alert')).toHaveTextContent(text);
    }

    expect(
      within(screen.getByRole('alert')).getByRole('link', { name: 'Imprimir su invitación' }),
    ).toBeInTheDocument();
  });

  it('is never shown to whoever does not manage the organization', async () => {
    renderApp(PEOPLE, auditor);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Invitar/ })).not.toBeInTheDocument();
  });
});

describe('UX-077, "Reenviar" in the invitations (BLK-F1-009 part 9e-2)', () => {
  it('sends an open invitation by e-mail again with its key after a confirmation, and reads the invitations again', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(INVITATIONS, hr);

    await screen.findByRole('row', { name: /Dora Paz/ });
    expect(screen.getByRole('columnheader', { name: 'Reenviar por correo' })).toBeInTheDocument();
    // A printed invitation is printed again, never sent by e-mail.
    expect(cells(screen.getByRole('row', { name: /Fer Gil/ })).at(-1)).toBe('No aplica');
    const resend = screen.getByRole('button', {
      name: 'Reenviar por correo la invitación de Dora Paz',
    });
    expect(resend.getAttribute('aria-label')).toMatch(new RegExp(`^${resend.textContent}`));

    const before = requests(sent, 'GET', '/api/v1/invitations').length;
    await user.click(resend);
    const dialog = await screen.findByRole('dialog', {
      name: '¿Reenviar por correo la invitación de Dora Paz?',
    });
    expect(dialog).toHaveAccessibleDescription(
      'Recibirá un correo con un código de activación nuevo, que vence en 7 días; el código anterior deja de servir.',
    );
    await user.click(within(dialog).getByRole('button', { name: 'Reenviar invitación' }));

    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Listo: pedimos reenviar por correo la invitación de Dora Paz. Debería llegarle en unos minutos, con un código nuevo.',
      );
    });
    const [request] = resendsOf(sent);
    expect(request?.body).toEqual({ invitationIds: ['inv-emp-dora'] });
    expect(request?.headers.get('Idempotency-Key')).toMatch(UUID);
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/invitations').length).toBeGreaterThan(before);
    });
    expect(resend).toHaveFocus();
  });

  it('says each 409 in words (activated, cancelled, not by e-mail) and shows the invitations as they are now', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      problem(409, 'InvalidStateTransition', {
        reason: 'AccountActivated',
        invitationId: 'inv-emp-dora',
      }),
      problem(409, 'InvalidStateTransition', {
        reason: 'InvitationRevoked',
        invitationId: 'inv-emp-dora',
      }),
      problem(409, 'InvalidStateTransition', {
        reason: 'InvitationNotByEmail',
        invitationId: 'inv-emp-dora',
      }),
    ];
    const texts = [
      'No se envió: Dora Paz ya activó su cuenta y no necesita invitación.',
      'No se envió: la invitación de Dora Paz ya no está abierta; se canceló o se reemplazó por otra. Mostramos las invitaciones al día.',
      'No se envió: la invitación de Dora Paz no salió por correo. Vuelve a imprimirla, o invítalo por correo desde Personas.',
    ];
    const { sent } = renderApp(INVITATIONS, hr, {
      resend: (attempt) => answers[attempt - 1] ?? accepted([]),
    });

    for (const text of texts) {
      const before = requests(sent, 'GET', '/api/v1/invitations').length;
      await confirm(
        user,
        await screen.findByRole('button', {
          name: 'Reenviar por correo la invitación de Dora Paz',
        }),
        '¿Reenviar por correo la invitación de Dora Paz?',
        'Reenviar invitación',
      );
      expect(await screen.findByRole('alert')).toHaveTextContent(text);
      await waitFor(() => {
        expect(requests(sent, 'GET', '/api/v1/invitations').length).toBeGreaterThan(before);
      });
    }
  });

  it('sends every open invitation by e-mail on the page again in one request, and names the one the API refused', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(INVITATIONS, hr, {
      resend: (attempt) =>
        attempt === 1
          ? problem(422, 'InvitationSentRecently', { employeeId: 'emp-ana' })
          : accepted(['emp-dora', 'emp-ana']),
    });

    const all = await screen.findByRole('button', { name: 'Reenviar por correo a todos (2)' });
    await confirm(user, all, '¿Reenviar por correo 2 invitaciones?', 'Reenviar 2 invitaciones');
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No se envió: Ana López recibió un correo de invitación hace unos minutos.',
    );

    await confirm(user, all, '¿Reenviar por correo 2 invitaciones?', 'Reenviar 2 invitaciones');
    await waitFor(() => {
      expect(result()).toHaveTextContent(
        'Listo: pedimos reenviar por correo 2 invitaciones. Cada correo debería llegar en unos minutos, con un código nuevo.',
      );
    });
    // In the order of the page, the printed one left out.
    expect(resendsOf(sent).map((request) => request.body)).toEqual([
      { invitationIds: ['inv-emp-dora', 'inv-emp-ana'] },
      { invitationIds: ['inv-emp-dora', 'inv-emp-ana'] },
    ]);
  });

  it('with e-mail off, offers to print the invitations that could not be sent', async () => {
    const user = userEvent.setup();
    const { router } = renderApp(INVITATIONS, hr, {
      resend: () => problem(422, 'InvitationChannelUnavailable'),
    });

    await confirm(
      user,
      await screen.findByRole('button', { name: 'Reenviar por correo a todos (2)' }),
      '¿Reenviar por correo 2 invitaciones?',
      'Reenviar 2 invitaciones',
    );
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('el envío por correo todavía no está disponible');

    await user.click(within(alert).getByRole('link', { name: 'Imprimir sus invitaciones' }));
    expect(router.state.location.pathname).toBe(PRINT);
    const who = within(await screen.findByRole('list', { name: 'Para quién' }));
    expect(who.getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Dora Paz',
      'Ana López',
    ]);
  });

  it('sends up to 100 at a time, and says so', async () => {
    const many = Array.from({ length: 101 }, (_, index) =>
      invitation(`emp-${String(index)}`, `Persona ${String(index)}`, 'Sent', 4),
    );
    renderApp(INVITATIONS, hr, { invitations: () => many });

    expect(
      await screen.findByRole('button', { name: 'Reenviar por correo a todos (101)' }),
    ).toBeDisabled();
    expect(
      screen.getByText('Se reenvían hasta 100 a la vez: filtra por más días para ver menos.'),
    ).toBeInTheDocument();
  });

  it('offers nothing to send by e-mail again when no open invitation went by e-mail', async () => {
    renderApp(INVITATIONS, hr, {
      invitations: () => [
        invitation('emp-fer', 'Fer Gil', 'Sent', 5, { channel: 'Printed' }),
        invitation('emp-eli', 'Eli Mora', 'Activated', 9),
      ],
    });

    await screen.findByRole('row', { name: /Fer Gil/ });
    expect(screen.queryByRole('button', { name: /^Reenviar/ })).not.toBeInTheDocument();
    expect(cells(screen.getByRole('row', { name: /Eli Mora/ })).at(-1)).toBe('No aplica');
  });
});
