import type { ImportErrorPage, ImportView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { browser } from '../../app/browser';
import { EMPLOYEE_COLUMNS, modesFor, refusalOf, templateCsv } from './imports';

const hr = {
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: ['HR'],
  permissions: ['Organization.View', 'Organization.Manage'],
  permissionsOverOthers: ['Organization.View', 'Organization.Manage'],
};

/** The header of the template as the reader of the API writes it (`EmployeeImportColumns.TemplateHeader`). */
const API_TEMPLATE_HEADER =
  'numero_empleado,rfc_razon_social,nombre,primer_apellido,segundo_apellido,nombre_corto,correo,celular,curp,rfc,nss,fecha_nacimiento,' +
  'sin_horas_extra,fecha_ingreso,fecha_antiguedad,periodicidad_pago,puesto_de_confianza,centro,area,puesto,jefe_numero_empleado';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

const importView = (overrides: Partial<ImportView> = {}): ImportView => ({
  id: 'imp-1',
  kind: 'Employees',
  status: 'Uploaded',
  fileSha256: 'ab'.repeat(32),
  totalRows: 0,
  validRows: 0,
  errorRows: 0,
  appliedRows: 0,
  commitMode: null,
  haltReason: null,
  failureCode: null,
  failureMessage: null,
  createdAt: '2026-12-28T15:00:00Z',
  ...overrides,
});

const validated = (overrides: Partial<ImportView> = {}) =>
  importView({ status: 'Validated', totalRows: 3, validRows: 2, errorRows: 1, ...overrides });

const errorPage: ImportErrorPage = {
  items: [
    {
      rowNumber: 3,
      errors: [
        { column: 'centro', message: 'El centro no existe en la organización.' },
        { column: null, message: 'La fila tiene más campos que el encabezado.' },
      ],
    },
  ],
  nextCursor: null,
  fileProblem: null,
};

interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

interface Sent {
  method: string;
  path: string;
  headers: Headers;
  body: unknown;
}

const problem = (status: number, code: string, extra: Record<string, unknown> = {}): Reply => ({
  status,
  body: { status, code, traceId: '7f3k2qxa00000000', ...extra },
});

/**
 * The app at a path against a fake API of the imports: the upload answers `create`, each read of the import the next of `views` (the last one stays),
 * the errors `errors`, and the confirmation `commit`.
 */
function renderImport(
  path: string,
  options: {
    create?: () => Reply | 'network' | Promise<Reply>;
    views?: ImportView[];
    errors?: ImportErrorPage;
    commit?: (body: unknown) => Reply | 'network';
    view?: () => ImportView;
  } = {},
) {
  const sent: Sent[] = [];
  const views = [...(options.views ?? [])];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body =
      typeof init.body === 'string'
        ? (JSON.parse(init.body) as unknown)
        : init.body instanceof FormData
          ? init.body
          : null;
    sent.push({ method, path: parsed.pathname, headers: new Headers(init.headers), body });
    const reply = (answer: Reply) => {
      const json = answer.body === undefined ? null : JSON.stringify(answer.body);
      return Promise.resolve(
        new Response(json, {
          status: answer.status,
          headers: {
            ...(json === null
              ? {}
              : {
                  'content-type':
                    answer.status < 400 ? 'application/json' : 'application/problem+json',
                }),
            ...answer.headers,
          },
        }),
      );
    };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: hr });
    }

    if (
      method === 'GET' &&
      [
        '/api/v1/employees',
        '/api/v1/employers',
        '/api/v1/work-sites',
        '/api/v1/departments',
      ].includes(parsed.pathname)
    ) {
      return reply({ status: 200, body: { items: [], nextCursor: null } });
    }

    if (parsed.pathname === '/api/v1/imports' && method === 'POST') {
      const answer = options.create?.() ?? { status: 202, body: importView() };
      return answer === 'network'
        ? Promise.reject(new TypeError('Failed to fetch'))
        : Promise.resolve(answer).then(reply);
    }

    if (parsed.pathname === '/api/v1/imports/imp-1' && method === 'GET') {
      const view = options.view?.() ?? (views.length > 1 ? views.shift() : views[0]);
      return reply(view === undefined ? problem(404, 'NotFound') : { status: 200, body: view });
    }

    if (parsed.pathname === '/api/v1/imports/imp-1/errors' && method === 'GET') {
      return reply({ status: 200, body: options.errors ?? errorPage });
    }

    if (parsed.pathname === '/api/v1/imports/imp-1/commit' && method === 'POST') {
      const answer = options.commit?.(body) ?? problem(404, 'NotFound');
      return answer === 'network'
        ? Promise.reject(new TypeError('Failed to fetch'))
        : reply(answer);
    }

    return reply(problem(404, 'NotFound'));
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const { container } = render(
    <App i18n={createI18n()} queryClient={createQueryClient()} router={router} />,
  );
  return { sent, router, container };
}

const fileInput = (container: HTMLElement) => {
  const input = container.querySelector<HTMLInputElement>('input[type="file"]');
  if (input === null) {
    throw new Error('The page has no file input.');
  }

  return input;
};

const csv = (name = 'trabajadores.csv') =>
  new File([`${API_TEMPLATE_HEADER}\r\n0001,ACM010101AB1,Ana,López\r\n`], name, {
    type: 'text/csv',
  });

const IMPORT = '/personas/importar';
const FOLLOWED = '/personas/importar?importacion=imp-1';

/** The text of the live region of the state of the import. */
const statusRegion = () => screen.findByRole('region', { name: 'Estado de la importación' });

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('UX-079, the import of workers (BLK-F1-009 part 9h-1)', () => {
  it('RF_ADM_007_the_template_has_the_header_of_the_reader_of_the_api_in_its_order', () => {
    expect(templateCsv()).toBe(`\uFEFF${API_TEMPLATE_HEADER}\r\n`);
    expect(
      EMPLOYEE_COLUMNS.filter((column) => column.required).map((column) => column.name),
    ).toEqual([
      'numero_empleado',
      'rfc_razon_social',
      'nombre',
      'primer_apellido',
      'fecha_ingreso',
      'periodicidad_pago',
      'centro',
    ]);
  });

  it('RF_ADM_007_downloads_the_template_made_in_the_browser_without_a_request', async () => {
    const user = userEvent.setup();
    const save = vi.spyOn(browser, 'saveFile').mockImplementation(() => undefined);
    const { sent } = renderImport(IMPORT);

    await user.click(await screen.findByRole('button', { name: 'Descargar plantilla CSV' }));

    expect(save).toHaveBeenCalledOnce();
    const [name, blob] = save.mock.calls[0] as [string, Blob];
    expect(name).toBe('plantilla-trabajadores.csv');
    const text = new TextDecoder('utf-8', { ignoreBOM: true }).decode(await blob.arrayBuffer());
    expect(text).toBe(`\uFEFF${API_TEMPLATE_HEADER}\r\n`);
    expect(sent.filter((request) => request.path.startsWith('/api/v1/imports'))).toHaveLength(0);
    // "Ver descripción de columnas": every column with whether it is required.
    const columns = screen.getByRole('table', { name: 'Columnas de la plantilla de trabajadores' });
    expect(
      within(columns).getByRole('rowheader', { name: 'jefe_numero_empleado' }),
    ).toBeInTheDocument();
  });

  it('RF_ADM_007_uploads_the_csv_with_a_key_and_shows_the_counts_and_the_rows_with_errors_without_values', async () => {
    const user = userEvent.setup();
    const { sent, container, router } = renderImport(IMPORT, {
      views: [validated()],
    });

    // The zone of dropping has its equivalent button (WCAG 2.5.7).
    expect(await screen.findByRole('button', { name: 'Elegir archivo' })).toBeInTheDocument();
    await user.upload(fileInput(container), csv());
    expect(screen.getByText('Archivo elegido: trabajadores.csv')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Subir y revisar' }));

    const region = await statusRegion();
    await waitFor(() => {
      expect(within(region).getByRole('status')).toHaveTextContent(
        '3 filas · 2 válidas · 1 con errores',
      );
    });
    const upload = sent.find(
      (request) => request.method === 'POST' && request.path === '/api/v1/imports',
    );
    expect(upload?.headers.get('Idempotency-Key')).toMatch(UUID);
    const form = upload?.body as FormData;
    expect(form.get('kind')).toBe('Employees');
    expect((form.get('file') as File).name).toBe('trabajadores.csv');
    expect(router.state.location.search).toBe('?importacion=imp-1');

    const table = await screen.findByRole('table', { name: 'Filas con errores' });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(
      rows.map((row) =>
        within(row)
          .getAllByRole('cell')
          .map((cell) => cell.textContent),
      ),
    ).toEqual([
      ['3', 'centro', 'El centro no existe en la organización.'],
      ['3', 'Toda la fila', 'La fila tiene más campos que el encabezado.'],
    ]);
    // Rows with errors: only the valid ones can be imported, never "todo o nada".
    expect(screen.getByRole('button', { name: 'Importar solo las válidas' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Importar todo o nada' })).not.toBeInTheDocument();
  });

  it('RF_ADM_007_says_the_import_is_not_available_while_the_switch_of_the_environment_is_off', async () => {
    const user = userEvent.setup();
    const { container } = renderImport(IMPORT, {
      create: () => ({
        ...problem(503, 'ServiceUnavailable', {
          type: 'https://errors.jornada.mx/ServiceUnavailable',
          title: 'El servicio no está disponible por el momento; intenta más tarde',
        }),
        headers: { 'retry-after': '60' },
      }),
    });

    await screen.findByRole('button', { name: 'Elegir archivo' });
    await user.upload(fileInput(container), csv());
    await user.click(screen.getByRole('button', { name: 'Subir y revisar' }));

    const alert = await screen.findByRole('alert');
    expect(
      within(alert).getByRole('heading', { name: 'La importación no está disponible por ahora' }),
    ).toBeInTheDocument();
    expect(within(alert).getByRole('link', { name: 'Nuevo trabajador' })).toHaveAttribute(
      'href',
      '/personas/nuevo',
    );
    // A 503 is an unknown outcome (a gateway may answer it after the API kept the file): the page never says the file was not kept, and it offers
    // the frozen actions that say it may exist (MINOR 5075137988 of #577).
    expect(alert).not.toHaveTextContent(/no se envió|no se guardó/);
    expect(
      screen.getByRole('button', { name: 'Reintentar con el mismo archivo' }),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/La subida anterior pudo haber llegado al servidor/),
    ).toBeInTheDocument();
  });

  it('RF_ADM_007_refuses_a_file_that_is_not_csv_before_sending_it', async () => {
    const user = userEvent.setup({ applyAccept: false });
    const { container, sent } = renderImport(IMPORT);

    await screen.findByRole('button', { name: 'Elegir archivo' });
    await user.upload(fileInput(container), new File(['x'], 'trabajadores.xlsx'));

    expect(await screen.findByText('Elige un archivo con extensión .csv.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Subir y revisar' })).toBeDisabled();
    expect(sent.filter((request) => request.path === '/api/v1/imports')).toHaveLength(0);
    expect(refusalOf([])).toBe('oneFile');
    expect(refusalOf([new File([], 'vacio.csv')])).toBe('empty');
  });

  it('RF_ADM_007_confirms_only_the_valid_rows_with_an_idempotency_key_and_shows_the_workers_registered', async () => {
    const user = userEvent.setup();
    const { sent } = renderImport(FOLLOWED, {
      views: [
        validated(),
        importView({
          status: 'Committed',
          totalRows: 3,
          validRows: 2,
          errorRows: 1,
          appliedRows: 2,
          commitMode: 'ValidOnly',
        }),
      ],
      commit: () => ({
        status: 202,
        body: validated({ status: 'Committing', commitMode: 'ValidOnly' }),
      }),
    });

    await user.click(await screen.findByRole('button', { name: 'Importar solo las válidas' }));
    const dialog = await screen.findByRole('dialog', {
      name: '¿Dar de alta a las 2 filas válidas?',
    });
    await user.click(within(dialog).getByRole('button', { name: 'Importar' }));

    await waitFor(async () => {
      expect(within(await statusRegion()).getByRole('status')).toHaveTextContent(
        'Listo: se dieron de alta 2 trabajadores.',
      );
    });
    const commits = sent.filter((request) => request.path === '/api/v1/imports/imp-1/commit');
    expect(commits).toHaveLength(1);
    expect(commits[0]?.body).toEqual({ mode: 'ValidOnly' });
    expect(commits[0]?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(screen.getByRole('button', { name: 'Importar otro archivo' })).toBeInTheDocument();
  });

  it('RF_ADM_007_offers_all_or_nothing_only_when_no_row_has_errors', () => {
    expect(modesFor(validated())).toEqual(['ValidOnly']);
    expect(modesFor(validated({ validRows: 3, errorRows: 0 }))).toEqual([
      'ValidOnly',
      'AllOrNothing',
    ]);
    expect(modesFor(validated({ validRows: 0, errorRows: 3 }))).toEqual([]);
    expect(modesFor(importView({ status: 'Validating' }))).toEqual([]);
  });

  it('RF_ADM_007_corrects_and_uploads_again_from_the_review', async () => {
    const user = userEvent.setup();
    const { router } = renderImport(FOLLOWED, { views: [validated()] });

    await user.click(await screen.findByRole('button', { name: 'Corregir y volver a subir' }));

    expect(await screen.findByRole('button', { name: 'Subir y revisar' })).toBeInTheDocument();
    expect(router.state.location.search).toBe('');
  });

  it.each([
    [
      'a confirmation halted with its reason',
      importView({
        status: 'Committing',
        totalRows: 3,
        validRows: 3,
        appliedRows: 1,
        commitMode: 'ValidOnly',
        haltReason: 'ApplyNotAvailable',
      }),
      'La importación se detuvo antes de terminar y necesita la atención de RH o del equipo de operación.',
      'Código: ApplyNotAvailable',
    ],
    [
      'a failed import',
      importView({
        status: 'Failed',
        failureCode: 'ImportUnknownColumn',
        failureMessage: 'El encabezado tiene una columna que no es de la plantilla.',
      }),
      'La importación no se pudo completar y no se dio de alta a nadie. Revisa el archivo y vuelve a subirlo.',
      'Código: ImportUnknownColumn',
    ],
    [
      'an expired import',
      importView({ status: 'Expired' }),
      'Pasaron 24 horas desde la subida sin confirmarla, así que la importación venció. Vuelve a subir el archivo.',
      null,
    ],
  ])('RF_ADM_007_shows_the_result_of_%s', async (_label, view, text, code) => {
    renderImport(FOLLOWED, {
      views: [view],
      errors: {
        items: [],
        nextCursor: null,
        fileProblem:
          view.status === 'Failed'
            ? { code: view.failureCode, message: view.failureMessage ?? '' }
            : null,
      },
    });

    const region = await statusRegion();
    expect(within(region).getByRole('status')).toHaveTextContent(text);
    if (code === null) {
      expect(within(region).queryByText(/^Código:/)).not.toBeInTheDocument();
    } else {
      expect(within(region).getByText(code)).toBeInTheDocument();
    }

    if (view.haltReason !== null) {
      expect(within(region).getByText('Hasta ahora se aplicó 1 fila.')).toBeInTheDocument();
    }

    if (view.status === 'Failed') {
      expect(
        await screen.findByText('El encabezado tiene una columna que no es de la plantilla.'),
      ).toBeInTheDocument();
    }

    expect(
      screen.queryByRole('button', { name: 'Importar solo las válidas' }),
    ).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Importar otro archivo' })).toBeInTheDocument();
  });

  it('RF_ADM_007_the_list_of_workers_links_to_the_import', async () => {
    renderImport('/personas');

    expect(await screen.findByRole('link', { name: 'Importar' })).toHaveAttribute(
      'href',
      '/personas/importar',
    );
  });
});

/** The uploads sent, with their key and their file. */
const uploads = (sent: Sent[]) =>
  sent
    .filter((request) => request.method === 'POST' && request.path === '/api/v1/imports')
    .map((request) => ({
      key: request.headers.get('Idempotency-Key'),
      file: (request.body as FormData).get('file') as File,
    }));

const commits = (sent: Sent[]) =>
  sent
    .filter((request) => request.path === '/api/v1/imports/imp-1/commit')
    .map((request) => ({ body: request.body, key: request.headers.get('Idempotency-Key') }));

const reads = (sent: Sent[]) =>
  sent.filter((request) => request.method === 'GET' && request.path === '/api/v1/imports/imp-1')
    .length;

/** The zone of dropping, around its text. */
const dropZone = () => {
  const zone = screen.getByText('Arrastra aquí el archivo CSV').parentElement;
  if (zone === null) {
    throw new Error('The page has no zone of dropping.');
  }

  return zone;
};

const fileText = async (file: File) => new TextDecoder().decode(await file.arrayBuffer());

describe('UX-079, uploads and confirmations without races (#577)', () => {
  it('RF_ADM_007_while_an_upload_is_in_flight_another_file_cannot_be_chosen_nor_dropped_and_its_answer_still_follows_it', async () => {
    const user = userEvent.setup();
    let release: (reply: Reply) => void = () => undefined;
    const { sent, container, router } = renderImport(IMPORT, {
      create: () =>
        new Promise<Reply>((resolve) => {
          release = resolve;
        }),
      views: [validated()],
    });
    await screen.findByRole('button', { name: 'Elegir archivo' });
    await user.upload(fileInput(container), csv('a.csv'));
    await user.click(screen.getByRole('button', { name: 'Subir y revisar' }));

    await waitFor(() => {
      expect(screen.getByRole('button', { name: 'Elegir archivo' })).toBeDisabled();
    });
    expect(fileInput(container)).toBeDisabled();
    fireEvent.drop(dropZone(), { dataTransfer: { files: [csv('b.csv')] } });

    expect(
      screen.getByText('Espera a que termine la subida de este archivo antes de elegir otro.'),
    ).toBeInTheDocument();
    expect(screen.getByText('Archivo elegido: a.csv')).toBeInTheDocument();
    release({ status: 202, body: importView() });
    await waitFor(() => {
      expect(router.state.location.search).toBe('?importacion=imp-1');
    });
    expect(uploads(sent)).toHaveLength(1);
    expect(uploads(sent)[0]?.file.name).toBe('a.csv');
  });

  it('RF_ADM_007_after_a_lost_answer_the_upload_stays_frozen_and_its_retry_sends_the_same_file_with_the_same_key', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent, container, router } = renderImport(IMPORT, {
      create: () => {
        calls += 1;
        return calls === 1 ? 'network' : { status: 202, body: importView() };
      },
      views: [validated()],
    });
    await screen.findByRole('button', { name: 'Elegir archivo' });
    await user.upload(fileInput(container), csv('a.csv'));
    await user.click(screen.getByRole('button', { name: 'Subir y revisar' }));

    expect(await screen.findByText(/No sabemos si el archivo llegó/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Elegir archivo' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Subir y revisar' })).toBeDisabled();
    fireEvent.drop(dropZone(), { dataTransfer: { files: [csv('b.csv')] } });
    expect(screen.getByText('Archivo elegido: a.csv')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Reintentar con el mismo archivo' }));

    await waitFor(() => {
      expect(router.state.location.search).toBe('?importacion=imp-1');
    });
    const [first, second] = uploads(sent);
    expect(first?.key).toMatch(UUID);
    expect(second?.key).toBe(first?.key);
    expect(second?.file).toBe(first?.file);
  });

  it('RF_ADM_007_another_file_with_the_same_name_size_and_date_but_other_bytes_gets_another_key', async () => {
    const user = userEvent.setup();
    let calls = 0;
    const { sent, container } = renderImport(IMPORT, {
      create: () => {
        calls += 1;
        return calls === 1 ? problem(400, 'ValidationFailed') : { status: 202, body: importView() };
      },
      views: [validated()],
    });
    const lastModified = Date.UTC(2026, 11, 28);
    const a = new File(['numero_empleado\r\nAAAA\r\n'], 'mismo.csv', { lastModified });
    const b = new File(['numero_empleado\r\nBBBB\r\n'], 'mismo.csv', { lastModified });
    await screen.findByRole('button', { name: 'Elegir archivo' });
    await user.upload(fileInput(container), a);
    await user.click(screen.getByRole('button', { name: 'Subir y revisar' }));
    // A definitive 4xx resolves the attempt: another choice is allowed.
    expect(await screen.findByText(/No pudimos leer el archivo/)).toBeInTheDocument();
    await user.upload(fileInput(container), b);
    await user.click(screen.getByRole('button', { name: 'Subir y revisar' }));

    await waitFor(() => {
      expect(uploads(sent)).toHaveLength(2);
    });
    const [first, second] = uploads(sent);
    if (first === undefined || second === undefined) {
      throw new Error('Two uploads were expected.');
    }

    expect(first.file.size).toBe(second.file.size);
    expect(await fileText(second.file)).toContain('BBBB');
    expect(second.key).toMatch(UUID);
    expect(second.key).not.toBe(first.key);
  });

  it('RF_ADM_007_a_409_still_running_says_the_import_is_being_processed_reads_it_again_and_keeps_mode_and_key_for_the_retry', async () => {
    const user = userEvent.setup();
    let committed = false;
    let calls = 0;
    const { sent } = renderImport(FOLLOWED, {
      view: () =>
        committed
          ? importView({ status: 'Committed', totalRows: 3, validRows: 3, appliedRows: 3 })
          : validated({ validRows: 3, errorRows: 0 }),
      errors: { items: [], nextCursor: null, fileProblem: null },
      commit: () => {
        calls += 1;
        if (calls === 1) {
          return { ...problem(409, 'Conflict'), headers: { 'retry-after': '1' } };
        }

        committed = true;
        return {
          status: 202,
          body: validated({ status: 'Committing', validRows: 3, errorRows: 0 }),
        };
      },
    });

    await user.click(await screen.findByRole('button', { name: 'Importar todo o nada' }));
    await user.click(
      within(await screen.findByRole('dialog')).getByRole('button', { name: 'Importar' }),
    );

    expect(await screen.findByText(/La importación se está procesando/)).toBeInTheDocument();
    expect(screen.queryByText(/ya no se puede confirmar/)).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Importar solo las válidas' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Corregir y volver a subir' })).toBeDisabled();
    const before = reads(sent);
    await waitFor(
      () => {
        expect(reads(sent)).toBeGreaterThan(before);
      },
      { timeout: 3_000 },
    );
    await user.click(screen.getByRole('button', { name: 'Reintentar la confirmación' }));

    await waitFor(async () => {
      expect(within(await statusRegion()).getByRole('status')).toHaveTextContent(
        'Listo: se dieron de alta 3 trabajadores.',
      );
    });
    const [first, second] = commits(sent);
    expect(first?.body).toEqual({ mode: 'AllOrNothing' });
    expect(second?.body).toEqual({ mode: 'AllOrNothing' });
    expect(first?.key).toMatch(UUID);
    expect(second?.key).toBe(first?.key);
  });

  it.each([
    [
      '409 InvalidStateTransition',
      problem(409, 'InvalidStateTransition'),
      'La importación ya no se puede confirmar: cambió de estado o pasaron 24 horas desde la subida.',
      false,
    ],
    [
      '409 Conflict without Retry-After',
      problem(409, 'Conflict'),
      'La confirmación ya se había pedido, pero no recibimos su respuesta. Te mostramos el estado actual de la importación.',
      false,
    ],
    [
      'a lost answer',
      'network' as const,
      'No sabemos si la confirmación llegó. Reintenta con el mismo modo: no se aplicará dos veces.',
      true,
    ],
  ])(
    'RF_ADM_007_after_%s_the_page_reads_the_import_again_and_says_why',
    async (_label, answer, text, inDoubt) => {
      const user = userEvent.setup();
      const { sent } = renderImport(FOLLOWED, {
        view: () => validated({ validRows: 3, errorRows: 0 }),
        errors: { items: [], nextCursor: null, fileProblem: null },
        commit: () => answer,
      });

      await user.click(await screen.findByRole('button', { name: 'Importar solo las válidas' }));
      const before = reads(sent);
      await user.click(
        within(await screen.findByRole('dialog')).getByRole('button', { name: 'Importar' }),
      );

      expect(await screen.findByText(text)).toBeInTheDocument();
      await waitFor(() => {
        expect(reads(sent)).toBeGreaterThan(before);
      });
      expect(screen.getByRole('button', { name: 'Importar todo o nada' })).toHaveProperty(
        'disabled',
        inDoubt,
      );
      if (inDoubt) {
        await user.click(screen.getByRole('button', { name: 'Reintentar la confirmación' }));
        await waitFor(() => {
          expect(commits(sent)).toHaveLength(2);
        });
        const [first, second] = commits(sent);
        expect(second?.body).toEqual({ mode: 'ValidOnly' });
        expect(second?.key).toBe(first?.key);
      } else {
        expect(
          screen.queryByRole('button', { name: 'Reintentar la confirmación' }),
        ).not.toBeInTheDocument();
      }
    },
  );
});
