import type {
  TimesheetDayView,
  TimesheetDetail,
  TimesheetListItem,
  TimesheetPunchView,
  TimesheetWorkdayView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

const ME = '0190a000-0000-7000-8000-000000000001';
const EMPLOYEE = '0190a000-0000-7000-8000-000000000201';
const ID = '0190d000-0000-7000-8000-0000000000a1';
const NEWER = '0190d000-0000-7000-8000-0000000000a2';
const OLDER = '0190d000-0000-7000-8000-0000000000a0';
const CASE = '0190d000-0000-7000-8000-0000000000c1';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const PATH = `/mi/semana/${ID}`;
const HASH = 'q'.repeat(43);
const ZONE = 'America/Mexico_City';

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
// PermissionMatrix, column S: the worker reads their summaries, answers them and reads their own workdays.
const worker = sessionOf(['Timesheet.View', 'Timesheet.RespondOwn', 'Punch.ViewOwn']);
const readerOnly = sessionOf(['Timesheet.View', 'Punch.ViewOwn']);

/** Wednesday 16-dic-2026 at 12:00 in Mexico City. */
const NOW = new Date('2026-12-16T18:00:00Z');

let punchNumber = 0;
const punch = (
  type: string,
  occurredAt: string,
  overrides: Partial<TimesheetPunchView> = {},
): TimesheetPunchView => {
  punchNumber += 1;
  return {
    punchId: `0190a000-0000-7000-8000-0000000003${String(punchNumber).padStart(2, '0')}`,
    type,
    occurredAt,
    status: 'Valid',
    isEstimated: false,
    ...overrides,
  };
};

const workday = (
  punches: TimesheetPunchView[],
  overrides: Partial<TimesheetWorkdayView> = {},
): TimesheetWorkdayView => ({
  ordinal: 1,
  dayKind: 'Workday',
  isHoliday: false,
  punches,
  scheduledMinutes: 540,
  effectiveMinutes: 0,
  provisionalMinutes: 0,
  disputedMinutes: 0,
  flags: [],
  incidents: [],
  ...overrides,
});

const day = (
  date: string,
  workdays: TimesheetWorkdayView[],
  corrections: TimesheetDayView['corrections'] = [],
): TimesheetDayView => ({ date, workdays, corrections });

/**
 * The week of 7 to 13-dic-2026 in Mexico City (UTC-6): Monday 08:58 to 18:02; Tuesday with an entry recorded offline (an estimate) and an exit under
 * review; Wednesday without any workday; Thursday with a correction HR applied without her agreement; Friday a workday without punches; Saturday her
 * rest day without punches; Sunday nothing.
 */
const days = (): TimesheetDayView[] => [
  day('2026-12-07', [
    workday(
      [punch('ClockIn', '2026-12-07T14:58:00.000Z'), punch('ClockOut', '2026-12-08T00:02:00.000Z')],
      { effectiveMinutes: 544 },
    ),
  ]),
  day('2026-12-08', [
    workday(
      [
        punch('ClockIn', '2026-12-08T15:11:00.000Z', { isEstimated: true }),
        punch('ClockOut', '2026-12-09T00:05:00.000Z', { status: 'UnderReview' }),
      ],
      { effectiveMinutes: 534, provisionalMinutes: 534, flags: ['Provisional'] },
    ),
  ]),
  day('2026-12-09', []),
  day(
    '2026-12-10',
    [
      workday(
        [
          punch('ClockIn', '2026-12-10T14:57:00.000Z'),
          punch('ClockOut', '2026-12-11T00:10:00.000Z'),
        ],
        { effectiveMinutes: 553, disputedMinutes: 10, flags: ['Corrected', 'Disputed'] },
      ),
    ],
    [{ correctionId: '0190c000-0000-7000-8000-0000000000d1', status: 'EmployerResolved' }],
  ),
  day('2026-12-11', [workday([], { flags: ['Incomplete'] })]),
  day('2026-12-12', [workday([], { dayKind: 'RestDay', scheduledMinutes: 0 })]),
  day('2026-12-13', []),
];

/** Version 1 of that week, delivered on Monday 14 at 00:00 there, with five natural days to answer (until Saturday 19 at 23:59:59.999). */
const version = (overrides: Partial<TimesheetDetail> = {}): TimesheetDetail => ({
  timesheetId: ID,
  weekStart: '2026-12-07',
  version: 1,
  status: 'Pending',
  contentSha256: HASH,
  generatedAt: '2026-12-14T06:00:00.000Z',
  deliveredAt: '2026-12-14T06:00:00.000Z',
  responseDueAt: '2026-12-20T05:59:59.999Z',
  supersededById: null,
  content: {
    v: 1,
    employeeId: EMPLOYEE,
    weekStart: '2026-12-07',
    days: days(),
    version: 1,
    chainHead: { seq: 41, entryHash: 'e'.repeat(43) },
  },
  answer: null,
  objectionCase: null,
  ...overrides,
});

const item = (overrides: Partial<TimesheetListItem>): TimesheetListItem => ({
  timesheetId: ID,
  weekStart: '2026-12-07',
  version: 1,
  status: 'Pending',
  deliveredAt: '2026-12-14T06:00:00.000Z',
  responseDueAt: '2026-12-20T05:59:59.999Z',
  supersededById: null,
  ...overrides,
});

interface Sent {
  method: string;
  path: string;
  search: string;
  key: string | null;
  body: unknown;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

interface Api {
  /** The detail at each read; the last one is repeated. */
  details?: Reply[];
  list?: Reply[];
  /** `GET /me/workdays` of the week: the zone; without workdays, none. */
  workdays?: Reply;
  acknowledge?: (attempt: number) => Reply | 'offline' | undefined;
  object?: (attempt: number) => Reply | 'offline' | undefined;
}

const problem = (status: number, code: string, headers?: Record<string, string>): Reply => ({
  status,
  body: { status, code, traceId: TRACE },
  ...(headers === undefined ? {} : { headers }),
});

const zoneOfWeek: Reply = {
  status: 200,
  body: {
    items: ['2026-12-07', '2026-12-08', '2026-12-10'].map((workdayDate) => ({
      workdayDate,
      referenceTimeZone: ZONE,
    })),
    nextCursor: null,
  },
};

/** The app at `path` against a fake API of the session, the versions, the workdays of the week and the two answers. */
function renderWeek(session: ReturnType<typeof sessionOf>, api: Api = {}, path = PATH) {
  const sent: Sent[] = [];
  let status = 'Pending';
  let answer: TimesheetDetail['answer'] = null;
  let objectionCase: TimesheetDetail['objectionCase'] = null;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    sent.push({
      method,
      path: parsed.pathname,
      search: parsed.search,
      key: new Headers(init.headers).get('Idempotency-Key'),
      body: typeof init.body === 'string' ? JSON.parse(init.body) : undefined,
    });
    const attempt = sent.filter(
      (each) => each.method === method && each.path === parsed.pathname,
    ).length;
    const reply = ({ status: code, body, headers }: Reply) =>
      Promise.resolve(
        new Response(body === undefined ? null : JSON.stringify(body), {
          status: code,
          headers: {
            ...(body === undefined
              ? {}
              : { 'content-type': code < 400 ? 'application/json' : 'application/problem+json' }),
            ...headers,
          },
        }),
      );
    const answered = (
      result: Reply | 'offline' | undefined,
      fallback: Reply,
      after: () => void,
    ) => {
      if (result === 'offline') {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      const chosen = result ?? fallback;
      if (chosen.status === 200) {
        after();
      }

      return reply(chosen);
    };
    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: session });
      case `GET /api/v1/me/timesheets/${ID}`: {
        const given = api.details?.[Math.min(attempt, api.details.length) - 1];
        return reply(given ?? { status: 200, body: version({ status, answer, objectionCase }) });
      }
      case 'GET /api/v1/me/timesheets':
        return reply(
          api.list?.[Math.min(attempt, api.list.length) - 1] ?? {
            status: 200,
            body: { items: [], nextCursor: null },
          },
        );
      case 'GET /api/v1/me/workdays':
        return reply(api.workdays ?? zoneOfWeek);
      case `POST /api/v1/me/timesheets/${ID}/acknowledge`:
        return answered(
          api.acknowledge?.(attempt),
          { status: 200, body: { timesheetId: ID, status: 'Acknowledged' } },
          () => {
            status = 'Acknowledged';
            answer = {
              response: 'Acknowledged',
              recordedAt: '2026-12-16T18:00:05.000Z',
              objectedDates: null,
            };
          },
        );
      case `POST /api/v1/me/timesheets/${ID}/object`:
        return answered(
          api.object?.(attempt),
          {
            status: 200,
            body: { timesheetId: ID, status: 'Objected', objectionCaseId: CASE, objectedDays: 2 },
          },
          () => {
            status = 'Objected';
            answer = {
              response: 'Objected',
              recordedAt: '2026-12-16T18:00:05.000Z',
              objectedDates: ['2026-12-08', '2026-12-10'],
            };
            objectionCase = { objectionCaseId: CASE, status: 'Open' };
          },
        );
      default:
        return reply(problem(404, 'NotFound'));
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent };
}

const posts = (sent: Sent[], action: 'acknowledge' | 'object') =>
  sent.filter((each) => each.method === 'POST' && each.path.endsWith(`/${action}`));

const ANSWERS = ['Sí, estoy de acuerdo', 'No, quiero objetar'];
const answers = () =>
  screen
    .queryAllByRole('button')
    .map((button) => button.textContent)
    .filter((name) => ANSWERS.includes(name));

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-024 in the web: the list of the weekly summaries of the worker (09 §3.2 /mi/semana)', () => {
  it('lists every version as the API orders it, each leading to its page, from the menu of the worker', async () => {
    const { sent } = renderWeek(
      worker,
      {
        list: [
          {
            status: 200,
            body: {
              items: [
                item({ timesheetId: NEWER, version: 2 }),
                item({ status: 'Superseded', supersededById: NEWER }),
                item({ timesheetId: OLDER, weekStart: '2026-11-30', status: 'Acknowledged' }),
              ],
              nextCursor: null,
            },
          },
        ],
      },
      '/mi/semana',
    );

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Mi resumen semanal' }),
    ).toBeVisible();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).getByRole('link', { name: 'Mi resumen semanal' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    const links = await screen.findAllByRole('link', { name: /^Semana del / });
    expect(links.map((link) => [link.textContent, link.getAttribute('href')])).toEqual([
      ['Semana del 07/12/2026 al 13/12/2026 · Versión 2', `/mi/semana/${NEWER}`],
      ['Semana del 07/12/2026 al 13/12/2026 · Versión 1', `/mi/semana/${ID}`],
      ['Semana del 30/11/2026 al 06/12/2026 · Versión 1', `/mi/semana/${OLDER}`],
    ]);
    const rows = screen.getAllByRole('listitem').filter((row) => row.closest('main') !== null);
    expect(rows.map((row) => row.lastElementChild?.textContent)).toEqual([
      'Espera tu respuesta',
      'Reemplazado por una versión nueva',
      'Estuviste de acuerdo',
    ]);
    const read = sent.find((each) => each.path === '/api/v1/me/timesheets');
    expect(read?.search).toBe('?limit=50');
  });

  it('says that there are none yet', async () => {
    renderWeek(worker, {}, '/mi/semana');
    expect(
      await screen.findByRole('heading', { name: 'Todavía no tienes resúmenes semanales' }),
    ).toBeVisible();
  });

  it('reads the next page with the cursor of the API', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(
      worker,
      {
        list: [
          { status: 200, body: { items: [item({})], nextCursor: 'c2' } },
          { status: 200, body: { items: [item({ timesheetId: OLDER })], nextCursor: null } },
        ],
      },
      '/mi/semana',
    );

    await user.click(await screen.findByRole('button', { name: 'Ver más resúmenes' }));
    expect(await screen.findAllByRole('link', { name: /^Semana del / })).toHaveLength(2);
    expect(
      sent.filter((each) => each.path === '/api/v1/me/timesheets').map((each) => each.search),
    ).toEqual(['?limit=50', '?limit=50&cursor=c2']);
    expect(screen.queryByRole('button', { name: 'Ver más resúmenes' })).toBeNull();
  });
});

describe('UX-024 in the web: one version of the weekly summary (09 F-12, RN-188, D14, D29)', () => {
  it('shows the week, the version, the totals, every day with "Sin registro" where there is no punch, the notices, the term and two answers', async () => {
    renderWeek(worker);

    expect(
      await screen.findByRole('heading', {
        level: 1,
        name: 'Tu semana del 07/12/2026 al 13/12/2026',
      }),
    ).toBeVisible();
    expect(screen.getByText('Versión 1, entregada el 14/12/2026 a las 00:00')).toBeVisible();
    expect(screen.getByText('Espera tu respuesta')).toBeVisible();
    expect(screen.getByText(`Fechas y horas en la zona ${ZONE}.`)).toBeVisible();
    const totals = screen.getByRole('region', { name: 'Totales de la semana' });
    expect(totals).toHaveTextContent('Trabajado27 h 11 min');
    expect(totals).toHaveTextContent('Programado36 h');
    expect(totals).toHaveTextContent('Por confirmar8 h 54 min');
    expect(totals).toHaveTextContent('En disputa10 min');
    // What the document does not calculate is said, never shown as zero.
    expect(within(totals).getByText(/no los mostramos en cero/)).toBeVisible();
    expect(screen.getByText('Incluye 1 registro en revisión.')).toBeVisible();
    expect(screen.getByText('Incluye 1 cambio en disputa.')).toBeVisible();
    expect(screen.getByText(/no es una hora certificada/)).toBeVisible();

    const week = within(screen.getByRole('region', { name: 'Tus días' })).getAllByRole('listitem');
    expect(week.map((each) => each.textContent)).toEqual([
      'Lunes 07/12/202608:58 a 18:02Total 9 h 04 min',
      'Martes 08/12/202609:11 (estimada) a 18:05Total 8 h 54 minEn revisiónRegistro en revisión',
      'Miércoles 09/12/2026Sin registro',
      'Jueves 10/12/202608:57 a 18:10Total 9 h 13 minCorregidoEn disputaCambio en disputa',
      'Viernes 11/12/2026Sin registro',
      'Sábado 12/12/2026Sin registro · Descanso',
      'Domingo 13/12/2026Sin registro',
    ]);
    expect(
      screen.getByText(
        'Responde antes del Sábado 19/12/2026 a las 23:59 (quedan 3 días). Si no respondes, quedará «sin respuesta»: nunca lo damos por aceptado.',
      ),
    ).toBeVisible();
    expect(
      screen.getByRole('heading', { level: 2, name: '¿Estás de acuerdo con este registro?' }),
    ).toBeVisible();
    // The same two buttons, always in this order.
    expect(answers()).toEqual(ANSWERS);
  });

  it('agrees with the hash of what it shows, once with its key, and shows the answer the API recorded', async () => {
    const { sent } = renderWeek(worker);

    const agree = await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' });
    // Two presses before the page renders again (a double click on a slow device): one request.
    fireEvent.click(agree);
    fireEvent.click(agree);

    expect(
      await screen.findByText('Listo: dijiste que estás de acuerdo con la versión 1 de tu semana.'),
    ).toBeVisible();
    const [post, ...more] = posts(sent, 'acknowledge');
    expect(more).toHaveLength(0);
    expect(post?.key).toMatch(UUID);
    expect(post?.body).toEqual({ contentSha256: HASH });
    expect(answers()).toEqual([]);
    await waitFor(() => {
      expect(screen.getByText('Estuviste de acuerdo')).toBeVisible();
    });
  });

  it('objects only with at least one day, and sends the days chosen in the order of the week', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker);

    await user.click(await screen.findByRole('button', { name: 'No, quiero objetar' }));
    const sheet = screen.getByRole('region', { name: 'Objetar tu semana' });
    const legend = within(sheet).getByRole('group', { name: '¿Qué días quieres objetar?' });
    expect(within(legend).getAllByRole('checkbox')).toHaveLength(7);
    await user.click(within(sheet).getByRole('button', { name: 'Enviar objeción' }));
    expect(within(sheet).getByRole('alert')).toHaveTextContent(
      'Marca al menos un día para objetar.',
    );
    expect(posts(sent, 'object')).toHaveLength(0);

    await user.click(within(sheet).getByRole('checkbox', { name: 'Jueves 10/12/2026' }));
    await user.click(within(sheet).getByRole('checkbox', { name: 'Martes 08/12/2026' }));
    await user.click(within(sheet).getByRole('checkbox', { name: 'Lunes 07/12/2026' }));
    await user.click(within(sheet).getByRole('checkbox', { name: 'Lunes 07/12/2026' }));
    await user.click(within(sheet).getByRole('button', { name: 'Enviar objeción' }));

    expect(await screen.findByText('Listo: enviaste tu objeción de 2 días a RH.')).toBeVisible();
    const [post, ...more] = posts(sent, 'object');
    expect(more).toHaveLength(0);
    expect(post?.key).toMatch(UUID);
    expect(post?.body).toEqual({
      contentSha256: HASH,
      days: [{ date: '2026-12-08' }, { date: '2026-12-10' }],
    });
    expect(
      await screen.findByText(
        'Objetaste esta versión el 16/12/2026 a las 12:00. Días objetados: Martes 08/12/2026, Jueves 10/12/2026.',
      ),
    ).toBeVisible();
    expect(screen.getByText('Objeción en revisión por RH.')).toBeVisible();
    expect(answers()).toEqual([]);
  });

  it('says that a newer version replaced this one, leads to it and never offers to answer it', async () => {
    renderWeek(worker, {
      details: [
        {
          status: 200,
          body: version({
            status: 'Superseded',
            supersededById: NEWER,
            answer: {
              response: 'Acknowledged',
              recordedAt: '2026-12-15T16:00:00.000Z',
              objectedDates: null,
            },
          }),
        },
      ],
    });

    expect(
      await screen.findByRole('heading', {
        level: 2,
        name: 'Hay una versión más nueva de este resumen',
      }),
    ).toBeVisible();
    expect(screen.getByRole('link', { name: 'Ver la versión más nueva' })).toHaveAttribute(
      'href',
      `/mi/semana/${NEWER}`,
    );
    // The answer of the replaced version stays as its evidence (RN-169).
    expect(
      screen.getByText('Estuviste de acuerdo con esta versión el 15/12/2026 a las 10:00.'),
    ).toBeVisible();
    expect(answers()).toEqual([]);
    expect(screen.queryByText(/Responde antes del/)).toBeNull();
  });

  it('says when a version 2 updated the summary', async () => {
    renderWeek(worker, {
      details: [
        { status: 200, body: version({ version: 2, generatedAt: '2026-12-15T18:30:00.000Z' }) },
      ],
    });

    expect(
      await screen.findByText(
        'Actualizamos tu resumen el 15/12/2026 porque cambió tu registro de esa semana. Las versiones anteriores se conservan.',
      ),
    ).toBeVisible();
    expect(answers()).toEqual(ANSWERS);
  });

  it('is "Sin respuesta" once the term ended, also before the job writes it, and never accepted', async () => {
    renderWeek(worker, {
      details: [{ status: 200, body: version({ responseDueAt: '2026-12-16T05:59:59.999Z' }) }],
    });

    expect(
      await screen.findByText(
        'Sin respuesta: el plazo terminó sin que respondieras. Nunca lo damos por aceptado.',
      ),
    ).toBeVisible();
    expect(answers()).toEqual([]);
    expect(screen.queryByText(/Responde antes del/)).toBeNull();
  });

  it('shows an answered version as it stands: NoResponse, and an objection whose case HR resolved', async () => {
    renderWeek(worker, {
      details: [
        {
          status: 200,
          body: version({
            status: 'Objected',
            answer: {
              response: 'Objected',
              recordedAt: '2026-12-15T16:00:00.000Z',
              objectedDates: ['2026-12-09'],
            },
            objectionCase: { objectionCaseId: CASE, status: 'Resolved' },
          }),
        },
      ],
    });

    expect(await screen.findByText('RH ya resolvió tu objeción.')).toBeVisible();
    expect(screen.getByText(/Días objetados: Miércoles 09\/12\/2026\./)).toBeVisible();
    expect(answers()).toEqual([]);
  });

  it('does not offer the answers to a session that cannot give them', async () => {
    renderWeek(readerOnly);

    expect(await screen.findByRole('heading', { level: 1, name: /^Tu semana del/ })).toBeVisible();
    expect(answers()).toEqual([]);
    expect(screen.getByText('Esta versión ya no espera tu respuesta.')).toBeVisible();
  });

  it('says so when the zone of the week is not known, and reads times in the zone of reference', async () => {
    renderWeek(worker, { workdays: { status: 200, body: { items: [], nextCursor: null } } });

    expect(
      await screen.findByText(
        'Fechas y horas en la zona America/Mexico_City: no pudimos leer la zona de tus jornadas de esa semana.',
      ),
    ).toBeVisible();
  });

  it('says that a version that is not theirs or does not exist was not found', async () => {
    renderWeek(worker, { details: [problem(404, 'NotFound')] });

    expect(
      await screen.findByRole('heading', { level: 2, name: 'No encontramos este resumen' }),
    ).toBeVisible();
    expect(answers()).toEqual([]);
  });

  it('keeps the answer and its key while the same key is still running (409 with Retry-After): the other answer waits', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker, {
      acknowledge: (attempt) =>
        attempt === 1 ? problem(409, 'Conflict', { 'retry-after': '2' }) : undefined,
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu respuesta todavía se está procesando.',
    );
    expect(screen.getByRole('button', { name: 'No, quiero objetar' })).toBeDisabled();

    await user.click(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(
      await screen.findByText('Listo: dijiste que estás de acuerdo con la versión 1 de tu semana.'),
    ).toBeVisible();
    const [first, second] = posts(sent, 'acknowledge');
    expect(second?.key).toBe(first?.key);
  });

  it('says that an answer whose confirmation was lost was recorded (409 without Retry-After) and reads the version again', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker, {
      acknowledge: () => problem(409, 'Conflict'),
      details: [
        { status: 200, body: version() },
        {
          status: 200,
          body: version({
            status: 'Acknowledged',
            answer: {
              response: 'Acknowledged',
              recordedAt: '2026-12-16T17:59:00.000Z',
              objectedDates: null,
            },
          }),
        },
      ],
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(
      await screen.findByText(
        'Tu respuesta ya se había registrado, pero se perdió su confirmación. Mostramos el resumen al día.',
      ),
    ).toBeVisible();
    expect(screen.queryByRole('alert')).toBeNull();
    expect(answers()).toEqual([]);
    expect(posts(sent, 'acknowledge')).toHaveLength(1);
    await waitFor(() => {
      expect(
        sent.filter((each) => each.method === 'GET' && each.path === `/api/v1/me/timesheets/${ID}`),
      ).toHaveLength(2);
    });
  });

  it('keeps the objection, its days and its key when no answer arrived or the week was busy, and sends the same again', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker, {
      object: (attempt) =>
        attempt === 1 ? 'offline' : attempt === 2 ? problem(409, 'TimesheetBusy') : undefined,
    });

    await user.click(await screen.findByRole('button', { name: 'No, quiero objetar' }));
    const sheet = screen.getByRole('region', { name: 'Objetar tu semana' });
    await user.click(within(sheet).getByRole('checkbox', { name: 'Jueves 10/12/2026' }));
    await user.click(within(sheet).getByRole('button', { name: 'Enviar objeción' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No sabemos si se registró tu respuesta: no hubo conexión.',
    );
    // Frozen: the days and the other answer wait for the outcome.
    expect(within(sheet).getByRole('checkbox', { name: 'Martes 08/12/2026' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Sí, estoy de acuerdo' })).toBeDisabled();

    await user.click(within(sheet).getByRole('button', { name: 'Enviar objeción' }));
    expect(await screen.findByText(/se estaba actualizando/)).toBeVisible();
    await user.click(within(sheet).getByRole('button', { name: 'Enviar objeción' }));
    expect(await screen.findByText('Listo: enviaste tu objeción de 2 días a RH.')).toBeVisible();

    const sentObjections = posts(sent, 'object');
    expect(sentObjections).toHaveLength(3);
    expect(new Set(sentObjections.map((each) => each.key)).size).toBe(1);
    expect(sentObjections.map((each) => each.body)).toEqual(
      Array(3).fill({ contentSha256: HASH, days: [{ date: '2026-12-10' }] }),
    );
  });

  it('reads the version again after a 409 TimesheetContentMismatch and shows the newer one, never answering the old one', async () => {
    const user = userEvent.setup();
    const { sent } = renderWeek(worker, {
      acknowledge: () => problem(409, 'TimesheetContentMismatch'),
      details: [
        { status: 200, body: version() },
        { status: 200, body: version({ status: 'Superseded', supersededById: NEWER }) },
      ],
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No se registró: tu resumen cambió desde que lo abriste.',
    );
    expect(await screen.findByRole('link', { name: 'Ver la versión más nueva' })).toHaveAttribute(
      'href',
      `/mi/semana/${NEWER}`,
    );
    expect(answers()).toEqual([]);
    expect(posts(sent, 'acknowledge')).toHaveLength(1);
  });

  it('reads the version again after a 422 InvalidStateTransition (already answered or out of term)', async () => {
    const user = userEvent.setup();
    renderWeek(worker, {
      acknowledge: () => problem(422, 'InvalidStateTransition'),
      details: [
        { status: 200, body: version() },
        {
          status: 200,
          body: version({
            status: 'NoResponse',
            answer: {
              response: 'NoResponse',
              recordedAt: '2026-12-16T17:59:00.000Z',
              objectedDates: null,
            },
          }),
        },
      ],
    });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No se registró: este resumen ya no espera tu respuesta',
    );
    expect(
      await screen.findByText(
        'Sin respuesta: el plazo terminó sin que respondieras. Nunca lo damos por aceptado.',
      ),
    ).toBeVisible();
    expect(answers()).toEqual([]);
  });

  it('says that the session ended on a 401 and leads to the sign-in', async () => {
    const user = userEvent.setup();
    renderWeek(worker, { acknowledge: () => problem(401, 'Unauthenticated') });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(
      await screen.findByText(
        'No se envió tu respuesta: tu sesión terminó. Vuelve a entrar para continuar.',
      ),
    ).toBeVisible();
    expect(screen.getByRole('button', { name: 'Volver a entrar' })).toBeVisible();
  });

  it('writes nothing about the worker in the console', async () => {
    const log = vi.spyOn(console, 'log');
    const warn = vi.spyOn(console, 'warn');
    const error = vi.spyOn(console, 'error');
    const user = userEvent.setup();
    renderWeek(worker, { acknowledge: () => problem(500, 'InternalError') });

    await user.click(await screen.findByRole('button', { name: 'Sí, estoy de acuerdo' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No sabemos si se registró tu respuesta: el servidor no respondió bien.',
    );
    const written = [...log.mock.calls, ...warn.mock.calls, ...error.mock.calls].flat().join(' ');
    expect(written).not.toContain(EMPLOYEE);
    expect(written).not.toContain(HASH);
  });
});
