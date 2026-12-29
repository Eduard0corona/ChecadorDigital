import {
  getWorkSchedulesListQueryKey,
  type WorkScheduleDraft,
  type WorkScheduleSummary,
  type WorkScheduleVersionView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { pagesClientOf } from '../../app/protectedCache';
import { PAGE_SIZE } from './paging';

/** A session of the tenant with the permissions given, over the whole tenant (Policy.* are of the tenant, 07 §2.3). */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Policy.Manage') ? ['TenantAdmin'] : ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const manager = tenantSession(['Policy.View', 'Policy.Manage']);
const reader = tenantSession(['Policy.View']);

const office = { segments: [{ start: '09:00', end: '18:00' }] };

const version = (overrides: Partial<WorkScheduleVersionView> = {}): WorkScheduleVersionView => ({
  id: '0193c2a4-1111-7000-8000-000000000001',
  versionNumber: 1,
  validFrom: '2027-01-04',
  validTo: null,
  definition: { days: { Mon: office, Tue: office, Wed: office, Thu: office, Fri: office } },
  scheduledWorkdayType: 'Day',
  weeklyScheduledMinutes: 2400,
  dailyScheduledMinutes: { Mon: 480, Tue: 480, Wed: 480, Thu: 480, Fri: 480 },
  warnings: [],
  warningsAcceptedBy: null,
  ...overrides,
});

const schedule = (
  id: string,
  code: string,
  overrides: Partial<WorkScheduleSummary> = {},
): WorkScheduleSummary => ({
  id,
  code,
  name: `Horario ${code}`,
  kind: 'Fixed',
  status: 'Active',
  lastVersion: version(),
  ...overrides,
});

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
  body: unknown;
  headers: Headers;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

/** An answer that never arrives (no connection), as `fetch` fails then. */
const LOST = 'lost';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/**
 * The app at a path against a fake API of templates: GET lists them by pages of `pageSize` (the cursor is the index of the next one), and POST answers
 * with `create`; a template created with 201 joins the list, and so does one that `create` stores while it answers otherwise (saved, its answer lost).
 */
function renderSchedules(
  path: string,
  session: ReturnType<typeof tenantSession>,
  schedules: WorkScheduleSummary[],
  options: {
    create?: (draft: WorkScheduleDraft, store: () => void) => Reply | typeof LOST;
    pageSize?: number;
  } = {},
) {
  const sent: Sent[] = [];
  const stored = [...schedules];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({
      method,
      path: parsed.pathname,
      search: parsed.searchParams,
      body,
      headers: new Headers(init.headers),
    });
    const reply = (answer: Reply) => {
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

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/work-schedules' && method === 'GET') {
      const size = options.pageSize ?? Number(parsed.searchParams.get('limit') ?? '50');
      const start = Number(parsed.searchParams.get('cursor') ?? '0');
      const end = start + size;
      return reply({
        status: 200,
        body: {
          items: stored.slice(start, end),
          nextCursor: end < stored.length ? String(end) : null,
        },
      });
    }

    if (parsed.pathname === '/api/v1/work-schedules' && method === 'POST' && options.create) {
      const draft = body as WorkScheduleDraft;
      const store = () => {
        const code = draft.code ?? '';
        stored.push(schedule(`id-${code}`, code, { name: draft.name ?? '' }));
      };
      const answer = options.create(draft, store);
      if (answer === LOST) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer.status === 201) {
        store();
      }

      return reply(answer);
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, router, queryClient };
}

const created = (draft: WorkScheduleDraft): Reply => ({
  status: 201,
  body: {
    id: `id-${draft.code ?? ''}`,
    code: draft.code,
    name: draft.name,
    kind: draft.kind,
    status: 'Active',
    versions: [version({ validFrom: draft.validFrom ?? '2027-01-04' })],
  },
});

const posts = (sent: Sent[]) =>
  sent.filter((request) => request.method === 'POST' && request.path === '/api/v1/work-schedules');

/** The 409 `Conflict` of `IdempotencyKeyMiddleware` to the same key (07 §1.4): still running, with `Retry-After`; or done and its answer lost. */
const sameKeyRunning: Reply = {
  status: 409,
  body: { status: 409, code: 'Conflict' },
  headers: { 'Retry-After': '1' },
};
const sameKeyApplied: Reply = { status: 409, body: { status: 409, code: 'Conflict' } };

/** Fills the code, the name and the first day; the grid keeps its office week. */
async function fillHeader(user: ReturnType<typeof userEvent.setup>, code = 'OFICINA-9-18') {
  await user.type(await screen.findByLabelText(/^Clave/), code);
  await user.type(screen.getByLabelText(/^Nombre/), 'Oficina de 9 a 18');
  fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-01-04' } });
}

const meal = {
  type: 'Meal',
  window: ['14:00', '15:00'],
  expectedMinutes: 60,
  computable: false,
  punchRequired: false,
};
const officeDay = { segments: [{ start: '09:00', end: '18:00' }], breaks: [meal] };

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the menu of the tenant (09 §3.5)', () => {
  it('offers the schedules on the page of the settings to whoever manages them', async () => {
    renderSchedules('/configuracion', manager, []);

    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    expect(within(screens).getByRole('link', { name: /Horarios/ })).toHaveAttribute(
      'href',
      '/configuracion/horarios',
    );
  });

  it('never shows them, nor their page, to whoever does not', async () => {
    renderSchedules('/configuracion/horarios', tenantSession(['Org.View']), [
      schedule('a', 'OFICINA'),
    ]);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).queryByRole('link', { name: 'Horarios' })).not.toBeInTheDocument();
  });
});

describe('UX-095, the templates of schedule', () => {
  it('lists each template with its kind, its schedule, its type of workday, its hours a week and since when it applies', async () => {
    const split = {
      segments: [
        { start: '09:00', end: '13:00' },
        { start: '15:00', end: '19:00' },
      ],
    };
    const { sent } = renderSchedules('/configuracion/horarios', reader, [
      schedule('a', 'OFICINA'),
      schedule('b', 'NOCHE', {
        kind: 'WeeklyVariable',
        lastVersion: version({
          definition: {
            days: {
              Mon: { segments: [{ start: '22:00', end: '06:00' }] },
              Tue: { segments: [{ start: '22:00', end: '06:00' }] },
              Sat: { segments: [{ start: '22:00', end: '02:00' }] },
            },
          },
          scheduledWorkdayType: 'Night',
          // The contract allows the integer as text.
          weeklyScheduledMinutes: '2880',
          validFrom: '2027-02-01',
          warnings: [
            {
              code: 'WeeklyOrdinaryHoursExceeded',
              legalBasis: 'Art. 61 LFT',
              day: null,
              from: '2027-02-01',
              message: 'La semana excede 42 h.',
            },
          ],
          warningsAcceptedBy: '0190a000-0000-7000-8000-000000000009',
        }),
      }),
      schedule('c', 'PARTIDO', {
        lastVersion: version({
          definition: { days: { Mon: split, Tue: split, Wed: split, Thu: split, Fri: split } },
        }),
      }),
      schedule('d', 'FLEX', {
        kind: 'Flexible',
        // A flexible definition as the API stores it (3g): the core hours null without them, only the target it has.
        lastVersion: version({
          definition: {
            flex: {
              bandStart: '07:00',
              bandEnd: '10:00',
              coreStart: null,
              coreEnd: null,
              targetDailyMinutes: 480,
              days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
              breaks: [],
            },
          },
        }),
      }),
      schedule('e', 'LIBRE', {
        kind: 'Unscheduled',
        lastVersion: version({
          definition: { days: {} },
          weeklyScheduledMinutes: 0,
          dailyScheduledMinutes: {},
        }),
      }),
    ]);

    const table = await screen.findByRole('table', {
      name: 'Plantillas de horario con su tipo, su horario, su jornada y sus horas por semana',
    });
    const rows = within(table)
      .getAllByRole('row')
      .slice(1)
      .map((row) =>
        within(row)
          .getAllByRole('cell')
          .map((cell) => cell.textContent),
      );
    expect(rows).toEqual([
      [
        'OFICINA',
        'Horario OFICINA',
        'Fijo',
        'Lunes a viernes, 09:00 a 18:00',
        'Diurna',
        '40 h 00 min',
        '04/01/2027',
      ],
      [
        'NOCHE',
        'Horario NOCHE',
        'Semanal variable',
        'Lunes y martes, 22:00 a 06:00; sábado, 22:00 a 02:00',
        'Nocturna',
        '48 h 00 min',
        '01/02/2027Con advertencias aceptadas',
      ],
      [
        'PARTIDO',
        'Horario PARTIDO',
        'Fijo',
        'Partido: lunes a viernes, 09:00 a 13:00 y 15:00 a 19:00',
        'Diurna',
        '40 h 00 min',
        '04/01/2027',
      ],
      [
        'FLEX',
        'Horario FLEX',
        'Flexible',
        'Banda de entrada de 07:00 a 10:00; 8 h 00 min al día; lunes a viernes',
        'Diurna',
        '40 h 00 min',
        '04/01/2027',
      ],
      [
        'LIBRE',
        'Horario LIBRE',
        'Sin horario',
        'Sin días ni horas programados',
        'Sin jornada',
        '0 min',
        '04/01/2027',
      ],
    ]);
    expect(
      sent.find((request) => request.path === '/api/v1/work-schedules')?.search.get('limit'),
    ).toBe(String(PAGE_SIZE));
    // Reading the templates never offers to write one.
    expect(screen.queryByRole('link', { name: 'Nuevo horario' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Ver más horarios' })).not.toBeInTheDocument();
  });

  it('says how to start when there is no template yet', async () => {
    renderSchedules('/configuracion/horarios', manager, []);

    expect(await screen.findByText('Todavía no hay plantillas de horario')).toBeInTheDocument();
    expect(screen.getByText('Crea la primera con «Nuevo horario».')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Nuevo horario' })).toHaveAttribute(
      'href',
      '/configuracion/horarios/nuevo',
    );
  });

  it('reads the next page only when asked, and keeps the first one', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules(
      '/configuracion/horarios',
      reader,
      [schedule('a', 'A'), schedule('b', 'B'), schedule('c', 'C')],
      { pageSize: 2 },
    );

    const table = await screen.findByRole('table');
    expect(within(table).getAllByRole('row')).toHaveLength(3);

    await user.click(screen.getByRole('button', { name: 'Ver más horarios' }));

    await waitFor(() => {
      expect(within(table).getAllByRole('row')).toHaveLength(4);
    });
    expect(within(table).getByRole('cell', { name: 'C' })).toBeInTheDocument();
    const reads = sent.filter((request) => request.path === '/api/v1/work-schedules');
    expect(reads.map((request) => request.search.get('cursor'))).toEqual([null, '2']);
    expect(screen.queryByRole('button', { name: 'Ver más horarios' })).not.toBeInTheDocument();
  });

  it('never lets whoever only reads open the form of a new template', async () => {
    renderSchedules('/configuracion/horarios/nuevo', reader, []);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Guardar horario' })).not.toBeInTheDocument();
  });
});

/** Writes a value into a control, as an `<input type="time">` gives it. */
function change(label: string | RegExp, value: string, container: HTMLElement = document.body) {
  fireEvent.change(within(container).getByLabelText(label), { target: { value } });
}

const save = (user: ReturnType<typeof userEvent.setup>) =>
  user.click(screen.getByRole('button', { name: 'Guardar horario' }));

/** The body of the only POST, once it is sent. */
async function sentDraft(sent: Sent[]): Promise<WorkScheduleDraft> {
  await waitFor(() => {
    expect(posts(sent)).toHaveLength(1);
  });
  return posts(sent)[0]?.body as WorkScheduleDraft;
}

/** A 400 of the API with its errors by path (07 §1.3). */
const invalid = (errors: Record<string, string[]>): Reply => ({
  status: 400,
  body: { status: 400, code: 'ValidationFailed', errors },
});

describe('UX-095, a new template of days', () => {
  it('saves an office week as a fixed template with its meal, then shows it in the list', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user);
    expect(screen.getByRole('radio', { name: 'Por días y horas' })).toBeChecked();
    expect(
      screen.getByText('Tipo: fijo, con los mismos tramos y pausas cada día trabajado.'),
    ).toBeInTheDocument();
    await save(user);

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Guardaste el horario OFICINA-9-18.',
    );
    expect(router.state.location.pathname).toBe('/configuracion/horarios');
    const [post] = posts(sent);
    expect(post?.headers.get('X-CSRF')).toBe('1');
    // 07 §1.4: a POST that creates carries its Idempotency-Key, or the API answers 428.
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(post?.body).toEqual({
      code: 'OFICINA-9-18',
      name: 'Oficina de 9 a 18',
      kind: 'Fixed',
      validFrom: '2027-01-04',
      definition: {
        days: { Mon: officeDay, Tue: officeDay, Wed: officeDay, Thu: officeDay, Fri: officeDay },
      },
    });
    // The list is read again and has the new template.
    expect(await screen.findByRole('cell', { name: 'OFICINA-9-18' })).toBeInTheDocument();
  });

  it('sends a week with different hours on Saturday as a weekly variable template, without breaks when it has none', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user, 'SEMANA-INGLESA');
    await user.click(screen.getByRole('checkbox', { name: 'Sábado, trabaja' }));
    change('Sábado, fin', '14:00');
    await user.click(screen.getByRole('button', { name: 'Quitar la pausa 1' }));

    expect(screen.getByText('Sin pausas.')).toBeInTheDocument();
    // The focus stays in the list of breaks, on the button that adds one.
    expect(screen.getByRole('button', { name: 'Agregar pausa' })).toHaveFocus();
    expect(
      screen.getByText('Tipo: semanal variable, con tramos o pausas distintos según el día.'),
    ).toBeInTheDocument();
    const draft = await save(user).then(() => sentDraft(sent));

    expect(draft.kind).toBe('WeeklyVariable');
    expect(draft.definition).toEqual({
      days: {
        Mon: office,
        Tue: office,
        Wed: office,
        Thu: office,
        Fri: office,
        Sat: { segments: [{ start: '09:00', end: '14:00' }] },
      },
    });
  });

  it('sends a split shift with its segments in order, written once and used on every day worked', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user, 'PARTIDO');
    change('Lunes, fin', '13:00');
    await user.click(screen.getByRole('button', { name: 'Agregar tramo al lunes' }));
    // The new segment takes the focus, so the week is written with the keyboard.
    expect(screen.getByLabelText('Lunes, inicio del tramo 2')).toHaveFocus();
    change('Lunes, inicio del tramo 2', '15:00');
    change('Lunes, fin del tramo 2', '19:00');
    expect(
      screen.getByText('Tipo: semanal variable, con tramos o pausas distintos según el día.'),
    ).toBeInTheDocument();

    await user.click(
      screen.getByRole('button', {
        name: 'Usar el horario del lunes en los demás días trabajados',
      }),
    );

    expect(screen.getByLabelText('Viernes, fin')).toHaveValue('13:00');
    expect(screen.getByLabelText('Viernes, fin del tramo 2')).toHaveValue('19:00');
    expect(screen.queryByLabelText('Sábado, inicio del tramo 2')).not.toBeInTheDocument();
    expect(
      screen.getByText('Tipo: fijo, con los mismos tramos y pausas cada día trabajado.'),
    ).toBeInTheDocument();
    const draft = await save(user).then(() => sentDraft(sent));

    const split = {
      segments: [
        { start: '09:00', end: '13:00' },
        { start: '15:00', end: '19:00' },
      ],
      breaks: [meal],
    };
    expect(draft.kind).toBe('Fixed');
    expect(draft.definition).toEqual({
      days: { Mon: split, Tue: split, Wed: split, Thu: split, Fri: split },
    });
  });

  it('removes a segment and gives the focus back to the button that adds one', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, []);

    await fillHeader(user);
    const add = screen.getByRole('button', { name: 'Agregar tramo al martes' });
    await user.click(add);
    expect(screen.getByLabelText('Martes, inicio del tramo 2')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Quitar el tramo 2 del martes' }));

    expect(screen.queryByLabelText('Martes, inicio del tramo 2')).not.toBeInTheDocument();
    expect(add).toHaveFocus();
  });

  it('refuses segments that do not follow one another within a day, as the API reads them', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, []);

    await fillHeader(user);
    change('Miércoles, fin', '13:00');
    await user.click(screen.getByRole('button', { name: 'Agregar tramo al miércoles' }));
    // 12:00 is before the end of the first segment: it would be 12:00 of the next day.
    change('Miércoles, inicio del tramo 2', '12:00');
    change('Miércoles, fin del tramo 2', '14:00');
    await save(user);

    const message =
      'Miércoles: los tramos duran a lo más 24 horas desde el inicio del primero, y cada uno empieza a la hora en que termina el anterior o después.';
    await waitFor(() => {
      expect(screen.getByLabelText('Miércoles, inicio del tramo 2')).toHaveAccessibleDescription(
        message,
      );
    });
    expect(screen.getByLabelText('Miércoles, fin del tramo 2')).toHaveAccessibleDescription(
      message,
    );
    expect(screen.getByRole('link', { name: message })).toHaveAttribute(
      'href',
      '#horario-Wed-inicio-2',
    );
    expect(posts(sent)).toHaveLength(0);
  });

  it('asks for a worked day before sending anything', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user);
    for (const day of ['Lunes', 'Martes', 'Miércoles', 'Jueves', 'Viernes']) {
      await user.click(screen.getByRole('checkbox', { name: `${day}, trabaja` }));
    }
    await save(user);

    const week = screen.getByRole('group', { name: 'Días y horas' });
    expect(await within(week).findByText('Marca al menos un día trabajado.')).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: 'Lunes, trabaja' })).toHaveAccessibleDescription(
      'Marca al menos un día trabajado.',
    );
    expect(posts(sent)).toHaveLength(0);
  });

  it('ties the error of a day to its start and its end (MINOR of #135)', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, []);

    await fillHeader(user);
    change('Lunes, inicio', '');
    await save(user);

    const message = 'Lunes: escribe la hora de inicio y la de fin de cada tramo.';
    await waitFor(() => {
      expect(screen.getByLabelText('Lunes, inicio')).toHaveAccessibleDescription(message);
    });
    expect(screen.getByLabelText('Lunes, fin')).toHaveAccessibleDescription(message);
    expect(screen.getByLabelText('Martes, inicio')).not.toHaveAccessibleDescription(message);
    expect(posts(sent)).toHaveLength(0);
  });

  it('refuses a meal of every day that misses the segments of a day, and names that day', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, []);

    await fillHeader(user);
    await user.click(screen.getByRole('checkbox', { name: 'Sábado, trabaja' }));
    change('Sábado, fin', '14:00');
    await save(user);

    const message = 'La ventana queda fuera de los tramos de sábado.';
    const first = screen.getByRole('group', { name: 'Pausa 1' });
    await waitFor(() => {
      expect(within(first).getByLabelText(/^Desde/)).toHaveAccessibleDescription(message);
    });
    expect(within(first).getByLabelText(/^Hasta/)).toHaveAccessibleDescription(message);
    expect(screen.getByRole('link', { name: message })).toHaveAttribute(
      'href',
      '#horario-pausa-1-desde',
    );
    expect(posts(sent)).toHaveLength(0);
  });

  it('gives each day its own breaks, and marks the continuous days', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user, 'POR-DIA');
    await user.click(
      screen.getByRole('checkbox', { name: 'Las mismas pausas todos los días trabajados' }),
    );
    // Each day worked starts from the meal of every day; a day not worked has no breaks to write.
    expect(screen.queryByRole('group', { name: 'Pausas del sábado' })).not.toBeInTheDocument();
    const friday = screen.getByRole('group', { name: 'Pausas del viernes' });
    await user.click(within(friday).getByRole('button', { name: 'Quitar la pausa 1 del viernes' }));
    const monday = screen.getByRole('group', { name: 'Pausas del lunes' });
    await user.click(within(monday).getByRole('button', { name: 'Agregar pausa al lunes' }));
    const second = within(monday).getByRole('group', { name: 'Pausa 2' });
    expect(within(second).getByLabelText(/^Tipo/)).toHaveFocus();
    await user.selectOptions(within(second).getByLabelText(/^Tipo/), 'Descanso');
    change(/^Desde/, '11:00', second);
    change(/^Hasta/, '11:30', second);
    change(/^Duración/, '15', second);
    await user.click(
      within(second).getByRole('checkbox', { name: 'Cuenta como tiempo trabajado' }),
    );
    await user.click(
      within(second).getByRole('checkbox', { name: 'Se registra su inicio y su fin' }),
    );
    await user.click(screen.getByRole('checkbox', { name: 'Martes, jornada continua' }));
    const draft = await save(user).then(() => sentDraft(sent));

    const segments = [{ start: '09:00', end: '18:00' }];
    expect(draft.kind).toBe('WeeklyVariable');
    expect(draft.definition).toEqual({
      days: {
        Mon: {
          segments,
          breaks: [
            meal,
            {
              type: 'Rest',
              window: ['11:00', '11:30'],
              expectedMinutes: 15,
              computable: true,
              punchRequired: true,
            },
          ],
        },
        Tue: { segments, breaks: [meal], continuous: true },
        Wed: { segments, breaks: [meal] },
        Thu: { segments, breaks: [meal] },
        Fri: { segments },
      },
    });
  });

  it('gives every day the breaks of the first day worked when they are the same again', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user, 'MISMAS');
    const same = screen.getByRole('checkbox', {
      name: 'Las mismas pausas todos los días trabajados',
    });
    await user.click(same);
    const monday = screen.getByRole('group', { name: 'Pausas del lunes' });
    change(/^Desde/, '13:00', monday);
    change(/^Hasta/, '14:00', monday);
    await user.click(same);
    expect(screen.queryByRole('group', { name: 'Pausas del lunes' })).not.toBeInTheDocument();
    const draft = await save(user).then(() => sentDraft(sent));

    const day = {
      segments: [{ start: '09:00', end: '18:00' }],
      breaks: [{ ...meal, window: ['13:00', '14:00'] }],
    };
    expect(draft.kind).toBe('Fixed');
    expect(draft.definition).toEqual({
      days: { Mon: day, Tue: day, Wed: day, Thu: day, Fri: day },
    });
  });

  it('counts a break for nursing as time worked, and says so when it is unmarked', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, []);

    await fillHeader(user);
    const first = screen.getByRole('group', { name: 'Pausa 1' });
    await user.selectOptions(within(first).getByLabelText(/^Tipo/), 'Lactancia');
    const computable = within(first).getByRole('checkbox', {
      name: 'Cuenta como tiempo trabajado',
    });
    expect(computable).toBeChecked();

    await user.click(computable);
    await save(user);

    await waitFor(() => {
      expect(computable).toHaveAccessibleDescription(
        'La pausa de lactancia siempre cuenta como tiempo trabajado (art. 170 fr. IV).',
      );
    });
    expect(posts(sent)).toHaveLength(0);
  });
});

describe('UX-095, a new flexible template or one without a schedule', () => {
  it('sends a flexible template with a daily target, its core hours and its breaks', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user, 'FLEX-8');
    await user.click(screen.getByRole('radio', { name: 'Flexible' }));
    expect(screen.queryByRole('group', { name: 'Días y horas' })).not.toBeInTheDocument();
    change(/^Inicio de la banda/, '07:00');
    change(/^Fin de la banda/, '10:00');
    await user.click(screen.getByRole('checkbox', { name: 'Con horas núcleo' }));
    change(/^Inicio de las horas núcleo/, '10:00');
    change(/^Fin de las horas núcleo/, '15:00');
    change(/^Horas/, '8');
    change('Minutos', '30');
    const draft = await save(user).then(() => sentDraft(sent));

    expect(draft).toEqual({
      code: 'FLEX-8',
      name: 'Oficina de 9 a 18',
      kind: 'Flexible',
      validFrom: '2027-01-04',
      definition: {
        flex: {
          bandStart: '07:00',
          bandEnd: '10:00',
          coreStart: '10:00',
          coreEnd: '15:00',
          targetDailyMinutes: 510,
          days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
          breaks: [meal],
        },
      },
    });
  });

  it('sends a flexible template with a weekly target on the days chosen, without core hours', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user, 'FLEX-SEMANA');
    await user.click(screen.getByRole('radio', { name: 'Flexible' }));
    change(/^Inicio de la banda/, '06:00');
    change(/^Fin de la banda/, '09:00');
    await user.click(screen.getByRole('radio', { name: 'Por semana' }));
    change(/^Horas/, '40');
    await user.click(screen.getByRole('checkbox', { name: 'Viernes' }));
    await user.click(screen.getByRole('checkbox', { name: 'Sábado' }));
    await user.click(screen.getByRole('button', { name: 'Quitar la pausa 1' }));
    const draft = await save(user).then(() => sentDraft(sent));

    expect(draft.kind).toBe('Flexible');
    expect(draft.definition).toEqual({
      flex: {
        bandStart: '06:00',
        bandEnd: '09:00',
        targetWeeklyMinutes: 2400,
        days: ['Mon', 'Tue', 'Wed', 'Thu', 'Sat'],
      },
    });
  });

  it('checks a flexible template before sending it', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, []);

    await fillHeader(user);
    await user.click(screen.getByRole('radio', { name: 'Flexible' }));
    for (const day of ['Lunes', 'Martes', 'Miércoles', 'Jueves', 'Viernes']) {
      await user.click(screen.getByRole('checkbox', { name: day }));
    }
    await save(user);

    expect(await screen.findByLabelText(/^Inicio de la banda/)).toHaveAccessibleDescription(
      /Escribe la hora en que se abre la banda de entrada\./,
    );
    expect(screen.getByLabelText(/^Fin de la banda/)).toHaveAccessibleDescription(
      /Escribe la hora en que se cierra la banda de entrada, distinta de la que se abre\./,
    );
    const daily = 'Escribe un objetivo de 1 minuto a 24 horas por día, con los minutos de 0 a 59.';
    expect(screen.getByLabelText(/^Horas/)).toHaveAccessibleDescription(daily);
    expect(screen.getByLabelText('Minutos')).toHaveAccessibleDescription(daily);
    expect(screen.getByRole('checkbox', { name: 'Lunes' })).toHaveAccessibleDescription(
      'Marca al menos un día que se trabaja.',
    );
    // The summary links each message to its control.
    expect(screen.getByRole('link', { name: daily })).toHaveAttribute(
      'href',
      '#horario-objetivo-horas',
    );

    // A weekly target is checked against a week.
    await user.click(screen.getByRole('radio', { name: 'Por semana' }));
    await waitFor(() => {
      expect(screen.getByLabelText(/^Horas/)).toHaveAccessibleDescription(
        'Escribe un objetivo de 1 minuto a 168 horas por semana, con los minutos de 0 a 59.',
      );
    });
    expect(posts(sent)).toHaveLength(0);
  });

  it('sends a template without a schedule without a definition, and takes away the errors of the days', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user, 'CONFIANZA');
    change('Lunes, inicio', '');
    await save(user);
    const message = 'Lunes: escribe la hora de inicio y la de fin de cada tramo.';
    expect(await screen.findByRole('link', { name: message })).toBeInTheDocument();

    await user.click(screen.getByRole('radio', { name: 'Sin horario' }));

    expect(screen.queryByText(message)).not.toBeInTheDocument();
    expect(screen.queryByRole('group', { name: 'Días y horas' })).not.toBeInTheDocument();
    expect(screen.queryByRole('group', { name: 'Pausas' })).not.toBeInTheDocument();
    expect(screen.getByRole('radio', { name: 'Sin horario' })).toHaveAccessibleDescription(
      'Sin días ni horas: se registran las entradas y las salidas y se calculan las horas trabajadas, sin retardos, salidas anticipadas ni faltas automáticas.',
    );
    const draft = await save(user).then(() => sentDraft(sent));

    expect(draft).toEqual({
      code: 'CONFIANZA',
      name: 'Oficina de 9 a 18',
      kind: 'Unscheduled',
      validFrom: '2027-01-04',
      definition: null,
    });
  });
});

describe('UX-095, what the API answers to a new template', () => {
  it('answers a code already in use on its field', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () => ({
        status: 409,
        body: { status: 409, code: 'DuplicateWorkScheduleCode' },
      }),
    });

    await fillHeader(user);
    await save(user);

    expect(
      await screen.findAllByText('Ya existe una plantilla con esa clave. Usa otra.'),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Clave/)).toHaveAttribute('aria-invalid', 'true');
  });

  it('places each error of the API on the days on its control, in the words of the form', async () => {
    const user = userEvent.setup();
    const api = {
      name: ['El nombre lleva de 1 a 200 caracteres, sin espacios al inicio ni al final.'],
      validFrom: [
        'El catálogo normativo no tiene vigentes en esa fecha los parámetros que clasifican y validan la jornada (RN-045, RN-047): elige una fecha posterior.',
      ],
      kind: [
        'Una plantilla fija (Fixed) tiene las mismas horas cada día trabajado; con días distintos es WeeklyVariable.',
      ],
      'definition.days': ['Un horario trabaja al menos un día de la semana.'],
      'definition.days.Mon.segments[0].start': ['Una hora va como "HH:mm", de 00:00 a 23:59.'],
      'definition.days.Tue': [
        'El día se traslapa con el de Mon: un mismo momento de la semana quedaría programado dos veces.',
      ],
      'definition.days.Wed.segments': [
        'Los tramos de un día duran a lo más 24 horas desde el inicio del primero.',
      ],
      'definition.days.Thu.segments[0]': ['Un tramo empieza y termina a horas distintas.'],
      'definition.days.Tue.breaks[0].window': [
        'La ventana de la pausa cae fuera de los tramos del día.',
      ],
      'definition.days.Thu.breaks[0].window': [
        'La ventana de la pausa cae fuera de los tramos del día.',
      ],
      'definition.days.Fri.breaks[0].expectedMinutes': [
        'La pausa dura de 1 minuto a lo que dura su ventana.',
      ],
    };
    renderSchedules('/configuracion/horarios/nuevo', manager, [], { create: () => invalid(api) });

    await fillHeader(user);
    await save(user);

    expect(await screen.findByLabelText(/^Nombre/)).toHaveAccessibleDescription(
      'Escribe un nombre de 1 a 200 caracteres.',
    );
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveAccessibleDescription(
      /Elige otro día: en esa fecha el catálogo normativo no tiene vigentes los parámetros legales/,
    );
    expect(screen.getByRole('radio', { name: 'Por días y horas' })).toHaveAccessibleDescription(
      /El tipo de horario no corresponde a lo que escribiste\./,
    );
    expect(screen.getByRole('checkbox', { name: 'Lunes, trabaja' })).toHaveAccessibleDescription(
      'Marca al menos un día trabajado.',
    );
    expect(screen.getByLabelText('Lunes, fin')).toHaveAccessibleDescription(
      'Lunes: escribe la hora de inicio y la de fin de cada tramo.',
    );
    expect(screen.getByLabelText('Martes, inicio')).toHaveAccessibleDescription(
      'Martes: su horario se cruza con el de otro día. Ajusta los tramos para que no se encimen.',
    );
    expect(screen.getByLabelText('Miércoles, inicio')).toHaveAccessibleDescription(
      /^Miércoles: los tramos duran a lo más 24 horas/,
    );
    expect(screen.getByLabelText('Jueves, fin')).toHaveAccessibleDescription(
      'Jueves: cada tramo termina a una hora distinta de la que empieza.',
    );
    const first = screen.getByRole('group', { name: 'Pausa 1' });
    expect(within(first).getByLabelText(/^Desde/)).toHaveAccessibleDescription(
      'La ventana queda fuera de los tramos de martes y jueves.',
    );
    expect(within(first).getByLabelText(/^Duración/)).toHaveAccessibleDescription(
      'Escribe una duración de 1 a 60 minutos, lo que dura la ventana.',
    );
    // The form says each one in its words: the text of the API is never shown (09 §2.5).
    for (const text of Object.values(api).flat()) {
      expect(screen.queryByText(text)).not.toBeInTheDocument();
    }
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
  });

  it('places each error of the API on a flexible template on its control', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () =>
        invalid({
          'definition.flex.bandEnd': ['La banda de entrada se cierra a una hora distinta.'],
          'definition.flex.coreStart': ['Las horas núcleo empiezan dentro de la banda.'],
          'definition.flex.targetDailyMinutes': ['El objetivo diario es un número entero.'],
          'definition.flex.days[1]': ['Día repetido.'],
          'definition.flex.breaks[0].computable': ['La pausa de lactancia siempre computa.'],
          'definition.flex.breaks': ['Las pausas que no computan duran a lo más 24 horas.'],
        }),
    });

    await fillHeader(user);
    await user.click(screen.getByRole('radio', { name: 'Flexible' }));
    change(/^Inicio de la banda/, '07:00');
    change(/^Fin de la banda/, '10:00');
    await user.click(screen.getByRole('checkbox', { name: 'Con horas núcleo' }));
    change(/^Inicio de las horas núcleo/, '10:00');
    change(/^Fin de las horas núcleo/, '15:00');
    change(/^Horas/, '8');
    await save(user);

    expect(await screen.findByLabelText(/^Fin de la banda/)).toHaveAccessibleDescription(
      'Escribe la hora en que se cierra la banda de entrada, distinta de la que se abre.',
    );
    expect(screen.getByLabelText(/^Inicio de las horas núcleo/)).toHaveAccessibleDescription(
      'Escribe la hora de inicio de las horas núcleo, dentro de la banda de entrada.',
    );
    expect(screen.getByLabelText(/^Horas/)).toHaveAccessibleDescription(
      'Escribe un objetivo de 1 minuto a 24 horas por día, con los minutos de 0 a 59.',
    );
    expect(screen.getByRole('checkbox', { name: 'Lunes' })).toHaveAccessibleDescription(
      'Marca al menos un día que se trabaja.',
    );
    const first = screen.getByRole('group', { name: 'Pausa 1' });
    expect(
      within(first).getByRole('checkbox', { name: 'Cuenta como tiempo trabajado' }),
    ).toHaveAccessibleDescription(
      'La pausa de lactancia siempre cuenta como tiempo trabajado (art. 170 fr. IV).',
    );
    // The daily target with the breaks that do not count goes on the minutes of the first of those breaks.
    expect(within(first).getByLabelText(/^Duración/)).toHaveAccessibleDescription(
      'Las pausas que no cuentan como tiempo trabajado, más el objetivo diario si lo hay, suman a lo más 24 horas.',
    );
    expect(screen.queryByText('Día repetido.')).not.toBeInTheDocument();
  });

  it('places an error of the API on a break of one day on the break of that day', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () => invalid({ 'definition.days.Wed.breaks[0].type': ['El tipo es Meal, Rest…'] }),
    });

    await fillHeader(user);
    await user.click(
      screen.getByRole('checkbox', { name: 'Las mismas pausas todos los días trabajados' }),
    );
    await save(user);

    const wednesday = screen.getByRole('group', { name: 'Pausas del miércoles' });
    expect(await within(wednesday).findByLabelText(/^Tipo/)).toHaveAccessibleDescription(
      'Elige el tipo de la pausa.',
    );
    const monday = screen.getByRole('group', { name: 'Pausas del lunes' });
    expect(within(monday).getByLabelText(/^Tipo/)).not.toHaveAccessibleDescription(
      'Elige el tipo de la pausa.',
    );
  });

  it('gives the standard error for what the form has no control for', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () => invalid({ 'definition.days.Mon.continuous': ['Va true o false.'] }),
    });

    await fillHeader(user);
    await save(user);

    expect(await screen.findByText('Algo salió mal')).toBeInTheDocument();
    expect(screen.queryByText('Va true o false.')).not.toBeInTheDocument();
  });

  it('shows the warnings of the LFT and saves with them only when the person accepts them (RN-047)', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: (draft) =>
        draft.acceptWarnings === true
          ? created(draft)
          : {
              status: 400,
              body: {
                status: 400,
                code: 'ScheduleWarningsNotAccepted',
                errors: { acceptWarnings: ['La semana de 45 h excede la máxima de 42 h.'] },
              },
            },
    });

    await fillHeader(user);
    await save(user);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('El horario excede lo que permite la LFT');
    // The warnings say what the template exceeds: they are read as the API says them.
    expect(alert).toHaveTextContent('La semana de 45 h excede la máxima de 42 h.');

    await user.click(within(alert).getByRole('button', { name: 'Guardar con estas advertencias' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Guardaste el horario OFICINA-9-18.',
    );
    const [first, second] = posts(sent);
    expect(second?.body).toEqual({
      ...(first?.body as WorkScheduleDraft),
      acceptWarnings: true,
    });
    // Accepting the warnings is another body, so another key: the same key with another body would be a 422.
    expect(second?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(second?.headers.get('Idempotency-Key')).not.toBe(first?.headers.get('Idempotency-Key'));
  });

  it('takes the warnings away when the form changes, so it never saves what the person has not read (D14)', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () => ({
        status: 400,
        body: {
          status: 400,
          code: 'ScheduleWarningsNotAccepted',
          errors: { acceptWarnings: ['La semana de 45 h excede la máxima de 42 h.'] },
        },
      }),
    });

    await fillHeader(user);
    await save(user);
    expect(await screen.findByText('El horario excede lo que permite la LFT')).toBeInTheDocument();

    // A break is part of what was sent as much as an hour.
    change(/^Duración/, '45', screen.getByRole('group', { name: 'Pausa 1' }));

    expect(screen.queryByText('El horario excede lo que permite la LFT')).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Guardar con estas advertencias' }),
    ).not.toBeInTheDocument();
    // Back to what was sent, the form holds again what the warnings are about; another change takes them away again.
    change(/^Duración/, '60', screen.getByRole('group', { name: 'Pausa 1' }));
    expect(screen.getByText('El horario excede lo que permite la LFT')).toBeInTheDocument();
    change('Lunes, fin', '20:00');
    expect(screen.queryByText('El horario excede lo que permite la LFT')).not.toBeInTheDocument();
    expect(posts(sent)).toHaveLength(1);
  });

  it('says why a scope smaller than the tenant cannot save a template', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () => ({ status: 403, body: { status: 403, code: 'Forbidden' } }),
    });

    await fillHeader(user);
    await save(user);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('No puedes crear plantillas de horario');
    expect(alert).toHaveTextContent(
      'Solo quien tiene alcance sobre toda la organización crea plantillas de horario. Puedes consultarlas.',
    );
  });

  it('sends the same template again with the same key after an answer that never arrived, so it is never created twice', async () => {
    const user = userEvent.setup();
    const answers: (Reply | typeof LOST)[] = [LOST];
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: (draft) => answers.shift() ?? created(draft),
    });

    await fillHeader(user, 'PARTIDO');
    await user.click(screen.getByRole('button', { name: 'Agregar tramo al lunes' }));
    change('Lunes, fin', '13:00');
    change('Lunes, inicio del tramo 2', '15:00');
    change('Lunes, fin del tramo 2', '19:00');
    await save(user);
    expect(await screen.findByText('No sabemos si se guardó la plantilla')).toBeInTheDocument();
    await save(user);

    expect(await screen.findByRole('status')).toHaveTextContent('Guardaste el horario PARTIDO.');
    const [lost, again] = posts(sent);
    expect(again?.body).toEqual(lost?.body);
    expect(again?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
  });

  it.each(['Guardar con estas advertencias', 'Guardar horario'])(
    'after accepting the warnings with an answer that never arrived, keeps them and "%s" sends the same body with the same key (07 §1.4)',
    async (button) => {
      const user = userEvent.setup();
      const answers: (Reply | typeof LOST)[] = [
        {
          status: 400,
          body: {
            status: 400,
            code: 'ScheduleWarningsNotAccepted',
            errors: { acceptWarnings: ['La semana de 45 h excede la máxima de 42 h.'] },
          },
        },
        LOST,
      ];
      const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
        create: (draft) => answers.shift() ?? created(draft),
      });

      await fillHeader(user);
      await save(user);
      await user.click(
        await screen.findByRole('button', { name: 'Guardar con estas advertencias' }),
      );
      expect(await screen.findByText('No sabemos si se guardó la plantilla')).toBeInTheDocument();
      // The API may have saved it: what the person accepted is still on the page, to send it again as it was.
      expect(screen.getByText('El horario excede lo que permite la LFT')).toBeInTheDocument();

      await user.click(screen.getByRole('button', { name: button }));

      expect(await screen.findByRole('status')).toHaveTextContent(
        'Guardaste el horario OFICINA-9-18.',
      );
      const [, accepted, again] = posts(sent);
      expect(accepted?.body).toMatchObject({ acceptWarnings: true });
      expect(again?.body).toEqual(accepted?.body);
      expect(again?.headers.get('Idempotency-Key')).toBe(accepted?.headers.get('Idempotency-Key'));
    },
  );

  it('says the template is still being saved when its key is still running, keeps the warnings accepted and sends the same body with the same key (07 §1.4)', async () => {
    const user = userEvent.setup();
    const answers: (Reply | typeof LOST)[] = [
      {
        status: 400,
        body: {
          status: 400,
          code: 'ScheduleWarningsNotAccepted',
          errors: { acceptWarnings: ['La semana de 45 h excede la máxima de 42 h.'] },
        },
      },
      LOST,
      sameKeyRunning,
    ];
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: (draft) => answers.shift() ?? created(draft),
    });

    await fillHeader(user);
    await save(user);
    await user.click(await screen.findByRole('button', { name: 'Guardar con estas advertencias' }));
    expect(await screen.findByText('No sabemos si se guardó la plantilla')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar con estas advertencias' }));

    expect(await screen.findByText('La plantilla todavía se está guardando')).toBeInTheDocument();
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    // What the person accepted is still on the page: the first save of the key may still create it.
    expect(screen.getByText('El horario excede lo que permite la LFT')).toBeInTheDocument();
    await save(user);

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Guardaste el horario OFICINA-9-18.',
    );
    const [, accepted, running, again] = posts(sent);
    expect(accepted?.body).toMatchObject({ acceptWarnings: true });
    for (const request of [running, again]) {
      expect(request?.body).toEqual(accepted?.body);
      expect(request?.headers.get('Idempotency-Key')).toBe(
        accepted?.headers.get('Idempotency-Key'),
      );
    }
  });

  it('says the template was already saved when its key was applied, reads the list again and links to it, never the standard error', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent, router, queryClient } = renderSchedules('/configuracion/horarios', manager, [], {
      create: (_draft, store) => {
        calls += 1;
        if (calls === 1) {
          return LOST;
        }

        // The API saved it, and its answer was not kept: the same key gets the 409 without `Retry-After`.
        store();
        return sameKeyApplied;
      },
    });

    await user.click(await screen.findByRole('link', { name: 'Nuevo horario' }));
    await fillHeader(user);
    await save(user);
    expect(await screen.findByText('No sabemos si se guardó la plantilla')).toBeInTheDocument();
    await save(user);

    const notice = await screen.findByRole('status');
    expect(notice).toHaveTextContent(
      'La plantilla ya se había guardado, pero se perdió su respuesta. Búscala por su clave en la lista de horarios.',
    );
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    // The page opens nothing it does not know: it stays, and the list it links to will be read again.
    expect(router.state.location.pathname).toBe('/configuracion/horarios/nuevo');
    const lists = pagesClientOf(queryClient)
      .getQueryCache()
      .findAll({ queryKey: getWorkSchedulesListQueryKey() });
    expect(lists.length).toBeGreaterThan(0);
    expect(lists.every((query) => query.state.isInvalidated)).toBe(true);
    const [lost, applied] = posts(sent);
    expect(applied?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    expect(posts(sent)).toHaveLength(2);

    await user.click(within(notice).getByRole('link', { name: 'Ir a los horarios' }));

    expect(await screen.findByRole('cell', { name: 'OFICINA-9-18' })).toBeInTheDocument();
  });

  it('keeps the form and gives the support code when the server fails', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () => ({
        status: 500,
        body: { status: 500, code: 'InternalError', traceId: '7f3k2qxa9c1e4b6d8f0a2c4e6b8d0f1a' },
      }),
    });

    await fillHeader(user);
    await save(user);

    const alert = await screen.findByRole('alert');
    // A 5xx may come after the template was saved: the person sends it again, with the same key.
    expect(alert).toHaveTextContent('No sabemos si se guardó la plantilla');
    expect(alert).toHaveTextContent('Código: 7F3K-2QXA');
    expect(screen.getByLabelText(/^Clave/)).toHaveValue('OFICINA-9-18');
    expect(screen.getByRole('button', { name: 'Guardar horario' })).toBeEnabled();
  });
});
