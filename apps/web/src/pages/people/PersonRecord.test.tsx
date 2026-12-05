import type {
  DepartmentView,
  EmployeeSummary,
  EmployeeView,
  EmployerView,
  ManagerAssignmentView,
  PersonDraft,
  WorkSiteView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { addDays, formatLocalDate } from '@jornada/ui-web';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { serverToday } from '../policies/group';
import { isValidNss } from './person';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Organization.Manage') ? ['HR'] : ['Auditor'],
  permissions,
  permissionsOverOthers: permissions,
});
const auditor = tenantSession(['Organization.View']);
const hr = tenantSession(['Organization.View', 'Organization.Manage']);

const address = {
  street: 'Av. Juárez',
  exteriorNumber: '1',
  interiorNumber: null,
  neighborhood: 'Centro',
  postalCode: '64000',
  municipality: 'Monterrey',
  locality: null,
  stateCode: '19',
};

const andina: EmployerView = {
  id: 'andina',
  legalName: 'Comercial Andina',
  rfc: 'ACM010101AB1',
  personType: 'Moral',
  taxRegime: '601',
  fiscalAddress: address,
  legalRepresentativeName: null,
  companySizeBand: null,
  scianCode: null,
  jurisdiction: 'Federal',
  registrationMandatoryFrom: null,
  status: 'Active',
  etag: '"etag-andina"',
};

const monterrey: WorkSiteView = {
  id: 'mty',
  code: 'MTY',
  name: 'Planta Monterrey',
  kind: 'Office',
  address,
  municipalityCode: null,
  latitude: null,
  longitude: null,
  timeZone: 'America/Monterrey',
  employerIds: ['andina'],
  status: 'Active',
  etag: '"etag-mty"',
};

const warehouse: DepartmentView = {
  id: 'alm',
  code: 'ALM',
  name: 'Almacén',
  parentId: null,
  status: 'Active',
  etag: '"etag-alm"',
};

/** A valid CURP (with its check digit), RFC and NSS, as the API gives them in the record. */
const CURP = 'LOPA900101MNLPRN01';

const EMPLOYMENT: NonNullable<EmployeeView['employment']> = {
  id: 'job-ana',
  employerId: 'andina',
  employeeNumber: '0042',
  hireDate: '2024-03-01',
  seniorityDate: '2023-03-01',
  terminationDate: null,
  terminationReasonCode: null,
  isTrustedPosition: true,
  payPeriodFrequency: 'Biweekly14',
};

const ASSIGNMENT: NonNullable<EmployeeView['assignment']> = {
  id: 'asg-ana',
  workSiteId: 'mty',
  departmentId: 'alm',
  position: 'Supervisora',
  validFrom: '2024-03-01',
  validTo: null,
};

const ana = (overrides: Partial<EmployeeView> = {}): EmployeeView => ({
  id: 'emp-ana',
  givenNames: 'Ana',
  familyName: 'López',
  secondFamilyName: 'Pérez',
  displayName: 'Ana López',
  email: 'ana@andina.mx',
  phone: '+528112345678',
  usesKioskOnly: false,
  curp: CURP,
  rfc: 'LOPA900101AB1',
  nss: '12345678901',
  age16Date: null,
  majorityDate: null,
  overtimeRestricted: false,
  status: 'Active',
  employment: EMPLOYMENT,
  assignment: ASSIGNMENT,
  etag: '"etag-1"',
  ...overrides,
});

const summaryOf = (employee: EmployeeView): EmployeeSummary => ({
  id: employee.id,
  displayName: employee.displayName,
  givenNames: employee.givenNames,
  familyName: employee.familyName,
  secondFamilyName: employee.secondFamilyName,
  employeeNumber: employee.employment?.employeeNumber ?? null,
  employerId: 'andina',
  workSiteId: 'mty',
  departmentId: 'alm',
  position: 'Supervisora',
  usesKioskOnly: employee.usesKioskOnly,
  status: employee.status,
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
}

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', errors },
});

/**
 * The app at a path against a fake API of one worker, `emp-ana`: its record (GET), its change (PUT, which answers `update` or saves the draft as the API
 * would, with a new ETag), its direct managers, its employer, work site and department read one by one, and the list of the workers.
 */
function renderRecord(
  path: string,
  session: ReturnType<typeof tenantSession>,
  options: {
    employee?: EmployeeView;
    managers?: ManagerAssignmentView[];
    update?: (draft: PersonDraft, headers: Headers) => Reply | undefined;
    read?: (path: string) => Reply | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  let stored = options.employee ?? ana();
  let version = 1;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    const headers = new Headers(init.headers);
    sent.push({ method, path: parsed.pathname, body, headers });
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

    const answer = method === 'GET' ? options.read?.(parsed.pathname) : undefined;
    if (answer !== undefined) {
      return reply(answer);
    }

    if (parsed.pathname === '/api/v1/employees/emp-ana' && method === 'GET') {
      return reply({ status: 200, body: stored });
    }

    if (parsed.pathname === '/api/v1/employees/emp-ana' && method === 'PUT') {
      const draft = body as PersonDraft;
      const refused = options.update?.(draft, headers);
      if (refused !== undefined) {
        return reply(refused);
      }

      version += 1;
      stored = {
        ...stored,
        givenNames: draft.givenNames ?? '',
        familyName: draft.familyName ?? '',
        secondFamilyName: draft.secondFamilyName,
        displayName: draft.displayName ?? `${draft.givenNames ?? ''} ${draft.familyName ?? ''}`,
        email: draft.email,
        phone: draft.phone,
        usesKioskOnly: draft.usesKioskOnly === true,
        curp: draft.curp,
        rfc: draft.rfc,
        nss: draft.nss,
        age16Date: draft.age16Date,
        majorityDate: draft.majorityDate,
        overtimeRestricted: draft.overtimeRestricted === true,
        etag: `"etag-${String(version)}"`,
      };
      return reply({ status: 200, body: stored });
    }

    if (parsed.pathname === '/api/v1/employees/emp-ana/manager' && method === 'GET') {
      return reply({ status: 200, body: { items: options.managers ?? [] } });
    }

    if (parsed.pathname === '/api/v1/employers/andina' && method === 'GET') {
      return reply({ status: 200, body: andina });
    }

    if (parsed.pathname === '/api/v1/work-sites/mty' && method === 'GET') {
      return reply({ status: 200, body: monterrey });
    }

    if (parsed.pathname === '/api/v1/departments/alm' && method === 'GET') {
      return reply({ status: 200, body: warehouse });
    }

    if (parsed.pathname === '/api/v1/employees' && method === 'GET') {
      return reply({ status: 200, body: { items: [summaryOf(stored)], nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/work-sites' && method === 'GET') {
      return reply({ status: 200, body: { items: [monterrey], nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/departments' && method === 'GET') {
      return reply({ status: 200, body: { items: [warehouse], nextCursor: null } });
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const puts = (sent: Sent[]) => sent.filter((request) => request.method === 'PUT');

/** Waits until the control named by the label carries the message as part of its description: the error of its field. */
async function expectFieldError(label: RegExp, message: string) {
  await waitFor(() => {
    expect(screen.getByLabelText(label)).toHaveAccessibleDescription(
      expect.stringContaining(message),
    );
  });
}

const RECORD = '/personas/emp-ana';
const WORK = '/personas/emp-ana/laboral';

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the NSS, as the API checks it', () => {
  it.each([
    ['12345678901', true],
    ['1234567890', false],
    ['123456789012', false],
    ['1234567890A', false],
  ] as const)('%s is %s', (nss, valid) => {
    expect(isValidNss(nss)).toBe(valid);
  });
});

describe('UX-078, the record of a worker', () => {
  it('opens from the name in the list and shows the personal data as the API keeps them', async () => {
    const user = userEvent.setup();
    const { router } = renderRecord('/personas', hr);

    await user.click(await screen.findByRole('link', { name: 'Ana López' }));

    expect(router.state.location.pathname).toBe(RECORD);
    expect(await screen.findByRole('heading', { level: 1, name: 'Ana López' })).toBeInTheDocument();
    expect(screen.getByText('Número 0042 · Vigente')).toBeInTheDocument();
    const tabs = screen.getByRole('navigation', { name: 'Secciones de la ficha' });
    expect(within(tabs).getByRole('link', { name: 'Datos' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(await screen.findByLabelText(/^Nombre o nombres/)).toHaveValue('Ana');
    expect(screen.getByLabelText(/^Segundo apellido/)).toHaveValue('Pérez');
    // The short name the API made shows empty: a change of the name changes it too.
    expect(screen.getByLabelText(/^Nombre corto/)).toHaveValue('');
    expect(screen.getByLabelText(/^CURP/)).toHaveValue(CURP);
    expect(screen.getByLabelText(/^RFC/)).toHaveValue('LOPA900101AB1');
    expect(screen.getByLabelText(/^Número de seguridad social/)).toHaveValue('12345678901');
    expect(screen.getByLabelText(/^Celular/)).toHaveValue('+528112345678');
    expect(screen.getByLabelText('No puede trabajar horas extra')).not.toBeChecked();
    // With email or phone, the kiosk is not asked.
    expect(screen.queryByLabelText('Solo marcará en un kiosco')).not.toBeInTheDocument();
  });

  it('never opens the record to whoever only reads the structure, and never reads the worker for them', async () => {
    const { sent } = renderRecord(RECORD, auditor);

    expect(await screen.findByText(/No tienes acceso/)).toBeInTheDocument();
    expect(sent.some((request) => request.path.startsWith('/api/v1/employees'))).toBe(false);
  });

  it('saves the personal data with the ETag it read, the phone in E.164 and the short name the API makes, and says so', async () => {
    const user = userEvent.setup();
    const { sent } = renderRecord(RECORD, hr);

    const given = await screen.findByLabelText(/^Nombre o nombres/);
    await user.clear(given);
    await user.type(given, 'Ana María');
    const phone = screen.getByLabelText(/^Celular/);
    await user.clear(phone);
    await user.type(phone, '81 8765 4321');
    await user.type(screen.getByLabelText(/^RFC/), '{Backspace}2');
    await user.click(screen.getByLabelText('No puede trabajar horas extra'));
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Se guardaron los datos de Ana María López.',
    );
    const [put] = puts(sent);
    expect(put?.path).toBe('/api/v1/employees/emp-ana');
    expect(put?.headers.get('If-Match')).toBe('"etag-1"');
    expect(put?.body).toEqual({
      givenNames: 'Ana María',
      familyName: 'López',
      secondFamilyName: 'Pérez',
      displayName: null,
      email: 'ana@andina.mx',
      phone: '+528187654321',
      usesKioskOnly: false,
      curp: CURP,
      rfc: 'LOPA900101AB2',
      nss: '12345678901',
      age16Date: null,
      majorityDate: null,
      overtimeRestricted: true,
    });
    // The record read again is the one saved, and the next save goes with its new ETag.
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Ana María López' }),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));
    await waitFor(() => {
      expect(puts(sent)).toHaveLength(2);
    });
    expect(puts(sent)[1]?.headers.get('If-Match')).toBe('"etag-2"');
  });

  it('RF_ADM_006_CA1_asks_to_confirm_the_kiosk_when_the_email_and_the_phone_are_removed', async () => {
    const user = userEvent.setup();
    const { sent } = renderRecord(RECORD, hr);

    await user.clear(await screen.findByLabelText(/^Correo/));
    await user.clear(screen.getByLabelText(/^Celular/));
    expect(
      screen.getByText(/Sin correo ni celular no podrá activar la app ni recibir avisos/),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));
    await expectFieldError(
      /^Solo marcará en un kiosco/,
      'Sin correo ni celular, confirma que solo marcará en un kiosco.',
    );
    expect(puts(sent)).toHaveLength(0);

    await user.click(screen.getByLabelText(/^Solo marcará en un kiosco/));
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));
    await waitFor(() => {
      expect(puts(sent)).toHaveLength(1);
    });
    expect(puts(sent)[0]?.body).toMatchObject({ email: null, phone: null, usesKioskOnly: true });
  });

  it('does not send an RFC, an NSS or a CURP that the API would refuse', async () => {
    const user = userEvent.setup();
    const { sent } = renderRecord(RECORD, hr);

    const rfc = await screen.findByLabelText(/^RFC/);
    await user.clear(rfc);
    await user.type(rfc, 'LOPA901301AB1');
    const nss = screen.getByLabelText(/^Número de seguridad social/);
    await user.clear(nss);
    await user.type(nss, '1234');
    const curp = screen.getByLabelText(/^CURP/);
    await user.clear(curp);
    await user.type(curp, 'LOPA900101MNLPRN08');
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));

    await expectFieldError(/^RFC/, 'El RFC de una persona física lleva 13 caracteres');
    await expectFieldError(
      /^Número de seguridad social/,
      'El número de seguridad social lleva 11 dígitos.',
    );
    await expectFieldError(/^CURP/, 'La CURP lleva 18 caracteres');
    expect(puts(sent)).toHaveLength(0);
  });

  it('keeps a day of a minor the worker already has, and refuses a new one that is not after today', async () => {
    const user = userEvent.setup();
    const today = serverToday();
    const kept = addDays(today, -1);
    const majority = addDays(today, 400);
    const { sent } = renderRecord(RECORD, hr, {
      employee: ana({ age16Date: kept, majorityDate: majority }),
    });

    const sixteen = await screen.findByLabelText(/^Día en que cumple 16/);
    expect(sixteen).toHaveValue(kept);
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));
    await waitFor(() => {
      expect(puts(sent)).toHaveLength(1);
    });
    expect(puts(sent)[0]?.body).toMatchObject({ age16Date: kept, majorityDate: majority });

    // The record saved is a new form; a new day of 16 that is today is refused before sending.
    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Guardar cambios' })).toBeEnabled();
    });
    const again = screen.getByLabelText(/^Día en que cumple 16/);
    await user.clear(again);
    await user.type(again, today);
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));
    await expectFieldError(/^Día en que cumple 16/, 'El día en que cumple 16 va después de hoy.');
    expect(puts(sent)).toHaveLength(1);
  });

  it('says that someone changed the worker meanwhile, and starts again from what is saved now', async () => {
    const user = userEvent.setup();
    let refuse = true;
    renderRecord(RECORD, hr, {
      update: () => (refuse ? problem(412, 'PreconditionFailed') : undefined),
    });

    const given = await screen.findByLabelText(/^Nombre o nombres/);
    await user.clear(given);
    await user.type(given, 'Anita');
    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(
      'Alguien cambió los datos de este trabajador mientras los editabas.',
    );
    refuse = false;
    await user.click(within(alert).getByRole('button', { name: 'Recargar' }));
    // The same ETag reads the same record: the form keeps what the person wrote until a new version arrives.
    expect(screen.getByLabelText(/^Nombre o nombres/)).toHaveValue('Anita');
  });

  it('shows on its field the CURP of another worker and the errors the API gives to the fields', async () => {
    const user = userEvent.setup();
    let calls = 0;
    renderRecord(RECORD, hr, {
      update: () => {
        calls += 1;
        return calls === 1
          ? problem(409, 'DuplicateEmployeeCurp')
          : problem(400, 'ValidationFailed', {
              email: ['El correo no es una dirección válida (hasta 254 caracteres, sin espacios).'],
            });
      },
    });

    await user.click(await screen.findByRole('button', { name: 'Guardar cambios' }));
    await expectFieldError(/^CURP/, 'Ya hay un trabajador con esa CURP en tu organización.');

    await user.click(screen.getByRole('button', { name: 'Guardar cambios' }));
    await expectFieldError(
      /^Correo/,
      'El correo no es una dirección válida (hasta 254 caracteres, sin espacios).',
    );
  });

  it('says that the worker does not exist, and that one out of scope is not theirs to see', async () => {
    renderRecord(RECORD, hr, {
      read: (path) => (path === '/api/v1/employees/emp-ana' ? problem(404, 'NotFound') : undefined),
    });
    expect(await screen.findByText('Este trabajador no existe.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Volver a Personas' })).toHaveAttribute(
      'href',
      '/personas',
    );
  });

  it('a worker out of the scope of the person says so', async () => {
    renderRecord(RECORD, hr, {
      read: (path) =>
        path === '/api/v1/employees/emp-ana' ? problem(403, 'Forbidden') : undefined,
    });
    expect(
      await screen.findByText('Este trabajador o su adscripción están fuera de tu alcance.'),
    ).toBeInTheDocument();
  });
});

describe('UX-078, the labour data of a worker', () => {
  it('shows the relation, the adscription of today with its first day and the direct manager, with the way to change them', async () => {
    const today = serverToday();
    renderRecord(WORK, hr, {
      employee: ana({ majorityDate: addDays(today, 30), age16Date: null }),
      managers: [
        {
          id: 'm1',
          managerEmployeeId: 'emp-old',
          managerDisplayName: 'Olga Viejo',
          validFrom: '2024-03-01',
          validTo: '2024-06-01',
        },
        {
          id: 'm2',
          managerEmployeeId: 'emp-beto',
          managerDisplayName: 'Beto Ruiz',
          validFrom: '2024-06-01',
          validTo: null,
        },
      ],
    });

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de la ficha' });
    expect(within(tabs).getByRole('link', { name: 'Laboral' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    const term = (label: string) =>
      screen.getByText(label, { selector: 'dt' }).nextElementSibling?.textContent;
    await waitFor(() => {
      expect(term('Razón social')).toBe('Comercial Andina');
    });
    expect(term('Número de empleado')).toBe('0042');
    expect(term('Fecha de ingreso')).toBe('01/03/2024');
    expect(term('Antigüedad reconocida desde')).toBe('01/03/2023');
    expect(term('Periodicidad de pago')).toBe('Catorcenal');
    expect(term('Puesto de confianza')).toBe('Sí');
    expect(term('Menor de edad')).toBe(`Cumple 18 el ${formatLocalDate(addDays(today, 30))}`);
    await waitFor(() => {
      expect(term('Centro de trabajo')).toBe('Planta Monterrey');
    });
    await waitFor(() => {
      expect(term('Área')).toBe('Almacén');
    });
    expect(term('Puesto')).toBe('Supervisora');
    expect(term('Desde')).toBe('01/03/2024');
    await waitFor(() => {
      expect(term('Jefe directo')).toContain('Beto Ruiz');
    });
    expect(screen.getByRole('link', { name: 'Cambiar en Jefes' })).toHaveAttribute(
      'href',
      '/configuracion/estructura/jefes',
    );
    // The labour data only read: nothing is written from this tab.
    expect(screen.queryByRole('button', { name: 'Guardar cambios' })).not.toBeInTheDocument();
  });

  it('says the last day worked of a termination, and a worker without a manager or a department', async () => {
    renderRecord(WORK, hr, {
      employee: ana({
        status: 'Terminated',
        employment: { ...EMPLOYMENT, terminationDate: '2026-11-15' },
        assignment: { ...ASSIGNMENT, departmentId: null, position: null },
      }),
    });

    expect(await screen.findByText('Número 0042 · Baja')).toBeInTheDocument();
    const term = (label: string) =>
      screen.getByText(label, { selector: 'dt' }).nextElementSibling?.textContent;
    expect(term('Último día laborado')).toBe('15/11/2026');
    expect(term('Área')).toBe('Sin área');
    expect(term('Puesto')).toBe('Sin puesto');
    await waitFor(() => {
      expect(term('Jefe directo')).toContain('Sin jefe directo');
    });
  });

  it('says that a name could not be read, never its identifier, and reads it again on retry', async () => {
    const user = userEvent.setup();
    let failing = true;
    renderRecord(WORK, hr, {
      read: (path) =>
        path === '/api/v1/work-sites/mty' && failing ? problem(403, 'Forbidden') : undefined,
    });

    const term = (label: string) =>
      screen.getByText(label, { selector: 'dt' }).nextElementSibling?.textContent;
    await waitFor(() => {
      expect(term('Centro de trabajo')).toContain('No se pudo leer');
    });
    expect(term('Centro de trabajo')).not.toContain('mty');
    failing = false;
    await user.click(screen.getByRole('button', { name: 'Volver a leer Centro de trabajo' }));
    await waitFor(() => {
      expect(term('Centro de trabajo')).toBe('Planta Monterrey');
    });
  });
});
