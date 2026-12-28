import type { MySummaryFiguresView, MySummaryView, WorkdayView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';
import { DAY, workday } from '../../test/workdays';

/**
 * UX-020 in the web of the worker (BLK-F1-027 part 27g-1): "Semana | Mes", the period, its summary (07 GET /me/summary), the week as rows and the
 * month as a calendar with its alternative list, against a fake API of the session, the workdays and the summary.
 */

const sessionOf = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['Employee'],
  permissions,
  permissionsOverOthers: [],
});
// The worker of the matrix (05 §8.5): Punch.ViewOwn for their workdays and Report.View over themselves (S) for their summary.
const worker = sessionOf([
  'Me.View',
  'Punch.Record',
  'Punch.ViewOwn',
  'Punch.ViewReceipt',
  'Agreement.AcceptOwn',
  'Report.View',
]);
// A session that reads its workdays without the summary: nothing tells it the first day of the week.
const withoutSummary = sessionOf(['Me.View', 'Punch.Record', 'Punch.ViewOwn']);

interface Sent {
  path: string;
  search: URLSearchParams;
}

interface Reply {
  status: number;
  body?: unknown;
}

const TODAY = '2026-12-16';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const problem = (status: number, code: string): Reply => ({
  status,
  body: { status, code, traceId: TRACE },
});

/** A day like the 10th on another date, without its flags (or with the ones given). */
const plain = (date: string, overrides: Partial<WorkdayView> = {}): WorkdayView =>
  workday(date, {
    flags: [],
    totals: { ...workday().totals, disputedMinutes: 0 },
    ...overrides,
  });

/**
 * December 2026 up to Wednesday the 16th: a day without marks, one under review, one incomplete, the 10th corrected and in dispute, one corrected, a
 * rest day worked, a holiday worked and today in progress. The 1st to the 6th, the 13th and the 15th have no calculated workday.
 */
const DECEMBER: WorkdayView[] = [
  plain('2026-12-07'),
  plain('2026-12-08', { flags: ['Provisional'] }),
  plain('2026-12-09', { flags: ['Incomplete'] }),
  workday(),
  plain('2026-12-11', { flags: ['Corrected'] }),
  plain('2026-12-12', { dayKind: 'RestDay' }),
  plain('2026-12-14', { isHoliday: true }),
  plain(TODAY, { flags: ['Open'] }),
];

const metric = (numerator: number, provisional = 0, disputed = 0) => ({
  value: numerator,
  numerator,
  denominator: null,
  provisional,
  disputed,
});
const hours = (minutes: number, provisional = 0, disputed = 0) => ({
  value: minutes / 60,
  numerator: minutes,
  denominator: null,
  provisional,
  disputed,
});

/** The figures of a period: 38 h 10 min worked of 46 h scheduled, with a day of each kind; lates, overtime and absences without a source yet. */
const FIGURES: MySummaryFiguresView = {
  days: 6,
  scheduledDays: metric(5),
  workedDays: metric(6),
  scheduledHours: hours(2760, 1, 1),
  workedHours: hours(2290, 1, 1),
  provisionalHours: hours(60, 1, 1),
  disputedHours: hours(60, 1, 1),
  differenceMinutes: -470,
  daysWithoutRecord: metric(1),
  underReviewDays: metric(1),
  correctedDays: metric(2),
  disputedDays: metric(1),
  incompleteDays: metric(1),
  lates: null,
  notifiedLates: null,
  overtimeHours: null,
  authorizedAbsenceDays: null,
};

/** The summary as 07 answers it for the range asked, with its legend of D54. */
function summaryOf(
  search: URLSearchParams,
  weekStart: string,
  figures: MySummaryFiguresView = FIGURES,
): MySummaryView {
  const granularity = search.get('granularity') ?? 'week';
  const from = search.get('from') ?? '';
  const to = search.get('to') ?? '';
  return {
    metricVersion: 'met/v1',
    asOf: '2026-12-16T18:00:00Z',
    dataAsOf: '2026-12-16T17:30:00Z',
    from,
    to,
    granularity,
    weekStart: granularity === 'week' ? weekStart : null,
    notices: ['AuthorizedAbsencesNotRecorded', 'AuthorizedOvertimeNotRecorded', 'SomethingNew'],
    totals: figures,
    periods: [{ start: from, end: to, figures }],
  };
}

interface Api {
  /** GET /me/workdays; by default the days of December inside the range asked. */
  list?: (search: URLSearchParams, read: number) => Reply;
  /** GET /me/workdays/{date}; 404 by default. */
  day?: (date: string) => Reply;
  /** The first day of the week (`weekStart` of the summary of today by week); a function for a failure. */
  weekStart?: string | ((read: number) => Reply);
  /** GET /me/summary of the period shown. */
  summary?: (search: URLSearchParams, read: number) => Reply;
}

function renderApp(session: ReturnType<typeof sessionOf>, path: string, api: Api = {}) {
  const sent: Sent[] = [];
  let lists = 0;
  let weekStarts = 0;
  let summaries = 0;
  vi.stubGlobal('fetch', (url: string) => {
    const parsed = new URL(url, 'https://web.test');
    const search = parsed.searchParams;
    sent.push({ path: parsed.pathname, search });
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

    switch (parsed.pathname) {
      case '/api/v1/bff/session':
        return reply({ status: 200, body: session });
      case '/api/v1/me/workdays': {
        lists += 1;
        const from = search.get('from') ?? '';
        const to = search.get('to') ?? '';
        return reply(
          api.list?.(search, lists) ?? {
            status: 200,
            body: {
              items: DECEMBER.filter((item) => item.workdayDate >= from && item.workdayDate <= to),
              nextCursor: null,
            },
          },
        );
      }
      case '/api/v1/me/summary': {
        const weekStart = api.weekStart ?? 'Monday';
        // The summary of today by week is the one that tells the first day of the week.
        if (search.toString() === `granularity=week&from=${TODAY}&to=${TODAY}`) {
          weekStarts += 1;
          return reply(
            typeof weekStart === 'string'
              ? { status: 200, body: summaryOf(search, weekStart) }
              : weekStart(weekStarts),
          );
        }

        summaries += 1;
        return reply(
          api.summary?.(search, summaries) ?? {
            status: 200,
            body: summaryOf(search, typeof weekStart === 'string' ? weekStart : 'Monday'),
          },
        );
      }
      default: {
        const day = /^\/api\/v1\/me\/workdays\/([^/]+)$/.exec(parsed.pathname);
        if (day !== null) {
          return reply(api.day?.(decodeURIComponent(day[1] ?? '')) ?? problem(404, 'NotFound'));
        }

        return reply(problem(404, 'NotFound'));
      }
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const reads = (sent: Sent[], path: string) =>
  sent.filter((request) => request.path === path).map((request) => request.search.toString());

/** The summaries of a period (not the one that tells the first day of the week). */
const summaries = (sent: Sent[]) =>
  reads(sent, '/api/v1/me/summary').filter(
    (search) => search !== `granularity=week&from=${TODAY}&to=${TODAY}`,
  );

/** The rows of a table: each cell as text, the date (the header of the row) first. */
const rowsOf = (table: HTMLElement) =>
  within(table)
    .getAllByRole('row')
    .slice(1)
    .map((row) => [...row.querySelectorAll('th, td')].map((cell) => cell.textContent));

/** What a definition list says of a term. */
const term = (scope: HTMLElement, label: string) =>
  within(scope).getByText(label, { selector: 'dt' }).nextElementSibling?.textContent;

/** The mark (the icon) of a day of the calendar. */
const markOf = (element: HTMLElement) =>
  element.querySelector('[data-mark]')?.getAttribute('data-mark');

/** Wednesday 16-dic-2026 at 12:00 in Mexico City. */
const NOW = new Date('2026-12-16T18:00:00Z');

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-020 by month: the calendar and its alternative list', () => {
  it('shows the month as a calendar from the first day of the week of the tenant, each day up to today with its icon and its state in words', async () => {
    const { sent } = renderApp(worker, '/mi/historial');

    const calendar = await screen.findByRole('table', { name: 'Calendario de diciembre de 2026' });
    // The month up to today, the first day of the week from the summary of today, and the summary of the month up to today.
    expect(reads(sent, '/api/v1/me/workdays')).toEqual(['from=2026-12-01&to=2026-12-16']);
    expect(reads(sent, '/api/v1/me/summary')).toContain(
      `granularity=week&from=${TODAY}&to=${TODAY}`,
    );
    expect(summaries(sent)).toEqual(['granularity=month&from=2026-12-01&to=2026-12-16']);
    expect(
      within(calendar)
        .getAllByRole('columnheader')
        .map((header) => header.textContent),
    ).toEqual([
      'LunLunes',
      'MarMartes',
      'MiéMiércoles',
      'JueJueves',
      'VieViernes',
      'SábSábado',
      'DomDomingo',
    ]);
    expect(within(calendar).getAllByRole('columnheader', { name: 'Lunes' })).toHaveLength(1);
    // Five weeks from Monday: the 1st is a Tuesday, so the first place of the first week is of November and is left empty.
    const weeks = within(calendar).getAllByRole('row').slice(1);
    expect(weeks).toHaveLength(5);
    expect(
      [...(weeks[0]?.querySelectorAll('td') ?? [])].map((cell) => cell.getAttribute('data-date')),
    ).toEqual([
      null,
      '2026-12-01',
      '2026-12-02',
      '2026-12-03',
      '2026-12-04',
      '2026-12-05',
      '2026-12-06',
    ]);

    // Each day with a workday leads to it, named by its date (the number it shows a word of it, WCAG 2.5.3) and every state of it; its icon is the
    // one it most needs to show.
    const day = (name: string) => within(calendar).getByRole('link', { name });
    expect(day('Jueves 10 de diciembre de 2026: Corregido, En disputa')).toHaveAttribute(
      'href',
      '/mi/historial/2026-12-10',
    );
    expect(markOf(day('Jueves 10 de diciembre de 2026: Corregido, En disputa'))).toBe('dispute');
    expect(markOf(day('Lunes 7 de diciembre de 2026: Sin marcas'))).toBe('calculated');
    expect(markOf(day('Martes 8 de diciembre de 2026: Cálculo provisional'))).toBe('provisional');
    expect(markOf(day('Miércoles 9 de diciembre de 2026: Incompleta'))).toBe('incomplete');
    expect(markOf(day('Viernes 11 de diciembre de 2026: Corregido'))).toBe('corrected');
    expect(markOf(day('Sábado 12 de diciembre de 2026: Descanso'))).toBe('calculated');
    expect(markOf(day('Lunes 14 de diciembre de 2026: Festivo'))).toBe('calculated');
    expect(day('Miércoles 16 de diciembre de 2026: En curso')).toHaveAttribute(
      'aria-current',
      'date',
    );
    expect(markOf(day('Miércoles 16 de diciembre de 2026: En curso'))).toBe('open');
    // A day without a calculated workday says so, and leads nowhere (PA-022-3).
    expect(
      within(calendar).getByText('Martes 1 de diciembre de 2026: Sin jornada calculada'),
    ).toBeInTheDocument();
    expect(within(calendar).queryByRole('link', { name: /^Martes 1 de diciembre/ })).toBeNull();
    expect(
      markOf(calendar.querySelector<HTMLElement>('td[data-date="2026-12-01"]') ?? calendar),
    ).toBe('none');
    // A day still ahead has nothing to tell yet.
    const ahead = calendar.querySelector<HTMLElement>('td[data-date="2026-12-17"]');
    expect(ahead).toHaveTextContent('Jueves 17 de diciembre de 2026');
    expect(ahead?.querySelector('[data-mark]')).toBeNull();
    expect(within(calendar).getAllByRole('link')).toHaveLength(DECEMBER.length);

    const legend = screen.getByRole('list', { name: 'Leyenda del calendario' });
    expect(
      within(legend)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'En disputa',
      'Incompleta',
      'Cálculo provisional',
      'Corregido',
      'En curso',
      'Jornada calculada',
      'Sin jornada calculada',
    ]);
  });

  it('offers the alternative list of the month, with every estimated time as estimated, and announces each change of view', async () => {
    const user = userEvent.setup();
    renderApp(worker, '/mi/historial');

    await screen.findByRole('table', { name: 'Calendario de diciembre de 2026' });
    await user.click(screen.getByRole('button', { name: 'Ver como lista' }));

    expect(screen.queryByRole('table', { name: 'Calendario de diciembre de 2026' })).toBeNull();
    expect(screen.getByText('Ahora ves la lista de días.')).toBeInTheDocument();
    const list = screen.getByRole('table', {
      name: 'Tus jornadas de diciembre de 2026, del primer día al último',
    });
    const rows = rowsOf(list);
    expect(rows).toHaveLength(16);
    expect(rows[0]).toEqual(['Martes 01/12/2026', 'Sin jornada calculada', '—', '—']);
    expect(rows[9]).toEqual([
      'Jueves 10/12/2026',
      '08:57 a 19:00 (estimada)',
      '9 h 18 min',
      'CorregidoEn disputa',
    ]);
    expect(rows[11]).toEqual([
      'Sábado 12/12/2026',
      '08:57 a 19:00 (estimada)',
      '9 h 18 min',
      'Descanso',
    ]);
    expect(rows[13]?.[3]).toBe('Festivo');
    expect(rows[6]?.[3]).toBe('Sin marcas');
    expect(within(list).getByRole('link', { name: 'Jueves 10/12/2026' })).toHaveAttribute(
      'href',
      '/mi/historial/2026-12-10',
    );

    await user.click(screen.getByRole('button', { name: 'Ver como calendario' }));
    expect(
      screen.getByRole('table', { name: 'Calendario de diciembre de 2026' }),
    ).toBeInTheDocument();
    expect(screen.getByText('Ahora ves el calendario.')).toBeInTheDocument();
  });

  it('starts the calendar on Sunday when the week of the tenant does', async () => {
    renderApp(worker, '/mi/historial', { weekStart: 'Sunday' });

    const calendar = await screen.findByRole('table', { name: 'Calendario de diciembre de 2026' });
    expect(
      within(calendar)
        .getAllByRole('columnheader')
        .map((header) => header.querySelector('.sr-only')?.textContent),
    ).toEqual(['Domingo', 'Lunes', 'Martes', 'Miércoles', 'Jueves', 'Viernes', 'Sábado']);
    const first = within(calendar).getAllByRole('row')[1];
    expect(
      [...(first?.querySelectorAll('td') ?? [])].map((cell) => cell.getAttribute('data-date')),
    ).toEqual([null, null, '2026-12-01', '2026-12-02', '2026-12-03', '2026-12-04', '2026-12-05']);
  });

  it('shows the month as its list alone, as before, when the first day of the week cannot be read', async () => {
    renderApp(worker, '/mi/historial', {
      weekStart: () => problem(429, 'RateLimited'),
    });

    expect(
      await screen.findByRole('table', {
        name: 'Tus jornadas de diciembre de 2026, del primer día al último',
      }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('table', { name: /^Calendario/ })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Ver como lista' })).toBeNull();
    // The summary of the month does not need it.
    expect(await screen.findByRole('region', { name: 'Resumen del mes' })).toHaveTextContent(
      '38 h 10 min de 46 h 00 min programadas',
    );
  });
});

describe('UX-020: the summary of the period', () => {
  it('says worked against scheduled, the days without a record (never an absence) and of each state, and what is not calculated yet', async () => {
    renderApp(worker, '/mi/historial');

    const summary = await screen.findByRole('region', { name: 'Resumen del mes' });
    await within(summary).findByText('38 h 10 min de 46 h 00 min programadas');
    expect(term(summary, 'Diferencia con lo programado')).toBe('−7 h 50 min');
    expect(term(summary, 'Días sin registro')).toBe('1');
    // One count of days with a provisional calculation or a punch under review (the union of 07), with its help under its value, never «Días
    // provisionales» (BLK-F1-016 16d; review of #579, answer 1).
    expect(term(summary, 'Días con cálculo provisional o marcajes en revisión')).toBe('1');
    expect(
      within(summary).getByText('Días con cálculo provisional o marcajes en revisión', {
        selector: 'dt',
      }).nextElementSibling?.nextElementSibling,
    ).toHaveTextContent(
      'Cada día cuenta una vez, sea por un cálculo provisional, por un marcaje en revisión o por ambos.',
    );
    expect(within(summary).queryByText(/Días provisionales|Días en revisión/)).toBeNull();
    expect(term(summary, 'Días corregidos')).toBe('2');
    expect(term(summary, 'Días en disputa')).toBe('1');
    expect(term(summary, 'Días incompletos')).toBe('1');
    // Lates and overtime have no source yet (BLK-F2-005, BLK-F2-011): never 0.
    expect(term(summary, 'Retardos')).toBe('Aún no se calculan');
    expect(term(summary, 'Tiempo extra registrado')).toBe('Aún no se registra');
    expect(summary).toHaveTextContent(
      'De lo trabajado, 1 h 00 min está provisional: puede cambiar.',
    );
    expect(summary).toHaveTextContent('De lo trabajado, 1 h 00 min está en disputa.');
    // The legend of D54 (DD-2); a notice this web does not know is left out.
    const notices = within(summary).getByRole('list', { name: 'Avisos del resumen' });
    expect(
      within(notices)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'Las ausencias autorizadas (vacaciones, permisos, incapacidades) aún no se registran aquí: un día programado sin registros cuenta como «Sin registro».',
      'Las horas extra autorizadas aún no se registran: la diferencia es lo trabajado menos lo programado y no son horas extra.',
    ]);
    // The moment of the figures in the zone of reference of the days (05 §2.4), never the one of the device.
    expect(summary).toHaveTextContent('Cifras al 16/12/2026 a las 11:30.');
    // D63: a day without a record is "Sin registro", never "Falta".
    await screen.findByRole('table', { name: 'Calendario de diciembre de 2026' });
    expect(document.body).not.toHaveTextContent(/\bfaltas?\b/i);
  });

  it('says "Sin dato" of a figure without a source, and the lates and the overtime once the API gives them', async () => {
    renderApp(worker, '/mi/historial', {
      summary: (search) => ({
        status: 200,
        body: summaryOf(search, 'Monday', {
          ...FIGURES,
          scheduledHours: null,
          underReviewDays: null,
          lates: metric(2),
          notifiedLates: metric(1),
          overtimeHours: hours(75),
        }),
      }),
    });

    const summary = await screen.findByRole('region', { name: 'Resumen del mes' });
    await within(summary).findByText('38 h 10 min trabajadas');
    expect(term(summary, 'Diferencia con lo programado')).toBe('Sin dato');
    expect(term(summary, 'Días con cálculo provisional o marcajes en revisión')).toBe('Sin dato');
    expect(term(summary, 'Retardos')).toBe('2 (1 avisados)');
    expect(term(summary, 'Tiempo extra registrado')).toBe('1 h 15 min');
  });

  it('says there is nothing to summarize yet in a period without days, with its legend', async () => {
    renderApp(worker, '/mi/historial', {
      list: () => ({ status: 200, body: { items: [], nextCursor: null } }),
      summary: (search) => ({
        status: 200,
        body: summaryOf(search, 'Monday', { ...FIGURES, days: 0 }),
      }),
    });

    const summary = await screen.findByRole('region', { name: 'Resumen del mes' });
    expect(
      await within(summary).findByText('Todavía no hay días que resumir en este periodo.'),
    ).toBeInTheDocument();
    expect(within(summary).queryByText('Días sin registro')).toBeNull();
    expect(within(summary).getByRole('list', { name: 'Avisos del resumen' })).toBeInTheDocument();
    expect(
      await screen.findByRole('heading', { name: 'No hay jornadas calculadas en este mes.' }),
    ).toBeInTheDocument();
  });

  it('shows the standard error with its support code when the summary cannot be read, and "Reintentar" reads it, while the days stay', async () => {
    const user = userEvent.setup();
    renderApp(worker, '/mi/historial', {
      summary: (search, read) =>
        read === 1
          ? problem(429, 'RateLimited')
          : { status: 200, body: summaryOf(search, 'Monday') },
    });

    const summary = await screen.findByRole('region', { name: 'Resumen del mes' });
    expect(await within(summary).findByText('Código: 4BF9-2F35')).toBeInTheDocument();
    expect(
      screen.getByRole('table', { name: 'Calendario de diciembre de 2026' }),
    ).toBeInTheDocument();
    await user.click(within(summary).getByRole('button', { name: 'Reintentar' }));
    expect(
      await within(summary).findByText('38 h 10 min de 46 h 00 min programadas'),
    ).toBeInTheDocument();
  });
});

describe('UX-020 by week', () => {
  it('moves to the week of today, its days from the first day of the week of the tenant up to today and its summary, by week, and back to the month', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderApp(worker, '/mi/historial');

    const modes = await screen.findByRole('group', { name: 'Ver tu historial por' });
    expect(within(modes).getByRole('button', { name: 'Mes' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await user.click(within(modes).getByRole('button', { name: 'Semana' }));

    expect(router.state.location.search).toBe(`?semana=${TODAY}`);
    expect(within(modes).getByRole('button', { name: 'Semana' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    const week = await screen.findByRole('table', {
      name: 'Tus jornadas de la semana del 14/12/2026 al 20/12/2026, del primer día al último',
    });
    expect(reads(sent, '/api/v1/me/workdays').at(-1)).toBe('from=2026-12-14&to=2026-12-16');
    expect(summaries(sent).at(-1)).toBe('granularity=week&from=2026-12-14&to=2026-12-16');
    expect(rowsOf(week)).toEqual([
      ['Lunes 14/12/2026', '08:57 a 19:00 (estimada)', '9 h 18 min', 'Festivo'],
      ['Martes 15/12/2026', 'Sin jornada calculada', '—', '—'],
      ['Miércoles 16/12/2026', '08:57 a 19:00 (estimada)', '9 h 18 min', 'En curso'],
    ]);
    expect(await screen.findByRole('region', { name: 'Resumen de la semana' })).toHaveTextContent(
      '38 h 10 min de 46 h 00 min programadas',
    );
    expect(await screen.findByText('2 jornadas calculadas en esta semana.')).toBeInTheDocument();
    // The week has no calendar.
    expect(screen.queryByRole('button', { name: 'Ver como lista' })).toBeNull();

    await user.click(screen.getByRole('button', { name: 'Periodo anterior' }));
    expect(router.state.location.search).toBe('?semana=2026-12-09');
    const previous = await screen.findByRole('table', {
      name: 'Tus jornadas de la semana del 07/12/2026 al 13/12/2026, del primer día al último',
    });
    expect(reads(sent, '/api/v1/me/workdays').at(-1)).toBe('from=2026-12-07&to=2026-12-13');
    expect(summaries(sent).at(-1)).toBe('granularity=week&from=2026-12-07&to=2026-12-13');
    const rows = rowsOf(previous);
    expect(rows).toHaveLength(7);
    expect(rows[3]).toEqual([
      'Jueves 10/12/2026',
      '08:57 a 19:00 (estimada)',
      '9 h 18 min',
      'CorregidoEn disputa',
    ]);
    expect(within(previous).getByRole('link', { name: 'Jueves 10/12/2026' })).toHaveAttribute(
      'href',
      '/mi/historial/2026-12-10',
    );

    // Back to the month of that week: the current one, so the address goes without it.
    await user.click(within(modes).getByRole('button', { name: 'Mes' }));
    expect(router.state.location.search).toBe('');
    expect(
      await screen.findByRole('table', { name: 'Calendario de diciembre de 2026' }),
    ).toBeInTheDocument();
  });

  it('opens a week of the address from the first day of the week of the tenant, and a past month opens on the week of its first day', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderApp(worker, '/mi/historial?mes=2026-11', {
      weekStart: 'Sunday',
    });

    await screen.findByRole('heading', { name: 'No hay jornadas calculadas en este mes.' });
    expect(summaries(sent)).toEqual(['granularity=month&from=2026-11-01&to=2026-11-30']);
    await user.click(screen.getByRole('button', { name: 'Semana' }));
    expect(router.state.location.search).toBe('?semana=2026-11-01');
    await screen.findByRole('heading', { name: 'No hay jornadas calculadas en esta semana.' });
    expect(reads(sent, '/api/v1/me/workdays').at(-1)).toBe('from=2026-11-01&to=2026-11-07');
    expect(summaries(sent).at(-1)).toBe('granularity=week&from=2026-11-01&to=2026-11-07');
  });

  it('asks nothing for a week still ahead', async () => {
    const { sent } = renderApp(worker, '/mi/historial?semana=2026-12-28');

    expect(
      await screen.findByRole('heading', { name: 'No hay jornadas calculadas en esta semana.' }),
    ).toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/workdays')).toEqual([]);
    expect(summaries(sent)).toEqual([]);
    expect(screen.queryByRole('region', { name: 'Resumen de la semana' })).toBeNull();
  });

  it('says it cannot tell the first day of the week, and "Reintentar" reads it again', async () => {
    const user = userEvent.setup();
    const { sent } = renderApp(worker, `/mi/historial?semana=${DAY}`, {
      weekStart: (read) =>
        read === 1
          ? problem(429, 'RateLimited')
          : {
              status: 200,
              body: summaryOf(
                new URLSearchParams(`granularity=week&from=${TODAY}&to=${TODAY}`),
                'Monday',
              ),
            },
    });

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('No pudimos saber en qué día empieza la semana en tu empresa.');
    expect(reads(sent, '/api/v1/me/workdays')).toEqual([]);
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));
    expect(
      await screen.findByRole('table', {
        name: 'Tus jornadas de la semana del 07/12/2026 al 13/12/2026, del primer día al último',
      }),
    ).toBeInTheDocument();
  });
});

describe('UX-020: the session and the permissions', () => {
  it('says the session ended on a 401, leads to the plain sign-in, and reads nothing again', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    const { sent } = renderApp(worker, '/mi/historial', {
      list: () => problem(401, 'Unauthenticated'),
    });

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Tu sesión terminó');
    expect(alert).toHaveTextContent('Vuelve a entrar para continuar.');
    // Without "Reintentar", the arrows or "Semana | Mes": each would read again and answer 401 once more.
    expect(screen.queryByRole('button', { name: 'Reintentar' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Periodo anterior' })).toBeNull();
    expect(screen.queryByRole('group', { name: 'Ver tu historial por' })).toBeNull();
    expect(screen.queryByRole('region', { name: 'Resumen del mes' })).toBeNull();
    await user.click(within(alert).getByRole('button', { name: 'Volver a entrar' }));
    expect(assign).toHaveBeenCalledWith('/api/v1/bff/login?returnUrl=%2Fmi%2Fhistorial');
    await waitFor(() => {
      expect(summaries(sent)).toHaveLength(1);
    });
    expect(reads(sent, '/api/v1/me/workdays')).toHaveLength(1);
  });

  it('says the session ended on a 401 of a day (UX-021) instead of the error to try again', async () => {
    renderApp(worker, `/mi/historial/${DAY}`, { day: () => problem(401, 'Unauthenticated') });

    expect(await screen.findByRole('alert')).toHaveTextContent('Tu sesión terminó');
    expect(screen.queryByRole('button', { name: 'Reintentar' })).toBeNull();
    expect(screen.getByRole('button', { name: 'Volver a entrar' })).toBeInTheDocument();
  });

  it('is the month as a list without Report.View, and asks nothing of the summary', async () => {
    const { sent } = renderApp(withoutSummary, `/mi/historial?semana=${DAY}`);

    expect(
      await screen.findByRole('table', {
        name: 'Tus jornadas de diciembre de 2026, del primer día al último',
      }),
    ).toBeInTheDocument();
    expect(reads(sent, '/api/v1/me/workdays')).toEqual(['from=2026-12-01&to=2026-12-16']);
    expect(reads(sent, '/api/v1/me/summary')).toEqual([]);
    expect(screen.queryByRole('group', { name: 'Ver tu historial por' })).toBeNull();
    expect(screen.queryByRole('region', { name: /^Resumen/ })).toBeNull();
    expect(screen.queryByRole('table', { name: /^Calendario/ })).toBeNull();
  });

  it('offers no "Descargar mi registro (PDF)" while the certificate does not exist (parts 27f and 27g-2)', async () => {
    renderApp(worker, '/mi/historial');

    await screen.findByRole('table', { name: 'Calendario de diciembre de 2026' });
    expect(screen.queryByText(/PDF|constancia/i)).toBeNull();
  });
});
