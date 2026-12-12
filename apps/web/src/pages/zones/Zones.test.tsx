import type {
  GeofenceDraft,
  GeofenceSimulation,
  GeofenceSimulationView,
  GeofenceVersionView,
  GeofenceView,
  WorkSiteView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import type * as JornadaMap from '@jornada/map';
import type { DrawnShape, GeofenceEditorProps, ZonesMapProps } from '@jornada/map';
import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { shapeOfVersion } from './zone';

// jsdom has no WebGL: the map and its editor are stand-ins that keep what the pages give them; the rest of @jornada/map (the body of a zone) is real.
const map = vi.hoisted(() => ({
  editor: undefined as GeofenceEditorProps | undefined,
  editorMounts: 0,
  zones: undefined as ZonesMapProps | undefined,
}));

vi.mock('@jornada/map', async (importOriginal) => {
  const actual = await importOriginal<typeof JornadaMap>();
  const { useEffect } = await import('react');
  return {
    ...actual,
    GeofenceEditor: (props: GeofenceEditorProps) => {
      map.editor = props;
      useEffect(() => {
        map.editorMounts += 1;
      }, []);
      return <div data-testid="geofence-editor" />;
    },
    ZonesMap: (props: ZonesMapProps) => {
      map.zones = props;
      return <div aria-label={props.label} role="region" />;
    },
  };
});

/** A session of the tenant with the permissions given, over the whole tenant. */
const tenantSession = (permissions: string[], reauthValidUntil: string | null = null) => ({
  userId: '0190a000-0000-7000-8000-000000000001',
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd', 'mfa'],
  reauthValidUntil,
  roles: ['TenantAdmin'],
  permissions,
  permissionsOverOthers: permissions,
});
const RECENTLY = '2999-01-01T00:00:00Z';
const admin = tenantSession(
  ['Organization.View', 'Organization.Manage', 'Geofence.View', 'Geofence.Manage'],
  RECENTLY,
);
const adminLongAgo = tenantSession(
  ['Organization.View', 'Organization.Manage', 'Geofence.View', 'Geofence.Manage'],
  '2020-01-01T00:00:00Z',
);
const auditor = tenantSession(['Organization.View', 'Geofence.View']);
const deviceAdmin = tenantSession(['Geofence.View']);

const SITE = 'mty';
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

const site = (overrides: Partial<WorkSiteView> = {}): WorkSiteView => ({
  id: SITE,
  code: 'MTY-01',
  name: 'Monterrey Centro',
  kind: 'Office',
  address: {
    street: 'Av. Constitución',
    exteriorNumber: '400',
    interiorNumber: null,
    neighborhood: 'Centro',
    postalCode: '64000',
    municipality: 'Monterrey',
    locality: null,
    stateCode: '19',
  },
  municipalityCode: '19039',
  latitude: '25.686614',
  longitude: '-100.316113',
  timeZone: 'America/Monterrey',
  employerIds: [],
  status: 'Active',
  etag: '"etag-site"',
  ...overrides,
});

const building = (overrides: Partial<GeofenceView> = {}): GeofenceView => ({
  id: 'z1',
  workSiteId: SITE,
  name: 'Edificio',
  status: 'Active',
  currentVersion: {
    id: 'z1-v1',
    shape: 'Circle',
    center: { type: 'Point', coordinates: ['-100.316113', '25.686614'] },
    radiusM: '150',
    polygon: null,
    validFrom: '2026-11-30T18:00:00.000Z',
    validTo: null,
  },
  etag: '"etag-z1"',
  ...overrides,
});

/** RF-ADM-004 CA1: a polygon of eight vertices. */
const OCTAGON: [number, number][] = [
  [-100.3185, 25.6865],
  [-100.318, 25.686],
  [-100.3175, 25.686],
  [-100.317, 25.6865],
  [-100.317, 25.687],
  [-100.3175, 25.6875],
  [-100.318, 25.6875],
  [-100.3185, 25.687],
];
const parking = (overrides: Partial<GeofenceView> = {}): GeofenceView => ({
  id: 'z2',
  workSiteId: SITE,
  name: 'Estacionamiento',
  status: 'Active',
  currentVersion: {
    id: 'z2-v1',
    shape: 'Polygon',
    center: null,
    radiusM: null,
    polygon: { type: 'Polygon', coordinates: [[...OCTAGON, OCTAGON[0] ?? [0, 0]]] },
    validFrom: '2026-12-01T15:30:00.000Z',
    validTo: null,
  },
  etag: '"etag-z2"',
  ...overrides,
});
const oldDock = (): GeofenceView => ({
  id: 'z3',
  workSiteId: SITE,
  name: 'Andén viejo',
  status: 'Inactive',
  currentVersion: null,
  etag: '"etag-z3"',
});

interface Sent {
  method: string;
  path: string;
  search: string;
  body: unknown;
  headers: Headers;
}

interface Reply {
  status: number;
  body?: unknown;
}

/**
 * The app at a path against a fake API of one work site and its zones: GET lists them by `status`, POST and PUT answer with `save` or save the zone as
 * the API would, and the deactivation answers with `deactivate` or deactivates it.
 */
function renderZones(
  path: string,
  session: ReturnType<typeof tenantSession>,
  zones: GeofenceView[],
  options: {
    site?: WorkSiteView;
    save?: (method: string, draft: GeofenceDraft) => Reply | undefined;
    deactivate?: () => Reply | undefined;
    evaluate?: (simulation: GeofenceSimulation) => Reply;
    versions?: Record<string, GeofenceVersionView[]>;
  } = {},
) {
  const sent: Sent[] = [];
  const stored = [...zones];
  const theSite = options.site ?? site();
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : null;
    sent.push({
      method,
      path: parsed.pathname,
      search: parsed.search,
      body,
      headers: new Headers(init.headers),
    });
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

    if (parsed.pathname === `/api/v1/work-sites/${SITE}` && method === 'GET') {
      return reply({ status: 200, body: theSite });
    }

    if (parsed.pathname === `/api/v1/work-sites/${SITE}/geofences` && method === 'GET') {
      const status = parsed.searchParams.get('status');
      return reply({
        status: 200,
        body: {
          items: stored.filter((zone) => status === null || zone.status === status),
          nextCursor: null,
        },
      });
    }

    if (parsed.pathname === '/api/v1/geofences/evaluate' && method === 'POST') {
      return reply(
        options.evaluate?.(body as GeofenceSimulation) ?? { status: 500, body: { status: 500 } },
      );
    }

    const history = /^\/api\/v1\/geofences\/([^/]+)\/versions$/.exec(parsed.pathname)?.[1];
    if (history !== undefined && method === 'GET') {
      const items = options.versions?.[history];
      return items === undefined
        ? reply({ status: 404, body: { status: 404, code: 'NotFound' } })
        : reply({ status: 200, body: { items, nextCursor: null } });
    }

    const deactivated = /^\/api\/v1\/geofences\/([^/]+)\/deactivate$/.exec(parsed.pathname)?.[1];
    if (deactivated !== undefined && method === 'POST') {
      const answer = options.deactivate?.();
      if (answer !== undefined) {
        return reply(answer);
      }

      const index = stored.findIndex((zone) => zone.id === deactivated);
      const done = {
        ...stored[index],
        status: 'Inactive',
        currentVersion: null,
        etag: '"etag-inactive"',
      } as GeofenceView;
      stored[index] = done;
      return reply({ status: 200, body: done });
    }

    const changed = /^\/api\/v1\/geofences\/([^/]+)$/.exec(parsed.pathname)?.[1];
    if (
      (parsed.pathname === `/api/v1/work-sites/${SITE}/geofences` && method === 'POST') ||
      (changed !== undefined && method === 'PUT')
    ) {
      const draft = body as GeofenceDraft;
      const answer = options.save?.(method, draft);
      if (answer !== undefined) {
        return reply(answer);
      }

      const saved: GeofenceView = {
        id: changed ?? 'z-new',
        workSiteId: SITE,
        name: draft.name ?? '',
        status: 'Active',
        currentVersion: {
          id: 'v-new',
          shape: draft.shape ?? '',
          center: draft.center ?? null,
          radiusM: draft.radiusM ?? null,
          polygon: draft.polygon ?? null,
          validFrom: '2026-12-06T12:00:00.000Z',
          validTo: null,
        },
        etag: `"etag-${String(sent.length)}"`,
      };
      const found = stored.findIndex((zone) => zone.id === saved.id);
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
const ZONES = `/configuracion/centros/${SITE}/zonas`;
const circle: DrawnShape = {
  kind: 'circle',
  center: { lon: -100.316113, lat: 25.686614 },
  radiusM: 150,
};

describe('UX-092, the zones of a work site (RF-ADM-004; BLK-F1-010 part 10g-1)', () => {
  beforeEach(() => {
    map.editor = undefined;
    map.editorMounts = 0;
    map.zones = undefined;
    // jsdom lays nothing out: the area of the list measures what a browser would.
    vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
    vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('RF_ADM_004_CA1_lists_the_zones_in_words_and_shows_the_active_ones_on_the_map_of_the_work_site', async () => {
    const user = userEvent.setup();
    const { sent } = renderZones(ZONES, auditor, [building(), parking(), oldDock()]);

    expect(
      await screen.findByRole('heading', { name: 'Zonas para registrar de Monterrey Centro' }),
    ).toBeInTheDocument();
    expect(await screen.findByRole('row', { name: /Edificio/ })).toHaveTextContent(
      /Edificio\s*Círculo de 150 m\s*30\/11\/2026 a las 12:00\s*Activa/,
    );
    expect(screen.getByRole('row', { name: /Estacionamiento/ })).toHaveTextContent(
      /Polígono de 8 vértices\s*01\/12\/2026 a las 09:30/,
    );
    expect(screen.queryByRole('row', { name: /Andén viejo/ })).not.toBeInTheDocument();
    expect(sent.find((request) => request.path.endsWith('/geofences'))?.search).toContain(
      'status=Active',
    );
    // The map frames the active zones; it opens at the work site.
    await waitFor(() => {
      expect(map.zones?.zones.map((zone) => zone.id)).toEqual(['z1', 'z2']);
    });
    expect(map.zones).toMatchObject({
      center: { lon: -100.316113, lat: 25.686614 },
      zoom: 16,
      label: 'Mapa de las zonas activas de Monterrey Centro',
    });
    expect(map.zones?.zones[1]?.shape).toEqual({
      kind: 'polygon',
      ring: OCTAGON.map(([lon, lat]) => ({ lon, lat })),
    });
    // Reading only: no way to add, change, deactivate or simulate; the history is for every reader.
    expect(screen.queryByRole('link', { name: 'Nueva zona' })).not.toBeInTheDocument();
    expect(
      screen.queryByRole('link', { name: 'Cambiar la zona Edificio' }),
    ).not.toBeInTheDocument();
    expect(
      screen.queryByRole('button', { name: 'Desactivar la zona Edificio' }),
    ).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Simular registro aquí' })).not.toBeInTheDocument();
    expect(map.zones?.onPick).toBeUndefined();
    expect(screen.getByRole('link', { name: 'Historial de la zona Edificio' })).toHaveAttribute(
      'href',
      `${ZONES}/z1/historial`,
    );

    await user.click(screen.getByLabelText('Mostrar también las zonas desactivadas'));

    expect(await screen.findByRole('row', { name: /Andén viejo/ })).toHaveTextContent(
      /Sin versión vigente\s*Desactivada/,
    );
    expect(map.zones?.zones.map((zone) => zone.id)).toEqual(['z1', 'z2']);
  });

  it('opens the map on all of Mexico for a work site without a location or zones, and says why', async () => {
    renderZones(ZONES, admin, [], { site: site({ latitude: null, longitude: null }) });

    expect(
      await screen.findByRole('heading', { name: 'Aún no hay zonas en este centro' }),
    ).toBeInTheDocument();
    expect(screen.getByText(/El centro no tiene ubicación/)).toBeInTheDocument();
    expect(map.zones).toMatchObject({ center: { lon: -102.5528, lat: 23.6345 }, zoom: 4 });
    expect(screen.getByRole('link', { name: 'Nueva zona' })).toHaveAttribute(
      'href',
      `${ZONES}/nueva`,
    );
  });

  it('keeps the zones of an inactive work site to read, without a way to add one', async () => {
    renderZones(ZONES, admin, [building()], { site: site({ status: 'Inactive' }) });

    expect(await screen.findByText(/Este centro está desactivado/)).toBeInTheDocument();
    expect(await screen.findByRole('row', { name: /Edificio/ })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Nueva zona' })).not.toBeInTheDocument();
  });

  it('asks for both permissions it reads with: the zones and their work site', async () => {
    renderZones(ZONES, deviceAdmin, [building()]);

    expect(await screen.findByRole('heading', { name: 'Sin acceso' })).toBeInTheDocument();
  });

  it('RF_ADM_004_a_zone_drawn_on_the_map_fills_the_fields_and_is_saved_with_an_idempotency_key', async () => {
    const user = userEvent.setup();
    const { sent, router } = renderZones(`${ZONES}/nueva`, admin, []);

    await user.type(await screen.findByLabelText(/^Nombre/), 'Edificio');
    expect(map.editor).toMatchObject({
      center: { lon: -100.316113, lat: 25.686614 },
      zoom: 16,
      defaultValue: null,
    });
    act(() => {
      map.editor?.onChange(circle);
    });

    expect(screen.getByRole('radio', { name: 'Círculo' })).toBeChecked();
    expect(screen.getByLabelText(/^Latitud del centro/)).toHaveValue('25.686614');
    expect(screen.getByLabelText(/^Longitud del centro/)).toHaveValue('-100.316113');
    expect(screen.getByLabelText(/^Radio en metros \(obligatorio\)/)).toHaveValue(150);
    expect(screen.getByLabelText('Radio en metros, con control deslizante')).toHaveValue('150');

    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByRole('status')).toHaveTextContent('Se agregó la zona Edificio.');
    expect(router.state.location.pathname).toBe(ZONES);
    const [create] = writes(sent);
    expect(create?.path).toBe(`/api/v1/work-sites/${SITE}/geofences`);
    expect(create?.headers.get('Idempotency-Key')).toMatch(UUID);
    expect(create?.body).toEqual({
      name: 'Edificio',
      shape: 'Circle',
      center: { type: 'Point', coordinates: [-100.316113, 25.686614] },
      radiusM: 150,
    });
  });

  it('WCAG_2_5_7_a_polygon_is_written_by_its_vertices_without_the_map_and_shown_on_it', async () => {
    const user = userEvent.setup();
    const { sent } = renderZones(`${ZONES}/nueva`, admin, []);

    await user.type(await screen.findByLabelText(/^Nombre/), 'Estacionamiento');
    await user.click(screen.getByRole('radio', { name: 'Polígono' }));
    // A polygon starts with the rows of its fewest vertices; one more is added.
    expect(screen.getAllByLabelText(/^Latitud del vértice/)).toHaveLength(3);
    await user.click(screen.getByRole('button', { name: 'Agregar vértice' }));
    const square: [number, number][] = [
      [-100.318, 25.686],
      [-100.317, 25.686],
      [-100.317, 25.687],
      [-100.318, 25.687],
    ];
    for (const [index, [lon, lat]] of square.entries()) {
      await user.type(
        screen.getByLabelText(`Latitud del vértice ${String(index + 1)}`),
        String(lat),
      );
      await user.type(
        screen.getByLabelText(`Longitud del vértice ${String(index + 1)}`),
        String(lon),
      );
    }
    const mounts = map.editorMounts;

    await user.click(screen.getByRole('button', { name: 'Ver en el mapa' }));

    // The map opens again with the zone of the fields, framed there.
    expect(map.editorMounts).toBe(mounts + 1);
    expect(map.editor?.defaultValue).toEqual({
      kind: 'polygon',
      ring: square.map(([lon, lat]) => ({ lon, lat })),
    });
    expect(map.editor?.center.lon).toBeCloseTo(-100.3175, 9);
    expect(map.editor?.center.lat).toBeCloseTo(25.6865, 9);

    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    await screen.findByRole('status');
    expect(writes(sent)[0]?.body).toEqual({
      name: 'Estacionamiento',
      shape: 'Polygon',
      polygon: { type: 'Polygon', coordinates: [[...square, square[0]]] },
    });
  });

  it('says what is missing before saving, on each field, and sends nothing', async () => {
    const user = userEvent.setup();
    const { sent } = renderZones(`${ZONES}/nueva`, admin, []);

    await user.click(await screen.findByRole('button', { name: 'Guardar' }));

    const summary = await screen.findByRole('alert');
    expect(within(summary).getByRole('link', { name: /Escribe el nombre/ })).toBeInTheDocument();
    expect(
      within(summary).getByRole('link', { name: /Dibuja la zona en el mapa, o elige su forma/ }),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('radio', { name: 'Círculo' }));
    await user.type(screen.getByLabelText(/^Latitud del centro/), '25.6866141');
    await user.type(screen.getByLabelText(/^Longitud del centro/), '-100.316113');
    await user.type(screen.getByLabelText(/^Radio en metros \(obligatorio\)/), '20');
    await user.click(screen.getByRole('button', { name: 'Ver en el mapa' }));

    expect(await screen.findByLabelText(/^Latitud del centro/)).toHaveAccessibleDescription(
      'Escribe la latitud en grados, de -90 a 90, con hasta seis decimales.',
    );
    expect(screen.getByLabelText(/^Radio en metros \(obligatorio\)/)).toHaveAccessibleDescription(
      /El radio es un número entero de 50 a 2,000 m\./,
    );
    expect(map.editorMounts).toBe(1);
    expect(writes(sent)).toEqual([]);
  });

  it('RF_ADM_004_CA2_a_change_is_a_new_version_sent_with_the_etag_and_says_the_earlier_punches_keep_theirs', async () => {
    const user = userEvent.setup();
    const { sent } = renderZones(`${ZONES}/z1/cambiar`, admin, [building(), parking()]);

    expect(
      await screen.findByRole('heading', { name: 'Cambiar la zona Edificio' }),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/Los registros anteriores conservan la zona con la que se evaluaron/),
    ).toBeInTheDocument();
    // The zone saved before is on the map and in the fields.
    const saved = building().currentVersion;
    expect(saved).not.toBeNull();
    expect(map.editor?.defaultValue).toEqual(saved === null ? null : shapeOfVersion(saved));
    const radius = screen.getByLabelText(/^Radio en metros \(obligatorio\)/);
    expect(radius).toHaveValue(150);

    await user.clear(radius);
    await user.type(radius, '300');
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Se guardaron los cambios de la zona Edificio. Los registros anteriores conservan la zona con la que se evaluaron.',
    );
    const [change] = writes(sent);
    expect(change?.method).toBe('PUT');
    expect(change?.path).toBe('/api/v1/geofences/z1');
    expect(change?.headers.get('If-Match')).toBe('"etag-z1"');
    expect(change?.headers.get('Idempotency-Key')).toBeNull();
    expect(change?.body).toEqual({
      name: 'Edificio',
      shape: 'Circle',
      center: { type: 'Point', coordinates: [-100.316113, 25.686614] },
      radiusM: 300,
    });
  });

  it('places the refusals of the API on their fields: the name taken, a vertex and the whole polygon', async () => {
    const user = userEvent.setup();
    let answer: Reply = {
      status: 409,
      body: { status: 409, code: 'DuplicateGeofenceName', title: 'Duplicado' },
    };
    renderZones(`${ZONES}/z2/cambiar`, admin, [building(), parking()], { save: () => answer });

    await user.click(await screen.findByRole('button', { name: 'Guardar' }));
    await waitFor(() => {
      expect(screen.getByLabelText(/^Nombre/)).toHaveAccessibleDescription(
        /Otra zona activa de este centro ya tiene ese nombre\./,
      );
    });
    expect(screen.getByLabelText(/^Nombre/)).toHaveFocus();

    answer = {
      status: 400,
      body: {
        status: 400,
        code: 'ValidationFailed',
        errors: {
          'polygon.coordinates[0][2]': ['El vértice 3 está fuera de México.'],
          polygon: ['El polígono se cruza a sí mismo.'],
        },
      },
    };
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(await screen.findAllByText('El vértice 3 está fuera de México.')).not.toHaveLength(0);
    expect(screen.getByLabelText('Latitud del vértice 3')).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getAllByText('El polígono se cruza a sí mismo.')).not.toHaveLength(0);
  });

  it('offers to read the zone again when someone else changed it, and to confirm the identity when it expired', async () => {
    const user = userEvent.setup();
    let answer: Reply = { status: 412, body: { status: 412, code: 'ConcurrencyConflict' } };
    renderZones(`${ZONES}/z1/cambiar`, admin, [building()], { save: () => answer });

    await user.click(await screen.findByRole('button', { name: 'Guardar' }));
    expect(
      await screen.findByText(/Alguien cambió esta zona mientras la editabas/),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Volver a cargar' })).toBeInTheDocument();

    answer = { status: 401, body: { status: 401, code: 'ReauthenticationRequired' } };
    await user.click(screen.getByRole('button', { name: 'Guardar' }));

    expect(
      await screen.findByText(/Tu confirmación de identidad venció antes de guardar/),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Guardar' })).not.toBeInTheDocument();
  });

  it('asks to confirm the identity before drawing when the sign-in is not recent', async () => {
    renderZones(`${ZONES}/nueva`, adminLongAgo, []);

    expect(
      await screen.findByRole('button', { name: 'Confirmar mi identidad' }),
    ).toBeInTheDocument();
    expect(screen.getByText(/Guardar o desactivar una zona pide/)).toBeInTheDocument();
    expect(screen.queryByLabelText(/^Nombre/)).not.toBeInTheDocument();
  });

  it('says a zone that is inactive or gone is no longer changed', async () => {
    renderZones(`${ZONES}/z3/cambiar`, admin, [oldDock()]);
    expect(await screen.findByText(/Esta zona está desactivada/)).toBeInTheDocument();
  });

  it('deactivates a zone with its etag and keeps it in the history', async () => {
    const user = userEvent.setup();
    const { sent } = renderZones(ZONES, admin, [building(), parking()]);

    await user.click(await screen.findByRole('button', { name: 'Desactivar la zona Edificio' }));
    const heading = screen.getByRole('heading', { name: '¿Desactivar la zona Edificio?' });
    expect(heading).toHaveFocus();
    await user.click(screen.getByRole('button', { name: 'Desactivar' }));

    expect(await screen.findByRole('status')).toHaveTextContent(
      'Se desactivó la zona Edificio. Los registros anteriores conservan la zona con la que se evaluaron.',
    );
    const [deactivation] = writes(sent);
    expect(deactivation?.path).toBe('/api/v1/geofences/z1/deactivate');
    expect(deactivation?.headers.get('If-Match')).toBe('"etag-z1"');
    await waitFor(() => {
      expect(map.zones?.zones.map((zone) => zone.id)).toEqual(['z2']);
    });
  });

  it('opens the zones of a work site from its row in the list of work sites', async () => {
    vi.stubGlobal('fetch', (url: string) => {
      const parsed = new URL(url, 'https://web.test');
      const body =
        parsed.pathname === '/api/v1/bff/session'
          ? auditor
          : parsed.pathname === '/api/v1/work-sites'
            ? { items: [site()], nextCursor: null }
            : { items: [], nextCursor: null };
      return Promise.resolve(
        new Response(JSON.stringify(body), {
          status: 200,
          headers: { 'content-type': 'application/json' },
        }),
      );
    });
    const router = createMemoryRouter(routes, { initialEntries: ['/configuracion/centros'] });
    render(<App i18n={createI18n()} queryClient={createQueryClient()} router={router} />);

    expect(
      await screen.findByRole('link', { name: 'Zonas para registrar de Monterrey Centro' }),
    ).toHaveAttribute('href', ZONES);
  });
});

/** What POST /geofences/evaluate answers, with the thresholds of 03 §12.3 unless given. */
const simulation = (overrides: Partial<GeofenceSimulationView>): GeofenceSimulationView => ({
  result: 'Inside',
  geofenceId: 'z1',
  geofenceName: 'Edificio',
  versionId: 'z1-v1',
  distanceM: '0',
  at: '2026-12-06T12:00:00.000Z',
  maxAccuracyM: '100',
  marginM: '0',
  ...overrides,
});

/** The two versions of the building: 150 m until 5-dic at noon in Monterrey, then 300 m. */
const buildingVersions: GeofenceVersionView[] = [
  {
    id: 'z1-v2',
    shape: 'Circle',
    center: { type: 'Point', coordinates: ['-100.316113', '25.686614'] },
    radiusM: '300',
    polygon: null,
    validFrom: '2026-12-05T18:00:00.000Z',
    validTo: null,
  },
  {
    id: 'z1-v1',
    shape: 'Circle',
    center: { type: 'Point', coordinates: ['-100.316113', '25.686614'] },
    radiusM: '150',
    polygon: null,
    validFrom: '2026-11-30T18:00:00.000Z',
    validTo: '2026-12-05T18:00:00.000Z',
  },
];

describe('UX-092, simulating a punch and the history of a zone (RF-ADM-004; BLK-F1-010 part 10g-2)', () => {
  beforeEach(() => {
    map.zones = undefined;
    vi.spyOn(Element.prototype, 'clientHeight', 'get').mockReturnValue(480);
    vi.spyOn(Element.prototype, 'clientWidth', 'get').mockReturnValue(900);
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('RF_ADM_004_a_click_on_the_map_simulates_a_punch_there_and_says_inside_or_outside_by_how_much', async () => {
    const user = userEvent.setup();
    const { sent } = renderZones(ZONES, admin, [building()], {
      evaluate: (asked) =>
        Number(asked.lat) > 25.69
          ? { status: 200, body: simulation({ result: 'Outside', distanceM: '250' }) }
          : { status: 200, body: simulation({}) },
    });

    const toggle = await screen.findByRole('button', { name: 'Simular registro aquí' });
    expect(toggle).toHaveAttribute('aria-pressed', 'false');
    expect(map.zones?.onPick).toBeUndefined();
    await user.click(toggle);
    expect(toggle).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('heading', { name: 'Simular un registro' })).toBeInTheDocument();

    act(() => {
      map.zones?.onPick?.({ lon: -100.3161131, lat: 25.6866141 });
    });

    expect(await screen.findByText('Dentro de la zona Edificio.')).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent(
      'Con una precisión máxima de 100 m y un margen de 0 m',
    );
    expect(screen.getByLabelText(/^Latitud/)).toHaveValue('25.686614');
    expect(screen.getByLabelText(/^Longitud/)).toHaveValue('-100.316113');
    const [first] = writes(sent);
    expect(first?.path).toBe('/api/v1/geofences/evaluate');
    expect(first?.body).toEqual({
      workSiteId: SITE,
      lat: 25.686614,
      lon: -100.316113,
      accuracyM: 20,
      at: null,
    });
    // It only calculates: nothing to repeat safely, nothing to confirm.
    expect(first?.headers.get('Idempotency-Key')).toBeNull();
    expect(map.zones?.point).toEqual({ lon: -100.316113, lat: 25.686614 });

    act(() => {
      map.zones?.onPick?.({ lon: -100.316113, lat: 25.6935 });
    });

    expect(
      await screen.findByText('Fuera, a 250 m del borde de la zona Edificio.'),
    ).toBeInTheDocument();
    expect(map.zones?.point).toEqual({ lon: -100.316113, lat: 25.6935 });

    // Closing the simulation takes the point and the picking off the map.
    await user.click(toggle);
    expect(map.zones?.onPick).toBeUndefined();
    expect(map.zones?.point).toBeNull();
  });

  it('RF_ADM_004_a_click_that_cannot_be_simulated_leaves_no_earlier_result_behind', async () => {
    const user = userEvent.setup();
    const { sent } = renderZones(ZONES, admin, [building()], {
      evaluate: () => ({ status: 200, body: simulation({}) }),
    });

    await user.click(await screen.findByRole('button', { name: 'Simular registro aquí' }));
    act(() => {
      map.zones?.onPick?.({ lon: -100.3161131, lat: 25.6866141 });
    });
    expect(await screen.findByText('Dentro de la zona Edificio.')).toBeInTheDocument();
    expect(writes(sent)).toHaveLength(1);

    const accuracy = screen.getByLabelText(/^Precisión en metros/);
    await user.clear(accuracy);
    await user.type(accuracy, '2.5');
    act(() => {
      map.zones?.onPick?.({ lon: -100.316113, lat: 25.6935 });
    });

    // The fields and the point are the new ones; the answer of the earlier point is gone, and nothing is asked.
    await waitFor(() => {
      expect(accuracy).toHaveAccessibleDescription(/La precisión es un número entero/);
    });
    expect(screen.getByLabelText(/^Latitud/)).toHaveValue('25.693500');
    expect(map.zones?.point).toEqual({ lon: -100.316113, lat: 25.6935 });
    expect(screen.getByRole('status')).toBeEmptyDOMElement();
    expect(screen.queryByText('Dentro de la zona Edificio.')).not.toBeInTheDocument();
    expect(writes(sent)).toHaveLength(1);
  });

  it('WCAG_2_5_7_a_point_is_simulated_from_its_written_coordinates_without_the_map', async () => {
    const user = userEvent.setup();
    const answers: Reply[] = [
      {
        status: 400,
        body: {
          status: 400,
          code: 'ValidationFailed',
          errors: { accuracyM: ['La precisión es un número entero de 0 a 100,000 metros.'] },
        },
      },
      { status: 200, body: simulation({ result: 'Indeterminate', distanceM: null }) },
      {
        status: 200,
        body: simulation({
          result: 'Indeterminate',
          geofenceId: null,
          geofenceName: null,
          versionId: null,
          distanceM: null,
        }),
      },
      { status: 200, body: simulation({ result: 'Outside', distanceM: '0' }) },
    ];
    const { sent } = renderZones(ZONES, admin, [building()], {
      evaluate: () => answers.shift() ?? { status: 500 },
    });

    await user.click(await screen.findByRole('button', { name: 'Simular registro aquí' }));
    const latitude = screen.getByLabelText(/^Latitud/);
    const longitude = screen.getByLabelText(/^Longitud/);
    const accuracy = screen.getByLabelText(/^Precisión en metros/);
    expect(accuracy).toHaveValue(20);

    // Checked before asking: nothing is sent.
    await user.clear(accuracy);
    await user.type(accuracy, '2.5');
    await user.click(screen.getByRole('button', { name: 'Simular' }));
    expect(latitude).toHaveAccessibleDescription(/La latitud es un número de -90 a 90/);
    expect(accuracy).toHaveAccessibleDescription(/La precisión es un número entero/);
    expect(writes(sent)).toEqual([]);

    await user.type(latitude, '25.6866');
    await user.type(longitude, '-100.3161');
    await user.clear(accuracy);
    await user.type(accuracy, '150');
    await user.click(screen.getByRole('button', { name: 'Simular' }));

    // A refusal of the API lands on its field.
    await waitFor(() => {
      expect(accuracy).toHaveAccessibleDescription(
        /La precisión es un número entero de 0 a 100,000 metros/,
      );
    });
    expect(writes(sent)[0]?.body).toMatchObject({ lat: 25.6866, lon: -100.3161, accuracyM: 150 });
    expect(map.zones?.point).toEqual({ lon: -100.3161, lat: 25.6866 });

    await user.click(screen.getByRole('button', { name: 'Simular' }));
    expect(
      await screen.findByText(
        'Sin resultado de zona: la precisión de 150 m pasa del máximo de 100 m y la lectura no cabe completa dentro de la zona Edificio.',
      ),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Simular' }));
    expect(
      await screen.findByText(
        'Sin resultado de zona: el centro no tiene una zona vigente en este momento.',
      ),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Simular' }));
    expect(
      await screen.findByText('Fuera, a menos de 10 m del borde de la zona Edificio.'),
    ).toBeInTheDocument();
  });

  it('RF_ADM_004_CA2_the_history_lists_each_version_with_its_moments_in_the_zone_of_the_work_site_and_shows_the_chosen_one', async () => {
    const user = userEvent.setup();
    renderZones(ZONES, auditor, [building()], { versions: { z1: buildingVersions } });

    await user.click(await screen.findByRole('link', { name: 'Historial de la zona Edificio' }));

    expect(
      await screen.findByRole('heading', { name: 'Historial de la zona Edificio' }),
    ).toBeInTheDocument();
    expect(
      screen.getByText(/Un registro conserva la versión con la que se evaluó/),
    ).toBeInTheDocument();
    const current = await screen.findByRole('row', { name: /Círculo de 300 m/ });
    expect(current).toHaveTextContent(/2\s*Círculo de 300 m\s*05\/12\/2026 a las 12:00\s*Vigente/);
    expect(screen.getByRole('row', { name: /Círculo de 150 m/ })).toHaveTextContent(
      /1\s*Círculo de 150 m\s*30\/11\/2026 a las 12:00\s*05\/12\/2026 a las 12:00/,
    );
    await waitFor(() => {
      expect(map.zones?.zones).toEqual([
        {
          id: 'z1-v2',
          shape: { kind: 'circle', center: { lon: -100.316113, lat: 25.686614 }, radiusM: 300 },
        },
      ]);
    });
    expect(map.zones?.label).toBe('Mapa de la versión 2 de la zona Edificio');
    expect(screen.getByRole('button', { name: 'Ver la versión 2 en el mapa' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );

    await user.click(screen.getByRole('button', { name: 'Ver la versión 1 en el mapa' }));

    expect(map.zones?.zones[0]?.shape).toMatchObject({ radiusM: 150 });
    expect(map.zones?.label).toBe('Mapa de la versión 1 de la zona Edificio');
    expect(screen.getByRole('button', { name: 'Ver la versión 1 en el mapa' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    expect(
      screen.getByRole('link', { name: 'Volver a las zonas de Monterrey Centro' }),
    ).toHaveAttribute('href', ZONES);
  });

  it('says a zone that is not of this work site has no history here, and never reads it', async () => {
    const { sent } = renderZones(`${ZONES}/z9/historial`, auditor, [building()], {
      versions: { z9: buildingVersions },
    });

    expect(await screen.findByText('Esta zona ya no existe en este centro.')).toBeInTheDocument();
    expect(sent.some((request) => request.path.endsWith('/versions'))).toBe(false);
  });

  it('keeps the history of a deactivated zone, every version closed', async () => {
    const closed: GeofenceVersionView[] = [
      { ...buildingVersions[1], validTo: '2026-12-02T00:00:00.000Z' } as GeofenceVersionView,
    ];
    renderZones(`${ZONES}/z3/historial`, auditor, [oldDock()], { versions: { z3: closed } });

    expect(
      await screen.findByRole('heading', { name: 'Historial de la zona Andén viejo' }),
    ).toBeInTheDocument();
    expect(await screen.findByRole('row', { name: /Círculo de 150 m/ })).toHaveTextContent(
      /30\/11\/2026 a las 12:00\s*01\/12\/2026 a las 18:00/,
    );
    expect(screen.queryByText('Vigente')).not.toBeInTheDocument();
  });
});
