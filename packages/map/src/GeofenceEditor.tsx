import { Button } from '@jornada/ui-web';
import type { Map as MapLibreMap } from 'maplibre-gl';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  TerraDraw,
  TerraDrawCircleMode,
  TerraDrawPolygonMode,
  TerraDrawSelectMode,
  type GeoJSONStoreFeatures,
} from 'terra-draw';
import { TerraDrawMapLibreGLAdapter } from 'terra-draw-maplibre-gl-adapter';
import { MapView } from './MapView';
import {
  boundsOfShapes,
  CIRCLE_STEPS,
  drawingOfShape,
  shapeOfDrawing,
  type DrawnShape,
  type LngLat,
} from './shapes';

/** What the person is doing on the map: drawing a circle, drawing a polygon, moving or adjusting the zone, or nothing yet. */
export type GeofenceTool = 'circle' | 'polygon' | 'edit' | 'none';

export interface GeofenceEditorProps {
  /** Where the map opens: the work site, or the zone saved before. */
  center: LngLat;
  /** The zoom where it opens; 16 by default, a few blocks. */
  zoom?: number;
  /** The zone saved before, shown ready to move or adjust and framed on the map; none to draw a new one. Change the `key` of the editor to start again with another. */
  defaultValue?: DrawnShape | null;
  /** Called with the zone each time a drawing or an adjustment finishes, and with null when the zone is cleared. */
  onChange: (shape: DrawnShape | null) => void;
  className?: string;
}

/** The selection mode moves the whole zone; a polygon also moves, adds and deletes its vertices, and a circle changes its radius from its edge. */
const SELECT_FLAGS = {
  circle: { feature: { draggable: true, coordinates: { resizable: 'center-fixed' as const } } },
  polygon: {
    feature: {
      draggable: true,
      coordinates: { draggable: true, midpoints: true, deletable: true },
    },
  },
};

/**
 * The keys of the selection mode. Supr would remove the selected zone from the map without the form knowing, which would then save a zone the map
 * no longer shows, so it is off: the zone is cleared with "Borrar la zona", which reports it. Escape still deselects; no zone rotates or scales.
 */
const SELECT_KEYS = { deselect: 'Escape', delete: null, rotate: null, scale: null };

const DEFAULT_ZOOM = 16;

/**
 * The editor of one geofence on the map (UX-092, RF-ADM-004; BLK-F1-010 part 10f-2), with Terra Draw over MapLibre: a circle or a polygon at a time.
 * It never decides whether the zone is valid (50 to 2,000 m, up to 50 vertices, inside Mexico): it reports what is drawn, and the API answers. Drawing
 * needs a pointer; the alternative editor without a map, by coordinates and radius, is the one of the form (UX-092, WCAG 2.5.7).
 */
export function GeofenceEditor({
  center,
  zoom = DEFAULT_ZOOM,
  defaultValue = null,
  onChange,
  className,
}: GeofenceEditorProps) {
  const { t } = useTranslation();
  const draw = useRef<TerraDraw | null>(null);
  const report = useRef(onChange);
  useEffect(() => {
    report.current = onChange;
  });
  const initial = useRef(defaultValue);
  const [tool, setTool] = useState<GeofenceTool>(defaultValue === null ? 'none' : 'edit');
  const [hasZone, setHasZone] = useState(defaultValue !== null);
  const [ready, setReady] = useState(false);

  const onReady = useCallback((map: MapLibreMap) => {
    const instance = new TerraDraw({
      adapter: new TerraDrawMapLibreGLAdapter({ map }),
      modes: [
        // The circles of the API are on the sphere: `globe` draws the radius in meters on the ground, not in pixels of the projection.
        new TerraDrawCircleMode({ projection: 'globe', segments: CIRCLE_STEPS }),
        new TerraDrawPolygonMode(),
        new TerraDrawSelectMode({ flags: SELECT_FLAGS, keyEvents: SELECT_KEYS }),
      ],
    });
    instance.start();

    instance.on('finish', (id, context) => {
      const shape = shapeOfDrawing(instance.getSnapshotFeature(id));
      if (shape === null) {
        return;
      }

      report.current(shape);
      setHasZone(true);
      if (context.mode !== 'select') {
        // A finished drawing is ready to adjust at once.
        instance.setMode('select');
        instance.selectFeature(id);
        setTool('edit');
      }
    });

    if (initial.current !== null) {
      // The zone saved before fills the map, whatever its size: a circle of 2 km does not fit at the zoom of a few blocks.
      const bounds = boundsOfShapes([initial.current]);
      if (bounds !== null) {
        map.fitBounds(bounds, { padding: 48, maxZoom: 17, duration: 0 });
      }

      const [id] = instance
        .addFeatures([drawingOfShape(initial.current) as GeoJSONStoreFeatures])
        .filter((result) => result.valid)
        .map((result) => result.id);
      instance.setMode('select');
      if (id !== undefined) {
        instance.selectFeature(id);
      }
    }

    draw.current = instance;
    setReady(true);
    return () => {
      draw.current = null;
      instance.stop();
    };
  }, []);

  const choose = (next: Exclude<GeofenceTool, 'none'>) => {
    const instance = draw.current;
    if (instance === null) {
      return;
    }

    if (next === 'edit') {
      instance.setMode('select');
      const [feature] = instance.getSnapshot();
      if (feature?.id !== undefined) {
        instance.selectFeature(feature.id);
      }
    } else {
      // One zone at a time: a new drawing replaces the one there was, and until it is finished there is no zone to save.
      instance.clear();
      instance.setMode(next);
      if (hasZone) {
        setHasZone(false);
        report.current(null);
      }
    }
    setTool(next);
  };

  const clear = () => {
    draw.current?.clear();
    setHasZone(false);
    setTool('none');
    report.current(null);
  };

  const hint = {
    circle: t(($) => $.map.editor.hint.circle),
    polygon: t(($) => $.map.editor.hint.polygon),
    edit: t(($) => $.map.editor.hint.edit),
    none: '',
  }[tool];

  return (
    <div className={className}>
      <div
        role="toolbar"
        aria-label={t(($) => $.map.editor.tools)}
        className="mb-2 flex flex-wrap gap-2"
      >
        <Button
          variant={tool === 'circle' ? 'default' : 'outline'}
          aria-pressed={tool === 'circle'}
          disabled={!ready}
          onClick={() => {
            choose('circle');
          }}
        >
          {t(($) => $.map.editor.circle)}
        </Button>
        <Button
          variant={tool === 'polygon' ? 'default' : 'outline'}
          aria-pressed={tool === 'polygon'}
          disabled={!ready}
          onClick={() => {
            choose('polygon');
          }}
        >
          {t(($) => $.map.editor.polygon)}
        </Button>
        <Button
          variant={tool === 'edit' ? 'default' : 'outline'}
          aria-pressed={tool === 'edit'}
          disabled={!ready || !hasZone}
          onClick={() => {
            choose('edit');
          }}
        >
          {t(($) => $.map.editor.edit)}
        </Button>
        <Button variant="ghost" disabled={!ready || !hasZone} onClick={clear}>
          {t(($) => $.map.editor.clear)}
        </Button>
      </div>
      <p aria-live="polite" className="mb-2 min-h-6 text-sm text-muted-foreground">
        {hint}
      </p>
      <MapView
        center={center}
        zoom={zoom}
        label={t(($) => $.map.editor.label)}
        className="h-96 w-full rounded-field border border-input"
        onReady={onReady}
      />
    </div>
  );
}
