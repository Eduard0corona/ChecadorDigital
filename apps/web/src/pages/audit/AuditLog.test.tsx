import type { AuditEntryView, ExportSummary, ExportView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';

const ME = '0190a000-0000-7000-8000-000000000001';
const OTHER = '0190a000-0000-7000-8000-000000000002';
const SUPPORT = '0190a000-0000-7000-8000-000000000003';
const GRANT = '0190a000-0000-7000-8000-0000000000aa';
const EXPORT = '0190a000-0000-7000-8000-0000000000f1';
const GEOFENCE = '0190a000-0000-7000-8000-0000000000c1';
const WORKER = '0190a000-0000-7000-8000-0000000000e1';

/** A session of the tenant with the permissions given, over others. */
const tenantSession = (roles: string[], permissions: string[]) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: '2999-01-01T00:00:00Z',
  roles,
  permissions,
  permissionsOverOthers: permissions,
});
const admin = tenantSession(['TenantAdmin'], ['Audit.View', 'Export.Authority', 'Report.View']);
const auditor = tenantSession(['Auditor'], ['Audit.View', 'Report.View']);
// Exports for the authority but no audit log (a grant of the export without Audit.View).
const exporter = tenantSession(['Payroll'], ['Export.Authority', 'Report.View']);
const payroll = tenantSession(['Payroll'], ['Report.View']);

/** An entry of the log as the API sends it (`AuditEntryView`). */
const entry = (seq: number, overrides: Partial<AuditEntryView> = {}): AuditEntryView => ({
  seq,
  occurredAt: '2026-12-09T16:05:00Z',
  actor: {
    kind: 'User',
    userId: ME,
    role: 'TenantAdmin',
    supportGrantId: null,
    assistedAccess: false,
  },
  action: 'ExportRequested',
  entityType: 'ExportJob',
  entityId: EXPORT,
  scope: null,
  changes: null,
  reason: 'Inspection',
  ipCommitment: null,
  prevHash: '0'.repeat(64),
  entryHash: String(seq % 10).repeat(64),
  ...overrides,
});

const version = (radiusM: number, validFrom: string, validTo: string | null) => ({
  id: `0190a000-0000-7000-8000-00000000${String(radiusM).padStart(4, '0')}`,
  shape: 'Circle',
  center: ['19.4326', '-99.1332'],
  radiusM,
  validFrom,
  validTo,
});

/** The export of the session, asked for at 10:05 in Mexico City. */
const mine = entry(44);
/** An action of support in an assisted access (RF-ADM-017 CA2). */
const assisted = entry(43, {
  occurredAt: '2026-12-09T15:30:00Z',
  actor: {
    kind: 'Support',
    userId: SUPPORT,
    role: null,
    supportGrantId: GRANT,
    assistedAccess: true,
  },
  action: 'EmployeeUpdated',
  entityType: 'Employee',
  entityId: WORKER,
  reason: null,
  changes: [
    { field: 'email', changed: true, digest: 'f'.repeat(64) },
    { field: 'givenNames', changed: false, digest: 'b'.repeat(64) },
  ],
});
/** A change of a geofence by HR (RF-ADM-017 CA1: before and after, actor, IP and time). */
const geofence = entry(42, {
  occurredAt: '2026-12-09T14:00:00Z',
  actor: {
    kind: 'User',
    userId: OTHER,
    role: 'HrGeneralist',
    supportGrantId: null,
    assistedAccess: false,
  },
  action: 'GeofenceChanged',
  entityType: 'Geofence',
  entityId: GEOFENCE,
  reason: null,
  ipCommitment: 'c'.repeat(64),
  changes: [
    { field: 'name', before: 'Matriz', after: 'Matriz Norte' },
    {
      field: 'version',
      before: version(150, '2026-01-01T06:00:00.000Z', null),
      after: version(200, '2026-12-09T14:00:00.000Z', null),
    },
  ],
});
/** An action of the system, which has no role. */
const system = entry(41, {
  occurredAt: '2026-12-08T12:00:00Z',
  actor: { kind: 'System', userId: null, role: null, supportGrantId: null, assistedAccess: false },
  action: 'CorrectionNoResponse',
  entityType: 'PunchCorrection',
  entityId: '0190a000-0000-7000-8000-0000000000d1',
  reason: null,
});

const ENTRIES = [mine, assisted, geofence, system];

/** An export of the tab "Exportaciones" (`ExportSummary`). */
const summary = (exportId: string, overrides: Partial<ExportSummary> = {}): ExportSummary => ({
  exportId,
  kind: 'Authority',
  reportCode: null,
  status: 'Completed',
  reasonCode: 'Inspection',
  from: '2026-11-01',
  to: '2026-11-30',
  requestedAt: '2026-12-09T16:05:00Z',
  requestedBy: { userId: ME, displayName: 'Ana López' },
  expiresAt: '2026-12-10T16:05:00Z',
  filesAvailable: true,
  verificationCode: 'JRN-7Q4K-2M9X',
  manifestSha256: 'a'.repeat(64),
  rowCount: 1200,
  errorCode: null,
  ...overrides,
});

const view = (exportSummary: ExportSummary): ExportView => ({
  summary: exportSummary,
  authority: {
    employerId: '0190a000-0000-7000-8000-0000000000e9',
    workSiteIds: [],
    employeeIds: [],
    includeSensitive: { coordinates: true, selfies: false },
    templateId: null,
    reference: 'Orden STPS/123/2026',
  },
  startedAt: '2026-12-09T16:05:10Z',
  completedAt: '2026-12-09T16:07:30Z',
  cutoff: null,
  manifestKid: null,
  files: [],
});

interface Sent {
  method: string;
  path: string;
  search: URLSearchParams;
}

interface Reply {
  status: number;
  body?: unknown;
}

type Answer = Reply | 'offline';

interface Api {
  /** GET /audit-entries, by its query; by default every entry in one page. */
  audit?: (search: URLSearchParams) => Answer;
  /** GET /exports; by default none. */
  list?: (search: URLSearchParams) => Reply;
  /** GET /exports/{exportId}; 404 for any other. */
  exports?: Record<string, ExportView>;
}

const page = (items: unknown[], nextCursor: string | null = null): Reply => ({
  status: 200,
  body: { items, nextCursor },
});

const problem = (status: number, code: string): Reply => ({ status, body: { status, code } });

/** The app at `path` against a fake API of the log and the exports. */
function renderAudit(
  session: ReturnType<typeof tenantSession>,
  api: Api = {},
  path = '/autoridad/bitacora',
) {
  const sent: Sent[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    sent.push({ method, path: parsed.pathname, search: parsed.searchParams });
    const reply = (answer: Answer) => {
      if (answer === 'offline') {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      const { status, body } = answer;
      const json = body === undefined ? null : JSON.stringify(body);
      const headers = new Headers(
        json === null
          ? {}
          : { 'content-type': status < 400 ? 'application/json' : 'application/problem+json' },
      );
      return Promise.resolve(new Response(json, { status, headers }));
    };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/audit-entries' && method === 'GET') {
      return reply(api.audit?.(parsed.searchParams) ?? page(ENTRIES));
    }

    if (parsed.pathname === '/api/v1/exports' && method === 'GET') {
      return reply(api.list?.(parsed.searchParams) ?? page([]));
    }

    const exportPath = /^\/api\/v1\/exports\/([^/]+)$/.exec(parsed.pathname);
    if (exportPath !== null && method === 'GET') {
      const found = api.exports?.[decodeURIComponent(exportPath[1] ?? '')];
      return reply(found === undefined ? problem(404, 'NotFound') : { status: 200, body: found });
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent, router };
}

const auditRequests = (sent: Sent[]) =>
  sent.filter((request) => request.path === '/api/v1/audit-entries');

/** The query of a request as a plain object, to compare it whole. */
const query = (request: Sent | undefined) =>
  Object.fromEntries(request === undefined ? [] : request.search.entries());

const entriesTable = () =>
  screen.findByRole('table', {
    name: 'Acciones de la bitácora, de la más reciente a la más antigua',
  });

/** The row of an entry, by the time of its row header. */
const rowAt = (when: string) => {
  const row = screen.getByRole('rowheader', { name: when }).closest('tr');
  if (row === null) {
    throw new Error(`No row at ${when}`);
  }

  return row;
};

/** Reads a Blob the page saved (jsdom has no `Blob.text` in every version: FileReader it is). */
const read = (blob: Blob) =>
  new Promise<string>((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      resolve(typeof reader.result === 'string' ? reader.result : '');
    };
    reader.onerror = () => {
      reject(reader.error ?? new Error('unreadable'));
    };
    reader.readAsText(blob);
  });

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the menu (09 §3.5: "Autoridad — … Bitácora de auditoría y de exportaciones")', () => {
  it('offers "Bitácora" to whoever reads the log (Audit.View), and it opens on the tab "Acciones" with the first page of the API', async () => {
    const { sent } = renderAudit(admin);

    const nav = await screen.findByRole('navigation', { name: 'Menú principal' });
    const entryOfMenu = within(nav).getByRole('link', { name: 'Bitácora' });
    expect(entryOfMenu).toHaveAttribute('href', '/autoridad/bitacora');
    expect(entryOfMenu).toHaveAttribute('aria-current', 'page');
    // "Autoridad" is the export for the authority, current only on its own page.
    expect(within(nav).getByRole('link', { name: 'Autoridad' })).not.toHaveAttribute(
      'aria-current',
    );
    expect(
      await screen.findByRole('heading', {
        level: 1,
        name: 'Bitácora de auditoría y de exportaciones',
      }),
    ).toBeInTheDocument();
    const tabs = screen.getByRole('navigation', { name: 'Secciones de la bitácora' });
    expect(within(tabs).getByRole('link', { name: 'Acciones' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(within(tabs).getByRole('link', { name: 'Exportaciones' })).toHaveAttribute(
      'href',
      '/autoridad/bitacora/exportaciones',
    );

    await entriesTable();
    expect(auditRequests(sent)).toHaveLength(1);
    expect(query(auditRequests(sent)[0])).toEqual({ limit: '50' });
  });

  it.each([['/autoridad/bitacora'], ['/autoridad/bitacora/exportaciones']])(
    'never shows it without Audit.View, and %s answers "Sin acceso" without asking the API',
    async (path) => {
      const { sent } = renderAudit(payroll, {}, path);

      expect(
        await screen.findByRole('heading', { level: 1, name: 'Sin acceso' }),
      ).toBeInTheDocument();
      const nav = screen.getByRole('navigation', { name: 'Menú principal' });
      expect(within(nav).queryByRole('link', { name: 'Bitácora' })).not.toBeInTheDocument();
      expect(auditRequests(sent)).toEqual([]);
      expect(sent.filter((request) => request.path.startsWith('/api/v1/exports'))).toEqual([]);
    },
  );

  it('links UX-075 to the log only for whoever reads it', async () => {
    renderAudit(admin, {}, '/autoridad');

    expect(await screen.findByRole('link', { name: 'Ir a la bitácora' })).toHaveAttribute(
      'href',
      '/autoridad/bitacora',
    );
  });

  it('never links UX-075 to the log for whoever exports without reading it', async () => {
    renderAudit(exporter, {}, '/autoridad');

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Exportación para la autoridad' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Ir a la bitácora' })).not.toBeInTheDocument();
  });
});

describe('UX-076, the tab "Acciones" (RF-ADM-017, SEC-045)', () => {
  it('shows each entry with when, who, what, on what and why, the newest first, and how many it loaded', async () => {
    renderAudit(auditor);

    const entries = await entriesTable();
    expect(
      within(entries)
        .getAllByRole('columnheader')
        .map((header) => header.textContent),
    ).toEqual(['Detalle', 'Fecha y hora', 'Quién', 'Acción', 'Sobre qué', 'Motivo']);
    expect(within(entries).getAllByRole('row')).toHaveLength(5);

    const own = rowAt('09/12/2026 a las 10:05');
    expect(own).toHaveTextContent('Tú');
    expect(own).toHaveTextContent('Administrador');
    expect(own).toHaveTextContent('Exportación pedida');
    expect(own).toHaveTextContent(`Exportación${EXPORT}`);
    expect(own).toHaveTextContent('Inspección');
    expect(own).not.toHaveTextContent('Acceso asistido');

    const hr = rowAt('09/12/2026 a las 08:00');
    expect(hr).toHaveTextContent('PersonaRH');
    expect(hr).toHaveTextContent('Zona para registrar modificada');
    expect(hr).toHaveTextContent('Sin motivo');

    const bySystem = rowAt('08/12/2026 a las 06:00');
    expect(within(bySystem).getAllByRole('cell')[1]).toHaveTextContent(/^Sistema$/);

    expect(screen.getByText('4 acciones cargadas.')).toHaveAttribute('role', 'status');
    expect(screen.getByText('Las fechas y horas son de la Ciudad de México.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Cargar más' })).not.toBeInTheDocument();
  });

  it('RF_ADM_017_CA2_every_action_of_an_assisted_access_of_support_is_marked_acceso_asistido', async () => {
    const user = userEvent.setup();
    renderAudit(auditor);

    await entriesTable();
    const bySupport = rowAt('09/12/2026 a las 09:30');
    expect(bySupport).toHaveTextContent('Soporte');
    expect(bySupport).toHaveTextContent('Sin rol');
    expect(within(bySupport).getByText('Acceso asistido')).toBeInTheDocument();
    // Only the action of the assisted access carries the mark.
    expect(screen.getAllByText('Acceso asistido', { selector: '[data-status] span' })).toHaveLength(
      1,
    );
    expect(
      screen.getByText(
        'Las acciones que hace soporte en un acceso asistido aparecen marcadas como «Acceso asistido».',
      ),
    ).toBeInTheDocument();

    await user.click(
      within(bySupport).getByRole('button', {
        name: 'Ver el detalle de «Datos del trabajador modificados» del 09/12/2026 a las 09:30',
      }),
    );
    const details = document.getElementById('bitacora-detalle-43');
    if (details === null) {
      throw new Error('No detail');
    }

    expect(details).toHaveTextContent('QuiénSoporte · Acceso asistido');
    expect(details).toHaveTextContent(`Id del acceso asistido${GRANT}`);
  });

  it('RF_ADM_017_CA1_a_change_of_a_geofence_shows_before_and_after_the_actor_the_ip_and_the_time', async () => {
    const user = userEvent.setup();
    renderAudit(auditor);

    await entriesTable();
    const toggle = within(rowAt('09/12/2026 a las 08:00')).getByRole('button', {
      name: 'Ver el detalle de «Zona para registrar modificada» del 09/12/2026 a las 08:00',
    });
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    expect(toggle).not.toHaveAttribute('aria-controls');
    await user.click(toggle);

    expect(toggle).toHaveAttribute('aria-expanded', 'true');
    expect(toggle).toHaveAttribute('aria-controls', 'bitacora-detalle-42');
    expect(toggle).toHaveFocus();
    const details = document.getElementById('bitacora-detalle-42');
    if (details === null) {
      throw new Error('No detail');
    }

    const detail = within(details);
    expect(details).toHaveTextContent('Instante (UTC)2026-12-09T14:00:00Z');
    expect(details).toHaveTextContent('QuiénPersona · RH');
    expect(details).toHaveTextContent(`Id de la persona${OTHER}`);
    expect(details).toHaveTextContent('IPRegistrada y protegida: la bitácora no la muestra.');
    expect(details).not.toHaveTextContent('c'.repeat(64));

    const changes = detail.getByRole('table', { name: 'Cambios de la acción, campo por campo' });
    expect(
      within(changes)
        .getAllByRole('columnheader')
        .map((header) => header.textContent),
    ).toEqual(['Campo', 'Antes', 'Después']);
    const name = within(changes).getByRole('rowheader', { name: 'Nombre' }).closest('tr');
    expect(name).toHaveTextContent('NombreMatrizMatriz Norte');
    const shape = within(changes).getByRole('rowheader', { name: 'Versión' }).closest('tr');
    if (shape === null) {
      throw new Error('No version');
    }

    const [before, after] = within(shape).getAllByRole('cell');
    expect(before).toHaveTextContent('FormaCircle');
    expect(before).toHaveTextContent('Centro (latitud, longitud)19.4326, -99.1332');
    expect(before).toHaveTextContent('Radio en metros150');
    expect(before).toHaveTextContent('Vigente hastaSin valor');
    expect(after).toHaveTextContent('Radio en metros200');
    expect(after).toHaveTextContent('Vigente desde2026-12-09T14:00:00.000Z');

    // The JSON, on request.
    const json = detail.getByRole('button', { name: 'Ver JSON' });
    expect(json).toHaveAttribute('aria-expanded', 'false');
    await user.click(json);
    expect(json).toHaveAttribute('aria-expanded', 'true');
    expect(json).toHaveAccessibleName('Ocultar JSON');
    const figure = detail.getByRole('figure', {
      name: 'La acción como la guarda la bitácora, en JSON',
    });
    expect(json).toHaveAttribute('aria-controls', figure.id);
    expect(figure).toHaveTextContent('"action": "GeofenceChanged"');
    expect(figure).toHaveTextContent('"radiusM": 200');

    await user.click(toggle);
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    expect(document.getElementById('bitacora-detalle-42')).toBeNull();
  });

  it('SEC_045_shows_a_personal_field_only_as_whether_it_changed_never_its_value_or_its_digest_outside_the_json', async () => {
    const user = userEvent.setup();
    renderAudit(auditor);

    await entriesTable();
    await user.click(
      screen.getByRole('button', {
        name: 'Ver el detalle de «Datos del trabajador modificados» del 09/12/2026 a las 09:30',
      }),
    );
    const changes = screen.getByRole('table', { name: 'Cambios de la acción, campo por campo' });
    expect(
      within(changes).getByRole('rowheader', { name: 'Correo' }).closest('tr'),
    ).toHaveTextContent('CorreoProtegidoCambió (dato protegido, no se muestra)');
    expect(
      within(changes).getByRole('rowheader', { name: 'Nombre o nombres' }).closest('tr'),
    ).toHaveTextContent('Nombre o nombresProtegidoSin cambio (dato protegido)');
    expect(changes).not.toHaveTextContent('f'.repeat(64));
  });

  it('asks the API with the filters of 07 only when they are applied, trimmed, with the days of Mexico City, and never puts them in the address', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderAudit(auditor);

    await entriesTable();
    await user.selectOptions(screen.getByRole('combobox', { name: 'Acción' }), 'Rol otorgado');
    await user.selectOptions(
      screen.getByRole('combobox', { name: 'Tipo de entidad' }),
      'Trabajador',
    );
    await user.type(screen.getByRole('textbox', { name: 'Id de la entidad' }), ` ${WORKER} `);
    await user.type(
      screen.getByRole('textbox', { name: 'Id de la persona' }),
      ` ${OTHER.toUpperCase()}`,
    );
    fireEvent.change(screen.getByLabelText('Desde'), { target: { value: '2026-12-01' } });
    fireEvent.change(screen.getByLabelText('Hasta'), { target: { value: '2026-12-09' } });
    // Nothing is asked while the filters are written.
    expect(auditRequests(sent)).toHaveLength(1);

    await user.click(screen.getByRole('button', { name: 'Aplicar filtros' }));

    await waitFor(() => {
      expect(auditRequests(sent)).toHaveLength(2);
    });
    expect(query(auditRequests(sent)[1])).toEqual({
      actor: OTHER,
      entityType: 'Employee',
      entityId: WORKER,
      action: 'RoleGranted',
      fromInstant: '2026-12-01T06:00:00.000Z',
      toInstant: '2026-12-10T06:00:00.000Z',
      limit: '50',
    });
    expect(screen.getByRole('textbox', { name: 'Id de la entidad' })).toHaveValue(WORKER);
    expect(`${router.state.location.pathname}${router.state.location.search}`).toBe(
      '/autoridad/bitacora',
    );
    expect(router.state.location.hash).toBe('');
  });

  it('SEC_047_keeps_the_id_of_a_person_out_of_the_address_whatever_the_filters', async () => {
    const user = userEvent.setup();
    const { router } = renderAudit(auditor);

    await entriesTable();
    await user.click(
      screen.getByRole('button', {
        name: 'Ver el detalle de «Datos del trabajador modificados» del 09/12/2026 a las 09:30',
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Ver solo las acciones de esta persona' }));

    await waitFor(() => {
      expect(screen.getByRole('textbox', { name: 'Id de la persona' })).toHaveValue(SUPPORT);
    });
    expect(router.state.location.pathname).toBe('/autoridad/bitacora');
    expect(router.state.location.search).toBe('');
    expect(router.state.location.hash).toBe('');
    expect(JSON.stringify(router.state.location.state ?? null)).not.toContain(SUPPORT);
  });

  it('says what is wrong under each filter before asking, and takes the focus to the first one', async () => {
    const user = userEvent.setup();
    const { sent } = renderAudit(auditor);

    await entriesTable();
    await user.type(screen.getByRole('textbox', { name: 'Id de la entidad' }), 'con espacio');
    await user.type(screen.getByRole('textbox', { name: 'Id de la persona' }), 'Ana López');
    fireEvent.change(screen.getByLabelText('Desde'), { target: { value: '2026-12-09' } });
    fireEvent.change(screen.getByLabelText('Hasta'), { target: { value: '2026-12-01' } });
    await user.click(screen.getByRole('button', { name: 'Aplicar filtros' }));

    const actor = screen.getByRole('textbox', { name: 'Id de la persona' });
    expect(actor).toHaveFocus();
    expect(actor).toHaveAccessibleDescription(
      expect.stringContaining(
        'Escribe el id completo de la persona, como 0190a000-0000-7000-8000-000000000001.',
      ) as string,
    );
    expect(screen.getByRole('textbox', { name: 'Id de la entidad' })).toHaveAccessibleDescription(
      expect.stringContaining(
        'Escribe el id exacto: de 1 a 64 caracteres, sin espacios ni acentos.',
      ) as string,
    );
    expect(screen.getByLabelText('Hasta')).toHaveAccessibleDescription(
      expect.stringContaining('La fecha final no puede ser anterior a la inicial.') as string,
    );
    expect(auditRequests(sent)).toHaveLength(1);
  });

  it('says a day out of range under its field instead of leaving it out or doing nothing', async () => {
    const user = userEvent.setup();
    const { sent } = renderAudit(auditor);

    await entriesTable();
    fireEvent.change(screen.getByLabelText('Desde'), { target: { value: '20261-12-01' } });
    fireEvent.change(screen.getByLabelText('Hasta'), { target: { value: '9999-12-31' } });
    await user.click(screen.getByRole('button', { name: 'Aplicar filtros' }));

    const message = 'Escribe una fecha entre el 01/01/1900 y el 30/12/9998, con año de 4 cifras.';
    expect(screen.getByLabelText('Desde')).toHaveFocus();
    expect(screen.getByLabelText('Desde')).toHaveAccessibleDescription(
      expect.stringContaining(message) as string,
    );
    expect(screen.getByLabelText('Hasta')).toHaveAccessibleDescription(
      expect.stringContaining(message) as string,
    );
    expect(auditRequests(sent)).toHaveLength(1);
  });

  it('PRV_032_shows_only_the_accesses_to_sensitive_data_by_the_action_of_the_api_and_says_when_there_are_none', async () => {
    const user = userEvent.setup();
    const { sent } = renderAudit(auditor, {
      audit: (search) =>
        search.get('action') === 'SensitiveDataAccessed' ? page([]) : page(ENTRIES),
    });

    await entriesTable();
    await user.selectOptions(screen.getByRole('combobox', { name: 'Acción' }), 'Rol otorgado');
    const sensitive = screen.getByRole('checkbox', { name: 'Solo accesos a datos sensibles' });
    expect(sensitive).toHaveAccessibleDescription(
      'Muestra solo la acción «Acceso a datos sensibles». Mientras esté marcada, no se elige otra acción.',
    );
    await user.click(sensitive);
    expect(screen.getByRole('combobox', { name: 'Acción' })).toBeDisabled();
    await user.click(screen.getByRole('button', { name: 'Aplicar filtros' }));

    expect(
      await screen.findByRole('heading', { name: 'Ninguna acción coincide con los filtros' }),
    ).toBeInTheDocument();
    expect(query(auditRequests(sent).at(-1))).toEqual({
      action: 'SensitiveDataAccessed',
      limit: '50',
    });

    await user.click(screen.getByRole('button', { name: 'Quitar filtros' }));
    await entriesTable();
    expect(sensitive).not.toBeChecked();
    expect(screen.getByRole('combobox', { name: 'Acción' })).toBeEnabled();
    expect(screen.getByRole('combobox', { name: 'Acción' })).toHaveValue('');
  });

  it('narrows the list to the entity of an entry from its detail, and takes the focus to the results', async () => {
    const user = userEvent.setup();
    const { sent } = renderAudit(auditor, {
      audit: (search) => (search.get('entityId') === GEOFENCE ? page([geofence]) : page(ENTRIES)),
    });

    await entriesTable();
    await user.click(
      screen.getByRole('button', {
        name: 'Ver el detalle de «Zona para registrar modificada» del 09/12/2026 a las 08:00',
      }),
    );
    await user.click(
      screen.getByRole('button', { name: 'Ver solo las acciones sobre esta entidad' }),
    );

    await waitFor(() => {
      expect(screen.getByRole('heading', { level: 2, name: 'Resultados' })).toHaveFocus();
    });
    expect(query(auditRequests(sent).at(-1))).toEqual({
      entityType: 'Geofence',
      entityId: GEOFENCE,
      limit: '50',
    });
    expect(await screen.findByText('1 acción cargada.')).toBeInTheDocument();
    expect(screen.getByRole('combobox', { name: 'Tipo de entidad' })).toHaveValue('Geofence');
    expect(screen.getByRole('textbox', { name: 'Id de la entidad' })).toHaveValue(GEOFENCE);
  });

  it('clears what was wrong in the filters when a button of a detail fills them with a right value (09 §8.2)', async () => {
    const user = userEvent.setup();
    const { sent } = renderAudit(auditor, {
      audit: (search) => (search.get('actor') === OTHER ? page([geofence]) : page(ENTRIES)),
    });

    await entriesTable();
    await user.type(screen.getByRole('textbox', { name: 'Id de la persona' }), 'abc');
    await user.click(screen.getByRole('button', { name: 'Aplicar filtros' }));
    expect(screen.getByRole('textbox', { name: 'Id de la persona' })).toHaveAttribute(
      'aria-invalid',
      'true',
    );

    await user.click(
      screen.getByRole('button', {
        name: 'Ver el detalle de «Zona para registrar modificada» del 09/12/2026 a las 08:00',
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Ver solo las acciones de esta persona' }));

    await waitFor(() => {
      expect(screen.getByRole('heading', { level: 2, name: 'Resultados' })).toHaveFocus();
    });
    expect(query(auditRequests(sent).at(-1))).toEqual({ actor: OTHER, limit: '50' });
    const actor = screen.getByRole('textbox', { name: 'Id de la persona' });
    expect(actor).toHaveValue(OTHER);
    expect(actor).not.toHaveAttribute('aria-invalid', 'true');
    expect(actor).not.toHaveAccessibleDescription(
      expect.stringContaining('Escribe el id completo de la persona') as string,
    );
  });

  it('reads the log again from its first page when the filters applied are applied again, so what was written meanwhile appears', async () => {
    const user = userEvent.setup();
    const log = { entries: [geofence, system] };
    const { sent } = renderAudit(auditor, { audit: () => page(log.entries) });

    expect(await screen.findByText('2 acciones cargadas.')).toBeInTheDocument();
    log.entries = [mine, geofence, system];
    await user.click(screen.getByRole('button', { name: 'Aplicar filtros' }));

    expect(await screen.findByText('3 acciones cargadas.')).toBeInTheDocument();
    expect(auditRequests(sent)).toHaveLength(2);
    expect(query(auditRequests(sent).at(-1))).toEqual({ limit: '50' });

    log.entries = [assisted, mine, geofence, system];
    await user.click(screen.getByRole('button', { name: 'Quitar filtros' }));
    expect(await screen.findByText('4 acciones cargadas.')).toBeInTheDocument();
    expect(auditRequests(sent)).toHaveLength(3);
  });

  it('loads the next page with the cursor of the API and the same filters, and says while there are more', async () => {
    const user = userEvent.setup();
    const { sent } = renderAudit(auditor, {
      audit: (search) =>
        search.get('cursor') === 'pagina-2'
          ? page([geofence, system])
          : page([mine, assisted], 'pagina-2'),
    });

    await entriesTable();
    expect(
      screen.getByText('2 acciones cargadas. Hay más: usa «Cargar más» para verlas.'),
    ).toBeInTheDocument();
    expect(screen.getByText(/Hay más acciones: cárgalas antes de exportar/)).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Cargar más' }));

    expect(await screen.findByText('4 acciones cargadas.')).toBeInTheDocument();
    expect(query(auditRequests(sent).at(-1))).toEqual({ limit: '50', cursor: 'pagina-2' });
    expect(within(await entriesTable()).getAllByRole('row')).toHaveLength(5);
    expect(screen.queryByRole('button', { name: 'Cargar más' })).not.toBeInTheDocument();
  });

  it('exports a CSV of the entries loaded, made in the browser and named by the day of Mexico City, and says how many rows it holds', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-10T05:30:00Z'));
    const user = userEvent.setup();
    const saveFile = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    renderAudit(auditor, {
      audit: () =>
        page([entry(45, { entityId: '=HYPERLINK("https://x.test")', reason: null }), ...ENTRIES]),
    });

    await entriesTable();
    const button = screen.getByRole('button', { name: 'Exportar CSV' });
    expect(button).toHaveAccessibleDescription(
      'El CSV incluye las acciones cargadas en esta página con los filtros aplicados.',
    );
    await user.click(button);

    expect(saveFile).toHaveBeenCalledTimes(1);
    const [name, blob] = saveFile.mock.calls[0] ?? [];
    expect(name).toBe('bitacora-acciones-2026-12-09.csv');
    expect(blob?.type).toBe('text/csv;charset=utf-8');
    const csv = blob === undefined ? '' : await read(blob);
    const lines = csv.replace(/^\uFEFF/, '').split('\r\n');
    expect(lines).toHaveLength(7);
    expect(lines[0]).toMatch(/^Folio,Fecha y hora \(Ciudad de México\),Instante \(UTC\),/);
    expect(lines[1]).toContain(',"\'=HYPERLINK(""https://x.test"")",');
    expect(lines[3]).toContain(`,Soporte,${SUPPORT},,Sí,${GRANT},`);
    expect(csv).not.toContain('Ana López');
    expect(screen.getByText('Descargamos el CSV con 5 acciones.')).toHaveAttribute(
      'role',
      'status',
    );
  });

  it('names the request of an invitation by e-mail in words, on the worker, with its channel (BLK-F1-009 part 9e-2)', async () => {
    const user = userEvent.setup();
    renderAudit(auditor, {
      audit: () =>
        page([
          entry(45, {
            occurredAt: '2026-12-10T16:30:00Z',
            action: 'InvitationRequested',
            entityType: 'Employee',
            entityId: WORKER,
            scope: { channel: 'Email' },
            reason: null,
          }),
        ]),
    });

    await entriesTable();
    const row = rowAt('10/12/2026 a las 10:30');
    expect(row).toHaveTextContent('Invitación por correo pedida');
    expect(row).not.toHaveTextContent('InvitationRequested');
    expect(row).toHaveTextContent(`Trabajador${WORKER}`);
    await user.click(within(row).getByRole('button'));
    expect(await screen.findByText('Canal')).toBeInTheDocument();
  });

  it('says when the log has no entries yet', async () => {
    renderAudit(auditor, { audit: () => page([]) });

    expect(
      await screen.findByRole('heading', { name: 'Todavía no hay acciones en la bitácora' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Exportar CSV' })).not.toBeInTheDocument();
  });

  it.each([
    [404, 'NotFound', 'No hay acciones de esa persona o de esa entidad a tu alcance'],
    [403, 'Forbidden', 'No tienes acceso a esta sección. Si crees que es un error, habla con RH.'],
  ])('answers a %i of the API in words, without retrying it', async (status, code, title) => {
    const { sent } = renderAudit(auditor, { audit: () => problem(status, code) });

    expect(await screen.findByRole('heading', { name: title })).toBeInTheDocument();
    expect(auditRequests(sent)).toHaveLength(1);
    expect(screen.queryByRole('table')).not.toBeInTheDocument();
  });

  it('says a filter the API refuses without its detail', async () => {
    renderAudit(auditor, { audit: () => problem(400, 'ValidationFailed') });

    const alert = await screen.findByRole('alert');
    expect(within(alert).getByRole('heading', { name: 'Revisa los filtros' })).toBeInTheDocument();
  });

  it('says there is no connection, and reads the log again on "Reintentar"', async () => {
    const user = userEvent.setup();
    const network = { down: true };
    renderAudit(auditor, { audit: () => (network.down ? 'offline' : page(ENTRIES)) });

    // A failure of the network is retried twice (`createQueryClient`) before it shows.
    const alert = await screen.findByRole('alert', {}, { timeout: 5000 });
    expect(within(alert).getByRole('heading', { name: 'Sin conexión' })).toBeInTheDocument();
    expect(alert).toHaveTextContent(
      'No pudimos leer la bitácora. Vuelve a intentarlo cuando tengas conexión.',
    );

    network.down = false;
    await user.click(within(alert).getByRole('button', { name: 'Reintentar' }));
    expect(await entriesTable()).toBeInTheDocument();
  });
});

describe('UX-076, the tab "Exportaciones" (RF-AUT-005: "quién exportó qué y por qué")', () => {
  const F2 = '0190a000-0000-7000-8000-0000000000f2';

  it('lists the exports the API shows, with who asked for each one and when, its reason, its status and its folio', async () => {
    const { sent } = renderAudit(
      admin,
      {
        list: () =>
          page([
            summary(EXPORT),
            summary(F2, {
              status: 'Queued',
              reasonCode: 'Lawsuit',
              requestedBy: { userId: OTHER, displayName: 'Laura Méndez' },
              filesAvailable: false,
            }),
          ]),
      },
      '/autoridad/bitacora/exportaciones',
    );

    const exports = await screen.findByRole('table', {
      name: 'Exportaciones, de la más reciente a la más antigua',
    });
    const tabs = screen.getByRole('navigation', { name: 'Secciones de la bitácora' });
    expect(within(tabs).getByRole('link', { name: 'Exportaciones' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(
      within(exports)
        .getAllByRole('columnheader')
        .map((header) => header.textContent),
    ).toEqual(['Detalle', 'Exportación', 'Pedida por', 'Motivo', 'Estado', 'Folio']);
    const own = screen.getByText(EXPORT).closest('tr');
    expect(own).toHaveTextContent('Exportación para la autoridadDel 01/11/2026 al 30/11/2026');
    expect(own).toHaveTextContent('Tú09/12/2026 a las 10:05');
    expect(own).toHaveTextContent('Inspección');
    expect(own).toHaveTextContent('Lista');
    const other = screen.getByText(F2).closest('tr');
    expect(other).toHaveTextContent('Laura Méndez');
    expect(other).toHaveTextContent('Juicio');
    expect(other).toHaveTextContent('En cola');
    expect(screen.getByText('2 exportaciones cargadas.')).toBeInTheDocument();
    expect(sent.filter((request) => request.path === '/api/v1/exports')).toHaveLength(1);
  });

  it('opens what an export covers and its actions in the log: who asked for it, generated a link and downloaded a file, and when', async () => {
    const user = userEvent.setup();
    const { sent } = renderAudit(
      admin,
      {
        list: () => page([summary(EXPORT)]),
        exports: { [EXPORT]: view(summary(EXPORT)) },
        audit: (search) =>
          search.get('entityType') === 'ExportJob' && search.get('entityId') === EXPORT
            ? page([
                entry(46, {
                  occurredAt: '2026-12-09T16:10:00Z',
                  action: 'ExportDownloaded',
                  scope: { fileId: 'registros.csv' },
                  reason: null,
                }),
                mine,
              ])
            : page([]),
      },
      '/autoridad/bitacora/exportaciones',
    );

    const toggle = await screen.findByRole('button', {
      name: 'Ver el detalle de la exportación pedida el 09/12/2026 a las 10:05',
    });
    await user.click(toggle);
    expect(toggle).toHaveAttribute('aria-expanded', 'true');
    expect(toggle).toHaveAttribute('aria-controls', `bitacora-exportacion-${EXPORT}`);

    const actions = await screen.findByRole('table', {
      name: 'Acciones de la bitácora sobre esta exportación',
    });
    expect(query(auditRequests(sent).at(-1))).toEqual({
      entityType: 'ExportJob',
      entityId: EXPORT,
      limit: '50',
    });
    const details = document.getElementById(`bitacora-exportacion-${EXPORT}`);
    expect(details).toHaveTextContent('ReferenciaOrden STPS/123/2026');
    expect(details).toHaveTextContent('Datos sensiblesCoordenadas exactas');
    expect(details).toHaveTextContent('Generada el09/12/2026 a las 10:07');
    const rows = within(actions).getAllByRole('row');
    expect(rows).toHaveLength(3);
    expect(rows[1]).toHaveTextContent('09/12/2026 a las 10:10');
    expect(rows[1]).toHaveTextContent('Archivo de una exportación descargado');
    expect(rows[1]).toHaveTextContent('registros.csv');
    expect(rows[2]).toHaveTextContent('Tú');
    expect(rows[2]).toHaveTextContent('Exportación pedida');
    expect(screen.getByRole('link', { name: 'Abrirla en el centro de descargas' })).toHaveAttribute(
      'href',
      `/reportes/descargas/${EXPORT}`,
    );
  });

  it('says when an export has more actions than the ones shown, and takes to all of them in "Acciones" by the state of the navigation (RF-AUT-005)', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderAudit(
      admin,
      {
        list: () => page([summary(EXPORT)]),
        exports: { [EXPORT]: view(summary(EXPORT)) },
        audit: (search) =>
          search.get('entityType') === 'ExportJob' && search.get('entityId') === EXPORT
            ? search.has('cursor')
              ? page([mine])
              : page([entry(46, { action: 'ExportDownloaded', reason: null })], 'mas')
            : page([]),
      },
      '/autoridad/bitacora/exportaciones',
    );

    await user.click(
      await screen.findByRole('button', {
        name: 'Ver el detalle de la exportación pedida el 09/12/2026 a las 10:05',
      }),
    );
    await screen.findByRole('table', { name: 'Acciones de la bitácora sobre esta exportación' });
    const details = document.getElementById(`bitacora-exportacion-${EXPORT}`);
    expect(details).toHaveTextContent(
      'Aquí solo se ven sus 50 acciones más recientes. Hay más, y la solicitud (quién la pidió y por qué) puede estar entre ellas.',
    );

    await user.click(screen.getByRole('link', { name: 'Ver todas sus acciones en «Acciones»' }));
    expect(
      await screen.findByText('1 acción cargada. Hay más: usa «Cargar más» para verlas.'),
    ).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/autoridad/bitacora');
    expect(router.state.location.search).toBe('');
    expect(query(auditRequests(sent).at(-1))).toEqual({
      entityType: 'ExportJob',
      entityId: EXPORT,
      limit: '50',
    });
    expect(screen.getByRole('combobox', { name: 'Tipo de entidad' })).toHaveValue('ExportJob');
    expect(screen.getByRole('textbox', { name: 'Id de la entidad' })).toHaveValue(EXPORT);
    await user.click(screen.getByRole('button', { name: 'Cargar más' }));
    expect(await screen.findByText('2 acciones cargadas.')).toBeInTheDocument();
  });

  it('says when none of the actions of an export is within reach', async () => {
    const user = userEvent.setup();
    renderAudit(
      admin,
      {
        list: () => page([summary(EXPORT)]),
        exports: { [EXPORT]: view(summary(EXPORT)) },
        audit: () => problem(404, 'NotFound'),
      },
      '/autoridad/bitacora/exportaciones',
    );

    await user.click(
      await screen.findByRole('button', {
        name: 'Ver el detalle de la exportación pedida el 09/12/2026 a las 10:05',
      }),
    );
    expect(
      await screen.findByText('No hay acciones de esta exportación a tu alcance.'),
    ).toBeInTheDocument();
  });

  it('takes whoever reads the whole log to the actions on every export, by the state of the navigation and never the address', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderAudit(
      admin,
      { list: () => page([summary(EXPORT)]) },
      '/autoridad/bitacora/exportaciones',
    );

    await user.click(
      await screen.findByRole('link', { name: 'Ver las acciones sobre exportaciones' }),
    );

    await entriesTable();
    expect(`${router.state.location.pathname}${router.state.location.search}`).toBe(
      '/autoridad/bitacora',
    );
    expect(query(auditRequests(sent).at(-1))).toEqual({ entityType: 'ExportJob', limit: '50' });
    expect(screen.getByRole('combobox', { name: 'Tipo de entidad' })).toHaveValue('ExportJob');
  });

  it('exports a CSV of the exports loaded, with who asked for each one by their id and never by their name', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date('2026-12-09T18:00:00Z'));
    const user = userEvent.setup();
    const saveFile = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    renderAudit(
      admin,
      {
        list: () =>
          page([
            summary(EXPORT),
            summary(F2, { requestedBy: { userId: OTHER, displayName: 'Laura Méndez' } }),
          ]),
      },
      '/autoridad/bitacora/exportaciones',
    );

    await user.click(await screen.findByRole('button', { name: 'Exportar CSV' }));

    const [name, blob] = saveFile.mock.calls[0] ?? [];
    expect(name).toBe('bitacora-exportaciones-2026-12-09.csv');
    const csv = blob === undefined ? '' : await read(blob);
    expect(csv).toContain(OTHER);
    expect(csv).not.toContain('Laura');
    expect(csv).not.toContain('Ana');
    expect(screen.getByText('Descargamos el CSV con 2 exportaciones.')).toBeInTheDocument();
  });
});
