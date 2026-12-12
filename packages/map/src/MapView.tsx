import 'maplibre-gl/dist/maplibre-gl.css';
import { AttributionControl, Map as MapLibreMap, NavigationControl } from 'maplibre-gl';
import { useEffect, useRef } from 'react';
import { useTranslation } from 'react-i18next';
import { ensureMapRuntime } from './runtime';
import type { LngLat } from './shapes';
import { BASEMAP_ATTRIBUTION, basemapStyle } from './style';

export interface MapViewProps {
  /** Where the map opens. */
  center: LngLat;
  /** The zoom where it opens (0 the world, 15 a block). */
  zoom: number;
  /** The accessible name of the region of the map; "Mapa" when there is none. */
  label?: string;
  className?: string;
  /** Called once, when the style is loaded, with the map; what it returns runs when the map goes away. */
  onReady?: (map: MapLibreMap) => (() => void) | undefined;
}

/**
 * A map of MapLibre GL JS over the base map that the API serves (ADR-022, D45): every request goes to the own origin, so no provider sees the zone. The
 * attribution of OpenStreetMap is always visible (ODbL), with or without the archive. The map is created once: `center` and `zoom` are where it opens, not where it stays. Without
 * the archive (an environment where operation has not published it: 404 `BasemapUnavailable`) the map has no streets, and what is drawn on it still
 * works.
 */
export function MapView({ center, zoom, label, className, onReady }: MapViewProps) {
  const { t, i18n } = useTranslation();
  const container = useRef<HTMLDivElement>(null);
  const start = useRef({ center, zoom, onReady, language: i18n.language });
  const controls = {
    'Map.Title': t(($) => $.map.controls.title),
    'NavigationControl.ZoomIn': t(($) => $.map.controls.zoomIn),
    'NavigationControl.ZoomOut': t(($) => $.map.controls.zoomOut),
    'NavigationControl.ResetBearing': t(($) => $.map.controls.resetBearing),
    'AttributionControl.ToggleAttribution': t(($) => $.map.controls.attribution),
    'Popup.Close': t(($) => $.map.controls.close),
    'Marker.Title': t(($) => $.map.controls.marker),
  };
  const locale = useRef(controls);

  useEffect(() => {
    const element = container.current;
    if (element === null) {
      return;
    }

    ensureMapRuntime();
    const opening = start.current;
    const map = new MapLibreMap({
      container: element,
      style: basemapStyle(window.location.origin, opening.language),
      center: [opening.center.lon, opening.center.lat],
      zoom: opening.zoom,
      attributionControl: false,
      locale: locale.current,
    });
    map.addControl(new NavigationControl({ showCompass: false }), 'top-right');
    // The credit goes in the control itself, not only in the source: MapLibre takes the attribution of a vector source from its TileJSON, so without
    // the archive (404 `BasemapUnavailable`) the credit would not show (TST-097: "la atribución ODbL es visible"). The source repeats it, once.
    map.addControl(
      new AttributionControl({ compact: false, customAttribution: BASEMAP_ATTRIBUTION }),
      'bottom-right',
    );

    let release: (() => void) | undefined;
    map.once('load', () => {
      release = opening.onReady?.(map);
    });

    return () => {
      release?.();
      map.remove();
    };
  }, []);

  return (
    <div
      ref={container}
      role="region"
      aria-label={label ?? t(($) => $.map.label)}
      className={className}
    />
  );
}
