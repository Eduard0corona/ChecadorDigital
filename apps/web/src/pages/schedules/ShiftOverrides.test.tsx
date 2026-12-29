import {
  getShiftOverridesListQueryKey,
  type ShiftOverrideDraft,
  type ShiftOverrideView,
  type WorkScheduleSummary,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter, type InitialEntry } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { pagesClientOf } from '../../app/protectedCache';

/** A session of the tenant with the permissions given, over the whole tenant. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('ShiftOverride.Manage') ? ['HR'] : ['Auditor'],
  permissions,
  permissionsOverOthers: permissions,
});
/** RH: reads the templates, searches the workers, reads and makes changes of shift. */
const hr = tenantSession([
  'Policy.View',
  'Organization.View',
  'Organization.Manage',
  'ShiftOverride.View',
  'ShiftOverride.Manage',
]);
/** Reads the changes of shift and searches the workers, but makes none. */
const reader = tenantSession([
  'Policy.View',
  'Organization.View',
  'Organization.Manage',
  'ShiftOverride.View',
]);
/** Reads the templates only: the changes of shift are not theirs to read. */
const templatesOnly = tenantSession(['Policy.View', 'Organization.View']);

type Definition = WorkScheduleSummary['lastVersion']['definition'];

const schedule = (
  id: string,
  code: string,
  definition: Definition,
  overrides: Partial<WorkScheduleSummary> = {},
): WorkScheduleSummary => ({
  id,
  code,
  name: `Horario ${code}`,
  kind: 'Fixed',
  status: 'Active',
  lastVersion: {
    id: `v-${id}`,
    versionNumber: 1,
    validFrom: '2027-01-04',
    validTo: null,
    definition,
    scheduledWorkdayType: 'Day',
    weeklyScheduledMinutes: 2400,
    dailyScheduledMinutes: {},
    warnings: [],
    warningsAcceptedBy: null,
  },
  ...overrides,
});

const shiftOf = (start: string, end: string) => ({ segments: [{ start, end }] });

/** Monday to Friday from 06:00 to 14:00. */
const morning = schedule('morning', 'MATUTINO', {
  days: Object.fromEntries(
    ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'].map((day) => [day, shiftOf('06:00', '14:00')]),
  ),
});
/** Monday from 09:00 to 18:00 and Saturday from 09:00 to 14:00. */
const office = schedule(
  'office',
  'OFICINA',
  { days: { Mon: shiftOf('09:00', '18:00'), Sat: shiftOf('09:00', '14:00') } },
  { kind: 'WeeklyVariable' },
);

interface Worker {
  id: string;
  displayName: string;
  employeeNumber: string | null;
  status: string;
}

const ana: Worker = {
  id: 'emp-ana',
  displayName: 'Ana López',
  employeeNumber: '0042',
  status: 'Active',
};
const andres: Worker = {
  id: 'emp-andres',
  displayName: 'Andrés Ruiz',
  employeeNumber: null,
  status: 'Active',
};

const change = (
  id: string,
  workdayDate: string,
  overrides: Partial<ShiftOverrideView> = {},
): ShiftOverrideView => ({
  id,
  employeeId: ana.id,
  workdayDate,
  definition: 'Rest',
  isHolidayWorkDesignation: false,
  reason: null,
  warnings: null,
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

interface Api {
  schedules?: WorkScheduleSummary[];
  /** The list of the templates is refused (07: GET /work-schedules needs `Policy.View`). */
  schedulesForbidden?: boolean;
  /** The changes of each worker by their id. */
  overrides?: Record<string, ShiftOverrideView[]>;
  /** The size of the pages of the changes; the API's `limit` when it is not given. */
  overridePageSize?: number;
  /** An answer in place of the list of the changes of a worker. */
  failList?: (employeeId: string) => Reply | undefined;
  /** The answer to a new change; `store` keeps it as the API would (saved, its answer lost). Without an answer, a 201 with the change stored. */
  create?: (
    employeeId: string,
    draft: ShiftOverrideDraft,
    store: () => void,
  ) => Reply | typeof LOST | undefined;
}

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', errors },
});

const OVERRIDES_PATH = /^\/api\/v1\/employees\/([^/]+)\/shift-overrides$/;

/**
 * The app at a path against a fake API: the changes of a worker answer by pages (the cursor is the index of the next item) and by `from` and `to`; the
 * workers are searched by the start of their name or their whole number; a new change is added to what the list answers next. A new change sent again
 * with the key of one already saved gets the answer of that key without saving anything, as `IdempotencyKeyMiddleware` (07 §1.4).
 */
function renderOverrides(
  entry: InitialEntry,
  session: ReturnType<typeof tenantSession>,
  api: Api = {},
) {
  const sent: Sent[] = [];
  const stored: Record<string, ShiftOverrideView[]> = Object.fromEntries(
    Object.entries(api.overrides ?? {}).map(([id, items]) => [id, [...items]]),
  );
  /** The answer of each key whose change was saved. */
  const replays = new Map<string, Reply>();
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
    const page = (items: readonly unknown[], size: number | undefined) => {
      const limit = size ?? Number(parsed.searchParams.get('limit') ?? '50');
      const start = Number(parsed.searchParams.get('cursor') ?? '0');
      const end = start + limit;
      return reply({
        status: 200,
        body: {
          items: items.slice(start, end),
          nextCursor: end < items.length ? String(end) : null,
        },
      });
    };

    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: session });
      case 'GET /api/v1/work-schedules':
        return api.schedulesForbidden === true
          ? reply(problem(403, 'Forbidden'))
          : page(api.schedules ?? [], undefined);
      case 'GET /api/v1/employees': {
        const search = parsed.searchParams.get('search');
        return page(
          [ana, andres].filter(
            (worker) =>
              search === null ||
              worker.displayName.startsWith(search) ||
              worker.employeeNumber === search,
          ),
          undefined,
        );
      }
    }

    const employeeId = OVERRIDES_PATH.exec(parsed.pathname)?.[1];
    if (employeeId !== undefined && method === 'GET') {
      const failure = api.failList?.(employeeId);
      if (failure !== undefined) {
        return reply(failure);
      }

      const from = parsed.searchParams.get('from');
      const to = parsed.searchParams.get('to');
      return page(
        (stored[employeeId] ?? [])
          .filter(
            (item) =>
              (from === null || item.workdayDate >= from) &&
              (to === null || item.workdayDate <= to),
          )
          .sort((first, second) => first.workdayDate.localeCompare(second.workdayDate)),
        api.overridePageSize,
      );
    }

    if (employeeId !== undefined && method === 'POST') {
      const key = new Headers(init.headers).get('Idempotency-Key') ?? '';
      const replay = replays.get(key);
      if (replay !== undefined) {
        return reply(replay);
      }

      const draft = body as ShiftOverrideDraft;
      const saved = change(`new-${String(sent.length)}`, draft.workdayDate ?? '', {
        employeeId,
        definition: draft.definition ?? 'Rest',
        isHolidayWorkDesignation: draft.isHolidayWorkDesignation ?? false,
        reason: draft.reason ?? null,
        warnings: [],
      });
      const answer = api.create?.(employeeId, draft, () => {
        (stored[employeeId] ??= []).push(saved);
        replays.set(key, { status: 201, body: saved });
      }) ?? { status: 201, body: saved };
      if (answer === LOST) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer.status === 201) {
        (stored[employeeId] ??= []).push(answer.body as ShiftOverrideView);
        replays.set(key, answer);
      }

      return reply(answer);
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [entry] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, router, queryClient };
}

/** The 409 `Conflict` of `IdempotencyKeyMiddleware` to the same key (07 §1.4): still running, with `Retry-After`; or done and its answer lost. */
const sameKeyRunning: Reply = {
  status: 409,
  body: { status: 409, code: 'Conflict' },
  headers: { 'Retry-After': '1' },
};
const sameKeyApplied: Reply = { status: 409, body: { status: 409, code: 'Conflict' } };

/** Lets the pending effects and answers run: a request that should not be made would show up meanwhile. */
const settle = () =>
  new Promise((resolve) => {
    setTimeout(resolve, 200);
  });

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const LIST = '/configuracion/horarios/cambios';
const NEW = '/configuracion/horarios/cambios/nuevo';
const ANA_PATH = '/api/v1/employees/emp-ana/shift-overrides';
const ANA = 'Ana López, número 0042';

type User = ReturnType<typeof userEvent.setup>;

/** Searches a worker by the start of their name and chooses them. */
async function choose(user: User, search: string, label: string) {
  await user.type(await screen.findByRole('searchbox', { name: 'Buscar trabajador' }), search);
  await user.click(await screen.findByRole('radio', { name: label }));
}

/** Fills the form of a new change: the day, the shift (or rest) and the reason. */
async function fillChange(
  user: User,
  { date = '2027-01-06', shift = 'Lunes, 09:00 a 18:00', reason = '' } = {},
) {
  fireEvent.change(screen.getByLabelText(/^Día/), { target: { value: date } });
  const select = screen.getByRole('combobox', { name: /^Turno o descanso/ });
  await within(select).findByRole('option', { name: shift });
  await user.selectOptions(select, shift);
  if (reason !== '') {
    await user.type(screen.getByRole('textbox', { name: /^Motivo/ }), reason);
  }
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

describe('the changes of shift of a worker (UX-095)', () => {
  it('are a section of Horarios for whoever reads them', async () => {
    renderOverrides(LIST, hr);

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de horarios' });
    expect(within(tabs).getByRole('link', { name: 'Cambios de turno' })).toHaveAttribute(
      'aria-current',
      'page',
    );
  });

  it('are no section for whoever cannot read them', async () => {
    renderOverrides('/configuracion/horarios', templatesOnly);

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de horarios' });
    expect(within(tabs).getByRole('link', { name: 'Asignaciones' })).toBeInTheDocument();
    expect(within(tabs).queryByRole('link', { name: 'Cambios de turno' })).not.toBeInTheDocument();
  });

  it('shows the changes of the worker found by date, with what they schedule, the holiday designated and the reason', async () => {
    const user = userEvent.setup();
    const { sent } = renderOverrides(LIST, hr, {
      schedules: [morning, office],
      overrides: {
        [ana.id]: [
          change('o-2', '2027-01-09', {
            definition: { workScheduleVersionId: 'v-office', day: 'Sat' },
            isHolidayWorkDesignation: true,
            reason: 'Inventario anual',
          }),
          change('o-1', '2027-01-06'),
          change('o-3', '2027-01-12', {
            definition: { workScheduleVersionId: 'v-older', day: 'Tue' },
          }),
        ],
      },
    });

    await choose(user, 'Ana', ANA);

    const table = await screen.findByRole('table', {
      name: `Cambios de turno de ${ANA} por fecha, con lo que se programa, el festivo designado y el motivo`,
    });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(rows.map((row) => row.textContent)).toEqual([
      'Miércoles 06/01/2027DescansoSin motivo',
      'Sábado 09/01/2027OFICINA · Sábado, 09:00 a 14:00Designado para laborarlo (art. 75)Inventario anual',
      'Martes 12/01/2027Martes de una versión anterior de su plantillaSin motivo',
    ]);
    const [read] = requests(sent, 'GET', ANA_PATH);
    expect(read?.search.get('limit')).toBe('200');
    expect(read?.search.has('from')).toBe(false);
  });

  it('names the day of a shift whose template cannot be read', async () => {
    const user = userEvent.setup();
    renderOverrides(LIST, hr, {
      schedulesForbidden: true,
      overrides: {
        [ana.id]: [
          change('o-1', '2027-01-09', {
            definition: { workScheduleVersionId: 'v-office', day: 'Sat' },
          }),
          change('o-2', '2027-01-10'),
          change('o-3', '2027-01-11', { definition: { day: 'Mon' } }),
        ],
      },
    });

    await choose(user, 'Ana', ANA);

    expect(await screen.findByText('Sábado (plantilla no disponible)')).toBeInTheDocument();
    expect(screen.getByText('Descanso')).toBeInTheDocument();
    expect(screen.getByText('No se pudo leer')).toBeInTheDocument();
  });

  it('asks the API for the days between the dates written, and for none while they are not valid', async () => {
    const user = userEvent.setup();
    const { sent } = renderOverrides(LIST, hr, {
      overrides: { [ana.id]: [change('o-1', '2027-01-06'), change('o-2', '2027-02-10')] },
    });

    await choose(user, 'Ana', ANA);
    expect(await screen.findByText('Miércoles 10/02/2027')).toBeInTheDocument();

    expect(screen.getByText('Miércoles 06/01/2027')).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Desde'), { target: { value: '2027-02-01' } });
    await waitFor(() => {
      expect(requests(sent, 'GET', ANA_PATH)).toHaveLength(2);
    });
    expect(await screen.findByText('Miércoles 10/02/2027')).toBeInTheDocument();
    expect(screen.queryByText('Miércoles 06/01/2027')).not.toBeInTheDocument();
    expect(requests(sent, 'GET', ANA_PATH).at(-1)?.search.get('from')).toBe('2027-02-01');

    const before = requests(sent, 'GET', ANA_PATH).length;
    fireEvent.change(screen.getByLabelText('Hasta'), { target: { value: '2027-01-31' } });
    expect(await screen.findByLabelText('Hasta')).toHaveAccessibleDescription(
      'La fecha final no puede ser anterior a la inicial.',
    );
    await settle();
    expect(requests(sent, 'GET', ANA_PATH)).toHaveLength(before);
    expect(screen.queryByRole('table')).not.toBeInTheDocument();

    fireEvent.change(screen.getByLabelText('Hasta'), { target: { value: '2027-02-28' } });
    expect(await screen.findByText('Miércoles 10/02/2027')).toBeInTheDocument();
    expect(requests(sent, 'GET', ANA_PATH).at(-1)?.search.get('to')).toBe('2027-02-28');
  });

  it('reads the next page when asked', async () => {
    const user = userEvent.setup();
    renderOverrides(LIST, hr, {
      overrides: { [ana.id]: [change('o-1', '2027-01-06'), change('o-2', '2027-01-07')] },
      overridePageSize: 1,
    });

    await choose(user, 'Ana', ANA);
    expect(await screen.findByText('Miércoles 06/01/2027')).toBeInTheDocument();
    expect(screen.queryByText('Jueves 07/01/2027')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Ver más cambios' }));

    expect(await screen.findByText('Jueves 07/01/2027')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Ver más cambios' })).not.toBeInTheDocument();
  });

  it('says when the worker has no changes, and how to make one only to whoever makes them', async () => {
    const user = userEvent.setup();
    renderOverrides(LIST, hr);

    await choose(user, 'Ana', ANA);

    expect(await screen.findByText('Sin cambios de turno')).toBeInTheDocument();
    expect(screen.getByText('Registra uno con «Nuevo cambio de turno».')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Nuevo cambio de turno' })).toBeInTheDocument();
  });

  it('offers no new change to whoever only reads them', async () => {
    const user = userEvent.setup();
    renderOverrides(LIST, reader);

    await choose(user, 'Ana', ANA);

    expect(await screen.findByText('Sin cambios de turno')).toBeInTheDocument();
    expect(screen.queryByText('Registra uno con «Nuevo cambio de turno».')).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Nuevo cambio de turno' })).not.toBeInTheDocument();
  });

  it.each([
    [NEW, reader],
    [LIST, templatesOnly],
  ])('keeps %s behind its permission', async (path, session) => {
    renderOverrides(path, session);

    expect(
      await screen.findByText(
        'No tienes acceso a esta sección. Si crees que es un error, habla con RH.',
      ),
    ).toBeInTheDocument();
  });

  it.each([
    [problem(404, 'NotFound'), 'Ese trabajador no existe o no está en tu alcance'],
    [problem(403, 'Forbidden'), 'No puedes ver los cambios de turno'],
    [problem(400, 'ValidationFailed', { cursor: ['El cursor no es válido.'] }), 'Algo salió mal'],
  ])('explains a list the API refuses (%#)', async (answer, title) => {
    const user = userEvent.setup();
    renderOverrides(LIST, hr, { failList: () => answer });

    await choose(user, 'Ana', ANA);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(title);
    expect(alert).toHaveTextContent('7F3K-2QXA');
    // Only an error the page cannot explain offers to retry: a 404 or a 403 would answer the same again.
    expect(within(alert).queryByRole('button', { name: 'Reintentar' }) !== null).toBe(
      answer.status === 400,
    );
  });
});

describe('a new change of shift (RN-040, RN-041)', () => {
  it('starts from the worker of the list, saves the change with its key and says so in the list', async () => {
    const user = userEvent.setup();
    const { sent } = renderOverrides(LIST, hr, { schedules: [morning, office] });

    await choose(user, 'Ana', ANA);
    await user.click(await screen.findByRole('link', { name: 'Nuevo cambio de turno' }));

    expect(
      await screen.findByRole('heading', { name: 'Nuevo cambio de turno' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('radio', { name: ANA })).toBeChecked();
    await fillChange(user, { reason: '  Cubre la baja de un compañero  ' });
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Guardaste el cambio de turno de ${ANA} del 06/01/2027.`,
    );
    expect(await screen.findByText('OFICINA · Lunes, 09:00 a 18:00')).toBeInTheDocument();
    expect(screen.getByText('Cubre la baja de un compañero')).toBeInTheDocument();
    const [post] = requests(sent, 'POST', ANA_PATH);
    expect(post?.body).toEqual({
      workdayDate: '2027-01-06',
      definition: { workScheduleVersionId: 'v-office', day: 'Mon' },
      reason: 'Cubre la baja de un compañero',
    });
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
  });

  it('offers the days with segments of the active fixed and weekly templates by template, and rest', async () => {
    renderOverrides(NEW, hr, {
      schedules: [
        morning,
        office,
        schedule('flex', 'FLEXIBLE', { flex: { band: ['07:00', '10:00'] } }, { kind: 'Flexible' }),
        schedule(
          'old',
          'ANTERIOR',
          { days: { Mon: shiftOf('07:00', '15:00') } },
          { status: 'Inactive' },
        ),
      ],
    });

    const select = await screen.findByRole('combobox', { name: /^Turno o descanso/ });
    await within(select).findByRole('option', { name: 'Sábado, 09:00 a 14:00' });
    expect(
      within(select)
        .getAllByRole('group')
        .map((group) => group.getAttribute('label')),
    ).toEqual(['MATUTINO · Horario MATUTINO', 'OFICINA · Horario OFICINA']);
    expect(within(select).getByRole('option', { name: 'Descanso' })).toBeInTheDocument();
    expect(within(select).getAllByRole('option')).toHaveLength(1 + 1 + 5 + 2);
  });

  it('designates the holiday only with a shift, and schedules rest without it', async () => {
    const user = userEvent.setup();
    const { sent } = renderOverrides(NEW, hr, { schedules: [office] });

    await choose(user, 'Ana', ANA);
    expect(
      screen.queryByRole('checkbox', { name: 'Designar el festivo para laborarlo (art. 75)' }),
    ).not.toBeInTheDocument();
    await fillChange(user);
    await user.click(
      screen.getByRole('checkbox', { name: 'Designar el festivo para laborarlo (art. 75)' }),
    );
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));
    await screen.findByRole('status');

    expect(requests(sent, 'POST', ANA_PATH)[0]?.body).toEqual({
      workdayDate: '2027-01-06',
      definition: { workScheduleVersionId: 'v-office', day: 'Mon' },
      isHolidayWorkDesignation: true,
    });
  });

  it('leaves the designation behind with the shift: rest goes without it', async () => {
    const user = userEvent.setup();
    const { sent } = renderOverrides(NEW, hr, { schedules: [office] });

    await choose(user, 'Ana', ANA);
    await fillChange(user);
    await user.click(
      screen.getByRole('checkbox', { name: 'Designar el festivo para laborarlo (art. 75)' }),
    );
    await user.selectOptions(
      screen.getByRole('combobox', { name: /^Turno o descanso/ }),
      'Descanso',
    );
    expect(
      screen.queryByRole('checkbox', { name: 'Designar el festivo para laborarlo (art. 75)' }),
    ).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));
    await screen.findByRole('status');

    expect(requests(sent, 'POST', ANA_PATH)[0]?.body).toEqual({
      workdayDate: '2027-01-06',
      definition: 'Rest',
    });
  });

  it('sends nothing without a worker, a day or a shift, or with a reason that is not one line, and links each error to its field', async () => {
    const user = userEvent.setup();
    const { sent } = renderOverrides(NEW, hr, { schedules: [office] });

    await screen.findByRole('heading', { name: 'Nuevo cambio de turno' });
    fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), {
      target: { value: 'Primera parte\tsegunda parte' },
    });
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    const summary = await screen.findByRole('alert');
    expect(
      within(summary)
        .getAllByRole('link')
        .map((link) => [link.textContent, link.getAttribute('href')]),
    ).toEqual([
      ['Busca y elige al trabajador.', '#cambio-trabajador'],
      ['Elige el día del cambio.', '#cambio-dia'],
      ['Elige un turno o descanso.', '#cambio-turno'],
      ['Escribe el motivo en una línea de hasta 200 caracteres, o déjalo vacío.', '#cambio-motivo'],
    ]);
    // Each link goes to a control that is on the page.
    for (const link of within(summary).getAllByRole('link')) {
      expect(document.querySelector(link.getAttribute('href') ?? '')).not.toBeNull();
    }

    await settle();
    expect(requests(sent, 'POST', ANA_PATH)).toHaveLength(0);
  });

  it('shows the warnings of the LFT and saves with them only while the form holds what was sent', async () => {
    const user = userEvent.setup();
    const warning = 'El miércoles 06/01/2027 programa 10 h; la jornada máxima es de 8 h.';
    const { sent } = renderOverrides(NEW, hr, {
      schedules: [office],
      create: (_, draft) =>
        draft.acceptWarnings === true
          ? undefined
          : problem(400, 'ScheduleWarningsNotAccepted', { acceptWarnings: [warning] }),
    });

    await choose(user, 'Ana', ANA);
    await fillChange(user, { reason: 'Inventario' });
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    const panel = await screen.findByRole('alert');
    expect(panel).toHaveTextContent('El cambio excede lo que permite la LFT');
    expect(panel).toHaveTextContent(warning);

    // A change to the form hides them: they were about what was sent (D14).
    await user.type(screen.getByRole('textbox', { name: /^Motivo/ }), ' anual');
    expect(screen.queryByText(warning)).not.toBeInTheDocument();
    await user.clear(screen.getByRole('textbox', { name: /^Motivo/ }));
    await user.type(screen.getByRole('textbox', { name: /^Motivo/ }), 'Inventario');
    expect(await screen.findByText(warning)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Guardar con estas advertencias' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Guardaste el cambio de turno');
    const posts = requests(sent, 'POST', ANA_PATH);
    expect(posts.map((post) => (post.body as ShiftOverrideDraft).acceptWarnings)).toEqual([
      undefined,
      true,
    ]);
    expect(posts[1]?.body).toEqual({ ...(posts[0]?.body as object), acceptWarnings: true });
    expect(posts[1]?.headers.get('Idempotency-Key')).not.toBe(
      posts[0]?.headers.get('Idempotency-Key'),
    );
  });

  it('never saves what the rules of minors forbid, which is not a warning to accept', async () => {
    const user = userEvent.setup();
    const { sent } = renderOverrides(NEW, hr, {
      schedules: [office],
      create: () => problem(422, 'ScheduleViolatesLaw'),
    });

    await choose(user, 'Ana', ANA);
    await fillChange(user);
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Este cambio no se puede guardar');
    expect(alert).toHaveTextContent('No es una advertencia que se pueda aceptar');
    expect(
      screen.queryByRole('button', { name: 'Guardar con estas advertencias' }),
    ).not.toBeInTheDocument();
    expect(requests(sent, 'POST', ANA_PATH)).toHaveLength(1);
  });

  it.each([
    [problem(403, 'Forbidden'), 'No puedes cambiar turnos'],
    [problem(404, 'NotFound'), 'No encontramos al trabajador o el turno'],
    [problem(503, 'Unavailable'), 'No sabemos si se guardó el cambio'],
    [
      problem(400, 'ValidationFailed', { body: ['El cuerpo no es JSON válido.'] }),
      'Algo salió mal',
    ],
  ])('explains a refusal of the API (%#)', async (answer, title) => {
    const user = userEvent.setup();
    renderOverrides(NEW, hr, { schedules: [office], create: () => answer });

    await choose(user, 'Ana', ANA);
    await fillChange(user);
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(title);
    expect(alert).toHaveTextContent('7F3K-2QXA');
    expect(screen.getByLabelText(/^Día/)).toHaveValue('2027-01-06');
  });

  it('puts each error of the API on its field in the words of the page', async () => {
    const user = userEvent.setup();
    renderOverrides(NEW, hr, {
      schedules: [office],
      create: () =>
        problem(400, 'ValidationFailed', {
          workdayDate: ['El trabajador no tiene relación laboral y adscripción vigentes ese día.'],
          'definition.day': [
            'Esa versión no trabaja ese día: elige un día con tramos en la versión.',
          ],
          reason: ['El motivo no admite caracteres de control.'],
        }),
    });

    await choose(user, 'Ana', ANA);
    await fillChange(user, { reason: 'Inventario' });
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    await waitFor(() => {
      expect(screen.getByLabelText(/^Día/)).toHaveAccessibleDescription(
        'Ese día no se puede cambiar: elige uno en que el trabajador tenga relación laboral y adscripción vigentes, y que el catálogo normativo cubra.',
      );
    });
    expect(screen.getByRole('combobox', { name: /^Turno o descanso/ })).toHaveAccessibleDescription(
      /La plantilla ya no trabaja ese día de la semana\. Elige otro turno o descanso\.$/,
    );
    expect(screen.getByRole('textbox', { name: /^Motivo/ })).toHaveAccessibleDescription(
      /Escribe el motivo en una línea de hasta 200 caracteres, o déjalo vacío\.$/,
    );
    expect(
      within(screen.getByRole('alert'))
        .getAllByRole('link')
        .map((link) => link.getAttribute('href')),
    ).toEqual(['#cambio-dia', '#cambio-turno', '#cambio-motivo']);
  });

  it('says that a template that is no longer active cannot be used', async () => {
    const user = userEvent.setup();
    renderOverrides(NEW, hr, {
      schedules: [office],
      create: () =>
        problem(400, 'ValidationFailed', {
          'definition.workScheduleVersionId': ['La plantilla de esa versión no está activa.'],
        }),
    });

    await choose(user, 'Ana', ANA);
    await fillChange(user);
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    await waitFor(() => {
      expect(
        screen.getByRole('combobox', { name: /^Turno o descanso/ }),
      ).toHaveAccessibleDescription(/Ese turno ya no se puede usar/);
    });
  });

  it.each([
    [
      false,
      'Ese día es festivo para el trabajador: para programarle un turno, márcalo como designado para laborarlo (art. 75), o programa descanso.',
    ],
    [true, 'Ese día no es festivo para el trabajador: quita la designación.'],
  ])(
    'says why the designation is refused by what was sent (designated: %s)',
    async (designated, message) => {
      const user = userEvent.setup();
      renderOverrides(NEW, hr, {
        schedules: [office],
        create: () =>
          problem(400, 'ValidationFailed', {
            isHolidayWorkDesignation: ['Texto de la API.'],
          }),
      });
      const designation = () =>
        screen.getByRole('checkbox', { name: 'Designar el festivo para laborarlo (art. 75)' });

      await choose(user, 'Ana', ANA);
      await fillChange(user);
      if (designated) {
        await user.click(designation());
      }

      await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

      await waitFor(() => {
        expect(designation()).toHaveAccessibleDescription(new RegExp(`${escape(message)}$`));
      });
      expect(designation()).toBeInvalid();
    },
  );

  it('drops the error of the designation from the summary when its control leaves the page (MINOR of #412)', async () => {
    const user = userEvent.setup();
    renderOverrides(NEW, hr, {
      schedules: [office],
      create: () =>
        problem(400, 'ValidationFailed', { isHolidayWorkDesignation: ['Texto de la API.'] }),
    });

    await choose(user, 'Ana', ANA);
    await fillChange(user);
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));
    const summary = await screen.findByRole('alert');
    expect(within(summary).getByRole('link')).toHaveAttribute('href', '#cambio-festivo');

    await user.selectOptions(
      screen.getByRole('combobox', { name: /^Turno o descanso/ }),
      'Descanso',
    );

    await waitFor(() => {
      expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });

    // Its error went with it: the control comes back without it.
    await user.selectOptions(
      screen.getByRole('combobox', { name: /^Turno o descanso/ }),
      'Lunes, 09:00 a 18:00',
    );
    expect(
      screen.getByRole('checkbox', { name: 'Designar el festivo para laborarlo (art. 75)' }),
    ).toBeValid();
  });

  it('puts a second change of the same day on the day', async () => {
    const user = userEvent.setup();
    renderOverrides(NEW, hr, {
      schedules: [office],
      create: () => problem(409, 'DuplicateShiftOverride'),
    });

    await choose(user, 'Ana', ANA);
    await fillChange(user);
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    await waitFor(() => {
      expect(screen.getByLabelText(/^Día/)).toHaveAccessibleDescription(
        'El trabajador ya tiene un cambio de turno ese día: revísalo en la lista de sus cambios o elige otro día.',
      );
    });
  });

  it('sends the same key again after an answer that was lost, and another one for another worker', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent } = renderOverrides(NEW, hr, {
      schedules: [office],
      create: () => {
        calls += 1;
        return calls <= 2 ? LOST : undefined;
      },
    });

    await choose(user, 'Ana', ANA);
    await fillChange(user);
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('No sabemos si se guardó el cambio');
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));
    await waitFor(() => {
      expect(requests(sent, 'POST', ANA_PATH)).toHaveLength(2);
    });

    await user.clear(screen.getByRole('searchbox', { name: 'Buscar trabajador' }));
    await choose(user, 'Andrés', 'Andrés Ruiz');
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Guardaste el cambio de turno de Andrés Ruiz del 06/01/2027.',
    );
    const [lost, again] = requests(sent, 'POST', ANA_PATH);
    const [other] = requests(sent, 'POST', '/api/v1/employees/emp-andres/shift-overrides');
    expect(again?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    expect(other?.body).toEqual(lost?.body);
    expect(other?.headers.get('Idempotency-Key')).not.toBe(lost?.headers.get('Idempotency-Key'));
  });

  it('says the change is still being saved when its key is still running, and saving again sends the same body with the same key (07 §1.4)', async () => {
    const user = userEvent.setup();
    const answers: (Reply | typeof LOST)[] = [LOST, sameKeyRunning];
    const { sent } = renderOverrides(NEW, hr, {
      schedules: [office],
      create: () => answers.shift(),
    });

    await choose(user, 'Ana', ANA);
    await fillChange(user);
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('No sabemos si se guardó el cambio');
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    expect(await screen.findByText('El cambio todavía se está guardando')).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent(
      'Espera unos segundos y vuelve a guardarlo: con los mismos datos no se guarda dos veces.',
    );
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Guardaste el cambio de turno de ${ANA} del 06/01/2027.`,
    );
    const [lost, running, again] = requests(sent, 'POST', ANA_PATH);
    for (const request of [running, again]) {
      expect(request?.body).toEqual(lost?.body);
      expect(request?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    }
  });

  it('says the change was already saved when its key was applied, reads the list of the worker again and links to it, never the standard error', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent, router, queryClient } = renderOverrides(LIST, hr, {
      schedules: [office],
      create: (_employeeId, _draft, store) => {
        calls += 1;
        if (calls === 1) {
          return LOST;
        }

        // The API saved it, and its answer was not kept: the same key gets the 409 without `Retry-After`.
        store();
        return sameKeyApplied;
      },
    });

    await choose(user, 'Ana', ANA);
    expect(await screen.findByText('Sin cambios de turno')).toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Nuevo cambio de turno' }));
    await fillChange(user);
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('No sabemos si se guardó el cambio');
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    const notice = await screen.findByRole('status');
    expect(notice).toHaveTextContent(
      'El cambio de turno ya se había guardado, pero se perdió su respuesta. Está en la lista de cambios del trabajador.',
    );
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    // The page opens nothing it does not know: it stays, and the list of the worker it links to will be read again.
    expect(router.state.location.pathname).toBe(NEW);
    const lists = pagesClientOf(queryClient)
      .getQueryCache()
      .findAll({ queryKey: getShiftOverridesListQueryKey(ana.id) });
    expect(lists.length).toBeGreaterThan(0);
    expect(lists.every((query) => query.state.isInvalidated)).toBe(true);
    const [lost, applied] = requests(sent, 'POST', ANA_PATH);
    expect(applied?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    expect(requests(sent, 'POST', ANA_PATH)).toHaveLength(2);

    await user.click(within(notice).getByRole('link', { name: 'Ver sus cambios de turno' }));

    expect(await screen.findByText('OFICINA · Lunes, 09:00 a 18:00')).toBeInTheDocument();
    expect(screen.getByRole('radio', { name: ANA })).toBeChecked();
  });

  it('says it does not know whether the change was saved after an answer that never arrived, reads the list of the worker again, and saving again sends the same body with the same key', async () => {
    const user = userEvent.setup();
    let saves = 0;
    const { sent, queryClient } = renderOverrides(LIST, hr, {
      schedules: [office],
      create: (_employeeId, _draft, store) => {
        // The API saved it, and its answer never arrived.
        saves += 1;
        store();
        return LOST;
      },
    });

    await choose(user, 'Ana', ANA);
    expect(await screen.findByText('Sin cambios de turno')).toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Nuevo cambio de turno' }));
    await fillChange(user);
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('No sabemos si se guardó el cambio');
    // The list of the changes of the worker, where the person would look for it, will be read again.
    const lists = pagesClientOf(queryClient)
      .getQueryCache()
      .findAll({ queryKey: getShiftOverridesListQueryKey(ana.id) });
    expect(lists.length).toBeGreaterThan(0);
    expect(lists.every((query) => query.state.isInvalidated)).toBe(true);
    await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Guardaste el cambio de turno de ${ANA} del 06/01/2027.`,
    );
    const [lost, again] = requests(sent, 'POST', ANA_PATH);
    expect(again?.body).toEqual(lost?.body);
    expect(again?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    // The API answered the key again without saving it twice: the list of the worker has it once.
    expect(saves).toBe(1);
    expect(await screen.findAllByText('OFICINA · Lunes, 09:00 a 18:00')).toHaveLength(1);
  });

  it.each(['Guardar con estas advertencias', 'Guardar cambio de turno'])(
    'after accepting the warnings with an answer that never arrived, keeps them and "%s" sends the same body with the same key, so the change is saved once',
    async (button) => {
      const user = userEvent.setup();
      const warning = 'El miércoles 06/01/2027 programa 10 h; la jornada máxima es de 8 h.';
      let saves = 0;
      const { sent } = renderOverrides(NEW, hr, {
        schedules: [office],
        create: (_employeeId, draft, store) => {
          if (draft.acceptWarnings !== true) {
            return problem(400, 'ScheduleWarningsNotAccepted', { acceptWarnings: [warning] });
          }

          // The API saved it, and its answer never arrived.
          saves += 1;
          store();
          return LOST;
        },
      });

      await choose(user, 'Ana', ANA);
      await fillChange(user, { reason: 'Inventario' });
      await user.click(screen.getByRole('button', { name: 'Guardar cambio de turno' }));
      await user.click(
        await screen.findByRole('button', { name: 'Guardar con estas advertencias' }),
      );
      expect(await screen.findByText('No sabemos si se guardó el cambio')).toBeInTheDocument();
      // The API may have saved it: what the person accepted is still on the page, to send it again as it was.
      expect(screen.getByText(warning)).toBeInTheDocument();

      await user.click(screen.getByRole('button', { name: button }));

      expect(await screen.findByRole('status')).toHaveTextContent(
        `Guardaste el cambio de turno de ${ANA} del 06/01/2027.`,
      );
      const [, accepted, again] = requests(sent, 'POST', ANA_PATH);
      expect(accepted?.body).toMatchObject({ acceptWarnings: true });
      expect(again?.body).toEqual(accepted?.body);
      expect(again?.headers.get('Idempotency-Key')).toBe(accepted?.headers.get('Idempotency-Key'));
      // Never a second change of the day, which the API refuses (409 `DuplicateShiftOverride`): the list of the worker has it once.
      expect(saves).toBe(1);
      expect(await screen.findAllByText('OFICINA · Lunes, 09:00 a 18:00')).toHaveLength(1);
    },
  );
});

/** A text as a regular expression that finds it as it is. */
function escape(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}
