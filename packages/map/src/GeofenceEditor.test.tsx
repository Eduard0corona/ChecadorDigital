import { createI18n } from '@jornada/i18n';
import { act, fireEvent, render, screen } from '@testing-library/react';
import type { ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { GeofenceEditor } from './GeofenceEditor';
import type { MapViewProps } from './MapView';
import { boundsOfShapes, drawingOfShape, type Drawing, type DrawnShape } from './shapes';

// jsdom has no WebGL: a map that loads when the test says, and a Terra Draw that records what it is asked and finishes what the test draws.
const fake = vi.hoisted(() => {
  const state: {
    load?: () => void;
    unload?: () => void;
    label?: string;
    map: { fitted: unknown[][]; fitBounds: (...args: unknown[]) => void };
  } = {
    map: {
      fitted: [],
      fitBounds(...args: unknown[]) {
        this.fitted.push(args);
      },
    },
  };

  class FakeTerraDraw {
    static instances: FakeTerraDraw[] = [];
    readonly features = new Map<string, Drawing>();
    readonly listeners = new Map<string, (...args: unknown[]) => void>();
    mode = 'static';
    selected: string | undefined;
    started = false;
    private next = 0;
    constructor(readonly options: { adapter: unknown; modes: unknown[] }) {
      FakeTerraDraw.instances.push(this);
    }
    start() {
      this.started = true;
    }
    stop() {
      this.started = false;
    }
    on(event: string, listener: (...args: unknown[]) => void) {
      this.listeners.set(event, listener);
    }
    setMode(mode: string) {
      this.mode = mode;
    }
    selectFeature(id: string) {
      this.selected = id;
    }
    clear() {
      this.features.clear();
      this.selected = undefined;
    }
    getSnapshot() {
      return [...this.features].map(([id, feature]) => ({ ...feature, id }));
    }
    getSnapshotFeature(id: string) {
      const feature = this.features.get(id);
      return feature === undefined ? undefined : { ...feature, id };
    }
    addFeatures(features: Drawing[]) {
      return features.map((feature) => ({ id: this.add(feature), valid: true }));
    }
    /** What a person does: a drawing finished in a mode, or an adjustment finished in the select mode. */
    finish(feature: Drawing, mode: string, id = this.add(feature)) {
      this.features.set(id, feature);
      this.listeners.get('finish')?.(id, {
        mode,
        action: mode === 'select' ? 'dragFeature' : 'draw',
      });
      return id;
    }
    private add(feature: Drawing) {
      const id = `zone-${String(++this.next)}`;
      this.features.set(id, feature);
      return id;
    }
  }

  class Mode {
    constructor(readonly options?: unknown) {}
  }
  class TerraDrawCircleMode extends Mode {}
  class TerraDrawPolygonMode extends Mode {}
  class TerraDrawSelectMode extends Mode {}
  class TerraDrawMapLibreGLAdapter {
    constructor(readonly config: { map: unknown }) {}
  }

  return {
    state,
    FakeTerraDraw,
    TerraDrawCircleMode,
    TerraDrawPolygonMode,
    TerraDrawSelectMode,
    TerraDrawMapLibreGLAdapter,
  };
});

vi.mock('terra-draw', () => ({
  TerraDraw: fake.FakeTerraDraw,
  TerraDrawCircleMode: fake.TerraDrawCircleMode,
  TerraDrawPolygonMode: fake.TerraDrawPolygonMode,
  TerraDrawSelectMode: fake.TerraDrawSelectMode,
}));
vi.mock('terra-draw-maplibre-gl-adapter', () => ({
  TerraDrawMapLibreGLAdapter: fake.TerraDrawMapLibreGLAdapter,
}));
vi.mock('./MapView', () => ({
  MapView: ({ label, onReady }: MapViewProps) => {
    fake.state.label = label;
    fake.state.load = () => {
      const release = onReady?.(fake.state.map as never);
      fake.state.unload = release ?? undefined;
    };
    return null;
  },
}));

const i18n = createI18n();
const center = { lon: -100.3161, lat: 25.6866 };
const circle: DrawnShape = { kind: 'circle', center, radiusM: 150 };
const polygon: DrawnShape = {
  kind: 'polygon',
  ring: [
    { lon: -100.3161, lat: 25.6866 },
    { lon: -100.315, lat: 25.6866 },
    { lon: -100.315, lat: 25.6875 },
  ],
};

function renderEditor(
  props: { defaultValue?: DrawnShape | null; onChange?: (shape: DrawnShape | null) => void } = {},
) {
  const onChange = props.onChange ?? vi.fn();
  const wrap = (node: ReactNode) => <I18nextProvider i18n={i18n}>{node}</I18nextProvider>;
  const view = render(
    wrap(<GeofenceEditor center={center} defaultValue={props.defaultValue} onChange={onChange} />),
  );
  act(() => fake.state.load?.());
  const draw = fake.FakeTerraDraw.instances.at(-1);
  if (draw === undefined) {
    throw new Error('Terra Draw was not created');
  }
  return { ...view, onChange, draw, wrap };
}

const button = (name: string) => screen.getByRole('button', { name });

describe('GeofenceEditor (UX-092, RF-ADM-004; BLK-F1-010 part 10f-2)', () => {
  beforeEach(() => {
    fake.FakeTerraDraw.instances.length = 0;
    fake.state.load = undefined;
    fake.state.unload = undefined;
  });

  it('waits for the map: the tools are off until its style is loaded', () => {
    render(
      <I18nextProvider i18n={i18n}>
        <GeofenceEditor center={center} onChange={vi.fn()} />
      </I18nextProvider>,
    );

    expect(screen.getByRole('toolbar', { name: 'Herramientas de la zona' })).toBeInTheDocument();
    for (const name of [
      'Dibujar un círculo',
      'Dibujar un polígono',
      'Mover o ajustar la zona',
      'Borrar la zona',
    ]) {
      expect(button(name)).toBeDisabled();
    }
    expect(fake.FakeTerraDraw.instances).toHaveLength(0);
    expect(fake.state.label).toBe('Mapa para dibujar la zona');
  });

  it('draws over that map with a circle on the sphere of 64 vertices, a polygon, and a select mode that adjusts each one', () => {
    const { draw } = renderEditor();

    expect(draw.started).toBe(true);
    expect(draw.options.adapter).toEqual(
      new fake.TerraDrawMapLibreGLAdapter({ map: fake.state.map }),
    );
    expect(draw.options.modes).toEqual([
      new fake.TerraDrawCircleMode({ projection: 'globe', segments: 64 }),
      new fake.TerraDrawPolygonMode(),
      new fake.TerraDrawSelectMode({
        flags: {
          circle: { feature: { draggable: true, coordinates: { resizable: 'center-fixed' } } },
          polygon: {
            feature: {
              draggable: true,
              coordinates: { draggable: true, midpoints: true, deletable: true },
            },
          },
        },
        // Supr would remove the zone without reporting it: only "Borrar la zona" clears it.
        keyEvents: { deselect: 'Escape', delete: null, rotate: null, scale: null },
      }),
    ]);
    expect(button('Dibujar un círculo')).toBeEnabled();
    expect(button('Dibujar un polígono')).toBeEnabled();
    // There is no zone yet to adjust or clear.
    expect(button('Mover o ajustar la zona')).toBeDisabled();
    expect(button('Borrar la zona')).toBeDisabled();
  });

  it.each([
    [
      'Dibujar un círculo',
      'circle',
      circle,
      'Haz clic en el centro y otra vez donde termina el radio.',
    ],
    [
      'Dibujar un polígono',
      'polygon',
      polygon,
      'Haz clic en cada vértice y en el primero para cerrar el polígono.',
    ],
  ] as const)(
    'with "%s" reports the zone once it is finished and leaves it ready to adjust',
    (tool, mode, shape, hint) => {
      const { draw, onChange } = renderEditor();

      fireEvent.click(button(tool));
      expect(draw.mode).toBe(mode);
      expect(button(tool)).toHaveAttribute('aria-pressed', 'true');
      expect(screen.getByText(hint)).toBeInTheDocument();
      expect(onChange).not.toHaveBeenCalled();

      let id = '';
      act(() => {
        id = draw.finish(drawingOfShape(shape), mode);
      });

      expect(onChange).toHaveBeenCalledExactlyOnceWith(shape);
      expect(draw.mode).toBe('select');
      expect(draw.selected).toBe(id);
      expect(button('Mover o ajustar la zona')).toHaveAttribute('aria-pressed', 'true');
      expect(button(tool)).toHaveAttribute('aria-pressed', 'false');
      expect(screen.getByText('Arrastra la zona o sus vértices.')).toBeInTheDocument();
      expect(button('Borrar la zona')).toBeEnabled();
    },
  );

  it('reports each adjustment finished in the select mode, and stays in it', () => {
    const { draw, onChange } = renderEditor();
    fireEvent.click(button('Dibujar un círculo'));
    let id = '';
    act(() => {
      id = draw.finish(drawingOfShape(circle), 'circle');
    });

    const larger: DrawnShape = { kind: 'circle', center, radiusM: 400 };
    act(() => {
      draw.finish(drawingOfShape(larger), 'select', id);
    });

    expect(onChange).toHaveBeenLastCalledWith(larger);
    expect(onChange).toHaveBeenCalledTimes(2);
    expect(draw.mode).toBe('select');
  });

  it('keeps one zone at a time: a new drawing clears the one there was, and there is no zone until it is finished', () => {
    const { draw, onChange } = renderEditor();
    fireEvent.click(button('Dibujar un círculo'));
    act(() => {
      draw.finish(drawingOfShape(circle), 'circle');
    });

    fireEvent.click(button('Dibujar un polígono'));

    expect(draw.features.size).toBe(0);
    expect(draw.mode).toBe('polygon');
    expect(onChange).toHaveBeenLastCalledWith(null);
    expect(button('Mover o ajustar la zona')).toBeDisabled();

    // Changing the tool before drawing anything reports nothing again.
    fireEvent.click(button('Dibujar un círculo'));
    expect(onChange).toHaveBeenCalledTimes(2);
  });

  it('clears the zone and says so', () => {
    const { draw, onChange } = renderEditor({ defaultValue: polygon });

    fireEvent.click(button('Borrar la zona'));

    expect(draw.features.size).toBe(0);
    expect(onChange).toHaveBeenCalledExactlyOnceWith(null);
    expect(button('Borrar la zona')).toBeDisabled();
    expect(button('Mover o ajustar la zona')).toBeDisabled();
    expect(button('Dibujar un círculo')).toHaveAttribute('aria-pressed', 'false');
  });

  it('shows the zone saved before ready to adjust and framed, without reporting it as a change', () => {
    fake.state.map.fitted.length = 0;
    const { draw, onChange } = renderEditor({ defaultValue: circle });

    expect(fake.state.map.fitted).toEqual([
      [boundsOfShapes([circle]), { padding: 48, maxZoom: 17, duration: 0 }],
    ]);
    expect([...draw.features.values()]).toEqual([drawingOfShape(circle)]);
    expect(draw.mode).toBe('select');
    expect(draw.selected).toBe([...draw.features.keys()][0]);
    expect(button('Mover o ajustar la zona')).toHaveAttribute('aria-pressed', 'true');
    expect(button('Borrar la zona')).toBeEnabled();
    expect(onChange).not.toHaveBeenCalled();
  });

  it('selects the zone again with "Mover o ajustar la zona" after drawing another tool was chosen and left', () => {
    const { draw } = renderEditor({ defaultValue: circle });
    draw.selected = undefined;
    draw.setMode('static');

    fireEvent.click(button('Mover o ajustar la zona'));

    expect(draw.mode).toBe('select');
    expect(draw.selected).toBe([...draw.features.keys()][0]);
  });

  it('reports nothing for a drawing that is not a zone', () => {
    const { draw, onChange } = renderEditor();
    fireEvent.click(button('Dibujar un polígono'));

    act(() => {
      draw.finish(
        {
          type: 'Feature',
          geometry: { type: 'LineString', coordinates: [] },
          properties: { mode: 'polygon' },
        },
        'polygon',
      );
    });

    expect(onChange).not.toHaveBeenCalled();
    expect(draw.mode).toBe('polygon');
  });

  it('reports to the onChange of the last render', () => {
    const first = vi.fn();
    const { draw, rerender, wrap } = renderEditor({ onChange: first });
    const second = vi.fn();
    rerender(wrap(<GeofenceEditor center={center} onChange={second} />));
    fireEvent.click(button('Dibujar un círculo'));

    act(() => {
      draw.finish(drawingOfShape(circle), 'circle');
    });

    expect(first).not.toHaveBeenCalled();
    expect(second).toHaveBeenCalledExactlyOnceWith(circle);
  });

  it('stops Terra Draw when the map goes away', () => {
    const { draw } = renderEditor();

    act(() => fake.state.unload?.());

    expect(draw.started).toBe(false);
  });
});
