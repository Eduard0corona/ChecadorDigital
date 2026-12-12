import type { VerificationRuleDraft, VerificationRuleView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';

/** A session of the tenant with the permissions given, over the whole tenant (Policy.* are of the tenant, 07 §2.3). */
const tenantSession = (permissions: string[], reauthValidUntil: string | null = null) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil,
  roles: permissions.includes('Policy.Configure') ? ['TenantAdmin'] : ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const reader = tenantSession(['Policy.View']);
const admin = tenantSession(['Policy.View', 'Policy.Configure'], '2999-01-01T00:00:00Z');
const adminLongAgo = tenantSession(['Policy.View', 'Policy.Configure'], '2020-01-01T00:00:00Z');

const plant = {
  byWorkMode: {
    OnSite: {
      allowedChannels: ['Kiosk'],
      default: { allOf: [{ anyOf: ['RotatingQr', 'Geofence'] }, { anyOf: ['SelfieEvidence'] }] },
      ClockIn: { allOf: [{ anyOf: ['RotatingQr'] }] },
    },
    Remote: { allowedChannels: ['App', 'Web'], default: { allOf: [] } },
    Field: { allowedChannels: ['App'], default: { allOf: [{ anyOf: ['FreeLocation'] }] } },
  },
};

const rule = (
  id: string,
  name: string,
  overrides: Partial<VerificationRuleView> = {},
): VerificationRuleView => ({
  id,
  name,
  version: 1,
  expression: plant,
  failureAction: 'Flag',
  status: 'Active',
  etag: `"etag-${id}"`,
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
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/**
 * The app at a path against a fake API of rules: GET lists them (one page), GET by id reads one, and POST and PUT answer with `save`, or save the rule
 * as the API would (a new version on a PUT).
 */
function renderRules(
  path: string,
  session: ReturnType<typeof tenantSession>,
  rules: VerificationRuleView[],
  save?: (
    method: string,
    draft: VerificationRuleDraft,
    stored: VerificationRuleView[],
  ) => Reply | undefined,
  /** How far the clock of the server is ahead of the device (its `Date` header); without it, the answers carry no `Date`. */
  serverAheadMs?: number,
) {
  const sent: Sent[] = [];
  const stored = [...rules];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({ method, path: parsed.pathname, body, headers: new Headers(init.headers) });
    const reply = (answer: Reply) => {
      const json = answer.body === undefined ? null : JSON.stringify(answer.body);
      const headers = new Headers(
        json === null
          ? {}
          : {
              'content-type': answer.status < 400 ? 'application/json' : 'application/problem+json',
            },
      );
      if (serverAheadMs !== undefined) {
        headers.set('date', new Date(Date.now() + serverAheadMs).toUTCString());
      }

      return Promise.resolve(new Response(json, { status: answer.status, headers }));
    };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/verification-rules' && method === 'GET') {
      return reply({ status: 200, body: { items: stored, nextCursor: null } });
    }

    const id = /^\/api\/v1\/verification-rules\/([^/]+)$/.exec(parsed.pathname)?.[1];
    const found = stored.findIndex((item) => item.id === id);
    if (id !== undefined && method === 'GET') {
      return reply(
        found < 0
          ? { status: 404, body: { status: 404, code: 'NotFound' } }
          : { status: 200, body: stored[found] },
      );
    }

    if (
      (parsed.pathname === '/api/v1/verification-rules' && method === 'POST') ||
      (id !== undefined && method === 'PUT')
    ) {
      const draft = body as VerificationRuleDraft;
      const answer = save?.(method, draft, stored);
      if (answer !== undefined) {
        return reply(answer);
      }

      const before = stored[found];
      const saved = rule(id ?? `id-${draft.name ?? ''}`, draft.name ?? '', {
        expression: draft.expression ?? {},
        version: before === undefined ? 1 : Number(before.version) + 1,
        etag: `"etag-${String(sent.length)}"`,
      });
      if (before === undefined) {
        stored.push(saved);
      } else {
        stored[found] = saved;
      }

      return reply({ status: method === 'POST' ? 201 : 200, body: saved });
    }

    return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const writes = (sent: Sent[]) =>
  sent.filter((request) => request.method === 'POST' || request.method === 'PUT');

const mode = (name: 'Presencial' | 'Teletrabajo' | 'En campo') =>
  screen.getByRole('group', { name });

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
  it('offers the policies on the page of the settings to whoever configures them (Policy.Configure)', async () => {
    renderRules('/configuracion', tenantSession(['Policy.View', 'Policy.Configure']), []);

    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    expect(within(screens).getByRole('link', { name: /Políticas/ })).toHaveAttribute(
      'href',
      '/configuracion/politicas',
    );
  });

  it('never shows them, nor their page, to whoever does not', async () => {
    renderRules('/configuracion/politicas', tenantSession(['Org.View']), [rule('a', 'Planta')]);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).queryByRole('link', { name: 'Políticas' })).not.toBeInTheDocument();
  });
});

describe('UX-096, the rules of verification', () => {
  it('lists each rule with its channels and its methods in each mode, without the writes to whoever only reads', async () => {
    renderRules('/configuracion/politicas', reader, [rule('a', 'Planta', { version: '3' })]);

    const row = await screen.findByRole('row', { name: /Planta/ });
    const cells = within(row).getAllByRole('cell');
    expect(cells.map((cell) => cell.textContent)).toEqual([
      'Planta',
      '3',
      'KioscoQR del kiosco o Ubicación en la zona del centro y Foto de evidencia',
      'App, Websin método',
      'AppUbicación libre',
      'Activa',
    ]);
    expect(screen.queryByRole('link', { name: 'Nueva regla' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Editar Planta' })).not.toBeInTheDocument();
  });

  it('says that, without rules, everyone uses the rule by default', async () => {
    renderRules('/configuracion/politicas', admin, []);

    expect(
      await screen.findByRole('heading', { name: 'Todavía no hay reglas' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Nueva regla' })).toHaveAttribute(
      'href',
      '/configuracion/politicas/reglas/nueva',
    );
  });

  it('never opens the form to whoever only reads them', async () => {
    renderRules('/configuracion/politicas/reglas/nueva', reader, []);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });

  it('asks to confirm the identity before the form when the authentication is not recent, and comes back to it', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderRules('/configuracion/politicas/reglas/nueva', adminLongAgo, []);

    expect(
      await screen.findByRole('heading', { name: 'Confirma tu identidad para guardar' }),
    ).toBeInTheDocument();
    expect(screen.queryByLabelText(/^Nombre/)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Confirmar mi identidad' }));

    expect(assign).toHaveBeenCalledWith(
      '/api/v1/bff/login?returnUrl=%2Fconfiguracion%2Fpoliticas%2Freglas%2Fnueva&reauthenticate=true',
    );
  });

  it('compares how long the authentication counts as recent with the clock of the server, not with a device ahead of it', async () => {
    const MINUTE = 60_000;
    // The device is 20 minutes ahead: by its clock, the confirmation of 1 minute ago (by the server's) expired 11 minutes ago.
    const session = tenantSession(
      ['Policy.View', 'Policy.Configure'],
      new Date(Date.now() - 20 * MINUTE + 9 * MINUTE).toISOString(),
    );
    renderRules('/configuracion/politicas/reglas/nueva', session, [], undefined, -20 * MINUTE);

    expect(await screen.findByLabelText(/^Nombre/)).toBeVisible();
    expect(
      screen.queryByRole('heading', { name: 'Confirma tu identidad para guardar' }),
    ).not.toBeInTheDocument();
  });

  it('asks to confirm the identity when the server says it expired, though the device is behind', async () => {
    const MINUTE = 60_000;
    const session = tenantSession(
      ['Policy.View', 'Policy.Configure'],
      new Date(Date.now() + 5 * MINUTE).toISOString(),
    );
    renderRules('/configuracion/politicas/reglas/nueva', session, [], undefined, 20 * MINUTE);

    expect(
      await screen.findByRole('heading', { name: 'Confirma tu identidad para guardar' }),
    ).toBeInTheDocument();
  });

  it('creates a rule from the rule by default with its key, and the list says so', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderRules('/configuracion/politicas/reglas/nueva', admin, []);

    await user.type(await screen.findByLabelText(/^Nombre/), 'Oficina');
    await user.click(within(mode('Presencial')).getByRole('checkbox', { name: 'Web' }));
    await user.click(
      within(mode('Teletrabajo')).getByRole('button', { name: 'Agregar fila («y»)' }),
    );
    await user.click(
      within(
        within(mode('Teletrabajo')).getByRole('group', { name: 'Fila 1: basta con uno de estos' }),
      ).getByRole('checkbox', {
        name: 'Red permitida (IP)',
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Guardar regla' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Guardaste la regla Oficina.');
    expect(router.state.location.pathname).toBe('/configuracion/politicas');
    const [post] = writes(sent);
    expect(post?.method).toBe('POST');
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(post?.body).toEqual({
      name: 'Oficina',
      expression: {
        byWorkMode: {
          OnSite: {
            allowedChannels: ['App', 'Web'],
            default: { allOf: [{ anyOf: ['RotatingQr', 'Geofence'] }] },
          },
          Remote: { allowedChannels: ['App', 'Web'], default: { allOf: [{ anyOf: ['WebIp'] }] } },
          Field: { allowedChannels: ['App'], default: { allOf: [{ anyOf: ['FreeLocation'] }] } },
        },
      },
    });
    expect(await screen.findByRole('row', { name: /Oficina/ })).toBeInTheDocument();
  });

  it('refuses a mode without channels and a row without a method before asking the API', async () => {
    const user = userEvent.setup();
    const { sent } = renderRules('/configuracion/politicas/reglas/nueva', admin, []);

    await user.type(await screen.findByLabelText(/^Nombre/), 'Sin nada');
    await user.click(within(mode('En campo')).getByRole('checkbox', { name: 'App' }));
    await user.click(
      within(mode('Teletrabajo')).getByRole('button', { name: 'Agregar fila («y»)' }),
    );
    await user.click(screen.getByRole('button', { name: 'Guardar regla' }));

    const summary = await screen.findByRole('alert');
    expect(summary).toHaveTextContent('En campo: Elige al menos un canal');
    expect(summary).toHaveTextContent('Teletrabajo: Elige al menos un método en cada fila');
    expect(within(mode('En campo')).getByRole('checkbox', { name: 'App' })).toHaveAttribute(
      'aria-invalid',
      'true',
    );
    expect(
      within(mode('Teletrabajo')).getByRole('checkbox', { name: 'Foto de evidencia' }),
    ).toHaveAccessibleDescription('Elige al menos un método en cada fila, o quita la fila.');
    expect(writes(sent)).toEqual([]);
  });

  it('asks for at most five rows in a mode, and a row can be removed', async () => {
    const user = userEvent.setup();
    renderRules('/configuracion/politicas/reglas/nueva', admin, []);

    const field = await screen.findByRole('group', { name: 'En campo' });
    const add = within(field).getByRole('button', { name: 'Agregar fila («y»)' });
    for (let index = 0; index < 4; index++) {
      await user.click(add);
    }

    expect(add).toBeDisabled();
    expect(within(field).getByText('Una modalidad pide como máximo 5 filas.')).toBeInTheDocument();
    await user.click(within(field).getByRole('button', { name: 'Quitar la fila 5' }));
    expect(add).toBeEnabled();
    expect(within(mode('Teletrabajo')).getByText('No pide ningún método.')).toBeInTheDocument();
  });

  it('changes a rule with its ETag and keeps its variants by type of punch, which it does not show', async () => {
    const user = userEvent.setup();
    const { sent } = renderRules('/configuracion/politicas', admin, [rule('a', 'Planta')]);

    await user.click(await screen.findByRole('link', { name: 'Editar Planta' }));
    const name = await screen.findByLabelText(/^Nombre/);
    expect(name).toHaveValue('Planta');
    expect(screen.getByRole('heading', { name: 'Editar Planta' })).toBeInTheDocument();
    expect(within(mode('Presencial')).getByRole('checkbox', { name: 'Kiosco' })).toBeChecked();
    expect(
      within(mode('Presencial')).getByText(/Los marcajes de entrada tienen métodos propios/),
    ).toBeInTheDocument();
    await user.clear(name);
    await user.type(name, 'Planta norte');
    await user.click(
      within(
        within(mode('Presencial')).getByRole('group', { name: 'Fila 2: basta con uno de estos' }),
      ).getByRole('button', {
        name: 'Quitar la fila 2',
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Guardar regla' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Guardaste la regla Planta norte.');
    const [put] = writes(sent);
    expect(put?.method).toBe('PUT');
    expect(put?.path).toBe('/api/v1/verification-rules/a');
    expect(put?.headers.get('If-Match')).toBe('"etag-a"');
    expect(put?.body).toEqual({
      name: 'Planta norte',
      expression: {
        byWorkMode: {
          ...plant.byWorkMode,
          OnSite: {
            allowedChannels: ['Kiosk'],
            default: { allOf: [{ anyOf: ['RotatingQr', 'Geofence'] }] },
            ClockIn: { allOf: [{ anyOf: ['RotatingQr'] }] },
          },
        },
      },
    });
    const row = await screen.findByRole('row', { name: /Planta norte/ });
    expect(within(row).getAllByRole('cell')[1]).toHaveTextContent(/^2$/);
  });

  it('RF_ADM_003_CA2_saving_a_rule_that_asks_for_the_zone_warns_of_each_work_site_without_one_and_leads_to_its_zones', async () => {
    const user = userEvent.setup();
    const zoneReader = tenantSession(
      ['Policy.View', 'Policy.Configure', 'Geofence.View'],
      '2999-01-01T00:00:00Z',
    );
    const { router } = renderRules(
      '/configuracion/politicas/reglas/a',
      zoneReader,
      [rule('a', 'Planta')],
      (_method, draft, stored) => ({
        status: 200,
        body: {
          ...rule('a', draft.name ?? '', { version: Number(stored[0]?.version) + 1 }),
          warnings: [
            {
              code: 'WorkSiteWithoutGeofence',
              workSiteId: 'hmo',
              workSiteName: 'Planta Hermosillo',
              message: 'El centro Planta Hermosillo no tiene una geocerca activa.',
            },
            {
              code: 'OtherWarning',
              workSiteId: 'cjs',
              workSiteName: 'Planta Juárez',
              message: 'Un aviso que la web aún no conoce.',
            },
          ],
        },
      }),
    );

    await screen.findByLabelText(/^Nombre/);
    await user.click(screen.getByRole('button', { name: 'Guardar regla' }));

    const warnings = await screen.findByRole('status', {
      name: 'La regla pide la zona donde no hay una activa',
    });
    // It was saved: the warning never refuses (RN-142, D18), and the message of the list says so too.
    expect(screen.getByText('Guardaste la regla Planta.')).toBeInTheDocument();
    const items = within(warnings).getAllByRole('listitem');
    expect(items[0]).toHaveTextContent(
      /^Planta Hermosillo no tiene una zona activa: .*en revisión.*Ver sus zonas$/,
    );
    expect(items[1]).toHaveTextContent(/^Un aviso que la web aún no conoce\.$/);
    await user.click(
      within(warnings).getByRole('link', { name: 'Ver las zonas de Planta Hermosillo' }),
    );
    expect(router.state.location.pathname).toBe('/configuracion/centros/hmo/zonas');
  });

  it('names the work site without a zone, without a way to its zones, to whoever may not see them', async () => {
    const user = userEvent.setup();
    renderRules('/configuracion/politicas/reglas/a', admin, [rule('a', 'Planta')], () => ({
      status: 200,
      body: {
        ...rule('a', 'Planta', { version: 2 }),
        warnings: [
          {
            code: 'WorkSiteWithoutGeofence',
            workSiteId: 'hmo',
            workSiteName: 'Planta Hermosillo',
            message: 'El centro Planta Hermosillo no tiene una geocerca activa.',
          },
        ],
      },
    }));

    await screen.findByLabelText(/^Nombre/);
    await user.click(screen.getByRole('button', { name: 'Guardar regla' }));

    const warnings = await screen.findByRole('status', {
      name: 'La regla pide la zona donde no hay una activa',
    });
    expect(warnings).toHaveTextContent('Planta Hermosillo no tiene una zona activa');
    expect(within(warnings).queryByRole('link')).not.toBeInTheDocument();
  });

  it('shows no warning when the rule reaches no work site without a zone', async () => {
    const user = userEvent.setup();
    renderRules('/configuracion/politicas/reglas/a', admin, [rule('a', 'Planta')]);

    await screen.findByLabelText(/^Nombre/);
    await user.click(screen.getByRole('button', { name: 'Guardar regla' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Guardaste la regla Planta.');
    expect(
      screen.queryByRole('heading', { name: 'La regla pide la zona donde no hay una activa' }),
    ).not.toBeInTheDocument();
  });

  it('says a rule that does not exist instead of an empty form', async () => {
    renderRules('/configuracion/politicas/reglas/otra', admin, [rule('a', 'Planta')]);

    expect(await screen.findByRole('alert')).toHaveTextContent('Esa regla no existe.');
    expect(screen.queryByLabelText(/^Nombre/)).not.toBeInTheDocument();
  });

  it('says that someone else changed the rule in between (412), does not overwrite it, and opens the version saved now', async () => {
    const user = userEvent.setup();
    const { sent } = renderRules(
      '/configuracion/politicas/reglas/a',
      admin,
      [rule('a', 'Planta')],
      (_, __, stored) => {
        // Someone else saved a new version first.
        stored[0] = rule('a', 'Planta sur', { version: 2, etag: '"etag-other"' });
        return { status: 412, body: { status: 412, code: 'ConcurrencyConflict' } };
      },
    );

    const name = await screen.findByLabelText(/^Nombre/);
    await user.clear(name);
    await user.type(name, 'Mía');
    await user.click(screen.getByRole('button', { name: 'Guardar regla' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Alguien cambió esta regla mientras la editabas, así que no se guardó lo tuyo.',
    );
    await user.click(screen.getByRole('button', { name: 'Abrir la versión actual' }));
    await waitFor(() => {
      expect(screen.getByLabelText(/^Nombre/)).toHaveValue('Planta sur');
    });
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(
      sent.filter(
        (request) => request.method === 'GET' && request.path === '/api/v1/verification-rules/a',
      ),
    ).toHaveLength(2);
  });

  it('asks to confirm the identity again when it expired while the person wrote (401)', async () => {
    const user = userEvent.setup();
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderRules('/configuracion/politicas/reglas/a', admin, [rule('a', 'Planta')], () => ({
      status: 401,
      body: { status: 401, code: 'ReauthenticationRequired' },
    }));

    await user.click(await screen.findByRole('button', { name: 'Guardar regla' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu confirmación de identidad venció mientras capturabas.',
    );
    await user.click(screen.getByRole('button', { name: 'Confirmar mi identidad' }));
    expect(assign).toHaveBeenCalledWith(
      '/api/v1/bff/login?returnUrl=%2Fconfiguracion%2Fpoliticas%2Freglas%2Fa&reauthenticate=true',
    );
  });

  it('puts a name already taken on the name', async () => {
    const user = userEvent.setup();
    renderRules('/configuracion/politicas/reglas/nueva', admin, [], () => ({
      status: 409,
      body: { status: 409, code: 'DuplicateVerificationRuleName' },
    }));

    await user.type(await screen.findByLabelText(/^Nombre/), 'Planta');
    await user.click(screen.getByRole('button', { name: 'Guardar regla' }));

    expect(await screen.findByLabelText(/^Nombre/)).toHaveAccessibleDescription(
      'Ya hay una regla con ese nombre. Elige otro.',
    );
  });

  it('shows each error of the API on its mode, or under the form', async () => {
    const user = userEvent.setup();
    renderRules('/configuracion/politicas/reglas/nueva', admin, [], () => ({
      status: 400,
      body: {
        status: 400,
        code: 'ValidationFailed',
        errors: {
          'expression.byWorkMode.Field.default.allOf[0].anyOf': ['El método no aplica en campo.'],
          failureAction: ['La única acción es Flag.'],
        },
      },
    }));

    await user.type(await screen.findByLabelText(/^Nombre/), 'Campo');
    await user.click(screen.getByRole('button', { name: 'Guardar regla' }));

    expect(
      await within(mode('En campo')).findByText('El método no aplica en campo.'),
    ).toBeInTheDocument();
    expect(
      within(mode('Presencial')).queryByText('El método no aplica en campo.'),
    ).not.toBeInTheDocument();
    expect(screen.getByText('La única acción es Flag.')).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent('En campo: El método no aplica en campo.');
  });
});
