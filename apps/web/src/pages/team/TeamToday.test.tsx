import type { TeamTodayCounters, TeamTodayPerson, TeamTodayView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';
import { bytesOf } from '../../test/bytesOf';
import { TODAY_REFRESH_MS } from '../home/dashboard';

const ME = '0190a000-0000-7000-8000-000000000001';

/** A session of the tenant with the permissions given, over others; `own` are the ones the person holds only for themselves. */
const tenantSession = (roles: string[], permissions: string[], own: string[] = []) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles,
  permissions: [...permissions, ...own],
  permissionsOverOthers: permissions,
});
// The permissions of each role that shape the page (05 §8.5, PermissionMatrix): Team.Export is of the manager, HR and the administrator; support only
// reads.
const manager = tenantSession(
  ['Manager', 'Employee'],
  ['Team.View', 'Team.Export', 'Report.View'],
  ['Punch.Record'],
);
const support = tenantSession(['Support'], ['Team.View']);
const hr = tenantSession(
  ['HR'],
  ['Organization.View', 'Organization.Manage', 'Team.View', 'Team.Export', 'Report.View'],
);
const auditor = tenantSession(['Auditor'], ['Organization.View', 'Report.View']);

const counters = (overrides: Partial<TeamTodayCounters> = {}): TeamTodayCounters => ({
  scheduled: 4,
  present: 2,
  working: 1,
  onBreak: 1,
  late: null,
  lateNotified: null,
  notRegistered: 1,
  absentJustified: null,
  traveling: null,
  remote: 1,
  underReview: 1,
  alerts: null,
  ...overrides,
});

const id = (n: number) => `0190a000-0000-7000-8000-0000000001${String(n).padStart(2, '0')}`;

const person = (
  n: number,
  overrides: Partial<TeamTodayPerson> & Pick<TeamTodayPerson, 'state'>,
): TeamTodayPerson => ({
  employeeId: id(n),
  displayName: null,
  initials: null,
  firstClockIn: null,
  expectedStart: null,
  workMode: 'OnSite',
  flags: [],
  local: { referenceTimeZone: 'America/Mexico_City', firstClockIn: null, expectedStart: null },
  ...overrides,
});

// The team of 10-dic at 09:00 in Mexico City (15:00 UTC), by urgency as the API orders it.
const bruno = person(1, {
  displayName: 'Bruno Sánchez',
  initials: 'BS',
  state: 'NotRegistered',
  expectedStart: '2026-12-10T14:30:00Z',
  flags: ['WithoutAgreement'],
});
const carla = person(2, {
  displayName: 'Carla Ruiz',
  initials: 'CR',
  state: 'Pending',
  expectedStart: '2026-12-10T16:00:00Z',
  workMode: 'Remote',
});
const ana = person(3, {
  displayName: 'Ana López',
  initials: 'AL',
  state: 'Working',
  firstClockIn: '2026-12-10T14:57:00Z',
  expectedStart: '2026-12-10T15:00:00Z',
  flags: ['UnderReview'],
});
// A worker of a work site in Tijuana: her hours in her zone.
const diego = person(4, {
  displayName: 'Diego Mora',
  initials: 'DM',
  state: 'OnBreak',
  firstClockIn: '2026-12-10T15:02:00Z',
  workMode: 'Field',
  flags: ['MissingPunch'],
  local: { referenceTimeZone: 'America/Tijuana', firstClockIn: '07:02', expectedStart: null },
});
const elena = person(5, {
  displayName: 'Elena Paz',
  initials: 'EP',
  state: 'Finished',
  firstClockIn: '2026-12-10T12:00:00Z',
});
// Organization no longer has the name of this one.
const nameless = person(6, { state: 'NotScheduled' });
const team = [bruno, carla, ana, diego, elena, nameless];

const view = (overrides: Partial<TeamTodayView> = {}): TeamTodayView => ({
  asOf: '2026-12-10T15:00:00Z',
  date: '2026-12-10',
  metricVersion: 'met/v1',
  shift: null,
  counters: counters(),
  shifts: [
    { start: '09:00', people: 4 },
    { start: '22:00', people: 2 },
  ],
  people: team,
  nextCursor: null,
  ...overrides,
});

interface Sent {
  path: string;
  search: URLSearchParams;
  headers: Headers;
}

interface Reply {
  status: number;
  body?: unknown;
  /** A body sent as it is (the bytes of a CSV), instead of JSON. */
  raw?: Uint8Array<ArrayBuffer>;
  headers?: Record<string, string>;
}

interface Api {
  /** GET /team/today, for each read (1, 2, …) with its query and the If-None-Match it sent; by default the team with the ETag W/"a". */
  today?: (read: number, search: URLSearchParams, ifNoneMatch: string | null) => Reply;
  /** GET /team/today/export, for each attempt (1, 2, …); by default the CSV of the list. */
  export?: (attempt: number, search: URLSearchParams) => Reply;
}

const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';

/** The CSV the API writes (32e-2): UTF-8 with its BOM, CR LF, the accents of es-MX. */
const CSV = new Uint8Array([
  0xef,
  0xbb,
  0xbf,
  ...new TextEncoder().encode(
    'Id del trabajador,Trabajador,Estado\r\n0190a000-0000-7000-8000-000000000101,Bruno Sánchez,Sin registrar\r\n',
  ),
]);

const csvReply = (name: string): Reply => ({
  status: 200,
  raw: CSV,
  headers: {
    'content-type': 'text/csv; charset=utf-8',
    'content-disposition': `attachment; filename=${name}; filename*=UTF-8''${name}`,
    'cache-control': 'no-store',
  },
});

/** The app at a path against a fake API of the session, the list of today and its CSV. */
function renderTeam(session: ReturnType<typeof tenantSession>, api: Api = {}, path = '/equipo') {
  const sent: Sent[] = [];
  let reads = 0;
  let exports = 0;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const parsed = new URL(url, 'https://web.test');
    const headers = new Headers(init.headers);
    sent.push({ path: parsed.pathname, search: parsed.searchParams, headers });
    const reply = ({ status, body, raw, headers: extra = {} }: Reply) => {
      const json = body === undefined ? null : JSON.stringify(body);
      return Promise.resolve(
        new Response(raw ?? json, {
          status,
          headers: new Headers({
            ...(json === null
              ? {}
              : { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' }),
            ...extra,
          }),
        }),
      );
    };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/team/today') {
      reads += 1;
      return reply(
        api.today?.(reads, parsed.searchParams, headers.get('if-none-match')) ?? {
          status: 200,
          body: view(),
          headers: { etag: 'W/"a"' },
        },
      );
    }

    if (parsed.pathname === '/api/v1/team/today/export') {
      exports += 1;
      return reply(
        api.export?.(exports, parsed.searchParams) ?? csvReply('REP-003_2026-12-10.csv'),
      );
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const listReads = (sent: Sent[]) => sent.filter((request) => request.path === '/api/v1/team/today');
const exportReads = (sent: Sent[]) =>
  sent.filter((request) => request.path === '/api/v1/team/today/export');

/** The names of the counters, as a screen reader says them. */
/** What a screen reader says of each counter: its aria-label, or else its own text without the parts hidden from it (a filter, KpiTile). */
const tileNames = () =>
  within(screen.getByRole('list', { name: 'Contadores' }))
    .getAllByRole('listitem')
    .map((item) => {
      const tile = item.firstElementChild;
      const label = tile?.getAttribute('aria-label');
      if (tile === null || label !== null) {
        return label;
      }
      const said = tile.cloneNode(true) as Element;
      for (const hidden of said.querySelectorAll('[aria-hidden="true"]')) {
        hidden.remove();
      }
      return said.textContent;
    });

/** The rows of the table: the name (the header of the row) and each cell, as text. */
const rows = () =>
  within(
    screen.getByRole('table', {
      name: 'Personas de tu equipo hoy, de la más urgente a la menos urgente',
    }),
  )
    .getAllByRole('row')
    .slice(1)
    .map((row) => [...row.querySelectorAll('th, td')].map((cell) => cell.textContent));

/** 10-dic at 09:00:20 in Mexico City: the list of 09:00 is 20 s old. */
const NOW = new Date('2026-12-10T15:00:20Z');

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-050 "Mi equipo hoy" in the web', () => {
  it('is the start page of a manager (S19): the counters of the scope and the people by urgency, with the words of UX-050', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(NOW);
    const { sent, router } = renderTeam(manager, {}, '/');

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Mi equipo hoy' }),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/equipo');
    // 09 §3.4: "Mi equipo hoy — página de inicio del jefe", in place of "Inicio".
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Mi equipo hoy', 'Mi jornada', 'Reportes', 'Descargas']);
    expect(within(nav).getByRole('link', { name: 'Mi equipo hoy' })).toHaveAttribute(
      'aria-current',
      'page',
    );

    await screen.findByRole('list', { name: 'Contadores' });
    // UX-050 A11y: each counter with its whole label ("Sin registrar: 3 personas"); the ones in null have no source (S2) and no tile.
    expect(tileNames()).toEqual([
      'Programados: 4 personas',
      'Presentes: 2 personas, 1 trabajando · 1 en pausa. Filtrar la lista',
      'Sin registrar: 1 persona. Filtrar la lista',
      'Remotos: 1 persona',
      'En revisión: 1 persona. Filtrar la lista',
    ]);
    expect(screen.getByText(/^10\/12\/2026 ·/)).toHaveTextContent(
      '10/12/2026 · Actualizado hace 20 s',
    );

    expect(rows()).toEqual([
      [
        'BSBruno Sánchez',
        'Sin registrar',
        'Entrada programada 08:30',
        'Presencial',
        'Sin convenio aceptado',
      ],
      ['CRCarla Ruiz', 'Por llegar', 'Entrada programada 10:00', 'Remoto', 'Ninguna'],
      ['ALAna López', 'Trabajando', 'Entrada 08:57', 'Presencial', 'En revisión'],
      ['DMDiego Mora', 'En pausa', 'Entrada 07:02', 'Campo', 'Marcaje faltante'],
      ['EPElena Paz', 'Salió', 'Entrada 06:00', 'Presencial', 'Ninguna'],
      ['Nombre no disponible', 'No programado hoy', 'Sin hora', 'Presencial', 'Ninguna'],
    ]);
    expect(
      screen.getByText('Las horas son las de la zona del centro de trabajo de cada persona.'),
    ).toBeInTheDocument();
    // The initials are decoration: the row is named by the name alone.
    expect(screen.getByRole('rowheader', { name: 'Bruno Sánchez' })).toBeInTheDocument();
    // S17 (22b): without Punch.View no person links to UX-055; "Sin registrar" is never "Falta".
    expect(within(screen.getByRole('table')).queryAllByRole('link')).toEqual([]);
    expect(document.body).not.toHaveTextContent(/Falta/);

    // The whole team of the scope, the first page, without any choice and nothing of a person in the address.
    expect(listReads(sent).map((request) => request.search.toString())).toEqual(['']);
    expect(listReads(sent)[0]?.headers.get('if-none-match')).toBeNull();
    expect(screen.getByRole('button', { name: 'Exportar lista (CSV)' })).toBeInTheDocument();
  });

  it('filters the people already read when a counter is touched, says so in words, and shows everybody again', async () => {
    const user = userEvent.setup();
    renderTeam(manager);

    await screen.findByRole('list', { name: 'Contadores' });
    // Programados has no filter: whether a person counts depends on whether their start already came (MET-005).
    expect(screen.getByRole('group', { name: 'Programados: 4 personas' })).toBeInTheDocument();

    const notRegistered = screen.getByRole('button', {
      name: 'Sin registrar: 1 persona. Filtrar la lista',
    });
    expect(notRegistered).toHaveAttribute('aria-pressed', 'false');
    await user.click(notRegistered);

    expect(notRegistered).toHaveAttribute('aria-pressed', 'true');
    expect(notRegistered).toHaveTextContent('Filtro aplicado');
    expect(
      screen.getByRole('button', {
        name: 'Sin registrar: 1 persona. Filtro aplicado. Filtrar la lista',
        pressed: true,
      }),
    ).toBe(notRegistered);
    expect(notRegistered).toHaveFocus();
    expect(rows().map((row) => row[0])).toEqual(['BSBruno Sánchez']);
    expect(screen.getByText('Solo «Sin registrar»: 1 de 6 personas cargadas.')).toBeInTheDocument();

    // Another counter replaces the filter: Presentes are those working or on a break.
    const present = screen.getByRole('button', { name: /^Presentes: 2 personas/ });
    await user.click(present);
    expect(notRegistered).toHaveAttribute('aria-pressed', 'false');
    expect(notRegistered).not.toHaveTextContent('Filtro aplicado');
    expect(rows().map((row) => row[0])).toEqual(['ALAna López', 'DMDiego Mora']);

    // Touching it again shows everybody.
    await user.click(present);
    expect(rows()).toHaveLength(6);

    await user.click(screen.getByRole('button', { name: /^En revisión: 1 persona/ }));
    expect(rows().map((row) => row[0])).toEqual(['ALAna López']);
    await user.click(screen.getByRole('button', { name: 'Quitar el filtro' }));
    expect(rows()).toHaveLength(6);
    await waitFor(() => {
      expect(screen.getByRole('heading', { level: 2, name: 'Personas' })).toHaveFocus();
    });
  });

  it('reads the list of the shift and of the scope chosen, in the API, and keeps the selectors on screen meanwhile', async () => {
    const user = userEvent.setup();
    const { sent } = renderTeam(manager, {
      today: (_, search) =>
        search.get('shift') === '22:00'
          ? {
              status: 200,
              body: view({
                shift: '22:00',
                counters: counters({
                  scheduled: 2,
                  present: 0,
                  working: 0,
                  onBreak: 0,
                  notRegistered: 0,
                }),
                people: [carla],
              }),
              headers: { etag: 'W/"n"' },
            }
          : { status: 200, body: view(), headers: { etag: 'W/"a"' } },
    });

    const shift = await screen.findByRole('combobox', { name: 'Turno' });
    expect(
      within(shift)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Todo el día', 'Turno 09:00 · 4 personas', 'Turno 22:00 · 2 personas']);
    await user.selectOptions(shift, 'Turno 22:00 · 2 personas');

    await waitFor(() => {
      expect(rows().map((row) => row[0])).toEqual(['CRCarla Ruiz']);
    });
    expect(tileNames()[0]).toBe('Programados: 2 personas');
    expect(shift).toHaveValue('22:00');

    await user.selectOptions(
      screen.getByRole('combobox', { name: 'Alcance' }),
      'Solo tu equipo directo',
    );
    await waitFor(() => {
      expect(listReads(sent)).toHaveLength(3);
    });
    expect(listReads(sent).map((request) => request.search.toString())).toEqual([
      '',
      'shift=22%3A00',
      'scope=direct&shift=22%3A00',
    ]);
    // A new choice starts without the ETag of another one.
    expect(listReads(sent).every((request) => request.headers.get('if-none-match') === null)).toBe(
      true,
    );
    expect(
      within(screen.getByRole('combobox', { name: 'Alcance' }))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual([
      'Todas las personas que alcanzas',
      'Solo tu equipo directo',
      'Toda tu cadena de mando',
    ]);
  });

  it('offers no shift when the date has none', async () => {
    renderTeam(manager, {
      today: () => ({ status: 200, body: view({ shifts: [] }), headers: { etag: 'W/"a"' } }),
    });

    expect(await screen.findByRole('combobox', { name: 'Alcance' })).toBeInTheDocument();
    await screen.findByRole('list', { name: 'Contadores' });
    expect(screen.queryByRole('combobox', { name: 'Turno' })).not.toBeInTheDocument();
  });

  it('loads the next page with its cursor ("Cargar más personas") and keeps each person once', async () => {
    const user = userEvent.setup();
    const { sent } = renderTeam(manager, {
      today: (_, search) =>
        search.get('cursor') === 'c2'
          ? { status: 200, body: view({ people: [elena, nameless] }) }
          : {
              status: 200,
              body: view({ people: [bruno, carla, ana, diego, elena], nextCursor: 'c2' }),
            },
    });

    await screen.findByRole('list', { name: 'Contadores' });
    expect(rows()).toHaveLength(5);
    await user.click(screen.getByRole('button', { name: /^Sin registrar/ }));
    expect(
      screen.getByText(
        'Hay más personas en tu equipo: el filtro solo revisa a las que ya cargaste. Usa «Cargar más personas» al final de la lista.',
      ),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /^Sin registrar/ }));

    await user.click(screen.getByRole('button', { name: 'Cargar más personas' }));

    await waitFor(() => {
      expect(rows()).toHaveLength(6);
    });
    expect(rows().map((row) => row[0])).toEqual([
      'BSBruno Sánchez',
      'CRCarla Ruiz',
      'ALAna López',
      'DMDiego Mora',
      'EPElena Paz',
      'Nombre no disponible',
    ]);
    expect(listReads(sent).map((request) => request.search.get('cursor'))).toEqual([null, 'c2']);
    expect(screen.queryByRole('button', { name: 'Cargar más personas' })).not.toBeInTheDocument();
  });

  it('says "Hoy no hay nadie programado en tu equipo." when the list is empty', async () => {
    renderTeam(manager, {
      today: () => ({
        status: 200,
        body: view({
          counters: counters({
            scheduled: 0,
            present: 0,
            working: 0,
            onBreak: 0,
            notRegistered: 0,
            remote: 0,
            underReview: 0,
          }),
          shifts: [],
          people: [],
        }),
      }),
    });

    expect(
      await screen.findByRole('heading', { name: 'Hoy no hay nadie programado en tu equipo.' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('list', { name: 'Contadores' })).not.toBeInTheDocument();
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('links each name to the workdays of the person (UX-055) for whoever reads them (Punch.View over others)', async () => {
    const user = userEvent.setup();
    const { router } = renderTeam(
      tenantSession(
        ['Manager', 'Employee'],
        ['Team.View', 'Punch.View', 'Report.View'],
        ['Punch.Record'],
      ),
    );

    const table = await screen.findByRole('table', {
      name: 'Personas de tu equipo hoy, de la más urgente a la menos urgente',
    });
    expect(
      within(table)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual([
      'Bruno Sánchez',
      'Carla Ruiz',
      'Ana López',
      'Diego Mora',
      'Elena Paz',
      'Nombre no disponible',
    ]);
    const ana = within(table).getByRole('link', { name: 'Ana López' });
    // Only the id in the address, never the name (SEC-047).
    expect(ana).toHaveAttribute('href', `/personas/${id(3)}/jornada`);
    await user.click(ana);

    expect(router.state.location.pathname).toBe(`/personas/${id(3)}/jornada`);
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Jornada de un trabajador' }),
    ).toBeInTheDocument();
  });

  it('shows the standard error with its support code when the list cannot be read, and "Reintentar" reads it', async () => {
    const user = userEvent.setup();
    renderTeam(manager, {
      // A 4xx is not retried by the cache (createQueryClient): the error shows at once.
      today: (read) =>
        read === 1
          ? { status: 429, body: { status: 429, code: 'RateLimited', traceId: TRACE } }
          : { status: 200, body: view() },
    });

    expect(await screen.findByText('Código: 4BF9-2F35')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reintentar' }));
    expect(await screen.findByRole('list', { name: 'Contadores' })).toBeInTheDocument();
  });
});

describe('the updates of the list (09 §6.5) and its live region (UX-050 A11y)', () => {
  it('reads every page again every 30 s with its ETag, and announces only the changes of "Sin registrar"', async () => {
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] });
    vi.setSystemTime(NOW);
    const { sent } = renderTeam(support, {
      today: (read, _, ifNoneMatch) => {
        if (read === 1) {
          return { status: 200, body: view(), headers: { etag: 'W/"a"' } };
        }

        if (read === 2 && ifNoneMatch === 'W/"a"') {
          return { status: 304, headers: { etag: 'W/"a"' } };
        }

        if (read === 3) {
          // Somebody went on a break: Presentes stays, so nothing is announced.
          return {
            status: 200,
            body: view({
              counters: counters({ working: 0, onBreak: 2 }),
              asOf: '2026-12-10T15:01:00Z',
            }),
            headers: { etag: 'W/"b"' },
          };
        }

        // Carla is past her start without an entry.
        return {
          status: 200,
          body: view({
            counters: counters({ notRegistered: 2 }),
            people: [bruno, { ...carla, state: 'NotRegistered' }, ana, diego, elena, nameless],
            asOf: '2026-12-10T15:01:30Z',
          }),
          headers: { etag: 'W/"c"' },
        };
      },
    });

    await screen.findByRole('list', { name: 'Contadores' });
    // The only live region of the page: support exports nothing, and the list, the counters and "Actualizado hace…" announce nothing else.
    const live = document.querySelectorAll(
      '[aria-live], [role="status"], [role="alert"], [role="log"]',
    );
    expect(live).toHaveLength(1);
    const region = live[0] as HTMLElement;
    expect(region).toHaveAttribute('aria-live', 'polite');
    expect(region).toBeEmptyDOMElement();
    expect(screen.queryByRole('button', { name: 'Exportar lista (CSV)' })).not.toBeInTheDocument();

    act(() => {
      vi.advanceTimersByTime(TODAY_REFRESH_MS);
    });
    expect(await screen.findByText(/Actualizado hace un momento/)).toBeInTheDocument();
    expect(listReads(sent)[1]?.headers.get('if-none-match')).toBe('W/"a"');
    expect(rows()).toHaveLength(6);
    expect(region).toBeEmptyDOMElement();

    act(() => {
      vi.advanceTimersByTime(TODAY_REFRESH_MS);
    });
    await waitFor(() => {
      expect(tileNames()[1]).toBe(
        'Presentes: 2 personas, 0 trabajando · 2 en pausa. Filtrar la lista',
      );
    });
    expect(listReads(sent)[2]?.headers.get('if-none-match')).toBe('W/"a"');
    expect(region).toBeEmptyDOMElement();

    act(() => {
      vi.advanceTimersByTime(TODAY_REFRESH_MS);
    });
    await waitFor(() => {
      expect(region).toHaveTextContent('Sin registrar: ahora 2 personas');
    });
    expect(listReads(sent)[3]?.headers.get('if-none-match')).toBe('W/"b"');
    expect(rows()[1]?.[1]).toBe('Sin registrar');
    expect(
      document.querySelectorAll('[aria-live], [role="status"], [role="alert"], [role="log"]'),
    ).toHaveLength(1);
  });

  it('keeps the list when a read again fails, without announcing it', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    renderTeam(support, {
      today: (read) =>
        read === 1
          ? { status: 200, body: view(), headers: { etag: 'W/"a"' } }
          : { status: 429, body: { status: 429, code: 'RateLimited', traceId: TRACE } },
    });

    await screen.findByRole('list', { name: 'Contadores' });
    act(() => {
      vi.advanceTimersByTime(TODAY_REFRESH_MS);
    });

    expect(
      await screen.findByText(
        'No pudimos actualizar la lista. Lo intentaremos de nuevo en 30 segundos.',
      ),
    ).not.toHaveAttribute('role');
    expect(rows()).toHaveLength(6);
  });
});

describe('"Exportar lista (CSV)" (07 GET /team/today/export)', () => {
  it('saves the CSV of the shift and the scope chosen, byte for byte with its BOM, under the name the API gives it', async () => {
    const user = userEvent.setup();
    const save = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    const { sent } = renderTeam(manager, {
      export: () => csvReply('REP-003_2026-12-10_2200.csv'),
    });

    await user.selectOptions(await screen.findByRole('combobox', { name: 'Turno' }), '22:00');
    await user.selectOptions(screen.getByRole('combobox', { name: 'Alcance' }), 'chain');
    // The filter of a counter is of the screen: the API exports the whole list of the choice.
    await user.click(await screen.findByRole('button', { name: /^Sin registrar/ }));
    await user.click(screen.getByRole('button', { name: 'Exportar lista (CSV)' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Descargamos REP-003_2026-12-10_2200.csv.',
    );
    expect(exportReads(sent).map((request) => request.search.toString())).toEqual([
      'scope=chain&shift=22%3A00',
    ]);
    expect(exportReads(sent)[0]?.headers.get('accept')).toBe('text/csv, application/problem+json');
    expect(save).toHaveBeenCalledTimes(1);
    const [name, blob] = save.mock.calls[0] ?? [];
    expect(name).toBe('REP-003_2026-12-10_2200.csv');
    // The Blob of the answer, with the type the API gave it.
    expect(blob?.type).toBe('text/csv;charset=utf-8');
    const bytes = await bytesOf(blob ?? new Blob());
    expect(bytes.slice(0, 3)).toEqual([0xef, 0xbb, 0xbf]);
    expect(bytes).toEqual([...CSV]);
  });

  it('asks to confirm the identity when the API answers 401 ReauthenticationRequired, comes back here, and nothing was saved', async () => {
    const user = userEvent.setup();
    const save = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderTeam(manager, {
      export: () => ({
        status: 401,
        body: { status: 401, code: 'ReauthenticationRequired' },
        headers: {
          'www-authenticate': 'Bearer error="insufficient_user_authentication", max_age=600',
        },
      }),
    });

    await user.click(await screen.findByRole('button', { name: 'Exportar lista (CSV)' }));

    expect(
      await screen.findByRole('heading', { name: 'Confirma tu identidad para exportar' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent(
      'Exportar la lista pide que hayas iniciado sesión hace poco, así que no se descargó nada.',
    );
    await user.click(screen.getByRole('button', { name: 'Confirmar mi identidad' }));
    expect(assign).toHaveBeenCalledWith(
      '/api/v1/bff/login?returnUrl=%2Fequipo&reauthenticate=true',
    );
    expect(save).not.toHaveBeenCalled();
  });

  it('says that a list of more than 10,000 people does not fit (422 ReportTooLarge), without a retry', async () => {
    const user = userEvent.setup();
    const save = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    renderTeam(hr, {
      export: () => ({
        status: 422,
        body: { status: 422, code: 'ReportTooLarge', traceId: TRACE },
      }),
    });

    await user.click(await screen.findByRole('button', { name: 'Exportar lista (CSV)' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('La lista es demasiado grande');
    expect(alert).toHaveTextContent(
      'Tiene más de 10,000 personas y no cabe en un solo archivo. Elige un turno o tu equipo directo y vuelve a exportar.',
    );
    expect(within(alert).queryByRole('button', { name: 'Reintentar' })).not.toBeInTheDocument();
    expect(save).not.toHaveBeenCalled();
  });

  it('says how long to wait on a 429, and "Reintentar" exports again', async () => {
    const user = userEvent.setup();
    const save = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    renderTeam(manager, {
      export: (attempt) =>
        attempt === 1
          ? {
              status: 429,
              body: { status: 429, code: 'RateLimited' },
              headers: { 'retry-after': '30' },
            }
          : csvReply('REP-003_2026-12-10.csv'),
    });

    await user.click(await screen.findByRole('button', { name: 'Exportar lista (CSV)' }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Espera un momento');
    expect(alert).toHaveTextContent('Vuelve a intentarlo en 30 segundos.');

    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Descargamos REP-003_2026-12-10.csv.',
    );
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(save).toHaveBeenCalledTimes(1);
  });

  it('shows any other failure with its support code', async () => {
    const user = userEvent.setup();
    renderTeam(manager, {
      export: () => ({ status: 500, body: { status: 500, code: 'InternalError', traceId: TRACE } }),
    });

    await user.click(await screen.findByRole('button', { name: 'Exportar lista (CSV)' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('No pudimos exportar la lista');
    expect(alert).toHaveTextContent('Código: 4BF9-2F35');
  });
});

describe('the start page by role (S19) and the entry of the menu', () => {
  it.each([
    ['HR', hr],
    ['the auditor', auditor],
  ])('%s keeps the board of HR at "/" (UX-070)', async (_, session) => {
    const { sent, router } = renderTeam(session, {}, '/');

    expect(await screen.findByRole('heading', { level: 1, name: 'Inicio' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/');
    expect(listReads(sent)).toEqual([]);
  });

  it('gives "Mi equipo hoy" to HR next to "Inicio", and not to the auditor, without Team.View', async () => {
    renderTeam(hr, {}, '/');

    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Inicio', 'Mi equipo hoy', 'Personas', 'Reportes', 'Descargas', 'Configuración']);
  });

  it('answers the informative page to whoever opens it without Team.View', async () => {
    const { sent } = renderTeam(auditor);

    expect(
      await screen.findByText(
        'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
      ),
    ).toBeInTheDocument();
    expect(listReads(sent)).toEqual([]);
  });
});
