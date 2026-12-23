import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from './App';
import { browser } from './browser';
import { draftKey, saveDraft } from './drafts';
import { menu, menuFor } from './menu';
import { settingsFor, settingsScreens } from './settings';

/** The keys the tab holds, in the order of the storage. */
const storedKeys = () =>
  Array.from({ length: window.sessionStorage.length }, (_, index) =>
    window.sessionStorage.key(index),
  );

interface Answer {
  status: number;
  body?: unknown;
}

/** A session whose permissions are all held over others (a role of HR), unless the ones over others are given apart. */
const session = (
  permissions: string[],
  permissionsOverOthers = permissions,
  roles = ['HrGeneralist'],
) => ({
  status: 200,
  body: {
    userId: 'u',
    tenantId: 't',
    authenticatedAt: null,
    methods: ['pwd', 'mfa'],
    reauthValidUntil: null,
    roles,
    permissions,
    permissionsOverOthers,
  },
});

/** The app at a path, with the answers of the API by "METHOD path"; returns the requests it made. */
function renderApp(path: string, answers: Record<string, Answer>) {
  const requests: { method: string; url: string; headers: Headers }[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    requests.push({ method, url, headers: new Headers(init.headers) });
    const answer = answers[`${method} ${url}`] ?? {
      status: 404,
      body: { status: 404, code: 'NotFound' },
    };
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
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { requests, router };
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the menu (09 §3.5)', () => {
  it('shows only the sections whose permission the session holds', async () => {
    renderApp('/', { 'GET /api/v1/bff/session': session(['Report.View', 'PunchReview.View']) });

    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Inicio', 'Asistencia', 'Reportes', 'Descargas']);
  });

  it('never opens a section of HR with a permission the person holds only for themselves (a worker and their own reports)', async () => {
    renderApp('/', {
      'GET /api/v1/bff/session': session(
        ['Me.View', 'Report.View', 'Export.Authority'],
        [],
        ['Employee'],
      ),
    });

    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    // The downloads center is no section of HR: every person of the web follows there what they asked for (UX-113).
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Inicio', 'Descargas']);
  });

  it('names only permissions of the matrix (PermissionMatrix)', () => {
    // vitest runs from apps/web (in the DOM of the tests import.meta.url is not a file: URL).
    const permissions = readFileSync(
      resolve(
        process.cwd(),
        '../../src/BuildingBlocks/Jornada.SharedKernel/Authorization/Permissions.cs',
      ),
      'utf8',
    );
    const codes = new Set(
      [...permissions.matchAll(/new\("([A-Za-z.]+)"\)/g)].map((match) => match[1]),
    );
    expect(codes.size).toBeGreaterThan(40);
    const named = [
      ...menu.flatMap((item) => (item.permission === undefined ? [] : [item.permission].flat())),
      ...settingsScreens.map((screen) => screen.permission),
    ];
    expect(named.length).toBeGreaterThan(menu.length);
    for (const permission of named) {
      expect(codes).toContain(permission);
    }
  });

  it('gives Personas only to whoever reads the workers (Organization.Manage, as GET /employees asks)', async () => {
    renderApp('/', {
      'GET /api/v1/bff/session': session(
        ['Organization.View', 'Policy.View', 'Report.View'],
        undefined,
        ['Auditor'],
      ),
    });

    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Inicio', 'Reportes', 'Descargas']);
  });

  it('gives Configuración to whoever configures any of its screens, never the screens they only read (09 §3.5: the auditor; human resources and the policies)', async () => {
    renderApp('/configuracion', {
      'GET /api/v1/bff/session': session([
        'Organization.View',
        'Organization.Manage',
        'Policy.View',
        'Policy.Manage',
      ]),
    });

    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Inicio', 'Personas', 'Descargas', 'Configuración']);
    expect(within(nav).getByRole('link', { name: 'Configuración' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Configuración' }),
    ).toBeInTheDocument();
    const screens = screen.getByRole('navigation', { name: 'Pantallas de configuración' });
    expect(
      within(screens)
        .getAllByRole('link')
        .map((link) => link.getAttribute('href')),
    ).toEqual(['/configuracion/centros', '/configuracion/estructura', '/configuracion/horarios']);
    expect(within(screens).getByRole('link', { name: /Horarios/ })).toHaveTextContent(
      'Las plantillas de horario y a quién se asigna cada una.',
    );
  });

  it('lists every screen of the settings to the administrator, in the order of 09 §3.5', () => {
    expect(
      settingsFor(
        new Set([
          'Employer.Manage',
          'Organization.Manage',
          'Policy.Manage',
          'Policy.Configure',
          'AllowedIpRange.Manage',
          'Agreement.Manage',
        ]),
      ).map((screen) => screen.path),
    ).toEqual([
      '/configuracion/asistente',
      '/configuracion/razones-sociales',
      '/configuracion/centros',
      '/configuracion/red',
      '/configuracion/estructura',
      '/configuracion/horarios',
      '/configuracion/politicas',
      '/configuracion/convenio',
    ]);
    expect(settingsFor(new Set(['Organization.View', 'Policy.View']))).toEqual([]);
  });

  it('gives the start page and the downloads center to every session that is not only a worker, and the portal to whoever may record their own punch', () => {
    expect(menuFor(new Set()).map((item) => item.path)).toEqual(['/', '/reportes/descargas']);
    expect(menuFor(new Set(), new Set(['Punch.Record'])).map((item) => item.path)).toEqual(['/mi']);
    expect(
      menuFor(new Set(['Report.View']), new Set(['Punch.Record', 'Report.View'])).map(
        (item) => item.path,
      ),
    ).toEqual(['/', '/mi', '/reportes', '/reportes/descargas']);
  });

  it('gives a manager "Mi equipo hoy" instead of "Inicio" (09 §3.4, S19), and keeps "Inicio" next to it for whoever reads the organization', () => {
    expect(menuFor(new Set(['Team.View'])).map((item) => item.path)).toEqual([
      '/equipo',
      '/reportes/descargas',
    ]);
    expect(menuFor(new Set(['Team.View', 'Organization.View'])).map((item) => item.path)).toEqual([
      '/',
      '/equipo',
      '/reportes/descargas',
    ]);
    // Team.View held only for themselves opens nothing of the team.
    expect(
      menuFor(new Set(), new Set(['Team.View', 'Punch.Record'])).map((item) => item.path),
    ).toEqual(['/mi']);
  });

  it('takes a manager from the start page to "Mi equipo hoy" (S19: otherwise Team.View → UX-050)', async () => {
    const { router } = renderApp('/', {
      'GET /api/v1/bff/session': session(
        ['Team.View', 'Team.Export', 'Report.View', 'Punch.Record'],
        ['Team.View', 'Team.Export', 'Report.View'],
        ['Manager', 'Employee'],
      ),
    });

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Mi equipo hoy' }),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/equipo');
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Mi equipo hoy', 'Mi jornada', 'Reportes', 'Descargas']);
  });

  it('gives a worker only their portal (09 §3.4 [WT]): the start page takes them to "Mi jornada"', async () => {
    const { router } = renderApp('/', {
      'GET /api/v1/bff/session': session(['Me.View', 'Punch.Record'], [], ['Employee']),
    });

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Mi jornada' }),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/mi');
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Mi jornada']);
  });

  it('gives whoever manages others and records their own punch both the start page and their portal', async () => {
    renderApp('/', {
      'GET /api/v1/bff/session': session(
        ['Punch.Record', 'Report.View'],
        ['Report.View'],
        ['Employee', 'HrGeneralist'],
      ),
    });

    expect(await screen.findByRole('heading', { level: 1, name: 'Inicio' })).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Inicio', 'Mi jornada', 'Reportes', 'Descargas']);
  });
});

describe('the session of the BFF', () => {
  it('starts the sign-in when there is none and comes back to the same route', async () => {
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderApp('/reportes?periodo=2026-11', { 'GET /api/v1/bff/session': { status: 401 } });

    await waitFor(() => {
      expect(assign).toHaveBeenCalledWith(
        '/api/v1/bff/login?returnUrl=%2Freportes%3Fperiodo%3D2026-11',
      );
    });
    expect(screen.getByRole('status')).toHaveTextContent('Cargando tu sesión…');
  });

  it('shows the error with its support code when the session cannot be read, and retries', async () => {
    const { requests } = renderApp('/', {
      'GET /api/v1/bff/session': {
        status: 503,
        body: {
          status: 503,
          code: 'ServiceUnavailable',
          traceId: '4bf92f3577b34da6a3ce929d0e0e4736',
        },
      },
    });

    expect(await screen.findByRole('alert', {}, { timeout: 5000 })).toHaveTextContent(
      'Código: 4BF9-2F35',
    );
    const before = requests.length;
    screen.getByRole('button', { name: 'Reintentar' }).click();
    await waitFor(() => {
      expect(requests.length).toBeGreaterThan(before);
    });
  });

  it('signs out with X-CSRF and goes to the end of the session of the provider, leaving no draft behind in the tab', async () => {
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    saveDraft({ tenantId: 't', userId: 'u' }, 'correction.reject:c1', {
      comment: 'Salí a las 19:30.',
    });
    const { requests } = renderApp('/', {
      'GET /api/v1/bff/session': session([]),
      'POST /api/v1/bff/logout': {
        status: 200,
        body: { endSessionUrl: 'https://id.jornada.test/connect/endsession?id_token_hint=x' },
      },
    });

    (await screen.findByRole('button', { name: 'Cerrar sesión' })).click();

    await waitFor(() => {
      expect(assign).toHaveBeenCalledWith(
        'https://id.jornada.test/connect/endsession?id_token_hint=x',
      );
    });
    expect(requests.find((request) => request.method === 'POST')?.headers.get('X-CSRF')).toBe('1');
    expect(window.sessionStorage.length).toBe(0);
  });

  it('keeps in the tab only the young drafts of the person of the session (09 §2.5): another person signed in on it never finds theirs', async () => {
    const fields = { comment: 'Salí a las 19:30.' };
    saveDraft({ tenantId: 't', userId: 'u' }, 'correction.reject:c1', fields);
    saveDraft({ tenantId: 't', userId: 'u' }, 'correction.reject:c2', fields, 0);
    saveDraft({ tenantId: 't', userId: 'otra' }, 'correction.reject:c1', fields);
    saveDraft({ tenantId: 'otro', userId: 'u' }, 'correction.reject:c1', fields);
    renderApp('/', { 'GET /api/v1/bff/session': session([]) });

    expect(await screen.findByRole('button', { name: 'Cerrar sesión' })).toBeVisible();
    await waitFor(() => {
      expect(storedKeys()).toEqual([
        draftKey({ tenantId: 't', userId: 'u' }, 'correction.reject:c1'),
      ]);
    });
  });
});

describe('the routes', () => {
  it('opens a section the session may see', async () => {
    renderApp('/reportes', { 'GET /api/v1/bff/session': session(['Report.View']) });

    expect(await screen.findByRole('heading', { level: 1, name: 'Reportes' })).toBeInTheDocument();
  });

  it('answers the informative page to a worker who opens a section of HR with a permission held only for themselves', async () => {
    renderApp('/autoridad', {
      'GET /api/v1/bff/session': session(['Export.Authority'], [], ['Employee']),
    });

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
  });

  it('answers the informative page of 09 §2.5 to a section opened by a link without its permission', async () => {
    // The auditor reads the policies, but the settings are for whoever configures them (09 §3.5).
    renderApp('/configuracion', {
      'GET /api/v1/bff/session': session(['Policy.View', 'Report.View']),
    });

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
    expect(
      screen.getByText('No tienes acceso a esta sección. Si crees que es un error, habla con RH.'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Configuración' })).not.toBeInTheDocument();
  });

  it("answers the informative page to the portal opened without the permission to record one's own punch", async () => {
    renderApp('/mi', { 'GET /api/v1/bff/session': session(['Report.View']) });

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Mi jornada' })).not.toBeInTheDocument();
  });

  it('answers its own 404 to a route that does not exist, with the way back', async () => {
    renderApp('/no-existe', { 'GET /api/v1/bff/session': session([]) });

    expect(
      await screen.findByRole('heading', { name: 'No encontramos esta página' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Ir al inicio' })).toHaveAttribute('href', '/');
  });

  it('lets the keyboard skip to the content', async () => {
    renderApp('/', { 'GET /api/v1/bff/session': session([]) });

    expect(await screen.findByRole('link', { name: 'Saltar al contenido' })).toHaveAttribute(
      'href',
      '#content',
    );
    expect(document.getElementById('content')?.tagName).toBe('MAIN');
  });
});
