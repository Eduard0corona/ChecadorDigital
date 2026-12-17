import type { ExportFileView, ExportSummary, ExportView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';

const ME = '0190a000-0000-7000-8000-000000000001';
const OTHER = '0190a000-0000-7000-8000-000000000002';

/** A session of the tenant with the permissions given, over others; `own` are the ones the person holds only for themselves. */
const tenantSession = (roles: string[], permissions: string[], own: string[] = []) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: '2999-01-01T00:00:00Z',
  roles,
  permissions: [...permissions, ...own],
  permissionsOverOthers: permissions,
});
const hr = tenantSession(['HR'], ['Organization.View', 'Organization.Manage', 'Export.Authority']);
// A person of the web whose permissions open no section of the downloads (09 §3.5: the downloads center is of every person of the web).
const auditor = tenantSession(['Auditor'], ['Organization.View', 'Report.View']);
const worker = tenantSession(['Employee'], [], ['Me.View', 'Punch.Record']);
const platform = tenantSession(['PlatformSupport'], ['Platform.View']);

const QUEUED = '0190a000-0000-7000-8000-0000000000f1';
const RUNNING = '0190a000-0000-7000-8000-0000000000f2';
const COMPLETED = '0190a000-0000-7000-8000-0000000000f3';
const EXPIRED = '0190a000-0000-7000-8000-0000000000f4';
const FAILED = '0190a000-0000-7000-8000-0000000000f5';
const CANCELLED = '0190a000-0000-7000-8000-0000000000f6';
const QUEUED_OF_OTHER = '0190a000-0000-7000-8000-0000000000f7';
const PACKAGE_HASH = 'a'.repeat(64);
const CSV_HASH = 'c'.repeat(64);

/** An export of the list, asked for by the person of the session on 9-dic at 10:05 in Mexico City (16:05 UTC). */
const summary = (exportId: string, overrides: Partial<ExportSummary> = {}): ExportSummary => ({
  exportId,
  kind: 'Authority',
  reportCode: null,
  status: 'Queued',
  reasonCode: 'Inspection',
  from: '2026-11-01',
  to: '2026-11-30',
  requestedAt: '2026-12-09T16:05:00Z',
  requestedBy: { userId: ME, displayName: 'Ana López' },
  expiresAt: '2026-12-16T16:05:00Z',
  filesAvailable: false,
  verificationCode: null,
  manifestSha256: null,
  rowCount: null,
  errorCode: null,
  ...overrides,
});

const completed = summary(COMPLETED, {
  status: 'Completed',
  filesAvailable: true,
  manifestSha256: PACKAGE_HASH,
  rowCount: 1200,
});

const files: ExportFileView[] = [
  {
    fileId: 'registros.csv',
    name: 'registros.csv',
    sha256: CSV_HASH,
    sizeBytes: '19293798',
    contentType: 'text/csv',
  },
  {
    fileId: 'manifest.json',
    name: 'manifest.json',
    sha256: 'd'.repeat(64),
    sizeBytes: 812,
    contentType: 'application/json',
  },
];

/** The page of an export, with the scope of an authority export. */
const view = (
  exportSummary: ExportSummary,
  exportFiles: ExportFileView[] = [],
  overrides: Partial<ExportView> = {},
): ExportView => ({
  summary: exportSummary,
  authority: {
    employerId: '0190a000-0000-7000-8000-0000000000e1',
    workSiteIds: [],
    employeeIds: [],
    includeSensitive: { coordinates: true, selfies: false },
    templateId: null,
    reference: 'Orden STPS/123/2026',
  },
  startedAt: null,
  completedAt: exportSummary.status === 'Completed' ? '2026-12-09T16:07:30Z' : null,
  cutoff: null,
  manifestKid: null,
  files: exportFiles,
  ...overrides,
});

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
  headers: Headers;
}

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

type Answer = Reply | 'offline' | undefined;

interface Api {
  /** GET /exports, by its query (filters, cursor). */
  list?: (search: URLSearchParams) => Reply;
  /** GET /exports/{exportId}; 404 for any other. */
  exports?: Record<string, ExportView>;
  /** POST …/download-links, for each attempt; by default a link of 24 hours from now with a token of its attempt. */
  link?: (attempt: number) => Answer;
  /** POST …/cancel, for each attempt; by default the export cancelled. */
  cancel?: (attempt: number) => Answer;
}

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/** The app at `path` against a fake API of the exports. */
function renderDownloads(
  session: ReturnType<typeof tenantSession>,
  api: Api = {},
  path = '/reportes/descargas',
) {
  const sent: Sent[] = [];
  let links = 0;
  let cancels = 0;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    sent.push({
      method,
      path: parsed.pathname,
      search: parsed.searchParams,
      headers: new Headers(init.headers),
    });
    const reply = (answer: Answer, fallback: () => Reply) => {
      if (answer === 'offline') {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      const { status, body, headers: extra = {} } = answer ?? fallback();
      const json = body === undefined ? null : JSON.stringify(body);
      const headers = new Headers({
        ...(json === null
          ? {}
          : { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' }),
        ...extra,
      });
      return Promise.resolve(new Response(json, { status, headers }));
    };
    const notFound = (): Reply => ({ status: 404, body: { status: 404, code: 'NotFound' } });

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session }, notFound);
    }

    if (parsed.pathname === '/api/v1/exports' && method === 'GET') {
      return reply(
        api.list?.(parsed.searchParams) ?? { status: 200, body: { items: [], nextCursor: null } },
        notFound,
      );
    }

    const linkPath = /^\/api\/v1\/exports\/([^/]+)\/files\/([^/]+)\/download-links$/.exec(
      parsed.pathname,
    );
    if (linkPath !== null && method === 'POST') {
      links += 1;
      const attempt = links;
      return reply(api.link?.(attempt), () => ({
        status: 200,
        body: {
          downloadUrl: `/api/v1/exports/${linkPath[1] ?? ''}/files/${linkPath[2] ?? ''}/content?token=opaco-${String(attempt)}`,
          expiresAt: new Date(Date.now() + 24 * 3_600_000).toISOString(),
        },
      }));
    }

    const cancelPath = /^\/api\/v1\/exports\/([^/]+)\/cancel$/.exec(parsed.pathname);
    if (cancelPath !== null && method === 'POST') {
      cancels += 1;
      const exportId = cancelPath[1] ?? '';
      return reply(api.cancel?.(cancels), () => ({
        status: 200,
        body: view(summary(exportId, { status: 'Cancelled' })),
      }));
    }

    const exportPath = /^\/api\/v1\/exports\/([^/]+)$/.exec(parsed.pathname);
    if (exportPath !== null && method === 'GET') {
      const found = api.exports?.[decodeURIComponent(exportPath[1] ?? '')];
      return reply(found === undefined ? undefined : { status: 200, body: found }, notFound);
    }

    return reply(undefined, notFound);
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const listRequests = (sent: Sent[]) =>
  sent.filter((request) => request.method === 'GET' && request.path === '/api/v1/exports');

const linkRequests = (sent: Sent[]) =>
  sent.filter((request) => request.path.endsWith('/download-links'));

const cancelRequests = (sent: Sent[]) => sent.filter((request) => request.path.endsWith('/cancel'));

const page = (items: ExportSummary[], nextCursor: string | null = null): Reply => ({
  status: 200,
  body: { items, nextCursor },
});

const table = () =>
  screen.findByRole('table', { name: 'Exportaciones, de la más reciente a la más antigua' });

/** The row of an export in the list, by its folio. */
const rowOf = (folio: string) => {
  const row = screen.getByText(folio).closest('tr');
  if (row === null) {
    throw new Error(`No row for ${folio}`);
  }

  return row;
};

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the menu (09 §3.5: "Reportes — … Descargas")', () => {
  it('offers "Descargas" to every person of the web, whatever their permissions, and it opens on the downloads center', async () => {
    const { sent } = renderDownloads(auditor);

    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).getByRole('link', { name: 'Descargas' })).toHaveAttribute(
      'href',
      '/reportes/descargas',
    );
    expect(within(nav).getByRole('link', { name: 'Descargas' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Centro de descargas' }),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(listRequests(sent)).toHaveLength(1);
    });
  });

  it.each([
    ['a worker only (09 §3.4 [WT])', worker],
    ['the platform, whose session acts on no tenant', platform],
  ])('never shows it to %s, and its page answers "Sin acceso"', async (_who, session) => {
    const { sent } = renderDownloads(session);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
    ).toBeInTheDocument();
    const nav = screen.getByRole('navigation', { name: 'Menú principal' });
    expect(within(nav).queryByRole('link', { name: 'Descargas' })).not.toBeInTheDocument();
    expect(listRequests(sent)).toEqual([]);
  });
});

describe('UX-113, the list of the exports (RF-REP-012, D39)', () => {
  it('shows each export with who asked for it and when, its status in words, until when its files live and its folio', async () => {
    const { sent } = renderDownloads(hr, {
      list: () =>
        page([
          summary(QUEUED),
          summary(RUNNING, {
            status: 'Running',
            requestedBy: { userId: OTHER, displayName: 'Laura Méndez' },
          }),
          completed,
          summary(EXPIRED, {
            status: 'Completed',
            filesAvailable: false,
            requestedBy: { userId: OTHER, displayName: null },
          }),
          summary(FAILED, { status: 'Failed', errorCode: 'ExportFailed' }),
          summary(CANCELLED, { status: 'Cancelled' }),
        ]),
    });

    const exports = await table();
    expect(
      within(exports)
        .getAllByRole('columnheader')
        .map((header) => header.textContent),
    ).toEqual(['Exportación', 'Pedida por', 'Estado', 'Folio', 'Acciones']);
    expect(within(exports).getAllByRole('row')).toHaveLength(7);

    const queued = rowOf(QUEUED);
    expect(within(queued).getByRole('rowheader')).toHaveTextContent(
      'Exportación para la autoridadDel 01/11/2026 al 30/11/2026',
    );
    expect(queued).toHaveTextContent('Tú');
    expect(queued).toHaveTextContent('09/12/2026 a las 10:05');
    expect(queued).toHaveTextContent('En cola');
    expect(queued).not.toHaveTextContent('Archivo disponible');
    expect(
      within(queued).getByRole('link', {
        name: 'Ver detalle de la exportación pedida el 09/12/2026 a las 10:05',
      }),
    ).toHaveAttribute('href', `/reportes/descargas/${QUEUED}`);

    expect(rowOf(RUNNING)).toHaveTextContent('Laura Méndez');
    expect(rowOf(RUNNING)).toHaveTextContent('Generando');

    const done = rowOf(COMPLETED);
    expect(done).toHaveTextContent('Lista');
    expect(done).toHaveTextContent('Archivo disponible hasta el 16/12/2026 a las 10:05');
    expect(done).toHaveTextContent(PACKAGE_HASH);
    expect(
      within(done).getByRole('button', {
        name: 'Copiar el hash del paquete de la exportación pedida el 09/12/2026 a las 10:05',
      }),
    ).toBeInTheDocument();

    // Complete, but its files lived their 7 days: the status says so instead of "Lista".
    const expired = rowOf(EXPIRED);
    expect(expired).toHaveTextContent('Caducada');
    expect(expired).not.toHaveTextContent('Lista');
    expect(expired).toHaveTextContent('Alguien que ya no está en tu organización');
    expect(expired).not.toHaveTextContent('Archivo disponible');

    expect(rowOf(FAILED)).toHaveTextContent('Falló');
    expect(rowOf(CANCELLED)).toHaveTextContent('Cancelada');
    // The status is a word next to its icon, never a color alone (09 §2.4).
    expect(
      within(rowOf(CANCELLED)).getByText('Cancelada').closest('[data-status]'),
    ).toHaveAttribute('data-status', 'invalid');

    // Only the own export that waits in the queue may be cancelled.
    expect(screen.getAllByRole('button', { name: /^Cancelar la exportación/ })).toHaveLength(1);
    expect(
      within(queued).getByRole('button', { name: /^Cancelar la exportación/ }),
    ).toBeInTheDocument();
    expect(screen.getByText(/se actualiza sola cada 30 segundos/)).toBeInTheDocument();
    expect(screen.getByText(/Las fechas y horas son de la Ciudad de México\./)).toBeInTheDocument();

    // WCAG 2.5.3 (axe label-content-name-mismatch, E2E of #312): the name of each link and button of a row starts with its visible words.
    for (const control of within(exports).getAllByRole('link')) {
      expect(control.getAttribute('aria-label') ?? '').toMatch(
        new RegExp(`^${control.textContent}`),
      );
    }
    for (const control of within(exports).getAllByRole('button', { name: /^Cancelar/ })) {
      expect(control.getAttribute('aria-label') ?? '').toMatch(
        new RegExp(`^${control.textContent}`),
      );
    }

    const [request] = listRequests(sent);
    expect(request?.search.get('limit')).toBe('50');
    expect(request?.search.has('cursor')).toBe(false);
  });

  it('reads the list again on "Actualizar"', async () => {
    const user = userEvent.setup();
    let status = 'Queued';
    const { sent } = renderDownloads(hr, { list: () => page([summary(QUEUED, { status })]) });

    await table();
    expect(rowOf(QUEUED)).toHaveTextContent('En cola');
    status = 'Running';
    await user.click(screen.getByRole('button', { name: 'Actualizar' }));

    await waitFor(() => {
      expect(rowOf(QUEUED)).toHaveTextContent('Generando');
    });
    expect(listRequests(sent)).toHaveLength(2);
  });

  it('says that there is nothing yet, with the way to ask for an export to whoever may', async () => {
    renderDownloads(hr);

    expect(await screen.findByText('Sin archivos todavía')).toBeInTheDocument();
    expect(screen.getByText('Aquí aparecerán los archivos que generes.')).toBeInTheDocument();
    expect(
      screen.getByRole('link', { name: 'Pedir una exportación para la autoridad' }),
    ).toHaveAttribute('href', '/autoridad');
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('offers no way to ask for an export to whoever may not, and says when the filters leave nothing', async () => {
    const user = userEvent.setup();
    const { sent } = renderDownloads(auditor);

    expect(await screen.findByText('Sin archivos todavía')).toBeInTheDocument();
    expect(
      screen.queryByRole('link', { name: 'Pedir una exportación para la autoridad' }),
    ).not.toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText('Estado'), 'Lista');

    expect(
      await screen.findByText('Ninguna exportación coincide con los filtros'),
    ).toBeInTheDocument();
    const last = listRequests(sent).at(-1);
    expect(last?.search.get('status')).toBe('Completed');
    expect(last?.search.has('kind')).toBe(false);
    await user.selectOptions(screen.getByLabelText('Tipo'), 'Exportación para la autoridad');
    await waitFor(() => {
      expect(listRequests(sent).at(-1)?.search.get('kind')).toBe('Authority');
    });
  });

  it('loads the next page with the cursor of the API ("Cargar más")', async () => {
    const user = userEvent.setup();
    const { sent } = renderDownloads(hr, {
      list: (search) =>
        search.get('cursor') === 'pagina-2'
          ? page([summary(RUNNING, { status: 'Running' })])
          : page([summary(QUEUED)], 'pagina-2'),
    });

    await table();
    expect(screen.queryByText(RUNNING)).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cargar más' }));

    expect(await screen.findByText(RUNNING)).toBeInTheDocument();
    expect(screen.getByText(QUEUED)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cargar más' })).not.toBeInTheDocument();
    const [first, second] = listRequests(sent);
    expect(first?.search.has('cursor')).toBe(false);
    expect(second?.search.get('cursor')).toBe('pagina-2');
    expect(second?.search.get('limit')).toBe('50');
  });

  it('copies the folio and says "Copiado" in a live region', async () => {
    const user = userEvent.setup();
    renderDownloads(hr, { list: () => page([summary(QUEUED)]) });

    await table();
    const row = rowOf(QUEUED);
    await user.click(
      within(row).getByRole('button', {
        name: 'Copiar el folio de la exportación pedida el 09/12/2026 a las 10:05',
      }),
    );

    const copied = await within(row).findByText('Copiado');
    expect(copied).toHaveAttribute('aria-live', 'polite');
    expect(await navigator.clipboard.readText()).toBe(QUEUED);
  });
});

describe('the download of a file (D39: the file lives 7 days, its link 24 hours at most)', () => {
  it('opens an export from the list and downloads a file with the link the API issues, which serves again while it lives', async () => {
    const user = userEvent.setup();
    const download = vi.spyOn(browser, 'download').mockImplementation(() => undefined);
    const { sent, router } = renderDownloads(hr, {
      list: () => page([completed]),
      exports: { [COMPLETED]: view(completed, files) },
    });

    await table();
    await user.click(
      screen.getByRole('link', {
        name: 'Ver detalle de la exportación pedida el 09/12/2026 a las 10:05',
      }),
    );

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Exportación para la autoridad' }),
    ).toBeInTheDocument();
    // Only the id in the address: no name, no reference (SEC-047).
    expect(`${router.state.location.pathname}${router.state.location.search}`).toBe(
      `/reportes/descargas/${COMPLETED}`,
    );
    expect(screen.getByText('Inspección')).toBeInTheDocument();
    expect(screen.getByText('Orden STPS/123/2026')).toBeInTheDocument();
    expect(screen.getByText('Coordenadas exactas')).toBeInTheDocument();
    expect(screen.getByText('16/12/2026 a las 10:05')).toBeInTheDocument();
    const filesTable = screen.getByRole('table', {
      name: 'Archivos de la exportación con su tamaño y su SHA-256',
    });
    const csv = within(filesTable).getByRole('row', { name: /registros\.csv/ });
    expect(csv).toHaveTextContent('18.4 MB');
    expect(csv).toHaveTextContent(CSV_HASH);
    expect(
      within(csv).getByRole('button', { name: 'Copiar el SHA-256 de registros.csv' }),
    ).toBeInTheDocument();
    expect(within(filesTable).getByRole('row', { name: /manifest\.json/ })).toHaveTextContent(
      '812 B',
    );

    await user.click(within(csv).getByRole('button', { name: 'Descargar registros.csv' }));

    await waitFor(() => {
      expect(download).toHaveBeenCalledWith(
        `/api/v1/exports/${COMPLETED}/files/registros.csv/content?token=opaco-1`,
      );
    });
    const [request] = linkRequests(sent);
    expect(request?.method).toBe('POST');
    expect(request?.path).toBe(`/api/v1/exports/${COMPLETED}/files/registros.csv/download-links`);
    expect(request?.search.toString()).toBe('');
    const started = within(csv).getByText(/^Descargando registros\.csv\./);
    expect(started).toHaveAttribute('role', 'status');
    expect(started).toHaveTextContent(
      /^Descargando registros\.csv\. El enlace sirve hasta el \d{2}\/\d{2}\/\d{4} a las \d{2}:\d{2}; después, genera uno nuevo\.$/,
    );

    await user.click(within(csv).getByRole('button', { name: 'Descargar registros.csv' }));
    expect(download).toHaveBeenCalledTimes(2);
    expect(download).toHaveBeenLastCalledWith(
      `/api/v1/exports/${COMPLETED}/files/registros.csv/content?token=opaco-1`,
    );
    expect(linkRequests(sent)).toHaveLength(1);
  });

  it('asks to confirm the identity when the link of an authority export needs it, comes back to this export, and nothing was issued', async () => {
    const user = userEvent.setup();
    const download = vi.spyOn(browser, 'download').mockImplementation(() => undefined);
    const assign = vi.spyOn(browser, 'assign').mockImplementation(() => undefined);
    renderDownloads(
      hr,
      {
        exports: { [COMPLETED]: view(completed, files) },
        link: () => ({ status: 401, body: { status: 401, code: 'ReauthenticationRequired' } }),
      },
      `/reportes/descargas/${COMPLETED}`,
    );

    await user.click(await screen.findByRole('button', { name: 'Descargar registros.csv' }));

    expect(
      await screen.findByRole('heading', { name: 'Confirma tu identidad' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent(
      'Descargar una exportación para la autoridad pide que hayas iniciado sesión hace poco, así que no se generó ningún enlace.',
    );
    await user.click(screen.getByRole('button', { name: 'Confirmar mi identidad' }));
    expect(assign).toHaveBeenCalledWith(
      `/api/v1/bff/login?returnUrl=%2Freportes%2Fdescargas%2F${COMPLETED}&reauthenticate=true`,
    );
    expect(download).not.toHaveBeenCalled();
  });

  it('says that the file is no longer kept when the API answers 409 ExportFileExpired, and reads the export again', async () => {
    const user = userEvent.setup();
    const download = vi.spyOn(browser, 'download').mockImplementation(() => undefined);
    const { sent } = renderDownloads(
      hr,
      {
        exports: { [COMPLETED]: view(completed, files) },
        link: () => ({ status: 409, body: { status: 409, code: 'ExportFileExpired' } }),
      },
      `/reportes/descargas/${COMPLETED}`,
    );

    await user.click(await screen.findByRole('button', { name: 'Descargar registros.csv' }));

    const csv = screen.getByRole('row', { name: /registros\.csv/ });
    expect(await within(csv).findByRole('alert')).toHaveTextContent(
      'El archivo ya no está disponible (se conserva 7 días). Para descargarlo, pide la exportación otra vez.',
    );
    expect(within(csv).getByText('Ya no se puede descargar')).toBeInTheDocument();
    expect(
      within(csv).queryByRole('button', { name: 'Descargar registros.csv' }),
    ).not.toBeInTheDocument();
    await waitFor(() => {
      expect(
        sent.filter((request) => request.path === `/api/v1/exports/${COMPLETED}`),
      ).toHaveLength(2);
    });
    expect(download).not.toHaveBeenCalled();
  });

  it('says that the link expired, by the clock of the server, and generates a new one ("Generar enlace nuevo")', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-09T18:00:00Z'));
    const user = userEvent.setup();
    const download = vi.spyOn(browser, 'download').mockImplementation(() => undefined);
    const { sent } = renderDownloads(
      hr,
      { exports: { [COMPLETED]: view(completed, files) } },
      `/reportes/descargas/${COMPLETED}`,
    );

    await user.click(await screen.findByRole('button', { name: 'Descargar registros.csv' }));
    const csv = screen.getByRole('row', { name: /registros\.csv/ });
    expect(await within(csv).findByText(/^Descargando registros\.csv\./)).toHaveTextContent(
      'El enlace sirve hasta el 10/12/2026 a las 12:00',
    );

    // A minute before the link expires it is taken as expired: a click at the edge never lands on the 410 of the API.
    vi.setSystemTime(new Date('2026-12-10T17:59:30Z'));
    await user.click(within(csv).getByRole('button', { name: 'Descargar registros.csv' }));

    expect(await within(csv).findByRole('alert')).toHaveTextContent(
      'El enlace caducó. Genera uno nuevo para descargar registros.csv.',
    );
    expect(download).toHaveBeenCalledTimes(1);
    expect(linkRequests(sent)).toHaveLength(1);
    const regenerate = within(csv).getByRole('button', {
      name: 'Generar enlace nuevo para descargar registros.csv',
    });
    expect(regenerate).toHaveTextContent('Generar enlace nuevo');
    await user.click(regenerate);

    await waitFor(() => {
      expect(download).toHaveBeenLastCalledWith(
        `/api/v1/exports/${COMPLETED}/files/registros.csv/content?token=opaco-2`,
      );
    });
    expect(linkRequests(sent)).toHaveLength(2);
    expect(within(csv).getByText(/^Descargando registros\.csv\./)).toHaveTextContent(
      'El enlace sirve hasta el 11/12/2026 a las 11:59',
    );
  });

  it('offers no download once the files lived their 7 days, and says so', async () => {
    const expired = summary(EXPIRED, { status: 'Completed', filesAvailable: false });
    renderDownloads(
      hr,
      { exports: { [EXPIRED]: view(expired, files) } },
      `/reportes/descargas/${EXPIRED}`,
    );

    expect(
      await screen.findByText(
        'Sus archivos ya no están disponibles: se conservan 7 días. Para descargarla, pide la exportación otra vez.',
      ),
    ).toBeInTheDocument();
    expect(screen.getAllByText('Caducada').length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: /^Descargar/ })).not.toBeInTheDocument();
    expect(screen.getAllByText('Ya no se puede descargar')).toHaveLength(2);
  });

  it('says when the export does not exist or the person does not see it (404)', async () => {
    renderDownloads(hr, {}, `/reportes/descargas/${QUEUED}`);

    expect(await screen.findByText('No encontramos esa exportación')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Volver al centro de descargas' })).toHaveAttribute(
      'href',
      '/reportes/descargas',
    );
  });
});

describe('the cancellation (07: POST /exports/{exportId}/cancel, only the requester while it waits)', () => {
  it('cancels the own export that waits in the queue, with the same Idempotency-Key when asked again after the network failed', async () => {
    const user = userEvent.setup();
    let cancelled = false;
    const { sent } = renderDownloads(hr, {
      list: () =>
        page([
          summary(QUEUED, { status: cancelled ? 'Cancelled' : 'Queued' }),
          summary(QUEUED_OF_OTHER, { requestedBy: { userId: OTHER, displayName: 'Laura Méndez' } }),
          summary(RUNNING, { status: 'Running' }),
        ]),
      cancel: (attempt) => {
        if (attempt === 1) {
          return 'offline';
        }

        cancelled = true;
        return undefined;
      },
    });

    await table();
    expect(
      within(rowOf(QUEUED_OF_OTHER)).queryByRole('button', { name: /^Cancelar/ }),
    ).not.toBeInTheDocument();
    expect(
      within(rowOf(RUNNING)).queryByRole('button', { name: /^Cancelar/ }),
    ).not.toBeInTheDocument();
    await user.click(
      within(rowOf(QUEUED)).getByRole('button', {
        name: 'Cancelar la exportación pedida el 09/12/2026 a las 10:05',
      }),
    );

    const question = await screen.findByRole('heading', {
      name: '¿Cancelar la exportación pedida el 09/12/2026 a las 10:05?',
    });
    await waitFor(() => {
      expect(question).toHaveFocus();
    });
    expect(cancelRequests(sent)).toEqual([]);
    await user.click(screen.getByRole('button', { name: 'Sí, cancelar la exportación' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Sin conexión. No sabemos si se canceló',
    );
    await user.click(screen.getByRole('button', { name: 'Sí, cancelar la exportación' }));

    const done = await screen.findByText(
      `Cancelamos la exportación pedida el 09/12/2026 a las 10:05. Folio: ${QUEUED}.`,
    );
    await waitFor(() => {
      expect(done).toHaveFocus();
    });
    await waitFor(() => {
      expect(rowOf(QUEUED)).toHaveTextContent('Cancelada');
    });
    const [first, second] = cancelRequests(sent);
    expect(cancelRequests(sent)).toHaveLength(2);
    expect(first?.path).toBe(`/api/v1/exports/${QUEUED}/cancel`);
    expect(first?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(second?.headers.get('Idempotency-Key')).toBe(first?.headers.get('Idempotency-Key'));
    expect(
      screen.queryByRole('button', { name: /^Cancelar la exportación/ }),
    ).not.toBeInTheDocument();
  });

  it('says that the export is no longer in the queue when the API answers 409, and reads the list again', async () => {
    const user = userEvent.setup();
    const { sent } = renderDownloads(hr, {
      list: () => page([summary(QUEUED)]),
      cancel: () => ({ status: 409, body: { status: 409, code: 'InvalidStateTransition' } }),
    });

    await table();
    await user.click(
      screen.getByRole('button', {
        name: 'Cancelar la exportación pedida el 09/12/2026 a las 10:05',
      }),
    );
    await user.click(await screen.findByRole('button', { name: 'Sí, cancelar la exportación' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'La exportación ya no está en cola: empezó a generarse o terminó, así que no se canceló.',
    );
    expect(
      screen.queryByRole('button', { name: 'Sí, cancelar la exportación' }),
    ).not.toBeInTheDocument();
    await waitFor(() => {
      expect(listRequests(sent)).toHaveLength(2);
    });
    await user.click(screen.getByRole('button', { name: 'Cerrar' }));
    expect(
      screen.queryByRole('heading', { name: /^¿Cancelar la exportación/ }),
    ).not.toBeInTheDocument();
  });

  it('lets the person ask again when the first cancellation of the key is still running (409 Conflict with Retry-After, 07 §1.4)', async () => {
    const user = userEvent.setup();
    let cancelled = false;
    const { sent } = renderDownloads(hr, {
      list: () => page([summary(QUEUED, { status: cancelled ? 'Cancelled' : 'Queued' })]),
      cancel: (attempt) => {
        if (attempt === 1) {
          return 'offline';
        }

        if (attempt === 2) {
          return {
            status: 409,
            body: { status: 409, code: 'Conflict' },
            headers: { 'retry-after': '1' },
          };
        }

        cancelled = true;
        return undefined;
      },
    });

    await table();
    await user.click(
      screen.getByRole('button', {
        name: 'Cancelar la exportación pedida el 09/12/2026 a las 10:05',
      }),
    );
    await user.click(await screen.findByRole('button', { name: 'Sí, cancelar la exportación' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Sin conexión');
    await user.click(screen.getByRole('button', { name: 'Sí, cancelar la exportación' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Tu cancelación anterior todavía se está procesando. Espera unos segundos y vuelve a intentarlo; no se cancela dos veces.',
    );
    expect(screen.getByRole('alert')).not.toHaveTextContent('no se canceló.');
    await user.click(screen.getByRole('button', { name: 'Sí, cancelar la exportación' }));

    expect(
      await screen.findByText(
        `Cancelamos la exportación pedida el 09/12/2026 a las 10:05. Folio: ${QUEUED}.`,
      ),
    ).toBeInTheDocument();
    const keys = cancelRequests(sent).map((request) => request.headers.get('Idempotency-Key'));
    expect(keys).toHaveLength(3);
    expect(new Set(keys).size).toBe(1);
  });

  it('says that the export may be cancelled already when the key was applied and its answer lost (409 Conflict without Retry-After), and reads it again', async () => {
    const user = userEvent.setup();
    let cancelled = false;
    const { sent } = renderDownloads(hr, {
      list: () => page([summary(QUEUED, { status: cancelled ? 'Cancelled' : 'Queued' })]),
      cancel: (attempt) => {
        // The first one reached the server and cancelled the export, but its answer was lost.
        cancelled = true;
        return attempt === 1 ? 'offline' : { status: 409, body: { status: 409, code: 'Conflict' } };
      },
    });

    await table();
    await user.click(
      screen.getByRole('button', {
        name: 'Cancelar la exportación pedida el 09/12/2026 a las 10:05',
      }),
    );
    await user.click(await screen.findByRole('button', { name: 'Sí, cancelar la exportación' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Sin conexión');
    await user.click(screen.getByRole('button', { name: 'Sí, cancelar la exportación' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Quizá ya se canceló: tu cancelación anterior llegó, pero se perdió su respuesta. Revisa su estado, que acabamos de volver a leer.',
    );
    expect(screen.getByRole('alert')).not.toHaveTextContent('no se canceló.');
    // Asking again would get the same 409 forever: the panel only offers to close.
    expect(
      screen.queryByRole('button', { name: 'Sí, cancelar la exportación' }),
    ).not.toBeInTheDocument();
    await waitFor(() => {
      expect(rowOf(QUEUED)).toHaveTextContent('Cancelada');
    });
    expect(cancelRequests(sent)).toHaveLength(2);
    await user.click(screen.getByRole('button', { name: 'Cerrar' }));
    expect(
      screen.queryByRole('heading', { name: /^¿Cancelar la exportación/ }),
    ).not.toBeInTheDocument();
  });

  it('cancels from the page of the export too', async () => {
    const user = userEvent.setup();
    let status = 'Queued';
    const { sent } = renderDownloads(
      hr,
      {
        exports: {
          get [QUEUED]() {
            return view(summary(QUEUED, { status }));
          },
        },
        cancel: () => {
          status = 'Cancelled';
          return undefined;
        },
      },
      `/reportes/descargas/${QUEUED}`,
    );

    expect(
      await screen.findByText(/Todavía no tiene archivos\. Te avisaremos cuando esté lista/),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cancelar la exportación' }));
    await user.click(await screen.findByRole('button', { name: 'Sí, cancelar la exportación' }));

    expect(
      await screen.findByText(
        `Cancelamos la exportación pedida el 09/12/2026 a las 10:05. Folio: ${QUEUED}.`,
      ),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(
        screen.queryByRole('button', { name: 'Cancelar la exportación' }),
      ).not.toBeInTheDocument();
    });
    expect(screen.getAllByText('Cancelada').length).toBeGreaterThan(0);
    expect(cancelRequests(sent)[0]?.headers.get('Idempotency-Key')).toMatch(UUID);
  });

  it('never offers the cancellation on the page of the export of another person', async () => {
    renderDownloads(
      hr,
      {
        exports: {
          [QUEUED_OF_OTHER]: view(
            summary(QUEUED_OF_OTHER, {
              requestedBy: { userId: OTHER, displayName: 'Laura Méndez' },
            }),
          ),
        },
      },
      `/reportes/descargas/${QUEUED_OF_OTHER}`,
    );

    expect(await screen.findByText('Laura Méndez')).toBeInTheDocument();
    expect(screen.getAllByText('En cola').length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: /^Cancelar/ })).not.toBeInTheDocument();
  });
});

describe('a report asked for in the background (BLK-F1-032 part 32i-2; D54, D63)', () => {
  const REPORT = '0190a000-0000-7000-8000-0000000000a1';
  const REPORT_QUEUED = '0190a000-0000-7000-8000-0000000000a2';
  const REPORT_HASH = 'e'.repeat(64);
  const reportSummary = (exportId: string, overrides: Partial<ExportSummary> = {}) =>
    summary(exportId, {
      kind: 'Report',
      reportCode: 'REP-005',
      reasonCode: null,
      from: '2026-08-01',
      to: '2026-10-31',
      ...overrides,
    });
  const reportDone = reportSummary(REPORT, {
    status: 'Completed',
    filesAvailable: true,
    rowCount: 50048,
  });
  const reportFiles: ExportFileView[] = [
    {
      fileId: 'rep-005_2026-08-01_2026-10-31.csv',
      name: 'rep-005_2026-08-01_2026-10-31.csv',
      sha256: REPORT_HASH,
      sizeBytes: 4_500_000,
      contentType: 'text/csv',
    },
  ];
  /** The page of a report as the API answers it (part 32i-1): no scope of the authority, no manifest, its cutoff `ReportAsOf`. */
  const reportView = (exportSummary: ExportSummary, exportFiles: ExportFileView[] = []) =>
    view(exportSummary, exportFiles, {
      authority: null,
      cutoff:
        exportSummary.status === 'Completed'
          ? { basis: 'ReportAsOf', takenAt: '2026-12-09T16:06:00Z' }
          : null,
    });

  it('lists it by its report, "Sin folio" and nothing to copy, next to the folio of an authority export', async () => {
    renderDownloads(hr, { list: () => page([reportDone, completed]) });

    const exports = await table();
    const row = within(exports).getByText('Reporte REP-005').closest('tr');
    if (row === null) {
      throw new Error('No row for the report');
    }

    expect(within(row).getByRole('rowheader')).toHaveTextContent(
      'Reporte REP-005Del 01/08/2026 al 31/10/2026',
    );
    expect(row).toHaveTextContent('Lista');
    expect(row).toHaveTextContent('Sin folio');
    expect(row).not.toHaveTextContent(REPORT);
    expect(within(row).queryByRole('button', { name: /^Copiar/ })).not.toBeInTheDocument();
    expect(row).not.toHaveTextContent('Hash del paquete');
    expect(
      within(row).getByRole('link', {
        name: 'Ver detalle de la exportación pedida el 09/12/2026 a las 10:05',
      }),
    ).toHaveAttribute('href', `/reportes/descargas/${REPORT}`);

    // The authority export keeps its folio and its hash.
    expect(rowOf(COMPLETED)).toHaveTextContent(PACKAGE_HASH);
    expect(
      within(rowOf(COMPLETED)).getByRole('button', {
        name: 'Copiar el folio de la exportación pedida el 09/12/2026 a las 10:05',
      }),
    ).toBeInTheDocument();
  });

  it('shows its page with its id, no folio, manifest nor verification code, says how to check its file, and downloads it', async () => {
    const user = userEvent.setup();
    const download = vi.spyOn(browser, 'download').mockImplementation(() => undefined);
    renderDownloads(
      hr,
      { exports: { [REPORT]: reportView(reportDone, reportFiles) } },
      `/reportes/descargas/${REPORT}`,
    );

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Reporte REP-005' }),
    ).toBeInTheDocument();
    const terms = screen.getAllByRole('term').map((term) => term.textContent);
    expect(terms).toEqual([
      'Identificador',
      'Pedida por',
      'Pedida el',
      'Periodo',
      'Generada el',
      'Registros hasta el',
      'Archivos disponibles hasta el',
    ]);
    expect(screen.getByText(REPORT)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Copiar el identificador' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Copiar el folio' })).not.toBeInTheDocument();
    expect(
      screen.getByText(
        'Un reporte no lleva folio, manifiesto firmado ni código de verificación. Para comprobar el archivo descargado, calcula su SHA-256 y compáralo con el de la lista de archivos.',
      ),
    ).toBeInTheDocument();
    expect(screen.getByText('09/12/2026 a las 10:06')).toBeInTheDocument();

    const csv = screen.getByRole('row', { name: /rep-005_2026-08-01_2026-10-31\.csv/ });
    expect(csv).toHaveTextContent(REPORT_HASH);
    await user.click(
      within(csv).getByRole('button', { name: 'Descargar rep-005_2026-08-01_2026-10-31.csv' }),
    );
    await waitFor(() => {
      expect(download).toHaveBeenCalledWith(
        `/api/v1/exports/${REPORT}/files/rep-005_2026-08-01_2026-10-31.csv/content?token=opaco-1`,
      );
    });
  });

  it('says why there is no link when the scope of the person no longer reaches everyone in the file (404), and reads the export again', async () => {
    const user = userEvent.setup();
    const download = vi.spyOn(browser, 'download').mockImplementation(() => undefined);
    const { sent } = renderDownloads(
      hr,
      {
        exports: { [REPORT]: reportView(reportDone, reportFiles) },
        link: () => ({ status: 404, body: { status: 404, code: 'NotFound' } }),
      },
      `/reportes/descargas/${REPORT}`,
    );

    await user.click(
      await screen.findByRole('button', { name: 'Descargar rep-005_2026-08-01_2026-10-31.csv' }),
    );

    const csv = screen.getByRole('row', { name: /rep-005_2026-08-01_2026-10-31\.csv/ });
    expect(await within(csv).findByRole('alert')).toHaveTextContent(
      'No pudimos darte el enlace: el archivo ya no existe, o tu alcance de hoy ya no incluye a todas las personas que contiene. Si lo necesitas, pide el reporte otra vez desde Reportes.',
    );
    await waitFor(() => {
      expect(sent.filter((request) => request.path === `/api/v1/exports/${REPORT}`)).toHaveLength(
        2,
      );
    });
    expect(download).not.toHaveBeenCalled();
  });

  it('while it waits, promises no notice (N-29 is not connected yet), and its cancellation names no folio', async () => {
    const user = userEvent.setup();
    let status = 'Queued';
    renderDownloads(
      hr,
      {
        exports: {
          get [REPORT_QUEUED]() {
            return reportView(reportSummary(REPORT_QUEUED, { status }));
          },
        },
        cancel: () => {
          status = 'Cancelled';
          return { status: 200, body: reportView(reportSummary(REPORT_QUEUED, { status })) };
        },
      },
      `/reportes/descargas/${REPORT_QUEUED}`,
    );

    expect(
      await screen.findByText(
        'Todavía no tiene archivos. Esta página se actualiza sola mientras se genera; cuando esté listo, lo descargas aquí.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByText(/avisaremos/i)).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Cancelar la exportación' }));
    await user.click(await screen.findByRole('button', { name: 'Sí, cancelar la exportación' }));

    expect(
      await screen.findByText('Cancelamos el reporte pedido el 09/12/2026 a las 10:05.'),
    ).toBeInTheDocument();
    expect(screen.queryByText(/Folio:/)).not.toBeInTheDocument();
  });

  it.each([
    [
      'ExportAccessRevoked',
      'No se generó: al llegarle su turno, quien lo pidió ya no tenía permiso para exportar este reporte.',
    ],
    [
      'ExportScopeEmpty',
      'No se generó: al llegarle su turno, el alcance de quien lo pidió ya no incluía a ningún trabajador.',
    ],
    [
      'ExportReportRefused',
      'No se generó: el reporte ya no admite el periodo o los filtros con los que se pidió. Pídelo otra vez desde Reportes.',
    ],
    [
      'ExportReportTooLarge',
      'No se generó: pasa de 1,048,575 filas, lo que cabe en una hoja de cálculo. Acota el periodo o los filtros y pídelo otra vez desde Reportes.',
    ],
  ])('says in words why it failed with %s, with the code for support', async (code, words) => {
    renderDownloads(
      hr,
      {
        exports: {
          [REPORT]: reportView(reportSummary(REPORT, { status: 'Failed', errorCode: code })),
        },
      },
      `/reportes/descargas/${REPORT}`,
    );

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(words);
    expect(alert).toHaveTextContent(`Código para soporte: ${code}.`);
  });

  it('says that any other failure failed, with its code', async () => {
    renderDownloads(
      hr,
      {
        exports: {
          [REPORT]: reportView(
            reportSummary(REPORT, { status: 'Failed', errorCode: 'ExportGenerationFailed' }),
          ),
        },
      },
      `/reportes/descargas/${REPORT}`,
    );

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'No se pudo generar esta exportación. Pídela otra vez; si vuelve a fallar, habla con soporte y dales este código: ExportGenerationFailed.',
    );
  });
});
