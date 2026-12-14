import type {
  WorkScheduleDraft,
  WorkScheduleSummary,
  WorkScheduleVersionView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { definitionOf, kindOf, placeErrors, type DayRow, type Meal } from './definition';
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
}

/** An answer that never arrives (no connection), as `fetch` fails then. */
const LOST = 'lost';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/**
 * The app at a path against a fake API of templates: GET lists them by pages of `pageSize` (the cursor is the index of the next one), and POST answers
 * with `create`; a template created with 201 joins the list.
 */
function renderSchedules(
  path: string,
  session: ReturnType<typeof tenantSession>,
  schedules: WorkScheduleSummary[],
  options: { create?: (draft: WorkScheduleDraft) => Reply | typeof LOST; pageSize?: number } = {},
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
          headers:
            json === null
              ? {}
              : {
                  'content-type':
                    answer.status < 400 ? 'application/json' : 'application/problem+json',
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
      const answer = options.create(draft);
      if (answer === LOST) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer.status === 201) {
        const code = draft.code ?? '';
        stored.push(schedule(`id-${code}`, code, { name: draft.name ?? '' }));
      }

      return reply(answer);
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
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
  it('lists each template with its kind, its type of workday, its hours a week and since when it applies', async () => {
    const { sent } = renderSchedules('/configuracion/horarios', reader, [
      schedule('a', 'OFICINA'),
      schedule('b', 'NOCHE', {
        kind: 'WeeklyVariable',
        lastVersion: version({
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
      schedule('c', 'LIBRE', {
        kind: 'Unscheduled',
        lastVersion: version({
          definition: { days: {} },
          weeklyScheduledMinutes: 0,
          dailyScheduledMinutes: {},
        }),
      }),
    ]);

    const table = await screen.findByRole('table', {
      name: 'Plantillas de horario con su tipo, su jornada y sus horas por semana',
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
      ['OFICINA', 'Horario OFICINA', 'Fijo', 'Diurna', '40 h 00 min', '04/01/2027'],
      [
        'NOCHE',
        'Horario NOCHE',
        'Semanal variable',
        'Nocturna',
        '48 h 00 min',
        '01/02/2027Con advertencias aceptadas',
      ],
      ['LIBRE', 'Horario LIBRE', 'Sin horario', 'Sin jornada', '0 min', '04/01/2027'],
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

describe('UX-095, a new template', () => {
  it('saves an office week as a fixed template with its meal, then shows it in the list', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user);
    expect(
      screen.getByText('Tipo: fijo, con el mismo horario cada día trabajado.'),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));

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

  it('sends a week with different hours on Saturday as a weekly variable template, without a meal when it has none', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user, 'SEMANA-INGLESA');
    await user.click(screen.getByRole('checkbox', { name: 'Sábado, trabaja' }));
    fireEvent.change(screen.getByLabelText('Sábado, fin'), { target: { value: '14:00' } });
    await user.click(screen.getByRole('checkbox', { name: 'Incluye comida' }));

    expect(
      screen.getByText('Tipo: semanal variable, con horarios distintos según el día.'),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));

    await waitFor(() => {
      expect(posts(sent)).toHaveLength(1);
    });
    const draft = posts(sent)[0]?.body as WorkScheduleDraft;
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

  it('asks for a worked day before sending anything', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: created,
    });

    await fillHeader(user);
    for (const day of ['Lunes', 'Martes', 'Miércoles', 'Jueves', 'Viernes']) {
      await user.click(screen.getByRole('checkbox', { name: `${day}, trabaja` }));
    }
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));

    const week = screen.getByRole('group', { name: 'Días y horas' });
    expect(await within(week).findByText('Marca al menos un día trabajado.')).toBeInTheDocument();
    expect(posts(sent)).toHaveLength(0);
  });

  it('ties the error of a day to its start and its end (MINOR of #135)', async () => {
    const user = userEvent.setup();
    const { sent } = renderSchedules('/configuracion/horarios/nuevo', manager, []);

    await fillHeader(user);
    fireEvent.change(screen.getByLabelText('Lunes, inicio'), { target: { value: '' } });
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));

    const message = /Lunes: escribe la hora de inicio y la de fin/;
    await waitFor(() => {
      expect(screen.getByLabelText('Lunes, inicio')).toHaveAccessibleDescription(message);
    });
    expect(screen.getByLabelText('Lunes, fin')).toHaveAccessibleDescription(message);
    expect(screen.getByLabelText('Martes, inicio')).not.toHaveAccessibleDescription(message);
    expect(posts(sent)).toHaveLength(0);
  });

  it('answers a code already in use on its field', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () => ({
        status: 409,
        body: { status: 409, code: 'DuplicateWorkScheduleCode' },
      }),
    });

    await fillHeader(user);
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));

    expect(
      await screen.findAllByText('Ya existe una plantilla con esa clave. Usa otra.'),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Clave/)).toHaveAttribute('aria-invalid', 'true');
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
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('El horario excede lo que permite la LFT');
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

  it('takes the warnings away when the form changes, so it never saves what the person has not read', async () => {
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
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));
    expect(await screen.findByText('El horario excede lo que permite la LFT')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Lunes, fin'), { target: { value: '20:00' } });

    expect(screen.queryByText('El horario excede lo que permite la LFT')).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Guardar con estas advertencias' }),
    ).not.toBeInTheDocument();
    expect(posts(sent)).toHaveLength(1);
  });

  it('places the errors of the API on the day, the meal or the field they are about', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () => ({
        status: 400,
        body: {
          status: 400,
          code: 'ValidationFailed',
          errors: {
            'definition.days.Mon.segments[0].start': ['La entrada debe ser anterior a la salida.'],
            'definition.days.Tue.breaks[0].window': ['La comida debe quedar dentro del turno.'],
            name: ['El nombre es demasiado largo.'],
          },
        },
      }),
    });

    await fillHeader(user);
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));

    const week = screen.getByRole('group', { name: 'Días y horas' });
    expect(
      await within(week).findByText('Lunes: La entrada debe ser anterior a la salida.'),
    ).toBeInTheDocument();
    const mealGroup = screen.getByRole('group', { name: 'Comida' });
    expect(
      within(mealGroup).getByText('Martes: La comida debe quedar dentro del turno.'),
    ).toBeInTheDocument();
    // The summary links the meal to its checkbox, which says why (MINOR of #135).
    expect(screen.getByRole('checkbox', { name: 'Incluye comida' })).toHaveAccessibleDescription(
      'Martes: La comida debe quedar dentro del turno.',
    );
    expect(screen.getByLabelText(/^Nombre/)).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getAllByText('El nombre es demasiado largo.')).not.toHaveLength(0);
  });

  it('says why a scope smaller than the tenant cannot save a template', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () => ({ status: 403, body: { status: 403, code: 'Forbidden' } }),
    });

    await fillHeader(user);
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));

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

    await fillHeader(user);
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));
    expect(await screen.findByText('Algo salió mal')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Guardaste el horario OFICINA-9-18.',
    );
    const [lost, again] = posts(sent);
    expect(again?.body).toEqual(lost?.body);
    expect(again?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
  });

  it('keeps the form and gives the support code when the answer is not one it can place', async () => {
    const user = userEvent.setup();
    renderSchedules('/configuracion/horarios/nuevo', manager, [], {
      create: () => ({
        status: 500,
        body: { status: 500, code: 'InternalError', traceId: '7f3k2qxa9c1e4b6d8f0a2c4e6b8d0f1a' },
      }),
    });

    await fillHeader(user);
    await user.click(screen.getByRole('button', { name: 'Guardar horario' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Algo salió mal');
    expect(alert).toHaveTextContent('Código: 7F3K-2QXA');
    // The person sends it again from the same form.
    expect(screen.getByLabelText(/^Clave/)).toHaveValue('OFICINA-9-18');
    expect(screen.getByRole('button', { name: 'Guardar horario' })).toBeEnabled();
  });
});

const week = (rows: Partial<Record<number, Partial<DayRow>>>): DayRow[] =>
  Array.from({ length: 7 }, (_, index) => ({
    works: false,
    start: '09:00',
    end: '18:00',
    ...rows[index],
  }));
const noMeal: Meal = {
  enabled: false,
  from: '14:00',
  to: '15:00',
  minutes: 60,
  computable: false,
  punchRequired: false,
};

describe('the definition of the grid', () => {
  it('is fixed when every day worked has the same hours, whatever the days not worked say', () => {
    expect(kindOf(week({ 0: { works: true }, 1: { works: true }, 5: { end: '14:00' } }))).toBe(
      'Fixed',
    );
    expect(kindOf(week({ 0: { works: true }, 5: { works: true, end: '14:00' } }))).toBe(
      'WeeklyVariable',
    );
    expect(kindOf(week({}))).toBe('Fixed');
  });

  it('leaves out the days not worked, and the meal when there is none', () => {
    expect(
      definitionOf(week({ 2: { works: true, start: '07:00', end: '15:00' } }), noMeal),
    ).toEqual({ days: { Wed: { segments: [{ start: '07:00', end: '15:00' }] } } });
  });

  it('places each error of the API with the day it is about', () => {
    const placed = placeErrors(
      {
        code: ['La clave no es válida.'],
        acceptWarnings: ['La semana excede 42 h.'],
        'definition.days.Sun.breaks[0].expectedMinutes': ['La comida dura de más.'],
        'definition.days.Sat': ['El día no es válido.'],
        kind: ['El tipo no corresponde a los días.'],
      },
      (day) => ({ Sat: 'Sábado', Sun: 'Domingo' })[day as 'Sat' | 'Sun'],
    );

    expect(Object.fromEntries(placed)).toEqual({
      code: ['La clave no es válida.'],
      warnings: ['La semana excede 42 h.'],
      meal: ['Domingo: La comida dura de más.'],
      week: ['Sábado: El día no es válido.', 'El tipo no corresponde a los días.'],
    });
  });
});
