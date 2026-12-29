import type {
  EffectivePolicyView,
  EmployeeView,
  JsonElement,
  PolicyValueView,
  VerificationRuleView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';
import { asksForPhoto } from '../policies/rule';

/** A session of the tenant with the permissions given over others, with or without a recent authentication (07 §2.2). */
const tenantSession = (permissions: string[], recent = true) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: recent ? '2999-01-01T00:00:00Z' : null,
  roles: ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const hr = tenantSession(['Organization.Manage', 'Policy.View', 'Policy.Manage']);

const ana: EmployeeView = {
  id: 'emp-ana',
  givenNames: 'Ana',
  familyName: 'López',
  secondFamilyName: null,
  displayName: 'Ana López',
  email: null,
  phone: null,
  usesKioskOnly: false,
  curp: null,
  rfc: null,
  nss: null,
  age16Date: null,
  majorityDate: null,
  overtimeRestricted: false,
  status: 'Active',
  employment: null,
  assignment: null,
  etag: '"etag-ana"',
};

const mode = (channels: string[], rows: string[][]) => ({
  allowedChannels: channels,
  default: { allOf: rows.map((anyOf) => ({ anyOf })) },
});
const expression = (onSite: string[][]) => ({
  byWorkMode: {
    OnSite: mode(['Web'], onSite),
    Remote: mode(['Web', 'App'], []),
    Field: mode(['App'], [['FreeLocation']]),
  },
});
const rule = (
  id: string,
  name: string,
  onSite: string[][],
  status = 'Active',
): VerificationRuleView => ({
  id,
  name,
  version: 1,
  expression: expression(onSite),
  failureAction: 'Flag',
  status,
  etag: `"etag-${id}"`,
});
const rules = [
  rule('r-foto', 'Oficina con foto', [['WebIp'], ['SelfieEvidence']]),
  rule('r-sin', 'Oficina sin foto', [['WebIp']]),
  rule('r-vieja', 'Oficina anterior', [['WebIp']], 'Inactive'),
];

const effective = (value: string | null, origin: string): EffectivePolicyView => ({
  employeeId: 'emp-ana',
  date: '2026-10-15',
  items: [
    {
      policy: 'Verification',
      key: 'rule_id',
      // JSON null for the rule by default; the generated type of a JsonElement is an empty interface.
      value: value as unknown as JsonElement,
      origin,
      scopeId: null,
      policyValueId: null,
      legalParameterId: null,
      ambiguous: false,
      supersededPolicyValueId: null,
    },
  ],
});

interface Sent {
  method: string;
  path: string;
  body: unknown;
  headers: Headers;
}

/** The record of Ana at "Políticas" against a fake API: the record, the effective rule, the rules, her own values, and the PUT answered by `set`. */
function renderPolicies(
  session: ReturnType<typeof tenantSession>,
  options: {
    own?: PolicyValueView[];
    rules?: VerificationRuleView[];
    set?: () => { status: number; body: unknown } | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  let current = effective('r-foto', 'Tenant');
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({ method, path: parsed.pathname, body, headers: new Headers(init.headers) });
    const reply = (status: number, json: unknown) =>
      Promise.resolve(
        new Response(JSON.stringify(json), {
          status,
          headers: {
            'content-type': status < 400 ? 'application/json' : 'application/problem+json',
          },
        }),
      );
    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply(200, session);
      case 'GET /api/v1/employees/emp-ana':
        return reply(200, ana);
      case 'GET /api/v1/employees/emp-ana/effective-policy':
        return reply(200, current);
      case 'GET /api/v1/verification-rules':
        return reply(200, { items: options.rules ?? rules, nextCursor: null });
      case 'GET /api/v1/policies':
        return reply(200, { items: options.own ?? [], nextCursor: null });
      case 'PUT /api/v1/policies/Verification/rule_id': {
        const refused = options.set?.();
        if (refused !== undefined) {
          return reply(refused.status, refused.body);
        }

        const draft = body as { value: string; validFrom: string };
        current = effective(draft.value, 'Employee');
        return reply(200, own(draft.value, draft.validFrom));
      }
      default:
        return reply(404, { status: 404, code: 'NotFound' });
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: ['/personas/emp-ana/politicas'] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return sent;
}

const own = (value: string, validFrom: string, validTo: string | null = null): PolicyValueView => ({
  id: `pv-${value}`,
  policy: 'Verification',
  key: 'rule_id',
  scopeType: 'Employee',
  scopeId: 'emp-ana',
  value,
  validFrom,
  validTo,
  changeReason: 'Método alternativo a la foto de evidencia (D27): se asigna sin motivo.',
  legalWarningAccepted: false,
  etag: `"etag-pv-${value}"`,
});

const puts = (sent: Sent[]) => sent.filter((request) => request.method === 'PUT');

/** Chooses "Oficina sin foto" once the rules are read. */
async function chooseAlternative(user: ReturnType<typeof userEvent.setup>) {
  await screen.findByRole('option', { name: 'Oficina sin foto' });
  await user.selectOptions(screen.getByRole('combobox', { name: /Regla sin foto/ }), 'r-sin');
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the method alternative to the photo (UX-078 "Políticas", D27, RF-VER-008)', () => {
  it('RF_VER_008_CA1_human_resources_assign_a_rule_without_the_photo_as_its_own_operation_and_no_reason_is_asked_for_nor_sent', async () => {
    const user = userEvent.setup();
    const sent = renderPolicies(hr);

    // The rule in force and where it comes from: the one of the organization, which asks for the photo.
    const tab = await screen.findByRole('link', { name: 'Políticas' });
    expect(tab).toHaveAttribute('aria-current', 'page');
    const rule = await screen.findByRole('heading', { name: 'Regla de verificación' });
    expect(rule).toBeInTheDocument();
    expect(await screen.findByText('Oficina con foto')).toBeInTheDocument();
    expect(screen.getByText('Heredada de: Toda la organización')).toBeInTheDocument();
    expect(screen.getByText('La pide')).toBeInTheDocument();

    // Only the active rules without the photo are offered, and there is no field for a reason.
    const select = await screen.findByRole('combobox', { name: /Regla sin foto/ });
    await waitFor(() => {
      expect(
        within(select)
          .getAllByRole('option')
          .map((option) => option.textContent),
      ).toEqual(['Elige una regla', 'Oficina sin foto']);
    });
    expect(screen.queryByRole('textbox', { name: /motivo/i })).not.toBeInTheDocument();

    await user.selectOptions(select, 'r-sin');
    await user.clear(screen.getByLabelText(/Desde/));
    await user.type(screen.getByLabelText(/Desde/), '2026-10-01');
    await user.click(screen.getByRole('button', { name: 'Asignar método alternativo' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Asignaste la regla Oficina sin foto desde el',
    );
    const [put] = puts(sent);
    expect(put?.body).toEqual({
      scopeType: 'Employee',
      scopeId: 'emp-ana',
      validFrom: '2026-10-01',
      value: 'r-sin',
      purpose: 'PhotoAlternative',
    });
    expect(put?.body).not.toHaveProperty('changeReason');
    expect(put?.headers.has('If-Match')).toBe(false);

    // The record reads the rule again: now the worker's own, without the photo.
    expect(await screen.findByText('Asignada a este trabajador')).toBeInTheDocument();
    expect(screen.getByText('No la pide')).toBeInTheDocument();
  });

  it("sends the ETag of the worker's last value of the rule, so a change made meanwhile is not overwritten", async () => {
    const user = userEvent.setup();
    const sent = renderPolicies(hr, {
      own: [own('r-a', '2026-01-01', '2026-06-01'), own('r-b', '2026-06-01')],
    });

    await chooseAlternative(user);
    await waitFor(() => {
      expect(sent.some((request) => request.path === '/api/v1/policies')).toBe(true);
    });
    await user.click(screen.getByRole('button', { name: 'Asignar método alternativo' }));

    await screen.findByRole('status');
    expect(puts(sent)[0]?.headers.get('If-Match')).toBe('"etag-pv-r-b"');
  });

  it('shows on the rule why the API refused it, with what the administration must fix, and keeps the form', async () => {
    const user = userEvent.setup();
    const message =
      'Esta regla no es la regla vigente del trabajador sin la foto: no permite exactamente los mismos canales que la regla vigente del trabajador (presencial). Si ninguna regla activa lo es, quien administra la organización debe crear una igual a la vigente pero sin la foto; el trabajador no tiene que hacer nada.';
    renderPolicies(hr, {
      set: () => ({
        status: 400,
        body: { status: 400, code: 'ValidationFailed', errors: { value: [message] } },
      }),
    });

    await chooseAlternative(user);
    await user.click(screen.getByRole('button', { name: 'Asignar método alternativo' }));

    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: /Regla sin foto/ })).toHaveAccessibleDescription(
        expect.stringContaining('quien administra la organización debe crear una igual') as string,
      );
    });
    expect(screen.getByRole('button', { name: 'Asignar método alternativo' })).toBeEnabled();
  });

  it.each([
    [
      403,
      'Forbidden',
      'Este trabajador no está en tu alcance.',
      'No se pudo asignar esta regla como método alternativo.',
    ],
    [
      409,
      'EffectiveDateConflict',
      'El valor de este nivel en vigor empieza el 01/11/2026: el nuevo empieza después.',
      'No se pudo asignar esta regla como método alternativo.',
    ],
    [409, 'PolicyValuesBusy', 'Se está guardando un cambio.', 'Vuelve a asignar en unos segundos.'],
  ])('shows the refusal %i %s of the API in words', async (status, code, detail, words) => {
    const user = userEvent.setup();
    renderPolicies(hr, { set: () => ({ status, body: { status, code, detail } }) });

    await chooseAlternative(user);
    await user.click(screen.getByRole('button', { name: 'Asignar método alternativo' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(words);
    if (code !== 'PolicyValuesBusy') {
      expect(alert).toHaveTextContent(detail);
    }
    expect(screen.getByRole('button', { name: 'Asignar método alternativo' })).toBeEnabled();
  });

  it('without an active rule without the photo, says that the administration must create it', async () => {
    renderPolicies(hr, { rules: rules.filter((each) => asksForPhoto(each.expression)) });

    expect(
      await screen.findByText(
        /Quien administra la organización debe crear una igual a la regla vigente del trabajador pero sin la foto/,
      ),
    ).toBeInTheDocument();
  });

  it('asks for the rule before sending anything, with the error tied to its field', async () => {
    const user = userEvent.setup();
    const sent = renderPolicies(hr);

    await screen.findByRole('combobox', { name: /Regla sin foto/ });
    await user.click(screen.getByRole('button', { name: 'Asignar método alternativo' }));

    await waitFor(() => {
      expect(screen.getByRole('combobox', { name: /Regla sin foto/ })).toHaveAccessibleDescription(
        expect.stringContaining('Elige la regla sin foto.') as string,
      );
    });
    expect(puts(sent)).toEqual([]);
  });

  it('without a recent sign-in asks to confirm the identity first, and comes back here', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderPolicies(tenantSession(['Organization.Manage', 'Policy.View', 'Policy.Manage'], false));

    await user.click(await screen.findByRole('button', { name: 'Confirmar mi identidad' }));

    expect(screen.queryByRole('combobox', { name: /Regla sin foto/ })).not.toBeInTheDocument();
    expect(assign).toHaveBeenCalledWith(expect.stringContaining('reauthenticate=true'));
    expect(assign).toHaveBeenCalledWith(
      expect.stringContaining(encodeURIComponent('/personas/emp-ana/politicas')),
    );
  });

  it('a session expired while assigning asks to confirm the identity again', async () => {
    const user = userEvent.setup();
    renderPolicies(hr, {
      set: () => ({ status: 401, body: { status: 401, code: 'ReauthenticationRequired' } }),
    });

    await chooseAlternative(user);
    await user.click(screen.getByRole('button', { name: 'Asignar método alternativo' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu confirmación de identidad venció.',
    );
  });

  it('whoever reads the record without Policy.Manage sees the rule and no way to assign one', async () => {
    renderPolicies(tenantSession(['Organization.Manage', 'Policy.View']));

    expect(await screen.findByText('Oficina con foto')).toBeInTheDocument();
    expect(
      screen.queryByRole('heading', { name: 'Método alternativo a la foto de evidencia' }),
    ).not.toBeInTheDocument();
  });

  it('a rule asks for the photo when some mode or type of punch names it', () => {
    expect(asksForPhoto(expression([['WebIp'], ['SelfieEvidence']]))).toBe(true);
    expect(
      asksForPhoto({
        byWorkMode: { Field: { ClockIn: { allOf: [{ anyOf: ['FaceVerification'] }] } } },
      }),
    ).toBe(true);
    expect(asksForPhoto(expression([['WebIp']]))).toBe(false);
    expect(asksForPhoto(null)).toBe(false);
  });
});
