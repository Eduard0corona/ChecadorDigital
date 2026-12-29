import {
  getShiftRotationsListQueryKey,
  type ScheduleAssignmentDraft,
  type ScheduleAssignmentView,
  type ShiftRotationDraft,
  type ShiftRotationEdit,
  type ShiftRotationView,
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
  roles: permissions.includes('Policy.Manage') ? ['TenantAdmin'] : ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const manager = tenantSession(['Policy.View', 'Policy.Manage', 'Organization.View']);
const reader = tenantSession(['Policy.View', 'Organization.View']);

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
const flexible = schedule(
  'flex',
  'FLEXIBLE',
  { flex: { band: ['07:00', '10:00'] } },
  { kind: 'Flexible' },
);
const retired = schedule(
  'old',
  'ANTERIOR',
  { days: { Sun: shiftOf('10:00', '16:00') } },
  { status: 'Inactive' },
);

const rotation = (id: string, overrides: Partial<ShiftRotationView> = {}): ShiftRotationView => ({
  id,
  name: 'Planta 1x2',
  cycleLengthDays: 3,
  anchorDate: '2027-01-01',
  positions: [{ workScheduleVersionId: 'v-morning', day: 'Mon' }, 'Rest', 'Rest'],
  status: 'Active',
  crews: [
    { crewCode: 'A', offsetDays: 0 },
    { crewCode: 'B', offsetDays: 1 },
  ],
  warnings: null,
  etag: `e-${id}-1`,
  ...overrides,
});
const plant = rotation('r-plant');
const closed = rotation('r-closed', { name: 'Temporada 2026', status: 'Inactive' });
const single = rotation('r-single', {
  name: 'Guardia',
  crews: [{ crewCode: 'X', offsetDays: 2 }],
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

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

interface Api {
  schedules?: WorkScheduleSummary[];
  rotations?: ShiftRotationView[];
  /** The size of the pages of the rotations; the API's `limit` when it is not given. */
  rotationPageSize?: number;
  /** An answer in place of a page of a list (its path), as a failure. */
  fail?: (path: string) => Reply | undefined;
  /** The answer to a new rotation; `store` keeps it as the API would (saved, its answer lost). Without an answer, a 201 with the rotation stored. */
  create?: (draft: ShiftRotationDraft, store: () => void) => Reply | undefined;
  update?: (id: string, edit: ShiftRotationEdit) => Reply | undefined;
  /** The answer to a new assignment; `store` keeps it as the API would (saved, its answer lost). Without an answer, a 201 with it stored. */
  assign?: (draft: ScheduleAssignmentDraft, store: () => void) => Reply | undefined;
}

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', errors },
});

/**
 * The app at a path against a fake API: the lists answer by pages (the cursor is the index of the next item) and the rotations filter by `status`; a new
 * rotation or a change to one change what the API answers next, and a change needs the ETag of the rotation as it is (else 412). A new rotation or
 * assignment sent again with the key of one already saved gets the answer of that key without saving anything, as `IdempotencyKeyMiddleware` (07 §1.4).
 */
function renderRotations(
  entry: InitialEntry,
  session: ReturnType<typeof tenantSession>,
  api: Api = {},
) {
  const sent: Sent[] = [];
  const stored = [...(api.rotations ?? [])];
  const assignments: ScheduleAssignmentView[] = [];
  /** The answer of each key whose operation was saved. */
  const replays = new Map<string, Reply>();
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    const headers = new Headers(init.headers);
    sent.push({ method, path: parsed.pathname, search: parsed.searchParams, body, headers });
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

    const failure = method === 'GET' ? api.fail?.(parsed.pathname) : undefined;
    if (failure !== undefined) {
      return reply(failure);
    }

    const key = method === 'POST' ? headers.get('Idempotency-Key') : null;
    const replay = key === null ? undefined : replays.get(key);
    if (replay !== undefined) {
      return reply(replay);
    }

    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: session });
      case 'GET /api/v1/work-schedules':
        return page(api.schedules ?? [], undefined);
      case 'GET /api/v1/shift-rotations': {
        const status = parsed.searchParams.get('status');
        return page(
          status === null ? stored : stored.filter((item) => item.status === status),
          api.rotationPageSize,
        );
      }
      case 'POST /api/v1/shift-rotations': {
        const draft = body as ShiftRotationDraft;
        const positions = (draft.positions ?? []) as unknown[];
        const saved = rotation('r-new', {
          name: draft.name ?? '',
          anchorDate: draft.anchorDate ?? '',
          cycleLengthDays: positions.length,
          positions,
          crews: (draft.crews ?? []).map((crew) => ({
            crewCode: crew.crewCode ?? '',
            offsetDays: crew.offsetDays ?? 0,
          })),
          warnings: draft.acceptWarnings === true ? [] : null,
        });
        const answer = api.create?.(draft, () => {
          stored.push(saved);
          replays.set(key ?? '', { status: 201, body: saved });
        }) ?? {
          status: 201,
          body: saved,
        };
        if (answer.status === 201) {
          stored.push(answer.body as ShiftRotationView);
          replays.set(key ?? '', answer);
        }

        return reply(answer);
      }
      case 'GET /api/v1/schedule-assignments':
        return page(assignments, undefined);
      case 'POST /api/v1/schedule-assignments': {
        const draft = body as ScheduleAssignmentDraft;
        const saved: ScheduleAssignmentView = {
          id: `a-${String(assignments.length)}`,
          targetType: draft.targetType ?? '',
          targetId: draft.targetId,
          workScheduleId: draft.workScheduleId,
          shiftRotationId: draft.shiftRotationId ?? null,
          crewCode: draft.crewCode ?? null,
          validFrom: draft.validFrom ?? '',
          validTo: draft.validTo ?? null,
        };
        const answer = api.assign?.(draft, () => {
          assignments.push(saved);
          replays.set(key ?? '', { status: 201, body: saved });
        }) ?? { status: 201, body: saved };
        if (answer.status === 201) {
          assignments.push(answer.body as ScheduleAssignmentView);
          replays.set(key ?? '', answer);
        }

        return reply(answer);
      }
    }

    const one = /^\/api\/v1\/shift-rotations\/([^/]+)$/.exec(parsed.pathname);
    const index = one === null ? -1 : stored.findIndex((item) => item.id === one[1]);
    const found = stored[index];
    if (one !== null && method === 'GET') {
      return reply(found === undefined ? problem(404, 'NotFound') : { status: 200, body: found });
    }

    if (one !== null && method === 'PUT' && found !== undefined) {
      const edit = body as ShiftRotationEdit;
      const answer =
        api.update?.(found.id, edit) ??
        (headers.get('If-Match') !== found.etag
          ? problem(412, 'ConcurrencyConflict')
          : {
              status: 200,
              body: {
                ...found,
                name: edit.name ?? found.name,
                status: edit.status ?? found.status,
                crews: (edit.crews ?? []).map((crew) => ({
                  crewCode: crew.crewCode ?? '',
                  offsetDays: crew.offsetDays ?? 0,
                })),
                etag: `${found.etag}+`,
              },
            });
      if (answer.status === 200) {
        stored.splice(index, 1, answer.body as ShiftRotationView);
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

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

/** The element at an index of a list the test expects to hold it. */
function at(elements: readonly HTMLElement[], index: number): HTMLElement {
  const element = elements[index];
  if (element === undefined) {
    throw new Error(`Nothing at ${String(index)}.`);
  }

  return element;
}

/** The texts of the cells of a row of a table. */
const cellsOf = (row: HTMLElement) =>
  within(row)
    .getAllByRole('cell')
    .map((cell) => cell.textContent);

const LIST = '/configuracion/horarios/rotaciones';
const NEW = '/configuracion/horarios/rotaciones/nueva';
const PLANT = '/configuracion/horarios/rotaciones/r-plant';

/** Chooses the shift or the rest of a day of the cycle, once its option is read. */
async function chooseDay(user: ReturnType<typeof userEvent.setup>, number: number, label: string) {
  const select = screen.getByRole('combobox', { name: `Día ${String(number)} del ciclo` });
  await within(select).findByRole('option', { name: label });
  await user.selectOptions(select, label);
}

/** Writes a rotation of three days (a morning shift and two rests) anchored on Monday 4 January 2027, followed by crews A (0) and B (1). */
async function fillRotation(user: ReturnType<typeof userEvent.setup>, name: string) {
  await user.type(await screen.findByLabelText(/^Nombre/), name);
  fireEvent.change(screen.getByLabelText(/^Fecha ancla/), { target: { value: '2027-01-04' } });
  await chooseDay(user, 1, 'Lunes, 06:00 a 14:00');
  await chooseDay(user, 2, 'Descanso');
  await user.click(screen.getByRole('button', { name: 'Agregar día' }));
  await user.click(screen.getByRole('button', { name: 'Agregar cuadrilla' }));
  await user.type(screen.getByRole('textbox', { name: 'Cuadrilla 2, desfase' }), '1');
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

describe('the list of rotations (UX-095)', () => {
  it('shows each rotation with its cycle, its anchor, its crews and its status, under its own section', async () => {
    const { sent } = renderRotations(LIST, manager, { rotations: [plant, closed] });

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de horarios' });
    expect(within(tabs).getByRole('link', { name: 'Rotaciones' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    const table = await screen.findByRole('table', {
      name: 'Rotaciones con su ciclo, su fecha ancla, sus cuadrillas y su estado',
    });
    const row = within(table).getByRole('row', { name: /Planta 1x2/ });
    expect(cellsOf(row)).toEqual([
      'Planta 1x2',
      '3',
      '01/01/2027',
      'A (desfase 0), B (desfase 1)',
      'Activa',
    ]);
    expect(within(row).getByRole('link', { name: 'Planta 1x2' })).toHaveAttribute('href', PLANT);
    expect(within(table).getByRole('row', { name: /Temporada 2026/ })).toHaveTextContent(
      'Inactiva',
    );
    expect(screen.getByRole('link', { name: 'Nueva rotación' })).toHaveAttribute('href', NEW);
    expect(requests(sent, 'GET', '/api/v1/shift-rotations')[0]?.search.get('limit')).toBe('200');
  });

  it('reads the next page when asked, and offers no new rotation to whoever only reads', async () => {
    const user = userEvent.setup();
    renderRotations(LIST, reader, { rotations: [plant, closed], rotationPageSize: 1 });

    expect(await screen.findByRole('row', { name: /Planta 1x2/ })).toBeInTheDocument();
    expect(screen.queryByRole('row', { name: /Temporada 2026/ })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Ver más rotaciones' }));
    expect(await screen.findByRole('row', { name: /Temporada 2026/ })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Nueva rotación' })).not.toBeInTheDocument();
  });

  it('says when there are none, and how to make the first one', async () => {
    renderRotations(LIST, manager);
    expect(await screen.findByText('Todavía no hay rotaciones')).toBeInTheDocument();
    expect(screen.getByText('Crea la primera con «Nueva rotación».')).toBeInTheDocument();
  });

  it('shows the standard error with a way to retry when the API refuses the list', async () => {
    renderRotations(LIST, manager, {
      rotations: [plant],
      fail: (path) => (path === '/api/v1/shift-rotations' ? problem(403, 'Forbidden') : undefined),
    });

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('button', { name: 'Reintentar' })).toBeInTheDocument();
  });
});

describe('the page of a rotation (RN-042)', () => {
  it('shows its cycle day by day, its crews with the day they are on at the anchor, and the way to assign each one', async () => {
    renderRotations(PLANT, manager, { schedules: [morning], rotations: [plant] });

    expect(
      await screen.findByRole('heading', { name: 'Planta 1x2', level: 1 }),
    ).toBeInTheDocument();
    expect(screen.getByText('01/01/2027')).toBeInTheDocument();
    const cycle = within(screen.getByRole('region', { name: 'Ciclo' }));
    expect((await cycle.findAllByRole('listitem')).map((item) => item.textContent)).toEqual([
      'Día 1 MATUTINO · Lunes, 06:00 a 14:00',
      'Día 2 Descanso',
      'Día 3 Descanso',
    ]);
    const crews = screen.getByRole('table', { name: /^Cuadrillas/ });
    const crewB = within(crews).getByRole('row', { name: /^B/ });
    expect(cellsOf(crewB)).toEqual(['1', 'Día 2', 'Asignar']);
    expect(within(crewB).getByRole('link', { name: 'Asignar la cuadrilla B' })).toHaveAttribute(
      'href',
      '/configuracion/horarios/asignaciones/nueva?rotacion=r-plant&cuadrilla=B',
    );
    expect(screen.getByRole('link', { name: 'Editar rotación' })).toHaveAttribute(
      'href',
      `${PLANT}/editar`,
    );
  });

  it('previews 4 weeks of every crew from the anchor or from the day asked for', async () => {
    renderRotations(PLANT, manager, { schedules: [morning], rotations: [plant] });

    const preview = await screen.findByRole('table', {
      name: 'Turno de cada cuadrilla por fecha, desde el 01/01/2027',
    });
    const rows = within(preview).getAllByRole('row');
    // A header and 28 days.
    expect(rows).toHaveLength(29);
    expect(within(at(rows, 1)).getByRole('rowheader')).toHaveTextContent('Viernes 01/01/2027');
    await waitFor(() => {
      expect(cellsOf(at(rows, 1))).toEqual([
        'Día 1 MATUTINO · Lunes, 06:00 a 14:00',
        'Día 2 Descanso',
      ]);
    });
    expect(within(at(rows, 28)).getByRole('rowheader')).toHaveTextContent('Jueves 28/01/2027');

    fireEvent.change(screen.getByLabelText(/^Ver desde/), { target: { value: '2026-12-31' } });
    const moved = await screen.findByRole('table', {
      name: 'Turno de cada cuadrilla por fecha, desde el 31/12/2026',
    });
    const first = at(within(moved).getAllByRole('row'), 1);
    // Before the anchor the cycle goes on backwards: crew A is on its last day.
    expect(within(first).getByRole('rowheader')).toHaveTextContent('Jueves 31/12/2026');
    expect(cellsOf(first)).toEqual(['Día 3 Descanso', 'Día 1 MATUTINO · Lunes, 06:00 a 14:00']);
  });

  it('assigns no crew of an inactive rotation, shows the warnings accepted, and names a shift of an older version by its day', async () => {
    renderRotations('/configuracion/horarios/rotaciones/r-closed', manager, {
      schedules: [morning],
      rotations: [
        {
          ...closed,
          positions: [{ workScheduleVersionId: 'v-gone', day: 'Tue' }, 'Rest', 'Rest'],
          warnings: [
            {
              code: 'WeeklyRestMissing',
              legalBasis: 'LFT art. 69',
              day: null,
              from: '2027-01-01',
              message: 'Siete días seguidos sin descanso desde el día 1 del ciclo.',
            },
          ],
        },
      ],
    });

    expect(
      await screen.findByText('Está inactiva: no se asigna de nuevo, y sus asignaciones siguen.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /^Asignar la cuadrilla/ })).not.toBeInTheDocument();
    expect(
      screen.getByText('Siete días seguidos sin descanso desde el día 1 del ciclo.'),
    ).toBeInTheDocument();
    expect(
      within(screen.getByRole('region', { name: 'Ciclo' })).getAllByRole('listitem')[0],
    ).toHaveTextContent('Día 1 Martes de una versión anterior de su plantilla');
  });

  it('offers neither changes nor assignments to whoever only reads', async () => {
    renderRotations(PLANT, reader, { schedules: [morning], rotations: [plant] });
    expect(
      await screen.findByRole('heading', { name: 'Planta 1x2', level: 1 }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Editar rotación' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /^Asignar/ })).not.toBeInTheDocument();
  });

  it('says that a rotation that is not there does not exist', async () => {
    renderRotations('/configuracion/horarios/rotaciones/r-none', manager, { rotations: [plant] });
    expect(await screen.findByRole('alert')).toHaveTextContent('Esa rotación no existe.');
    expect(screen.getByRole('link', { name: 'Volver a las rotaciones' })).toHaveAttribute(
      'href',
      LIST,
    );
  });
});

describe('a new rotation (RF-TUR-003)', () => {
  it('offers the days with segments of the active fixed and weekly templates only, by template', async () => {
    renderRotations(NEW, manager, { schedules: [morning, office, flexible, retired] });

    const day = await screen.findByRole('combobox', { name: 'Día 1 del ciclo' });
    const groups = await within(day).findAllByRole('group');
    expect(groups.map((group) => group.getAttribute('label'))).toEqual([
      'MATUTINO · Horario MATUTINO',
      'OFICINA · Horario OFICINA',
    ]);
    expect(
      within(at(groups, 1))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Lunes, 09:00 a 18:00', 'Sábado, 09:00 a 14:00']);
    expect(within(day).getByRole('option', { name: 'Descanso' })).toHaveValue('Rest');
    expect(within(day).queryByRole('option', { name: /Domingo/ })).not.toBeInTheDocument();
  });

  it('saves its cycle and its crews with a key of idempotency and shows its preview while it is written', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderRotations(NEW, manager, { schedules: [morning] });

    expect(await screen.findByText(/^La vista previa aparece cuando/)).toHaveAttribute(
      'role',
      'status',
    );
    await fillRotation(user, '  Planta 2x2 ');
    expect(screen.getByRole('textbox', { name: 'Cuadrilla 2, clave' })).toHaveValue('B');
    // A new row is checked with the list, but its messages wait for its controls to lose the focus or for the form to be sent.
    expect(screen.getByRole('textbox', { name: 'Cuadrilla 2, desfase' })).toHaveFocus();
    expect(
      screen.getByRole('textbox', { name: 'Cuadrilla 2, desfase' }),
    ).not.toHaveAccessibleDescription();
    expect(screen.getByText('Días del ciclo: 3.')).toBeInTheDocument();

    const preview = await screen.findByRole('table', {
      name: 'Turno de cada cuadrilla por fecha, desde el 04/01/2027',
    });
    const first = at(within(preview).getAllByRole('row'), 1);
    expect(within(first).getByRole('rowheader')).toHaveTextContent('Lunes 04/01/2027');
    expect(cellsOf(first)).toEqual(['Día 1 MATUTINO · Lunes, 06:00 a 14:00', 'Día 2 Descanso']);

    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    expect(
      await screen.findByText(
        'Guardaste la rotación Planta 2x2. Asígnala a quienes la siguen con «Asignar» en cada cuadrilla.',
      ),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/configuracion/horarios/rotaciones/r-new');
    const [post] = requests(sent, 'POST', '/api/v1/shift-rotations');
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(post?.body).toEqual({
      name: 'Planta 2x2',
      anchorDate: '2027-01-04',
      positions: [{ workScheduleVersionId: 'v-morning', day: 'Mon' }, 'Rest', 'Rest'],
      crews: [
        { crewCode: 'A', offsetDays: 0 },
        { crewCode: 'B', offsetDays: 1 },
      ],
    });
  });

  it('sends nothing while the cycle or the crews are incomplete, and says what is missing', async () => {
    const user = userEvent.setup();
    const { sent } = renderRotations(NEW, manager, { schedules: [morning] });

    await user.click(await screen.findByRole('button', { name: 'Guardar rotación' }));

    const summary = await screen.findByRole('alert');
    expect(summary).toHaveTextContent('Escribe un nombre de 1 a 200 caracteres.');
    expect(summary).toHaveTextContent('Elige la fecha ancla.');
    expect(summary).toHaveTextContent('Día 1: elige un turno o descanso.');
    expect(summary).toHaveTextContent('Día 2: elige un turno o descanso.');
    expect(screen.getByRole('combobox', { name: 'Día 2 del ciclo' })).toHaveAccessibleDescription(
      'Día 2: elige un turno o descanso.',
    );

    // A cycle of rests only, a code twice and an offset outside the cycle.
    await chooseDay(user, 1, 'Descanso');
    await chooseDay(user, 2, 'Descanso');
    await user.click(screen.getByRole('button', { name: 'Agregar cuadrilla' }));
    const code = screen.getByRole('textbox', { name: 'Cuadrilla 2, clave' });
    await user.clear(code);
    await user.type(code, 'a');
    await user.type(screen.getByRole('textbox', { name: 'Cuadrilla 2, desfase' }), '2');
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent('El ciclo necesita al menos un turno.');
    });
    expect(screen.getByRole('textbox', { name: 'Cuadrilla 2, clave' })).toHaveAccessibleDescription(
      'Cuadrilla 2: esa clave ya está en la rotación.',
    );
    expect(
      screen.getByRole('textbox', { name: 'Cuadrilla 2, desfase' }),
    ).toHaveAccessibleDescription('Cuadrilla 2: escribe un desfase de 0 a 1 días.');
    expect(screen.getByRole('button', { name: 'Quitar el día 1 del ciclo' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Quitar la cuadrilla 1' })).toBeEnabled();
    expect(requests(sent, 'POST', '/api/v1/shift-rotations')).toHaveLength(0);

    // A third day makes that offset right: its message goes away without touching it.
    await user.click(screen.getByRole('button', { name: 'Agregar día' }));
    await waitFor(() => {
      expect(
        screen.getByRole('textbox', { name: 'Cuadrilla 2, desfase' }),
      ).not.toHaveAccessibleDescription();
    });
  });

  it('shows the warnings of the LFT and saves with them only when the person accepts what was sent', async () => {
    const user = userEvent.setup();
    const warning = 'La semana del 04/01/2027 programa 54 h; el máximo es de 48 h.';
    const { sent } = renderRotations(NEW, manager, {
      schedules: [morning],
      create: (draft) =>
        draft.acceptWarnings === true
          ? undefined
          : problem(400, 'ScheduleWarningsNotAccepted', { acceptWarnings: [warning] }),
    });

    await fillRotation(user, 'Planta 2x2');
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    const panel = await screen.findByRole('alert');
    expect(panel).toHaveTextContent('La rotación excede lo que permite la LFT');
    expect(panel).toHaveTextContent(warning);

    // A change to the form hides them: they were about what was sent.
    await user.type(screen.getByLabelText(/^Nombre/), ' norte');
    expect(screen.queryByText(warning)).not.toBeInTheDocument();
    await user.clear(screen.getByLabelText(/^Nombre/));
    await user.type(screen.getByLabelText(/^Nombre/), 'Planta 2x2');
    expect(await screen.findByText(warning)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Guardar con estas advertencias' }));

    expect(await screen.findByText(/^Guardaste la rotación Planta 2x2/)).toBeInTheDocument();
    const posts = requests(sent, 'POST', '/api/v1/shift-rotations');
    expect(posts.map((post) => (post.body as ShiftRotationDraft).acceptWarnings)).toEqual([
      undefined,
      true,
    ]);
  });

  it('puts each error of the API where it belongs: a day of the cycle, a field of a crew, the name', async () => {
    const user = userEvent.setup();
    renderRotations(NEW, manager, {
      schedules: [morning],
      create: () =>
        problem(400, 'ValidationFailed', {
          name: ['Ya existe una rotación con ese nombre.'],
          'positions[0].day': [
            'Esa versión no trabaja ese día: elige un día con tramos en la versión.',
          ],
          'crews[1].offsetDays': [
            'El desfase es un número de días de 0 al largo del ciclo menos 1.',
          ],
        }),
    });

    await fillRotation(user, 'Planta 2x2');
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    await waitFor(() => {
      expect(screen.getByLabelText(/^Nombre/)).toHaveAccessibleDescription(
        'Ya existe una rotación con ese nombre.',
      );
    });
    expect(
      within(screen.getByRole('group', { name: 'Ciclo' })).getByText(
        'Día 1: Esa versión no trabaja ese día: elige un día con tramos en la versión.',
      ),
    ).toBeInTheDocument();
    expect(
      screen.getByRole('textbox', { name: 'Cuadrilla 2, desfase' }),
    ).toHaveAccessibleDescription(
      'El desfase es un número de días de 0 al largo del ciclo menos 1.',
    );
  });

  it('says that a shift chosen no longer exists when the API does not find its version', async () => {
    const user = userEvent.setup();
    renderRotations(NEW, manager, {
      schedules: [morning],
      create: () => problem(404, 'NotFound'),
    });

    await fillRotation(user, 'Planta 2x2');
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Un turno elegido ya no existe');
  });

  it('says the rotation is still being saved when its key is still running, and saving again sends the same body with the same key (07 §1.4)', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [sameKeyRunning];
    const { sent, router } = renderRotations(NEW, manager, {
      schedules: [morning],
      create: () => answers.shift(),
    });

    await fillRotation(user, 'Planta 2x2');
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('La rotación todavía se está guardando');
    expect(alert).toHaveTextContent(
      'Espera unos segundos y vuelve a guardarla: con los mismos datos no se guarda dos veces.',
    );
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    expect(await screen.findByText(/^Guardaste la rotación Planta 2x2/)).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/configuracion/horarios/rotaciones/r-new');
    const [running, again] = requests(sent, 'POST', '/api/v1/shift-rotations');
    expect(again?.body).toEqual(running?.body);
    expect(again?.headers.get('Idempotency-Key')).toBe(running?.headers.get('Idempotency-Key'));
  });

  it('says the rotation was already saved when its key was applied, reads the list again and links to it, never the standard error', async () => {
    const user = userEvent.setup();
    const { sent, router, queryClient } = renderRotations(LIST, manager, {
      schedules: [morning],
      rotations: [plant],
      create: (_draft, store) => {
        // The API saved it, and its answer was not kept: the same key gets the 409 without `Retry-After`.
        store();
        return sameKeyApplied;
      },
    });

    await user.click(await screen.findByRole('link', { name: 'Nueva rotación' }));
    await fillRotation(user, 'Planta 2x2');
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    const notice = await screen.findByText(
      'La rotación ya se había guardado, pero se perdió su respuesta. Búscala por su nombre en la lista de rotaciones.',
    );
    expect(notice.closest('[role="status"]')).not.toBeNull();
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    // The page opens nothing it does not know: it stays, and the list it links to will be read again.
    expect(router.state.location.pathname).toBe(NEW);
    const lists = pagesClientOf(queryClient)
      .getQueryCache()
      .findAll({ queryKey: getShiftRotationsListQueryKey() });
    expect(lists.length).toBeGreaterThan(0);
    expect(lists.every((query) => query.state.isInvalidated)).toBe(true);
    expect(requests(sent, 'POST', '/api/v1/shift-rotations')).toHaveLength(1);

    await user.click(screen.getByRole('link', { name: 'Ir a las rotaciones' }));

    expect(await screen.findByRole('link', { name: 'Planta 2x2' })).toBeInTheDocument();
  });

  it('says it does not know whether the rotation was saved after an answer that never arrived, reads the list again, and saving again sends the same body with the same key', async () => {
    const user = userEvent.setup();
    let saves = 0;
    const { sent, queryClient } = renderRotations(LIST, manager, {
      schedules: [morning],
      rotations: [plant],
      create: (_draft, store) => {
        // The API saved it, and a gateway lost its answer.
        saves += 1;
        store();
        return problem(502, 'BadGateway');
      },
    });

    await user.click(await screen.findByRole('link', { name: 'Nueva rotación' }));
    await fillRotation(user, 'Planta 2x2');
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('No sabemos si se guardó la rotación');
    expect(alert).toHaveTextContent(
      'Se perdió la respuesta del servidor. Vuelve a guardarla: con los mismos datos no se guarda dos veces.',
    );
    expect(alert).toHaveTextContent('Código: 7F3K-2QXA');
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    // The list, where the person would look for it, will be read again.
    const lists = pagesClientOf(queryClient)
      .getQueryCache()
      .findAll({ queryKey: getShiftRotationsListQueryKey() });
    expect(lists.length).toBeGreaterThan(0);
    expect(lists.every((query) => query.state.isInvalidated)).toBe(true);
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    expect(await screen.findByText(/^Guardaste la rotación Planta 2x2/)).toBeInTheDocument();
    const [lost, again] = requests(sent, 'POST', '/api/v1/shift-rotations');
    expect(again?.body).toEqual(lost?.body);
    expect(again?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    // The API answered the key again without saving it twice.
    expect(saves).toBe(1);
    await user.click(screen.getByRole('link', { name: 'Volver a las rotaciones' }));
    expect(await screen.findAllByRole('link', { name: 'Planta 2x2' })).toHaveLength(1);
  });

  it.each(['Guardar con estas advertencias', 'Guardar rotación'])(
    'after accepting the warnings with an answer that never arrived, keeps them and "%s" sends the same body with the same key, so the rotation is saved once',
    async (button) => {
      const user = userEvent.setup();
      const warning = 'La semana del 04/01/2027 programa 54 h; el máximo es de 48 h.';
      let saves = 0;
      const { sent } = renderRotations(NEW, manager, {
        schedules: [morning],
        create: (draft, store) => {
          if (draft.acceptWarnings !== true) {
            return problem(400, 'ScheduleWarningsNotAccepted', { acceptWarnings: [warning] });
          }

          // The API saved it, and a gateway lost its answer.
          saves += 1;
          store();
          return problem(504, 'GatewayTimeout');
        },
      });

      await fillRotation(user, 'Planta 2x2');
      await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));
      await user.click(
        await screen.findByRole('button', { name: 'Guardar con estas advertencias' }),
      );
      expect(await screen.findByText('No sabemos si se guardó la rotación')).toBeInTheDocument();
      // The API may have saved it: what the person accepted is still on the page, to send it again as it was.
      expect(screen.getByText(warning)).toBeInTheDocument();

      await user.click(screen.getByRole('button', { name: button }));

      expect(await screen.findByText(/^Guardaste la rotación Planta 2x2/)).toBeInTheDocument();
      const [, accepted, again] = requests(sent, 'POST', '/api/v1/shift-rotations');
      expect(accepted?.body).toMatchObject({ acceptWarnings: true });
      expect(again?.body).toEqual(accepted?.body);
      expect(again?.headers.get('Idempotency-Key')).toBe(accepted?.headers.get('Idempotency-Key'));
      expect(saves).toBe(1);
      await user.click(screen.getByRole('link', { name: 'Volver a las rotaciones' }));
      expect(await screen.findAllByRole('link', { name: 'Planta 2x2' })).toHaveLength(1);
    },
  );
});

describe('the changes of a rotation', () => {
  it('keeps its saved crews as they are, adds a new one and sends all of them with the ETag it read', async () => {
    const user = userEvent.setup();
    const { sent } = renderRotations(`${PLANT}/editar`, manager, {
      schedules: [morning],
      rotations: [plant],
    });

    expect(
      await screen.findByRole('heading', { name: 'Rotación Planta 1x2', level: 1 }),
    ).toBeInTheDocument();
    const crews = screen.getByRole('group', { name: 'Cuadrillas' });
    expect(within(crews).queryByRole('textbox', { name: /^Cuadrilla 1/ })).not.toBeInTheDocument();
    expect(cellsOf(at(within(crews).getAllByRole('row'), 1))).toEqual(['A', '0', 'Guardada']);
    await user.click(within(crews).getByRole('button', { name: 'Agregar cuadrilla' }));
    expect(within(crews).getByRole('textbox', { name: 'Cuadrilla 3, clave' })).toHaveValue('C');
    await user.type(within(crews).getByRole('textbox', { name: 'Cuadrilla 3, desfase' }), '2');
    await user.clear(screen.getByLabelText(/^Nombre/));
    await user.type(screen.getByLabelText(/^Nombre/), 'Planta 1x2 norte');
    await user.selectOptions(screen.getByLabelText(/^Estado/), 'Inactiva');
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    expect(
      await screen.findByText('Guardaste los cambios de la rotación Planta 1x2 norte.'),
    ).toBeInTheDocument();
    const [put] = requests(sent, 'PUT', '/api/v1/shift-rotations/r-plant');
    expect(put?.headers.get('If-Match')).toBe('e-r-plant-1');
    expect(put?.body).toEqual({
      name: 'Planta 1x2 norte',
      status: 'Inactive',
      crews: [
        { crewCode: 'A', offsetDays: 0 },
        { crewCode: 'B', offsetDays: 1 },
        { crewCode: 'C', offsetDays: 2 },
      ],
    });
  });

  it('offers to read it again when it changed since it was read', async () => {
    const user = userEvent.setup();
    const { sent } = renderRotations(`${PLANT}/editar`, manager, {
      schedules: [morning],
      rotations: [plant],
      update: () => problem(412, 'ConcurrencyConflict'),
    });

    await user.clear(await screen.findByLabelText(/^Nombre/));
    await user.type(screen.getByLabelText(/^Nombre/), 'Otra');
    await user.click(screen.getByRole('button', { name: 'Guardar rotación' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'La rotación cambió desde que la abriste.',
    );
    await user.click(screen.getByRole('button', { name: 'Volver a leer la rotación' }));

    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/shift-rotations/r-plant')).toHaveLength(2);
    });
  });

  it('says that a saved crew is neither removed nor changed when the API refuses it', async () => {
    const user = userEvent.setup();
    renderRotations(`${PLANT}/editar`, manager, {
      schedules: [morning],
      rotations: [plant],
      update: () => problem(409, 'ShiftRotationCrewImmutable'),
    });

    await user.click(await screen.findByRole('button', { name: 'Guardar rotación' }));

    const crews = screen.getByRole('group', { name: 'Cuadrillas' });
    expect(
      await within(crews).findByText(
        'Una cuadrilla guardada no se quita ni cambia su desfase. Vuelve a leer la rotación y agrega solo cuadrillas nuevas.',
      ),
    ).toBeInTheDocument();
  });
});

describe('the assignment of a crew of a rotation', () => {
  it('starts from the crew of the rotation and tells the list which rotation and crew it assigned', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderRotations(PLANT, manager, {
      schedules: [morning],
      rotations: [plant, closed],
    });

    await user.click(await screen.findByRole('link', { name: 'Asignar la cuadrilla B' }));

    expect(screen.getByRole('radio', { name: 'Una rotación' })).toBeChecked();
    await waitFor(() => {
      expect(screen.getByLabelText(/^Rotación/)).toHaveValue('r-plant');
    });
    expect(screen.getByLabelText(/^Cuadrilla/)).toHaveValue('B');
    expect(
      within(screen.getByLabelText(/^Rotación/))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Elige una opción', 'Planta 1x2']);
    fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-01-04' } });
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    expect(
      await screen.findByText(
        'Asignaste la rotación Planta 1x2, cuadrilla B, a toda la organización.',
      ),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/configuracion/horarios/asignaciones');
    const [post] = requests(sent, 'POST', '/api/v1/schedule-assignments');
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(post?.body).toEqual({
      targetType: 'Tenant',
      targetId: null,
      workScheduleId: null,
      shiftRotationId: 'r-plant',
      crewCode: 'B',
      validFrom: '2027-01-04',
      validTo: null,
    });
    expect(
      requests(sent, 'GET', '/api/v1/shift-rotations').every(
        (request) => request.search.get('status') === 'Active',
      ),
    ).toBe(true);
  });

  it('asks for a rotation and its crew, and takes the only crew of a rotation', async () => {
    const user = userEvent.setup();
    const { sent } = renderRotations('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [morning],
      rotations: [plant, single],
    });

    await user.click(await screen.findByRole('radio', { name: 'Una rotación' }));
    fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-01-04' } });
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('Elige una rotación activa.');
    await within(screen.getByLabelText(/^Rotación/)).findByRole('option', { name: 'Guardia' });
    await user.selectOptions(screen.getByLabelText(/^Rotación/), 'Guardia');
    expect(screen.getByLabelText(/^Cuadrilla/)).toHaveValue('X');
    await user.selectOptions(screen.getByLabelText(/^Rotación/), 'Planta 1x2');
    expect(screen.getByLabelText(/^Cuadrilla/)).toHaveValue('');
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent('Elige una cuadrilla de la rotación.');
    });
    expect(requests(sent, 'POST', '/api/v1/schedule-assignments')).toHaveLength(0);
  });

  it('lists in the summary of errors only the fields of what is assigned once it changes (MINOR 4913225266 of #412)', async () => {
    const user = userEvent.setup();
    const { sent } = renderRotations('/configuracion/horarios/asignaciones/nueva', manager, {
      schedules: [morning],
      rotations: [plant, single],
    });
    const linksLeadToControls = () => {
      for (const link of within(screen.getByRole('alert')).getAllByRole('link')) {
        const id = (link.getAttribute('href') ?? '').slice(1);
        expect(document.getElementById(id), id).not.toBeNull();
      }
    };

    // A template, with nothing chosen: the template and the first day are missing.
    await user.click(await screen.findByRole('button', { name: 'Asignar horario' }));
    const summary = await screen.findByRole('alert');
    expect(summary).toHaveTextContent('Elige una plantilla.');
    expect(summary).toHaveTextContent('Elige el primer día en que aplica.');
    linksLeadToControls();

    // A rotation instead: the template is no longer on the page, nor is its error; the first day still is.
    await user.click(screen.getByRole('radio', { name: 'Una rotación' }));
    expect(screen.getByRole('alert')).not.toHaveTextContent('Elige una plantilla.');
    expect(screen.getByRole('alert')).toHaveTextContent('Elige el primer día en que aplica.');
    linksLeadToControls();

    // Sent as a rotation, the rotation is missing; back to a template, its error leaves with its control.
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));
    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent('Elige una rotación activa.');
    });
    linksLeadToControls();
    await user.click(screen.getByRole('radio', { name: 'Una plantilla' }));
    expect(screen.getByRole('alert')).not.toHaveTextContent('Elige una rotación activa.');
    expect(screen.getByRole('alert')).not.toHaveTextContent('Elige una plantilla.');
    linksLeadToControls();
    expect(requests(sent, 'POST', '/api/v1/schedule-assignments')).toHaveLength(0);
  });

  it('shows the warnings of the LFT of the assignment and assigns with them only when accepted', async () => {
    const user = userEvent.setup();
    const warning = 'Siete días seguidos sin descanso desde el 04/01/2027.';
    const { sent } = renderRotations(
      '/configuracion/horarios/asignaciones/nueva?rotacion=r-single&cuadrilla=X',
      manager,
      {
        schedules: [morning],
        rotations: [single],
        assign: (draft) =>
          draft.acceptWarnings === true
            ? undefined
            : problem(400, 'ScheduleWarningsNotAccepted', { acceptWarnings: [warning] }),
      },
    );

    await waitFor(() => {
      expect(screen.getByLabelText(/^Cuadrilla/)).toHaveValue('X');
    });
    fireEvent.change(screen.getByLabelText(/^Vigente desde/), { target: { value: '2027-01-04' } });
    await user.click(screen.getByRole('button', { name: 'Asignar horario' }));

    const panel = await screen.findByRole('alert');
    expect(panel).toHaveTextContent('La rotación excede lo que permite la LFT en este destino');
    expect(panel).toHaveTextContent(warning);
    await user.click(screen.getByRole('button', { name: 'Asignar con estas advertencias' }));

    expect(
      await screen.findByText(
        'Asignaste la rotación Guardia, cuadrilla X, a toda la organización.',
      ),
    ).toBeInTheDocument();
    expect(
      requests(sent, 'POST', '/api/v1/schedule-assignments').map(
        (post) => (post.body as ScheduleAssignmentDraft).acceptWarnings,
      ),
    ).toEqual([undefined, true]);
  });

  it.each(['Asignar con estas advertencias', 'Asignar horario'])(
    'after accepting the warnings with an answer that never arrived, keeps them and "%s" sends the same body with the same key, so the crew is assigned once',
    async (button) => {
      const user = userEvent.setup();
      const warning = 'Siete días seguidos sin descanso desde el 04/01/2027.';
      let saves = 0;
      const { sent } = renderRotations(
        '/configuracion/horarios/asignaciones/nueva?rotacion=r-single&cuadrilla=X',
        manager,
        {
          schedules: [morning],
          rotations: [single],
          assign: (draft, store) => {
            if (draft.acceptWarnings !== true) {
              return problem(400, 'ScheduleWarningsNotAccepted', { acceptWarnings: [warning] });
            }

            // The API saved it, and a gateway lost its answer.
            saves += 1;
            store();
            return problem(503, 'ServiceUnavailable');
          },
        },
      );

      await waitFor(() => {
        expect(screen.getByLabelText(/^Cuadrilla/)).toHaveValue('X');
      });
      fireEvent.change(screen.getByLabelText(/^Vigente desde/), {
        target: { value: '2027-01-04' },
      });
      await user.click(screen.getByRole('button', { name: 'Asignar horario' }));
      await user.click(
        await screen.findByRole('button', { name: 'Asignar con estas advertencias' }),
      );
      expect(await screen.findByText('No sabemos si se guardó la asignación')).toBeInTheDocument();
      expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
      // The API may have saved it: what the person accepted is still on the page, to send it again as it was.
      expect(screen.getByText(warning)).toBeInTheDocument();

      await user.click(screen.getByRole('button', { name: button }));

      expect(
        await screen.findByText(
          'Asignaste la rotación Guardia, cuadrilla X, a toda la organización.',
        ),
      ).toBeInTheDocument();
      const [, accepted, again] = requests(sent, 'POST', '/api/v1/schedule-assignments');
      expect(accepted?.body).toMatchObject({ acceptWarnings: true });
      expect(again?.body).toEqual(accepted?.body);
      expect(again?.headers.get('Idempotency-Key')).toBe(accepted?.headers.get('Idempotency-Key'));
      expect(saves).toBe(1);
      // The list of assignments, where the page went, has it once.
      expect(await screen.findAllByRole('row', { name: /cuadrilla X/ })).toHaveLength(1);
    },
  );
});
