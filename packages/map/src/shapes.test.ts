import { describe, expect, it } from 'vitest';
import {
  CIRCLE_STEPS,
  destination,
  distanceM,
  draftOfShape,
  drawingOfShape,
  roundCoordinate,
  shapeOfDrawing,
  type Drawing,
  type DrawnShape,
} from './shapes';

const monterrey = { lon: -100.3161, lat: 25.6866 };

const polygonDrawing = (
  ring: [number, number][],
  mode: string,
  properties: Record<string, unknown> = {},
): Drawing => ({
  type: 'Feature',
  geometry: { type: 'Polygon', coordinates: [ring] },
  properties: { mode, ...properties },
});

describe('the shapes of the editor of geofences (07 GeofenceDraft, BLK-F1-010 part 10f-2)', () => {
  it('rounds a coordinate to the six decimals the API keeps', () => {
    expect(roundCoordinate(-100.31612349)).toBe(-100.316123);
    expect(roundCoordinate(25.6866665)).toBe(25.686667);
  });

  it('measures on the sphere: a degree of latitude is about 111.2 km, and a point is at the distance and the bearing it was put', () => {
    expect(distanceM({ lon: 0, lat: 0 }, { lon: 0, lat: 1 })).toBeCloseTo(111_195, 0);
    expect(distanceM(monterrey, monterrey)).toBe(0);
    for (const bearing of [0, 45, 90, 180, 270]) {
      expect(distanceM(monterrey, destination(monterrey, 1500, bearing))).toBeCloseTo(1500, 6);
    }
  });

  it.each([50, 150, 2000])(
    'takes back a circle of %i m drawn as Terra Draw draws it: the same center and radius',
    (radiusM) => {
      const circle: DrawnShape = { kind: 'circle', center: monterrey, radiusM };

      const drawing = drawingOfShape(circle);

      expect(drawing.properties).toEqual({ mode: 'circle', radiusKilometers: radiusM / 1000 });
      const ring = drawing.geometry.coordinates[0] ?? [];
      expect(ring).toHaveLength(CIRCLE_STEPS + 1);
      expect(ring.at(-1)).toEqual(ring[0]);
      // Terra Draw refuses positions with more than nine decimals.
      expect(
        ring.flat().every((value) => Math.abs(value * 1e9 - Math.round(value * 1e9)) < 1e-6),
      ).toBe(true);
      expect(shapeOfDrawing(drawing)).toEqual(circle);
    },
  );

  it('follows a circle resized in the select mode: the radius is the mean distance to its vertices, in whole meters', () => {
    const resized = drawingOfShape({ kind: 'circle', center: monterrey, radiusM: 300 });
    // Terra Draw keeps the radius it was drawn with in the properties; the vertices say where the circle is now.
    resized.properties = { mode: 'circle', radiusKilometers: 0.15 };

    expect(shapeOfDrawing(resized)).toEqual({ kind: 'circle', center: monterrey, radiusM: 300 });
  });

  it('takes a polygon with six decimals, without its closing vertex and without two equal neighbors after rounding', () => {
    const drawing = polygonDrawing(
      [
        [-100.3161004, 25.6866001],
        [-100.3150001, 25.6866002],
        [-100.3150004, 25.6866004], // the same vertex as the one before, with six decimals
        [-100.3150002, 25.6875],
        [-100.3161, 25.6875],
        [-100.3161004, 25.6866001],
      ],
      'polygon',
    );

    expect(shapeOfDrawing(drawing)).toEqual({
      kind: 'polygon',
      ring: [
        { lon: -100.3161, lat: 25.6866 },
        { lon: -100.315, lat: 25.6866 },
        { lon: -100.315, lat: 25.6875 },
        { lon: -100.3161, lat: 25.6875 },
      ],
    });
  });

  it('drops a last vertex that, rounded, is the first one again', () => {
    const drawing = polygonDrawing(
      [
        [-100.3161, 25.6866],
        [-100.315, 25.6866],
        [-100.315, 25.6875],
        [-100.3161001, 25.6866001],
        [-100.3161, 25.6866],
      ],
      'polygon',
    );

    expect(shapeOfDrawing(drawing)).toEqual({
      kind: 'polygon',
      ring: [
        { lon: -100.3161, lat: 25.6866 },
        { lon: -100.315, lat: 25.6866 },
        { lon: -100.315, lat: 25.6875 },
      ],
    });
  });

  it.each([
    ['nothing', undefined],
    [
      'a point',
      {
        type: 'Feature',
        geometry: { type: 'Point', coordinates: [-100.3, 25.6] },
        properties: { mode: 'point' },
      },
    ],
    [
      'a polygon of another mode',
      polygonDrawing(
        [
          [0, 0],
          [1, 0],
          [1, 1],
          [0, 0],
        ],
        'rectangle',
      ),
    ],
    [
      'a polygon of two vertices',
      polygonDrawing(
        [
          [0, 0],
          [1, 0],
          [0, 0],
        ],
        'polygon',
      ),
    ],
    [
      'a polygon with a position that is not a number',
      polygonDrawing(
        [
          [0, 0],
          [1, Number.NaN],
          [1, 1],
          [0, 0],
        ],
        'polygon',
      ),
    ],
    [
      'a polygon without its ring',
      {
        type: 'Feature',
        geometry: { type: 'Polygon', coordinates: [] },
        properties: { mode: 'polygon' },
      },
    ],
  ] as [string, Drawing | undefined][])('is no zone for %s', (_, drawing) => {
    expect(shapeOfDrawing(drawing)).toBeNull();
  });

  it('draws a saved polygon back closed, as GeoJSON writes it', () => {
    const drawing = drawingOfShape({
      kind: 'polygon',
      ring: [
        { lon: -100.3161, lat: 25.6866 },
        { lon: -100.315, lat: 25.6866 },
        { lon: -100.315, lat: 25.6875 },
      ],
    });

    expect(drawing).toEqual({
      type: 'Feature',
      geometry: {
        type: 'Polygon',
        coordinates: [
          [
            [-100.3161, 25.6866],
            [-100.315, 25.6866],
            [-100.315, 25.6875],
            [-100.3161, 25.6866],
          ],
        ],
      },
      properties: { mode: 'polygon' },
    });
  });

  it('writes the body of the API: longitude first, a circle by its center and radius, a polygon with its ring closed', () => {
    expect(draftOfShape('Edificio', { kind: 'circle', center: monterrey, radiusM: 150 })).toEqual({
      name: 'Edificio',
      shape: 'Circle',
      center: { type: 'Point', coordinates: [-100.3161, 25.6866] },
      radiusM: 150,
    });
    expect(
      draftOfShape('Patio', {
        kind: 'polygon',
        ring: [
          { lon: -100.3161, lat: 25.6866 },
          { lon: -100.315, lat: 25.6866 },
          { lon: -100.315, lat: 25.6875 },
        ],
      }),
    ).toEqual({
      name: 'Patio',
      shape: 'Polygon',
      polygon: {
        type: 'Polygon',
        coordinates: [
          [
            [-100.3161, 25.6866],
            [-100.315, 25.6866],
            [-100.315, 25.6875],
            [-100.3161, 25.6866],
          ],
        ],
      },
    });
  });
});
