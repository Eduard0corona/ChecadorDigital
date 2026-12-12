import { tokens } from '@jornada/tokens';
import type { GeoJSONSource, Map as MapLibreMap, MapMouseEvent } from 'maplibre-gl';
import { useCallback, useEffect, useMemo, useRef } from 'react';
import { MapView } from './MapView';
import {
  boundsOfShapes,
  drawingOfShape,
  type Bounds,
  type DrawnShape,
  type LngLat,
} from './shapes';

/** A zone to show: its id and its shape. */
export interface ShownZone {
  id: string;
  shape: DrawnShape;
}

export interface ZonesMapProps {
  /** Where the map opens when there is no zone to show: the work site. */
  center: LngLat;
  /** The zoom where it opens when there is no zone to show; 15 by default, a few streets. */
  zoom?: number;
  /** The zones, shown over the base map; the map frames them when it opens. */
  zones: ShownZone[];
  /** The accessible name of the region of the map. */
  label?: string;
  className?: string;
  /**
   * Called with the point where the person clicks, when given: "Simular registro aquí" (UX-092; BLK-F1-010 part 10g-2). Without it a click does
   * nothing. Clicking needs a pointer, so the page that asks for a point also takes it written (WCAG 2.5.7).
   */
  onPick?: (point: LngLat) => void;
  /** A point shown over the zones, such as the one of a simulation; none when null or absent. */
  point?: LngLat | null;
}

const SOURCE = 'jornada-zones';
const POINT = 'jornada-point';

/** The primary color of the light theme: the base map is the light flavor of Protomaps in both themes (ADR-022). */
const COLOR = tokens.color.primary.light;

/** The point, dark over the light base map with a white ring, so it reads over a zone and outside of it. */
const POINT_COLOR = tokens.color.secondary.light;
const POINT_RING = tokens.color.surface.light;

/** The zones as GeoJSON: a circle becomes its polygon of vertices, as the editor draws it. */
function collectionOf(zones: ShownZone[]) {
  return {
    type: 'FeatureCollection' as const,
    features: zones.map((zone) => ({
      ...drawingOfShape(zone.shape),
      id: zone.id,
      properties: { id: zone.id },
    })),
  };
}

/** The point as GeoJSON, or an empty collection without one. */
function pointCollectionOf(point: LngLat | null) {
  return {
    type: 'FeatureCollection' as const,
    features:
      point === null
        ? []
        : [
            {
              type: 'Feature' as const,
              properties: {},
              geometry: { type: 'Point' as const, coordinates: [point.lon, point.lat] },
            },
          ],
  };
}

/** The box that holds every vertex of the zones, as MapLibre takes it, or null without zones. */
export function boundsOf(zones: ShownZone[]): Bounds | null {
  return boundsOfShapes(zones.map((zone) => zone.shape));
}

/**
 * The zones of a work site on the map, to look at (UX-092; BLK-F1-010 part 10g-1): a fill and an outline for each one, framed when they move, and a
 * point over them when given, such as the one of a simulation (10g-2), which a click picks when the page asks for one. It does not edit: the editor
 * is {@link GeofenceEditor}. It is not the only way to read them either: the page lists each zone with its shape in words, the text alternative of the
 * map (WCAG 1.1.1).
 */
export function ZonesMap({
  center,
  zoom = 15,
  zones,
  label,
  className,
  onPick,
  point = null,
}: ZonesMapProps) {
  const map = useRef<MapLibreMap | null>(null);
  const collection = useMemo(() => collectionOf(zones), [zones]);
  const bounds = useMemo(() => boundsOf(zones), [zones]);
  const pointCollection = useMemo(() => pointCollectionOf(point), [point]);
  // What the map shows, read when it gets ready; the box it framed last, so it frames again only when the zones move (another version, a zone more).
  const latest = useRef({ collection, bounds, pointCollection, onPick });
  const framed = useRef<string | null>(null);
  useEffect(() => {
    latest.current = { collection, bounds, pointCollection, onPick };
  });
  useEffect(() => {
    const instance = map.current;
    if (instance === null) {
      return;
    }

    void instance.getSource<GeoJSONSource>(SOURCE)?.setData(collection);
    const box = JSON.stringify(bounds);
    if (bounds !== null && box !== framed.current) {
      framed.current = box;
      instance.fitBounds(bounds, { padding: 48, maxZoom: 17, duration: 0 });
    }
  }, [collection, bounds]);
  useEffect(() => {
    void map.current?.getSource<GeoJSONSource>(POINT)?.setData(pointCollection);
  }, [pointCollection]);
  const pickable = onPick !== undefined;
  useEffect(() => {
    const canvas = map.current?.getCanvas();
    if (canvas !== undefined) {
      canvas.style.cursor = pickable ? 'crosshair' : '';
    }
  }, [pickable]);

  const onReady = useCallback((instance: MapLibreMap) => {
    instance.addSource(SOURCE, { type: 'geojson', data: latest.current.collection as never });
    instance.addLayer({
      id: `${SOURCE}-fill`,
      type: 'fill',
      source: SOURCE,
      paint: { 'fill-color': COLOR, 'fill-opacity': 0.15 },
    });
    instance.addLayer({
      id: `${SOURCE}-line`,
      type: 'line',
      source: SOURCE,
      paint: { 'line-color': COLOR, 'line-width': 2 },
    });
    instance.addSource(POINT, {
      type: 'geojson',
      data: latest.current.pointCollection as never,
    });
    instance.addLayer({
      id: POINT,
      type: 'circle',
      source: POINT,
      paint: {
        'circle-radius': 7,
        'circle-color': POINT_COLOR,
        'circle-stroke-color': POINT_RING,
        'circle-stroke-width': 2,
      },
    });
    if (latest.current.bounds !== null) {
      framed.current = JSON.stringify(latest.current.bounds);
      instance.fitBounds(latest.current.bounds, { padding: 48, maxZoom: 17, duration: 0 });
    }

    instance.getCanvas().style.cursor = latest.current.onPick === undefined ? '' : 'crosshair';
    // A click on a copy of the world past the antimeridian gives a longitude past ±180: wrapped, it is the point the person sees.
    const pick = (event: MapMouseEvent) => {
      const { lng, lat } = event.lngLat.wrap();
      latest.current.onPick?.({ lon: lng, lat });
    };
    instance.on('click', pick);
    map.current = instance;
    return () => {
      instance.off('click', pick);
      map.current = null;
    };
  }, []);

  return (
    <MapView center={center} zoom={zoom} label={label} className={className} onReady={onReady} />
  );
}
