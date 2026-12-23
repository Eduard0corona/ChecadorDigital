import type {
  DepartmentView,
  EmployeeSummary,
  EmployeeView,
  EmployerView,
  InvitationView,
  WorkSiteView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { serverToday } from '../policies/group';
import { isValidCurp, isValidEmployeeNumber, isValidPhone, phoneOf } from './person';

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

const employer = (id: string, legalName: string, status = 'Active'): EmployerView => ({
  id,
  legalName,
  rfc: 'ACM010101AB1',
  personType: 'Moral',
  taxRegime: '601',
  fiscalAddress: address,
  legalRepresentativeName: null,
  companySizeBand: null,
  scianCode: null,
  jurisdiction: 'Federal',
  registrationMandatoryFrom: null,
  status,
  etag: `"etag-${id}"`,
});

const site = (
  id: string,
  name: string,
  employerIds: string[],
  status = 'Active',
): WorkSiteView => ({
  id,
  code: id.toUpperCase(),
  name,
  kind: 'Office',
  address,
  municipalityCode: null,
  latitude: null,
  longitude: null,
  timeZone: 'America/Monterrey',
  employerIds,
  status,
  etag: `"etag-${id}"`,
});

const department = (
  id: string,
  name: string,
  parentId: string | null = null,
  status = 'Active',
): DepartmentView => ({ id, code: id.toUpperCase(), name, parentId, status, etag: `"etag-${id}"` });

const employers = [
  employer('andina', 'Comercial Andina'),
  employer('norte', 'Servicios del Norte'),
  employer('vieja', 'Razón Antigua', 'Inactive'),
];
const sites = [
  site('mty', 'Planta Monterrey', ['andina']),
  site('gdl', 'Oficina Guadalajara', ['andina', 'norte']),
  site('cerrado', 'Bodega cerrada', ['andina'], 'Inactive'),
];
const departments = [
  department('ops', 'Operaciones'),
  department('alm', 'Almacén', 'ops'),
  department('old', 'Área cerrada', null, 'Inactive'),
];

const summary = (
  id: string,
  displayName: string,
  overrides: Partial<EmployeeSummary> = {},
): EmployeeSummary => ({
  id,
  displayName,
  givenNames: displayName.split(' ')[0] ?? '',
  familyName: displayName.split(' ')[1] ?? '',
  secondFamilyName: null,
  employeeNumber: null,
  employerId: 'andina',
  workSiteId: 'mty',
  departmentId: null,
  position: null,
  usesKioskOnly: false,
  status: 'Active',
  invitation: null,
  ...overrides,
});

const people = () => [
  summary('emp-ana', 'Ana López', {
    employeeNumber: '0042',
    departmentId: 'alm',
    position: 'Supervisora',
  }),
  summary('emp-beto', 'Beto Ruiz', { workSiteId: 'otro', usesKioskOnly: true }),
  summary('emp-carla', 'Carla Díaz', { status: 'Terminated', workSiteId: 'gdl' }),
];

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

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', errors },
});

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/**
 * The app at a path against a fake API of the workers, the employers, the work sites and the departments: the list filters the workers as the API
 * does (the start of a name or a whole number, the status and the work site), a page of `pageSize` at a time; a registration answers the reply of
 * `create` or what the API answers.
 */
function renderPeople(
  path: string | { pathname: string; state: unknown },
  session: ReturnType<typeof tenantSession>,
  options: {
    stored?: EmployeeSummary[];
    pageSize?: number;
    create?: (body: unknown) => Reply | undefined;
    workSites?: () => Reply | undefined;
    print?: (body: unknown) => Reply | Promise<Reply>;
    invitations?: (search: URLSearchParams) => Reply;
  } = {},
) {
  const sent: Sent[] = [];
  const stored = options.stored ?? people();
  const pageSize = options.pageSize ?? 200;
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
    const all = (items: unknown[]) => reply({ status: 200, body: { items, nextCursor: null } });

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/employers' && method === 'GET') {
      return all(employers);
    }

    if (parsed.pathname === '/api/v1/work-sites' && method === 'GET') {
      const answer = options.workSites?.();
      return answer === undefined ? all(sites) : reply(answer);
    }

    if (parsed.pathname === '/api/v1/departments' && method === 'GET') {
      return all(departments);
    }

    if (parsed.pathname === '/api/v1/employees' && method === 'GET') {
      const search = parsed.searchParams.get('search');
      const status = parsed.searchParams.get('status');
      const workSiteId = parsed.searchParams.get('workSiteId');
      const matches = stored.filter(
        (item) =>
          (search === null ||
            item.displayName.split(' ').some((part) => part.startsWith(search)) ||
            item.employeeNumber === search) &&
          (status === null || item.status === status) &&
          (workSiteId === null || item.workSiteId === workSiteId),
      );
      const start = Number(parsed.searchParams.get('cursor') ?? '0');
      const end = start + pageSize;
      return reply({
        status: 200,
        body: {
          items: matches.slice(start, end),
          nextCursor: end < matches.length ? String(end) : null,
        },
      });
    }

    if (parsed.pathname === '/api/v1/employees' && method === 'POST') {
      const answer = options.create?.(body);
      if (answer !== undefined) {
        return reply(answer);
      }

      const draft = body as {
        person: { givenNames: string; familyName: string; usesKioskOnly: boolean };
      };
      const saved = {
        id: 'emp-nuevo',
        displayName: `${draft.person.givenNames} ${draft.person.familyName}`,
        usesKioskOnly: draft.person.usesKioskOnly,
        etag: '"etag-1"',
      } as unknown as EmployeeView;
      return reply({ status: 201, body: saved });
    }

    if (parsed.pathname === '/api/v1/invitations' && method === 'GET') {
      return options.invitations === undefined
        ? all([])
        : reply(options.invitations(parsed.searchParams));
    }

    if (parsed.pathname === '/api/v1/invitations/print' && method === 'POST') {
      return Promise.resolve(options.print?.(body) ?? problem(404, 'NotFound')).then(reply);
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const cells = (row: HTMLElement) =>
  within(row)
    .getAllByRole('cell')
    .map((cell) => cell.textContent);

/** Waits until the control named by the label carries the message as part of its description: the error of its field. */
async function expectFieldError(label: RegExp, message: string) {
  await waitFor(() => {
    expect(screen.getByLabelText(label)).toHaveAccessibleDescription(
      expect.stringContaining(message),
    );
  });
}

const PEOPLE = '/personas';
const NEW = '/personas/nuevo';

/** Fills the fields every new worker needs, with email so the kiosk is not asked. */
async function fillRequired(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText(/^Nombre o nombres/), 'Diana');
  await user.type(screen.getByLabelText(/^Primer apellido/), 'Soto');
  await user.selectOptions(
    await screen.findByLabelText(/^Razón social/),
    await screen.findByRole('option', { name: 'Comercial Andina' }),
  );
  await user.type(screen.getByLabelText(/^Número de empleado/), 'a-77');
  await user.selectOptions(screen.getByLabelText(/^Centro de trabajo/), 'Planta Monterrey');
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

describe('UX-077, the workers', () => {
  it('RF_ADM_006_lists_the_current_workers_with_their_number_work_site_department_position_and_how_they_mark', async () => {
    const { sent } = renderPeople(PEOPLE, hr);

    await waitFor(() => {
      expect(cells(screen.getByRole('row', { name: /Ana López/ }))).toEqual([
        '',
        '0042',
        'Ana López',
        'Planta Monterrey',
        'Almacén',
        'Supervisora',
        'App y kiosco',
        'Vigente',
        'Sin invitar',
        'Invitar',
      ]);
    });
    // A work site no longer listed is said in words, never with its identifier; a worker without a number, department or position says so.
    expect(cells(screen.getByRole('row', { name: /Beto Ruiz/ }))).toEqual([
      'No aplica',
      'Sin dato',
      'Beto Ruiz',
      'Centro no disponible',
      'Sin dato',
      'Sin dato',
      'Solo kiosco',
      'Vigente',
      'Sin cuenta (kiosco)',
      'No aplica',
    ]);
    // The list starts with the current workers.
    expect(screen.queryByRole('row', { name: /Carla Díaz/ })).not.toBeInTheDocument();
    expect(requests(sent, 'GET', '/api/v1/employees')[0]?.search.get('status')).toBe('Active');
    // The list reads only the summaries, never one worker (whose record carries the CURP, the RFC and the NSS).
    expect(sent.some((request) => request.path.startsWith('/api/v1/employees/'))).toBe(false);
    expect(screen.getByRole('link', { name: 'Nuevo trabajador' })).toHaveAttribute('href', NEW);
  });

  it('says that the work sites could not be read instead of calling them unavailable, and reads them again on retry', async () => {
    const user = userEvent.setup();
    let failing = true;
    renderPeople(PEOPLE, hr, {
      workSites: () =>
        failing ? { status: 500, body: { status: 500, code: 'Unexpected' } } : undefined,
    });

    // An error of the server is retried twice (`createQueryClient`) before it shows.
    const alert = await screen.findByRole('alert', {}, { timeout: 5000 });
    expect(
      within(alert).getByRole('heading', { name: 'No se pudieron leer los centros o las áreas' }),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(cells(screen.getByRole('row', { name: /Ana López/ }))[3]).toBe('Sin leer');
    });
    expect(cells(screen.getByRole('row', { name: /Beto Ruiz/ }))[3]).toBe('Sin leer');

    failing = false;
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => {
      expect(cells(screen.getByRole('row', { name: /Ana López/ }))[3]).toBe('Planta Monterrey');
    });
    expect(cells(screen.getByRole('row', { name: /Beto Ruiz/ }))[3]).toBe('Centro no disponible');
    expect(
      screen.queryByRole('heading', { name: 'No se pudieron leer los centros o las áreas' }),
    ).not.toBeInTheDocument();
  });

  it('filters by the start of a name or a whole number, the status and the work site', async () => {
    const user = userEvent.setup();
    const { sent } = renderPeople(PEOPLE, hr);

    await screen.findByRole('row', { name: /Ana López/ });
    await user.selectOptions(screen.getByLabelText('Situación'), 'Todos');
    expect(await screen.findByRole('row', { name: /Carla Díaz/ })).toBeVisible();
    // The column "Cuenta" goes before the invitation by e-mail (part 9e-2).
    expect(cells(screen.getByRole('row', { name: /Carla Díaz/ })).at(-2)).toBe('Baja');
    expect(requests(sent, 'GET', '/api/v1/employees').at(-1)?.search.has('status')).toBe(false);

    await user.selectOptions(screen.getByLabelText('Situación'), 'De baja');
    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /Ana López/ })).not.toBeInTheDocument();
    });
    expect(requests(sent, 'GET', '/api/v1/employees').at(-1)?.search.get('status')).toBe(
      'Terminated',
    );

    await user.selectOptions(screen.getByLabelText('Situación'), 'Vigentes');
    await user.selectOptions(screen.getByLabelText('Centro de trabajo'), 'Planta Monterrey');
    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /Beto Ruiz/ })).not.toBeInTheDocument();
    });
    expect(requests(sent, 'GET', '/api/v1/employees').at(-1)?.search.get('workSiteId')).toBe('mty');

    await user.selectOptions(screen.getByLabelText('Centro de trabajo'), 'Todos los centros');
    await user.type(screen.getByRole('searchbox', { name: 'Buscar' }), '0042');
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/employees').at(-1)?.search.get('search')).toBe('0042');
    });
    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /Beto Ruiz/ })).not.toBeInTheDocument();
    });
    expect(screen.getByRole('row', { name: /Ana López/ })).toBeVisible();
  });

  it('says that nobody matches the filters, and that there are no current workers yet', async () => {
    const user = userEvent.setup();
    renderPeople(PEOPLE, hr, {
      stored: [summary('emp-carla', 'Carla Díaz', { status: 'Terminated' })],
    });

    expect(await screen.findByText('No hay trabajadores vigentes')).toBeVisible();
    await user.type(screen.getByRole('searchbox', { name: 'Buscar' }), 'Zoe');
    expect(await screen.findByText('Nadie coincide')).toBeVisible();
  });

  it('reads the next page when the person asks for it', async () => {
    const user = userEvent.setup();
    const { sent } = renderPeople(PEOPLE, hr, { pageSize: 1 });

    await screen.findByRole('row', { name: /Ana López/ });
    expect(screen.queryByRole('row', { name: /Beto Ruiz/ })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cargar más' }));

    expect(await screen.findByRole('row', { name: /Beto Ruiz/ })).toBeVisible();
    expect(requests(sent, 'GET', '/api/v1/employees').at(-1)?.search.get('cursor')).toBe('1');
  });

  it('never opens the workers nor the form to whoever only reads the structure', async () => {
    const { sent } = renderPeople(PEOPLE, auditor);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(requests(sent, 'GET', '/api/v1/employees')).toEqual([]);
  });

  it('never opens the form of a new worker to whoever only reads the structure', async () => {
    renderPeople(NEW, auditor);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });
});

describe('UX-077, the account of each worker (part 9i-2)', () => {
  it('RF_ADM_008_shows_where_the_account_of_each_worker_stands_and_offers_no_printed_invitation_to_whoever_already_activated', async () => {
    const user = userEvent.setup();
    const sent = (days: number) =>
      new Date(Date.now() - days * 24 * 60 * 60 * 1000 - 60 * 60 * 1000).toISOString();
    const stored = [
      summary('emp-ana', 'Ana López', { invitation: { status: 'Sent', sentAt: sent(1) } }),
      summary('emp-beto', 'Beto Ruiz', { usesKioskOnly: true }),
      summary('emp-carla', 'Carla Díaz', {
        status: 'Terminated',
        invitation: { status: 'Activated', sentAt: sent(40) },
      }),
      summary('emp-dora', 'Dora Paz', { invitation: { status: 'Sent', sentAt: sent(5) } }),
      summary('emp-eli', 'Eli Mora', { invitation: { status: 'Activated', sentAt: sent(9) } }),
      summary('emp-fer', 'Fer Gil', { invitation: { status: 'Expired', sentAt: sent(8) } }),
      summary('emp-gus', 'Gus Ríos'),
      summary('emp-hugo', 'Hugo Sol', { invitation: { status: 'Revoked', sentAt: sent(2) } }),
    ];
    renderPeople(PEOPLE, hr, { stored });

    // The column "Cuenta" goes before the invitation by e-mail (part 9e-2).
    const account = (name: RegExp) => cells(screen.getByRole('row', { name })).at(-2);
    await screen.findByRole('row', { name: /Ana López/ });
    expect(screen.getByRole('columnheader', { name: 'Cuenta' })).toBeInTheDocument();
    expect(account(/Ana López/)).toBe('Invitación enviada');
    expect(account(/Beto Ruiz/)).toBe('Sin cuenta (kiosco)');
    // Late after 3 whole days without activating (RF-ADM-008 CA2), as in the list of invitations.
    expect(account(/Dora Paz/)).toBe('Sin activar, 5 días');
    expect(account(/Eli Mora/)).toBe('Activa');
    expect(account(/Fer Gil/)).toBe('Invitación vencida');
    expect(account(/Gus Ríos/)).toBe('Sin invitar');
    expect(account(/Hugo Sol/)).toBe('Invitación cancelada');

    // Who already activated needs no invitation: nothing to choose, as for who marks only at a kiosk.
    expect(cells(screen.getByRole('row', { name: /Eli Mora/ }))[0]).toBe('No aplica');
    expect(
      screen.getByRole('checkbox', { name: 'Elegir a Fer Gil para imprimir su invitación' }),
    ).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Situación'), 'Todos');
    await waitFor(() => {
      expect(account(/Carla Díaz/)).toBe('Baja');
    });
  });
});

describe('UX-077, a new worker', () => {
  it('RF_ADM_006_registers_a_worker_with_their_relation_and_adscription_with_its_Idempotency_Key', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderPeople(PEOPLE, hr);

    await user.click(await screen.findByRole('link', { name: 'Nuevo trabajador' }));
    expect(await screen.findByRole('heading', { name: 'Nuevo trabajador' })).toBeVisible();
    await user.type(screen.getByLabelText(/^Nombre o nombres/), 'Diana');
    await user.type(screen.getByLabelText(/^Primer apellido/), 'Soto');
    await user.type(screen.getByLabelText(/^Segundo apellido/), 'Paz');
    await user.type(screen.getByLabelText(/^CURP/), 'hegg560427mvzrrl04');
    await user.type(screen.getByLabelText(/^Correo/), 'diana@andina.mx');
    await user.type(screen.getByLabelText(/^Celular/), '55 1234 5678');
    // The work sites are those of the employer: none before it is chosen.
    expect(screen.getByLabelText(/^Centro de trabajo/)).toBeDisabled();
    await user.selectOptions(
      screen.getByLabelText(/^Razón social/),
      await screen.findByRole('option', { name: 'Servicios del Norte' }),
    );
    const workSite = screen.getByLabelText(/^Centro de trabajo/);
    expect(
      within(workSite)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Elige un centro', 'Oficina Guadalajara']);
    await user.type(screen.getByLabelText(/^Número de empleado/), 'n-001');
    fireEvent.change(screen.getByLabelText(/^Fecha de ingreso/), {
      target: { value: '2024-02-01' },
    });
    fireEvent.change(screen.getByLabelText(/^Antigüedad reconocida/), {
      target: { value: '2023-06-01' },
    });
    await user.selectOptions(screen.getByLabelText(/^Periodicidad de pago/), 'Quincenal');
    await user.click(screen.getByRole('checkbox', { name: 'Es un puesto de confianza' }));
    await user.selectOptions(workSite, 'Oficina Guadalajara');
    const area = screen.getByLabelText(/^Área/);
    expect(
      within(area)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['Sin área', 'Operaciones', 'Operaciones › Almacén']);
    await user.selectOptions(area, 'Operaciones › Almacén');
    await user.type(screen.getByLabelText(/^Puesto/), 'Almacenista');
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Registraste a Diana Soto.');
    expect(router.state.location.pathname).toBe(PEOPLE);
    const [create] = requests(sent, 'POST', '/api/v1/employees');
    expect(create?.body).toEqual({
      person: {
        givenNames: 'Diana',
        familyName: 'Soto',
        secondFamilyName: 'Paz',
        displayName: null,
        email: 'diana@andina.mx',
        phone: '+525512345678',
        usesKioskOnly: false,
        curp: 'HEGG560427MVZRRL04',
        rfc: null,
        nss: null,
        age16Date: null,
        majorityDate: null,
        overtimeRestricted: null,
      },
      employment: {
        employerId: 'norte',
        employeeNumber: 'N-001',
        hireDate: '2024-02-01',
        seniorityDate: '2023-06-01',
        isTrustedPosition: true,
        payPeriodFrequency: 'Semimonthly',
      },
      assignment: { workSiteId: 'gdl', departmentId: 'alm', position: 'Almacenista' },
    });
    expect(create?.headers.get('Idempotency-Key')).toMatch(UUID);
  });

  it('RF_ADM_006_CA1_registers_a_worker_without_email_nor_phone_only_after_confirming_the_kiosk_and_warns_why', async () => {
    const user = userEvent.setup();
    const { sent } = renderPeople(NEW, hr);

    await user.type(await screen.findByLabelText(/^Nombre o nombres/), 'Diana');
    await user.type(screen.getByLabelText(/^Primer apellido/), 'Soto');
    await user.selectOptions(
      screen.getByLabelText(/^Razón social/),
      await screen.findByRole('option', { name: 'Comercial Andina' }),
    );
    await user.type(screen.getByLabelText(/^Número de empleado/), 'A-77');
    await user.selectOptions(screen.getByLabelText(/^Centro de trabajo/), 'Planta Monterrey');
    expect(
      screen.getByText(/Sin correo ni celular no podrá activar la app ni recibir avisos/),
    ).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    const summaryBox = await screen.findByRole('alert');
    expect(within(summaryBox).getByRole('link')).toHaveTextContent(
      'Sin correo ni celular, confirma que solo marcará en un kiosco.',
    );
    expect(requests(sent, 'POST', '/api/v1/employees')).toEqual([]);

    await user.click(screen.getByRole('checkbox', { name: 'Solo marcará en un kiosco' }));
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Registraste a Diana Soto. Sin correo ni celular, solo marcará en un kiosco',
    );
    const [create] = requests(sent, 'POST', '/api/v1/employees');
    expect(create?.body).toMatchObject({
      person: { email: null, phone: null, usesKioskOnly: true },
    });
  });

  it('RF_ADM_006_CA1_still_asks_about_the_kiosk_when_the_phone_has_signs_alone_as_the_api_reads_it', async () => {
    const user = userEvent.setup();
    const { sent } = renderPeople(NEW, hr);

    await fillRequired(user);
    await user.type(screen.getByLabelText(/^Celular/), '(-)');
    expect(screen.getByRole('checkbox', { name: 'Solo marcará en un kiosco' })).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    const summaryBox = await screen.findByRole('alert');
    expect(within(summaryBox).getByRole('link')).toHaveTextContent(
      'Sin correo ni celular, confirma que solo marcará en un kiosco.',
    );
    expect(requests(sent, 'POST', '/api/v1/employees')).toEqual([]);

    await user.click(screen.getByRole('checkbox', { name: 'Solo marcará en un kiosco' }));
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    await screen.findByRole('status');
    expect(requests(sent, 'POST', '/api/v1/employees')[0]?.body).toMatchObject({
      person: { email: null, phone: null, usesKioskOnly: true },
    });
  });

  it('asks nothing about the kiosk when the worker has an email, and sends them as not kiosk only', async () => {
    const user = userEvent.setup();
    const { sent } = renderPeople(NEW, hr);

    await fillRequired(user);
    await user.click(screen.getByRole('checkbox', { name: 'Solo marcará en un kiosco' }));
    await user.type(screen.getByLabelText(/^Correo/), 'diana@andina.mx');
    expect(
      screen.queryByRole('checkbox', { name: 'Solo marcará en un kiosco' }),
    ).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    await screen.findByRole('status');
    expect(requests(sent, 'POST', '/api/v1/employees')[0]?.body).toMatchObject({
      person: { email: 'diana@andina.mx', usesKioskOnly: false },
      employment: { employeeNumber: 'A-77', hireDate: serverToday(), payPeriodFrequency: 'Weekly' },
      assignment: { workSiteId: 'mty', departmentId: null, position: null },
    });
  });

  it('RF_ADM_006_CA2_says_in_its_field_that_the_employee_number_is_already_used_in_the_employer', async () => {
    const user = userEvent.setup();
    const { router } = renderPeople(NEW, hr, {
      create: () => problem(409, 'DuplicateEmployeeNumber'),
    });

    await fillRequired(user);
    await user.type(screen.getByLabelText(/^Correo/), 'diana@andina.mx');
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    await expectFieldError(
      /^Número de empleado/,
      'Ya hay un trabajador con ese número en esta razón social.',
    );
    expect(screen.getByLabelText(/^Número de empleado/)).toHaveFocus();
    expect(router.state.location.pathname).toBe(NEW);
  });

  it('sends nothing while a required field is missing or a value has the wrong form', async () => {
    const user = userEvent.setup();
    const { sent } = renderPeople(NEW, hr);

    await user.type(await screen.findByLabelText(/^CURP/), 'HEGG560427MVZRRL05');
    await user.type(screen.getByLabelText(/^Correo/), 'diana@');
    await user.type(screen.getByLabelText(/^Celular/), '12345');
    await user.type(screen.getByLabelText(/^Número de empleado/), 'a b');
    fireEvent.change(screen.getByLabelText(/^Día en que cumple 16/), {
      target: { value: '2999-01-01' },
    });
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    const summaryBox = await screen.findByRole('alert');
    expect(
      within(summaryBox)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual([
      'Escribe el nombre (hasta 100 caracteres).',
      'Escribe el primer apellido (hasta 100 caracteres).',
      'La CURP lleva 18 caracteres en mayúsculas, con una fecha que exista y su dígito verificador.',
      'Escribe un correo válido, por ejemplo nombre@empresa.mx.',
      'Escribe los 10 dígitos del celular, o el número con + y la lada del país.',
      'Quien aún no cumple 16 tampoco cumple 18: escribe también ese día.',
      'Elige la razón social.',
      'El número de empleado lleva de 1 a 32 mayúsculas, dígitos, -, _, . o /.',
      'Elige el centro de trabajo.',
    ]);
    expect(requests(sent, 'POST', '/api/v1/employees')).toEqual([]);
  });

  it('refuses a day of 18 that already passed and a seniority after the hire date', async () => {
    const user = userEvent.setup();
    const { sent } = renderPeople(NEW, hr);

    await fillRequired(user);
    await user.type(screen.getByLabelText(/^Correo/), 'diana@andina.mx');
    fireEvent.change(screen.getByLabelText(/^Día en que cumple 18/), {
      target: { value: '2001-01-01' },
    });
    fireEvent.change(screen.getByLabelText(/^Fecha de ingreso/), {
      target: { value: '2024-02-01' },
    });
    fireEvent.change(screen.getByLabelText(/^Antigüedad reconocida/), {
      target: { value: '2024-03-01' },
    });
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    const summaryBox = await screen.findByRole('alert');
    expect(
      within(summaryBox)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual([
      'El día en que cumple 18 va después de hoy.',
      'La antigüedad reconocida no empieza después del ingreso.',
    ]);
    expect(requests(sent, 'POST', '/api/v1/employees')).toEqual([]);
  });

  it('puts what the API refuses in its field, and what has no field among the messages', async () => {
    const user = userEvent.setup();
    let reply: ReturnType<typeof problem> = problem(409, 'DuplicateEmployeeCurp');
    renderPeople(NEW, hr, { create: () => reply });

    await fillRequired(user);
    await user.type(screen.getByLabelText(/^Correo/), 'diana@andina.mx');
    await user.type(screen.getByLabelText(/^CURP/), 'HEGG560427MVZRRL04');
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));
    await expectFieldError(
      /^CURP/,
      'Ya hay un trabajador con esa CURP en tu organización. Si regresa a trabajar, se registra como reingreso.',
    );

    reply = problem(409, 'EmployerNotAtWorkSite');
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));
    await expectFieldError(
      /^Centro de trabajo/,
      'La razón social no opera en ese centro. Agrégala al centro o elige otro.',
    );

    reply = problem(400, 'ValidationFailed', {
      'person.email': ['El correo no es una dirección válida.'],
      'person.displayName': ['El nombre y el apellido pasan de 100 caracteres.'],
      'person.nss': ['El número de seguridad social lleva 11 dígitos.'],
    });
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));
    await expectFieldError(/^Correo/, 'El correo no es una dirección válida.');
    await expectFieldError(/^Primer apellido/, 'El nombre y el apellido pasan de 100 caracteres.');
    expect(screen.getByText('El número de seguridad social lleva 11 dígitos.')).toBeVisible();
  });

  it('says that the employer, work site or department became inactive, and that it is out of scope', async () => {
    const user = userEvent.setup();
    let reply: ReturnType<typeof problem> = problem(409, 'ReferenceInactive');
    const { sent } = renderPeople(NEW, hr, { create: () => reply });

    await fillRequired(user);
    await user.type(screen.getByLabelText(/^Correo/), 'diana@andina.mx');
    const before = requests(sent, 'GET', '/api/v1/work-sites').length;
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));
    expect(
      await screen.findByText(
        'La razón social, el centro o el área se desactivaron mientras llenabas el formulario. Elige otros.',
      ),
    ).toBeVisible();
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/work-sites').length).toBeGreaterThan(before);
    });

    reply = problem(403, 'Forbidden');
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));
    expect(await screen.findByRole('heading', { name: 'Fuera de tu alcance' })).toBeVisible();
  });

  it('PRV_001_says_that_no_worker_is_registered_until_the_data_processing_agreement_is_accepted_and_who_accepts_it', async () => {
    const user = userEvent.setup();
    const { router } = renderPeople(NEW, hr, {
      create: () => problem(409, 'DpaNotAccepted'),
    });

    await fillRequired(user);
    await user.type(screen.getByLabelText(/^Correo/), 'diana@andina.mx');
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    const notice = await screen.findByRole('alert');
    expect(notice).toHaveTextContent('Falta aceptar el contrato de encargo');
    expect(notice).toHaveTextContent(/No se guardó nada\./);
    // Whoever cannot accept it is told who can, not sent to a screen they cannot open.
    expect(notice).toHaveTextContent(
      'Pide a una persona administradora de tu organización que lo acepte en Configuración.',
    );
    expect(within(notice).queryByRole('link')).not.toBeInTheDocument();
    expect(router.state.location.pathname).toBe(NEW);
  });

  it('leaves the work site that became inactive while the form was open, says so in its field, and sends the one chosen next', async () => {
    const user = userEvent.setup();
    let inactive = false;
    const { sent } = renderPeople(NEW, hr, {
      create: (body) => {
        if ((body as { assignment: { workSiteId: string } }).assignment.workSiteId !== 'mty') {
          return undefined;
        }

        inactive = true;
        return problem(409, 'ReferenceInactive');
      },
      workSites: () =>
        inactive
          ? {
              status: 200,
              body: {
                items: sites.map((item) =>
                  item.id === 'mty' ? { ...item, status: 'Inactive' } : item,
                ),
                nextCursor: null,
              },
            }
          : undefined,
    });

    await fillRequired(user);
    await user.type(screen.getByLabelText(/^Correo/), 'diana@andina.mx');
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));

    const site = screen.getByLabelText(/^Centro de trabajo/);
    await waitFor(() => {
      expect(site).toHaveValue('');
    });
    await expectFieldError(
      /^Centro de trabajo/,
      'El centro que elegiste ya no se ofrece: se desactivó o la razón social ya no opera ahí. Elige otro.',
    );
    expect(within(site).queryByRole('option', { name: 'Planta Monterrey' })).toBeNull();

    await user.selectOptions(site, 'Oficina Guadalajara');
    await user.click(screen.getByRole('button', { name: 'Registrar trabajador' }));
    await waitFor(() => {
      expect(requests(sent, 'POST', '/api/v1/employees')).toHaveLength(2);
    });
    expect(
      requests(sent, 'POST', '/api/v1/employees').map(
        (request) => (request.body as { assignment: { workSiteId: string } }).assignment.workSiteId,
      ),
    ).toEqual(['mty', 'gdl']);
  });
});

describe('the rules of the data of a worker (the same as the API)', () => {
  it.each([
    ['HEGG560427MVZRRL04', true],
    ['GOMR800229HDFRRN02', true],
    ['LOAM000229MSRPNRA1', true],
    ['PEGJ991231XNEXRZ00', true],
    ['HEGG560427MVZRRL05', false],
    ['hegg560427mvzrrl04', false],
    ['HEGG561327MVZRRL04', false],
    ['GOMR810229HDFRRN02', false],
    ['LOAM010229MSRPNRA1', false],
    ['HEGG560427MXXRRL04', false],
    ['HEGG560427MVZARL04', false],
    ['', false],
  ])('a CURP %s is valid: %s', (curp, valid) => {
    expect(isValidCurp(curp)).toBe(valid);
  });

  it.each([
    ['55 1234 5678', '+525512345678', true],
    ['(55) 1234-5678', '+525512345678', true],
    ['+1 415 555 0123', '+14155550123', true],
    ['12345', '12345', false],
    ['+5255123', '+5255123', false],
  ])('a phone %s is kept as %s, valid: %s', (text, phone, valid) => {
    expect(phoneOf(text)).toBe(phone);
    expect(isValidPhone(phoneOf(text))).toBe(valid);
  });

  it.each([
    ['0042', true],
    ['A-77/B.2_C', true],
    ['-1', false],
    ['a1', false],
    ['A'.repeat(33), false],
  ])('an employee number %s is valid: %s', (number, valid) => {
    expect(isValidEmployeeNumber(number)).toBe(valid);
  });
});

const PRINT = '/personas/invitaciones/imprimir';

/** The answer of POST /invitations/print for the workers asked, in their order: a code, its QR and when it expires (7 days). */
const printed = (body: unknown): Reply => printedExpiring('2026-12-12T15:00:00Z')(body);

/** The answer of a print whose codes expire at expiresAt. */
const printedExpiring =
  (expiresAt: string) =>
  (body: unknown): Reply => {
    const ids = (body as { employeeIds: string[] }).employeeIds;
    return {
      status: 200,
      body: {
        items: ids.map((id, index) => ({
          invitationId: `inv-${id}`,
          employeeId: id,
          displayName: id === 'emp-ana' ? 'Ana López' : 'Dora Paz',
          employeeNumber: id === 'emp-ana' ? '0042' : '0077',
          code: `K7Q2-M9XA-P${String(index)}`,
          qrPayload: `JACT1:K7Q2M9XAP${String(index)}:${id === 'emp-ana' ? '0042' : '0077'}`,
          expiresAt,
        })),
      },
    };
  };

/** The page of the sheets with the workers as the list leaves them. */
const chosenState = (...workers: [string, string][]) => ({
  pathname: PRINT,
  state: { workers: workers.map(([id, name]) => ({ id, name })) },
});

describe('RF-ADM-008, the printed invitations', () => {
  it('RF_ADM_008_offers_to_choose_only_the_workers_who_can_get_an_invitation_and_takes_them_to_the_sheets_without_issuing_codes', async () => {
    const user = userEvent.setup();
    const stored = [...people(), summary('emp-dora', 'Dora Paz', { employeeNumber: '0077' })];
    const { sent, router } = renderPeople(PEOPLE, hr, { stored });

    // Who marks only at a kiosk has no account to activate, and who left gets no invitation: both say why there is nothing to choose.
    expect(
      await screen.findByRole('checkbox', {
        name: 'Elegir a Ana López para imprimir su invitación',
      }),
    ).not.toBeChecked();
    expect(cells(screen.getByRole('row', { name: /Beto Ruiz/ }))[0]).toBe('No aplica');
    expect(
      within(screen.getByRole('row', { name: /Beto Ruiz/ })).queryByRole('checkbox'),
    ).toBeNull();
    await user.selectOptions(screen.getByLabelText('Situación'), 'Todos');
    expect(cells(await screen.findByRole('row', { name: /Carla Díaz/ }))[0]).toBe('No aplica');

    // The choice is kept while the filters change, and can be undone.
    await user.click(screen.getByRole('checkbox', { name: /Ana López/ }));
    expect(screen.getByText('1 trabajador elegido')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Quitar selección' }));
    expect(screen.queryByRole('button', { name: 'Imprimir invitaciones' })).not.toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: /Ana López/ })).not.toBeChecked();

    await user.click(screen.getByRole('checkbox', { name: /Dora Paz/ }));
    await user.selectOptions(screen.getByLabelText('Situación'), 'Vigentes');
    await user.click(await screen.findByRole('checkbox', { name: /Ana López/ }));
    expect(screen.getByText('2 trabajadores elegidos')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Imprimir invitaciones' }));
    expect(router.state.location.pathname).toBe(PRINT);
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Imprimir invitaciones' }),
    ).toBeInTheDocument();
    const who = within(screen.getByRole('list', { name: 'Para quién' }));
    expect(who.getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Dora Paz',
      'Ana López',
    ]);
    // Opening the page never issues codes: issuing replaces the sheets printed before, so it takes the button.
    expect(requests(sent, 'POST', '/api/v1/invitations/print')).toHaveLength(0);
    expect(
      screen.getByText(/esas dejan de servir en cuanto generes las nuevas/),
    ).toBeInTheDocument();
  });

  it('RF_ADM_008_prints_up_to_100_at_a_time_and_says_how_many_to_take_out_beyond_that', async () => {
    // jsdom lays nothing out: an area as tall as the 101 rows shows them all at once.
    vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(101 * 48);
    const stored = Array.from({ length: 101 }, (_, index) =>
      summary(`emp-${String(index)}`, `Persona${String(index)} Prueba`, {
        employeeNumber: String(index).padStart(4, '0'),
      }),
    );
    renderPeople(PEOPLE, hr, { stored });

    const boxes = await screen.findAllByRole('checkbox', { name: /para imprimir su invitación/ });
    expect(boxes).toHaveLength(101);
    const [first, ...others] = boxes;
    const last = others.at(-1);
    if (first === undefined || last === undefined) {
      throw new Error('The list draws no checkbox.');
    }

    for (const box of boxes.slice(0, 100)) {
      fireEvent.click(box);
    }

    // The same limit as the API (07, POST /invitations/print): 100 can still be printed.
    expect(screen.getByText('100 trabajadores elegidos')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Imprimir invitaciones' })).toBeEnabled();
    expect(screen.queryByText(/Se imprimen hasta 100 a la vez/)).not.toBeInTheDocument();

    fireEvent.click(last);

    expect(screen.getByText('101 trabajadores elegidos')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Imprimir invitaciones' })).toBeDisabled();
    expect(
      screen.getByText('Se imprimen hasta 100 a la vez: quita 1 de la selección.'),
    ).toBeInTheDocument();

    fireEvent.click(first);

    expect(screen.getByRole('button', { name: 'Imprimir invitaciones' })).toBeEnabled();
    expect(screen.queryByText(/Se imprimen hasta 100 a la vez/)).not.toBeInTheDocument();
    // 101 rows drawn again on every choice take a few seconds in jsdom.
  }, 20_000);

  it('RF_ADM_008_generates_one_sheet_per_worker_with_its_code_its_QR_its_number_and_when_it_expires_and_prints_them', async () => {
    const user = userEvent.setup();
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    const resolved = Intl.DateTimeFormat().resolvedOptions();
    vi.spyOn(Intl.DateTimeFormat.prototype, 'resolvedOptions').mockReturnValue({
      ...resolved,
      timeZone: 'America/Mexico_City',
    });
    const { sent, router } = renderPeople(
      chosenState(['emp-ana', 'Ana López'], ['emp-dora', 'Dora Paz']),
      hr,
      { print: printed },
    );

    await user.click(await screen.findByRole('button', { name: 'Generar las hojas' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Listas las hojas de 2 trabajadores. Los códigos se muestran solo ahora',
    );
    expect(
      requests(sent, 'POST', '/api/v1/invitations/print').map((request) => request.body),
    ).toEqual([{ employeeIds: ['emp-ana', 'emp-dora'] }]);
    expect(screen.getAllByRole('article')).toHaveLength(2);
    const first = within(screen.getByRole('article', { name: 'Invitación de Ana López' }));
    expect(first.getByRole('heading', { name: 'Activa tu cuenta de Jornada' })).toBeInTheDocument();
    expect(first.getByText('Ana López')).toBeInTheDocument();
    expect(first.getByText('K7Q2-M9XA-P0')).toBeInTheDocument();
    expect(first.getByText('0042')).toBeInTheDocument();
    expect(
      first.getByRole('img', { name: 'Código QR de activación de Ana López' }),
    ).toBeInTheDocument();
    // The time of the browser that prints, with its zone named: never ambiguous.
    expect(
      first.getByText('Vence el 12/12/2026 a las 09:00 (hora estándar central).'),
    ).toBeInTheDocument();
    expect(
      first.getByText('Este código es personal y sirve una sola vez. No lo compartas.'),
    ).toBeInTheDocument();
    expect(
      within(screen.getByRole('article', { name: 'Invitación de Dora Paz' })).getByText(
        'K7Q2-M9XA-P1',
      ),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Imprimir' }));
    expect(print).toHaveBeenCalledTimes(1);

    // Done leaves the page and its codes behind.
    await user.click(screen.getByRole('link', { name: 'Listo' }));
    expect(router.state.location.pathname).toBe(PEOPLE);
    expect(screen.queryByText('K7Q2-M9XA-P0')).not.toBeInTheDocument();
  });

  it.each([
    ['2026-07-10T15:00:00Z', 'Vence el 10/07/2026 a las 08:00 (hora de verano del Pacífico).'],
    ['2026-12-12T15:00:00Z', 'Vence el 12/12/2026 a las 07:00 (hora estándar del Pacífico).'],
  ])(
    'names the zone at the moment each sheet expires, so a zone with daylight saving time matches its hour (%s)',
    async (expiresAt, expires) => {
      const user = userEvent.setup();
      const resolved = Intl.DateTimeFormat().resolvedOptions();
      vi.spyOn(Intl.DateTimeFormat.prototype, 'resolvedOptions').mockReturnValue({
        ...resolved,
        timeZone: 'America/Tijuana',
      });
      renderPeople(chosenState(['emp-ana', 'Ana López']), hr, {
        print: printedExpiring(expiresAt),
      });

      await user.click(await screen.findByRole('button', { name: 'Generar las hojas' }));

      const sheet = within(await screen.findByRole('article', { name: 'Invitación de Ana López' }));
      expect(sheet.getByText(expires)).toBeInTheDocument();
    },
  );

  it.each([
    [
      'a kiosk only worker',
      { status: 422, body: { status: 422, code: 'EmployeeKioskOnly', employeeId: 'emp-dora' } },
      'Dora Paz marca solo en el kiosco, sin correo ni celular: no tiene cuenta que activar.',
    ],
    [
      'a worker who left',
      {
        status: 409,
        body: {
          status: 409,
          code: 'InvalidStateTransition',
          reason: 'EmployeeTerminated',
          employeeId: 'emp-ana',
        },
      },
      'Ana López tiene la baja registrada: no recibe invitación.',
    ],
    [
      'an account already activated',
      {
        status: 409,
        body: {
          status: 409,
          code: 'InvalidStateTransition',
          reason: 'AccountActivated',
          employeeId: 'emp-dora',
        },
      },
      'Dora Paz ya activó su cuenta: no necesita invitación.',
    ],
    [
      'another print that ended first',
      { status: 409, body: { status: 409, code: 'InvalidStateTransition' } },
      'Otra impresión de estas invitaciones terminó antes. Vuelve a intentarlo.',
    ],
    [
      'a worker out of scope',
      { status: 403, body: { status: 403, code: 'Forbidden' } },
      'Uno de los trabajadores ya no está en tu alcance.',
    ],
    [
      'a worker who no longer exists',
      { status: 404, body: { status: 404, code: 'NotFound', employeeId: 'emp-otro' } },
      'Uno de los trabajadores ya no existe.',
    ],
    [
      'a session that ended',
      { status: 401, body: { status: 401, code: 'Unauthenticated' } },
      'Tu sesión terminó. Vuelve a entrar para continuar.',
    ],
    [
      'a selection the API refuses as it is',
      { status: 400, body: { status: 400, code: 'ValidationFailed' } },
      'La selección no se pudo imprimir tal como está.',
    ],
  ])(
    'RF_ADM_008_a_print_refused_for_%s_says_why_and_issues_no_sheet',
    async (_case, answer, message) => {
      const user = userEvent.setup();
      renderPeople(chosenState(['emp-ana', 'Ana López'], ['emp-dora', 'Dora Paz']), hr, {
        print: () => answer,
      });

      await user.click(await screen.findByRole('button', { name: 'Generar las hojas' }));

      const alert = await screen.findByRole('alert');
      expect(alert).toHaveTextContent('No se generó ninguna hoja');
      expect(alert).toHaveTextContent(message);
      expect(screen.queryByRole('article')).not.toBeInTheDocument();
      expect(screen.getByRole('button', { name: 'Generar las hojas' })).toBeEnabled();
    },
  );

  it('a print that fails on the server can be tried again', async () => {
    const user = userEvent.setup();
    let failing = true;
    const { sent } = renderPeople(chosenState(['emp-ana', 'Ana López']), hr, {
      print: (body) =>
        failing ? { status: 503, body: { status: 503, code: 'Unexpected' } } : printed(body),
    });

    await user.click(await screen.findByRole('button', { name: 'Generar las hojas' }));
    const alert = await screen.findByRole('alert');
    failing = false;
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByRole('article')).toHaveTextContent('K7Q2-M9XA-P0');
    expect(requests(sent, 'POST', '/api/v1/invitations/print')).toHaveLength(2);
  });

  it('keeps the focus on the title while a failed print is tried again, and takes it to the title of the sheets once they are ready', async () => {
    const user = userEvent.setup();
    const failed: Reply = { status: 503, body: { status: 503, code: 'Unexpected' } };
    const later: ((answer: Reply) => void)[] = [];
    let attempts = 0;
    const { sent } = renderPeople(chosenState(['emp-ana', 'Ana López']), hr, {
      print: () => {
        attempts += 1;
        return attempts === 1
          ? failed
          : new Promise<Reply>((resolve) => {
              later.push(resolve);
            });
      },
    });
    const prints = () => requests(sent, 'POST', '/api/v1/invitations/print');
    const title = () => screen.getByRole('heading', { level: 1, name: 'Imprimir invitaciones' });

    await user.click(await screen.findByRole('button', { name: 'Generar las hojas' }));
    const first = await screen.findByRole('alert');
    // WCAG 2.4.3: "Reintentar" goes away with the failure it tries again; the focus waits on the title of the page.
    await user.click(within(first).getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => {
      expect(prints()).toHaveLength(2);
    });
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(document.activeElement).not.toBe(document.body);
    expect(title()).toHaveFocus();

    // The same failure again is a new alert; the focus stays on the title.
    later[0]?.(failed);
    const again = await screen.findByRole('alert');
    expect(again).not.toBe(first);
    expect(title()).toHaveFocus();

    await user.click(within(again).getByRole('button', { name: 'Reintentar' }));
    await waitFor(() => {
      expect(prints()).toHaveLength(3);
    });
    expect(title()).toHaveFocus();
    later[1]?.(printed({ employeeIds: ['emp-ana'] }));
    // The sheets are another screen: the focus goes to their title (09 §8.2), right before what they say.
    expect(await screen.findByRole('article')).toHaveTextContent('K7Q2-M9XA-P0');
    expect(document.activeElement).not.toBe(document.body);
    expect(title()).toHaveFocus();
  });

  it('PRV_001_issues_no_invitation_until_the_data_processing_agreement_is_accepted_and_leads_whoever_accepts_it_there', async () => {
    const user = userEvent.setup();
    renderPeople(
      chosenState(['emp-ana', 'Ana López']),
      tenantSession(['Organization.View', 'Organization.Manage', 'Agreement.Manage']),
      { print: () => problem(409, 'DpaNotAccepted') },
    );

    await user.click(await screen.findByRole('button', { name: 'Generar las hojas' }));

    const notice = await screen.findByRole('alert');
    expect(notice).toHaveTextContent('Falta aceptar el contrato de encargo');
    expect(
      within(notice).getByRole('link', { name: 'Revisar y aceptar el contrato de encargo' }),
    ).toHaveAttribute('href', '/configuracion/convenio/contrato-de-encargo');
    expect(screen.queryByRole('article')).not.toBeInTheDocument();
  });

  it('opened by its address, with no one chosen, sends back to the list and issues nothing', async () => {
    const { sent } = renderPeople(PRINT, hr);

    expect(await screen.findByRole('heading', { name: 'No elegiste a nadie' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Volver a Personas' })).toHaveAttribute('href', PEOPLE);
    expect(screen.queryByRole('button', { name: 'Generar las hojas' })).not.toBeInTheDocument();
    expect(requests(sent, 'POST', '/api/v1/invitations/print')).toHaveLength(0);
  });

  it('is only for whom manages the organization', async () => {
    renderPeople(chosenState(['emp-ana', 'Ana López']), auditor);

    expect(await screen.findByRole('heading', { level: 1 })).not.toHaveTextContent(
      'Imprimir invitaciones',
    );
    expect(screen.queryByRole('button', { name: 'Generar las hojas' })).not.toBeInTheDocument();
  });
});

const INVITATIONS = '/personas/invitaciones';
const DAY_MS = 24 * 60 * 60 * 1000;

/** An invitation sent `daysAgo` whole days and an hour ago by the clock of the test (the API sends no `Date`, so it is also the clock of the server). */
const invitation = (
  employeeId: string,
  displayName: string,
  status: string,
  daysAgo: number,
  overrides: Partial<InvitationView> = {},
): InvitationView => ({
  id: `inv-${employeeId}`,
  employeeId,
  displayName,
  channel: 'Printed',
  status,
  sentAt: new Date(Date.now() - daysAgo * DAY_MS - 60 * 60 * 1000).toISOString(),
  expiresAt: '2026-12-12T15:00:00Z',
  activatedAt: status === 'Activated' ? '2026-12-04T15:00:00Z' : null,
  reminderCount: 0,
  ...overrides,
});

const page = (items: InvitationView[], nextCursor: string | null = null): Reply => ({
  status: 200,
  body: { items, nextCursor },
});

const waitingInvitations = () => [
  invitation('emp-dora', 'Dora Paz', 'Expired', 9, { channel: 'Email', reminderCount: 2 }),
  invitation('emp-ana', 'Ana López', 'Sent', 4),
];

describe('RF-ADM-008 CA2, the invitations without activation', () => {
  it('RF_ADM_008_CA2_lists_who_has_not_activated_after_3_days_with_how_long_they_have_waited_and_prints_their_invitations_again', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderPeople(PEOPLE, hr, {
      invitations: () => page(waitingInvitations()),
    });

    await user.click(await screen.findByRole('link', { name: 'Invitaciones' }));
    expect(router.state.location.pathname).toBe(INVITATIONS);
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Invitaciones' }),
    ).toBeInTheDocument();

    // By default, who got their invitation at least 3 days ago and has not activated, a page of 200 at a time.
    const asked = requests(sent, 'GET', '/api/v1/invitations');
    expect(asked).toHaveLength(1);
    expect(Object.fromEntries(asked[0]?.search ?? [])).toEqual({
      status: 'Sent',
      olderThanDays: '3',
      limit: '200',
    });
    expect(screen.getByLabelText('Estado')).toHaveValue('Sent');
    expect(screen.getByLabelText('Enviadas hace')).toHaveValue('3');

    const ana = cells(await screen.findByRole('row', { name: /Ana López/ }));
    expect(ana.slice(1, 5)).toEqual(['Ana López', 'Sin activar', '4 días', 'Hoja impresa']);
    expect(ana[7]).toBe('0');
    const dora = cells(screen.getByRole('row', { name: /Dora Paz/ }));
    expect(dora.slice(1, 5)).toEqual(['Dora Paz', 'Vencida', '9 días', 'Correo']);
    expect(dora[7]).toBe('2');
    expect(
      within(screen.getByRole('row', { name: /Ana López/ })).getByRole('link', {
        name: 'Ana López',
      }),
    ).toHaveAttribute('href', '/personas/emp-ana');

    // One by one or all at once; the sheets are issued on the page of the sheets, never here.
    await user.click(
      screen.getByRole('checkbox', {
        name: 'Elegir a Ana López para volver a imprimir su invitación',
      }),
    );
    expect(screen.getByRole('status')).toHaveTextContent('1 trabajador elegido');
    await user.click(screen.getByRole('button', { name: 'Elegir a todos (2)' }));
    expect(screen.getByRole('status')).toHaveTextContent('2 trabajadores elegidos');
    expect(screen.getByRole('checkbox', { name: /Dora Paz/ })).toBeChecked();

    await user.click(screen.getByRole('button', { name: 'Volver a imprimir' }));
    expect(router.state.location.pathname).toBe(PRINT);
    // In the order they were chosen: the one chosen alone first, then the rest.
    const who = within(await screen.findByRole('list', { name: 'Para quién' }));
    expect(who.getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Ana López',
      'Dora Paz',
    ]);
    expect(requests(sent, 'POST', '/api/v1/invitations/print')).toHaveLength(0);
  });

  it('RF_ADM_008_CA2_filters_by_status_and_days_and_offers_nothing_to_print_again_for_an_activated_invitation', async () => {
    const user = userEvent.setup();
    const { sent } = renderPeople(INVITATIONS, hr, {
      invitations: (search) =>
        search.get('status') === 'Activated'
          ? page([invitation('emp-carla', 'Carla Díaz', 'Activated', 20)])
          : page([]),
    });

    // Nobody waiting by default: the page says who would appear.
    expect(
      await screen.findByRole('heading', { name: 'Nadie lleva 3 días sin activar' }),
    ).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText('Estado'), 'Activadas');
    await user.selectOptions(screen.getByLabelText('Enviadas hace'), 'Cualquier día');

    const carla = cells(await screen.findByRole('row', { name: /Carla Díaz/ }));
    expect(carla.slice(0, 4)).toEqual(['No aplica', 'Carla Díaz', 'Activada', 'No aplica']);
    expect(
      within(screen.getByRole('row', { name: /Carla Díaz/ })).queryByRole('checkbox'),
    ).toBeNull();
    expect(screen.queryByRole('button', { name: /Elegir a todos/ })).not.toBeInTheDocument();
    const last = requests(sent, 'GET', '/api/v1/invitations').at(-1);
    expect(last?.search.get('status')).toBe('Activated');
    expect(last?.search.has('olderThanDays')).toBe(false);

    // Every status at once asks for none; a filter that finds nothing says so.
    await user.selectOptions(screen.getByLabelText('Estado'), 'Todas');
    expect(
      await screen.findByRole('heading', { name: 'Ninguna invitación coincide' }),
    ).toBeInTheDocument();
    expect(requests(sent, 'GET', '/api/v1/invitations').at(-1)?.search.has('status')).toBe(false);
  });

  it('reads the next page of invitations and keeps the ones chosen', async () => {
    const user = userEvent.setup();
    const { sent } = renderPeople(INVITATIONS, hr, {
      invitations: (search) =>
        search.get('cursor') === null
          ? page([invitation('emp-dora', 'Dora Paz', 'Sent', 10)], '1')
          : page([invitation('emp-ana', 'Ana López', 'Sent', 5)]),
    });

    await user.click(await screen.findByRole('checkbox', { name: /Dora Paz/ }));
    await user.click(screen.getByRole('button', { name: 'Cargar más' }));

    expect(await screen.findByRole('row', { name: /Ana López/ })).toBeInTheDocument();
    expect(requests(sent, 'GET', '/api/v1/invitations').at(-1)?.search.get('cursor')).toBe('1');
    expect(screen.getByRole('checkbox', { name: /Dora Paz/ })).toBeChecked();
    expect(screen.getByRole('button', { name: 'Elegir a todos (2)' })).toBeInTheDocument();
  });

  it('says when the invitations could not be read and reads them again', async () => {
    const user = userEvent.setup();
    let failing = true;
    renderPeople(INVITATIONS, hr, {
      invitations: () => (failing ? problem(500, 'Internal') : page(waitingInvitations())),
    });

    // An error of the server is retried twice (`createQueryClient`) before it shows.
    const alert = await screen.findByRole('alert', {}, { timeout: 5000 });
    expect(within(alert).getByText(/7F3K-2QXA/)).toBeInTheDocument();
    failing = false;
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));

    expect(await screen.findByRole('row', { name: /Ana López/ })).toBeInTheDocument();
  });

  it('is only for whom manages the organization', async () => {
    const { sent } = renderPeople(INVITATIONS, auditor);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(requests(sent, 'GET', '/api/v1/invitations')).toEqual([]);
  });
});
