import { tokens } from '@jornada/tokens';
import type { GeoJSONSource, Map as MapLibreMap } from 'maplibre-gl';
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
}

const SOURCE = 'jornada-zones';

/** The primary color of the light theme: the base map is the light flavor of Protomaps in both themes (ADR-022). */
const COLOR = tokens.color.primary.light;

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

/** The box that holds every vertex of the zones, as MapLibre takes it, or null without zones. */
export function boundsOf(zones: ShownZone[]): Bounds | null {
  return boundsOfShapes(zones.map((zone) => zone.shape));
}

/**
 * The zones of a work site on the map, to look at (UX-092; BLK-F1-010 part 10g-1): a fill and an outline for each one. It does not edit: the editor
 * is {@link GeofenceEditor}. It is not the only way to read them either: the page lists each zone with its shape in words, the text alternative of the
 * map (WCAG 1.1.1).
 */
export function ZonesMap({ center, zoom = 15, zones, label, className }: ZonesMapProps) {
  const map = useRef<MapLibreMap | null>(null);
  const collection = useMemo(() => collectionOf(zones), [zones]);
  const bounds = useMemo(() => boundsOf(zones), [zones]);
  const latest = useRef({ collection, bounds });
  useEffect(() => {
    latest.current = { collection, bounds };
    const source = map.current?.getSource<GeoJSONSource>(SOURCE);
    void source?.setData(collection);
  }, [collection, bounds]);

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
    if (latest.current.bounds !== null) {
      instance.fitBounds(latest.current.bounds, { padding: 48, maxZoom: 17, duration: 0 });
    }

    map.current = instance;
    return () => {
      map.current = null;
    };
  }, []);

  return (
    <MapView center={center} zoom={zoom} label={label} className={className} onReady={onReady} />
  );
}
