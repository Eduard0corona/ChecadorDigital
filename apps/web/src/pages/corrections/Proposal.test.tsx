import type { WorkdayCorrectionView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import {
  BREAK_START,
  DAY,
  EMPLOYEE,
  ENTRY,
  EXIT,
  detail,
  disputed,
  pending,
} from '../../test/workdays';

const ME = '0190a000-0000-7000-8000-000000000001';
const NEW = '0190c000-0000-7000-8000-0000000000f1';
const REJECTED = '0190c000-0000-7000-8000-0000000000e1';
const COUNTER = '0190c000-0000-7000-8000-0000000000e2';
const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const DAY_PATH = `/personas/${EMPLOYEE}/jornada/${DAY}`;
const SHEET = `${DAY_PATH}/proponer`;
const REASON = 'El kiosco no encendió a la salida.';

const sessionOf = (overOthers: string[]) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['Custom'],
  permissions: overOthers,
  permissionsOverOthers: overOthers,
});
// PermissionMatrix: HR proposes, resolves and searches the workers in its scope; a manager proposes over their team when the policy lets them (the
// conditional grant is listed over others, and the API decides), and without that policy reads the day only.
const PROPOSES = ['Correction.View', 'Correction.Propose', 'Correction.Create', 'Punch.View'];
const hr = sessionOf([...PROPOSES, 'Correction.Resolve', 'Organization.Manage']);
const manager = sessionOf([...PROPOSES, 'Team.View']);
const managerWithoutPolicy = sessionOf(['Correction.View', 'Punch.View', 'Team.View']);

/** Wednesday 16-dic-2026 at 12:00 in Mexico City. */
const NOW = new Date('2026-12-16T18:00:00Z');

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
  day?: Reply;
  create?: (attempt: number) => Reply | undefined;
  simulate?: Reply;
}

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: TRACE, ...(errors === undefined ? {} : { errors }) },
});

const created: Reply = {
  status: 201,
  body: {
    correctionId: NEW,
    status: 'PendingEmployee',
    responseDueAt: '2026-12-22T05:59:59.999Z',
    contentSha256: 'q'.repeat(43),
    proposedLocal: null,
  },
};

/** The app at `path` against a fake API of the session, the day of UX-055, the proposals and the search of workers. */
function renderSheet(session: ReturnType<typeof sessionOf>, path: string, api: Api = {}) {
  const sent: Sent[] = [];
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
    const reply = ({ status, body }: Reply) =>
      status === 0
        ? Promise.reject(new TypeError('Failed to fetch'))
        : Promise.resolve(
            new Response(body === undefined ? null : JSON.stringify(body), {
              status,
              headers:
                body === undefined
                  ? {}
                  : {
                      'content-type':
                        status < 400 ? 'application/json' : 'application/problem+json',
                    },
            }),
          );
    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: session });
      case `GET /api/v1/employees/${EMPLOYEE}/workdays/${DAY}`:
        return reply(api.day ?? { status: 200, body: detail() });
      case 'POST /api/v1/corrections':
        return reply(api.create?.(attempt) ?? created);
      case 'POST /api/v1/corrections/simulate':
        return reply(api.simulate ?? { status: 200, body: { valid: true, sequence: [] } });
      case 'GET /api/v1/employees':
        return reply({
          status: 200,
          body: {
            items: [
              { id: EMPLOYEE, displayName: 'Ana López', employeeNumber: 'A-17', status: 'Active' },
            ],
            nextCursor: null,
          },
        });
      default:
        return reply(problem(404, 'NotFound'));
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const proposals = (sent: Sent[]) =>
  sent.filter((each) => each.method === 'POST' && each.path === '/api/v1/corrections');

const combobox = (name: RegExp) => screen.getByRole('combobox', { name });

/** The rejected proposal of HR to move the entry to 08:00, and the 08:30 the worker gave instead, waiting for approval. */
const rejected = (): WorkdayCorrectionView => ({
  ...disputed(),
  correctionId: REJECTED,
  origin: 'Hr',
  status: 'Rejected',
  targetPunchId: ENTRY,
  proposed: { ...disputed().proposed, occurredAt: '2026-12-10T14:00:00Z' },
  appliedAt: null,
  steps: [],
});
const counter = (): WorkdayCorrectionView => ({
  ...rejected(),
  correctionId: COUNTER,
  origin: 'Employee',
  status: 'PendingApproval',
  parentCorrectionId: REJECTED,
  proposed: { ...disputed().proposed, occurredAt: '2026-12-10T14:30:00Z' },
});

beforeEach(() => {
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe('"Proponer corrección" (09 UX-055, F-10)', () => {
  it('leads from the day to the sheet, previews what the worker will see with "(estimada)", and sends once with its key', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderSheet(hr, DAY_PATH);

    await user.click(await screen.findByRole('link', { name: 'Proponer corrección' }));
    expect(router.state.location.pathname).toBe(SHEET);
    expect(
      await screen.findByRole('heading', {
        level: 1,
        name: 'Proponer corrección · Jueves 10/12/2026',
      }),
    ).toBeVisible();
    await user.click(screen.getByRole('radio', { name: 'Agregar un registro' }));
    await user.selectOptions(combobox(/^Tipo de registro/), 'ClockOut');
    expect(screen.getByRole('textbox', { name: /^Hora/ })).toHaveAccessibleName(
      /zona America\/Mexico_City/,
    );
    await user.type(screen.getByRole('textbox', { name: /^Hora/ }), '18:05');
    await user.selectOptions(combobox(/^Motivo/), 'KioskFailure');
    await user.type(screen.getByRole('textbox', { name: /^Explica el motivo/ }), REASON);

    const preview = screen.getByRole('region', { name: 'Así lo verá la persona' });
    expect(preview).toHaveTextContent('RH propone un cambio en tu registro');
    expect(preview).toHaveTextContent('Jornada del Jueves 10/12/2026');
    expect(preview).toHaveTextContent('Registrado:Sin registro');
    expect(preview).toHaveTextContent('Propuesto:Salida 18:05 (estimada)');
    expect(preview).toHaveTextContent(`Motivo: Falló el kiosco: ${REASON}`);
    expect(preview).toHaveTextContent('Si no responde, el cambio no se aplica solo.');

    // Two presses before the page renders again (a double click on a slow device): one request.
    const send = screen.getByRole('button', { name: 'Enviar propuesta' });
    fireEvent.click(send);
    fireEvent.click(send);

    expect(
      await screen.findByText(
        /Propuesta enviada: espera la respuesta de la persona hasta el 21\/12\/2026 a las 23:59 \(zona America\/Mexico_City\)/,
      ),
    ).toBeVisible();
    const [post, ...more] = proposals(sent);
    expect(more).toHaveLength(0);
    expect(post?.key).toMatch(UUID);
    expect(post?.body).toEqual({
      employeeId: EMPLOYEE,
      workdayDate: DAY,
      kind: 'AddPunch',
      targetPunchId: null,
      proposed: {
        punchType: 'ClockOut',
        occurredAt: '2026-12-11T00:05:00.000Z',
        workdayDate: null,
      },
      reasonCode: 'KioskFailure',
      reasonText: REASON,
    });
    expect(screen.getByRole('link', { name: 'Ver la corrección' })).toHaveAttribute(
      'href',
      `/asistencia/correcciones/${NEW}`,
    );
    expect(screen.queryByRole('button', { name: 'Enviar propuesta' })).toBeNull();
  });

  it('says what is missing or wrong on its field before asking the API anything', async () => {
    const user = userEvent.setup();
    const { sent } = renderSheet(hr, SHEET);

    await user.click(await screen.findByRole('button', { name: 'Enviar propuesta' }));
    const summary = await screen.findByRole('alert');
    expect(summary).toHaveTextContent('Elige qué cambia.');
    expect(summary).toHaveTextContent('Elige un motivo.');
    expect(summary).toHaveTextContent('Escribe el motivo, de 10 a 1,000 caracteres.');

    await user.click(screen.getByRole('radio', { name: 'Cambiar la hora' }));
    // The punches of the day in the order of their time, each with its time "(estimada)" when it is, and its folio.
    expect(
      within(combobox(/^Registro/))
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual([
      'Elige un registro',
      'Entrada 08:57 · folio MX-000101',
      'Inicio de pausa (Comida) 14:00 (estimada) · folio MX-000102',
      'Fin de pausa (Comida) 14:45 · folio MX-000103',
      'Salida 19:00 (estimada) · folio MX-000104',
    ]);
    await user.selectOptions(combobox(/^Registro/), EXIT);
    const time = screen.getByRole('textbox', { name: /^Hora/ });
    await user.type(time, '25:00');
    await user.tab();
    expect(
      await screen.findByText('Escribe una hora válida, de 00:00 a 23:59.', { selector: 'p' }),
    ).toBeVisible();
    await user.clear(time);
    await user.type(time, '19:00');
    await user.tab();
    expect(
      await screen.findByText('Es la misma hora que ya tiene el registro.', { selector: 'p' }),
    ).toBeVisible();
    expect(proposals(sent)).toHaveLength(0);
  });

  it('prefills "Nueva propuesta" with the time the worker gave, and a refusal of the API takes a new key next time', async () => {
    const user = userEvent.setup();
    const { sent } = renderSheet(hr, `${SHEET}?reemplaza=${REJECTED}`, {
      day: {
        status: 200,
        body: detail({ corrections: [disputed(), pending(), rejected(), counter()] }),
      },
      create: (attempt) => (attempt === 1 ? problem(409, 'CorrectionAlreadyOpen') : undefined),
    });

    expect(
      await screen.findByText(/la hoja trae la hora que dio la persona al no aceptarla/),
    ).toBeVisible();
    expect(screen.getByRole('radio', { name: 'Cambiar la hora' })).toBeChecked();
    expect(combobox(/^Registro/)).toHaveValue(ENTRY);
    expect(
      screen.getByRole('option', { selected: true, name: /^Entrada 08:57/ }),
    ).toHaveTextContent('con una corrección pendiente');
    expect(screen.getByRole('textbox', { name: /^Hora/ })).toHaveValue('08:30');
    expect(screen.getByRole('textbox', { name: /^Explica el motivo/ })).toHaveValue('');
    expect(screen.getByRole('region', { name: 'Así lo verá la persona' })).toHaveTextContent(
      'Propuesto:Entrada 08:30 (estimada)',
    );
    await user.selectOptions(combobox(/^Motivo/), 'Other');
    await user.type(screen.getByRole('textbox', { name: /^Explica el motivo/ }), REASON);

    await user.click(screen.getByRole('button', { name: 'Enviar propuesta' }));
    expect(
      await screen.findByText(
        /No se envió: el registro ya tiene una corrección que tú no puedes retirar/,
      ),
    ).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Enviar propuesta' }));
    expect(await screen.findByText(/Propuesta enviada/)).toBeVisible();

    const [first, second] = proposals(sent);
    expect(first?.body).toMatchObject({
      kind: 'ChangeTime',
      targetPunchId: ENTRY,
      proposed: { punchType: null, occurredAt: '2026-12-10T14:30:00.000Z', workdayDate: null },
    });
    expect(second?.body).toEqual(first?.body);
    expect(second?.key).not.toBe(first?.key);
  });

  it('keeps the key of an attempt whose answer was lost, and places the errors of a 400 on their fields', async () => {
    const user = userEvent.setup();
    const { sent } = renderSheet(hr, SHEET, {
      create: (attempt) =>
        attempt < 3
          ? { status: 0 }
          : problem(400, 'ValidationFailed', {
              'proposed.occurredAt': ['La hora debe caer en la jornada.'],
            }),
    });

    await user.click(await screen.findByRole('radio', { name: 'Invalidar el registro' }));
    await user.selectOptions(combobox(/^Registro/), BREAK_START);
    await user.selectOptions(combobox(/^Motivo/), 'Other');
    await user.type(screen.getByRole('textbox', { name: /^Explica el motivo/ }), REASON);
    expect(screen.getByRole('region', { name: 'Así lo verá la persona' })).toHaveTextContent(
      'Registrado:Inicio de pausa (Comida) 14:00 (estimada)',
    );

    await user.click(screen.getByRole('button', { name: 'Enviar propuesta' }));
    expect(await screen.findByText(/No sabemos si se envió: no hubo conexión/)).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Enviar propuesta' }));
    await waitFor(() => {
      expect(proposals(sent)).toHaveLength(2);
    });
    expect(await screen.findByText(/No sabemos si se envió: no hubo conexión/)).toBeVisible();
    const [first, second] = proposals(sent);
    expect(second?.key).toBe(first?.key);

    // Another body is another operation: a new key.
    await user.click(screen.getByRole('radio', { name: 'Agregar un registro' }));
    await user.selectOptions(combobox(/^Tipo de registro/), 'ClockIn');
    await user.type(screen.getByRole('textbox', { name: /^Hora/ }), '16:00');
    await user.click(screen.getByRole('button', { name: 'Enviar propuesta' }));
    expect(
      await screen.findByText('La hora debe caer en la jornada.', { selector: 'p' }),
    ).toBeVisible();
    expect(screen.getByRole('textbox', { name: /^Hora/ })).toHaveAccessibleDescription(
      /La hora debe caer en la jornada\./,
    );
    expect(proposals(sent)[2]?.key).not.toBe(first?.key);
  });

  it('takes a 409 Conflict without Retry-After as a proposal already made: the form goes, so a second press never makes it twice', async () => {
    const user = userEvent.setup();
    const { sent } = renderSheet(hr, SHEET, {
      create: (attempt) => (attempt === 1 ? { status: 0 } : problem(409, 'Conflict')),
    });

    await user.click(await screen.findByRole('radio', { name: 'Agregar un registro' }));
    await user.selectOptions(combobox(/^Tipo de registro/), 'ClockOut');
    await user.type(screen.getByRole('textbox', { name: /^Hora/ }), '18:05');
    await user.selectOptions(combobox(/^Motivo/), 'KioskFailure');
    await user.type(screen.getByRole('textbox', { name: /^Explica el motivo/ }), REASON);

    await user.click(screen.getByRole('button', { name: 'Enviar propuesta' }));
    expect(await screen.findByText(/No sabemos si se envió: no hubo conexión/)).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Enviar propuesta' }));

    expect(
      await screen.findByText(
        'Ya se había enviado, pero su respuesta se perdió. Revisa la jornada: la propuesta está ahí.',
      ),
    ).toBeVisible();
    expect(screen.getByRole('status', { name: 'Resultado de la propuesta' })).toHaveTextContent(
      /^Ya se había enviado/,
    );
    expect(screen.queryByRole('alert')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Enviar propuesta' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Ver la corrección' })).toBeNull();
    // The way back of the result, beside the one of the header.
    const back = screen.getAllByRole('link', { name: 'Volver a la jornada' });
    expect(back).toHaveLength(2);
    for (const link of back) {
      expect(link).toHaveAttribute('href', DAY_PATH);
    }
    const [first, second, ...more] = proposals(sent);
    expect(more).toHaveLength(0);
    expect(second?.key).toBe(first?.key);
    expect(second?.body).toEqual(first?.body);
  });

  it('shows the sequence of the day with the proposal, marking it and what it leaves out of order, and forgets it when a value changes', async () => {
    const user = userEvent.setup();
    const { sent } = renderSheet(hr, SHEET, {
      simulate: {
        status: 200,
        body: {
          valid: false,
          sequence: [
            {
              punchId: ENTRY,
              punchType: 'ClockIn',
              occurredAt: '2026-12-10T15:30:00Z',
              verdict: 'InSequence',
              proposed: true,
              offending: false,
            },
            {
              punchId: BREAK_START,
              punchType: 'BreakStart',
              occurredAt: '2026-12-10T20:00:00Z',
              verdict: 'OutOfSequence',
              proposed: false,
              offending: true,
            },
            {
              punchId: '0190a000-0000-7000-8000-000000000399',
              punchType: 'ClockOut',
              occurredAt: '2026-12-09T23:00:00Z',
              verdict: 'InSequence',
              proposed: false,
              offending: false,
            },
          ],
        },
      },
    });

    await user.click(await screen.findByRole('radio', { name: 'Cambiar la hora' }));
    await user.selectOptions(combobox(/^Registro/), ENTRY);
    await user.type(screen.getByRole('textbox', { name: /^Hora/ }), '09:30');
    await user.click(screen.getByRole('button', { name: 'Revisar la secuencia' }));

    const result = await screen.findByRole('region', { name: 'La jornada con tu propuesta' });
    expect(result).toHaveTextContent('La secuencia queda fuera de orden');
    expect(
      within(result)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      'Entrada 09:30 (estimada) · en orden · lo que propones',
      'Inicio de comida 14:00 (estimada) · fuera de orden · fuera de secuencia',
      'Salida 17:00 del 09/12/2026 · en orden · sin dato de si su hora es estimada',
    ]);
    const simulation = sent.find((each) => each.path === '/api/v1/corrections/simulate');
    expect(simulation?.key).toBeNull();
    expect(simulation?.body).toEqual({
      employeeId: EMPLOYEE,
      workdayDate: DAY,
      kind: 'ChangeTime',
      targetPunchId: ENTRY,
      proposed: { punchType: null, occurredAt: '2026-12-10T15:30:00.000Z', workdayDate: null },
    });

    await user.type(screen.getByRole('textbox', { name: /^Hora/ }), '{Backspace}5');
    expect(screen.queryByRole('region', { name: 'La jornada con tu propuesta' })).toBeNull();
    expect(proposals(sent)).toHaveLength(0);
  });

  it('exists only for whoever holds the permissions of the proposal: a manager whose policy lets them sees their own title', async () => {
    const user = userEvent.setup();
    const first = renderSheet(managerWithoutPolicy, SHEET);
    expect(await screen.findByRole('heading', { level: 1, name: 'Sin acceso' })).toBeVisible();
    expect(first.sent.some((each) => each.path.includes('/workdays/'))).toBe(false);
    vi.unstubAllGlobals();
    document.body.innerHTML = '';

    renderSheet(manager, SHEET);
    await user.click(await screen.findByRole('radio', { name: 'Invalidar el registro' }));
    expect(screen.getByRole('region', { name: 'Así lo verá la persona' })).toHaveTextContent(
      'Tu jefe o jefa propone un cambio en tu registro',
    );
  });

  it('says "No encontrada o fuera de tu alcance" for a day the API does not give', async () => {
    renderSheet(hr, SHEET, { day: problem(404, 'NotFound') });
    expect(
      await screen.findByRole('heading', { name: 'No encontrada o fuera de tu alcance.' }),
    ).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Enviar propuesta' })).toBeNull();
  });
});

describe('"Nueva corrección" (09 UX-072)', () => {
  it('chooses the worker and the day, then opens the sheet of that day; only for whoever searches workers and proposes', async () => {
    const user = userEvent.setup();
    const { router } = renderSheet(hr, '/asistencia/correcciones');

    await user.click(await screen.findByRole('link', { name: 'Nueva corrección' }));
    expect(router.state.location.pathname).toBe('/asistencia/correcciones/nueva');
    await user.click(await screen.findByRole('button', { name: 'Continuar' }));
    expect(await screen.findByText('Elige a una persona.', { selector: 'p' })).toBeVisible();
    expect(
      screen.getAllByText('Escribe la fecha de una jornada que no sea futura.').length,
    ).toBeGreaterThan(0);

    await user.type(screen.getByRole('searchbox'), 'Ana');
    await user.click(await screen.findByRole('radio', { name: 'Ana López, número A-17' }));
    const date = screen.getByLabelText(/^Jornada/);
    await user.type(date, '2026-12-17');
    await user.click(screen.getByRole('button', { name: 'Continuar' }));
    expect(router.state.location.pathname).toBe('/asistencia/correcciones/nueva');
    await user.clear(date);
    await user.type(date, DAY);
    await user.click(screen.getByRole('button', { name: 'Continuar' }));
    expect(router.state.location.pathname).toBe(SHEET);
    vi.unstubAllGlobals();
    document.body.innerHTML = '';

    renderSheet(manager, '/asistencia/correcciones');
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Correcciones y disputas' }),
    ).toBeVisible();
    expect(screen.queryByRole('link', { name: 'Nueva corrección' })).toBeNull();
  });
});
