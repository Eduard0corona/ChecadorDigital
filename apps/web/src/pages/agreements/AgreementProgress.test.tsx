import type {
  AgreementAcceptanceDraft,
  AgreementProgress,
  AgreementProgressItem,
  AgreementVersionSummary,
  AgreementView,
  DpaView,
  EmployerView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (role: string, permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: [role],
  permissions,
  permissionsOverOthers: permissions,
});
// The permissions of each role over the agreement (`PermissionMatrix`): the administrator holds them all, HR reads the progress and registers on
// paper in its scope, and the auditor only reads the progress.
const admin = tenantSession('TenantAdmin', [
  'Organization.View',
  'Employer.Manage',
  'Agreement.Manage',
  'Agreement.View',
  'Agreement.RecordAcceptance',
]);
const hr = tenantSession('HR', [
  'Organization.View',
  'Organization.Manage',
  'Agreement.View',
  'Agreement.RecordAcceptance',
]);
const auditor = tenantSession('Auditor', ['Organization.View', 'Agreement.View']);
const noAgreement = tenantSession('HR', ['Organization.View', 'Organization.Manage']);

const andina: EmployerView = {
  id: 'e1',
  legalName: 'Comercial Andina',
  rfc: 'ACM010101AB1',
  personType: 'Moral',
  taxRegime: '601',
  fiscalAddress: {
    street: 'Av. Reforma',
    exteriorNumber: '120',
    interiorNumber: null,
    neighborhood: 'Juárez',
    postalCode: '06600',
    municipality: 'Cuauhtémoc',
    locality: null,
    stateCode: '09',
  },
  legalRepresentativeName: null,
  companySizeBand: null,
  scianCode: null,
  jurisdiction: 'Federal',
  registrationMandatoryFrom: null,
  status: 'Active',
  etag: '"etag-e1"',
};

const sha = (start: string) => start.padEnd(64, '0');

const version = (number: number): AgreementVersionSummary => ({
  id: `v${String(number)}`,
  versionNumber: number,
  status: 'Published',
  isSubstantial: true,
  publishedAt: '2026-11-02T18:30:00Z',
  publishedByUserId: 'u-admin',
  contentSha256: sha(`b7e4d2${String(number)}`),
});
const V2 = version(2);

const agreementView: AgreementView = {
  id: 'a1',
  employerId: 'e1',
  title: 'Convenio de Comercial Andina',
  draftMarkdown: null,
  draftSha256: null,
  draftSections: [],
  variables: [],
  versions: [V2, { ...version(1), status: 'Superseded' }],
  etag: '"etag-1"',
};

const dpa: DpaView = {
  version: '2026-01',
  contentMarkdown: '## Objeto',
  contentSha256: sha('c0ffee11'),
  acceptance: {
    id: 'dpa-1',
    version: '2026-01',
    contentSha256: sha('c0ffee11'),
    acceptedAt: '2026-12-01T16:05:00Z',
    acceptedByUserId: 'u-admin',
    signatoryName: 'Representante',
    signatoryRole: 'Representante legal',
  },
};

const person = (
  number: number,
  displayName: string | null,
  status: string,
  accepted: number | null,
  pending: number | null,
): AgreementProgressItem => ({
  employeeId: `emp-${String(number)}`,
  employeeNumber: String(1000 + number),
  displayName,
  status,
  acceptedVersionNumber: accepted,
  pendingVersionNumber: pending,
});

/** One worker in each standing of RN-168, by employee number. */
const WORKERS = [
  person(1, 'Ana Ruiz Pérez', 'WithoutAgreement', null, 2),
  person(2, 'Luis Gómez Soto', 'Accepted', 2, null),
  person(3, 'María López Díaz', 'PendingReacceptance', 1, 2),
  person(4, null, 'Declined', null, 2),
];

const ANA = 'Ana Ruiz Pérez (número 1001)';
const MARIA = 'María López Díaz (número 1003)';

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

const totalsOf = (workers: AgreementProgressItem[]) => ({
  workers: workers.length,
  withoutAgreement: workers.filter((item) => item.status === 'WithoutAgreement').length,
  accepted: workers.filter((item) => item.status === 'Accepted').length,
  pendingReacceptance: workers.filter((item) => item.status === 'PendingReacceptance').length,
  declined: workers.filter((item) => item.status === 'Declined').length,
});

/**
 * The app at a path against a fake API of the progress: it filters the workers by `status`, gives pages of `pageSize` (the API may give fewer than the
 * `limit` asked) with a cursor that is the index of the next one, and counts every worker in the totals whatever the filter. A registration accepts the
 * version pending of the worker, so the next read shows them as accepted, unless the option `record` answers something else; `holdRecord` keeps its
 * answer until the promise settles.
 */
function renderProgress(
  path: string,
  session: ReturnType<typeof tenantSession>,
  options: {
    workers?: AgreementProgressItem[];
    inForce?: AgreementVersionSummary | null;
    pageSize?: number;
    progress?: () => Reply | undefined;
    record?: (body: AgreementAcceptanceDraft, attempt: number) => Reply | undefined;
    holdRecord?: Promise<void>;
  } = {},
) {
  const sent: Sent[] = [];
  const workers = [...(options.workers ?? WORKERS)];
  const inForce = options.inForce === undefined ? V2 : options.inForce;
  let attempts = 0;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    const headers = new Headers(init.headers);
    sent.push({ method, path: parsed.pathname, search: parsed.searchParams, body, headers });
    const respond = (answer: Reply) =>
      Promise.resolve(
        new Response(answer.body === undefined ? null : JSON.stringify(answer.body), {
          status: answer.status,
          headers:
            answer.body === undefined
              ? {}
              : {
                  'content-type':
                    answer.status < 400 ? 'application/json' : 'application/problem+json',
                },
        }),
      );

    const held = options.holdRecord;
    const recording = method === 'POST' && parsed.pathname.endsWith('/agreement-acceptances');
    const reply = (answer: Reply) =>
      recording && held !== undefined ? held.then(() => respond(answer)) : respond(answer);

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/employers' && method === 'GET') {
      return reply({ status: 200, body: { items: [andina], nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/employers/e1' && method === 'GET') {
      return reply({ status: 200, body: andina });
    }

    if (parsed.pathname === '/api/v1/dpa' && method === 'GET') {
      return reply({ status: 200, body: dpa });
    }

    if (parsed.pathname === '/api/v1/agreements' && method === 'GET') {
      return reply({
        status: 200,
        body: {
          items: [
            {
              id: 'a1',
              employerId: 'e1',
              title: agreementView.title,
              hasDraft: false,
              versionInForce: V2,
            },
          ],
          nextCursor: null,
        },
      });
    }

    if (parsed.pathname === '/api/v1/agreements/a1' && method === 'GET') {
      return reply({ status: 200, body: agreementView });
    }

    if (parsed.pathname === '/api/v1/agreements/a1/acceptance-progress' && method === 'GET') {
      const answer = options.progress?.();
      if (answer !== undefined) {
        return reply(answer);
      }

      const status = parsed.searchParams.get('status');
      const listed = workers.filter((item) => status === null || item.status === status);
      const start = Number(parsed.searchParams.get('cursor') ?? '0');
      const size = options.pageSize ?? Number(parsed.searchParams.get('limit') ?? '50');
      const items = listed.slice(start, start + size);
      const page: AgreementProgress = {
        agreementId: 'a1',
        employerId: 'e1',
        versionInForce: inForce,
        totals: totalsOf(workers),
        items,
        nextCursor: start + size < listed.length ? String(start + size) : null,
      };
      return reply({ status: 200, body: page });
    }

    const employeeId = /^\/api\/v1\/employees\/([^/]+)\/agreement-acceptances$/.exec(
      parsed.pathname,
    )?.[1];
    if (employeeId !== undefined && method === 'POST') {
      attempts += 1;
      const draft = body as AgreementAcceptanceDraft;
      const answer = options.record?.(draft, attempts);
      if (answer !== undefined) {
        return reply(answer);
      }

      const index = workers.findIndex((item) => item.employeeId === employeeId);
      const worker = workers[index];
      if (worker === undefined) {
        return reply(problem(404, 'NotFound'));
      }

      workers[index] = {
        ...worker,
        status: 'Accepted',
        acceptedVersionNumber: worker.pendingVersionNumber,
        pendingVersionNumber: null,
      };
      return reply({
        status: 201,
        body: {
          acceptanceId: 'acc-1',
          versionId: draft.versionId,
          versionNumber: 2,
          action: 'Accepted',
          channel: draft.channel,
          recordedAt: '2026-12-08T17:42:00Z',
          status: 'Accepted',
        },
      });
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);
  return { sent };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const PROGRESS = '/configuracion/convenio/a1/avance';
const PROGRESS_API = '/api/v1/agreements/a1/acceptance-progress';
const RECORD_API = '/api/v1/employees/emp-1/agreement-acceptances';

const reads = (sent: Sent[]) => requests(sent, 'GET', PROGRESS_API);

/** Opens the registration of Ana from her row. */
async function openAna(user: ReturnType<typeof userEvent.setup>) {
  await user.click(
    await screen.findByRole('button', {
      name: `Registrar la aceptación en papel, CCT o reglamento de ${ANA}`,
    }),
  );
  return screen.getByRole('region', { name: `Registrar la aceptación de ${ANA}` });
}

/** Fills the registration open: the channel, the reference and the confirmation. */
async function fill(
  user: ReturnType<typeof userEvent.setup>,
  panel: HTMLElement,
  channel: string,
  reference: string,
) {
  await user.click(within(panel).getByRole('radio', { name: channel }));
  await user.type(within(panel).getByLabelText(/^Referencia/), reference);
  await user.click(
    within(panel).getByRole('checkbox', {
      name: 'Confirmo que el documento que respalda la aceptación es de la versión 2 del convenio.',
    }),
  );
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

describe('UX-097, who reaches the progress of the acceptance', () => {
  it('RF_ADM_013_CA1_leads_from_the_editor_and_the_list_of_the_agreements_to_the_progress', async () => {
    renderProgress('/configuracion/convenio/a1', admin);

    expect(
      await screen.findByRole('link', { name: 'Ver el avance de la aceptación' }),
    ).toHaveAttribute('href', PROGRESS);
  });

  it('offers the progress of each agreement from its row of the list', async () => {
    renderProgress('/configuracion/convenio', admin);

    const row = await screen.findByRole('row', { name: /Comercial Andina/ });
    expect(
      within(row).getByRole('link', {
        name: 'Ver el avance de la aceptación del convenio de Comercial Andina',
      }),
    ).toHaveAttribute('href', PROGRESS);
  });

  it('opens the progress to HR, with Agreement.View, and the way to register with Agreement.RecordAcceptance, but no way to the editor', async () => {
    renderProgress(PROGRESS, hr);

    expect(
      await screen.findByRole('heading', { name: 'Avance de la aceptación del convenio' }),
    ).toBeVisible();
    expect(await screen.findByRole('row', { name: /Ana Ruiz Pérez/ })).toBeVisible();
    expect(
      screen.getByRole('button', {
        name: `Registrar la aceptación en papel, CCT o reglamento de ${ANA}`,
      }),
    ).toBeEnabled();
    expect(screen.queryByRole('link', { name: 'Volver al convenio' })).not.toBeInTheDocument();
  });

  it('keeps the entry of the settings for whoever lists the agreements (Agreement.Manage)', async () => {
    renderProgress('/configuracion', hr);

    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    expect(
      within(screens).queryByRole('link', { name: /Convenio y aviso de privacidad/ }),
    ).not.toBeInTheDocument();
  });

  it('shows the progress to the auditor without the way to register an acceptance', async () => {
    renderProgress(PROGRESS, auditor);

    expect(await screen.findByRole('row', { name: /Ana Ruiz Pérez/ })).toBeVisible();
    expect(screen.queryByRole('button', { name: /Registrar la aceptación/ })).toBeNull();
    expect(screen.queryByRole('columnheader', { name: 'Acciones' })).toBeNull();
  });

  it('never shows it, nor reads it, to whoever does not hold Agreement.View', async () => {
    const { sent } = renderProgress(PROGRESS, noAgreement);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(reads(sent)).toHaveLength(0);
  });
});

describe('UX-097, the progress of the acceptance', () => {
  it('RF_ADM_013_CA1_shows_the_share_accepted_the_totals_and_the_standing_of_each_worker', async () => {
    renderProgress(PROGRESS, admin);

    const summary = await screen.findByRole('region', { name: 'Avance' });
    expect(within(summary).getByText(/^25\s?% aceptado$/)).toBeVisible();
    expect(summary).toHaveTextContent('1 de 4 personas no tienen nada por aceptar.');
    expect(summary).toHaveTextContent(
      /Personas4.*Aceptaron1.*Sin convenio aceptado1.*Deben aceptar de nuevo1.*Rechazaron1/,
    );
    expect(await screen.findByText('Razón social: Comercial Andina')).toBeVisible();
    expect(screen.getByText('Versión vigente: 2, publicada el 02/11/2026.')).toBeVisible();
    expect(screen.getByText(V2.contentSha256)).toBeVisible();

    const ana = screen.getByRole('row', { name: /Ana Ruiz Pérez/ });
    expect(ana).toHaveTextContent(/1001.*Sin convenio aceptado.*Ninguna.*2/);
    const luis = screen.getByRole('row', { name: /Luis Gómez Soto/ });
    expect(luis).toHaveTextContent(/1002.*Aceptó.*2.*Ninguna/);
    expect(within(luis).queryByRole('button')).toBeNull();
    const maria = screen.getByRole('row', { name: /María López Díaz/ });
    expect(maria).toHaveTextContent(/1003.*Debe aceptar de nuevo.*1.*2/);
    const unnamed = screen.getByRole('row', { name: /1004/ });
    expect(unnamed).toHaveTextContent(/Sin nombre.*Rechazó/);
    // Whoever declined in the app may still have accepted on paper: the version in force is pending for them.
    expect(
      within(unnamed).getByRole('button', {
        name: 'Registrar la aceptación en papel, CCT o reglamento de la persona con número 1004',
      }),
    ).toBeEnabled();
  });

  it('says that there is nothing to accept without a version in force, and offers no registration', async () => {
    renderProgress(PROGRESS, admin, {
      inForce: null,
      workers: [person(1, 'Ana Ruiz Pérez', 'WithoutAgreement', null, null)],
    });

    expect(
      await screen.findByText('No hay una versión vigente: nadie tiene una versión por aceptar.'),
    ).toBeVisible();
    expect(await screen.findByRole('row', { name: /Ana Ruiz Pérez/ })).toBeVisible();
    expect(screen.queryByRole('button', { name: /Registrar la aceptación/ })).toBeNull();
  });

  it('says that nobody is within reach when the employer has no worker today', async () => {
    renderProgress(PROGRESS, admin, { workers: [] });

    expect(
      await screen.findByText(
        'Nadie a tu alcance tiene hoy una relación laboral vigente con esta razón social.',
      ),
    ).toBeVisible();
    expect(screen.queryByText(/% aceptado/)).toBeNull();
  });

  it('offers no registration while the row still follows an older version (the projection a moment after a publication)', async () => {
    renderProgress(PROGRESS, admin, {
      inForce: version(3),
      workers: [person(3, 'María López Díaz', 'PendingReacceptance', 1, 2)],
    });

    const row = await screen.findByRole('row', { name: /María López Díaz/ });
    expect(row).toHaveTextContent('Se está actualizando; vuelve a cargar en un momento.');
    expect(within(row).queryByRole('button')).toBeNull();
  });

  it('says that the agreement does not exist (404)', async () => {
    renderProgress(PROGRESS, admin, { progress: () => problem(404, 'NotFound') });

    expect(await screen.findByText('El convenio no existe o ya no está disponible.')).toBeVisible();
  });

  it('reads the next page with its cursor and the same filter', async () => {
    const user = userEvent.setup();
    const { sent } = renderProgress(PROGRESS, admin, {
      pageSize: 2,
      workers: [
        ...WORKERS,
        person(5, 'Pedro Díaz Mora', 'WithoutAgreement', null, 2),
        person(6, 'Sofía Vela Ríos', 'WithoutAgreement', null, 2),
      ],
    });

    expect(await screen.findByRole('row', { name: /Luis Gómez Soto/ })).toBeVisible();
    expect(screen.queryByRole('row', { name: /María López Díaz/ })).toBeNull();
    const [first] = reads(sent);
    expect(first?.search.get('limit')).toBe('200');
    expect(first?.search.has('cursor')).toBe(false);
    expect(first?.search.has('status')).toBe(false);

    await user.click(screen.getByRole('button', { name: 'Ver más' }));

    expect(await screen.findByRole('row', { name: /María López Díaz/ })).toBeVisible();
    expect(screen.getByRole('row', { name: /Ana Ruiz Pérez/ })).toBeVisible();
    expect(reads(sent).at(-1)?.search.get('cursor')).toBe('2');

    // The cursor of a filter is asked for with that filter (the API refuses a cursor of another one, 400).
    await user.selectOptions(screen.getByLabelText('Estado'), 'WithoutAgreement');
    expect(await screen.findByRole('row', { name: /Pedro Díaz Mora/ })).toBeVisible();
    expect(screen.queryByRole('row', { name: /Sofía Vela Ríos/ })).toBeNull();
    await user.click(await screen.findByRole('button', { name: 'Ver más' }));

    expect(await screen.findByRole('row', { name: /Sofía Vela Ríos/ })).toBeVisible();
    const last = reads(sent).at(-1);
    expect(last?.search.get('cursor')).toBe('2');
    expect(last?.search.get('status')).toBe('WithoutAgreement');
    expect(last?.search.get('limit')).toBe('200');
    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Ver más' })).toBeNull();
    });
  });

  it('filters the list by a standing with the status of the API and keeps the totals of everyone', async () => {
    const user = userEvent.setup();
    const { sent } = renderProgress(PROGRESS, admin);

    await screen.findByRole('row', { name: /Ana Ruiz Pérez/ });
    await user.selectOptions(screen.getByLabelText('Estado'), 'PendingReacceptance');

    expect(await screen.findByRole('row', { name: /María López Díaz/ })).toBeVisible();
    await waitFor(() => {
      expect(screen.queryByRole('row', { name: /Ana Ruiz Pérez/ })).toBeNull();
    });
    expect(reads(sent).at(-1)?.search.get('status')).toBe('PendingReacceptance');
    expect(screen.getByRole('region', { name: 'Avance' })).toHaveTextContent(/Personas4/);

    await user.selectOptions(screen.getByLabelText('Estado'), 'Declined');
    expect(await screen.findByRole('row', { name: /1004/ })).toBeVisible();
    expect(reads(sent).at(-1)?.search.get('status')).toBe('Declined');
  });

  it('says when nobody is in the standing chosen', async () => {
    const user = userEvent.setup();
    renderProgress(PROGRESS, admin, { workers: WORKERS.slice(0, 2) });

    await screen.findByRole('row', { name: /Ana Ruiz Pérez/ });
    await user.selectOptions(screen.getByLabelText('Estado'), 'Declined');

    expect(await screen.findByText('Nadie está en ese estado.')).toBeVisible();
  });
});

describe('UX-097, the acceptance on paper, CCT or regulation', () => {
  it('RN_189_registers_on_paper_the_version_pending_with_its_hash_and_an_Idempotency_Key_and_reads_the_progress_again', async () => {
    const user = userEvent.setup();
    const { sent } = renderProgress(PROGRESS, hr);

    const panel = await openAna(user);
    expect(
      within(panel).getByRole('heading', { name: `Registrar la aceptación de ${ANA}` }),
    ).toHaveFocus();
    expect(panel).toHaveTextContent('Versión 2 del convenio, publicada el 02/11/2026.');
    expect(panel).toHaveTextContent(V2.contentSha256);
    expect(panel).toHaveTextContent(
      'La aceptación cuenta desde que la registras, no desde el día en que se firmó.',
    );
    const before = reads(sent).length;
    await fill(user, panel, 'Papel firmado', 'Expediente 1001, archivo de RH');
    await user.click(within(panel).getByRole('button', { name: 'Registrar la aceptación' }));

    expect(
      await screen.findByText(
        `Registraste la aceptación de ${ANA} de la versión 2 (Papel firmado) el 08/12/2026 a las 11:42, hora de la Ciudad de México.`,
      ),
    ).toBeVisible();
    const [record] = requests(sent, 'POST', RECORD_API);
    expect(record?.body).toEqual({
      versionId: 'v2',
      channel: 'Paper',
      externalReference: 'Expediente 1001, archivo de RH',
      contentSha256: V2.contentSha256,
    });
    expect(record?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(record?.headers.has('If-Match')).toBe(false);
    expect(screen.queryByRole('region', { name: `Registrar la aceptación de ${ANA}` })).toBeNull();
    // The progress is read again, and Ana has nothing more to accept.
    await waitFor(() => {
      expect(reads(sent).length).toBeGreaterThan(before);
    });
    await waitFor(() => {
      expect(screen.getByRole('row', { name: /Ana Ruiz Pérez/ })).toHaveTextContent('Aceptó');
    });
    // No name and no reference ever travel in a URL: only the opaque ids.
    for (const request of sent) {
      const url = `${request.path}?${request.search.toString()}`;
      expect(url).not.toMatch(/Ana|Ruiz|Expediente/);
    }
  });

  it('registers a clause of the collective contract with its reference without the spaces at its ends', async () => {
    const user = userEvent.setup();
    const { sent } = renderProgress(PROGRESS, hr);

    const panel = await openAna(user);
    await fill(user, panel, 'Cláusula del contrato colectivo (CCT)', '  CCT 2026, cláusula 14  ');
    await user.click(within(panel).getByRole('button', { name: 'Registrar la aceptación' }));

    expect(await screen.findByText(/Registraste la aceptación/)).toHaveTextContent(
      '(Cláusula del contrato colectivo (CCT))',
    );
    expect(requests(sent, 'POST', RECORD_API)[0]?.body).toMatchObject({
      channel: 'Cct',
      externalReference: 'CCT 2026, cláusula 14',
    });
  });

  it('sends nothing until the channel, the reference and the confirmation are given, and nothing when cancelled', async () => {
    const user = userEvent.setup();
    const { sent } = renderProgress(PROGRESS, hr);

    const panel = await openAna(user);
    await user.click(within(panel).getByRole('button', { name: 'Registrar la aceptación' }));

    expect(await within(panel).findByText('Revisa 3 campos:')).toBeVisible();
    expect(within(panel).getAllByText('Elige el medio de la aceptación.')).not.toHaveLength(0);
    expect(
      within(panel).getAllByText(
        'Escribe la referencia en una sola línea, de hasta 200 caracteres.',
      ),
    ).not.toHaveLength(0);
    expect(
      within(panel).getAllByText('Confirma que el documento es de la versión 2 del convenio.'),
    ).not.toHaveLength(0);
    expect(within(panel).getByRole('checkbox')).toHaveAccessibleDescription(
      'Confirma que el documento es de la versión 2 del convenio.',
    );

    // A reference of blanks is no reference.
    await user.click(within(panel).getByRole('radio', { name: 'Reglamento interior de trabajo' }));
    await user.type(within(panel).getByLabelText(/^Referencia/), '   ');
    await user.click(within(panel).getByRole('checkbox'));
    await user.click(within(panel).getByRole('button', { name: 'Registrar la aceptación' }));
    expect(await within(panel).findByText('Revisa 1 campo:')).toBeVisible();

    await user.click(within(panel).getByRole('button', { name: 'Cancelar' }));
    expect(screen.queryByRole('region', { name: `Registrar la aceptación de ${ANA}` })).toBeNull();
    expect(requests(sent, 'POST', RECORD_API)).toHaveLength(0);
  });

  it.each([
    [
      'a worker out of reach or a version that no longer exists (404)',
      problem(404, 'NotFound'),
      'No se registró nada: la persona ya no está a tu alcance o la versión ya no existe. El avance se volvió a cargar.',
    ],
    [
      'a version that is no longer the one pending (409 InvalidStateTransition)',
      problem(409, 'InvalidStateTransition'),
      'No se registró nada: la persona ya no tiene esta versión por aceptar (quizá ya la aceptó o se publicó otra) o ya no tiene una relación laboral vigente con esta razón social. El avance se volvió a cargar.',
    ],
    [
      'a hash that is not the one of the version (409 AgreementContentMismatch)',
      problem(409, 'AgreementContentMismatch'),
      'No se registró nada: la huella no coincide con el texto de la versión. El avance se volvió a cargar; revisa que el documento sea de la versión vigente.',
    ],
  ])(
    'says that nothing was recorded for %s and reads the progress again',
    async (_, answer, message) => {
      const user = userEvent.setup();
      const { sent } = renderProgress(PROGRESS, hr, { record: () => answer });

      const panel = await openAna(user);
      const before = reads(sent).length;
      await fill(user, panel, 'Papel firmado', 'Expediente 1001');
      await user.click(within(panel).getByRole('button', { name: 'Registrar la aceptación' }));

      expect(await within(panel).findByRole('alert')).toHaveTextContent(message);
      expect(within(panel).queryByRole('button', { name: 'Registrar la aceptación' })).toBeNull();
      await waitFor(() => {
        expect(reads(sent).length).toBeGreaterThan(before);
      });

      await user.click(within(panel).getByRole('button', { name: 'Cerrar' }));
      expect(
        screen.queryByRole('region', { name: `Registrar la aceptación de ${ANA}` }),
      ).toBeNull();
    },
  );

  it('says in its field what the API refused (400) and the rest above the buttons', async () => {
    const user = userEvent.setup();
    renderProgress(PROGRESS, hr, {
      record: () =>
        problem(400, 'ValidationFailed', {
          externalReference: [
            'La referencia va en una sola línea y tiene a lo más 200 caracteres.',
          ],
          versionId: ['Falta la versión del convenio que aceptó el trabajador.'],
        }),
    });

    const panel = await openAna(user);
    await fill(user, panel, 'Papel firmado', 'Expediente 1001');
    await user.click(within(panel).getByRole('button', { name: 'Registrar la aceptación' }));

    const reference = within(panel).getByLabelText(/^Referencia/);
    await waitFor(() => {
      expect(reference).toHaveAccessibleDescription(
        expect.stringContaining(
          'La referencia va en una sola línea y tiene a lo más 200 caracteres.',
        ),
      );
    });
    expect(reference).toHaveFocus();
    expect(
      within(panel).getByText('Falta la versión del convenio que aceptó el trabajador.'),
    ).toBeVisible();
  });

  it('says that the role cannot register it (403)', async () => {
    const user = userEvent.setup();
    renderProgress(PROGRESS, hr, { record: () => problem(403, 'Forbidden') });

    const panel = await openAna(user);
    await fill(user, panel, 'Papel firmado', 'Expediente 1001');
    await user.click(within(panel).getByRole('button', { name: 'Registrar la aceptación' }));

    expect(await within(panel).findByText('No puedes registrar esta aceptación')).toBeVisible();
    expect(
      within(panel).getByText(
        'Tu rol no permite registrar aceptaciones de esta persona, o ya no está a tu alcance.',
      ),
    ).toBeVisible();
  });

  it('sends the same Idempotency-Key again when the first answer failed, so the API repeats it instead of registering twice', async () => {
    const user = userEvent.setup();
    const { sent } = renderProgress(PROGRESS, hr, {
      record: (_, attempt) => (attempt === 1 ? problem(500, 'InternalError') : undefined),
    });

    const panel = await openAna(user);
    await fill(user, panel, 'Papel firmado', 'Expediente 1001');
    await user.click(within(panel).getByRole('button', { name: 'Registrar la aceptación' }));
    expect(await within(panel).findByText(/7F3K-2QXA/)).toBeVisible();

    await user.click(within(panel).getByRole('button', { name: 'Registrar la aceptación' }));

    expect(await screen.findByText(/Registraste la aceptación/)).toBeVisible();
    const [first, second] = requests(sent, 'POST', RECORD_API);
    expect(first?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(second?.headers.get('Idempotency-Key')).toBe(first?.headers.get('Idempotency-Key'));
  });

  it('keeps the registration of someone else open, with what was written, when an earlier one answers after it was left', async () => {
    const user = userEvent.setup();
    const gate: { open?: () => void } = {};
    const held = new Promise<void>((resolve) => {
      gate.open = resolve;
    });
    const { sent } = renderProgress(PROGRESS, hr, { holdRecord: held });

    const panel = await openAna(user);
    await fill(user, panel, 'Papel firmado', 'Expediente 1001');
    await user.click(within(panel).getByRole('button', { name: 'Registrar la aceptación' }));
    await waitFor(() => {
      expect(requests(sent, 'POST', RECORD_API)).toHaveLength(1);
    });
    // While the registration of Ana is on its way, HR opens that of María and starts writing.
    await user.click(
      screen.getByRole('button', {
        name: `Registrar la aceptación en papel, CCT o reglamento de ${MARIA}`,
      }),
    );
    const other = screen.getByRole('region', { name: `Registrar la aceptación de ${MARIA}` });
    await user.type(within(other).getByLabelText(/^Referencia/), 'Expediente 1003');

    await act(async () => {
      gate.open?.();
      await held;
    });

    expect(
      await screen.findByText(
        /^Registraste la aceptación de Ana Ruiz Pérez \(número 1001\) de la versión 2/,
      ),
    ).toBeVisible();
    const still = screen.getByRole('region', { name: `Registrar la aceptación de ${MARIA}` });
    expect(within(still).getByLabelText(/^Referencia/)).toHaveValue('Expediente 1003');
  });
});
