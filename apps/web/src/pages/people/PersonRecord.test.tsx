import type {
  AssignmentChangeDraft,
  AssignmentView,
  DepartmentView,
  EmployeeSummary,
  EmployeeView,
  EmployerView,
  ManagerAssignmentView,
  PersonDraft,
  RehireDraft,
  TerminationDraft,
  TransferDraft,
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
  invitation: null,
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
    assignments?: AssignmentView[];
    /** Answers a change instead of the fake API; it may change the history meanwhile, as another person would. */
    change?: (draft: AssignmentChangeDraft, history: AssignmentView[]) => Reply | undefined;
    workSites?: () => WorkSiteView[];
    departments?: () => DepartmentView[];
    terminate?: (draft: TerminationDraft) => Reply | undefined;
    employers?: () => EmployerView[];
    transfer?: (draft: TransferDraft) => Reply | undefined;
    rehire?: (draft: RehireDraft) => Reply | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  let stored = options.employee ?? ana();
  let version = 1;
  const history: AssignmentView[] =
    options.assignments ?? (stored.assignment === null ? [] : [{ ...stored.assignment }]);
  const sitesNow = () => options.workSites?.() ?? [monterrey];
  const departmentsNow = () => options.departments?.() ?? [warehouse];
  const employersNow = () => options.employers?.() ?? [andina];
  // As the API does: a new relation and its adscription from a day; the record shows the last relation, and the adscription once its day came.
  const open = (employment: NonNullable<EmployeeView['employment']>, place: AssignmentView) => {
    history.push(place);
    version += 1;
    const started = place.validFrom <= serverToday();
    stored = {
      ...stored,
      employment,
      status: started ? 'Active' : stored.status,
      assignment: started ? place : stored.assignment,
      etag: `"etag-${String(version)}"`,
    };
    return { status: 200, body: { employment, assignment: place } } satisfies Reply;
  };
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

    if (parsed.pathname === '/api/v1/employees/emp-ana/assignments' && method === 'GET') {
      return reply({ status: 200, body: { items: history } });
    }

    if (parsed.pathname === '/api/v1/employees/emp-ana/assignments' && method === 'POST') {
      const draft = body as AssignmentChangeDraft;
      const refused = options.change?.(draft, history);
      if (refused !== undefined) {
        return reply(refused);
      }

      // As the API does: the open adscription ends where the new one starts.
      const open = history.findIndex((item) => item.validTo === null);
      const from = draft.validFrom ?? '';
      const opened = history[open];
      if (opened !== undefined) {
        history[open] = { ...opened, validTo: from };
      }

      const created: AssignmentView = {
        id: `asg-${String(history.length + 1)}`,
        workSiteId: draft.workSiteId ?? '',
        departmentId: draft.departmentId,
        position: draft.position,
        validFrom: from,
        validTo: null,
      };
      history.push(created);
      if (from <= serverToday()) {
        stored = { ...stored, assignment: created };
      }

      return reply({ status: 201, body: created });
    }

    if (parsed.pathname === '/api/v1/employees/emp-ana/terminate' && method === 'POST') {
      const draft = body as TerminationDraft;
      const refused = options.terminate?.(draft);
      if (refused !== undefined) {
        return reply(refused);
      }

      // As the API does: the relation ends on the last day, and the open adscription the day after.
      const last = draft.terminationDate ?? '';
      const open = history.findIndex((item) => item.validTo === null);
      const opened = history[open];
      const closed = opened === undefined ? null : { ...opened, validTo: addDays(last, 1) };
      if (closed !== null) {
        history[open] = closed;
      }

      const employment = {
        ...(stored.employment ?? EMPLOYMENT),
        terminationDate: last,
        terminationReasonCode: draft.reasonCode,
      };
      const gone = last < serverToday();
      version += 1;
      stored = {
        ...stored,
        employment,
        status: gone ? 'Terminated' : 'Active',
        assignment: gone ? null : stored.assignment,
        etag: `"etag-${String(version)}"`,
      };
      return reply({ status: 200, body: { employment, assignment: closed } });
    }

    if (parsed.pathname === '/api/v1/employees/emp-ana/transfer' && method === 'POST') {
      const draft = body as TransferDraft;
      const refused = options.transfer?.(draft);
      if (refused !== undefined) {
        return reply(refused);
      }

      // The relation in force ends the day before, with the reason a transfer writes, and the open adscription where the new one starts.
      const effective = draft.effectiveDate ?? '';
      const before = stored.employment ?? EMPLOYMENT;
      const index = history.findIndex((item) => item.validTo === null);
      const opened = history[index];
      if (opened !== undefined) {
        history[index] = { ...opened, validTo: effective };
      }

      return reply(
        open(
          {
            ...before,
            id: 'job-2',
            employerId: draft.employerId ?? '',
            employeeNumber: draft.employeeNumber ?? before.employeeNumber,
            hireDate: effective,
            seniorityDate: draft.keepSeniority === true ? before.seniorityDate : effective,
            payPeriodFrequency: draft.payPeriodFrequency ?? before.payPeriodFrequency,
            isTrustedPosition: draft.isTrustedPosition ?? before.isTrustedPosition,
          },
          {
            id: `asg-${String(history.length + 1)}`,
            workSiteId: draft.assignment?.workSiteId ?? '',
            departmentId: draft.assignment?.departmentId ?? null,
            position: draft.assignment?.position ?? null,
            validFrom: effective,
            validTo: null,
          },
        ),
      );
    }

    if (parsed.pathname === '/api/v1/employees/emp-ana/rehire' && method === 'POST') {
      const draft = body as RehireDraft;
      const refused = options.rehire?.(draft);
      if (refused !== undefined) {
        return reply(refused);
      }

      const hireDate = draft.employment?.hireDate ?? '';
      return reply(
        open(
          {
            id: 'job-2',
            employerId: draft.employment?.employerId ?? '',
            employeeNumber: draft.employment?.employeeNumber ?? '',
            hireDate,
            seniorityDate: draft.employment?.seniorityDate ?? hireDate,
            terminationDate: null,
            terminationReasonCode: null,
            isTrustedPosition: draft.employment?.isTrustedPosition ?? false,
            payPeriodFrequency: draft.employment?.payPeriodFrequency ?? 'Weekly',
          },
          {
            id: `asg-${String(history.length + 1)}`,
            workSiteId: draft.assignment?.workSiteId ?? '',
            departmentId: draft.assignment?.departmentId ?? null,
            position: draft.assignment?.position ?? null,
            validFrom: hireDate,
            validTo: null,
          },
        ),
      );
    }

    const employerId = /^\/api\/v1\/employers\/([^/]+)$/.exec(parsed.pathname)?.[1];
    const employer = employersNow().find((item) => item.id === employerId);
    if (employer !== undefined && method === 'GET') {
      return reply({ status: 200, body: employer });
    }

    if (parsed.pathname === '/api/v1/employers' && method === 'GET') {
      return reply({ status: 200, body: { items: employersNow(), nextCursor: null } });
    }

    const siteId = /^\/api\/v1\/work-sites\/([^/]+)$/.exec(parsed.pathname)?.[1];
    const site = sitesNow().find((item) => item.id === siteId);
    if (site !== undefined && method === 'GET') {
      return reply({ status: 200, body: site });
    }

    const departmentId = /^\/api\/v1\/departments\/([^/]+)$/.exec(parsed.pathname)?.[1];
    const department = departmentsNow().find((item) => item.id === departmentId);
    if (department !== undefined && method === 'GET') {
      return reply({ status: 200, body: department });
    }

    if (parsed.pathname === '/api/v1/employees' && method === 'GET') {
      return reply({ status: 200, body: { items: [summaryOf(stored)], nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/work-sites' && method === 'GET') {
      return reply({ status: 200, body: { items: sitesNow(), nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/departments' && method === 'GET') {
      return reply({ status: 200, body: { items: departmentsNow(), nextCursor: null } });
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
    // "Jornada" (UX-055) only for whoever reads the workdays of others (Punch.View).
    expect(
      within(tabs)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Datos', 'Laboral', 'Movimientos', 'Políticas']);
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

  it('leads from the tab "Jornada" to the workdays of the worker (UX-055) for whoever reads them (Punch.View)', async () => {
    const user = userEvent.setup();
    const { router } = renderRecord(
      RECORD,
      tenantSession(['Organization.View', 'Organization.Manage', 'Punch.View']),
    );

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de la ficha' });
    const workdays = within(tabs).getByRole('link', { name: 'Jornada' });
    expect(workdays).toHaveAttribute('href', '/personas/emp-ana/jornada');
    await user.click(workdays);

    expect(router.state.location.pathname).toBe('/personas/emp-ana/jornada');
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Jornada de un trabajador' }),
    ).toBeInTheDocument();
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

  it('RF_ADM_006_CA1_still_asks_about_the_kiosk_when_an_edited_phone_has_signs_alone', async () => {
    const user = userEvent.setup();
    const { sent } = renderRecord(RECORD, hr);

    await user.clear(await screen.findByLabelText(/^Correo/));
    const phone = screen.getByLabelText(/^Celular/);
    await user.clear(phone);
    await user.type(phone, '(-)');
    expect(screen.getByLabelText(/^Solo marcará en un kiosco/)).toBeVisible();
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
    // The adscription of today has its own way to read the name again (the history has another for each row).
    const siteTerm = screen.getByText('Centro de trabajo', { selector: 'dt' }).nextElementSibling;
    await user.click(
      within(siteTerm as HTMLElement).getByRole('button', {
        name: 'Volver a leer Centro de trabajo',
      }),
    );
    await waitFor(() => {
      expect(term('Centro de trabajo')).toBe('Planta Monterrey');
    });
  });
});

const guadalajara: WorkSiteView = {
  ...monterrey,
  id: 'gdl',
  code: 'GDL',
  name: 'Oficina Guadalajara',
  etag: '"etag-gdl"',
};

/** The work sites of the change: two where Comercial Andina operates, one of another employer and one inactive. */
const changeSites = () => [
  monterrey,
  guadalajara,
  { ...monterrey, id: 'otra', name: 'Planta de otra razón social', employerIds: ['otra'] },
  { ...monterrey, id: 'cerrada', name: 'Bodega cerrada', status: 'Inactive' },
];

const CHANGE = '/personas/emp-ana/laboral/adscripcion';

const posts = (sent: Sent[]) =>
  sent.filter(
    (request) =>
      request.method === 'POST' && request.path === '/api/v1/employees/emp-ana/assignments',
  );

describe('UX-078, the change of the adscription of a worker', () => {
  it('changes the work site and the position from a day still to come, with its key, and shows the history', async () => {
    const user = userEvent.setup();
    const today = serverToday();
    const from = addDays(today, 10);
    const { sent, router } = renderRecord(WORK, hr, { workSites: changeSites });

    const history = await screen.findByRole('table', {
      name: 'Adscripciones de Ana López con los días de cada una',
    });
    await waitFor(() => {
      expect(within(history).getAllByRole('row')).toHaveLength(2);
    });
    expect(within(history).getByText('Vigente')).toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Cambiar adscripción' }));

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Cambiar la adscripción de Ana López' }),
    ).toBeInTheDocument();
    const site = screen.getByLabelText(/^Centro de trabajo/);
    await waitFor(() => {
      expect(
        within(site)
          .getAllByRole('option')
          .map((option) => option.textContent),
      ).toEqual(['Elige un centro', 'Oficina Guadalajara', 'Planta Monterrey']);
    });
    expect(site).toHaveValue('mty');
    expect(screen.getByLabelText(/^Área/)).toHaveValue('alm');
    expect(screen.getByLabelText(/^Puesto/)).toHaveValue('Supervisora');
    const day = screen.getByLabelText(/^Desde/);
    expect(day).toHaveValue(today);

    await user.clear(day);
    await user.type(day, from);
    await user.selectOptions(site, 'Oficina Guadalajara');
    const position = screen.getByLabelText(/^Puesto/);
    await user.clear(position);
    await user.type(position, 'Gerente');
    await user.click(screen.getByRole('button', { name: 'Cambiar adscripción' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Se cambió la adscripción desde el ${formatLocalDate(from)}.`,
    );
    expect(router.state.location.pathname).toBe(WORK);
    const [post] = posts(sent);
    expect(post?.body).toEqual({
      validFrom: from,
      workSiteId: 'gdl',
      departmentId: 'alm',
      position: 'Gerente',
    });
    expect(post?.headers.get('Idempotency-Key')).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/,
    );
    // The history is read again: the one in force ends the day before, and the new one is still to come.
    const after = screen.getByRole('table', {
      name: 'Adscripciones de Ana López con los días de cada una',
    });
    await waitFor(() => {
      expect(within(after).getAllByRole('row')).toHaveLength(3);
    });
    expect(within(after).getByText(formatLocalDate(addDays(from, -1)))).toBeInTheDocument();
    // The state of the new row needs the work sites, read apart: it says "Cargando…" until they arrive.
    expect(await within(after).findByText('Por empezar')).toBeInTheDocument();
  });

  it('does not send a day that is not after the first day of the adscription in force, nor the same adscription', async () => {
    const user = userEvent.setup();
    const { sent } = renderRecord(CHANGE, hr, { workSites: changeSites });

    const day = await screen.findByLabelText(/^Desde/);
    await user.clear(day);
    await user.type(day, '2024-03-01');
    await user.click(screen.getByRole('button', { name: 'Cambiar adscripción' }));

    await expectFieldError(
      /^Desde/,
      'La adscripción nueva empieza después del 01/03/2024, el primer día de la vigente: el historial no se reescribe.',
    );
    await expectFieldError(
      /^Centro de trabajo/,
      'La adscripción nueva es igual a la vigente: cambia el centro, el área o el puesto.',
    );
    expect(posts(sent)).toHaveLength(0);
  });

  it('shows on their fields the date the API refuses and a work site where the employer does not operate, and the errors of its fields', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      problem(409, 'EffectiveDateConflict'),
      problem(409, 'EmployerNotAtWorkSite'),
      problem(400, 'ValidationFailed', { position: ['El puesto lleva hasta 120 caracteres.'] }),
      problem(403, 'Forbidden'),
    ];
    const { sent } = renderRecord(CHANGE, hr, {
      workSites: changeSites,
      change: () => answers.shift(),
    });

    await user.selectOptions(
      await screen.findByLabelText(/^Centro de trabajo/),
      await screen.findByRole('option', { name: 'Oficina Guadalajara' }),
    );
    const reads = () =>
      sent.filter((request) => request.path === '/api/v1/employees/emp-ana/assignments').length;
    const before = reads();
    await user.click(screen.getByRole('button', { name: 'Cambiar adscripción' }));
    await expectFieldError(
      /^Desde/,
      'Alguien cambió la adscripción mientras tanto, o la fecha queda fuera de la relación laboral.',
    );
    // The history is read again, for the first day the next change goes after.
    await waitFor(() => {
      expect(reads()).toBeGreaterThan(before + 1);
    });

    await user.click(screen.getByRole('button', { name: 'Cambiar adscripción' }));
    await expectFieldError(
      /^Centro de trabajo/,
      'La razón social no opera en ese centro. Agrégala al centro o elige otro.',
    );

    await user.click(screen.getByRole('button', { name: 'Cambiar adscripción' }));
    await expectFieldError(/^Puesto/, 'El puesto lleva hasta 120 caracteres.');

    await user.click(screen.getByRole('button', { name: 'Cambiar adscripción' }));
    expect(await screen.findByRole('heading', { name: 'Fuera de tu alcance' })).toBeVisible();
  });

  it('says whether each adscription is in force on today in the zone of its work site, as the API decides the adscription of today', async () => {
    // 05:30 UTC of 6-dic is still 5-dic in Monterrey (UTC-6), where the work site is, whatever the zone of the browser.
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-06T05:30:00Z'));
    try {
      renderRecord(WORK, hr, {
        assignments: [
          { ...ASSIGNMENT, validTo: '2026-12-06' },
          { ...ASSIGNMENT, id: 'asg-nueva', position: 'Gerente', validFrom: '2026-12-06' },
        ],
      });
      const history = await screen.findByRole('table', {
        name: 'Adscripciones de Ana López con los días de cada una',
      });
      await waitFor(() => {
        expect(within(history).queryByText('Cargando…')).not.toBeInTheDocument();
      });
      const rows = within(history).getAllByRole('row').slice(1);
      expect(rows.map((row) => within(row).getAllByRole('cell').at(-1)?.textContent)).toEqual([
        'Vigente',
        'Por empezar',
      ]);
    } finally {
      vi.useRealTimers();
    }
  });

  it('keeps what the person wrote and the refused day on its field when the history another person changed mounts the form again', async () => {
    const user = userEvent.setup();
    const later = addDays(serverToday(), 5);
    const { sent } = renderRecord(CHANGE, hr, {
      workSites: changeSites,
      change: (_draft, history) => {
        // Another person scheduled a change meanwhile: the open adscription is now another one.
        const open = history.findIndex((item) => item.validTo === null);
        const opened = history[open];
        if (opened?.id === 'asg-ana') {
          history[open] = { ...opened, validTo: later };
          history.push({ ...opened, id: 'asg-otra', validFrom: later, validTo: null });
        }

        return problem(409, 'EffectiveDateConflict');
      },
    });

    const site = await screen.findByLabelText(/^Centro de trabajo/);
    await user.selectOptions(
      site,
      await screen.findByRole('option', { name: 'Oficina Guadalajara' }),
    );
    await user.clear(screen.getByLabelText(/^Puesto/));
    await user.type(screen.getByLabelText(/^Puesto/), 'Gerente');
    await user.click(screen.getByRole('button', { name: 'Cambiar adscripción' }));

    await waitFor(() => {
      expect(
        sent.filter((request) => request.path === '/api/v1/employees/emp-ana/assignments').length,
      ).toBeGreaterThan(2);
    });
    await expectFieldError(
      /^Desde/,
      'Alguien cambió la adscripción mientras tanto, o la fecha queda fuera de la relación laboral.',
    );
    expect(screen.getByLabelText(/^Centro de trabajo/)).toHaveValue('gdl');
    expect(screen.getByLabelText(/^Puesto/)).toHaveValue('Gerente');
  });

  it('leaves the work site that became inactive while the form was open, says so, and sends the one chosen next', async () => {
    const user = userEvent.setup();
    let inactive = false;
    const { sent } = renderRecord(CHANGE, hr, {
      workSites: () =>
        inactive
          ? changeSites().map((item) =>
              item.id === 'gdl' ? { ...item, status: 'Inactive' } : item,
            )
          : changeSites(),
      change: (draft) => {
        if (draft.workSiteId !== 'gdl') {
          return undefined;
        }

        inactive = true;
        return problem(409, 'ReferenceInactive');
      },
    });

    const site = await screen.findByLabelText(/^Centro de trabajo/);
    await user.selectOptions(
      site,
      await screen.findByRole('option', { name: 'Oficina Guadalajara' }),
    );
    await user.click(screen.getByRole('button', { name: 'Cambiar adscripción' }));
    expect(
      await screen.findByText(
        'El centro o el área se desactivaron mientras llenabas el formulario. Elige otros.',
      ),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(site).toHaveValue('');
    });
    await expectFieldError(/^Centro de trabajo/, 'El centro que elegiste ya no se ofrece');

    await user.clear(screen.getByLabelText(/^Puesto/));
    await user.type(screen.getByLabelText(/^Puesto/), 'Gerente');
    await user.selectOptions(site, 'Planta Monterrey');
    await user.click(screen.getByRole('button', { name: 'Cambiar adscripción' }));
    await waitFor(() => {
      expect(posts(sent)).toHaveLength(2);
    });
    expect(
      posts(sent).map((request) => (request.body as AssignmentChangeDraft).workSiteId),
    ).toEqual(['gdl', 'mty']);
  });

  it('offers no change to a worker who is no longer active, and the auditor has no access to it', async () => {
    renderRecord(WORK, hr, {
      employee: ana({
        status: 'Terminated',
        employment: { ...EMPLOYMENT, terminationDate: '2026-11-15' },
      }),
    });
    await screen.findByText('Número 0042 · Baja');
    expect(screen.queryByRole('link', { name: 'Cambiar adscripción' })).not.toBeInTheDocument();
  });

  it('offers no change to a worker whose termination is on its way, whose adscription the termination already closed', async () => {
    const last = addDays(serverToday(), 10);
    renderRecord(WORK, hr, {
      employee: ana({ employment: { ...EMPLOYMENT, terminationDate: last } }),
      assignments: [{ ...ASSIGNMENT, validTo: addDays(last, 1) }],
    });
    const history = await screen.findByRole('table', {
      name: 'Adscripciones de Ana López con los días de cada una',
    });
    await waitFor(() => {
      expect(within(history).getAllByRole('row')).toHaveLength(2);
    });
    expect(screen.queryByRole('link', { name: 'Cambiar adscripción' })).not.toBeInTheDocument();
  });

  it('says that a worker no longer active has no adscription to change when its form is opened', async () => {
    const { sent } = renderRecord(CHANGE, hr, {
      employee: ana({
        status: 'Terminated',
        employment: { ...EMPLOYMENT, terminationDate: '2026-11-15' },
      }),
    });
    expect(
      await screen.findByText('Este trabajador no tiene una adscripción vigente que cambiar.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cambiar adscripción' })).not.toBeInTheDocument();
    expect(posts(sent)).toHaveLength(0);
  });

  it('the auditor sees no access to the change, without reading the worker', async () => {
    const { sent } = renderRecord(CHANGE, auditor);
    expect(await screen.findByText(/No tienes acceso/)).toBeInTheDocument();
    expect(sent.some((request) => request.path.startsWith('/api/v1/employees'))).toBe(false);
  });
});

const MOVES = '/personas/emp-ana/movimientos';
const TERMINATE = '/personas/emp-ana/movimientos/baja';

const terminations = (sent: Sent[]) =>
  sent.filter(
    (request) =>
      request.method === 'POST' && request.path === '/api/v1/employees/emp-ana/terminate',
  );

describe('UX-078, the termination of a worker (RF-ADM-015)', () => {
  it('registers the termination from "Movimientos" with its last day and reason, says what follows with its days, and shows it', async () => {
    const user = userEvent.setup();
    const last = addDays(serverToday(), -20);
    const { sent, router } = renderRecord(MOVES, hr);

    expect(await screen.findByRole('link', { name: 'Movimientos' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    await user.click(screen.getByRole('link', { name: 'Dar de baja' }));
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Dar de baja a Ana López' }),
    ).toBeInTheDocument();
    const consequences = screen.getByRole('region', { name: 'Qué pasa con la baja' });
    expect(consequences).toHaveTextContent(
      'Elige el último día laborado para ver qué pasa y desde cuándo.',
    );

    await user.type(screen.getByLabelText(/^Último día laborado/), last);
    await user.selectOptions(screen.getByLabelText(/^Motivo/), 'Renuncia');
    expect(
      within(consequences)
        .getAllByRole('listitem')
        .map((item) => item.textContent),
    ).toEqual([
      `Desde el ${formatLocalDate(addDays(last, 1))} ya no puede marcar: no tiene relación laboral vigente.`,
      `Su adscripción, sus equipos, sus grupos de políticas y su jefe directo terminan el ${formatLocalDate(last)}.`,
      'Si tenía programado entrar a un equipo o a un grupo de políticas después de ese día, esa entrada se descarta: nunca aplicó.',
      `Quienes lo tienen como jefe directo se quedan sin jefe desde el ${formatLocalDate(addDays(last, 1))}: asígnales otro en Jefes.`,
      'Sus datos, sus marcajes y el historial de lo que ya aplicó se conservan.',
      'Una baja registrada no se mueve ni se repite: revisa el día y el motivo antes de darla.',
    ]);
    await user.click(screen.getByRole('button', { name: 'Dar de baja' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Se registró la baja: su último día laborado es el ${formatLocalDate(last)}.`,
    );
    expect(router.state.location.pathname).toBe(MOVES);
    const [post] = terminations(sent);
    expect(post?.body).toEqual({ terminationDate: last, reasonCode: 'Resignation' });
    expect(post?.headers.get('Idempotency-Key')).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/,
    );
    // The record is read again: the worker is terminated, with the day and the reason, and nothing more to terminate.
    expect(await screen.findByText('Número 0042 · Baja')).toBeInTheDocument();
    expect(screen.getByText(formatLocalDate(last))).toBeInTheDocument();
    expect(screen.getByText('Renuncia')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Dar de baja' })).not.toBeInTheDocument();
  });

  it('programs a termination on a day still to come: the worker stays active and "Movimientos" says so', async () => {
    const user = userEvent.setup();
    const last = addDays(serverToday(), 10);
    renderRecord(TERMINATE, hr);

    await user.type(await screen.findByLabelText(/^Último día laborado/), last);
    await user.selectOptions(
      screen.getByLabelText(/^Motivo/),
      'Fin de contrato por tiempo u obra determinados',
    );
    await user.click(screen.getByRole('button', { name: 'Dar de baja' }));

    expect(await screen.findByRole('status')).toHaveTextContent(formatLocalDate(last));
    expect(await screen.findByText('Último día laborado (baja programada)')).toBeInTheDocument();
    expect(screen.getByText('Número 0042 · Vigente')).toBeInTheDocument();
  });

  it('does not send a day before the start of the adscription without end, nor a termination without reason', async () => {
    const user = userEvent.setup();
    const { sent } = renderRecord(TERMINATE, hr, {
      assignments: [
        { ...ASSIGNMENT, validTo: '2025-06-01' },
        { ...ASSIGNMENT, id: 'asg-2', position: 'Gerente', validFrom: '2025-06-01' },
      ],
    });

    await user.type(await screen.findByLabelText(/^Último día laborado/), '2025-05-31');
    await user.click(screen.getByRole('button', { name: 'Dar de baja' }));

    await expectFieldError(
      /^Último día laborado/,
      'La baja va el 01/06/2025 o después: el ingreso o el inicio de la adscripción vigente.',
    );
    await expectFieldError(/^Motivo/, 'Elige el motivo de la baja.');
    expect(screen.getByRole('region', { name: 'Qué pasa con la baja' })).toHaveTextContent(
      'Elige el último día laborado',
    );
    expect(terminations(sent)).toHaveLength(0);
  });

  it('shows on its field a day the API refuses, says that the managers are busy or that someone registered it meanwhile, and the errors of its fields', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      problem(409, 'EffectiveDateConflict'),
      problem(409, 'ManagerTreeBusy'),
      problem(400, 'ValidationFailed', { reasonCode: ['El motivo de la baja es uno de: …'] }),
      problem(409, 'InvalidStateTransition'),
      problem(403, 'Forbidden'),
    ];
    const { sent } = renderRecord(TERMINATE, hr, { terminate: () => answers.shift() });
    const reads = () =>
      sent.filter((request) => request.path === '/api/v1/employees/emp-ana/assignments').length;

    await user.type(await screen.findByLabelText(/^Último día laborado/), '2026-11-15');
    await user.selectOptions(screen.getByLabelText(/^Motivo/), 'Renuncia');
    const before = reads();
    await user.click(screen.getByRole('button', { name: 'Dar de baja' }));
    await expectFieldError(/^Último día laborado/, 'La adscripción cambió mientras tanto');
    // The adscriptions are read again, for the first day a termination may go on.
    await waitFor(() => {
      expect(reads()).toBeGreaterThan(before);
    });

    await user.click(screen.getByRole('button', { name: 'Dar de baja' }));
    expect(
      await screen.findByText(
        'Otro cambio de jefes está en curso. Intenta de nuevo en unos segundos.',
      ),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Dar de baja' }));
    await expectFieldError(/^Motivo/, 'El motivo de la baja es uno de: …');

    await user.click(screen.getByRole('button', { name: 'Dar de baja' }));
    expect(
      await screen.findByText(
        'Alguien registró la baja de este trabajador mientras llenabas el formulario. Vuelve a Movimientos para verla.',
      ),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Dar de baja' }));
    expect(await screen.findByRole('heading', { name: 'Fuera de tu alcance' })).toBeVisible();
    expect(terminations(sent)).toHaveLength(5);
  });

  it('shows the last day and the reason of a worker already terminated, offers no termination, and its page says so', async () => {
    const terminated = ana({
      status: 'Terminated',
      employment: {
        ...EMPLOYMENT,
        terminationDate: '2026-11-15',
        terminationReasonCode: 'Dismissal',
      },
      assignment: null,
    });
    const { sent, router } = renderRecord(MOVES, hr, { employee: terminated });

    expect(await screen.findByText('Despido')).toBeInTheDocument();
    expect(screen.getByText('Último día laborado')).toBeInTheDocument();
    expect(screen.getByText('15/11/2026')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Dar de baja' })).not.toBeInTheDocument();

    await router.navigate(TERMINATE);
    expect(
      await screen.findByText(
        'Este trabajador ya tiene baja: su último día laborado es el 15/11/2026.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Dar de baja' })).not.toBeInTheDocument();
    expect(terminations(sent)).toHaveLength(0);
  });

  it('says that a relation closed by a transfer ended for that reason', async () => {
    renderRecord(MOVES, hr, {
      employee: ana({
        employment: {
          ...EMPLOYMENT,
          terminationDate: '2026-11-30',
          terminationReasonCode: 'EmployerTransfer',
        },
      }),
    });
    expect(await screen.findByText('Transferencia a otra razón social')).toBeInTheDocument();
  });

  it('the auditor sees no access to the termination, without reading the worker', async () => {
    const { sent } = renderRecord(TERMINATE, auditor);
    expect(await screen.findByText(/No tienes acceso/)).toBeInTheDocument();
    expect(sent.some((request) => request.path.startsWith('/api/v1/employees'))).toBe(false);
  });
});

const norte: EmployerView = {
  ...andina,
  id: 'norte',
  legalName: 'Distribuidora Norte',
  rfc: 'DNO020202CD2',
  etag: '"etag-norte"',
};

/** The employers of a move: the current one, another active one and an inactive one. */
const moveEmployers = () => [
  andina,
  norte,
  { ...andina, id: 'vieja', legalName: 'Textiles Viejos', status: 'Inactive' as const },
];

/** The work sites of a move: one of each employer and one shared by both. */
const moveSites = () => [
  monterrey,
  { ...monterrey, id: 'nte', name: 'Planta Norte', employerIds: ['norte'] },
  { ...monterrey, id: 'ambas', name: 'Centro compartido', employerIds: ['andina', 'norte'] },
];

const TRANSFER = '/personas/emp-ana/movimientos/transferencia';
const REHIRE = '/personas/emp-ana/movimientos/reingreso';
const KEY = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

const movesSent = (sent: Sent[], move: 'transfer' | 'rehire') =>
  sent.filter(
    (request) => request.method === 'POST' && request.path === `/api/v1/employees/emp-ana/${move}`,
  );

const optionsOf = (control: HTMLElement) =>
  within(control)
    .getAllByRole('option')
    .map((option) => option.textContent);

/** A worker whose relation ended on the day given, with the adscription it closed. */
const endedOn = (last: string) => ({
  employee: ana({
    status: last < serverToday() ? ('Terminated' as const) : ('Active' as const),
    employment: { ...EMPLOYMENT, terminationDate: last, terminationReasonCode: 'Resignation' },
    assignment: last < serverToday() ? null : ASSIGNMENT,
  }),
  assignments: [{ ...ASSIGNMENT, validTo: addDays(last, 1) }],
});

/** Waits until the group of the seniority carries the message as part of its description. */
async function expectSeniorityError(message: string) {
  await waitFor(() => {
    expect(screen.getByRole('group', { name: 'Antigüedad' })).toHaveAccessibleDescription(
      expect.stringContaining(message),
    );
  });
}

/** Fills a transfer to Distribuidora Norte at Planta Norte, keeping the seniority or not. */
async function fillTransfer(user: ReturnType<typeof userEvent.setup>, keep: boolean) {
  await user.selectOptions(
    await screen.findByLabelText(/^Razón social nueva/),
    'Distribuidora Norte',
  );
  await user.selectOptions(screen.getByLabelText(/^Centro de trabajo/), 'Planta Norte');
  await user.click(
    screen.getByLabelText(
      keep
        ? 'Conserva la antigüedad de la relación actual'
        : 'Empieza su antigüedad en la fecha efectiva',
    ),
  );
}

describe('UX-078, the transfer of a worker to another employer (RF-ADM-015)', () => {
  it('transfers the worker from "Movimientos" from a day, with the decision of HR on the seniority and its key, and shows it', async () => {
    const user = userEvent.setup();
    const today = serverToday();
    const { sent, router } = renderRecord(MOVES, hr, {
      employers: moveEmployers,
      workSites: moveSites,
    });

    await user.click(await screen.findByRole('link', { name: 'Transferir a otra razón social' }));
    expect(
      await screen.findByRole('heading', {
        level: 1,
        name: 'Transferir a Ana López a otra razón social',
      }),
    ).toBeInTheDocument();
    expect(await screen.findByText(/^Hoy trabaja para Comercial Andina\./)).toBeInTheDocument();
    // Only another active employer: to the same one it is a change of adscription.
    const employer = screen.getByLabelText(/^Razón social nueva/);
    expect(optionsOf(employer)).toEqual(['Elige una razón social', 'Distribuidora Norte']);
    const site = screen.getByLabelText(/^Centro de trabajo/);
    expect(site).toBeDisabled();
    expect(screen.getByLabelText(/^Fecha efectiva/)).toHaveValue(today);
    expect(screen.getByLabelText(/^Número de empleado/)).toHaveValue('0042');

    await user.selectOptions(employer, 'Distribuidora Norte');
    expect(optionsOf(site)).toEqual(['Elige un centro', 'Centro compartido', 'Planta Norte']);
    await user.selectOptions(site, 'Planta Norte');
    await user.click(screen.getByRole('button', { name: 'Transferir' }));
    // HR decides the seniority: the form does not assume it.
    await expectSeniorityError('Elige si conserva la antigüedad.');
    expect(movesSent(sent, 'transfer')).toHaveLength(0);

    await user.click(screen.getByLabelText('Conserva la antigüedad de la relación actual'));
    await user.click(screen.getByRole('button', { name: 'Transferir' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Se registró la transferencia desde el ${formatLocalDate(today)}.`,
    );
    expect(router.state.location.pathname).toBe(MOVES);
    const [post] = movesSent(sent, 'transfer');
    expect(post?.body).toEqual({
      effectiveDate: today,
      employerId: 'norte',
      employeeNumber: '0042',
      keepSeniority: true,
      payPeriodFrequency: 'Biweekly14',
      isTrustedPosition: true,
      assignment: { workSiteId: 'nte', departmentId: 'alm', position: 'Supervisora' },
    });
    expect(post?.headers.get('Idempotency-Key')).toMatch(KEY);
    // The record is read again: the new relation is in force, so it can be terminated or transferred again.
    expect(await screen.findByRole('link', { name: 'Dar de baja' })).toBeInTheDocument();
  });

  it('does not send a transfer on the first day of the adscription in force, nor without employer, work site or seniority', async () => {
    const user = userEvent.setup();
    const { sent } = renderRecord(TRANSFER, hr, {
      employers: moveEmployers,
      workSites: moveSites,
      assignments: [
        { ...ASSIGNMENT, validTo: '2025-06-01' },
        { ...ASSIGNMENT, id: 'asg-2', validFrom: '2025-06-01' },
      ],
    });

    const day = await screen.findByLabelText(/^Fecha efectiva/);
    expect(day).toHaveAccessibleDescription(expect.stringContaining('Después del 01/06/2025'));
    await user.clear(day);
    await user.type(day, '2025-06-01');
    await user.click(screen.getByRole('button', { name: 'Transferir' }));

    await expectFieldError(
      /^Fecha efectiva/,
      'La transferencia va después del 01/06/2025, el primer día de la adscripción vigente',
    );
    await expectFieldError(/^Razón social nueva/, 'Elige la razón social.');
    await expectFieldError(/^Centro de trabajo/, 'Elige el centro de trabajo.');
    await expectSeniorityError('Elige si conserva la antigüedad.');
    expect(movesSent(sent, 'transfer')).toHaveLength(0);
  });

  it('shows on its field what the API refuses, reads the adscriptions again after a conflict of the day, and says that someone terminated the worker meanwhile', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      problem(409, 'DuplicateEmployeeNumber'),
      problem(409, 'EmployerNotAtWorkSite'),
      problem(409, 'EffectiveDateConflict'),
      problem(400, 'ValidationFailed', { keepSeniority: ['Di si conserva la antigüedad.'] }),
      problem(409, 'InvalidStateTransition'),
    ];
    const { sent } = renderRecord(TRANSFER, hr, {
      employers: moveEmployers,
      workSites: moveSites,
      transfer: () => answers.shift(),
    });
    const reads = () =>
      sent.filter((request) => request.path === '/api/v1/employees/emp-ana/assignments').length;

    await fillTransfer(user, false);
    const submit = screen.getByRole('button', { name: 'Transferir' });
    await user.click(submit);
    await expectFieldError(
      /^Número de empleado/,
      'Ya hay un trabajador con ese número en esta razón social.',
    );

    await user.click(submit);
    await expectFieldError(/^Centro de trabajo/, 'La razón social no opera en ese centro.');

    const before = reads();
    await user.click(submit);
    await expectFieldError(/^Fecha efectiva/, 'La adscripción cambió mientras tanto');
    await waitFor(() => {
      expect(reads()).toBeGreaterThan(before);
    });

    await user.click(submit);
    await expectSeniorityError('Di si conserva la antigüedad.');

    await user.click(submit);
    expect(
      await screen.findByText(
        'Alguien registró la baja de este trabajador mientras llenabas el formulario: ya no se puede transferir. Vuelve a Movimientos para verla.',
      ),
    ).toBeInTheDocument();
    const [first] = movesSent(sent, 'transfer');
    expect(first?.body).toMatchObject({ employerId: 'norte', keepSeniority: false });
    expect(movesSent(sent, 'transfer')).toHaveLength(5);
  });

  it('refuses a worker whose relation ended, and "Movimientos" offers no transfer', async () => {
    const { router } = renderRecord(TRANSFER, hr, endedOn('2026-11-15'));
    expect(
      await screen.findByText(
        'La relación laboral de este trabajador ya terminó o tiene baja programada: un regreso es un reingreso, no una transferencia.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Transferir' })).not.toBeInTheDocument();
    await router.navigate(MOVES);
    expect(await screen.findByText('Renuncia')).toBeInTheDocument();
    expect(
      screen.queryByRole('link', { name: 'Transferir a otra razón social' }),
    ).not.toBeInTheDocument();
  });

  it('says that there is no other active employer to transfer the worker to', async () => {
    renderRecord(TRANSFER, hr);
    expect(
      await screen.findByText(/^No hay otra razón social activa a la cual transferirlo\./),
    ).toBeInTheDocument();
  });
});

describe('UX-078, the rehire of a worker (RF-ADM-015)', () => {
  it('rehires a terminated worker from "Movimientos" with the relation and the place of before as defaults, with its key, and shows it', async () => {
    const user = userEvent.setup();
    const today = serverToday();
    const last = addDays(today, -20);
    const { sent, router } = renderRecord(MOVES, hr, {
      ...endedOn(last),
      employers: moveEmployers,
      workSites: moveSites,
    });

    expect(await screen.findByText('Renuncia')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Dar de baja' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Registrar reingreso' }));
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Reingreso de Ana López' }),
    ).toBeInTheDocument();
    expect(
      await screen.findByText(
        new RegExp(`^Su último día laborado fue el ${formatLocalDate(last)}\\.`),
      ),
    ).toBeInTheDocument();
    const employer = screen.getByLabelText(/^Razón social/);
    expect(optionsOf(employer)).toEqual([
      'Elige una razón social',
      'Comercial Andina',
      'Distribuidora Norte',
    ]);
    expect(employer).toHaveValue('andina');
    expect(screen.getByLabelText(/^Centro de trabajo/)).toHaveValue('mty');
    expect(screen.getByLabelText(/^Área/)).toHaveValue('alm');
    expect(screen.getByLabelText(/^Puesto/)).toHaveValue('Supervisora');
    expect(screen.getByLabelText(/^Número de empleado/)).toHaveValue('0042');
    expect(screen.getByLabelText(/^Fecha de reingreso/)).toHaveValue(today);
    expect(screen.getByLabelText(/^Antigüedad reconocida/)).toHaveValue('');
    expect(screen.queryByRole('group', { name: 'Antigüedad' })).not.toBeInTheDocument();

    await user.type(screen.getByLabelText(/^Antigüedad reconocida/), '2023-03-01');
    await user.click(screen.getByRole('button', { name: 'Registrar reingreso' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      `Se registró el reingreso desde el ${formatLocalDate(today)}.`,
    );
    expect(router.state.location.pathname).toBe(MOVES);
    const [post] = movesSent(sent, 'rehire');
    expect(post?.body).toEqual({
      employment: {
        employerId: 'andina',
        employeeNumber: '0042',
        hireDate: today,
        seniorityDate: '2023-03-01',
        isTrustedPosition: true,
        payPeriodFrequency: 'Biweekly14',
      },
      assignment: { workSiteId: 'mty', departmentId: 'alm', position: 'Supervisora' },
    });
    expect(post?.headers.get('Idempotency-Key')).toMatch(KEY);
    expect(await screen.findByText('Número 0042 · Vigente')).toBeInTheDocument();
  });

  it('does not send a rehire on the last day worked, nor a seniority that starts after it', async () => {
    const user = userEvent.setup();
    const { sent } = renderRecord(REHIRE, hr, endedOn('2026-11-15'));

    const day = await screen.findByLabelText(/^Fecha de reingreso/);
    await user.clear(day);
    await user.type(day, '2026-11-15');
    await user.click(screen.getByRole('button', { name: 'Registrar reingreso' }));
    await expectFieldError(
      /^Fecha de reingreso/,
      'El reingreso va después del 15/11/2026, el último día laborado.',
    );

    await user.clear(day);
    await user.type(day, '2026-11-20');
    await user.type(screen.getByLabelText(/^Antigüedad reconocida/), '2026-11-21');
    await user.click(screen.getByRole('button', { name: 'Registrar reingreso' }));
    await expectFieldError(
      /^Antigüedad reconocida/,
      'La antigüedad reconocida no empieza después del ingreso.',
    );
    expect(movesSent(sent, 'rehire')).toHaveLength(0);
  });

  it('shows on its field what the API refuses, reads the choices again when one was deactivated, and says that the worker has a relation again', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      problem(409, 'EffectiveDateConflict'),
      problem(400, 'ValidationFailed', {
        'employment.employeeNumber': ['El número de empleado no es válido.'],
        'assignment.position': ['El puesto es demasiado largo.'],
      }),
      problem(409, 'ReferenceInactive'),
      problem(409, 'InvalidStateTransition'),
    ];
    const { sent } = renderRecord(REHIRE, hr, {
      ...endedOn('2026-11-15'),
      rehire: () => answers.shift(),
    });
    const listReads = () =>
      sent.filter((request) => request.path === '/api/v1/employers' && request.method === 'GET')
        .length;

    const submit = await screen.findByRole('button', { name: 'Registrar reingreso' });
    await user.click(submit);
    await expectFieldError(/^Fecha de reingreso/, 'La baja cambió mientras tanto');

    await user.click(submit);
    await expectFieldError(/^Número de empleado/, 'El número de empleado no es válido.');
    await expectFieldError(/^Puesto/, 'El puesto es demasiado largo.');

    const before = listReads();
    await user.click(submit);
    expect(
      await screen.findByText(
        'La razón social, el centro o el área se desactivaron mientras llenabas el formulario. Elige otros.',
      ),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(listReads()).toBeGreaterThan(before);
    });

    await user.click(submit);
    expect(
      await screen.findByText(/^Alguien registró otro movimiento de este trabajador/),
    ).toBeInTheDocument();
    expect(movesSent(sent, 'rehire')).toHaveLength(4);
  });

  it('PRV_001_says_that_no_rehire_is_registered_until_the_data_processing_agreement_is_accepted', async () => {
    const user = userEvent.setup();
    const { sent } = renderRecord(REHIRE, hr, {
      ...endedOn('2026-11-15'),
      rehire: () => problem(409, 'DpaNotAccepted'),
    });

    await user.click(await screen.findByRole('button', { name: 'Registrar reingreso' }));

    const notice = await screen.findByRole('alert', {
      name: 'Falta aceptar el contrato de encargo',
    });
    expect(notice).toHaveTextContent(/No se guardó nada\./);
    expect(movesSent(sent, 'rehire')).toHaveLength(1);
  });

  it('refuses a worker whose relation is in force, and offers the rehire after a programmed termination', async () => {
    const { router } = renderRecord(REHIRE, hr);
    expect(
      await screen.findByText(
        /^Este trabajador tiene una relación laboral vigente: un reingreso sigue a una baja\./,
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Registrar reingreso' })).not.toBeInTheDocument();
    await router.navigate(MOVES);
    expect(
      await screen.findByRole('link', { name: 'Transferir a otra razón social' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Registrar reingreso' })).not.toBeInTheDocument();
  });

  it('offers the rehire of a worker whose termination is programmed for a day still to come', async () => {
    renderRecord(MOVES, hr, endedOn(addDays(serverToday(), 10)));
    expect(await screen.findByText('Último día laborado (baja programada)')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Registrar reingreso' })).toHaveAttribute(
      'href',
      REHIRE,
    );
  });

  it.each([
    ['Active', 'Último día laborado (baja programada)'],
    ['Terminated', 'Último día laborado'],
  ] as const)(
    'with the API saying %s, the last day reads "%s", whatever the day of the browser',
    async (status, label) => {
      // 05:30 UTC of 6-dic: the browser (UTC) is on 6-dic, and Monterrey (UTC-6), where the work site is, still on 5-dic, the last day. The API decides
      // whether the worker is still active with the day of the work site; the tab follows it.
      vi.useFakeTimers({ toFake: ['Date'] });
      vi.setSystemTime(new Date('2026-12-06T05:30:00Z'));
      try {
        renderRecord(MOVES, hr, {
          employee: ana({
            status,
            employment: {
              ...EMPLOYMENT,
              terminationDate: '2026-12-05',
              terminationReasonCode: 'Resignation',
            },
            assignment: status === 'Active' ? ASSIGNMENT : null,
          }),
          assignments: [{ ...ASSIGNMENT, validTo: '2026-12-06' }],
        });
        expect(await screen.findByText(label)).toBeInTheDocument();
        expect(screen.getByText(formatLocalDate('2026-12-05'))).toBeInTheDocument();
      } finally {
        vi.useRealTimers();
      }
    },
  );

  it('the auditor sees no access to the transfer nor to the rehire, without reading the worker', async () => {
    const { sent, router } = renderRecord(REHIRE, auditor);
    expect(await screen.findByText(/No tienes acceso/)).toBeInTheDocument();
    await router.navigate(TRANSFER);
    expect(await screen.findByText(/No tienes acceso/)).toBeInTheDocument();
    expect(sent.some((request) => request.path.startsWith('/api/v1/employees'))).toBe(false);
  });
});
