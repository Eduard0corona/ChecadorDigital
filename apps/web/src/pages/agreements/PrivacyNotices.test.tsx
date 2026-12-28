import type {
  CreatePrivacyNoticeDraft,
  EmployerView,
  PrivacyNoticeEdit,
  PrivacyNoticeSummary,
  PrivacyNoticeVersionSummary,
  PrivacyNoticeView,
  PublishPrivacyNoticeDraft,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { pagesClientOf } from '../../app/protectedCache';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Agreement.Manage') ? ['TenantAdmin'] : ['HR'],
  permissions,
  permissionsOverOthers: permissions,
});
const admin = tenantSession(['Organization.View', 'Agreement.Manage', 'Employer.Manage']);
const hr = tenantSession(['Organization.View', 'Organization.Manage', 'Agreement.View']);

const employer = (id: string, legalName: string, status = 'Active'): EmployerView => ({
  id,
  legalName,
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
  status,
  etag: `"etag-${id}"`,
});
const andina = employer('e1', 'Comercial Andina');
const norte = employer('e2', 'Logística del Norte');
const sur = employer('e3', 'Servicios del Sur');

/** The six sections of art. 15 of the full notice, as the API names them (`DocumentSections.FullPrivacyNotice`). */
const SECTIONS = [
  { key: 'responsable', name: 'Identidad y domicilio del responsable' },
  { key: 'finalidades', name: 'Finalidades del tratamiento' },
  { key: 'limitar-uso', name: 'Opciones para limitar el uso o la divulgación' },
  { key: 'derechos-arco', name: 'Medios para ejercer los derechos ARCO' },
  { key: 'transferencias', name: 'Transferencias de datos' },
  { key: 'cambios-al-aviso', name: 'Procedimiento para comunicar cambios al aviso' },
];

/** The sections of a draft as the API detects them: a heading of level 2 that ends in the anchor of its key, with text under it. */
const sectionsOf = (text: string | null) =>
  SECTIONS.map((section) => ({
    ...section,
    present:
      text !== null && new RegExp(`^## .*\\{#${section.key}\\}\\s*\\n+[^#\\s]`, 'm').test(text),
  }));

/** The catalog of the variables of a notice and which ones the API fills today (`PrivacyNoticeRules.AvailableVariables`). */
const VARIABLES = [
  { key: 'razon_social', description: 'Nombre de la razón social', available: true },
  {
    key: 'domicilio_responsable',
    description: 'Domicilio de la razón social como responsable de los datos',
    available: false,
  },
  {
    key: 'contacto_de_datos',
    description: 'Persona o departamento de datos personales',
    available: true,
  },
  {
    key: 'datos_por_metodo',
    description: 'Datos que se registran por método habilitado',
    available: false,
  },
  {
    key: 'subencargados',
    description: 'Subencargados y dónde se guardan los datos',
    available: false,
  },
];

const AVAILABLE = new Set(['razon_social', 'contacto_de_datos']);

/** A full notice with its six sections and only variables the API fills. */
const FULL = SECTIONS.map(
  (section) =>
    `## ${section.name} {#${section.key}}\n\n${section.key === 'responsable' ? '{razon_social} es responsable de tus datos. Escribe a {contacto_de_datos}.' : 'Texto de la sección.'}`,
).join('\n\n');

/** The full notice the API generates (`PrivacyNoticeTemplates.Full`), with variables that have no source yet. */
const FULL_GENERATED = [
  '# Aviso de privacidad integral',
  '',
  '## Identidad y domicilio del responsable {#responsable}',
  '',
  '{razon_social}, con domicilio en {domicilio_responsable}, es responsable del tratamiento de tus datos personales.',
  '',
  '## Transferencias de datos {#transferencias}',
  '',
  'Tus datos se guardan con estos encargados: {subencargados}.',
].join('\n');

const SIMPLIFIED = [
  '# Aviso de privacidad simplificado',
  '',
  '{razon_social} trata tus datos personales para llevar el registro de tu jornada.',
  '',
  'Para ejercer tus derechos ARCO, comunícate con {contacto_de_datos}.',
].join('\n');

const SIMPLIFIED_GENERATED = `${SIMPLIFIED}\n\nLos datos que se registran son: {datos_por_metodo}.`;

const CONTACT = 'Departamento de Datos Personales, datos@andina.mx';

const sha = (start: string) => start.padEnd(64, '0');

const version = (
  kind: string,
  number: number,
  overrides: Partial<PrivacyNoticeVersionSummary> = {},
): PrivacyNoticeVersionSummary => ({
  id: `${kind === 'Full' ? 'f' : 's'}${String(number)}`,
  kind,
  versionNumber: number,
  status: 'Published',
  isSubstantial: true,
  publishedAt: '2026-11-02T18:30:00Z',
  publishedByUserId: 'u-admin',
  contentSha256: sha(`b7e2d1c4a9f0${String(number)}`),
  ...overrides,
});

const notice = (overrides: Partial<PrivacyNoticeView> = {}): PrivacyNoticeView => {
  const full = overrides.fullDraftMarkdown === undefined ? FULL : overrides.fullDraftMarkdown;
  return {
    id: 'p1',
    employerId: 'e1',
    dataContact: CONTACT,
    fullDraftMarkdown: full,
    fullDraftSha256: full === null ? null : sha('f1'),
    fullDraftSections: sectionsOf(full),
    simplifiedDraftMarkdown: SIMPLIFIED,
    simplifiedDraftSha256: sha('51'),
    variables: VARIABLES,
    versions: [],
    etag: '"etag-1"',
    ...overrides,
  };
};

interface Sent {
  method: string;
  url: string;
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

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

const summaryOf = (view: PrivacyNoticeView): PrivacyNoticeSummary => ({
  id: view.id,
  employerId: view.employerId,
  hasDataContact: view.dataContact !== null,
  hasFullDraft: view.fullDraftMarkdown !== null,
  hasSimplifiedDraft: view.simplifiedDraftMarkdown !== null,
  fullInForce:
    view.versions.find((item) => item.kind === 'Full' && item.status === 'Published') ?? null,
  simplifiedInForce:
    view.versions.find((item) => item.kind === 'Simplified' && item.status === 'Published') ?? null,
});

const variablesOf = (text: string) => [...text.matchAll(/\{([a-z][a-z0-9_]*)\}/g)].map((m) => m[1]);

/**
 * The app at a path against a fake API of the employers and the privacy notices. A save checks its If-Match, keeps the contact trimmed and detects the
 * sections as the API does; a publication checks, in the order of the API, the draft, the contact, the variables and the sections, numbers the version
 * within its kind, makes the first of each kind substantial whatever it receives, asks for `isSubstantial` from the second, and empties the draft of the
 * kind; each write answers the reply of its option instead when the option gives one.
 */
function renderNotices(
  path: string | { pathname: string; state: unknown },
  session: ReturnType<typeof tenantSession>,
  options: {
    employers?: EmployerView[];
    notices?: PrivacyNoticeView[];
    versionTexts?: Record<string, string>;
    create?: (body: CreatePrivacyNoticeDraft) => Reply | undefined;
    save?: (body: PrivacyNoticeEdit) => Reply | undefined;
    publish?: (body: PublishPrivacyNoticeDraft) => Reply | undefined;
    read?: () => Reply | undefined;
    /** Holds the answer of a save that the API accepted until the promise settles (a slow network). */
    holdSave?: () => Promise<void>;
  } = {},
) {
  const sent: Sent[] = [];
  const employers = options.employers ?? [andina, norte];
  const stored = [...(options.notices ?? [])];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    const headers = new Headers(init.headers);
    sent.push({ method, url, path: parsed.pathname, body, headers });
    const reply = (answer: Reply) =>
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
    const etag = `"etag-${String(sent.length)}"`;

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/employers' && method === 'GET') {
      return reply({ status: 200, body: { items: employers, nextCursor: null } });
    }

    const employerId = /^\/api\/v1\/employers\/([^/]+)$/.exec(parsed.pathname)?.[1];
    if (employerId !== undefined && method === 'GET') {
      const found = employers.find((item) => item.id === employerId);
      return reply(found === undefined ? problem(404, 'NotFound') : { status: 200, body: found });
    }

    if (parsed.pathname === '/api/v1/privacy-notices' && method === 'GET') {
      return reply({ status: 200, body: { items: stored.map(summaryOf), nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/privacy-notices' && method === 'POST') {
      const draft = body as CreatePrivacyNoticeDraft;
      const answer = options.create?.(draft);
      if (answer !== undefined) {
        return reply(answer);
      }

      const created = notice({
        id: 'p-new',
        employerId: draft.employerId ?? '',
        dataContact: draft.dataContact,
        fullDraftMarkdown: draft.fullDraftMarkdown ?? FULL_GENERATED,
        simplifiedDraftMarkdown: draft.simplifiedDraftMarkdown ?? SIMPLIFIED_GENERATED,
        etag,
      });
      stored.push(created);
      return reply({ status: 201, body: created });
    }

    const [, id, rest] = /^\/api\/v1\/privacy-notices\/([^/]+)(\/.*)?$/.exec(parsed.pathname) ?? [];
    const index = stored.findIndex((item) => item.id === id);
    const current = stored[index];
    if (id === undefined || current === undefined) {
      return reply(problem(404, 'NotFound'));
    }

    if (rest === undefined && method === 'GET') {
      return reply(options.read?.() ?? { status: 200, body: current });
    }

    if (rest === undefined && method === 'PUT') {
      const edit = body as PrivacyNoticeEdit;
      const answer = options.save?.(edit);
      if (answer !== undefined) {
        return reply(answer);
      }

      if (headers.get('If-Match') !== current.etag) {
        return reply(problem(412, 'ConcurrencyConflict'));
      }

      const saved: PrivacyNoticeView = {
        ...current,
        dataContact: edit.dataContact?.trim() ?? null,
        fullDraftMarkdown: edit.fullDraftMarkdown,
        fullDraftSha256: edit.fullDraftMarkdown === null ? null : sha('d4'),
        fullDraftSections: sectionsOf(edit.fullDraftMarkdown),
        simplifiedDraftMarkdown: edit.simplifiedDraftMarkdown,
        simplifiedDraftSha256: edit.simplifiedDraftMarkdown === null ? null : sha('d5'),
        etag,
      };
      stored[index] = saved;
      const accepted = reply({ status: 200, body: saved });
      return options.holdSave === undefined ? accepted : options.holdSave().then(() => accepted);
    }

    if (rest === '/publish' && method === 'POST') {
      const draft = body as PublishPrivacyNoticeDraft;
      const answer = options.publish?.(draft);
      if (answer !== undefined) {
        return reply(answer);
      }

      if (headers.get('If-Match') !== current.etag) {
        return reply(problem(412, 'ConcurrencyConflict'));
      }

      const kind = draft.kind === 'Full' ? 'Full' : 'Simplified';
      const text = kind === 'Full' ? current.fullDraftMarkdown : current.simplifiedDraftMarkdown;
      if (text === null) {
        return reply(problem(409, 'InvalidStateTransition'));
      }

      if (current.dataContact === null) {
        return reply(problem(422, 'DataContactMissing'));
      }

      if (variablesOf(text).some((name) => !AVAILABLE.has(name ?? ''))) {
        return reply(problem(422, 'TemplateVariableUnavailable'));
      }

      if (kind === 'Full' && sectionsOf(text).some((section) => !section.present)) {
        return reply(problem(422, 'PrivacyNoticeSectionsMissing'));
      }

      const ofKind = current.versions.filter((item) => item.kind === kind);
      const first = ofKind.length === 0;
      if (!first && draft.isSubstantial === null) {
        return reply(
          problem(400, 'ValidationFailed', {
            isSubstantial: ['Indica si el cambio es sustancial.'],
          }),
        );
      }

      const published: PrivacyNoticeView = {
        ...current,
        ...(kind === 'Full'
          ? { fullDraftMarkdown: null, fullDraftSha256: null, fullDraftSections: sectionsOf(null) }
          : { simplifiedDraftMarkdown: null, simplifiedDraftSha256: null }),
        versions: [
          version(kind, ofKind.length + 1, {
            isSubstantial: first || draft.isSubstantial === true,
            publishedAt: '2026-12-08T17:00:00Z',
          }),
          ...current.versions.map((item) =>
            item.kind === kind && item.status === 'Published'
              ? { ...item, status: 'Superseded' }
              : item,
          ),
        ],
        etag,
      };
      stored[index] = published;
      return reply({ status: 200, body: published });
    }

    const versionId = /^\/versions\/([^/]+)$/.exec(rest ?? '')?.[1];
    const summary = current.versions.find((item) => item.id === versionId);
    if (summary !== undefined && method === 'GET') {
      return reply({
        status: 200,
        body: {
          ...summary,
          privacyNoticeId: current.id,
          contentMarkdown: options.versionTexts?.[summary.id] ?? SIMPLIFIED,
          sections: summary.kind === 'Full' ? SECTIONS.map((section) => section.key) : [],
        },
      });
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, router, stored, queryClient };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const LIST = '/configuracion/convenio/aviso-de-privacidad';
const NEW = '/configuracion/convenio/aviso-de-privacidad/nuevo';
const EDITOR = '/configuracion/convenio/aviso-de-privacidad/p1';
const NOTICE = '/api/v1/privacy-notices/p1';
const PUBLISH = '/api/v1/privacy-notices/p1/publish';

const draftBox = (kind: 'integral' | 'simplificado') =>
  screen.findByLabelText<HTMLTextAreaElement>(new RegExp(`^Texto del aviso ${kind}`));

const contactBox = () => screen.findByLabelText<HTMLInputElement>(/^Contacto de datos personales/);

/** Shows the draft of a kind in the editor. */
async function choose(user: ReturnType<typeof userEvent.setup>, kind: 'integral' | 'simplificado') {
  await user.click(
    within(await screen.findByRole('group', { name: 'Borrador que editas' })).getByRole('radio', {
      name: `Aviso ${kind}`,
    }),
  );
}

/** Replaces a whole field with a text, as a person who pastes it. */
async function replace(user: ReturnType<typeof userEvent.setup>, box: HTMLElement, text: string) {
  await user.clear(box);
  await user.click(box);
  await user.paste(text);
}

/** The checklist of the sections of art. 15, as each item reads. */
const checklist = () =>
  within(screen.getByRole('list', { name: 'Secciones obligatorias' }))
    .getAllByRole('listitem')
    .map((item) => item.textContent);

beforeEach(() => {
  // jsdom lays nothing out: the area of the list measures what a browser would.
  vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
  vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-097, the privacy notice in the settings', () => {
  it('offers the privacy notice as a tab of the entry "Convenio y aviso de privacidad" (09 §3.5)', async () => {
    const user = userEvent.setup();
    const { router } = renderNotices('/configuracion', admin);

    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    await user.click(within(screens).getByRole('link', { name: /Convenio y aviso de privacidad/ }));
    const tabs = await screen.findByRole('navigation', { name: 'Secciones del convenio' });
    expect(
      within(tabs)
        .getAllByRole('link')
        .map((link) => link.textContent),
    ).toEqual(['Convenios', 'Aviso de privacidad', 'Contrato de encargo']);

    await user.click(within(tabs).getByRole('link', { name: 'Aviso de privacidad' }));

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Aviso de privacidad' }),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe(LIST);
    expect(
      within(screen.getByRole('navigation', { name: 'Secciones del convenio' })).getByRole('link', {
        name: 'Aviso de privacidad',
      }),
    ).toHaveAttribute('aria-current', 'page');
  });

  it('never shows it, nor its screens, to whoever does not hold Agreement.Manage', async () => {
    const { sent } = renderNotices(EDITOR, hr, { notices: [notice()] });

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeVisible();
    expect(sent.some((request) => request.path.startsWith('/api/v1/privacy-notices'))).toBe(false);
  });
});

describe('UX-097, the privacy notices of the employers', () => {
  it('RF_ADM_014_lists_each_employer_with_its_notice_its_data_contact_its_drafts_and_the_versions_in_force', async () => {
    renderNotices(LIST, admin, {
      employers: [andina, norte, sur],
      notices: [
        notice({
          fullDraftMarkdown: null,
          versions: [
            version('Full', 2, { publishedAt: '2026-12-01T15:45:00Z' }),
            version('Full', 1, { status: 'Superseded' }),
          ],
        }),
        notice({ id: 'p3', employerId: 'e3', dataContact: null }),
      ],
    });

    const row = await screen.findByRole('row', { name: /Comercial Andina/ });
    expect(row).toHaveTextContent('Vigente solo el integral');
    expect(row).toHaveTextContent('Simplificado');
    expect(row).toHaveTextContent('Versión 2 · 01/12/2026');
    expect(row).toHaveTextContent('Ninguna');
    expect(
      within(row).getByRole('link', { name: 'Abrir el aviso de privacidad de Comercial Andina' }),
    ).toHaveAttribute('href', EDITOR);

    const noContact = screen.getByRole('row', { name: /Servicios del Sur/ });
    expect(noContact).toHaveTextContent('Falta el contacto de datos');
    expect(noContact).toHaveTextContent('Integral y simplificado');

    const without = screen.getByRole('row', { name: /Logística del Norte/ });
    expect(without).toHaveTextContent('Sin aviso');
    expect(
      within(without).getByRole('link', {
        name: 'Crear el aviso de privacidad de Logística del Norte',
      }),
    ).toHaveAttribute('href', `${NEW}?razonSocial=e2`);
    expect(screen.getByRole('link', { name: 'Nuevo aviso' })).toHaveAttribute('href', NEW);
  });

  it('PRV_004_creates_the_notice_of_the_employer_chosen_with_the_drafts_the_product_generates_and_its_Idempotency_Key', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderNotices(`${NEW}?razonSocial=e2`, admin, {
      notices: [notice()],
    });

    expect(await screen.findByText(/El producto genera los dos borradores/)).toBeVisible();
    const select = await screen.findByLabelText<HTMLSelectElement>(/^Razón social/);
    // Only the active employers that still have no notice can be chosen.
    expect(within(select).queryByRole('option', { name: 'Comercial Andina' })).toBeNull();
    expect(select).toHaveValue('e2');
    await user.type(await contactBox(), `  ${CONTACT}  `);
    await user.click(screen.getByRole('button', { name: 'Crear el aviso' }));

    expect(await screen.findByText(/Creaste el aviso con los dos borradores/)).toBeVisible();
    expect(router.state.location.pathname).toBe(
      '/configuracion/convenio/aviso-de-privacidad/p-new',
    );
    const [create] = requests(sent, 'POST', '/api/v1/privacy-notices');
    expect(create?.body).toEqual({
      employerId: 'e2',
      dataContact: CONTACT,
      fullDraftMarkdown: null,
      simplifiedDraftMarkdown: null,
    });
    expect(create?.headers.get('Idempotency-Key')).toMatch(UUID);
    // The editor opens on the generated full draft, which still has parts the tenant writes.
    expect(await draftBox('integral')).toHaveValue(FULL_GENERATED);
  });

  it.each([
    [
      'already has a notice (DuplicatePrivacyNotice)',
      problem(409, 'DuplicatePrivacyNotice'),
      'Esa razón social ya tiene un aviso de privacidad. Ábrelo desde la lista para editar sus borradores.',
    ],
    [
      'no longer exists (404)',
      problem(404, 'NotFound'),
      'Esa razón social ya no existe. Elige otra.',
    ],
  ])('says in its field that the employer %s', async (_case, answer, message) => {
    const user = userEvent.setup();
    renderNotices(`${NEW}?razonSocial=e2`, admin, { create: () => answer });

    await user.click(await screen.findByRole('button', { name: 'Crear el aviso' }));

    expect(await screen.findAllByText(message)).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Razón social/)).toHaveFocus();
    expect(screen.getByLabelText(/^Razón social/)).toHaveAccessibleDescription(
      expect.stringContaining(message) as string,
    );
  });
});

describe('UX-097, the editor of the privacy notice', () => {
  it('RF_ADM_014_saves_the_contact_and_both_drafts_with_the_ETag_read_as_If_Match', async () => {
    const user = userEvent.setup();
    const { sent } = renderNotices(EDITOR, admin, {
      notices: [notice({ dataContact: null, simplifiedDraftMarkdown: SIMPLIFIED_GENERATED })],
    });

    expect(
      await screen.findByRole('heading', {
        level: 1,
        name: 'Aviso de privacidad de Comercial Andina',
      }),
    ).toBeVisible();
    await user.type(await contactBox(), `  ${CONTACT} `);
    await choose(user, 'simplificado');
    await replace(user, await draftBox('simplificado'), SIMPLIFIED);
    expect(screen.getByText('Tienes cambios sin guardar.')).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByText(/Guardaste el contacto y los dos borradores/)).toBeVisible();
    const [save] = requests(sent, 'PUT', NOTICE);
    expect(save?.body).toEqual({
      dataContact: CONTACT,
      fullDraftMarkdown: FULL,
      simplifiedDraftMarkdown: SIMPLIFIED,
    });
    expect(save?.headers.get('If-Match')).toBe('"etag-1"');
    // PUT /privacy-notices/{id} takes If-Match and nothing else.
    expect(save?.headers.get('Idempotency-Key')).toBeNull();
    expect(screen.queryByText('Tienes cambios sin guardar.')).not.toBeInTheDocument();

    // The next save carries the ETag of the saved version.
    await user.type(await draftBox('simplificado'), ' Fin.');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => {
      expect(requests(sent, 'PUT', NOTICE)).toHaveLength(2);
    });
    expect(requests(sent, 'PUT', NOTICE)[1]?.headers.get('If-Match')).not.toBe('"etag-1"');
  });

  it('sends null for a contact and a draft left blank, so the notice keeps neither', async () => {
    const user = userEvent.setup();
    const { sent } = renderNotices(EDITOR, admin, { notices: [notice()] });

    await user.clear(await contactBox());
    await choose(user, 'simplificado');
    await user.clear(await draftBox('simplificado'));
    expect(
      screen.getByText(
        'No hay un borrador del aviso simplificado en preparación. Si guardas así, este aviso se queda sin borrador.',
      ),
    ).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(requests(sent, 'PUT', NOTICE)).toHaveLength(1);
    });
    expect(requests(sent, 'PUT', NOTICE)[0]?.body).toEqual({
      dataContact: null,
      fullDraftMarkdown: FULL,
      simplifiedDraftMarkdown: null,
    });
  });

  it('says in its field what the API refused (400), showing the draft of the other kind when the error is there', async () => {
    const user = userEvent.setup();
    renderNotices(EDITOR, admin, {
      notices: [notice()],
      save: () =>
        problem(400, 'ValidationFailed', {
          simplifiedDraftMarkdown: ['El borrador usa variables que el aviso no tiene: {firma}.'],
        }),
    });

    await user.type(await contactBox(), '.');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    const box = await draftBox('simplificado');
    expect(
      within(screen.getByRole('group', { name: 'Borrador que editas' })).getByRole('radio', {
        name: 'Aviso simplificado',
      }),
    ).toBeChecked();
    await waitFor(() => {
      expect(box).toHaveFocus();
    });
    expect(box).toHaveAccessibleDescription(
      expect.stringContaining(
        'El borrador usa variables que el aviso no tiene: {firma}.',
      ) as string,
    );
    // The summary of errors leads to the field.
    expect(
      screen.getByRole('link', {
        name: 'El borrador usa variables que el aviso no tiene: {firma}.',
      }),
    ).toHaveAttribute('href', '#aviso-texto-simplificado');
  });

  it('PRV_036_keeps_Publicar_disabled_without_the_data_contact_and_says_why', async () => {
    const user = userEvent.setup();
    renderNotices(EDITOR, admin, { notices: [notice({ dataContact: null })] });

    const contact = await contactBox();
    expect(contact).toHaveAccessibleDescription(
      expect.stringContaining('art. 29 LFPDPPP') as string,
    );
    for (const kind of ['integral', 'simplificado'] as const) {
      await choose(user, kind);
      const publish = screen.getByRole('button', { name: `Publicar el aviso ${kind}` });
      expect(publish).toBeDisabled();
      expect(publish).toHaveAccessibleDescription(
        'Para publicar, captura el contacto de datos personales y guarda: sin él no se publica ningún aviso.',
      );
    }

    await user.type(contact, CONTACT);
    expect(
      screen.getByRole('button', { name: 'Publicar el aviso simplificado' }),
    ).toHaveAccessibleDescription('Guarda los cambios antes de publicar.');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByText(/Guardaste el contacto/)).toBeVisible();
    expect(screen.getByRole('button', { name: 'Publicar el aviso simplificado' })).toBeEnabled();
    expect(
      screen.getByRole('button', { name: 'Publicar el aviso simplificado' }),
    ).toHaveAccessibleDescription('El borrador guardado del aviso simplificado se puede publicar.');
  });

  it('PRV_004_shows_the_sections_of_art_15_of_the_saved_full_draft_and_keeps_it_from_being_published_until_complete', async () => {
    const user = userEvent.setup();
    const partial = FULL.split('\n\n## Transferencias')[0] ?? '';
    renderNotices(EDITOR, admin, { notices: [notice({ fullDraftMarkdown: partial })] });

    await screen.findByText('4 de 6 completas');
    expect(checklist()).toEqual([
      'Identidad y domicilio del responsableCompleta',
      'Finalidades del tratamientoCompleta',
      'Opciones para limitar el uso o la divulgaciónCompleta',
      'Medios para ejercer los derechos ARCOCompleta',
      'Transferencias de datosFaltaAgregar',
      'Procedimiento para comunicar cambios al avisoFaltaAgregar',
    ]);
    const publish = screen.getByRole('button', { name: 'Publicar el aviso integral' });
    expect(publish).toBeDisabled();
    expect(publish).toHaveAccessibleDescription(
      'Para publicar, completa las secciones del art. 15 que faltan.',
    );

    await user.click(
      screen.getByRole('button', {
        name: 'Agregar la sección Transferencias de datos al final del texto',
      }),
    );
    expect(await draftBox('integral')).toHaveValue(
      `${partial}\n\n## Transferencias de datos {#transferencias}\n\n`,
    );
    // The list is the one of the saved draft until it is saved again.
    expect(
      screen.getByText('La lista es del borrador guardado: guarda para revisar tus cambios.'),
    ).toBeVisible();

    // The simplified notice has no sections of its own, and nothing keeps it from being published.
    await choose(user, 'simplificado');
    expect(screen.queryByRole('list', { name: 'Secciones obligatorias' })).not.toBeInTheDocument();
    expect(
      screen.getByText(
        'El aviso simplificado no tiene secciones obligatorias propias: remite al integral, que sí las tiene.',
      ),
    ).toBeVisible();
    await user.click(screen.getByRole('button', { name: 'Descartar los cambios' }));
    expect(screen.getByRole('button', { name: 'Publicar el aviso simplificado' })).toBeEnabled();
  });

  it('starts an empty full draft with the headings of art. 15 and formats the text', async () => {
    const user = userEvent.setup();
    renderNotices(EDITOR, admin, { notices: [notice({ fullDraftMarkdown: null })] });

    expect(
      await screen.findByRole('button', { name: 'Publicar el aviso integral' }),
    ).toHaveAccessibleDescription('No hay un borrador guardado del aviso integral que publicar.');
    await user.click(screen.getByRole('button', { name: 'Empezar con las secciones del art. 15' }));

    const box = await draftBox('integral');
    expect(box.value).toContain('## Identidad y domicilio del responsable {#responsable}');
    expect(box.value).toContain(
      '## Procedimiento para comunicar cambios al aviso {#cambios-al-aviso}',
    );
    expect(screen.queryByRole('button', { name: /^Agregar la sección/ })).not.toBeInTheDocument();

    await replace(user, box, 'Hola mundo');
    box.setSelectionRange(5, 10);
    await user.click(screen.getByRole('button', { name: 'Negritas' }));
    expect(box).toHaveValue('Hola **mundo**');
    box.setSelectionRange(0, 0);
    await user.click(screen.getByRole('button', { name: 'Título de sección' }));
    expect(box).toHaveValue('## Hola **mundo**');
  });

  it('never publishes a saved draft that uses a variable that cannot be filled yet, and offers none of them to insert', async () => {
    renderNotices(EDITOR, admin, {
      notices: [notice({ fullDraftMarkdown: FULL_GENERATED })],
    });

    const publish = await screen.findByRole('button', { name: 'Publicar el aviso integral' });
    expect(publish).toBeDisabled();
    expect(publish).toHaveAccessibleDescription(
      'Para publicar, escribe tu texto en lugar de las variables que todavía no se pueden llenar: {domicilio_responsable} y {subencargados}.',
    );
    expect(
      screen.getByText(
        /variables que todavía no se pueden llenar: \{domicilio_responsable\} y \{subencargados\}\. Se puede guardar/,
      ),
    ).toBeVisible();
    expect(screen.queryByRole('button', { name: /subencargados/ })).not.toBeInTheDocument();
    expect(
      within(screen.getByRole('list', { name: 'Todavía no disponibles' })).getByText(
        '{subencargados}',
      ),
    ).toBeVisible();
  });

  it('inserts a variable where the cursor is and shows the legal name and the data contact in the preview', async () => {
    const user = userEvent.setup();
    renderNotices(EDITOR, admin, {
      notices: [notice({ simplifiedDraftMarkdown: 'Escribe a  para ejercer tus derechos.' })],
    });

    await choose(user, 'simplificado');
    const box = await draftBox('simplificado');
    box.setSelectionRange(10, 10);
    await user.click(
      screen.getByRole('button', {
        name: 'Insertar {contacto_de_datos}: Persona o departamento de datos personales',
      }),
    );

    expect(box).toHaveValue('Escribe a {contacto_de_datos} para ejercer tus derechos.');
    expect(box).toHaveFocus();
    expect(box.selectionStart).toBe('Escribe a {contacto_de_datos}'.length);
    box.setSelectionRange(0, 0);
    await user.click(
      screen.getByRole('button', { name: 'Insertar {razon_social}: Nombre de la razón social' }),
    );
    const preview = screen.getByRole('figure', {
      name: 'Vista previa del aviso simplificado en un celular',
    });
    await waitFor(() => {
      expect(preview).toHaveTextContent(
        `Comercial AndinaEscribe a ${CONTACT} para ejercer tus derechos.`,
      );
    });

    // Without a contact, the preview says what goes there.
    await user.clear(await contactBox());
    expect(preview).toHaveTextContent('Escribe a [Persona o departamento de datos personales]');
  });

  it('keeps the text of the person when someone else saved first (412) and reads the notice again on request', async () => {
    const user = userEvent.setup();
    const { sent } = renderNotices(EDITOR, admin, {
      notices: [notice()],
      save: () => problem(412, 'ConcurrencyConflict'),
    });

    await replace(user, await draftBox('integral'), `${FULL}\n\nFin.`);
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(/Otra persona cambió el aviso/);
    expect(alert).toHaveFocus();
    const reads = requests(sent, 'GET', NOTICE).length;
    await user.click(within(alert).getByRole('button', { name: 'Cargar lo guardado' }));
    await waitFor(() => {
      expect(requests(sent, 'GET', NOTICE).length).toBeGreaterThan(reads);
    });
    expect(await draftBox('integral')).toHaveValue(`${FULL}\n\nFin.`);
  });

  it('keeps what the person writes while the save is on its way, over the version saved, as changes not saved', async () => {
    const user = userEvent.setup();
    const gate: { open?: () => void } = {};
    const held = new Promise<void>((resolve) => {
      gate.open = resolve;
    });
    const { sent, stored } = renderNotices(EDITOR, admin, {
      notices: [notice()],
      holdSave: () => held,
    });

    await user.type(await draftBox('integral'), ' Uno.');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    // The person keeps writing while the answer is on its way.
    await user.type(await draftBox('integral'), ' Dos.');
    gate.open?.();

    expect(await screen.findByText(/Guardaste el contacto y los dos borradores/)).toBeVisible();
    expect(await draftBox('integral')).toHaveValue(`${FULL} Uno. Dos.`);
    expect(screen.getByText('Tienes cambios sin guardar.')).toBeVisible();
    expect(stored[0]?.fullDraftMarkdown).toBe(`${FULL} Uno.`);

    // Saving again goes over the version saved, with its ETag.
    const saved = stored[0]?.etag;
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await waitFor(() => {
      expect(stored[0]?.fullDraftMarkdown).toBe(`${FULL} Uno. Dos.`);
    });
    expect(requests(sent, 'PUT', NOTICE)[1]?.headers.get('If-Match')).toBe(saved);
  });

  it('keeps the editor and the text of the person when reading what was saved fails, and reads it again on request', async () => {
    const user = userEvent.setup();
    let failing = false;
    renderNotices(EDITOR, admin, {
      notices: [notice()],
      save: () => problem(412, 'ConcurrencyConflict'),
      read: () => (failing ? problem(403, 'Forbidden') : undefined),
    });

    await replace(user, await draftBox('integral'), `${FULL}\n\nFin.`);
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    failing = true;
    await user.click(
      within(await screen.findByRole('alert')).getByRole('button', { name: 'Cargar lo guardado' }),
    );

    expect(await screen.findByText(/No se pudo cargar lo guardado/)).toHaveTextContent(
      'Código: 7F3K-2QXA',
    );
    expect(await draftBox('integral')).toHaveValue(`${FULL}\n\nFin.`);

    failing = false;
    await user.click(screen.getByRole('button', { name: 'Cargar lo guardado' }));
    await waitFor(() => {
      expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });
    expect(await draftBox('integral')).toHaveValue(`${FULL}\n\nFin.`);
  });

  it('shows what was saved when it opens again with an older copy in memory: a newer read the person has not written over replaces the form', async () => {
    const user = userEvent.setup();
    const theirs = `${FULL}\n\nCambios de otra persona.`;
    const { sent, stored, router } = renderNotices(EDITOR, admin, { notices: [notice()] });

    expect(await draftBox('integral')).toHaveValue(FULL);
    await act(() => router.navigate(LIST));
    // Someone else saved while the person was on the list; the editor opens with the copy in memory and reads the notice again.
    stored[0] = notice({ fullDraftMarkdown: theirs, etag: '"etag-theirs"' });
    await act(() => router.navigate(EDITOR));

    await waitFor(async () => {
      expect(await draftBox('integral')).toHaveValue(theirs);
    });
    expect(screen.queryByText('Tienes cambios sin guardar.')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Publicar el aviso integral' }));
    await user.click(
      screen.getByRole('button', { name: 'Publicar la versión 1 del aviso integral' }),
    );
    expect(
      await screen.findByText('Publicaste la versión 1 del aviso integral como cambio sustancial.'),
    ).toBeVisible();
    expect(requests(sent, 'POST', PUBLISH)[0]?.headers.get('If-Match')).toBe('"etag-theirs"');
  });

  it('saves over nothing it never read: with changes of their own a newer read keeps the texts and the ETag of the form, and the save gets 412', async () => {
    const user = userEvent.setup();
    const theirs = `${FULL}\n\nCambios de otra persona.`;
    const { sent, stored, queryClient } = renderNotices(EDITOR, admin, { notices: [notice()] });

    await user.type(await draftBox('integral'), ' Fin.');
    // Someone else saved, and the page read the notice again in the background.
    stored[0] = notice({ fullDraftMarkdown: theirs, etag: '"etag-theirs"' });
    const reads = requests(sent, 'GET', NOTICE).length;
    await act(() => pagesClientOf(queryClient).invalidateQueries({ queryKey: [NOTICE] }));
    await waitFor(() => {
      expect(requests(sent, 'GET', NOTICE).length).toBeGreaterThan(reads);
    });
    expect(await draftBox('integral')).toHaveValue(`${FULL} Fin.`);
    expect(screen.getByText('Tienes cambios sin guardar.')).toBeVisible();

    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(/Otra persona cambió el aviso/);
    const [save] = requests(sent, 'PUT', NOTICE);
    expect(save?.headers.get('If-Match')).toBe('"etag-1"');
    expect(stored[0].fullDraftMarkdown).toBe(theirs);

    // Once the person loads what was saved, their text goes over that version; saving waits for that read.
    await user.click(screen.getByRole('button', { name: 'Cargar lo guardado' }));
    const saveButton = screen.getByRole('button', { name: 'Guardar' });
    await waitFor(() => {
      expect(saveButton).toBeEnabled();
    });
    expect(await draftBox('integral')).toHaveValue(`${FULL} Fin.`);
    expect(screen.getByText('Tienes cambios sin guardar.')).toBeVisible();
    await user.click(saveButton);
    expect(await screen.findByText(/Guardaste el contacto y los dos borradores/)).toBeVisible();
    expect(requests(sent, 'PUT', NOTICE)[1]?.headers.get('If-Match')).toBe('"etag-theirs"');
    expect(stored[0].fullDraftMarkdown).toBe(`${FULL} Fin.`);
  });

  it('shows the save of someone else after a refused publication when the person has no changes of their own, and publishes it only once seen', async () => {
    const user = userEvent.setup();
    const theirs = `${FULL}\n\nCambios de otra persona.`;
    const { sent, stored } = renderNotices(EDITOR, admin, {
      notices: [notice()],
      // Someone else saved between the read and the publication, which the API refuses: the page reads the notice again.
      publish: () => {
        if (stored[0]?.etag === '"etag-theirs"') {
          return undefined;
        }

        stored[0] = notice({ fullDraftMarkdown: theirs, etag: '"etag-theirs"' });
        return problem(422, 'PrivacyNoticeSectionsMissing');
      },
    });

    await user.click(await screen.findByRole('button', { name: 'Publicar el aviso integral' }));
    await user.click(
      screen.getByRole('button', { name: 'Publicar la versión 1 del aviso integral' }),
    );
    await screen.findByRole('alert');
    await waitFor(async () => {
      expect(await draftBox('integral')).toHaveValue(theirs);
    });
    expect(screen.queryByText('Tienes cambios sin guardar.')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Publicar el aviso integral' }));
    await user.click(
      screen.getByRole('button', { name: 'Publicar la versión 1 del aviso integral' }),
    );
    expect(
      await screen.findByText('Publicaste la versión 1 del aviso integral como cambio sustancial.'),
    ).toBeVisible();
    const [first, second] = requests(sent, 'POST', PUBLISH);
    expect(first?.headers.get('If-Match')).toBe('"etag-1"');
    expect(second?.headers.get('If-Match')).toBe('"etag-theirs"');
  });
});

describe('PRV-007, the publication of each notice', () => {
  it('PRV_007_publishes_the_first_version_of_each_kind_as_substantial_with_If_Match_and_its_Idempotency_Key', async () => {
    const user = userEvent.setup();
    const { sent } = renderNotices(EDITOR, admin, { notices: [notice()] });

    await user.click(await screen.findByRole('button', { name: 'Publicar el aviso integral' }));
    const panel = screen.getByRole('group', { name: /Es la primera versión del aviso integral/ });
    expect(panel).toHaveFocus();
    await user.click(
      within(panel).getByRole('button', { name: 'Publicar la versión 1 del aviso integral' }),
    );

    const done = await screen.findByText(
      'Publicaste la versión 1 del aviso integral como cambio sustancial.',
    );
    expect(done).toHaveFocus();
    const [first] = requests(sent, 'POST', PUBLISH);
    expect(first?.body).toEqual({ kind: 'Full', isSubstantial: true });
    expect(first?.headers.get('If-Match')).toBe('"etag-1"');
    expect(first?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(
      screen.getByText(/Aviso integral: versión 1 vigente, publicada el 08\/12\/2026/),
    ).toBeVisible();
    // The draft of the kind was published: the next one starts empty.
    expect(await draftBox('integral')).toHaveValue('');

    // Each kind is numbered on its own: the simplified notice publishes its version 1, with the ETag of the publication before.
    await choose(user, 'simplificado');
    await user.click(screen.getByRole('button', { name: 'Publicar el aviso simplificado' }));
    await user.click(
      within(
        screen.getByRole('group', { name: /Es la primera versión del aviso simplificado/ }),
      ).getByRole('button', { name: 'Publicar la versión 1 del aviso simplificado' }),
    );

    expect(
      await screen.findByText(
        'Publicaste la versión 1 del aviso simplificado. Todas las personas de la razón social lo verán antes de su siguiente registro.',
      ),
    ).toBeVisible();
    const second = requests(sent, 'POST', PUBLISH)[1];
    expect(second?.body).toEqual({ kind: 'Simplified', isSubstantial: true });
    expect(second?.headers.get('If-Match')).not.toBe('"etag-1"');
    expect(second?.headers.get('Idempotency-Key')).not.toBe(first?.headers.get('Idempotency-Key'));
  });

  it.each([
    [
      'Sí, es un cambio sustancial',
      true,
      'Publicaste la versión 2 del aviso simplificado. Todas las personas de la razón social lo verán antes de su siguiente registro.',
    ],
    [
      'No, es un cambio menor',
      false,
      'Publicaste la versión 2 del aviso simplificado como cambio menor: quien vio la versión anterior no tiene que verlo de nuevo.',
    ],
  ])(
    'PRV_007_asks_whether_a_later_version_of_the_same_kind_is_a_substantial_change_and_sends_the_answer (%s)',
    async (answer, substantial, message) => {
      const user = userEvent.setup();
      const { sent } = renderNotices(EDITOR, admin, {
        notices: [notice({ versions: [version('Simplified', 1)] })],
      });

      // The full notice has no version yet: it is still its first, whatever the simplified one has.
      await user.click(await screen.findByRole('button', { name: 'Publicar el aviso integral' }));
      expect(
        screen.getByRole('group', { name: /Es la primera versión del aviso integral/ }),
      ).toBeVisible();
      await user.click(screen.getByRole('button', { name: 'Cancelar' }));

      await choose(user, 'simplificado');
      await user.click(screen.getByRole('button', { name: 'Publicar el aviso simplificado' }));
      const question = screen.getByRole('group', { name: '¿Es un cambio sustancial?' });
      expect(question).toHaveFocus();
      expect(question).toHaveAccessibleDescription(
        'Si lo es, todas las personas de la razón social tendrán que verlo de nuevo antes de su siguiente registro.',
      );

      // No answer is chosen for the person.
      expect(
        within(question)
          .getAllByRole('radio')
          .every((radio) => !(radio as HTMLInputElement).checked),
      ).toBe(true);
      await user.click(
        screen.getByRole('button', { name: 'Publicar la versión 2 del aviso simplificado' }),
      );
      expect(await screen.findByText('Indica si el cambio es sustancial.')).toBeVisible();
      expect(question).toHaveFocus();
      expect(requests(sent, 'POST', PUBLISH)).toHaveLength(0);

      await user.click(within(question).getByRole('radio', { name: answer }));
      await user.click(
        screen.getByRole('button', { name: 'Publicar la versión 2 del aviso simplificado' }),
      );

      expect(await screen.findByText(message)).toBeVisible();
      expect(requests(sent, 'POST', PUBLISH).map((request) => request.body)).toEqual([
        { kind: 'Simplified', isSubstantial: substantial },
      ]);
    },
  );

  it('says at the question what the API refused in isSubstantial (400)', async () => {
    const user = userEvent.setup();
    renderNotices(EDITOR, admin, {
      notices: [notice({ versions: [version('Full', 1)] })],
      publish: () =>
        problem(400, 'ValidationFailed', {
          isSubstantial: [
            'Indica si el cambio es sustancial: si lo es, todas las personas tendrán que verlo de nuevo.',
          ],
        }),
    });

    await user.click(await screen.findByRole('button', { name: 'Publicar el aviso integral' }));
    const question = screen.getByRole('group', { name: '¿Es un cambio sustancial?' });
    expect(question).toHaveAccessibleDescription(
      'Queda registrado con la versión. Las personas vuelven a ver el aviso antes de registrar cuando se publica una versión sustancial del simplificado, que remite a este.',
    );
    await user.click(within(question).getByRole('radio', { name: 'No, es un cambio menor' }));
    await user.click(
      screen.getByRole('button', { name: 'Publicar la versión 2 del aviso integral' }),
    );

    expect(await screen.findByText(/Indica si el cambio es sustancial: si lo es/)).toBeVisible();
    expect(question).toHaveAccessibleDescription(
      expect.stringContaining('si lo es, todas') as string,
    );
  });

  it.each([
    [
      'InvalidStateTransition',
      problem(409, 'InvalidStateTransition'),
      'Ya no hay un borrador del aviso integral que publicar; quizá otra persona lo publicó. Revisa las versiones.',
    ],
    [
      'PrivacyNoticeSectionsMissing',
      problem(422, 'PrivacyNoticeSectionsMissing'),
      'El aviso integral que se publicaría no tiene todas las secciones del art. 15. Revisa la lista.',
    ],
    [
      'TemplateVariableUnavailable',
      problem(422, 'TemplateVariableUnavailable'),
      'El borrador usa variables que todavía no se pueden llenar. Escribe ese texto directamente y guarda.',
    ],
  ])(
    'says what the API refused (%s) and reads the notice again',
    async (_code, answer, message) => {
      const user = userEvent.setup();
      const { sent } = renderNotices(EDITOR, admin, { notices: [notice()], publish: () => answer });

      await user.click(await screen.findByRole('button', { name: 'Publicar el aviso integral' }));
      const reads = requests(sent, 'GET', NOTICE).length;
      await user.click(
        screen.getByRole('button', { name: 'Publicar la versión 1 del aviso integral' }),
      );

      const alert = await screen.findByRole('alert');
      expect(alert).toHaveTextContent(message);
      expect(alert).toHaveFocus();
      await waitFor(() => {
        expect(requests(sent, 'GET', NOTICE).length).toBeGreaterThan(reads);
      });
    },
  );

  it('PRV_036_says_at_the_field_of_the_contact_that_the_API_refused_to_publish_without_it (DataContactMissing)', async () => {
    const user = userEvent.setup();
    const { sent } = renderNotices(EDITOR, admin, {
      notices: [notice()],
      publish: () => problem(422, 'DataContactMissing'),
    });

    await user.click(await screen.findByRole('button', { name: 'Publicar el aviso integral' }));
    const reads = requests(sent, 'GET', NOTICE).length;
    await user.click(
      screen.getByRole('button', { name: 'Publicar la versión 1 del aviso integral' }),
    );

    const contact = await contactBox();
    await waitFor(() => {
      expect(contact).toHaveFocus();
    });
    expect(contact).toHaveAccessibleDescription(
      expect.stringContaining(
        'No se publicó: falta el contacto de datos personales, y sin él no se publica ningún aviso. Captúralo y guarda.',
      ) as string,
    );
    await waitFor(() => {
      expect(requests(sent, 'GET', NOTICE).length).toBeGreaterThan(reads);
    });
  });
});

describe('UX-097, the published versions of the notice', () => {
  it('RF_ADM_014_lists_the_versions_of_both_kinds_and_shows_the_exact_text_of_one_with_its_full_hash', async () => {
    const user = userEvent.setup();
    const { router } = renderNotices(EDITOR, admin, {
      notices: [
        notice({
          versions: [
            version('Simplified', 1, { publishedAt: '2026-12-01T15:45:00Z' }),
            version('Full', 2, { isSubstantial: false, publishedAt: '2026-11-20T16:00:00Z' }),
            version('Full', 1, { status: 'Superseded' }),
          ],
        }),
      ],
      versionTexts: {
        f1: '## Identidad y domicilio del responsable {#responsable}\n\n**Comercial Andina** es responsable de tus datos.',
      },
    });

    const table = await screen.findByRole('table', {
      name: /Las versiones publicadas de los dos avisos/,
    });
    const rows = within(table)
      .getAllByRole('row')
      .slice(1)
      .map((row) =>
        within(row)
          .getAllByRole('cell')
          .map((cell) => cell.textContent),
      );
    expect(rows).toEqual([
      [
        'Aviso simplificado',
        '1',
        '01/12/2026 09:45',
        'Sí',
        'Vigente',
        'b7e2d1c4a9f0',
        'Ver el texto',
      ],
      ['Aviso integral', '2', '20/11/2026 10:00', 'No', 'Vigente', 'b7e2d1c4a9f0', 'Ver el texto'],
      [
        'Aviso integral',
        '1',
        '02/11/2026 12:30',
        'Sí',
        'Sustituida',
        'b7e2d1c4a9f0',
        'Ver el texto',
      ],
    ]);
    expect(within(table).getAllByTitle(sha('b7e2d1c4a9f01'))).toHaveLength(2);

    await user.click(
      screen.getByRole('link', { name: 'Ver el texto de la versión 1 del aviso integral' }),
    );

    expect(
      await screen.findByRole('heading', { name: 'Versión 1 del aviso integral' }),
    ).toBeVisible();
    expect(router.state.location.pathname).toBe(`${EDITOR}/versiones/f1`);
    expect(screen.getByText(sha('b7e2d1c4a9f01'))).toBeVisible();
    expect(screen.getByText('Sustituida')).toBeVisible();
    expect(
      screen.getByText(/^Identidad y domicilio del responsable, Finalidades del tratamiento,/),
    ).toBeVisible();
    expect(await screen.findByText('Aviso de privacidad de Comercial Andina')).toBeVisible();
    expect(
      screen.getByRole('figure', {
        name: 'Texto de la versión 1 del aviso integral en un celular',
      }),
    ).toHaveTextContent('Comercial Andina es responsable de tus datos.');
  });
});

describe('AI-01 invariant 9, the data contact as personal data', () => {
  it('never puts the data contact in a URL nor in the console', async () => {
    const user = userEvent.setup();
    const logged = (['log', 'info', 'warn', 'error', 'debug'] as const).map((level) =>
      vi.spyOn(console, level),
    );
    const { sent, router } = renderNotices(`${NEW}?razonSocial=e2`, admin);

    await user.type(await contactBox(), CONTACT);
    await user.click(screen.getByRole('button', { name: 'Crear el aviso' }));
    await screen.findByText(/Creaste el aviso/);
    await user.type(await contactBox(), ' ext. 2');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    await screen.findByText(/Guardaste el contacto/);

    const contact = encodeURIComponent('datos@andina.mx');
    expect(requests(sent, 'PUT', '/api/v1/privacy-notices/p-new')[0]?.body).toMatchObject({
      dataContact: `${CONTACT} ext. 2`,
    });
    for (const request of sent) {
      expect(request.url).not.toContain('andina.mx');
      expect(request.url).not.toContain(contact);
    }
    expect(router.state.location.pathname + router.state.location.search).not.toContain('andina');
    for (const spy of logged) {
      for (const call of spy.mock.calls) {
        expect(JSON.stringify(call)).not.toContain('andina.mx');
      }
    }
  });
});
