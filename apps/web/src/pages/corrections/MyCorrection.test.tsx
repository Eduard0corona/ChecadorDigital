import type { CorrectionDetail, CorrectionTimelineEntry } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';
import { draftKey, saveDraft } from '../../app/drafts';
import { BREAK_START, DAY, EMPLOYEE, detail } from '../../test/workdays';

const ME = '0190a000-0000-7000-8000-000000000001';
const ID = '0190c000-0000-7000-8000-0000000000d1';
const OTHER = '0190c000-0000-7000-8000-0000000000d2';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const PATH = `/mi/correcciones/${ID}`;
const HASH = 'h'.repeat(43);
const COMMENT = 'Salí a comer a las 14:05, no antes.';

const sessionOf = (own: string[]) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['Employee'],
  permissions: own,
  permissionsOverOthers: [],
});
// PermissionMatrix, column S: the worker reads their corrections, answers them and reads their own workdays.
const worker = sessionOf([
  'Correction.View',
  'Correction.RespondOwn',
  'Correction.Create',
  'Punch.ViewOwn',
]);
const readerOnly = sessionOf(['Correction.View', 'Punch.ViewOwn']);

/** Wednesday 16-dic-2026 at 12:00 in Mexico City. */
const NOW = new Date('2026-12-16T18:00:00Z');

const step = (
  eventType: string,
  status: string,
  who: string,
  extra: Partial<CorrectionTimelineEntry> = {},
): CorrectionTimelineEntry => ({
  eventId: `${eventType}-${status}`,
  eventType,
  fromStatus: null,
  status,
  actor: { kind: 'User', role: 'Hr', displayName: who },
  recordedAt: '2026-12-15T16:00:00.000Z',
  contentSha256: HASH,
  reauthenticatedAt: null,
  note: null,
  evidence: null,
  ledgerSeq: 3,
  ...extra,
});

/** HR proposes to move the start of her meal break of 10-dic, recorded offline at 14:00 (an estimate), to 13:50; she has until Friday 18-dic. */
const change = (overrides: Partial<CorrectionDetail> = {}): CorrectionDetail => ({
  correctionId: ID,
  employeeId: EMPLOYEE,
  workdayDate: DAY,
  kind: 'ChangeTime',
  origin: 'Hr',
  status: 'PendingEmployee',
  contentSha256: HASH,
  punch: {
    punchId: BREAK_START,
    folio: 'MX-000102',
    original: {
      punchType: 'BreakStart',
      occurredAt: '2026-12-10T20:00:00.000Z',
      referenceTime: '2026-12-10T14:00:00.000-06:00',
    },
    inForce: {
      punchType: 'BreakStart',
      occurredAt: '2026-12-10T20:00:00.000Z',
      referenceTime: '2026-12-10T14:00:00.000-06:00',
    },
    workdayDate: DAY,
    status: 'Valid',
  },
  proposed: { punchType: null, occurredAt: '2026-12-10T19:50:00.000Z', workdayDate: null },
  proposedLocal: { referenceTime: '2026-12-10T13:50:00.000-06:00' },
  reason: { code: 'KioskFailure', text: 'El kiosco registró la comida tarde.' },
  proposedBy: { kind: 'User', role: 'Proposer', displayName: 'Rosa Méndez' },
  proposedAt: '2026-12-15T16:00:00.000Z',
  statusChangedAt: '2026-12-15T16:00:00.000Z',
  responseDueAt: '2026-12-19T05:59:59.999Z',
  appliedAt: null,
  createdPunchId: null,
  parentCorrectionId: null,
  isExtemporaneous: false,
  timeline: [step('Proposed', 'PendingEmployee', 'Rosa Méndez')],
  ...overrides,
});

interface Sent {
  method: string;
  path: string;
  key: string | null;
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
}

interface Api {
  detail?: Reply;
  /** `GET /me/workdays/{date}`; `'hang'` never answers, as a read that is still loading or being retried. */
  day?: Reply | 'hang';
  accept?: (attempt: number) => Reply | undefined;
  reject?: (attempt: number) => Reply | undefined;
}

const problem = (status: number, code: string): Reply => ({
  status,
  body: { status, code, traceId: TRACE },
});

/** The app at `path` against a fake API of the session, the change, the day of the worker and their pending changes. */
function renderChange(session: ReturnType<typeof sessionOf>, api: Api = {}) {
  const sent: Sent[] = [];
  let status = 'PendingEmployee';
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    sent.push({
      method,
      path: parsed.pathname,
      key: new Headers(init.headers).get('Idempotency-Key'),
      body: typeof init.body === 'string' ? JSON.parse(init.body) : undefined,
    });
    const attempt = sent.filter(
      (each) => each.method === method && each.path === parsed.pathname,
    ).length;
    const reply = ({ status: code, body }: Reply) =>
      Promise.resolve(
        new Response(body === undefined ? null : JSON.stringify(body), {
          status: code,
          headers:
            body === undefined
              ? {}
              : { 'content-type': code < 400 ? 'application/json' : 'application/problem+json' },
        }),
      );
    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: session });
      case `GET /api/v1/corrections/${ID}`:
        return reply(api.detail ?? { status: 200, body: change({ status }) });
      case `GET /api/v1/me/workdays/${DAY}`:
        if (api.day === 'hang') {
          return new Promise<Response>(() => undefined);
        }
        return reply(api.day ?? { status: 200, body: detail() });
      case 'GET /api/v1/me/corrections':
        return reply({
          status: 200,
          body: {
            items: (status === 'PendingEmployee' ? [ID, OTHER] : [OTHER]).map((correctionId) => ({
              correctionId,
            })),
            nextCursor: null,
          },
        });
      case `POST /api/v1/corrections/${ID}/accept`: {
        const answer = api.accept?.(attempt) ?? {
          status: 200,
          body: {
            correctionId: ID,
            eventId: 'a',
            fromStatus: 'PendingEmployee',
            status: 'Accepted',
            recordedAt: '2026-12-16T18:00:05.000Z',
            appliedAt: '2026-12-16T18:00:05.000Z',
            createdPunchId: null,
          },
        };
        status = answer.status === 200 ? 'Accepted' : status;
        return reply(answer);
      }
      case `POST /api/v1/corrections/${ID}/reject`: {
        const answer = api.reject?.(attempt) ?? {
          status: 200,
          body: {
            correctionId: ID,
            eventId: 'r',
            fromStatus: 'PendingEmployee',
            status: 'Rejected',
            recordedAt: '2026-12-16T18:00:05.000Z',
            counterProposalId: OTHER,
          },
        };
        status = answer.status === 200 ? 'Rejected' : status;
        return reply(answer);
      }
      default:
        return reply(problem(404, 'NotFound'));
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [PATH] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent };
}

const posts = (sent: Sent[], action: 'accept' | 'reject') =>
  sent.filter((each) => each.method === 'POST' && each.path.endsWith(`/${action}`));

const answers = () =>
  screen
    .queryAllByRole('button')
    .map((button) => button.textContent)
    .filter((name) => name === 'Acepto el cambio' || name === 'No acepto');

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

/** Where the draft of "No acepto" of this change is kept for the way to the sign-in (app/drafts.ts), and what it holds. */
const DRAFT = draftKey({ tenantId: 't', userId: ME }, `correction.reject:${ID}`);
const drafted = () => {
  const text = window.sessionStorage.getItem(DRAFT);
  return text === null ? null : (JSON.parse(text) as { fields: unknown }).fields;
};
const SIGN_IN = `/api/v1/bff/login?returnUrl=${encodeURIComponent(PATH)}`;

describe('UX-023 in the web: a change proposed to the worker (09 F-10, D14)', () => {
  it('shows one change at a time: who proposes, the day, recorded against proposed with "(estimada)", the reason, the term and two answers', async () => {
    renderChange(worker);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'RH propone un cambio en tu registro' }),
    ).toBeVisible();
    expect(await screen.findByText('Cambio 1 de 2 por revisar')).toBeVisible();
    expect(screen.getByText('Jornada del Jueves 10/12/2026')).toBeVisible();
    expect(screen.getByText('Esperando tu respuesta')).toBeVisible();
    const values = screen.getByRole('region', { name: 'Valores' });
    // The time recorded offline says "(estimada)" once the day of the worker says so; the proposed one always does (RN-007, D50).
    await waitFor(() => {
      expect(values).toHaveTextContent(
        'Registrado:Inicio de comida 14:00 (estimada) · folio MX-000102',
      );
    });
    expect(values).toHaveTextContent('Propuesto:Inicio de comida 13:50 (estimada)');
    expect(screen.getByText('Falló el kiosco: El kiosco registró la comida tarde.')).toBeVisible();
    expect(screen.getByText('Rosa Méndez, el 15/12/2026 a las 10:00')).toBeVisible();
    expect(
      screen.getByText('Responde a más tardar el Viernes 18/12/2026 a las 23:59 (quedan 2 días).'),
    ).toBeVisible();
    expect(
      screen.getByText(
        'Si aceptas, este será tu registro oficial. Si no aceptas, se queda como estaba y RH verá tu respuesta. El registro original nunca se borra.',
      ),
    ).toBeVisible();
    expect(screen.getByText(/Si no respondes, el cambio no se aplica solo/)).toBeVisible();
    // The same two buttons, always in this order; no "aceptar todas".
    expect(answers()).toEqual(['Acepto el cambio', 'No acepto']);
    expect(screen.queryByRole('button', { name: /todas/i })).toBeNull();
    expect(screen.getByRole('link', { name: 'Revisar el siguiente cambio' })).toHaveAttribute(
      'href',
      `/mi/correcciones/${OTHER}`,
    );
  });

  it('accepts with the hash of what it shows, once with its key, and says when and with which folio', async () => {
    const { sent } = renderChange(worker);

    // Two presses before the page renders again (a double click on a slow device): one request.
    const accept = await screen.findByRole('button', { name: 'Acepto el cambio' });
    fireEvent.click(accept);
    fireEvent.click(accept);

    expect(
      await screen.findByText('Aceptaste el cambio · 16/12/2026 12:00 · Folio MX-000102'),
    ).toBeVisible();
    const [post, ...more] = posts(sent, 'accept');
    expect(more).toHaveLength(0);
    expect(post?.key).toMatch(UUID);
    expect(post?.body).toEqual({ contentSha256: HASH });
    expect(
      await screen.findByText(/Aceptaste este cambio: ahora es tu registro oficial/),
    ).toBeVisible();
    expect(answers()).toEqual([]);
    expect(screen.getByText('Te queda 1 cambio por revisar.')).toBeVisible();
  });

  it('asks to confirm the identity when the policy demands it, and accepting again goes with the same key', async () => {
    const user = userEvent.setup();
    const { sent } = renderChange(worker, {
      accept: (attempt) => (attempt === 1 ? problem(401, 'ReauthenticationRequired') : undefined),
    });

    await user.click(await screen.findByRole('button', { name: 'Acepto el cambio' }));
    expect(
      await screen.findByText(/No se aceptó: tu empresa pide confirmar tu identidad/),
    ).toBeVisible();
    expect(screen.getByRole('button', { name: 'Confirmar mi identidad' })).toBeVisible();
    expect(screen.queryByText(/Aceptaste el cambio/)).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Acepto el cambio' }));
    expect(await screen.findByText(/Aceptaste el cambio ·/)).toBeVisible();
    const [first, second] = posts(sent, 'accept');
    expect(second?.key).toBe(first?.key);
  });

  it('rejects with a comment of 10 or more and, if given, the right time in the zone of the workday as a counterproposal', async () => {
    const user = userEvent.setup();
    const { sent } = renderChange(worker);

    await user.click(await screen.findByRole('button', { name: 'No acepto' }));
    const sheet = screen.getByRole('region', { name: 'No acepto el cambio' });
    expect(within(sheet).getByRole('textbox', { name: /^Por qué no lo aceptas/ })).toHaveFocus();
    await user.click(within(sheet).getByRole('button', { name: 'Enviar mi respuesta' }));
    expect(
      await within(sheet).findByText('Escribe por qué no lo aceptas, de 10 a 1,000 caracteres.', {
        selector: 'p',
      }),
    ).toBeVisible();

    await user.type(
      within(sheet).getByRole('textbox', { name: /^Por qué no lo aceptas/ }),
      COMMENT,
    );
    const time = within(sheet).getByRole('textbox', { name: /^Hora correcta/ });
    expect(time).toHaveAccessibleName(/zona America\/Mexico_City/);
    await user.type(time, '13:50');
    await user.click(within(sheet).getByRole('button', { name: 'Enviar mi respuesta' }));
    expect(
      await within(sheet).findByText(/Es la misma hora que te proponen/, { selector: 'p' }),
    ).toBeVisible();
    expect(posts(sent, 'reject')).toHaveLength(0);

    await user.clear(time);
    await user.type(time, '14:05');
    await user.click(within(sheet).getByRole('button', { name: 'Enviar mi respuesta' }));

    expect(
      await screen.findByText(/Enviaste tu respuesta a RH. Tu hora quedó como solicitud/),
    ).toBeVisible();
    const [post] = posts(sent, 'reject');
    expect(post?.key).toMatch(UUID);
    expect(post?.body).toEqual({
      comment: COMMENT,
      counterProposal: {
        punchType: null,
        occurredAt: '2026-12-10T20:05:00.000Z',
        workdayDate: null,
      },
    });
    expect(posts(sent, 'accept')).toHaveLength(0);
    expect(await screen.findByText(/No aceptaste este cambio/)).toBeVisible();
  });

  it.each([
    [
      'past its term',
      change({ responseDueAt: '2026-12-16T05:59:59.999Z' }),
      'El plazo terminó sin tu respuesta. RH puede aplicar el cambio, pero quedará marcado como no aceptado por ti.',
    ],
    [
      'without an answer',
      change({ status: 'NoResponse' }),
      'El plazo terminó sin tu respuesta. RH puede aplicar el cambio, pero quedará marcado como no aceptado por ti.',
    ],
    [
      'withdrawn',
      change({ status: 'Withdrawn' }),
      'RH retiró esta propuesta. Tu registro no cambió.',
    ],
    [
      'applied without the agreement',
      change({
        status: 'EmployerResolved',
        timeline: [
          step('Proposed', 'PendingEmployee', 'Rosa Méndez'),
          step('EmployerResolved', 'EmployerResolved', 'Rosa Méndez', {
            note: 'La bitácora del kiosco registra la comida a las 13:50.',
            evidence: 'Bitácora del kiosco del 10/12/2026',
          }),
        ],
      }),
      'RH aplicó este cambio sin tu acuerdo. Queda marcado como en disputa.',
    ],
  ])('never accepts by itself: %s, it says so and offers no answer', async (_case, body, text) => {
    const { sent } = renderChange(worker, { detail: { status: 200, body } });

    expect(await screen.findByText(text)).toBeVisible();
    expect(answers()).toEqual([]);
    expect(sent.filter((each) => each.method === 'POST')).toHaveLength(0);
    if (body.status === 'EmployerResolved') {
      expect(
        screen.getByText(
          'Justificación de RH: La bitácora del kiosco registra la comida a las 13:50.',
        ),
      ).toBeVisible();
    }
  });

  it('reads the change again when it changed since it was opened, and says a change that is not theirs as not found', async () => {
    const user = userEvent.setup();
    const first = renderChange(worker, { accept: () => problem(409, 'CorrectionContentMismatch') });

    await user.click(await screen.findByRole('button', { name: 'Acepto el cambio' }));
    expect(
      await screen.findByText(/No se registró: la propuesta cambió desde que la abriste/),
    ).toBeVisible();
    await waitFor(() => {
      expect(
        first.sent.filter(
          (each) => each.method === 'GET' && each.path === `/api/v1/corrections/${ID}`,
        ),
      ).toHaveLength(2);
    });
    vi.unstubAllGlobals();
    document.body.innerHTML = '';

    renderChange(worker, { detail: problem(404, 'NotFound') });
    expect(
      await screen.findByRole('heading', { name: 'No encontramos este cambio' }),
    ).toBeVisible();
  });

  it('shows no time and offers no answer while the zone of the workday is still read (RN-007, D14)', async () => {
    const { sent } = renderChange(worker, { day: 'hang' });

    // The day is asked for once the change is read and shown: from then on, the page waits for its zone.
    await waitFor(() => {
      expect(sent.some((each) => each.path === `/api/v1/me/workdays/${DAY}`)).toBe(true);
    });
    expect(document.querySelector('[aria-busy="true"]')).not.toBeNull();
    expect(screen.queryByRole('heading', { level: 1 })).toBeNull();
    expect(screen.queryByRole('region', { name: 'Valores' })).toBeNull();
    expect(screen.queryByText(/no pudimos leer la zona/)).toBeNull();
    expect(answers()).toEqual([]);
  });

  it('says the session ended when "No acepto" gets a 401, keeps what was written and its key, and keeps it in this tab for the way to the sign-in', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    const { sent } = renderChange(worker, {
      reject: (attempt) => (attempt === 1 ? problem(401, 'Unauthenticated') : undefined),
    });

    await user.click(await screen.findByRole('button', { name: 'No acepto' }));
    const sheet = screen.getByRole('region', { name: 'No acepto el cambio' });
    await user.type(
      within(sheet).getByRole('textbox', { name: /^Por qué no lo aceptas/ }),
      COMMENT,
    );
    await user.type(within(sheet).getByRole('textbox', { name: /^Hora correcta/ }), '14:05');
    await user.click(within(sheet).getByRole('button', { name: 'Enviar mi respuesta' }));

    // 09 §2.5 "Sesión vencida": said at once, in an alert, with the way back; nothing is said as sent.
    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Tu sesión terminó' })).toBeVisible();
    expect(alert).toHaveTextContent(
      'No se envió tu respuesta: tu sesión terminó. Vuelve a entrar para continuar.',
    );
    expect(alert).toHaveTextContent(
      'Guardamos lo que escribiste solo en esta pestaña del navegador, por 15 minutos: al volver lo verás aquí para enviarlo.',
    );
    expect(screen.getByRole('status', { name: 'Resultado de tu respuesta' })).toHaveTextContent('');
    expect(within(sheet).getByRole('textbox', { name: /^Por qué no lo aceptas/ })).toHaveValue(
      COMMENT,
    );
    expect(drafted()).toEqual({ comment: COMMENT, counterDate: DAY, counterTime: '14:05' });
    expect(window.localStorage.length).toBe(0);

    await user.click(within(alert).getByRole('button', { name: 'Volver a entrar' }));
    expect(assign).toHaveBeenCalledWith(SIGN_IN);

    // Signed in again in another tab, the same answer goes with the same key; once recorded, nothing stays in the browser.
    await user.click(within(sheet).getByRole('button', { name: 'Enviar mi respuesta' }));
    expect(
      await screen.findByText(/Enviaste tu respuesta a RH. Tu hora quedó como solicitud/),
    ).toBeVisible();
    const [first, second] = posts(sent, 'reject');
    expect(first?.key).toMatch(UUID);
    expect(second?.key).toBe(first?.key);
    expect(second?.body).toEqual(first?.body);
    expect(drafted()).toBeNull();
  });

  it('asks to confirm the identity if the API asks for it to reject, keeps each change of the draft, and forgets it when cancelled', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderChange(worker, { reject: () => problem(401, 'ReauthenticationRequired') });

    await user.click(await screen.findByRole('button', { name: 'No acepto' }));
    const sheet = screen.getByRole('region', { name: 'No acepto el cambio' });
    const comment = within(sheet).getByRole('textbox', { name: /^Por qué no lo aceptas/ });
    await user.type(comment, COMMENT);
    await user.click(within(sheet).getByRole('button', { name: 'Enviar mi respuesta' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(
      'No se envió tu respuesta: tu empresa pide confirmar tu identidad. Vuelve a entrar; regresarás a este cambio.',
    );
    await user.type(comment, ' Lo dice mi bitácora.');
    expect(drafted()).toEqual({
      comment: `${COMMENT} Lo dice mi bitácora.`,
      counterDate: DAY,
      counterTime: '',
    });
    await user.click(within(alert).getByRole('button', { name: 'Confirmar mi identidad' }));
    expect(assign).toHaveBeenCalledWith(`${SIGN_IN}&reauthenticate=true`);

    await user.click(within(sheet).getByRole('button', { name: 'Cancelar' }));
    expect(drafted()).toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('brings back, unsent, what was written before signing in again, only to that person and only while the change waits for them', async () => {
    const user = userEvent.setup();
    const fields = { comment: COMMENT, counterDate: DAY, counterTime: '14:05' };
    saveDraft({ tenantId: 't', userId: ME }, `correction.reject:${ID}`, fields);
    const other = draftKey({ tenantId: 't', userId: 'someone-else' }, `correction.reject:${ID}`);
    window.sessionStorage.setItem(other, JSON.stringify({ savedAt: NOW.getTime(), fields }));
    const { sent } = renderChange(worker);

    const sheet = await screen.findByRole('region', { name: 'No acepto el cambio' });
    expect(sheet).toHaveTextContent(
      'Recuperamos la respuesta que escribiste antes de volver a entrar. Todavía no se envía: revísala y envíala.',
    );
    expect(within(sheet).getByRole('textbox', { name: /^Por qué no lo aceptas/ })).toHaveValue(
      COMMENT,
    );
    expect(within(sheet).getByRole('textbox', { name: /^Hora correcta/ })).toHaveValue('14:05');
    // Read once: neither this draft nor the one of another person stays in the browser, and nothing was sent.
    await waitFor(() => {
      expect(window.sessionStorage.length).toBe(0);
    });
    expect(posts(sent, 'reject')).toHaveLength(0);

    await user.click(within(sheet).getByRole('button', { name: 'Enviar mi respuesta' }));
    expect(await screen.findByText(/Enviaste tu respuesta a RH/)).toBeVisible();
    expect(posts(sent, 'reject')[0]?.body).toEqual({
      comment: COMMENT,
      counterProposal: {
        punchType: null,
        occurredAt: '2026-12-10T20:05:00.000Z',
        workdayDate: null,
      },
    });
    vi.unstubAllGlobals();
    document.body.innerHTML = '';

    // A change that no longer waits for the person forgets the draft without showing it.
    saveDraft({ tenantId: 't', userId: ME }, `correction.reject:${ID}`, fields);
    renderChange(worker, { detail: { status: 200, body: change({ status: 'Withdrawn' }) } });
    expect(
      await screen.findByText('RH retiró esta propuesta. Tu registro no cambió.'),
    ).toBeVisible();
    expect(screen.queryByRole('region', { name: 'No acepto el cambio' })).toBeNull();
    await waitFor(() => {
      expect(drafted()).toBeNull();
    });
  });

  it('says the session ended when accepting gets a 401 that is not about the identity, and leads to a plain sign-in', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderChange(worker, { accept: () => problem(401, 'Unauthenticated') });

    await user.click(await screen.findByRole('button', { name: 'Acepto el cambio' }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(
      'No se aceptó: tu sesión terminó. Vuelve a entrar para continuar.',
    );
    expect(alert).not.toHaveTextContent('Guardamos');
    await user.click(within(alert).getByRole('button', { name: 'Volver a entrar' }));
    expect(assign).toHaveBeenCalledWith(SIGN_IN);
  });

  it('offers no answer without Correction.RespondOwn, and says it does not know the evidence of the time recorded without the day', async () => {
    renderChange(readerOnly, { day: problem(404, 'NotFound') });

    const values = await screen.findByRole('region', { name: 'Valores' });
    await waitFor(() => {
      expect(values).toHaveTextContent('sin dato de si su hora es estimada');
    });
    expect(values).not.toHaveTextContent('14:00 (estimada)');
    expect(answers()).toEqual([]);
    expect(
      screen.getByText(
        'Fechas en la zona America/Mexico_City: no pudimos leer la zona de tu jornada.',
      ),
    ).toBeVisible();
  });
});
