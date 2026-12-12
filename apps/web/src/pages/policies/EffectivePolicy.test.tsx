import type { EffectivePolicyItem, EmployeeSummary } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { formatLocalDate } from '@jornada/ui-web';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { valueText } from './EffectivePolicyPage';
import { serverToday } from './group';

/** A session of the tenant with the permissions given, over the whole tenant. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const hr = tenantSession(['Policy.View', 'Organization.View', 'Organization.Manage']);
const policyReader = tenantSession(['Policy.View', 'Organization.View']);

const ana: EmployeeSummary = {
  id: 'emp-ana',
  displayName: 'Ana López',
  givenNames: 'Ana',
  familyName: 'López',
  secondFamilyName: null,
  employeeNumber: '0042',
  employerId: null,
  workSiteId: null,
  departmentId: null,
  position: null,
  usesKioskOnly: false,
  status: 'Active',
  invitation: null,
};

const item = (
  policy: string,
  key: string,
  value: unknown,
  origin: string,
  overrides: Partial<EffectivePolicyItem> = {},
): EffectivePolicyItem => ({
  policy,
  key,
  value: value as EffectivePolicyItem['value'],
  origin,
  scopeId: null,
  policyValueId: null,
  legalParameterId: null,
  ambiguous: false,
  supersededPolicyValueId: null,
  ...overrides,
});

const items: EffectivePolicyItem[] = [
  item('Attendance', 'grace_in_minutes', 10, 'PolicyGroup', { scopeId: 'grp-a' }),
  item('Attendance', 'grace_out_minutes', null, 'Default'),
  item('Attendance', 'early_arrival_counts', true, 'Default'),
  item('Attendance', 'rounding', { unit: 5, mode: 'nearest' }, 'Tenant'),
  item('Attendance', 'late_minutes_basis', 'from_grace_end', 'Team', {
    scopeId: 'team-1',
    ambiguous: true,
  }),
  item('Attendance', 'weekly_max_ordinary_hours', 46, 'Law', {
    legalParameterId: 'lp-1',
    supersededPolicyValueId: 'pv-1',
  }),
  item('Verification', 'rule_id', 'rule-1', 'Employee', { scopeId: 'emp-ana' }),
  item('Correction', 'reminders_days_before', [3, 1], 'Default'),
];

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
}

interface Reply {
  status: number;
  body?: unknown;
}

/** The app at a path against a fake API: the workers, the effective policy (or `effective`), and the lists that name the origins and the rule. */
function renderEffective(
  path: string,
  session: ReturnType<typeof tenantSession>,
  effective?: (search: URLSearchParams) => Reply,
) {
  const sent: Sent[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    sent.push({ method, path: parsed.pathname, search: parsed.searchParams });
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
    const page = (list: unknown[]) =>
      reply({ status: 200, body: { items: list, nextCursor: null } });

    switch (parsed.pathname) {
      case '/api/v1/bff/session':
        return reply({ status: 200, body: session });
      case '/api/v1/employees':
        return page(
          [ana].filter((worker) =>
            worker.displayName.startsWith(parsed.searchParams.get('search') ?? ''),
          ),
        );
      case '/api/v1/policy-groups':
        return page([
          {
            id: 'grp-a',
            name: 'Vendedores',
            priority: 10,
            membershipMode: 'Manual',
            status: 'Active',
            etag: '"a"',
          },
        ]);
      case '/api/v1/teams':
        return page([{ id: 'team-1', name: 'Ventas' }]);
      case '/api/v1/verification-rules':
        return page([
          {
            id: 'rule-1',
            name: 'Oficina',
            version: 1,
            status: 'Active',
            expression: {},
            failureAction: 'Flag',
            etag: '"r"',
          },
        ]);
      case '/api/v1/employees/emp-ana/effective-policy': {
        const answer = effective?.(parsed.searchParams);
        if (answer !== undefined) {
          return reply(answer);
        }

        const policy = parsed.searchParams.get('policy');
        return reply({
          status: 200,
          body: {
            employeeId: 'emp-ana',
            date: parsed.searchParams.get('date'),
            items: items.filter((entry) => policy === null || entry.policy === policy),
          },
        });
      }
      default:
        return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const EFFECTIVE = '/configuracion/politicas/efectiva';

const effectiveRequests = (sent: Sent[]) =>
  sent.filter((request) => request.path === '/api/v1/employees/emp-ana/effective-policy');

const cells = (row: HTMLElement) =>
  within(row)
    .getAllByRole('cell')
    .map((cell) => cell.textContent);

async function chooseAna(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByRole('searchbox', { name: 'Buscar trabajador' }), 'Ana');
  await user.click(await screen.findByRole('radio', { name: 'Ana López, número 0042' }));
}

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(560);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-096, the effective policy of a worker (RN-220, RF-ADM-012 CA2)', () => {
  it('opens from the tab of Políticas and shows each key of a worker with its value and where it comes from', async () => {
    const user = userEvent.setup();
    const today = serverToday();
    const { sent, router } = renderEffective('/configuracion/politicas', hr);

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de Políticas' });
    await user.click(within(tabs).getByRole('link', { name: 'Política efectiva' }));
    expect(router.state.location.pathname).toBe(EFFECTIVE);
    expect(screen.getByLabelText(/^Día/)).toHaveValue(today);
    await chooseAna(user);

    expect(
      await screen.findByRole('heading', {
        name: `Política de Ana López, número 0042 el ${formatLocalDate(today)}`,
      }),
    ).toBeVisible();
    await waitFor(() => {
      expect(cells(screen.getByRole('row', { name: /grace_in_minutes/ }))).toEqual([
        'Asistencia',
        'grace_in_minutes',
        '10',
        'Grupo de políticas: Vendedores',
        '',
      ]);
    });
    expect(cells(screen.getByRole('row', { name: /grace_out_minutes/ }))).toEqual([
      'Asistencia',
      'grace_out_minutes',
      'Sin valor',
      'Valor por defecto de la plataforma',
      '',
    ]);
    expect(cells(screen.getByRole('row', { name: /early_arrival_counts/ }))[2]).toBe('Sí');
    expect(cells(screen.getByRole('row', { name: /rounding/ })).slice(2, 4)).toEqual([
      'unit: 5 · mode: nearest',
      'Organización',
    ]);
    expect(cells(screen.getByRole('row', { name: /late_minutes_basis/ })).slice(2)).toEqual([
      'from_grace_end',
      'Equipo: Ventas',
      'Empate: lo fijan dos equipos o dos grupos de la misma prioridad con valores distintos.',
    ]);
    expect(cells(screen.getByRole('row', { name: /weekly_max_ordinary_hours/ })).slice(2)).toEqual([
      '46',
      'Ley vigente',
      'La ley de ese día queda por encima de un valor de la organización.',
    ]);
    await waitFor(() => {
      expect(cells(screen.getByRole('row', { name: /rule_id/ })).slice(0, 4)).toEqual([
        'Verificación',
        'rule_id',
        'Oficina',
        'Excepción de este trabajador',
      ]);
    });
    expect(cells(screen.getByRole('row', { name: /reminders_days_before/ })).slice(0, 3)).toEqual([
      'Correcciones',
      'reminders_days_before',
      '3, 1',
    ]);
    expect(screen.getByRole('status')).toHaveTextContent(
      'Una clave se decidió por un empate: revisa los equipos o grupos del trabajador.',
    );
    expect(effectiveRequests(sent)[0]?.search.get('date')).toBe(today);
    expect(effectiveRequests(sent)[0]?.search.has('policy')).toBe(false);
    // The worker is read only from the summaries of the list.
    expect(sent.some((request) => /^\/api\/v1\/employees\/[^/]+$/.test(request.path))).toBe(false);
  });

  it('asks the API for one policy and for another day', async () => {
    const user = userEvent.setup();
    const { sent } = renderEffective(EFFECTIVE, hr);
    await chooseAna(user);
    expect(await screen.findByRole('row', { name: /grace_in_minutes/ })).toBeVisible();

    await user.selectOptions(screen.getByRole('combobox', { name: 'Política' }), 'Verificación');
    fireEvent.change(screen.getByLabelText(/^Día/), { target: { value: '2027-03-01' } });

    expect(await screen.findByRole('heading', { name: /el 01\/03\/2027$/ })).toBeVisible();
    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /grace_in_minutes/ })).not.toBeInTheDocument();
    });
    expect(screen.getByRole('row', { name: /rule_id/ })).toBeVisible();
    const last = effectiveRequests(sent).at(-1);
    expect(last?.search.get('policy')).toBe('Verification');
    expect(last?.search.get('date')).toBe('2027-03-01');
  });

  it('says when the worker had no employment that day', async () => {
    const user = userEvent.setup();
    renderEffective(EFFECTIVE, hr, () => ({
      status: 400,
      body: { status: 400, code: 'ValidationFailed', errors: { date: ['Sin relación laboral.'] } },
    }));
    fireEvent.change(await screen.findByLabelText(/^Día/), { target: { value: '2019-01-01' } });
    await chooseAna(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'El trabajador no tenía relación laboral o adscripción el 01/01/2019.',
    );
  });

  it('says when the worker is out of the scope of the person, as the API answers for one that does not exist', async () => {
    const user = userEvent.setup();
    renderEffective(EFFECTIVE, hr, () => ({
      status: 404,
      body: { status: 404, code: 'NotFound' },
    }));
    await chooseAna(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Ese trabajador ya no existe o está fuera de tu alcance.',
    );
  });

  it('asks for nothing without a day', async () => {
    const user = userEvent.setup();
    const { sent } = renderEffective(EFFECTIVE, hr);
    fireEvent.change(await screen.findByLabelText(/^Día/), { target: { value: '' } });
    await chooseAna(user);

    expect(screen.getByLabelText(/^Día/)).toHaveAccessibleDescription(
      expect.stringContaining('Elige un día.') as string,
    );
    expect(effectiveRequests(sent)).toHaveLength(0);
  });

  it('never shows the tab nor opens the page to whoever does not read the workers (07: Organization.Manage)', async () => {
    const { sent } = renderEffective('/configuracion/politicas', policyReader);

    const tabs = await screen.findByRole('navigation', { name: 'Secciones de Políticas' });
    expect(within(tabs).queryByRole('link', { name: 'Política efectiva' })).not.toBeInTheDocument();
    expect(sent.some((request) => request.path.includes('effective-policy'))).toBe(false);
  });

  it('never opens the page itself without Organization.Manage', async () => {
    renderEffective(EFFECTIVE, policyReader);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });
});

describe('valueText', () => {
  const t = createI18n().t;

  it('says every kind of value of the catalogue in words', () => {
    expect(valueText(t, null)).toBe('Sin valor');
    expect(valueText(t, false)).toBe('No');
    expect(valueText(t, 1240)).toBe('1,240');
    expect(valueText(t, 'warn')).toBe('warn');
    expect(valueText(t, [5, 3, 1])).toBe('5, 3, 1');
    expect(valueText(t, { unit: 15, mode: 'down' })).toBe('unit: 15 · mode: down');
  });
});
