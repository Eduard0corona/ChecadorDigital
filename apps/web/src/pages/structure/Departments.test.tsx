import type { DepartmentView } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { buildTree, flatten, isValidDepartmentCode, subtreeOf } from './department';

/** A session of the tenant with the permissions given, all held over others. */
const tenantSession = (permissions: string[]) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil: null,
  roles: permissions.includes('Organization.Manage') ? ['HR'] : ['Auditor'],
  permissions,
  permissionsOverOthers: permissions,
});
const auditor = tenantSession(['Organization.View']);
const hr = tenantSession(['Organization.View', 'Organization.Manage']);

const department = (
  id: string,
  name: string,
  parentId: string | null,
  status = 'Active',
): DepartmentView => ({
  id,
  code: id.toUpperCase(),
  name,
  parentId,
  status,
  etag: `"etag-${id}"`,
});

/** The tree of the tests, by name as the API lists it: Dirección general with Marketing and Ventas, Ventas with Zona norte, and Archivo, inactive. */
const departments = () => [
  department('arc', 'Archivo', null, 'Inactive'),
  department('dir', 'Dirección general', null),
  department('mkt', 'Marketing', 'dir'),
  department('ven', 'Ventas', 'dir'),
  department('norte', 'Zona norte', 'ven'),
];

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
 * The app at a path against a fake API of departments: GET lists them (one page) or reads one; POST, PUT, the move and the deactivation answer with
 * the reply of `options` or do what the API does.
 */
function renderStructure(
  path: string,
  session: ReturnType<typeof tenantSession>,
  stored: DepartmentView[],
  options: {
    save?: (method: string, body: unknown) => Reply | undefined;
    move?: (body: { parentId: string | null }) => Reply | undefined;
    deactivate?: () => Reply | undefined;
  } = {},
) {
  const sent: Sent[] = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({ method, path: parsed.pathname, body, headers: new Headers(init.headers) });
    const reply = (answer: Reply) => {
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
    };

    if (parsed.pathname === '/api/v1/bff/session') {
      return reply({ status: 200, body: session });
    }

    if (parsed.pathname === '/api/v1/departments' && method === 'GET') {
      return reply({ status: 200, body: { items: stored, nextCursor: null } });
    }

    const action = /^\/api\/v1\/departments\/([^/]+)\/(move|deactivate)$/.exec(parsed.pathname);
    if (action !== null && method === 'POST') {
      const index = stored.findIndex((item) => item.id === action[1]);
      const current = stored[index];
      if (current === undefined) {
        return reply({ status: 404, body: { status: 404, code: 'NotFound' } });
      }

      if (action[2] === 'move') {
        const move = body as { parentId: string | null };
        const answer = options.move?.(move);
        if (answer !== undefined) {
          return reply(answer);
        }

        stored[index] = { ...current, parentId: move.parentId, etag: '"etag-moved"' };
      } else {
        const answer = options.deactivate?.();
        if (answer !== undefined) {
          return reply(answer);
        }

        stored[index] = { ...current, status: 'Inactive', etag: '"etag-inactive"' };
      }

      return reply({ status: 200, body: stored[index] });
    }

    const id = /^\/api\/v1\/departments\/([^/]+)$/.exec(parsed.pathname)?.[1];
    const found = stored.findIndex((item) => item.id === id);
    if (id !== undefined && method === 'GET') {
      return reply(
        found < 0
          ? { status: 404, body: { status: 404, code: 'NotFound' } }
          : { status: 200, body: stored[found] },
      );
    }

    if (
      (parsed.pathname === '/api/v1/departments' && method === 'POST') ||
      (id !== undefined && method === 'PUT')
    ) {
      const answer = options.save?.(method, body);
      if (answer !== undefined) {
        return reply(answer);
      }

      const draft = body as { code: string; name: string; parentId?: string | null };
      const existing = stored[found];
      const saved =
        existing === undefined
          ? department(draft.code.toLowerCase(), draft.name, draft.parentId ?? null)
          : { ...existing, code: draft.code, name: draft.name, etag: '"etag-2"' };
      if (found < 0) {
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

const writes = (sent: Sent[]) => sent.filter((request) => request.method !== 'GET');

const STRUCTURE = '/configuracion/estructura';

/** The item of the tree of a department, by its name. */
const itemOf = (name: string) => {
  const item = screen.getByText(name, { selector: 'span' }).closest('li');
  if (item === null) {
    throw new Error(`No item for ${name}`);
  }

  return item;
};

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe('the tree of the departments, as the API lists them', () => {
  it('puts each department under its parent, in the order of the API, with the names from its root', () => {
    const tree = buildTree(departments());

    expect(tree.map((node) => node.department.id)).toEqual(['arc', 'dir']);
    expect(flatten(tree).map((node) => [node.department.id, node.path.join(' / ')])).toEqual([
      ['arc', 'Archivo'],
      ['dir', 'Dirección general'],
      ['mkt', 'Dirección general / Marketing'],
      ['ven', 'Dirección general / Ventas'],
      ['norte', 'Dirección general / Ventas / Zona norte'],
    ]);
    const ventas = flatten(tree).find((node) => node.department.id === 'ven');
    expect(ventas === undefined ? [] : [...subtreeOf(ventas)]).toEqual(['ven', 'norte']);
  });

  it('shows a department whose parent it does not know as a root, and never loops on a cycle', () => {
    expect(
      buildTree([
        department('a', 'A', 'gone'),
        department('b', 'B', 'c'),
        department('c', 'C', 'b'),
      ]).map((node) => node.department.id),
    ).toEqual(['a']);
  });

  it.each([
    ['VENTAS', true],
    ['DIR-GRAL', true],
    ['9_A', true],
    ['X'.repeat(32), true],
    ['X'.repeat(33), false],
    ['_VENTAS', false],
    ['ventas', false],
    ['ZONA NORTE', false],
    ['', false],
  ] as const)('the code %s is %s', (code, valid) => {
    expect(isValidDepartmentCode(code)).toBe(valid);
  });
});

describe('UX-094, the departments of the structure', () => {
  it('RF_ADM_005_shows_each_department_under_its_parent_with_its_code_and_without_the_writes_to_whoever_only_reads_them', async () => {
    renderStructure(STRUCTURE, auditor, departments());

    const tree = await screen.findByRole('list', { name: 'Áreas de la organización' });
    const roots = within(tree)
      .getAllByRole('listitem')
      .filter((item) => item.parentElement === tree);
    expect(roots.map((item) => item.querySelector('span')?.textContent)).toEqual([
      'Archivo',
      'Dirección general',
    ]);
    expect(itemOf('Archivo')).toHaveTextContent('Desactivada');
    expect(itemOf('Dirección general')).toHaveTextContent('Clave DIR');
    expect(within(itemOf('Dirección general')).getByText('Ventas')).toBeInTheDocument();
    expect(within(itemOf('Ventas')).getByText('Zona norte')).toBeInTheDocument();
    expect(within(itemOf('Marketing')).queryByText('Zona norte')).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Nueva área' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /^Editar/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^Mover|^Desactivar/ })).not.toBeInTheDocument();
  });

  it('is offered on the page of the settings to whoever manages the organization', async () => {
    renderStructure('/configuracion', hr, []);

    const screens = await screen.findByRole('navigation', { name: 'Pantallas de configuración' });
    expect(within(screens).getByRole('link', { name: /Estructura/ })).toHaveAttribute(
      'href',
      STRUCTURE,
    );
  });

  it('says what to do when there is none yet', async () => {
    renderStructure(STRUCTURE, hr, []);

    expect(await screen.findByText('Aún no hay áreas')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Nueva área' })).toHaveAttribute(
      'href',
      `${STRUCTURE}/areas/nueva`,
    );
  });

  it('never opens the form to whoever does not manage the organization', async () => {
    renderStructure(`${STRUCTURE}/areas/nueva`, auditor, departments());

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });

  it('RF_ADM_005_adds_a_department_under_the_one_whose_row_led_there', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderStructure(STRUCTURE, hr, departments());

    await user.click(await screen.findByRole('link', { name: 'Agregar un área debajo de Ventas' }));
    const parent = await screen.findByLabelText(/^Área de arriba/);
    expect(parent).toHaveDisplayValue('Dirección general › Ventas');
    expect(
      within(parent)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual([
      'Ninguna: queda como área principal',
      'Dirección general',
      'Dirección general › Marketing',
      'Dirección general › Ventas',
      'Dirección general › Ventas › Zona norte',
    ]);
    await user.type(screen.getByLabelText(/^Nombre/), 'Zona sur');
    await user.type(screen.getByLabelText(/^Clave/), 'ven-s');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByText('Se agregó el área Zona sur.')).toBeInTheDocument();
    expect(router.state.location.pathname).toBe(STRUCTURE);
    const [post] = writes(sent);
    expect(post?.path).toBe('/api/v1/departments');
    expect(post?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(post?.body).toEqual({ code: 'VEN-S', name: 'Zona sur', parentId: 'ven' });
    expect(await within(itemOf('Ventas')).findByText('Zona sur')).toBeInTheDocument();
  });

  it('adds a department at the root', async () => {
    const user = userEvent.setup();
    const { sent } = renderStructure(`${STRUCTURE}/areas/nueva`, hr, departments());

    expect(await screen.findByLabelText(/^Área de arriba/)).toHaveDisplayValue(
      'Ninguna: queda como área principal',
    );
    await user.type(screen.getByLabelText(/^Nombre/), 'Operaciones');
    await user.type(screen.getByLabelText(/^Clave/), 'OPS');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await waitFor(() => {
      expect(writes(sent)).toHaveLength(1);
    });
    expect(writes(sent)[0]?.body).toEqual({ code: 'OPS', name: 'Operaciones', parentId: null });
  });

  it('does not send a code that does not have the form the API accepts', async () => {
    const user = userEvent.setup();
    const { sent } = renderStructure(`${STRUCTURE}/areas/nueva`, hr, departments());

    await user.type(await screen.findByLabelText(/^Nombre/), 'Zona sur');
    await user.type(screen.getByLabelText(/^Clave/), 'ZONA SUR');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(
      await screen.findAllByText(
        'La clave lleva de 1 a 32 mayúsculas, dígitos, - o _, y empieza con letra o dígito.',
      ),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Clave/)).toHaveAttribute('aria-invalid', 'true');
    expect(writes(sent)).toHaveLength(0);
  });

  it('shows on its field the code taken, a tree too deep and an inactive parent, and says when the tree is busy', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      { status: 409, body: { status: 409, code: 'DuplicateDepartmentCode' } },
      {
        status: 400,
        body: {
          status: 400,
          code: 'ValidationFailed',
          errors: { parentId: ['El árbol de áreas admite hasta 10 niveles debajo de una raíz.'] },
        },
      },
      { status: 409, body: { status: 409, code: 'ReferenceInactive' } },
      { status: 409, body: { status: 409, code: 'DepartmentTreeBusy' } },
    ];
    renderStructure(`${STRUCTURE}/areas/nueva?padre=norte`, hr, departments(), {
      save: () => answers.shift(),
    });

    await user.type(await screen.findByLabelText(/^Nombre/), 'Ruta 1');
    await user.type(screen.getByLabelText(/^Clave/), 'R1');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText('Ya existe un área con esa clave en tu organización.'),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Clave/)).toHaveAttribute('aria-invalid', 'true');

    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText('El árbol de áreas admite hasta 10 niveles debajo de una raíz.'),
    ).not.toHaveLength(0);
    expect(screen.getByLabelText(/^Área de arriba/)).toHaveAttribute('aria-invalid', 'true');

    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findAllByText('El área de arriba que elegiste está desactivada: elige otra.'),
    ).not.toHaveLength(0);

    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findByText(
        'Otro cambio del árbol de áreas está en curso. Intenta de nuevo en unos segundos.',
      ),
    ).toBeInTheDocument();
  });

  it('changes the code and the name of a department with its ETag, never its place', async () => {
    const user = userEvent.setup();
    const { sent } = renderStructure(STRUCTURE, hr, departments());

    await user.click(await screen.findByRole('link', { name: 'Editar Ventas' }));
    const name = await screen.findByLabelText(/^Nombre/);
    expect(screen.queryByLabelText(/^Área de arriba/)).not.toBeInTheDocument();
    await user.clear(name);
    await user.type(name, 'Ventas nacionales');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(
      await screen.findByText('Se guardaron los cambios de Ventas nacionales.'),
    ).toBeInTheDocument();
    const [put] = writes(sent);
    expect(put?.method).toBe('PUT');
    expect(put?.path).toBe('/api/v1/departments/ven');
    expect(put?.headers.get('If-Match')).toBe('"etag-ven"');
    expect(put?.body).toEqual({ code: 'VEN', name: 'Ventas nacionales' });
  });

  it('says that someone changed the department meanwhile and starts again from what is saved now, and says when it is out of the scope', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      { status: 412, body: { status: 412, code: 'PreconditionFailed' } },
      { status: 403, body: { status: 403, code: 'Forbidden' } },
    ];
    const { sent } = renderStructure(`${STRUCTURE}/areas/ven/editar`, hr, departments(), {
      save: () => answers.shift(),
    });

    await screen.findByLabelText(/^Nombre/);
    await user.click(screen.getByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findByText(
        'Alguien cambió esta área mientras la editabas. Vuelve a cargarla para ver la versión actual.',
      ),
    ).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Volver a cargar' }));
    await waitFor(() => {
      expect(
        sent.filter(
          (request) => request.method === 'GET' && request.path === '/api/v1/departments/ven',
        ),
      ).toHaveLength(2);
    });

    await user.click(await screen.findByRole('button', { name: 'Guardar' }));
    expect(await screen.findByText('Esta área está fuera de tu alcance')).toBeInTheDocument();
  });

  it('RF_ADM_005_moves_a_department_with_all_that_hangs_from_it_and_never_under_itself', async () => {
    const user = userEvent.setup();
    const { sent } = renderStructure(STRUCTURE, hr, departments());

    await user.click(await screen.findByRole('button', { name: 'Mover Ventas' }));
    const panel = screen.getByRole('region', { name: 'Mover Ventas' });
    expect(panel).toHaveTextContent('El cambio aplica desde hoy.');
    const parent = within(panel).getByLabelText('Nueva área de arriba');
    expect(parent).toHaveDisplayValue('Dirección general');
    expect(
      within(parent)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual([
      'Ninguna: queda como área principal',
      'Dirección general',
      'Dirección general › Marketing',
    ]);
    await user.selectOptions(parent, 'Dirección general › Marketing');
    await user.click(within(panel).getByRole('button', { name: 'Mover' }));

    expect(
      await screen.findByText('Se movió el área Ventas con todas las que cuelgan de ella.'),
    ).toBeInTheDocument();
    const [move] = writes(sent);
    expect(move?.path).toBe('/api/v1/departments/ven/move');
    expect(move?.headers.get('If-Match')).toBe('"etag-ven"');
    expect(move?.body).toEqual({ parentId: 'mkt' });
    await waitFor(() => {
      expect(within(itemOf('Marketing')).getByText('Zona norte')).toBeInTheDocument();
    });
  });

  it('moves a department to the root, and shows the refusal of the API on the field', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      {
        status: 400,
        body: {
          status: 400,
          code: 'ValidationFailed',
          errors: { parentId: ['El árbol de áreas admite hasta 10 niveles debajo de una raíz.'] },
        },
      },
    ];
    const { sent } = renderStructure(STRUCTURE, hr, departments(), {
      move: () => answers.shift(),
    });

    await user.click(await screen.findByRole('button', { name: 'Mover Marketing' }));
    const panel = screen.getByRole('region', { name: 'Mover Marketing' });
    await user.click(within(panel).getByRole('button', { name: 'Mover' }));
    expect(
      await within(panel).findByText(
        'El árbol de áreas admite hasta 10 niveles debajo de una raíz.',
      ),
    ).toBeInTheDocument();
    expect(within(panel).getByLabelText('Nueva área de arriba')).toHaveAttribute(
      'aria-invalid',
      'true',
    );

    await user.selectOptions(
      within(panel).getByLabelText('Nueva área de arriba'),
      'Ninguna: queda como área principal',
    );
    await user.click(within(panel).getByRole('button', { name: 'Mover' }));
    expect(
      await screen.findByText('Se movió el área Marketing con todas las que cuelgan de ella.'),
    ).toBeInTheDocument();
    expect(writes(sent).map((request) => request.body)).toEqual([
      { parentId: 'dir' },
      { parentId: null },
    ]);
  });

  it('a move to a parent that became inactive meanwhile reads the tree again, and the next one goes with what the field shows', async () => {
    const user = userEvent.setup();
    const stored = departments();
    const { sent } = renderStructure(STRUCTURE, hr, stored, {
      move: (body) => {
        if (body.parentId !== 'mkt') {
          return undefined;
        }

        const index = stored.findIndex((item) => item.id === 'mkt');
        stored[index] = department('mkt', 'Marketing', 'dir', 'Inactive');
        return { status: 409, body: { status: 409, code: 'ReferenceInactive' } };
      },
    });

    await user.click(await screen.findByRole('button', { name: 'Mover Ventas' }));
    const panel = screen.getByRole('region', { name: 'Mover Ventas' });
    const parent = within(panel).getByLabelText('Nueva área de arriba');
    await user.selectOptions(parent, 'Dirección general › Marketing');
    await user.click(within(panel).getByRole('button', { name: 'Mover' }));

    expect(
      await within(panel).findByText(
        'El área de arriba que elegiste está desactivada: elige otra.',
      ),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(within(parent).getAllByRole('option')).toHaveLength(2);
    });
    expect(parent).toHaveDisplayValue('Ninguna: queda como área principal');

    await user.click(within(panel).getByRole('button', { name: 'Mover' }));
    expect(
      await screen.findByText('Se movió el área Ventas con todas las que cuelgan de ella.'),
    ).toBeInTheDocument();
    expect(writes(sent).map((request) => request.body)).toEqual([
      { parentId: 'mkt' },
      { parentId: null },
    ]);
  });

  it('a move that finds the department changed says so and reads the tree again', async () => {
    const user = userEvent.setup();
    const { sent } = renderStructure(STRUCTURE, hr, departments(), {
      move: () => ({ status: 412, body: { status: 412, code: 'PreconditionFailed' } }),
    });

    await user.click(await screen.findByRole('button', { name: 'Mover Ventas' }));
    await user.click(screen.getByRole('button', { name: 'Mover' }));

    expect(
      await screen.findByText(
        'Alguien cambió esta área mientras la veías. Ya mostramos la versión actual; revísala y vuelve a intentarlo.',
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Mover' })).not.toBeInTheDocument();
    await waitFor(() => {
      expect(
        sent.filter(
          (request) => request.method === 'GET' && request.path === '/api/v1/departments',
        ),
      ).toHaveLength(2);
    });
  });

  it('RF_ADM_005_deactivates_a_department_with_its_etag_and_never_deletes_it', async () => {
    const user = userEvent.setup();
    const { sent } = renderStructure(STRUCTURE, hr, departments());

    await screen.findByRole('list', { name: 'Áreas de la organización' });
    expect(screen.queryByRole('button', { name: /Eliminar|Borrar/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Desactivar Archivo' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Desactivar Zona norte' }));
    const panel = screen.getByRole('region', { name: '¿Desactivar Zona norte?' });
    expect(panel).toHaveTextContent('Un área nunca se elimina');
    await user.click(within(panel).getByRole('button', { name: 'Desactivar' }));

    expect(
      await screen.findByText('Se desactivó el área Zona norte. Conserva su historial.'),
    ).toBeInTheDocument();
    const [post] = writes(sent);
    expect(post?.path).toBe('/api/v1/departments/norte/deactivate');
    expect(post?.headers.get('If-Match')).toBe('"etag-norte"');
    expect(sent.some((request) => request.method === 'DELETE')).toBe(false);
    await waitFor(() => {
      expect(itemOf('Zona norte')).toHaveTextContent('Desactivada');
    });
  });

  it('does not offer to deactivate a department with active ones under it, and says so when the API finds one', async () => {
    const user = userEvent.setup();
    const { sent } = renderStructure(STRUCTURE, hr, departments(), {
      deactivate: () => ({
        status: 409,
        body: { status: 409, code: 'DepartmentHasActiveChildren' },
      }),
    });

    await user.click(await screen.findByRole('button', { name: 'Desactivar Ventas' }));
    let panel = screen.getByRole('region', { name: '¿Desactivar Ventas?' });
    expect(panel).toHaveTextContent(
      'Esta área tiene áreas activas debajo. Muévelas o desactívalas primero.',
    );
    expect(within(panel).queryByRole('button', { name: 'Desactivar' })).not.toBeInTheDocument();
    await user.click(within(panel).getByRole('button', { name: 'Cancelar' }));

    await user.click(screen.getByRole('button', { name: 'Desactivar Marketing' }));
    panel = screen.getByRole('region', { name: '¿Desactivar Marketing?' });
    await user.click(within(panel).getByRole('button', { name: 'Desactivar' }));
    expect(
      await within(panel).findByText(
        'Esta área tiene áreas activas debajo. Muévelas o desactívalas primero.',
      ),
    ).toBeInTheDocument();
    expect(writes(sent)).toHaveLength(1);
  });
});
