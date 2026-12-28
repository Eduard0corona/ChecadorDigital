import type { WorkdayDetail, WorkdayView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import {
  DAY,
  DISPUTED,
  EMPLOYEE,
  ENTRY,
  PENDING,
  detail,
  punchOf,
  punches,
  workday,
} from '../../test/workdays';

/** A session of the tenant: `own` the permissions over the person themselves, `overOthers` the ones over others. */
const sessionOf = (roles: string[], own: string[], overOthers: string[] = []) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles,
  permissions: [...overOthers, ...own],
  permissionsOverOthers: overOthers,
});
// The permissions of the matrix that shape these pages (05 §8.5): Punch.ViewOwn of every worker; Punch.View over others of the manager, HR, payroll,
// the auditor and support, who also hold Report.View (the first day of the week comes from a report).
const worker = sessionOf(
  ['Employee'],
  ['Me.View', 'Punch.Record', 'Punch.ViewOwn', 'Agreement.AcceptOwn'],
);
const hr = sessionOf(
  ['HR'],
  [],
  ['Organization.View', 'Organization.Manage', 'Team.View', 'Punch.View', 'Report.View'],
);
const manager = sessionOf(
  ['Manager', 'Employee'],
  ['Punch.Record', 'Punch.ViewOwn'],
  ['Team.View', 'Punch.View', 'Report.View'],
);
// A manager of a tenant that took Punch.View away from the role, and a person of the platform: no workdays of anybody.
const withoutPunchView = sessionOf(['Manager'], ['Punch.Record'], ['Team.View', 'Report.View']);

interface Sent {
  path: string;
  search: URLSearchParams;
}

interface Reply {
  status: number;
  body?: unknown;
}

interface Api {
  /** GET /me/workdays and GET /employees/{employeeId}/workdays; by default the workdays of 7 to 11-dic inside the range asked. */
  list?: (search: URLSearchParams, read: number) => Reply;
  /** GET /me/workdays/{date} and GET /employees/{employeeId}/workdays/{date}; by default the day of 10-dic, 404 for any other. */
  day?: (date: string, read: number) => Reply;
  /** The first day of the week of the tenant, as `weekStart` of a weekly report says it; a Reply for a failure. */
  weekStart?: string | Reply;
}

const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const notFound: Reply = { status: 404, body: { status: 404, code: 'NotFound' } };

/** Monday 7 to Friday 11-dic, each with the entry and the exit of the 10th on its own date. */
const WEEK = ['2026-12-07', '2026-12-08', '2026-12-09', DAY, '2026-12-11'];
const workdaysOf = (search: URLSearchParams): WorkdayView[] => {
  const from = search.get('from') ?? '';
  const to = search.get('to') ?? '';
  return WEEK.filter((date) => date >= from && date <= to).map((date) =>
    date === DAY
      ? workday()
      : workday(date, { flags: [], totals: { ...workday().totals, disputedMinutes: 0 } }),
  );
};

/** The app at `path` against a fake API of the session, the workdays and the first day of the week. */
function renderApp(session: ReturnType<typeof sessionOf>, path: string, api: Api = {}) {
  const sent: Sent[] = [];
  let lists = 0;
  let days = 0;
  vi.stubGlobal('fetch', (url: string) => {
    const parsed = new URL(url, 'https://web.test');
    sent.push({ path: parsed.pathname, search: parsed.searchParams });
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
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/reports/attendance') {
      const weekStart = api.weekStart ?? 'Monday';
      return reply(
        typeof weekStart === 'string'
          ? { status: 200, body: { weekStart, rows: [], nextCursor: null } }
          : weekStart,
      );
    }

    const list = /^\/api\/v1\/(?:me|employees\/[^/]+)\/workdays$/.exec(parsed.pathname);
    if (list !== null) {
      lists += 1;
      return reply(
        api.list?.(parsed.searchParams, lists) ?? {
          status: 200,
          body: { items: workdaysOf(parsed.searchParams), nextCursor: null },
        },
      );
    }

    const day = /^\/api\/v1\/(?:me|employees\/[^/]+)\/workdays\/([^/]+)$/.exec(parsed.pathname);
    if (day !== null) {
      days += 1;
      const date = decodeURIComponent(day[1] ?? '');
      return reply(
        api.day?.(date, days) ??
          (date === DAY ? { status: 200, body: detail() satisfies WorkdayDetail } : notFound),
      );
    }

    return reply(notFound);
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const reads = (sent: Sent[], path: string) =>
  sent.filter((request) => request.path === path).map((request) => request.search.toString());

/** The rows of a table: each cell as text, the date (the header of the row) first. */
const rowsOf = (table: HTMLElement) =>
  within(table)
    .getAllByRole('row')
    .slice(1)
    .map((row) => [...row.querySelectorAll('th, td')].map((cell) => cell.textContent));

/** What the definition list of the summary says of a term. */
const term = (label: string) =>
  screen.getByText(label, { selector: 'dt' }).nextElementSibling?.textContent;

/** Wednesday 16-dic-2026 at 12:00 in Mexico City. */
const NOW = new Date('2026-12-16T18:00:00Z');

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe('"Mi historial" and UX-021 in the web of the worker', () => {
  it('lists the month of the worker up to today, each date with a workday a link to its day, and moves by month', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderApp(worker, '/mi/historial');

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Mi historial' }),
    ).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).getByRole('link', { name: 'Mi historial' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    const table = await screen.findByRole('table', {
      name: 'Tus jornadas de diciembre de 2026, del primer día al último',
    });
    // From the first day of the month to today, in the zone of reference by the clock of the server.
    expect(reads(sent, '/api/v1/me/workdays')).toEqual(['from=2026-12-01&to=2026-12-16']);
    const rows = rowsOf(table);
    expect(rows).toHaveLength(16);
    expect(rows[0]).toEqual(['Martes 01/12/2026', 'Sin jornada calculada', '—', '—']);
    expect(rows[9]).toEqual([
      'Jueves 10/12/2026',
      '08:57 a 19:00 (estimada)',
      '9 h 18 min',
      'CorregidoEn disputa',
    ]);
    expect(rows[10]).toEqual([
      'Viernes 11/12/2026',
      '08:57 a 19:00 (estimada)',
      '9 h 18 min',
      'Sin marcas',
    ]);
    expect(within(table).getByRole('link', { name: 'Jueves 10/12/2026' })).toHaveAttribute(
      'href',
      '/mi/historial/2026-12-10',
    );
    expect(within(table).queryByRole('link', { name: 'Martes 01/12/2026' })).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Periodo anterior' }));
    expect(router.state.location.search).toBe('?mes=2026-11');
    expect(
      await screen.findByRole('heading', { name: 'No hay jornadas calculadas en este mes.' }),
    ).toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/workdays').at(-1)).toBe('from=2026-11-01&to=2026-11-30');

    // The current month leaves the address; a month still ahead asks nothing.
    await user.click(screen.getByRole('button', { name: 'Periodo siguiente' }));
    expect(router.state.location.search).toBe('');
    await user.click(screen.getByRole('button', { name: 'Periodo siguiente' }));
    expect(router.state.location.search).toBe('?mes=2027-01');
    expect(
      await screen.findByRole('heading', { name: 'No hay jornadas calculadas en este mes.' }),
    ).toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/workdays')).toEqual([
      'from=2026-12-01&to=2026-12-16',
      'from=2026-11-01&to=2026-11-30',
      'from=2026-12-01&to=2026-12-16',
    ]);
  });

  it('opens a day (UX-021): its totals and state, and the timeline as their own, with the history of changes when asked', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderApp(worker, '/mi/historial');

    await user.click(await screen.findByRole('link', { name: 'Jueves 10/12/2026' }));

    expect(router.state.location.pathname).toBe('/mi/historial/2026-12-10');
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Tu jornada del Jueves 10/12/2026' }),
    ).toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/workdays/2026-12-10')).toEqual(['']);
    const summary = await screen.findByRole('region', { name: 'Resumen del día' });
    expect(summary).toHaveTextContent('De 08:57 a 19:00 (estimada)');
    expect(within(summary).getByText('Corregido')).toBeInTheDocument();
    expect(within(summary).getByText('En disputa')).toBeInTheDocument();
    expect(term('Tipo de día')).toBe('Laboral');
    expect(term('Modalidad')).toBe('Presencial');
    expect(term('Tipo de jornada')).toBe('Diurna');
    expect(term('Programado')).toBe('9 h 00 min');
    expect(term('Tiempo trabajado')).toBe('9 h 18 min');
    expect(term('De lo trabajado, en disputa')).toBe('1 h 00 min');
    // A total in 0 says nothing: it is not shown.
    expect(screen.queryByText('Tiempo nocturno', { selector: 'dt' })).toBeNull();
    expect(summary).toHaveTextContent('Calculada el 14/12/2026 a las 11:11.');

    const timeline = screen.getByRole('region', { name: 'Registros del día' });
    expect(within(timeline).getByText('Aplicada sin tu acuerdo · en disputa')).toBeInTheDocument();
    expect(timeline).toHaveTextContent('Tu nota: Fui al banco por la comida.');
    // UX-022 is not in the web yet (`PA-022-14`): no "¿Algo está mal?"; nor any action on someone else's behalf. Each correction leads to its page
    // (UX-023, part 22d): to answer the one that waits for her, to read the other.
    expect(screen.queryByText(/Algo está mal/)).toBeNull();
    expect(screen.queryByText(/Proponer corrección/)).toBeNull();
    expect(
      within(timeline).getByRole('link', { name: 'Revisar y responder este cambio' }),
    ).toHaveAttribute('href', `/mi/correcciones/${PENDING}`);
    expect(within(timeline).getByRole('link', { name: 'Ver este cambio' })).toHaveAttribute(
      'href',
      `/mi/correcciones/${DISPUTED}`,
    );

    expect(screen.queryByRole('list', { name: 'Historial de la corrección' })).toBeNull();
    await user.click(screen.getByRole('button', { name: 'Ver historial de cambios' }));
    expect(screen.getAllByRole('list', { name: 'Historial de la corrección' })).toHaveLength(2);
    expect(
      screen.getByRole('button', { name: 'Ocultar historial de cambios' }),
    ).toBeInTheDocument();

    expect(screen.getByRole('link', { name: 'Volver a Mi historial' })).toHaveAttribute(
      'href',
      '/mi/historial?mes=2026-12',
    );
  });

  it('shows a break punched without a type apart, as «Pausa sin clasificar · cálculo provisional», with the break of the schedule it leaves pending', async () => {
    // RN-026 (BLK-F1-016 16b): from 14:10 to 14:20 without a type, inside the meal of 14:00 to 15:00; not deducted, not credited as the meal.
    const untyped = workday(DAY, {
      flags: ['Provisional', 'UnclassifiedBreakPending'],
      unclassifiedBreaks: [{ start: '2026-12-10T20:10:00.000Z', end: '2026-12-10T20:20:00.000Z' }],
      pendingBreaks: [
        {
          type: 'Meal',
          windowStart: '2026-12-10T20:00:00.000Z',
          windowEnd: '2026-12-10T21:00:00.000Z',
          expectedMinutes: 30,
        },
      ],
      totals: { ...workday().totals, unclassifiedBreakMinutes: 10 },
    });
    renderApp(worker, `/mi/historial/${DAY}`, {
      day: () => ({ status: 200, body: detail({ workdays: [untyped] }) }),
    });

    const summary = await screen.findByRole('region', { name: 'Resumen del día' });
    expect(within(summary).getByText('Pausa sin clasificar')).toBeInTheDocument();
    // The real closed time of the break, never presented as its provisional part of the time worked.
    expect(term('Duración real de pausas sin clasificar')).toBe('10 min');
    const list = within(summary).getByRole('list', {
      name: 'Pausas sin clasificar · cálculo provisional',
    });
    expect(
      within(list)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'Pausa sin clasificar de 14:10 a 14:20',
      'Pendiente de clasificar: la pausa de Comida del horario, de 14:00 a 15:00 (30 min).',
    ]);
  });

  it('says nothing of breaks without a type for a workday calculated before they were known (null), never «0 min»', async () => {
    const older = workday(DAY, {
      unclassifiedBreaks: null,
      pendingBreaks: null,
      totals: { ...workday().totals, unclassifiedBreakMinutes: null },
    });
    renderApp(worker, `/mi/historial/${DAY}`, {
      day: () => ({ status: 200, body: detail({ workdays: [older] }) }),
    });

    const summary = await screen.findByRole('region', { name: 'Resumen del día' });
    expect(within(summary).queryByText(/sin clasificar/)).toBeNull();
  });

  it('says there is no calculated workday that day (404)', async () => {
    renderApp(worker, '/mi/historial/2026-12-12');
    expect(
      await screen.findByRole('heading', { name: 'No hay una jornada calculada de ese día.' }),
    ).toBeInTheDocument();
  });

  it('does not ask the API for a date that does not exist', async () => {
    const { sent } = renderApp(worker, '/mi/historial/2026-02-30');
    expect(
      await screen.findByRole('heading', { name: 'No hay una jornada calculada de ese día.' }),
    ).toBeInTheDocument();
    expect(sent.filter((request) => request.path.startsWith('/api/v1/me/workdays'))).toEqual([]);
  });

  it('shows the standard error with its support code when the day cannot be read, and "Reintentar" reads it', async () => {
    const user = userEvent.setup();
    renderApp(worker, '/mi/historial/2026-12-10', {
      day: (_, read) =>
        read === 1
          ? { status: 429, body: { status: 429, code: 'RateLimited', traceId: TRACE } }
          : { status: 200, body: detail() },
    });

    expect(await screen.findByText('Código: 4BF9-2F35')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));
    expect(await screen.findByRole('region', { name: 'Resumen del día' })).toBeInTheDocument();
  });

  it('shows the list of the month empty when the API has no workday in it', async () => {
    renderApp(worker, '/mi/historial', {
      list: () => ({ status: 200, body: { items: [], nextCursor: null } }),
    });
    expect(
      await screen.findByRole('heading', { name: 'No hay jornadas calculadas en este mes.' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('table')).toBeNull();
  });

  it('answers the informative page to whoever opens it without Punch.ViewOwn, and asks the API nothing', async () => {
    const { sent } = renderApp(withoutPunchView, '/mi/historial/2026-12-10');
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
    expect(sent.filter((request) => request.path.includes('workdays'))).toEqual([]);
  });
});

/** A stray end of a break at 16:00 out of sequence (RN-022): kept with its status, in no segment, and named by its incident. */
const STRAY = '0190a000-0000-7000-8000-000000000305';

/**
 * The day of 10-dic with its workday `Provisional` for the causes given (RN-031; BLK-F1-016 16d): its entry "en revisión" now, a stray end of a break
 * out of sequence (valid or "en revisión"), and a break without its type of a workday that knows it. Without any, an older workday whose cause is
 * unknown: the flag alone, no break known (null) and every punch valid.
 */
function provisionalDay({
  underReview = false,
  outOfSequence,
  untyped = false,
}: {
  underReview?: boolean;
  outOfSequence?: 'Valid' | 'UnderReview';
  untyped?: boolean;
}): WorkdayDetail {
  const status = underReview ? 'UnderReview' : 'Valid';
  const base = workday();
  const entry = base.segments[0]?.start;
  const segments = base.segments.map((segment) => ({
    ...segment,
    start: entry === null || entry === undefined ? null : { ...entry, status },
  }));
  const strayPunch = {
    ...punchOf(ENTRY),
    punchId: STRAY,
    folio: 'MX-000105',
    original: { ...punchOf(ENTRY).original, type: 'BreakEnd', occurredAt: '2026-12-10T22:00:00Z' },
    inForce: { ...punchOf(ENTRY).inForce, type: 'BreakEnd', occurredAt: '2026-12-10T22:00:00Z' },
    status: outOfSequence ?? 'Valid',
  };
  return detail({
    workdays: [
      workday(DAY, {
        segments,
        flags: [
          'Provisional',
          'Corrected',
          'Disputed',
          ...(untyped ? ['UnclassifiedBreakPending'] : []),
        ],
        incidents:
          outOfSequence === undefined
            ? []
            : [
                {
                  code: 'OutOfSequence',
                  punchType: null,
                  punchId: STRAY,
                  breakType: null,
                  expectedMinutes: null,
                  overMinutes: null,
                },
              ],
        unclassifiedBreaks: untyped
          ? [{ start: '2026-12-10T21:00:00.000Z', end: '2026-12-10T21:10:00.000Z' }]
          : null,
        pendingBreaks: untyped ? [] : null,
        totals: {
          ...base.totals,
          provisionalMinutes: underReview ? 558 : untyped ? 10 : 0,
          unclassifiedBreakMinutes: untyped ? 10 : null,
        },
      }),
    ],
    punches: [
      ...punches().map((punch) => (punch.punchId === ENTRY ? { ...punch, status } : punch)),
      ...(outOfSequence === undefined ? [] : [strayPunch]),
    ],
  });
}

describe('RN-031 «Cálculo provisional» by cause in the web (BLK-F1-016 16d)', () => {
  /** The day of the worker with its summary: the general badge, the causes and the badges of the punches. */
  async function summaryOf(day: WorkdayDetail) {
    renderApp(worker, `/mi/historial/${DAY}`, { day: () => ({ status: 200, body: day }) });
    const summary = await screen.findByRole('region', { name: 'Resumen del día' });
    return {
      summary,
      causes: [...summary.querySelectorAll('[data-cause]')].map((cause) => cause.textContent),
      group: within(summary).queryByRole('group', { name: /^Cálculo provisional/ }),
    };
  }

  it.each([
    [
      { underReview: true },
      ['Marcaje en revisión'],
      'Cálculo provisional: marcaje en revisión',
      '9 h 18 min',
    ],
    [
      { outOfSequence: 'UnderReview' as const },
      ['Marcaje en revisión', 'Secuencia por corregir'],
      'Cálculo provisional: marcaje en revisión y secuencia por corregir',
      null,
    ],
    [
      { untyped: true },
      ['Pausa sin clasificar'],
      'Cálculo provisional: pausa sin clasificar',
      '10 min',
    ],
  ])(
    'says «Cálculo provisional» with each cause its day proves, never «En revisión» for the workday (%o)',
    async (causes, expected, name, minutes) => {
      const { summary, causes: shown, group } = await summaryOf(provisionalDay(causes));

      expect(group).not.toBeNull();
      expect(group).toHaveAccessibleName(name);
      expect(within(group ?? summary).getByText('Cálculo provisional')).toBeInTheDocument();
      expect(shown).toEqual(expected);
      // The badge of the workday never takes the word of the status of a punch, which is in the timeline only.
      expect(within(summary).queryByText('En revisión')).toBeNull();
      // Its minutes are «Tiempo trabajado provisional» whatever the cause, shown only when there are some (a punch out of sequence adds none),
      // never «en revisión» (review of #579, answer 1).
      if (minutes === null) {
        expect(within(summary).queryByText('Tiempo trabajado provisional')).toBeNull();
      } else {
        expect(term('Tiempo trabajado provisional')).toBe(minutes);
      }

      expect(within(summary).queryByText('De lo trabajado, en revisión')).toBeNull();
    },
  );

  it('says the three causes together, each once, under one name', async () => {
    const { summary, causes, group } = await summaryOf(
      provisionalDay({ underReview: true, outOfSequence: 'Valid', untyped: true }),
    );

    expect(causes).toEqual([
      'Marcaje en revisión',
      'Secuencia por corregir',
      'Pausa sin clasificar',
    ]);
    expect(group).toHaveAccessibleName(
      'Cálculo provisional: marcaje en revisión, secuencia por corregir y pausa sin clasificar',
    );
    // The break without its type is one of the causes, not a chip of its own as well.
    expect(within(summary).getAllByText('Pausa sin clasificar')).toHaveLength(1);
    expect(summary.querySelector('[data-flag="UnclassifiedBreakPending"]')).toBeNull();
  });

  it('says «Secuencia por corregir» and never «Marcaje en revisión» when the punch out of sequence was validated but the order is still broken', async () => {
    const { causes, group } = await summaryOf(provisionalDay({ outOfSequence: 'Valid' }));

    expect(causes).toEqual(['Secuencia por corregir']);
    expect(group).toHaveAccessibleName('Cálculo provisional: secuencia por corregir');
    // The status of the punch keeps its own badge in the timeline: valid.
    const timeline = screen.getByRole('region', { name: 'Registros del día' });
    expect(within(timeline).queryByText('En revisión')).toBeNull();
  });

  it('keeps the badge «En revisión» of the punch itself in the timeline, apart from the cause of the workday', async () => {
    await summaryOf(provisionalDay({ underReview: true }));

    const timeline = screen.getByRole('region', { name: 'Registros del día' });
    expect(within(timeline).getAllByText('En revisión')).toHaveLength(1);
  });

  it('says «Cálculo provisional» alone for an older workday whose cause is unknown (null), never a cause guessed from its minutes', async () => {
    const older = provisionalDay({});
    const [first] = older.workdays;
    const day = {
      ...older,
      workdays:
        first === undefined
          ? []
          : [{ ...first, totals: { ...first.totals, provisionalMinutes: 558 } }],
    };
    const { summary, causes, group } = await summaryOf(day);

    expect(within(summary).getByText('Cálculo provisional')).toBeInTheDocument();
    expect(causes).toEqual([]);
    expect(group).toBeNull();
    expect(
      within(summary).queryByText(/sin clasificar|por corregir|Marcaje en revisión/),
    ).toBeNull();
  });

  it('shows no badge of a provisional calculation for a workday that is not provisional, even with a punch under review', async () => {
    const day = detail({
      punches: punches().map((punch) =>
        punch.punchId === ENTRY ? { ...punch, status: 'UnderReview' } : punch,
      ),
    });
    const { summary, causes } = await summaryOf(day);

    expect(within(summary).queryByText('Cálculo provisional')).toBeNull();
    expect(causes).toEqual([]);
  });

  it('says «Cálculo provisional» alone in the list of the month, which never guesses a cause', async () => {
    const provisional = provisionalDay({
      underReview: true,
      outOfSequence: 'UnderReview',
    }).workdays;
    renderApp(worker, '/mi/historial', {
      list: () => ({ status: 200, body: { items: provisional, nextCursor: null } }),
    });

    const table = await screen.findByRole('table', {
      name: 'Tus jornadas de diciembre de 2026, del primer día al último',
    });
    expect(rowsOf(table)[9]?.[3]).toBe('Cálculo provisionalCorregidoEn disputa');
    expect(within(table).queryByRole('group')).toBeNull();
  });
});

describe('UX-055 in the web of managers and HR', () => {
  const WEEK_PATH = `/personas/${EMPLOYEE}/jornada`;
  const LIST = `/api/v1/employees/${EMPLOYEE}/workdays`;

  it('shows the workdays of a worker by week, from the first day of the week of the tenant, and moves by week', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderApp(hr, `${WEEK_PATH}?semana=${DAY}`);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Jornada de un trabajador' }),
    ).toBeInTheDocument();
    const table = await screen.findByRole('table', {
      name: 'Jornadas de la semana del 07/12/2026 al 13/12/2026, del primer día al último',
    });
    // The first day of the week comes from the tenant (a weekly report of today), never a constant.
    expect(reads(sent, '/api/v1/reports/attendance')).toEqual([
      'from=2026-12-16&to=2026-12-16&granularity=week&limit=1',
    ]);
    expect(reads(sent, LIST)).toEqual(['from=2026-12-07&to=2026-12-13']);
    expect(rowsOf(table).map((row) => row[0])).toEqual([
      'Lunes 07/12/2026',
      'Martes 08/12/2026',
      'Miércoles 09/12/2026',
      'Jueves 10/12/2026',
      'Viernes 11/12/2026',
      'Sábado 12/12/2026',
      'Domingo 13/12/2026',
    ]);
    expect(within(table).getByRole('link', { name: 'Jueves 10/12/2026' })).toHaveAttribute(
      'href',
      `${WEEK_PATH}/2026-12-10`,
    );
    expect(screen.getByText('5 jornadas calculadas en esta semana.')).toHaveAttribute(
      'aria-live',
      'polite',
    );
    expect(screen.getByText('07/12 – 13/12/2026')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Periodo siguiente' }));
    expect(router.state.location.search).toBe('?semana=2026-12-17');
    // The week in progress, up to today.
    expect(
      await screen.findByRole('heading', { name: 'No hay jornadas calculadas en esta semana.' }),
    ).toBeInTheDocument();
    expect(reads(sent, LIST).at(-1)).toBe('from=2026-12-14&to=2026-12-16');
    expect(screen.getByText('0 jornadas calculadas en esta semana.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Periodo anterior' }));
    expect(router.state.location.search).toBe('?semana=2026-12-10');
    expect(await screen.findByRole('link', { name: 'Jueves 10/12/2026' })).toBeInTheDocument();
  });

  it('starts the week on the day of the tenant (a Sunday), and says so when it cannot tell it', async () => {
    const { sent } = renderApp(hr, `${WEEK_PATH}?semana=${DAY}`, { weekStart: 'Sunday' });
    expect(
      await screen.findByRole('table', {
        name: 'Jornadas de la semana del 06/12/2026 al 12/12/2026, del primer día al último',
      }),
    ).toBeInTheDocument();
    expect(reads(sent, LIST)).toEqual(['from=2026-12-06&to=2026-12-12']);
  });

  it('says when the first day of the week cannot be read, asks nothing of the worker, and "Reintentar" reads it', async () => {
    const user = userEvent.setup();
    let failing = true;
    const { sent } = renderApp(hr, WEEK_PATH, {
      get weekStart(): string | Reply {
        return failing
          ? { status: 429, body: { status: 429, code: 'RateLimited', traceId: TRACE } }
          : 'Monday';
      },
    });

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No pudimos saber en qué día empieza la semana en tu empresa.',
    );
    expect(reads(sent, LIST)).toEqual([]);
    failing = false;
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));
    expect(screen.getByText('14/12 – 20/12/2026')).toBeInTheDocument();
    expect(
      await screen.findByRole('heading', { name: 'No hay jornadas calculadas en esta semana.' }),
    ).toBeInTheDocument();
    expect(reads(sent, LIST)).toEqual(['from=2026-12-14&to=2026-12-16']);
  });

  it('opens a day with the evidence of each punch and every step of each correction, and no "Proponer corrección" without its permissions', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderApp(manager, `${WEEK_PATH}?semana=${DAY}`);

    await user.click(await screen.findByRole('link', { name: 'Jueves 10/12/2026' }));

    expect(router.state.location.pathname).toBe(`${WEEK_PATH}/2026-12-10`);
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Jornada del Jueves 10/12/2026' }),
    ).toBeInTheDocument();
    expect(reads(sent, `${LIST}/2026-12-10`)).toEqual(['']);
    const timeline = await screen.findByRole('region', { name: 'Registros del día' });
    expect(
      within(timeline).getByText('Aplicada sin acuerdo del trabajador · en disputa'),
    ).toBeInTheDocument();
    expect(timeline).toHaveTextContent('Nota del trabajador: Fui al banco por la comida.');
    expect(
      within(timeline).getAllByRole('list', { name: 'Historial de la corrección' }),
    ).toHaveLength(2);
    expect(timeline).toHaveTextContent(
      'Origen de la hora registrada: la del servidor al recibirlo.',
    );
    // RF-COR-002 CA2: without the permissions of the proposal (this manager's policy does not grant them), the button does not exist.
    expect(screen.queryByRole('button', { name: /Proponer corrección/ })).toBeNull();
    expect(screen.queryByRole('link', { name: /Proponer corrección/ })).toBeNull();

    expect(screen.getByRole('link', { name: 'Ver la semana' })).toHaveAttribute(
      'href',
      `${WEEK_PATH}?semana=2026-12-10`,
    );
  });

  it('says "No encontrada o fuera de tu alcance" for a 404 of the week or of the day, never telling which', async () => {
    renderApp(hr, WEEK_PATH, { list: () => notFound });
    expect(
      await screen.findByRole('heading', { name: 'No encontrada o fuera de tu alcance.' }),
    ).toBeInTheDocument();
    expect(
      screen.getByText('La persona o el día no existen, o no están a tu alcance.'),
    ).toBeInTheDocument();
  });

  it('says the same of a day out of the scope', async () => {
    renderApp(hr, `${WEEK_PATH}/2026-12-09`);
    expect(
      await screen.findByRole('heading', { name: 'No encontrada o fuera de tu alcance.' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('region', { name: 'Registros del día' })).toBeNull();
  });

  it('answers the informative page to whoever opens it without Punch.View, and asks the API nothing', async () => {
    const { sent } = renderApp(withoutPunchView, `${WEEK_PATH}/2026-12-10`);
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
    expect(sent.filter((request) => request.path.includes('workdays'))).toEqual([]);
  });
});

describe('the neutral link of N-14 (PA-021-27)', () => {
  it('takes /employees/{employeeId}/workdays/{workdayDate} to the day of UX-055, replacing it in the history', async () => {
    const { sent, router } = renderApp(manager, `/employees/${EMPLOYEE}/workdays/2026-12-10`);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Jornada del Jueves 10/12/2026' }),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe(`/personas/${EMPLOYEE}/jornada/2026-12-10`);
    expect(router.state.historyAction).toBe('REPLACE');
    await waitFor(() => {
      expect(reads(sent, `/api/v1/employees/${EMPLOYEE}/workdays/2026-12-10`)).toEqual(['']);
    });
  });

  it('keeps the permission of UX-055 on the way: without Punch.View, the informative page', async () => {
    const { sent, router } = renderApp(
      withoutPunchView,
      `/employees/${EMPLOYEE}/workdays/2026-12-10`,
    );
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe(`/personas/${EMPLOYEE}/jornada/2026-12-10`);
    expect(sent.filter((request) => request.path.includes('workdays'))).toEqual([]);
  });
});
