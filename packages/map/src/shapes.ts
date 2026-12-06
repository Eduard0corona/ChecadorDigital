/** A point in degrees, as the API writes it: longitude and latitude (WGS 84). */
export interface LngLat {
  lon: number;
  lat: number;
}

/**
 * A zone drawn on the map, in the terms of the API (07 `GeofenceDraft`, BLK-F1-010 part 10b-1): a circle with its center and its radius in whole meters,
 * or a polygon by its vertices, without repeating the first one at the end. The API validates it (50 to 2,000 m, up to 50 vertices, inside Mexico,
 * six decimals): the editor never decides what a valid zone is.
 */
export type DrawnShape =
  { kind: 'circle'; center: LngLat; radiusM: number } | { kind: 'polygon'; ring: LngLat[] };

/** The body of a zone for `POST /work-sites/{id}/geofences` and `PUT /geofences/{id}` (07). */
export type GeofenceDraftBody =
  | {
      name: string;
      shape: 'Circle';
      center: { type: 'Point'; coordinates: [number, number] };
      radiusM: number;
    }
  | {
      name: string;
      shape: 'Polygon';
      polygon: { type: 'Polygon'; coordinates: [number, number][][] };
    };

/** A drawing of Terra Draw as GeoJSON: what it keeps of each zone (the mode that drew it and, for a circle, its radius). */
export interface Drawing {
  type: 'Feature';
  geometry: { type: string; coordinates: unknown };
  properties: Record<string, unknown>;
}

/** A polygon of GeoJSON drawn by a mode of Terra Draw. */
export interface PolygonDrawing extends Drawing {
  geometry: { type: 'Polygon'; coordinates: [number, number][][] };
  properties: { mode: 'circle'; radiusKilometers: number } | { mode: 'polygon' };
}

/** The mean radius of the Earth (IUGG), the one of the circles of Terra Draw in the projection `globe`. */
const EARTH_RADIUS_M = 6_371_008.8;

/** Six decimals: about 11 cm, the precision the API keeps (`decimal(9,6)`). */
export const COORDINATE_DECIMALS = 6;

/** The vertices of a circle drawn back on the map. */
export const CIRCLE_STEPS = 64;

const degrees = (radians: number) => (radians * 180) / Math.PI;
const radians = (degrees: number) => (degrees * Math.PI) / 180;

/** A coordinate with the six decimals of the API. */
export function roundCoordinate(value: number): number {
  const factor = 10 ** COORDINATE_DECIMALS;
  return Math.round(value * factor) / factor;
}

/** The great-circle distance in meters between two points, on the sphere of the circles of the editor. */
export function distanceM(from: LngLat, to: LngLat): number {
  const dLat = radians(to.lat - from.lat);
  const dLon = radians(to.lon - from.lon);
  const a =
    Math.sin(dLat / 2) ** 2 +
    Math.cos(radians(from.lat)) * Math.cos(radians(to.lat)) * Math.sin(dLon / 2) ** 2;
  return 2 * EARTH_RADIUS_M * Math.asin(Math.min(1, Math.sqrt(a)));
}

/** The point at a distance and a bearing (degrees from north) of another, on the same sphere. */
export function destination(from: LngLat, distance: number, bearing: number): LngLat {
  const angular = distance / EARTH_RADIUS_M;
  const lat1 = radians(from.lat);
  const lon1 = radians(from.lon);
  const theta = radians(bearing);
  const lat2 = Math.asin(
    Math.sin(lat1) * Math.cos(angular) + Math.cos(lat1) * Math.sin(angular) * Math.cos(theta),
  );
  const lon2 =
    lon1 +
    Math.atan2(
      Math.sin(theta) * Math.sin(angular) * Math.cos(lat1),
      Math.cos(angular) - Math.sin(lat1) * Math.sin(lat2),
    );
  return { lon: degrees(lon2), lat: degrees(lat2) };
}

/**
 * The center of points on a small circle of the sphere: the mean of their unit vectors, back on the sphere. Terra Draw draws a circle in the projection
 * `globe` with its vertices at the same great-circle distance and at evenly spaced bearings, so they lie on a plane perpendicular to the axis of the
 * center and their mean is on that axis. (The mean of the degrees is not: at 2 km and the latitude of Monterrey it is some 15 cm to the south.)
 */
function sphericalCentroid(points: LngLat[]): LngLat {
  let x = 0;
  let y = 0;
  let z = 0;
  for (const point of points) {
    const lat = radians(point.lat);
    const lon = radians(point.lon);
    x += Math.cos(lat) * Math.cos(lon);
    y += Math.cos(lat) * Math.sin(lon);
    z += Math.sin(lat);
  }

  return { lon: degrees(Math.atan2(y, x)), lat: degrees(Math.atan2(z, Math.hypot(x, y))) };
}

/** The open ring of a polygon of GeoJSON (its positions without the last one, which repeats the first), or null when it is not one. */
function openRing(coordinates: unknown): LngLat[] | null {
  const ring: unknown = Array.isArray(coordinates) ? coordinates[0] : undefined;
  if (!Array.isArray(ring)) {
    return null;
  }

  const points = ring.map((position: unknown) =>
    Array.isArray(position) && typeof position[0] === 'number' && typeof position[1] === 'number'
      ? { lon: position[0], lat: position[1] }
      : null,
  );
  if (
    points.some(
      (point) => point === null || !Number.isFinite(point.lon) || !Number.isFinite(point.lat),
    )
  ) {
    return null;
  }

  const valid = points as LngLat[];
  const first = valid[0];
  const last = valid.at(-1);
  return valid.length > 1 && first?.lon === last?.lon && first?.lat === last?.lat
    ? valid.slice(0, -1)
    : valid;
}

/**
 * The zone of a drawing of Terra Draw, or null when it is not a circle or a polygon.
 *
 * - **Circle:** Terra Draw keeps its polygon of vertices, not its center. The center is the one of its vertices on the sphere
 *   ({@link sphericalCentroid}) and the radius, the mean distance to them in whole meters, which also follows a circle resized in the select mode.
 * - **Polygon:** its vertices with six decimals, without the closing one and without two equal neighbors after rounding.
 */
export function shapeOfDrawing(feature: Drawing | undefined): DrawnShape | null {
  if (feature?.geometry.type !== 'Polygon') {
    return null;
  }

  const ring = openRing(feature.geometry.coordinates);
  if (ring === null || ring.length < 3) {
    return null;
  }

  if (feature.properties.mode === 'circle') {
    const center = sphericalCentroid(ring);
    const radius = ring.reduce((sum, point) => sum + distanceM(center, point), 0) / ring.length;
    return {
      kind: 'circle',
      center: { lon: roundCoordinate(center.lon), lat: roundCoordinate(center.lat) },
      radiusM: Math.round(radius),
    };
  }

  if (feature.properties.mode === 'polygon') {
    const rounded = ring.map((point) => ({
      lon: roundCoordinate(point.lon),
      lat: roundCoordinate(point.lat),
    }));
    const vertices = rounded.filter((point, index) => {
      const previous = rounded[(index + rounded.length - 1) % rounded.length];
      return index === 0 ? true : point.lon !== previous?.lon || point.lat !== previous.lat;
    });
    const last = vertices.at(-1);
    const first = vertices[0];
    const open =
      vertices.length > 1 && last?.lon === first?.lon && last?.lat === first?.lat
        ? vertices.slice(0, -1)
        : vertices;
    return { kind: 'polygon', ring: open };
  }

  return null;
}

/**
 * A zone as a drawing of Terra Draw, to show or edit a zone saved before: a circle becomes its polygon of {@link CIRCLE_STEPS} vertices with its radius,
 * as Terra Draw draws one in the projection `globe`; a polygon, its closed ring.
 */
export function drawingOfShape(shape: DrawnShape): PolygonDrawing {
  if (shape.kind === 'circle') {
    const ring = Array.from({ length: CIRCLE_STEPS }, (_, step) =>
      destination(shape.center, shape.radiusM, (360 * step) / CIRCLE_STEPS),
    );
    const positions = ring.map(({ lon, lat }): [number, number] => [round9(lon), round9(lat)]);
    return {
      type: 'Feature',
      geometry: { type: 'Polygon', coordinates: [[...positions, positions[0] ?? [0, 0]]] },
      properties: { mode: 'circle', radiusKilometers: shape.radiusM / 1000 },
    };
  }

  const positions = shape.ring.map(({ lon, lat }): [number, number] => [lon, lat]);
  return {
    type: 'Feature',
    geometry: { type: 'Polygon', coordinates: [[...positions, positions[0] ?? [0, 0]]] },
    properties: { mode: 'polygon' },
  };
}

/** A box of the map as MapLibre takes it: the south-west corner and the north-east corner, longitude first. */
export type Bounds = [[number, number], [number, number]];

/** The box that holds every vertex of the shapes as they are drawn (a circle by its polygon), or null without shapes. */
export function boundsOfShapes(shapes: readonly DrawnShape[]): Bounds | null {
  const positions = shapes.flatMap((shape) => drawingOfShape(shape).geometry.coordinates[0] ?? []);
  if (positions.length === 0) {
    return null;
  }

  const lons = positions.map(([lon]) => lon);
  const lats = positions.map(([, lat]) => lat);
  return [
    [Math.min(...lons), Math.min(...lats)],
    [Math.max(...lons), Math.max(...lats)],
  ];
}

/** Terra Draw refuses positions with more than nine decimals. */
function round9(value: number): number {
  return Math.round(value * 1e9) / 1e9;
}

/** The body of a zone for the API (07 `GeofenceDraft`): GeoJSON positions are longitude first, and a polygon closes its ring. */
export function draftOfShape(name: string, shape: DrawnShape): GeofenceDraftBody {
  if (shape.kind === 'circle') {
    return {
      name,
      shape: 'Circle',
      center: { type: 'Point', coordinates: [shape.center.lon, shape.center.lat] },
      radiusM: shape.radiusM,
    };
  }

  const positions = shape.ring.map(({ lon, lat }): [number, number] => [lon, lat]);
  const first = positions[0];
  return {
    name,
    shape: 'Polygon',
    polygon: { type: 'Polygon', coordinates: [first ? [...positions, first] : positions] },
  };
}
