import type {
  AgreementDraftEdit,
  AgreementSummary,
  AgreementVersionSummary,
  AgreementView,
  CreateAgreementDraft,
  DpaAcceptanceView,
  DpaView,
  EmployerView,
  PublishAgreementDraft,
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
const hr = tenantSession(['Organization.View', 'Organization.Manage']);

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

/** Three of the mandatory sections of the agreement, as the API names them. */
const SECTIONS = [
  { key: 'medio-electronico', name: 'Medio electrónico de registro' },
  { key: 'datos-registrados', name: 'Datos que se registran' },
  { key: 'conservacion', name: 'Conservación del registro' },
];

/** The sections of a draft as the API detects them: a heading of level 2 that ends in the anchor of its key, with text under it. */
const sectionsOf = (text: string | null) =>
  SECTIONS.map((section) => ({
    ...section,
    present:
      text !== null && new RegExp(`^## .*\\{#${section.key}\\}\\s*\\n+[^#\\s]`, 'm').test(text),
  }));

const VARIABLES = [
  { key: 'razon_social', description: 'Nombre de la razón social', available: true },
  {
    key: 'metodos_por_modalidad',
    description: 'Métodos de registro por modalidad de trabajo',
    available: false,
  },
];

const FIRST_SECTION = [
  '## Medio electrónico de registro {#medio-electronico}',
  'La jornada se registra en la app de {razon_social}.',
].join('\n');

const COMPLETE = [
  FIRST_SECTION,
  '',
  '## Datos que se registran {#datos-registrados}',
  '- La hora de entrada',
  '- La hora de salida',
  '',
  '## Conservación del registro {#conservacion}',
  'El registro se conserva **cinco años**.',
].join('\n');

const sha = (start: string) => start.padEnd(64, '0');

const version = (
  number: number,
  overrides: Partial<AgreementVersionSummary> = {},
): AgreementVersionSummary => ({
  id: `v${String(number)}`,
  versionNumber: number,
  status: 'Published',
  isSubstantial: true,
  publishedAt: '2026-11-02T18:30:00Z',
  publishedByUserId: 'u-admin',
  contentSha256: sha(`a3f1c9e2b4d6${String(number)}`),
  ...overrides,
});

const agreement = (overrides: Partial<AgreementView> = {}): AgreementView => ({
  id: 'a1',
  employerId: 'e1',
  title: 'Convenio de Comercial Andina',
  draftMarkdown: null,
  draftSha256: null,
  draftSections: sectionsOf(overrides.draftMarkdown ?? null),
  variables: VARIABLES,
  versions: [],
  etag: '"etag-1"',
  ...overrides,
});

const DPA_TEXT = [
  '## Objeto',
  'Jornada trata los datos personales por **encargo** de la organización.',
  '',
  '## Obligaciones',
  '- Confidencialidad',
  '- Seguridad',
].join('\n');

const dpa = (acceptance: DpaAcceptanceView | null = null): DpaView => ({
  version: '2026-01',
  contentMarkdown: DPA_TEXT,
  contentSha256: sha('c0ffee11'),
  acceptance,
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

const problem = (status: number, code: string, errors?: Record<string, string[]>): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', errors },
});

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

const summaryOf = (view: AgreementView): AgreementSummary => ({
  id: view.id,
  employerId: view.employerId,
  title: view.title,
  hasDraft: view.draftMarkdown !== null,
  versionInForce: view.versions.find((item) => item.status === 'Published') ?? null,
});

/**
 * The app at a path against a fake API of the agreements, the employers and the data processing agreement. A save of the draft checks its If-Match and
 * detects the sections as the API does; a publication numbers the version, makes the first one substantial whatever it receives, and empties the draft;
 * each write answers the reply of its option instead when the option gives one.
 */
function renderAgreements(
  path: string | { pathname: string; state: unknown },
  session: ReturnType<typeof tenantSession>,
  options: {
    employers?: EmployerView[];
    agreements?: AgreementView[];
    versionTexts?: Record<string, string>;
    contract?: DpaView;
    create?: (body: CreateAgreementDraft) => Reply | undefined;
    save?: (body: AgreementDraftEdit) => Reply | undefined;
    publish?: (body: PublishAgreementDraft) => Reply | undefined;
    accept?: (body: unknown) => Reply | undefined;
    read?: () => Reply | undefined;
    readContract?: () => Reply | undefined;
    /** Holds the answer of a save that the API accepted until the promise settles (a slow network). */
    holdSave?: () => Promise<void>;
  } = {},
) {
  const sent: Sent[] = [];
  const employers = options.employers ?? [andina, norte];
  const stored = [...(options.agreements ?? [])];
  let contract = options.contract ?? dpa();
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    const headers = new Headers(init.headers);
    sent.push({ method, path: parsed.pathname, body, headers });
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

    if (parsed.pathname === '/api/v1/dpa' && method === 'GET') {
      return reply(options.readContract?.() ?? { status: 200, body: contract });
    }

    if (parsed.pathname === '/api/v1/dpa/accept' && method === 'POST') {
      const answer = options.accept?.(body);
      if (answer !== undefined) {
        return reply(answer);
      }

      const draft = body as { signatoryName: string; signatoryRole: string };
      const acceptance: DpaAcceptanceView = {
        id: 'acc-1',
        version: contract.version,
        contentSha256: contract.contentSha256,
        acceptedAt: '2026-12-08T16:05:00Z',
        acceptedByUserId: session.userId,
        signatoryName: draft.signatoryName,
        signatoryRole: draft.signatoryRole,
      };
      contract = { ...contract, acceptance };
      return reply({ status: 201, body: acceptance });
    }

    if (parsed.pathname === '/api/v1/agreements' && method === 'GET') {
      return reply({ status: 200, body: { items: stored.map(summaryOf), nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/agreements' && method === 'POST') {
      const draft = body as CreateAgreementDraft;
      const answer = options.create?.(draft);
      if (answer !== undefined) {
        return reply(answer);
      }

      const created = agreement({
        id: 'a-new',
        employerId: draft.employerId ?? '',
        title: draft.title ?? '',
      });
      stored.push(created);
      return reply({ status: 201, body: created });
    }

    const [, id, rest] = /^\/api\/v1\/agreements\/([^/]+)(\/.*)?$/.exec(parsed.pathname) ?? [];
    const index = stored.findIndex((item) => item.id === id);
    const current = stored[index];
    if (id === undefined || current === undefined) {
      return reply(problem(404, 'NotFound'));
    }

    if (rest === undefined && method === 'GET') {
      return reply(options.read?.() ?? { status: 200, body: current });
    }

    if (rest === '/versions' && method === 'POST') {
      const edit = body as AgreementDraftEdit;
      const answer = options.save?.(edit);
      if (answer !== undefined) {
        return reply(answer);
      }

      if (headers.get('If-Match') !== current.etag) {
        return reply(problem(412, 'ConcurrencyConflict'));
      }

      const saved: AgreementView = {
        ...current,
        title: edit.title ?? current.title,
        draftMarkdown: edit.draftMarkdown,
        draftSha256: sha('d4'),
        draftSections: sectionsOf(edit.draftMarkdown),
        etag,
      };
      stored[index] = saved;
      const accepted = reply({ status: 200, body: saved });
      return options.holdSave === undefined ? accepted : options.holdSave().then(() => accepted);
    }

    if (rest === '/publish' && method === 'POST') {
      const draft = body as PublishAgreementDraft;
      const answer = options.publish?.(draft);
      if (answer !== undefined) {
        return reply(answer);
      }

      const first = current.versions.length === 0;
      const published: AgreementView = {
        ...current,
        draftMarkdown: null,
        draftSha256: null,
        draftSections: sectionsOf(null),
        versions: [
          version(current.versions.length + 1, {
            isSubstantial: first || draft.isSubstantial === true,
            publishedAt: '2026-12-08T17:00:00Z',
          }),
          ...current.versions.map((item) =>
            item.status === 'Published' ? { ...item, status: 'Superseded' } : item,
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
          agreementId: current.id,
          contentMarkdown: options.versionTexts?.[summary.id] ?? COMPLETE,
          sections: SECTIONS.map((section) => section.key),
        },
      });
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  /** Publishes another version of the data processing agreement, as the platform would. */
  const publishContract = (next: DpaView) => {
    contract = next;
  };
  return { sent, router, stored, publishContract, queryClient };
}

const requests = (sent: Sent[], method: string, path: string) =>
  sent.filter((request) => request.method === method && request.path === path);

const LIST = '/configuracion/convenio';
const EDITOR = '/configuracion/convenio/a1';
const DPA = '/configuracion/convenio/contrato-de-encargo';
const SAVE = '/api/v1/agreements/a1/versions';
const PUBLISH = '/api/v1/agreements/a1/publish';

/** The checklist of the mandatory sections, as each item reads. */
const checklist = () =>
  within(screen.getByRole('list', { name: 'Secciones obligatorias' }))
    .getAllByRole('listitem')
    .map((item) => item.textContent);

const draftBox = () => screen.findByLabelText<HTMLTextAreaElement>(/^Texto del convenio/);

/** Replaces the whole draft with a text, as a person who pastes it. */
async function replaceDraft(user: ReturnType<typeof userEvent.setup>, text: string) {
  const box = await draftBox();
  await user.clear(box);
  await user.click(box);
  await user.paste(text);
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

describe('UX-097, the agreement in the settings', () => {
  it('offers the agreement and the data processing agreement to whoever manages them (Agreement.Manage)', async () => {
    renderAgreements('/configuracion', admin);

    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    expect(
      within(screens).getByRole('link', { name: /Convenio y aviso de privacidad/ }),
    ).toHaveAttribute('href', LIST);
  });

  it('never shows them, nor their screens, to whoever does not', async () => {
    renderAgreements(DPA, hr);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Aceptar el contrato' })).not.toBeInTheDocument();
  });
});

describe('UX-097, the agreements of the employers', () => {
  it('RF_ADM_013_lists_each_employer_with_its_agreement_its_state_and_its_version_in_force', async () => {
    renderAgreements(LIST, admin, {
      agreements: [agreement({ versions: [version(1)], draftMarkdown: FIRST_SECTION })],
    });

    const row = await screen.findByRole('row', { name: /Comercial Andina/ });
    expect(row).toHaveTextContent('Convenio de Comercial Andina');
    expect(row).toHaveTextContent('Vigente, con cambios sin publicar');
    expect(row).toHaveTextContent('Versión 1 · 02/11/2026');
    expect(
      within(row).getByRole('link', { name: 'Abrir el convenio de Comercial Andina' }),
    ).toHaveAttribute('href', EDITOR);

    const without = screen.getByRole('row', { name: /Logística del Norte/ });
    expect(without).toHaveTextContent('Sin convenio');
    expect(without).toHaveTextContent('Ninguna');
    expect(
      within(without).getByRole('link', { name: 'Crear el convenio de Logística del Norte' }),
    ).toHaveAttribute('href', '/configuracion/convenio/nuevo?razonSocial=e2');
    expect(screen.getByRole('link', { name: 'Nuevo convenio' })).toHaveAttribute(
      'href',
      '/configuracion/convenio/nuevo',
    );
  });

  it('PRV_001_says_that_the_data_processing_agreement_is_not_accepted_and_leads_to_it', async () => {
    renderAgreements(LIST, admin);

    const notice = await screen.findByRole('region', {
      name: 'Falta aceptar el contrato de encargo',
    });
    expect(
      within(notice).getByRole('link', { name: 'Revisar y aceptar el contrato de encargo' }),
    ).toHaveAttribute('href', DPA);
  });

  it('RF_ADM_013_creates_the_agreement_of_the_employer_chosen_with_its_Idempotency_Key_and_opens_its_editor', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderAgreements(
      '/configuracion/convenio/nuevo?razonSocial=e2',
      admin,
      {
        agreements: [agreement()],
      },
    );

    const select = await screen.findByLabelText<HTMLSelectElement>(/^Razón social/);
    // Only the active employers that still have no agreement can be chosen.
    expect(within(select).queryByRole('option', { name: 'Comercial Andina' })).toBeNull();
    expect(select).toHaveValue('e2');
    await user.clear(screen.getByLabelText(/^Título/));
    await user.type(screen.getByLabelText(/^Título/), 'Convenio del Norte');
    await user.click(screen.getByRole('button', { name: 'Crear convenio' }));

    expect(await screen.findByText(/Creaste el convenio/)).toBeVisible();
    expect(router.state.location.pathname).toBe('/configuracion/convenio/a-new');
    const [create] = requests(sent, 'POST', '/api/v1/agreements');
    expect(create?.body).toEqual({
      employerId: 'e2',
      title: 'Convenio del Norte',
      draftMarkdown: null,
    });
    expect(create?.headers.get('Idempotency-Key')).toMatch(UUID);
  });

  it('says in its field that the employer already has an agreement', async () => {
    const user = userEvent.setup();
    renderAgreements('/configuracion/convenio/nuevo?razonSocial=e2', admin, {
      create: () => problem(409, 'DuplicateAgreement'),
    });

    await user.click(await screen.findByRole('button', { name: 'Crear convenio' }));

    expect(
      await screen.findAllByText(
        'Esa razón social ya tiene un convenio. Ábrelo desde la lista para editar su borrador.',
      ),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Razón social/)).toHaveFocus();
  });
});

describe('UX-097, the editor of the agreement', () => {
  it('NRM_015_shows_each_mandatory_section_as_the_api_detected_it_with_its_state_in_words', async () => {
    renderAgreements(EDITOR, admin, { agreements: [agreement({ draftMarkdown: FIRST_SECTION })] });

    expect(await screen.findByText('1 de 3 completas')).toBeVisible();
    expect(checklist()).toEqual([
      'Medio electrónico de registroCompleta',
      'Datos que se registranFaltaAgregar',
      'Conservación del registroFaltaAgregar',
    ]);
    expect(await draftBox()).toHaveValue(FIRST_SECTION);
  });

  it('NRM_015_keeps_Publicar_disabled_until_the_saved_draft_has_every_section_and_while_there_are_unsaved_changes', async () => {
    const user = userEvent.setup();
    renderAgreements(EDITOR, admin, { agreements: [agreement({ draftMarkdown: FIRST_SECTION })] });

    const publish = await screen.findByRole('button', { name: 'Publicar' });
    expect(publish).toBeDisabled();
    expect(publish).toHaveAccessibleDescription(
      'Para publicar, completa las secciones obligatorias que faltan.',
    );

    await replaceDraft(user, COMPLETE);
    // The list is the one of the saved draft until it is saved again.
    expect(screen.getByText('1 de 3 completas')).toBeVisible();
    expect(
      screen.getByText('La lista es del borrador guardado: guarda para revisar tus cambios.'),
    ).toBeVisible();
    expect(publish).toBeDisabled();
    expect(publish).toHaveAccessibleDescription('Guarda los cambios antes de publicar.');

    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));

    expect(await screen.findByText('3 de 3 completas')).toBeVisible();
    expect(checklist()).toEqual([
      'Medio electrónico de registroCompleta',
      'Datos que se registranCompleta',
      'Conservación del registroCompleta',
    ]);
    expect(screen.getByRole('button', { name: 'Publicar' })).toBeEnabled();
    expect(screen.getByRole('button', { name: 'Publicar' })).toHaveAccessibleDescription(
      'El borrador guardado tiene todas las secciones obligatorias.',
    );
  });

  it('RF_ADM_013_saves_the_draft_with_the_ETag_read_as_If_Match_and_its_Idempotency_Key', async () => {
    const user = userEvent.setup();
    const { sent } = renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: FIRST_SECTION })],
    });

    await replaceDraft(user, COMPLETE);
    const title = screen.getByLabelText(/^Título/);
    await user.clear(title);
    await user.type(title, '  Convenio 2027 ');
    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));

    expect(await screen.findByText(/Guardaste el borrador/)).toBeVisible();
    const [save] = requests(sent, 'POST', SAVE);
    expect(save?.body).toEqual({ title: 'Convenio 2027', draftMarkdown: COMPLETE });
    expect(save?.headers.get('If-Match')).toBe('"etag-1"');
    expect(save?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent('Convenio 2027');

    // The next save carries the ETag of the saved version and a key of its own.
    await user.type(await draftBox(), ' Fin.');
    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));
    await waitFor(() => {
      expect(requests(sent, 'POST', SAVE)).toHaveLength(2);
    });
    const second = requests(sent, 'POST', SAVE)[1];
    expect(second?.headers.get('If-Match')).not.toBe('"etag-1"');
    expect(second?.headers.get('Idempotency-Key')).not.toBe(save?.headers.get('Idempotency-Key'));
  });

  it('sends nothing without a title or a text', async () => {
    const user = userEvent.setup();
    const { sent } = renderAgreements(EDITOR, admin, { agreements: [agreement()] });

    await user.clear(await screen.findByLabelText(/^Título/));
    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));

    expect(
      await screen.findAllByText('Escribe un título de hasta 200 caracteres.'),
    ).not.toHaveLength(0);
    expect(
      screen.getAllByText('Escribe el texto del convenio, de hasta 200,000 caracteres.'),
    ).not.toHaveLength(0);
    expect(requests(sent, 'POST', SAVE)).toHaveLength(0);
  });

  it('keeps the text of the person when someone else saved first (412) and reads the agreement again on request', async () => {
    const user = userEvent.setup();
    const { sent } = renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: FIRST_SECTION })],
      save: () => problem(412, 'ConcurrencyConflict'),
    });

    await replaceDraft(user, COMPLETE);
    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent(/Otra persona cambió el convenio/);
    expect(await draftBox()).toHaveValue(COMPLETE);
    const reads = requests(sent, 'GET', '/api/v1/agreements/a1').length;
    await user.click(within(alert).getByRole('button', { name: 'Cargar lo guardado' }));
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/agreements/a1').length).toBeGreaterThan(reads);
    });
    expect(await draftBox()).toHaveValue(COMPLETE);
  });

  it('shows what was saved when it opens again with an older copy in memory: a newer read the person has not written over replaces the form', async () => {
    const user = userEvent.setup();
    const theirs = `${COMPLETE}\n\nCambios de otra persona.`;
    const { sent, stored, router } = renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: COMPLETE })],
    });

    expect(await draftBox()).toHaveValue(COMPLETE);
    await act(() => router.navigate(LIST));
    // Someone else saved while the person was on the list; the editor opens with the copy in memory and reads the agreement again.
    stored[0] = agreement({ draftMarkdown: theirs, etag: '"etag-theirs"' });
    await act(() => router.navigate(EDITOR));

    await waitFor(async () => {
      expect(await draftBox()).toHaveValue(theirs);
    });
    expect(screen.queryByText('Tienes cambios sin guardar.')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Publicar' }));
    await user.click(screen.getByRole('button', { name: 'Publicar la versión 1' }));
    expect(await screen.findByText(/Publicaste la versión 1/)).toBeVisible();
    const [publish] = requests(sent, 'POST', PUBLISH);
    expect(publish?.headers.get('If-Match')).toBe('"etag-theirs"');
  });

  it('saves over nothing it never read: with changes of their own a newer read keeps the text and the ETag of the form, and the save gets 412', async () => {
    const user = userEvent.setup();
    const theirs = `${COMPLETE}\n\nCambios de otra persona.`;
    const { sent, stored, queryClient } = renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: COMPLETE })],
    });

    await user.type(await draftBox(), ' Fin.');
    // Someone else saved, and the page read the agreement again in the background.
    stored[0] = agreement({ draftMarkdown: theirs, etag: '"etag-theirs"' });
    const reads = requests(sent, 'GET', '/api/v1/agreements/a1').length;
    await act(() =>
      pagesClientOf(queryClient).invalidateQueries({ queryKey: ['/api/v1/agreements/a1'] }),
    );
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/agreements/a1').length).toBeGreaterThan(reads);
    });
    expect(await draftBox()).toHaveValue(`${COMPLETE} Fin.`);
    expect(screen.getByText('Tienes cambios sin guardar.')).toBeVisible();

    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(/Otra persona cambió el convenio/);
    const [save] = requests(sent, 'POST', SAVE);
    expect(save?.headers.get('If-Match')).toBe('"etag-1"');
    expect(stored[0].draftMarkdown).toBe(theirs);

    // Once the person loads what was saved, their text goes over that version; saving waits for that read.
    await user.click(screen.getByRole('button', { name: 'Cargar lo guardado' }));
    const saveButton = screen.getByRole('button', { name: 'Guardar borrador' });
    await waitFor(() => {
      expect(saveButton).toBeEnabled();
    });
    expect(await draftBox()).toHaveValue(`${COMPLETE} Fin.`);
    expect(screen.getByText('Tienes cambios sin guardar.')).toBeVisible();
    await user.click(saveButton);
    expect(await screen.findByText(/Guardaste el borrador/)).toBeVisible();
    const second = requests(sent, 'POST', SAVE)[1];
    expect(second?.headers.get('If-Match')).toBe('"etag-theirs"');
    expect(stored[0].draftMarkdown).toBe(`${COMPLETE} Fin.`);
  });

  it('shows the draft of someone else after a refused publication when the person has no changes of their own, and publishes it only once seen', async () => {
    const user = userEvent.setup();
    const theirs = `${COMPLETE}\n\nCambios de otra persona.`;
    const { sent, stored } = renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: COMPLETE })],
      // Someone else saved between the read and the publication, which the API refuses: the page reads the agreement again.
      publish: () => {
        if (stored[0]?.etag === '"etag-theirs"') {
          return undefined;
        }

        stored[0] = agreement({ draftMarkdown: theirs, etag: '"etag-theirs"' });
        return problem(412, 'ConcurrencyConflict');
      },
    });

    await user.click(await screen.findByRole('button', { name: 'Publicar' }));
    await user.click(screen.getByRole('button', { name: 'Publicar la versión 1' }));
    expect(await screen.findByRole('alert')).toHaveTextContent(/Otra persona cambió el convenio/);
    await user.click(screen.getByRole('button', { name: 'Cargar lo guardado' }));

    await waitFor(async () => {
      expect(await draftBox()).toHaveValue(theirs);
    });
    expect(screen.queryByText('Tienes cambios sin guardar.')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Publicar' }));
    await user.click(screen.getByRole('button', { name: 'Publicar la versión 1' }));
    expect(await screen.findByText(/Publicaste la versión 1/)).toBeVisible();
    const [first, second] = requests(sent, 'POST', PUBLISH);
    expect(first?.headers.get('If-Match')).toBe('"etag-1"');
    expect(second?.headers.get('If-Match')).toBe('"etag-theirs"');
  });

  it('keeps what the person writes while the save is on its way, over the version saved, as changes not saved', async () => {
    const user = userEvent.setup();
    const gate: { open?: () => void } = {};
    const held = new Promise<void>((resolve) => {
      gate.open = resolve;
    });
    const { sent, stored } = renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: COMPLETE })],
      holdSave: () => held,
    });

    await user.type(await draftBox(), ' Uno.');
    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));
    // The person keeps writing while the answer is on its way.
    await user.type(await draftBox(), ' Dos.');
    gate.open?.();

    expect(await screen.findByText(/Guardaste el borrador/)).toBeVisible();
    expect(await draftBox()).toHaveValue(`${COMPLETE} Uno. Dos.`);
    expect(screen.getByText('Tienes cambios sin guardar.')).toBeVisible();
    expect(stored[0]?.draftMarkdown).toBe(`${COMPLETE} Uno.`);

    // Saving again goes over the version saved, with its ETag.
    const saved = stored[0]?.etag;
    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));
    await waitFor(() => {
      expect(stored[0]?.draftMarkdown).toBe(`${COMPLETE} Uno. Dos.`);
    });
    expect(requests(sent, 'POST', SAVE)[1]?.headers.get('If-Match')).toBe(saved);
    await waitFor(() => {
      expect(screen.queryByText('Tienes cambios sin guardar.')).not.toBeInTheDocument();
    });
  });

  it('keeps the editor and the text of the person when reading what was saved fails, and reads it again on request', async () => {
    const user = userEvent.setup();
    let failing = false;
    renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: FIRST_SECTION })],
      save: () => problem(412, 'ConcurrencyConflict'),
      read: () => (failing ? problem(403, 'Forbidden') : undefined),
    });

    await replaceDraft(user, COMPLETE);
    await user.click(screen.getByRole('button', { name: 'Guardar borrador' }));
    failing = true;
    await user.click(
      within(await screen.findByRole('alert')).getByRole('button', { name: 'Cargar lo guardado' }),
    );

    const alert = await screen.findByText(/No se pudo cargar lo guardado/);
    expect(alert).toHaveTextContent('Código: 7F3K-2QXA');
    expect(await draftBox()).toHaveValue(COMPLETE);
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(
      'Convenio de Comercial Andina',
    );

    failing = false;
    await user.click(screen.getByRole('button', { name: 'Cargar lo guardado' }));
    await waitFor(() => {
      expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });
    expect(await draftBox()).toHaveValue(COMPLETE);
  });

  it('inserts a variable where the cursor is, shows its value in the preview, and offers none that cannot be filled', async () => {
    const user = userEvent.setup();
    renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: 'Lo firma  de conformidad.' })],
    });

    const box = await draftBox();
    box.setSelectionRange(9, 9);
    await user.click(
      screen.getByRole('button', { name: 'Insertar {razon_social}: Nombre de la razón social' }),
    );

    expect(box).toHaveValue('Lo firma {razon_social} de conformidad.');
    expect(box).toHaveFocus();
    expect(box.selectionStart).toBe('Lo firma {razon_social}'.length);
    const preview = screen.getByRole('figure', { name: 'Vista previa del convenio en un celular' });
    await waitFor(() => {
      expect(preview).toHaveTextContent('Lo firma Comercial Andina de conformidad.');
    });
    expect(screen.queryByRole('button', { name: /metodos_por_modalidad/ })).not.toBeInTheDocument();
    expect(
      within(screen.getByRole('list', { name: 'Todavía no disponibles' })).getByText(
        '{metodos_por_modalidad}',
      ),
    ).toBeVisible();
  });

  it('starts an empty draft with the headings of the mandatory sections and adds a missing one at the end', async () => {
    const user = userEvent.setup();
    renderAgreements(EDITOR, admin, { agreements: [agreement()] });

    await user.click(
      await screen.findByRole('button', { name: 'Empezar con las secciones obligatorias' }),
    );

    const box = await draftBox();
    expect(box.value).toContain('## Medio electrónico de registro {#medio-electronico}');
    expect(box.value).toContain('## Conservación del registro {#conservacion}');
    // Its headings are already in the text: nothing is left to add, and nothing counts until it is written and saved.
    expect(screen.queryByRole('button', { name: /^Agregar la sección/ })).not.toBeInTheDocument();
    expect(screen.getByText('0 de 3 completas')).toBeVisible();

    await replaceDraft(user, FIRST_SECTION);
    await user.click(
      screen.getByRole('button', {
        name: 'Agregar la sección Conservación del registro al final del texto',
      }),
    );
    expect(box).toHaveValue(`${FIRST_SECTION}\n\n## Conservación del registro {#conservacion}\n\n`);
  });

  it('formats the text with headings, lists and bold', async () => {
    const user = userEvent.setup();
    renderAgreements(EDITOR, admin, { agreements: [agreement({ draftMarkdown: 'Hola mundo' })] });

    const box = await draftBox();
    box.setSelectionRange(5, 10);
    await user.click(screen.getByRole('button', { name: 'Negritas' }));
    expect(box).toHaveValue('Hola **mundo**');

    box.setSelectionRange(0, 0);
    await user.click(screen.getByRole('button', { name: 'Título de sección' }));
    expect(box).toHaveValue('## Hola **mundo**');

    box.setSelectionRange(box.value.length, box.value.length);
    await user.click(screen.getByRole('button', { name: 'Elemento de lista' }));
    expect(box).toHaveValue('## Hola **mundo**\n- ');
  });
});

describe('PRV-007, the publication of the agreement', () => {
  it('RF_ADM_013_publishes_the_first_version_as_substantial_with_If_Match_and_its_Idempotency_Key', async () => {
    const user = userEvent.setup();
    const { sent } = renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: COMPLETE })],
    });

    await user.click(await screen.findByRole('button', { name: 'Publicar' }));
    const panel = screen.getByRole('group', { name: /Es la primera versión/ });
    expect(panel).toHaveFocus();
    await user.click(within(panel).getByRole('button', { name: 'Publicar la versión 1' }));

    expect(
      await screen.findByText(
        'Publicaste la versión 1. Todas las personas de la razón social tendrán que aceptarla.',
      ),
    ).toBeVisible();
    const [publish] = requests(sent, 'POST', PUBLISH);
    expect(publish?.body).toEqual({ isSubstantial: true });
    expect(publish?.headers.get('If-Match')).toBe('"etag-1"');
    expect(publish?.headers.get('Idempotency-Key')).toMatch(UUID);
    // The draft was published: the next one starts empty.
    expect(await draftBox()).toHaveValue('');
    expect(screen.getByRole('button', { name: 'Publicar' })).toBeDisabled();
  });

  it.each([
    ['Sí, es sustancial: todas las personas tendrán que aceptarlo de nuevo', true],
    ['No, es un cambio menor: las aceptaciones de la versión anterior siguen valiendo', false],
  ])(
    'PRV_007_asks_whether_a_later_version_is_a_substantial_change_and_sends_the_answer (%s)',
    async (answer, substantial) => {
      const user = userEvent.setup();
      const { sent } = renderAgreements(EDITOR, admin, {
        agreements: [agreement({ draftMarkdown: COMPLETE, versions: [version(1)] })],
      });

      await user.click(await screen.findByRole('button', { name: 'Publicar' }));
      const question = screen.getByRole('group', { name: '¿Es un cambio sustancial?' });
      expect(question).toHaveFocus();
      expect(question).toHaveAccessibleDescription(
        'Todas las personas tendrán que aceptarlo de nuevo.',
      );

      // No answer is chosen for the person.
      await user.click(screen.getByRole('button', { name: 'Publicar la versión 2' }));
      expect(await screen.findByText('Indica si el cambio es sustancial.')).toBeVisible();
      expect(requests(sent, 'POST', PUBLISH)).toHaveLength(0);

      await user.click(within(question).getByRole('radio', { name: answer }));
      await user.click(screen.getByRole('button', { name: 'Publicar la versión 2' }));

      expect(
        await screen.findByText(
          substantial
            ? 'Publicaste la versión 2. Todas las personas de la razón social tendrán que aceptarla.'
            : 'Publicaste la versión 2 como cambio menor: las aceptaciones anteriores siguen valiendo.',
        ),
      ).toBeVisible();
      expect(requests(sent, 'POST', PUBLISH).map((request) => request.body)).toEqual([
        { isSubstantial: substantial },
      ]);
    },
  );

  it('says what the API found missing and reads the agreement again', async () => {
    const user = userEvent.setup();
    const { sent } = renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: COMPLETE })],
      publish: () => problem(422, 'AgreementSectionsMissing'),
    });

    await user.click(await screen.findByRole('button', { name: 'Publicar' }));
    const reads = requests(sent, 'GET', '/api/v1/agreements/a1').length;
    await user.click(screen.getByRole('button', { name: 'Publicar la versión 1' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'El texto que se publicaría no tiene todas las secciones obligatorias. Revisa la lista.',
    );
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/agreements/a1').length).toBeGreaterThan(reads);
    });
  });

  it('never publishes a saved draft that uses a variable that cannot be filled yet', async () => {
    renderAgreements(EDITOR, admin, {
      agreements: [agreement({ draftMarkdown: `${COMPLETE}\n\n{metodos_por_modalidad}` })],
    });

    const publish = await screen.findByRole('button', { name: 'Publicar' });
    expect(publish).toBeDisabled();
    expect(publish).toHaveAccessibleDescription(
      'Para publicar, quita las variables que todavía no se pueden llenar.',
    );
    expect(
      screen.getByText(/variables que todavía no se pueden llenar: \{metodos_por_modalidad\}/),
    ).toBeVisible();
  });
});

describe('UX-097, the published versions', () => {
  it('NRM_014_lists_each_version_with_its_number_date_whether_substantial_and_the_start_of_its_hash', async () => {
    const user = userEvent.setup();
    const { router } = renderAgreements(EDITOR, admin, {
      agreements: [
        agreement({
          versions: [
            version(2, { isSubstantial: false, publishedAt: '2026-12-01T15:45:00Z' }),
            version(1, { status: 'Superseded' }),
          ],
        }),
      ],
      versionTexts: { v1: '## Medio electrónico {#medio-electronico}\nLa app de **Andina**.' },
    });

    const table = await screen.findByRole('table', {
      name: /Las versiones publicadas del convenio/,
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
      ['2', '01/12/2026 09:45', 'No', 'Vigente', 'a3f1c9e2b4d6', 'Ver el texto'],
      ['1', '02/11/2026 12:30', 'Sí', 'Sustituida', 'a3f1c9e2b4d6', 'Ver el texto'],
    ]);
    expect(within(table).getAllByTitle(sha('a3f1c9e2b4d61'))).toHaveLength(1);
    expect(screen.getByText('Versión vigente: 2, publicada el 01/12/2026.')).toBeVisible();

    await user.click(screen.getByRole('link', { name: 'Ver el texto de la versión 1' }));

    expect(await screen.findByRole('heading', { name: 'Versión 1 del convenio' })).toBeVisible();
    expect(router.state.location.pathname).toBe('/configuracion/convenio/a1/versiones/v1');
    expect(screen.getByText(sha('a3f1c9e2b4d61'))).toBeVisible();
    expect(
      screen.getByRole('figure', { name: 'Texto de la versión 1 en un celular' }),
    ).toHaveTextContent('La app de Andina.');
  });
});

describe('PRV-001, the data processing agreement', () => {
  it('PRV_001_shows_the_contract_and_accepts_it_with_its_version_its_hash_and_who_signs_with_an_Idempotency_Key', async () => {
    const user = userEvent.setup();
    const { sent } = renderAgreements(DPA, admin);

    expect(
      await screen.findByRole('heading', { name: 'Contrato de encargo del tratamiento de datos' }),
    ).toBeVisible();
    expect(await screen.findByText('Sin aceptar')).toBeVisible();
    expect(screen.getByText(sha('c0ffee11'))).toBeVisible();
    expect(screen.getByRole('heading', { name: 'Objeto' })).toBeVisible();
    expect(screen.getByText('Confidencialidad')).toBeVisible();

    // Nothing is sent before the name, the role and the confirmation of reading.
    await user.click(screen.getByRole('button', { name: 'Aceptar el contrato' }));
    expect(
      await screen.findAllByText('Escribe el nombre de quien firma, de hasta 200 caracteres.'),
    ).not.toHaveLength(0);
    expect(screen.getAllByText('Confirma que leíste el contrato y lo aceptas.')).not.toHaveLength(
      0,
    );
    expect(screen.getByRole('checkbox')).toHaveAccessibleDescription(
      'Confirma que leíste el contrato y lo aceptas.',
    );
    expect(requests(sent, 'POST', '/api/v1/dpa/accept')).toHaveLength(0);

    await user.type(screen.getByLabelText(/^Nombre de quien firma/), 'Laura Méndez');
    await user.type(screen.getByLabelText(/^Cargo/), 'Representante legal');
    await user.click(
      screen.getByRole('checkbox', {
        name: 'Leí el contrato completo y lo acepto en nombre de mi organización.',
      }),
    );
    await user.click(screen.getByRole('button', { name: 'Aceptar el contrato' }));

    expect(await screen.findByText(/Aceptaste el contrato de encargo/)).toBeVisible();
    expect(
      screen.getByText(
        'Lo aceptó Laura Méndez (Representante legal) el 08/12/2026 a las 10:05, hora de la Ciudad de México.',
      ),
    ).toBeVisible();
    expect(screen.getByText('Aceptado')).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Aceptar el contrato' })).not.toBeInTheDocument();
    const [accept] = requests(sent, 'POST', '/api/v1/dpa/accept');
    expect(accept?.body).toEqual({
      version: '2026-01',
      contentSha256: sha('c0ffee11'),
      signatoryName: 'Laura Méndez',
      signatoryRole: 'Representante legal',
    });
    expect(accept?.headers.get('Idempotency-Key')).toMatch(UUID);
  });

  it('shows who accepted the version in force, and offers no form', async () => {
    renderAgreements(DPA, admin, {
      contract: dpa({
        id: 'acc-1',
        version: '2026-01',
        contentSha256: sha('c0ffee11'),
        acceptedAt: '2026-10-01T23:10:00Z',
        acceptedByUserId: 'u-admin',
        signatoryName: 'Laura Méndez',
        signatoryRole: 'Directora general',
      }),
    });

    expect(
      await screen.findByText(
        'Lo aceptó Laura Méndez (Directora general) el 01/10/2026 a las 17:10, hora de la Ciudad de México.',
      ),
    ).toBeVisible();
    expect(screen.queryByRole('button', { name: 'Aceptar el contrato' })).not.toBeInTheDocument();
  });

  it('says that the contract changed while it was read (DpaContentMismatch), reads it again and asks to confirm the reading of the new one', async () => {
    const user = userEvent.setup();
    const next: DpaView = { ...dpa(), version: '2026-02', contentSha256: sha('c0ffee22') };
    const { sent, publishContract } = renderAgreements(DPA, admin, {
      // The platform published another version while the person read the first one.
      accept: (body) => {
        if ((body as { version: string }).version !== '2026-01') {
          return undefined;
        }

        publishContract(next);
        return problem(409, 'DpaContentMismatch');
      },
    });

    await user.type(await screen.findByLabelText(/^Nombre de quien firma/), 'Laura Méndez');
    await user.type(screen.getByLabelText(/^Cargo/), 'Representante legal');
    await user.click(screen.getByRole('checkbox'));
    await user.click(screen.getByRole('button', { name: 'Aceptar el contrato' }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('El contrato cambió mientras lo leías y no se aceptó.');
    const reads = requests(sent, 'GET', '/api/v1/dpa').length;
    await user.click(within(alert).getByRole('button', { name: 'Volver a cargar el contrato' }));
    await waitFor(() => {
      expect(requests(sent, 'GET', '/api/v1/dpa').length).toBeGreaterThan(reads);
    });
    expect(await screen.findByText('2026-02')).toBeVisible();

    // The reading confirmed was of the other text: the box is unchecked again, and the name and role stay.
    expect(screen.getByRole('checkbox')).not.toBeChecked();
    expect(screen.getByLabelText(/^Nombre de quien firma/)).toHaveValue('Laura Méndez');
    await user.click(screen.getByRole('button', { name: 'Aceptar el contrato' }));
    expect(requests(sent, 'POST', '/api/v1/dpa/accept')).toHaveLength(1);

    await user.click(screen.getByRole('checkbox'));
    await user.click(screen.getByRole('button', { name: 'Aceptar el contrato' }));
    expect(await screen.findByText(/Aceptaste el contrato/)).toBeVisible();
    const [, second] = requests(sent, 'POST', '/api/v1/dpa/accept');
    expect(second?.body).toMatchObject({ version: '2026-02', contentSha256: sha('c0ffee22') });
  });

  it('keeps the contract, and the name and role of whoever signs, when reading it again fails, and reads it again on request', async () => {
    const user = userEvent.setup();
    const next: DpaView = { ...dpa(), version: '2026-02', contentSha256: sha('c0ffee22') };
    let failing = false;
    const { publishContract } = renderAgreements(DPA, admin, {
      accept: (body) => {
        if ((body as { version: string }).version !== '2026-01') {
          return undefined;
        }

        publishContract(next);
        return problem(409, 'DpaContentMismatch');
      },
      readContract: () => (failing ? problem(403, 'Forbidden') : undefined),
    });

    await user.type(await screen.findByLabelText(/^Nombre de quien firma/), 'Laura Méndez');
    await user.type(screen.getByLabelText(/^Cargo/), 'Representante legal');
    await user.click(screen.getByRole('checkbox'));
    await user.click(screen.getByRole('button', { name: 'Aceptar el contrato' }));
    failing = true;
    await user.click(
      within(await screen.findByRole('alert')).getByRole('button', {
        name: 'Volver a cargar el contrato',
      }),
    );

    const alert = await screen.findByText(/No se pudo cargar el contrato/);
    expect(alert).toHaveTextContent('Código: 7F3K-2QXA');
    expect(screen.getByText('2026-01')).toBeVisible();
    expect(screen.getByLabelText(/^Nombre de quien firma/)).toHaveValue('Laura Méndez');
    expect(screen.getByLabelText(/^Cargo/)).toHaveValue('Representante legal');

    failing = false;
    await user.click(screen.getByRole('button', { name: 'Volver a cargar el contrato' }));
    expect(await screen.findByText('2026-02')).toBeVisible();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    expect(screen.getByLabelText(/^Nombre de quien firma/)).toHaveValue('Laura Méndez');
    expect(screen.getByRole('checkbox')).not.toBeChecked();
  });
});
