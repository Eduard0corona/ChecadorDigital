import type {
  WorkScheduleVersionDraft,
  WorkScheduleVersionView,
  WorkScheduleView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { lastVersionOf } from './version';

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

const meal = {
  type: 'Meal',
  window: ['14:00', '15:00'],
  expectedMinutes: 60,
  computable: false,
  punchRequired: false,
};
const office = { segments: [{ start: '09:00', end: '18:00' }], breaks: [meal] };
const week = { Mon: office, Tue: office, Wed: office, Thu: office, Fri: office };

const version = (overrides: Partial<WorkScheduleVersionView> = {}): WorkScheduleVersionView => ({
  id: 'v2',
  versionNumber: 2,
  validFrom: '2027-03-01',
  validTo: null,
  definition: { days: week },
  scheduledWorkdayType: 'Day',
  weeklyScheduledMinutes: 2400,
  dailyScheduledMinutes: { Mon: 480, Tue: 480, Wed: 480, Thu: 480, Fri: 480 },
  warnings: [],
  warningsAcceptedBy: null,
  ...overrides,
});

const OFFICE_ID = '0193c2a4-0000-7000-8000-00000000000a';

/** A fixed office week in its second version; the first one had other hours, so the form shows it starts from the last. */
const officeTemplate = (overrides: Partial<WorkScheduleView> = {}): WorkScheduleView => ({
  id: OFFICE_ID,
  code: 'OFICINA',
  name: 'Oficina de 9 a 18',
  kind: 'Fixed',
  status: 'Active',
  versions: [
    version({
      id: 'v1',
      versionNumber: 1,
      validFrom: '2027-01-04',
      validTo: '2027-03-01',
      definition: { days: { Mon: { segments: [{ start: '08:00', end: '17:00' }] } } },
    }),
    version(),
  ],
  ...overrides,
});

interface Sent {
  method: string;
  path: string;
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

type Add = (
  draft: WorkScheduleVersionDraft,
  store: (template: WorkScheduleView) => void,
) => Reply | typeof LOST;

/**
 * The app at a path against a fake API of templates: GET lists them with their last version and reads one with all its versions, and POST of a version
 * answers with `add`, which may store the template as another person left it; a template answered with 201 is stored as answered.
 */
function renderVersions(
  path: string,
  session: ReturnType<typeof tenantSession>,
  templates: WorkScheduleView[],
  add?: Add,
) {
  const sent: Sent[] = [];
  const stored = new Map(templates.map((template) => [template.id, template]));
  const store = (template: WorkScheduleView) => stored.set(template.id, template);
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({ method, path: parsed.pathname, body, headers: new Headers(init.headers) });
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
      const items = [...stored.values()].map(({ versions, ...template }) => ({
        ...template,
        lastVersion: lastVersionOf({ versions }),
      }));
      return reply({ status: 200, body: { items, nextCursor: null } });
    }

    const one = /^\/api\/v1\/work-schedules\/([^/]+)$/.exec(parsed.pathname);
    const template = one?.[1] === undefined ? undefined : stored.get(one[1]);
    if (template !== undefined && method === 'GET') {
      return reply({ status: 200, body: template });
    }

    const versions = /^\/api\/v1\/work-schedules\/([^/]+)\/versions$/.exec(parsed.pathname);
    if (versions !== null && method === 'POST' && add) {
      const answer = add(body as WorkScheduleVersionDraft, store);
      if (answer === LOST) {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      if (answer.status === 201) {
        store(answer.body as WorkScheduleView);
      }

      return reply(answer);
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router, store };
}

/** The template with a new last version from `validFrom`, as the API answers 201: the last one ends that day. */
function withVersion(
  template: WorkScheduleView,
  validFrom: string,
  definition: unknown,
): WorkScheduleView {
  const last = lastVersionOf(template);
  const number = Number(last?.versionNumber ?? 0) + 1;
  return {
    ...template,
    versions: [
      ...template.versions.map((item) => (item === last ? { ...item, validTo: validFrom } : item)),
      version({
        id: `v${String(number)}`,
        versionNumber: number,
        validFrom,
        definition: definition as WorkScheduleVersionView['definition'],
      }),
    ],
  };
}

const added =
  (template: WorkScheduleView): Add =>
  (draft) => ({
    status: 201,
    body: withVersion(template, draft.validFrom ?? '', draft.definition),
  });

const pathOf = (id: string) => `/configuracion/horarios/plantillas/${id}/versiones/nueva`;

const posts = (sent: Sent[]) =>
  sent.filter((request) => request.method === 'POST' && request.path.endsWith('/versions'));

/** The reads of the template of the page. */
const templateReads = (sent: Sent[]) =>
  sent.filter(
    (request) => request.method === 'GET' && request.path === `/api/v1/work-schedules/${OFFICE_ID}`,
  );

/** Writes a value into a control, as an `<input type="date">` or `<input type="time">` gives it. */
function change(label: string | RegExp, value: string, container: HTMLElement = document.body) {
  fireEvent.change(within(container).getByLabelText(label), { target: { value } });
}

const save = (user: ReturnType<typeof userEvent.setup>) =>
  user.click(screen.getByRole('button', { name: 'Guardar versión' }));

/** Opens the form of the template, waits for it and writes the first day of the new version. */
async function openWith(validFrom: string) {
  await screen.findByRole('heading', { name: 'Nueva versión del horario OFICINA' });
  change(/^Vigente desde/, validFrom);
}

/** A 400 of the API with its errors by path (07 §1.3). */
const invalid = (errors: Record<string, string[]>): Reply => ({
  status: 400,
  body: { status: 400, code: 'ValidationFailed', errors },
});

const warned: Reply = {
  status: 400,
  body: {
    status: 400,
    code: 'ScheduleWarningsNotAccepted',
    errors: { acceptWarnings: ['La semana de 45 h excede la máxima de 42 h.'] },
  },
};

/** The 409 `Conflict` of `IdempotencyKeyMiddleware` to the same key (07 §1.4): still running, with `Retry-After`; or done and its answer lost. */
const sameKeyRunning: Reply = {
  status: 409,
  body: { status: 409, code: 'Conflict' },
  headers: { 'Retry-After': '1' },
};
const sameKeyApplied: Reply = { status: 409, body: { status: 409, code: 'Conflict' } };

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-095, the way to a new version of a template', () => {
  it('offers a new version of each template with a schedule to whoever manages them', async () => {
    renderVersions('/configuracion/horarios', manager, [
      officeTemplate(),
      officeTemplate({ id: 'libre', code: 'LIBRE', kind: 'Unscheduled' }),
    ]);

    const link = await screen.findByRole('link', { name: 'Nueva versión del horario OFICINA' });
    expect(link).toHaveAttribute('href', pathOf(OFFICE_ID));
    expect(link).toHaveTextContent('Nueva versión');
    expect(screen.getByRole('columnheader', { name: 'Acciones' })).toBeInTheDocument();
    // A template without a schedule has no days nor hours to change.
    expect(
      screen.queryByRole('link', { name: 'Nueva versión del horario LIBRE' }),
    ).not.toBeInTheDocument();
  });

  it('never offers it, nor opens its form, to whoever only reads the templates', async () => {
    renderVersions('/configuracion/horarios', reader, [officeTemplate()]);

    expect(await screen.findByRole('cell', { name: 'OFICINA' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /^Nueva versión/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('columnheader', { name: 'Acciones' })).not.toBeInTheDocument();
  });

  it('never lets whoever only reads open the form of a new version', async () => {
    const { sent } = renderVersions(pathOf(OFFICE_ID), reader, [officeTemplate()]);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Guardar versión' })).not.toBeInTheDocument();
    expect(sent.some((request) => request.path.endsWith(OFFICE_ID))).toBe(false);
  });
});

describe('UX-095, a new version starts from the last one', () => {
  it('starts a fixed template from its last version, saves it from a later day and shows the list with it', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderVersions(
      pathOf(OFFICE_ID),
      manager,
      [officeTemplate()],
      added(officeTemplate()),
    );

    await screen.findByRole('heading', { name: 'Nueva versión del horario OFICINA' });
    expect(screen.getByText('Oficina de 9 a 18')).toBeInTheDocument();
    expect(screen.getByText('Fijo')).toBeInTheDocument();
    expect(screen.getByText('Versión 2, desde el 01/03/2027')).toBeInTheDocument();
    expect(screen.getByText(/^Lunes a viernes, 09:00 a 18:00/)).toBeInTheDocument();
    // The grid holds the last version, not the first one, which started at 08:00.
    expect(screen.getByRole('checkbox', { name: 'Lunes, trabaja' })).toBeChecked();
    expect(screen.getByLabelText('Lunes, inicio')).toHaveValue('09:00');
    expect(screen.getByRole('checkbox', { name: 'Sábado, trabaja' })).not.toBeChecked();
    expect(
      screen.getByRole('checkbox', { name: 'Las mismas pausas todos los días trabajados' }),
    ).toBeChecked();
    // The first day comes after that of the last version, and is the person's to choose.
    const validFrom = screen.getByLabelText(/^Vigente desde/);
    expect(validFrom).toHaveValue('');
    expect(validFrom).toHaveAttribute('min', '2027-03-02');
    expect(validFrom).toHaveAccessibleDescription(
      'El primer día en que aplica la versión nueva, posterior al 01/03/2027: el primer día de la versión 2.',
    );
    expect(
      screen.getByText(
        'Tipo: fijo, con los mismos tramos y pausas cada día trabajado. Una versión nueva no cambia el tipo de la plantilla.',
      ),
    ).toBeInTheDocument();
    // The code, the name and the kind are not fields: a version never changes them.
    expect(screen.queryByLabelText(/^Clave/)).not.toBeInTheDocument();
    expect(screen.queryByRole('radio')).not.toBeInTheDocument();

    change(/^Vigente desde/, '2027-06-01');
    change('Viernes, fin', '14:00');
    change('Lunes, fin', '14:00');
    change('Martes, fin', '14:00');
    change('Miércoles, fin', '14:00');
    change('Jueves, fin', '14:00');
    // Without the meal, which no longer falls within the hours.
    await user.click(screen.getByRole('button', { name: 'Quitar la pausa 1' }));
    await save(user);

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Guardaste la versión 3 del horario OFICINA, vigente desde el 01/06/2027.',
    );
    expect(router.state.location.pathname).toBe('/configuracion/horarios');
    const [post] = posts(sent);
    expect(post?.path).toBe(`/api/v1/work-schedules/${OFFICE_ID}/versions`);
    expect(post?.headers.get('X-CSRF')).toBe('1');
    // 07 §1.4: a POST that creates carries its Idempotency-Key, or the API answers 428.
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    const short = { segments: [{ start: '09:00', end: '14:00' }] };
    expect(post?.body).toEqual({
      validFrom: '2027-06-01',
      definition: { days: { Mon: short, Tue: short, Wed: short, Thu: short, Fri: short } },
    });
    // The list is read again: since when it applies is the first day of the new version.
    const row = (await screen.findByRole('cell', { name: 'OFICINA' })).closest('tr');
    expect(row).not.toBeNull();
    await waitFor(() => {
      expect(within(row as HTMLElement).getByText('01/06/2027')).toBeInTheDocument();
    });
    expect(within(row as HTMLElement).getByText('Lunes a viernes, 09:00 a 14:00')).toBeVisible();
  });

  it('keeps a weekly variable template weekly variable, even with the same hours every day', async () => {
    const user = userEvent.setup();
    const saturday = { segments: [{ start: '09:00', end: '14:00' }] };
    const template = officeTemplate({
      code: 'SEMANA',
      kind: 'WeeklyVariable',
      versions: [version({ definition: { days: { ...week, Sat: saturday } } })],
    });
    const { sent } = renderVersions(pathOf(OFFICE_ID), manager, [template], added(template));

    await screen.findByRole('heading', { name: 'Nueva versión del horario SEMANA' });
    expect(screen.getByRole('checkbox', { name: 'Sábado, trabaja' })).toBeChecked();
    expect(screen.getByLabelText('Sábado, fin')).toHaveValue('14:00');
    expect(
      screen.getByText(
        'Tipo: semanal variable. Una versión nueva no cambia el tipo de la plantilla.',
      ),
    ).toBeInTheDocument();

    change(/^Vigente desde/, '2027-06-01');
    await user.click(screen.getByRole('checkbox', { name: 'Sábado, trabaja' }));
    await save(user);

    await waitFor(() => {
      expect(posts(sent)).toHaveLength(1);
    });
    expect(posts(sent)[0]?.body).toEqual({ validFrom: '2027-06-01', definition: { days: week } });
  });

  it('starts a flexible template from its band, its target and its days', async () => {
    const user = userEvent.setup();
    const template = officeTemplate({
      code: 'FLEX',
      kind: 'Flexible',
      versions: [
        version({
          definition: {
            flex: {
              bandStart: '07:00',
              bandEnd: '10:00',
              coreStart: '10:00',
              coreEnd: '15:00',
              targetDailyMinutes: 480,
              days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
              breaks: [],
            },
          },
        }),
      ],
    });
    const { sent } = renderVersions(pathOf(OFFICE_ID), manager, [template], added(template));

    await screen.findByRole('heading', { name: 'Nueva versión del horario FLEX' });
    expect(screen.getByLabelText(/^Inicio de la banda/)).toHaveValue('07:00');
    expect(screen.getByLabelText(/^Fin de la banda/)).toHaveValue('10:00');
    expect(screen.getByRole('checkbox', { name: 'Con horas núcleo' })).toBeChecked();
    expect(screen.getByLabelText(/^Horas/)).toHaveValue('8');
    expect(screen.getByRole('checkbox', { name: 'Sábado' })).not.toBeChecked();
    // A flexible template has no grid of days.
    expect(screen.queryByRole('checkbox', { name: 'Lunes, trabaja' })).not.toBeInTheDocument();

    change(/^Vigente desde/, '2027-06-01');
    change(/^Fin de la banda/, '11:00');
    await user.click(screen.getByRole('checkbox', { name: 'Sábado' }));
    await save(user);

    await waitFor(() => {
      expect(posts(sent)).toHaveLength(1);
    });
    expect(posts(sent)[0]?.body).toEqual({
      validFrom: '2027-06-01',
      definition: {
        flex: {
          bandStart: '07:00',
          bandEnd: '11:00',
          coreStart: '10:00',
          coreEnd: '15:00',
          targetDailyMinutes: 480,
          days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'],
        },
      },
    });
  });

  it('says why a template without a schedule takes no new version', async () => {
    renderVersions(pathOf(OFFICE_ID), manager, [
      officeTemplate({
        code: 'LIBRE',
        kind: 'Unscheduled',
        versions: [version({ definition: { days: {} } })],
      }),
    ]);

    expect(
      await screen.findByText(
        'Una plantilla sin horario no tiene días ni horas que cambiar, así que no lleva versiones nuevas.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Guardar versión' })).not.toBeInTheDocument();
  });

  it('never starts from a last version it cannot read', async () => {
    renderVersions(pathOf(OFFICE_ID), manager, [
      officeTemplate({ versions: [version({ definition: { days: week, extra: 1 } })] }),
    ]);

    expect(
      await screen.findByText(
        'No pudimos leer la última versión de esta plantilla, así que la versión nueva no puede empezar desde ella.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Guardar versión' })).not.toBeInTheDocument();
  });

  it('says when the template does not exist', async () => {
    renderVersions(pathOf('0193c2a4-0000-7000-8000-0000000000ff'), manager, []);

    expect(await screen.findByText('Esa plantilla de horario no existe.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Volver a los horarios' })).toHaveAttribute(
      'href',
      '/configuracion/horarios',
    );
  });
});

describe('UX-095, the first day and the kind of a new version', () => {
  it('asks for a first day after that of the last version before sending anything', async () => {
    const user = userEvent.setup();
    const { sent } = renderVersions(
      pathOf(OFFICE_ID),
      manager,
      [officeTemplate()],
      added(officeTemplate()),
    );

    await screen.findByRole('heading', { name: 'Nueva versión del horario OFICINA' });
    await save(user);

    expect(screen.getByLabelText(/^Vigente desde/)).toHaveAccessibleDescription(
      /Elige el día en que empieza a aplicar la versión nueva\.$/,
    );
    change(/^Vigente desde/, '2027-03-01');
    await save(user);
    await waitFor(() => {
      expect(screen.getByLabelText(/^Vigente desde/)).toHaveAccessibleDescription(
        /Elige un día posterior al 01\/03\/2027, el primer día de la versión 2: el historial no se reescribe\.$/,
      );
    });
    expect(posts(sent)).toHaveLength(0);
  });

  it('keeps a fixed template fixed: the days worked take the same hours before it is sent', async () => {
    const user = userEvent.setup();
    const { sent } = renderVersions(
      pathOf(OFFICE_ID),
      manager,
      [officeTemplate()],
      added(officeTemplate()),
    );

    await openWith('2027-06-01');
    change('Viernes, fin', '14:00');
    expect(
      screen.getByText(
        'Tipo: fijo. Para guardar la versión, cada día trabajado lleva los mismos tramos y pausas.',
      ),
    ).toBeInTheDocument();
    await save(user);

    const message =
      'Esta plantilla es fija: cada día trabajado lleva los mismos tramos y pausas. Iguala los días, o crea una plantilla semanal variable con «Nuevo horario».';
    expect(screen.getByRole('checkbox', { name: 'Lunes, trabaja' })).toHaveAccessibleDescription(
      message,
    );
    expect(posts(sent)).toHaveLength(0);

    // Marking Saturday adds the hours of the first day worked, so the template stays fixed.
    change('Viernes, fin', '18:00');
    await user.click(screen.getByRole('checkbox', { name: 'Sábado, trabaja' }));
    expect(screen.getByLabelText('Sábado, fin')).toHaveValue('18:00');
    expect(screen.queryByText(message)).not.toBeInTheDocument();
    await save(user);

    await waitFor(() => {
      expect(posts(sent)).toHaveLength(1);
    });
    expect(posts(sent)[0]?.body).toEqual({
      validFrom: '2027-06-01',
      definition: { days: { ...week, Sat: office } },
    });
  });
});

describe('UX-095, what the API answers to a new version', () => {
  it('places each error of the API on its control, in the words of the form', async () => {
    const user = userEvent.setup();
    const api = {
      validFrom: [
        'El catálogo normativo no tiene vigentes en esa fecha los parámetros que clasifican y validan la jornada (RN-045, RN-047): elige una fecha posterior.',
      ],
      kind: [
        'Una plantilla fija (Fixed) tiene las mismas horas cada día trabajado; con días distintos es WeeklyVariable.',
      ],
      'definition.days.Mon.segments[0].start': ['Una hora va como "HH:mm", de 00:00 a 23:59.'],
      'definition.days.Tue.breaks[0].window': [
        'La ventana de la pausa cae fuera de los tramos del día.',
      ],
    };
    renderVersions(pathOf(OFFICE_ID), manager, [officeTemplate()], () => invalid(api));

    await openWith('2027-06-01');
    await save(user);

    expect(await screen.findByLabelText(/^Vigente desde/)).toHaveAccessibleDescription(
      /Elige otro día: en esa fecha el catálogo normativo no tiene vigentes los parámetros legales/,
    );
    expect(screen.getByRole('checkbox', { name: 'Lunes, trabaja' })).toHaveAccessibleDescription(
      /^Esta plantilla es fija: cada día trabajado lleva los mismos tramos y pausas\./,
    );
    expect(screen.getByLabelText('Lunes, fin')).toHaveAccessibleDescription(
      'Lunes: escribe la hora de inicio y la de fin de cada tramo.',
    );
    const first = screen.getByRole('group', { name: 'Pausa 1' });
    expect(within(first).getByLabelText(/^Desde/)).toHaveAccessibleDescription(
      /fuera de los tramos de martes/,
    );
    // The form says each one in its words: the text of the API is never shown (09 §2.5).
    for (const text of Object.values(api).flat()) {
      expect(screen.queryByText(text)).not.toBeInTheDocument();
    }
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
  });

  it('places an error of the API on a flexible template on its control', async () => {
    const user = userEvent.setup();
    const template = officeTemplate({
      code: 'FLEX',
      kind: 'Flexible',
      versions: [
        version({
          definition: {
            flex: {
              bandStart: '07:00',
              bandEnd: '10:00',
              targetDailyMinutes: 480,
              days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
            },
          },
        }),
      ],
    });
    renderVersions(pathOf(OFFICE_ID), manager, [template], () =>
      invalid({
        'definition.flex.bandEnd': ['La banda de entrada se cierra a una hora distinta.'],
      }),
    );

    await screen.findByRole('heading', { name: 'Nueva versión del horario FLEX' });
    change(/^Vigente desde/, '2027-06-01');
    await save(user);

    expect(await screen.findByLabelText(/^Fin de la banda/)).toHaveAccessibleDescription(
      'Escribe la hora en que se cierra la banda de entrada, distinta de la que se abre.',
    );
  });

  it('gives the standard error for what the form has no control for', async () => {
    const user = userEvent.setup();
    renderVersions(pathOf(OFFICE_ID), manager, [officeTemplate()], () =>
      invalid({ code: ['La clave no cambia.'] }),
    );

    await openWith('2027-06-01');
    await save(user);

    expect(await screen.findByText('Algo salió mal')).toBeInTheDocument();
    expect(screen.queryByText('La clave no cambia.')).not.toBeInTheDocument();
  });

  it('says when another version came first, and starts again from it once read', async () => {
    const user = userEvent.setup();
    const { sent } = renderVersions(
      pathOf(OFFICE_ID),
      manager,
      [officeTemplate()],
      (_draft, store) => {
        store(withVersion(officeTemplate(), '2027-05-01', { days: week }));
        return { status: 409, body: { status: 409, code: 'EffectiveDateConflict' } };
      },
    );

    await openWith('2027-04-01');
    await save(user);

    const alert = await screen.findByText(/^Otra versión de la plantilla se guardó antes que esta/);
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveAccessibleDescription(
      /La plantilla ya tiene una versión que empieza ese día o después\./,
    );

    await user.click(screen.getByRole('button', { name: 'Volver a leer la plantilla' }));

    expect(await screen.findByText('Versión 3, desde el 01/05/2027')).toBeInTheDocument();
    expect(alert).not.toBeInTheDocument();
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveValue('');
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveAttribute('min', '2027-05-02');
    expect(
      sent.filter((request) => request.path === `/api/v1/work-schedules/${OFFICE_ID}`),
    ).toHaveLength(2);
  });

  it('says when another version was being saved at the same time', async () => {
    const user = userEvent.setup();
    renderVersions(pathOf(OFFICE_ID), manager, [officeTemplate()], () => ({
      status: 409,
      body: { status: 409, code: 'WorkScheduleBusy' },
    }));

    await openWith('2027-06-01');
    await save(user);

    expect(
      await screen.findByText(/^Otra versión de la plantilla se guardó antes que esta/),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Volver a leer la plantilla' })).toBeInTheDocument();
    expect(screen.getByLabelText(/^Vigente desde/)).not.toHaveAttribute('aria-invalid', 'true');
  });

  it.each([
    {
      answer: { status: 403, body: { status: 403, code: 'Forbidden' } },
      title: 'No puedes agregar versiones a las plantillas de horario',
      body: 'Solo quien tiene alcance sobre toda la organización agrega versiones a las plantillas de horario. Puedes consultarlas.',
    },
    {
      answer: { status: 404, body: { status: 404, code: 'NotFound' } },
      title: 'La plantilla ya no existe',
      body: 'Vuelve a la lista de horarios.',
    },
    {
      answer: { status: 422, body: { status: 422, code: 'ScheduleViolatesLaw' } },
      title: 'Esta versión no se puede guardar',
      body: 'No es una advertencia que se pueda aceptar',
    },
    {
      // A 5xx may come after the version was saved: the person sends it again, with the same key.
      answer: {
        status: 500,
        body: { status: 500, code: 'InternalError', traceId: '7f3k2qxa9c1e4b6d8f0a2c4e6b8d0f1a' },
      },
      title: 'No sabemos si se guardó la versión',
      body: 'Código: 7F3K-2QXA',
    },
  ])('answers a $answer.status in words and keeps the form', async ({ answer, title, body }) => {
    const user = userEvent.setup();
    renderVersions(pathOf(OFFICE_ID), manager, [officeTemplate()], () => answer);

    await openWith('2027-06-01');
    await save(user);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(title);
    expect(alert).toHaveTextContent(body);
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveValue('2027-06-01');
    expect(screen.getByRole('button', { name: 'Guardar versión' })).toBeEnabled();
  });

  it('shows the warnings of the LFT and saves with them only when the person accepts them (RN-047)', async () => {
    const user = userEvent.setup();
    const { sent } = renderVersions(pathOf(OFFICE_ID), manager, [officeTemplate()], (draft) =>
      draft.acceptWarnings === true ? added(officeTemplate())(draft, () => undefined) : warned,
    );

    await openWith('2027-06-01');
    await save(user);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('El horario excede lo que permite la LFT');
    // The warnings say what the version exceeds: they are read as the API says them.
    expect(alert).toHaveTextContent('La semana de 45 h excede la máxima de 42 h.');

    await user.click(within(alert).getByRole('button', { name: 'Guardar con estas advertencias' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Guardaste la versión 3 del horario OFICINA, vigente desde el 01/06/2027.',
    );
    const [first, second] = posts(sent);
    expect(second?.body).toEqual({
      ...(first?.body as WorkScheduleVersionDraft),
      acceptWarnings: true,
    });
    // Accepting the warnings is another body, so another key: the same key with another body would be a 422.
    expect(second?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(second?.headers.get('Idempotency-Key')).not.toBe(first?.headers.get('Idempotency-Key'));
  });

  it('takes the warnings away when the form changes, the first day included, so it never saves what the person has not read (D14)', async () => {
    const user = userEvent.setup();
    const { sent } = renderVersions(pathOf(OFFICE_ID), manager, [officeTemplate()], () => warned);

    await openWith('2027-06-01');
    await save(user);
    expect(await screen.findByText('El horario excede lo que permite la LFT')).toBeInTheDocument();

    change('Lunes, fin', '19:00');
    expect(screen.queryByText('El horario excede lo que permite la LFT')).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Guardar con estas advertencias' }),
    ).not.toBeInTheDocument();
    // Back to what was sent, the form holds again what the warnings are about.
    change('Lunes, fin', '18:00');
    expect(screen.getByText('El horario excede lo que permite la LFT')).toBeInTheDocument();
    // The warnings are computed with the parameters in force on the first day: another day is another version.
    change(/^Vigente desde/, '2027-07-01');
    expect(screen.queryByText('El horario excede lo que permite la LFT')).not.toBeInTheDocument();
    expect(posts(sent)).toHaveLength(1);
  });

  it('sends the same version again with the same key after an answer that never arrived, so it is never added twice', async () => {
    const user = userEvent.setup();
    const answers: (Reply | typeof LOST)[] = [LOST];
    const { sent } = renderVersions(
      pathOf(OFFICE_ID),
      manager,
      [officeTemplate()],
      (draft, store) => answers.shift() ?? added(officeTemplate())(draft, store),
    );

    await openWith('2027-06-01');
    await save(user);
    expect(await screen.findByText('No sabemos si se guardó la versión')).toBeInTheDocument();
    // The template is read again: without the version, the form keeps what was sent (review of #429).
    await waitFor(() => {
      expect(templateReads(sent)).toHaveLength(2);
    });
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveValue('2027-06-01');
    expect(screen.getByText('Versión 2, desde el 01/03/2027')).toBeInTheDocument();
    await save(user);

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Guardaste la versión 3 del horario OFICINA, vigente desde el 01/06/2027.',
    );
    const [lost, again] = posts(sent);
    expect(again?.body).toEqual(lost?.body);
    expect(again?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
  });
  it('reads the template again after a 5xx, and starts again from the version the API saved, so another body never adds a second one (review of #429)', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent } = renderVersions(
      pathOf(OFFICE_ID),
      manager,
      [officeTemplate()],
      (draft, store) => {
        calls += 1;
        if (calls === 1) {
          // The API saved the version, and a gateway lost its answer.
          store(withVersion(officeTemplate(), draft.validFrom ?? '', draft.definition));
          return { status: 502, body: { status: 502, code: 'BadGateway' } };
        }

        return added(officeTemplate())(draft, store);
      },
    );

    await openWith('2027-06-01');
    await save(user);

    expect(
      await screen.findByText(
        'La plantilla tiene una versión más reciente que la que leíste: la versión 3, desde el 01/06/2027. Si es la que guardaste, ya está en el historial. El formulario empieza ahora desde ella.',
      ),
    ).toHaveAttribute('role', 'status');
    expect(screen.getByText('Versión 3, desde el 01/06/2027')).toBeInTheDocument();
    expect(screen.queryByText('No sabemos si se guardó la versión')).not.toBeInTheDocument();
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveValue('');
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveAttribute('min', '2027-06-02');
    expect(templateReads(sent)).toHaveLength(2);
    expect(posts(sent)).toHaveLength(1);
  });

  it('never says a version read again when the page opens over a template kept from before', async () => {
    const { router, store } = renderVersions(pathOf(OFFICE_ID), manager, [officeTemplate()]);
    await screen.findByText('Versión 2, desde el 01/03/2027');

    await router.navigate('/configuracion/horarios');
    await screen.findByRole('cell', { name: 'OFICINA' });
    store(withVersion(officeTemplate(), '2027-05-01', { days: week }));
    await router.navigate(pathOf(OFFICE_ID));

    expect(await screen.findByText('Versión 3, desde el 01/05/2027')).toBeInTheDocument();
    expect(
      screen.queryByText(/^La plantilla tiene una versión más reciente/),
    ).not.toBeInTheDocument();
  });

  it.each(['Guardar con estas advertencias', 'Guardar versión'])(
    'after accepting the warnings with an answer that never arrived, keeps them and "%s" sends the same body with the same key (07 §1.4)',
    async (button) => {
      const user = userEvent.setup();
      const answers: (Reply | typeof LOST)[] = [warned, LOST];
      const { sent } = renderVersions(
        pathOf(OFFICE_ID),
        manager,
        [officeTemplate()],
        (draft, store) => answers.shift() ?? added(officeTemplate())(draft, store),
      );

      await openWith('2027-06-01');
      await save(user);
      await user.click(
        await screen.findByRole('button', { name: 'Guardar con estas advertencias' }),
      );
      expect(await screen.findByText('No sabemos si se guardó la versión')).toBeInTheDocument();
      // The API may have saved it: what the person accepted is still on the page, to send it again as it was.
      expect(screen.getByText('El horario excede lo que permite la LFT')).toBeInTheDocument();

      await user.click(screen.getByRole('button', { name: button }));

      expect(await screen.findByRole('status')).toHaveTextContent(
        'Guardaste la versión 3 del horario OFICINA, vigente desde el 01/06/2027.',
      );
      const [, accepted, again] = posts(sent);
      expect(accepted?.body).toMatchObject({ acceptWarnings: true });
      expect(again?.body).toEqual(accepted?.body);
      expect(again?.headers.get('Idempotency-Key')).toBe(accepted?.headers.get('Idempotency-Key'));
    },
  );

  it('says the version is still being saved when its key is still running, keeps the warnings accepted and sends the same body with the same key (07 §1.4)', async () => {
    const user = userEvent.setup();
    const answers: (Reply | typeof LOST)[] = [warned, LOST, sameKeyRunning];
    const { sent } = renderVersions(
      pathOf(OFFICE_ID),
      manager,
      [officeTemplate()],
      (draft, store) => answers.shift() ?? added(officeTemplate())(draft, store),
    );

    await openWith('2027-06-01');
    await save(user);
    await user.click(await screen.findByRole('button', { name: 'Guardar con estas advertencias' }));
    expect(await screen.findByText('No sabemos si se guardó la versión')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar con estas advertencias' }));

    expect(await screen.findByText('La versión todavía se está guardando')).toBeInTheDocument();
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    // What the person accepted is still on the page: the first save of the key may still add it.
    expect(screen.getByText('El horario excede lo que permite la LFT')).toBeInTheDocument();
    await save(user);

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Guardaste la versión 3 del horario OFICINA, vigente desde el 01/06/2027.',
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

  it('reads the template again when its key was already applied, and starts again from the version saved, so another body never adds a second one (07 §1.4)', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent } = renderVersions(
      pathOf(OFFICE_ID),
      manager,
      [officeTemplate()],
      (draft, store) => {
        calls += 1;
        if (calls === 1) {
          // The answer is lost before the API saves the version: the template read again has none yet.
          return LOST;
        }

        // Then the API saved it, and its answer was not kept: the same key gets the 409 without `Retry-After`.
        store(withVersion(officeTemplate(), draft.validFrom ?? '', draft.definition));
        return sameKeyApplied;
      },
    );

    await openWith('2027-06-01');
    await save(user);
    expect(await screen.findByText('No sabemos si se guardó la versión')).toBeInTheDocument();
    await waitFor(() => {
      expect(templateReads(sent)).toHaveLength(2);
    });
    await save(user);

    expect(
      await screen.findByText(
        'La plantilla tiene una versión más reciente que la que leíste: la versión 3, desde el 01/06/2027. Si es la que guardaste, ya está en el historial. El formulario empieza ahora desde ella.',
      ),
    ).toHaveAttribute('role', 'status');
    expect(screen.getByText('Versión 3, desde el 01/06/2027')).toBeInTheDocument();
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveValue('');
    expect(screen.getByLabelText(/^Vigente desde/)).toHaveAttribute('min', '2027-06-02');
    expect(templateReads(sent)).toHaveLength(3);
    const [lost, applied] = posts(sent);
    expect(applied?.headers.get('Idempotency-Key')).toBe(lost?.headers.get('Idempotency-Key'));
    expect(posts(sent)).toHaveLength(2);
  });

  it('says the version was already saved, never the standard error, when its key was applied', async () => {
    const user = userEvent.setup();
    const answers: (Reply | typeof LOST)[] = [LOST, sameKeyApplied];
    renderVersions(
      pathOf(OFFICE_ID),
      manager,
      [officeTemplate()],
      (draft, store) => answers.shift() ?? added(officeTemplate())(draft, store),
    );

    await openWith('2027-06-01');
    await save(user);
    expect(await screen.findByText('No sabemos si se guardó la versión')).toBeInTheDocument();
    await save(user);

    expect(await screen.findByText('La versión ya se había guardado')).toBeInTheDocument();
    expect(screen.queryByText('Algo salió mal')).not.toBeInTheDocument();
  });
});
