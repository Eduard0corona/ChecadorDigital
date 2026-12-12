import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Employer.Manage') ? ['TenantAdmin'] : ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const hr = tenantSession([
  'Organization.View',
  'Organization.Manage',
  'Policy.View',
  'Policy.Manage',
]);
const admin = tenantSession([
  'Organization.View',
  'Organization.Manage',
  'Employer.Manage',
  'Policy.View',
  'Policy.Manage',
]);

/** An item of a list as far as the assistant reads it: its state. */
interface Item {
  id: string;
  status: 'Active' | 'Inactive';
}

/** What the fake API holds: the employers, the work sites and the templates of schedule by page. */
interface Store {
  employers: Item[];
  sites: Item[];
  schedulePages: Item[][];
}

/**
 * The app at a path against a fake API: GET /employers and GET /work-sites filter by `status` and cut at `limit`, as the API does; GET /work-schedules
 * answers one page per cursor. `failFirst` answers 403 to the first request of a path.
 */
function renderAssistant(
  path: string,
  session: ReturnType<typeof tenantSession>,
  store: Store,
  options: { failFirst?: string } = {},
) {
  const sent: URL[] = [];
  let failed = false;
  vi.stubGlobal('fetch', (url: string) => {
    const parsed = new URL(url, 'https://web.test');
    sent.push(parsed);
    const reply = (status: number, body: unknown) =>
      Promise.resolve(
        new Response(JSON.stringify(body), {
          status,
          headers: {
            'content-type': status < 400 ? 'application/json' : 'application/problem+json',
          },
        }),
      );

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply(200, session);
    }

    if (parsed.pathname === options.failFirst && !failed) {
      failed = true;
      return reply(403, { status: 403, code: 'Forbidden' });
    }

    const filtered = (items: Item[]) => {
      const status = parsed.searchParams.get('status');
      const limit = Number(parsed.searchParams.get('limit') ?? '50');
      return reply(200, {
        items: items.filter((item) => status === null || item.status === status).slice(0, limit),
        nextCursor: null,
      });
    };

    if (parsed.pathname === '/api/v1/employers') {
      return filtered(store.employers);
    }

    if (parsed.pathname === '/api/v1/work-sites') {
      return filtered(store.sites);
    }

    if (parsed.pathname === '/api/v1/work-schedules') {
      const index = Number(parsed.searchParams.get('cursor') ?? '0');
      return reply(200, {
        items: store.schedulePages[index] ?? [],
        nextCursor: index + 1 < store.schedulePages.length ? String(index + 1) : null,
      });
    }

    return reply(404, { status: 404, code: 'NotFound' });
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const empty = (): Store => ({ employers: [], sites: [], schedulePages: [[]] });

/** The steps of the assistant by their title, each with its state and its link. */
async function steps() {
  const list = await screen.findByRole('list', { name: 'Pasos para operar' });
  return within(list)
    .getAllByRole('listitem')
    .map((item) => ({
      title: within(item).getByRole('heading').textContent,
      item,
      link: within(item).queryByRole('link')?.getAttribute('href') ?? null,
    }));
}

/** The item of a step, by its place in the list. */
function stepAt(found: Awaited<ReturnType<typeof steps>>, index: number): HTMLElement {
  const step = found[index];
  if (step === undefined) {
    throw new Error(`No step ${String(index)}`);
  }

  return step.item;
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-090, the assistant of the administrator (RF-ADM-001, minimal)', () => {
  it('RF_ADM_001_CA2_the_list_says_the_agreement_is_pending_and_warns_what_the_record_loses_as_evidence', async () => {
    const { sent } = renderAssistant('/configuracion/asistente', admin, empty());

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Asistente de configuración' }),
    ).toBeVisible();
    // Nothing configured yet: each step waits for its screen.
    await waitFor(() => {
      expect(screen.getAllByText('Pendiente')).toHaveLength(4);
    });
    const ready = screen.getByRole('progressbar', { name: 'Listo para operar' });
    expect(ready).toHaveAttribute('value', '0');
    expect(ready).toHaveAttribute('max', '5');
    expect(screen.getByText(/^0\s?%\s·\s0 de 5$/)).toBeVisible();
    const found = await steps();
    expect(found.map(({ title, link }) => [title, link])).toEqual([
      ['Una razón social', '/configuracion/razones-sociales/nueva'],
      ['Un centro de trabajo', '/configuracion/centros/nuevo'],
      ['Un horario base', '/configuracion/horarios/nuevo'],
      ['El convenio publicado', null],
      ['Los trabajadores invitados', '/personas/nuevo'],
    ]);
    const agreement = stepAt(found, 3);
    expect(within(agreement).getByText('Pendiente: convenio')).toBeVisible();
    expect(
      within(agreement).getByText(
        'Sin convenio aceptado, el registro pierde fuerza como prueba (art. 132 fr. XXXIV).',
      ),
    ).toBeVisible();
    expect(within(stepAt(found, 0)).getByRole('link')).toHaveTextContent(
      'Agregar una razón social',
    );
    expect(within(stepAt(found, 4)).getByText('Pendiente')).toBeVisible();
    // It only asks whether one active employer and one active work site exist.
    for (const pathname of ['/api/v1/employers', '/api/v1/work-sites']) {
      const asked = sent.filter((url) => url.pathname === pathname);
      expect(asked.length).toBeGreaterThan(0);
      expect(asked.every((url) => url.search === '?status=Active&limit=1')).toBe(true);
    }
  });

  it('counts what the API holds: an active employer, an active schedule found on a later page, never an inactive work site', async () => {
    renderAssistant('/configuracion/asistente', admin, {
      employers: [
        { id: 'e1', status: 'Inactive' },
        { id: 'e2', status: 'Active' },
      ],
      sites: [{ id: 's1', status: 'Inactive' }],
      schedulePages: [[{ id: 'w1', status: 'Inactive' }], [{ id: 'w2', status: 'Active' }]],
    });

    expect(await screen.findByText(/^40\s?%\s·\s2 de 5$/)).toBeVisible();
    expect(screen.getByRole('progressbar', { name: 'Listo para operar' })).toHaveAttribute(
      'value',
      '2',
    );
    const found = await steps();
    expect(found.map(({ title, link }) => [title, link])).toEqual([
      ['Una razón social', '/configuracion/razones-sociales'],
      ['Un centro de trabajo', '/configuracion/centros/nuevo'],
      ['Un horario base', '/configuracion/horarios'],
      ['El convenio publicado', null],
      ['Los trabajadores invitados', '/personas/nuevo'],
    ]);
    expect(within(stepAt(found, 0)).getByText('Listo')).toBeVisible();
    expect(
      within(stepAt(found, 0)).getByText('Ya hay al menos una razón social activa.'),
    ).toBeVisible();
    expect(within(stepAt(found, 0)).getByRole('link')).toHaveTextContent(
      'Ver las razones sociales',
    );
    expect(within(stepAt(found, 1)).getByText('Pendiente')).toBeVisible();
    expect(within(stepAt(found, 2)).getByText('Listo')).toBeVisible();
  });

  it('says when a list could not be read, counts it as not done, and reads it again', async () => {
    const user = userEvent.setup();
    renderAssistant(
      '/configuracion/asistente',
      admin,
      { ...empty(), employers: [{ id: 'e1', status: 'Active' }] },
      { failFirst: '/api/v1/employers' },
    );

    const failed = stepAt(await steps(), 0);
    expect(await within(failed).findByText('No se pudo revisar')).toBeVisible();
    expect(within(failed).queryByRole('link')).not.toBeInTheDocument();
    expect(screen.getByRole('progressbar', { name: 'Listo para operar' })).toHaveAttribute(
      'value',
      '0',
    );

    await user.click(within(failed).getByRole('button', { name: 'Reintentar' }));

    expect(await within(failed).findByText('Listo')).toBeVisible();
    expect(screen.getByRole('progressbar', { name: 'Listo para operar' })).toHaveAttribute(
      'value',
      '1',
    );
  });

  it('takes a step up again: what its screen saved shows when the person comes back', async () => {
    const store = empty();
    const { router } = renderAssistant('/configuracion/asistente', admin, store);
    await waitFor(() => {
      expect(screen.getAllByText('Pendiente')).toHaveLength(4);
    });

    await router.navigate('/configuracion');
    expect(await screen.findByRole('heading', { level: 1, name: 'Configuración' })).toBeVisible();
    store.sites.push({ id: 's1', status: 'Active' });
    await router.navigate('/configuracion/asistente');

    const site = stepAt(await steps(), 1);
    expect(await within(site).findByText('Listo')).toBeVisible();
    expect(within(site).getByRole('link')).toHaveAttribute('href', '/configuracion/centros');
  });

  it('is the first screen the settings offer to the administrator, with what it is for', async () => {
    renderAssistant('/configuracion', admin, empty());
    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    const [first] = within(screens).getAllByRole('link');
    expect(first).toHaveAttribute('href', '/configuracion/asistente');
    expect(first).toHaveTextContent(
      'Lo mínimo para empezar a registrar jornadas y lo que todavía falta.',
    );
  });

  it('answers human resources that they have no access, and the settings do not offer it to them', async () => {
    const { router } = renderAssistant('/configuracion/asistente', hr, empty());
    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeVisible();

    await router.navigate('/configuracion');
    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    expect(
      within(screens)
        .getAllByRole('link')
        .map((link) => link.getAttribute('href')),
    ).not.toContain('/configuracion/asistente');
  });
});
