import { act, render } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { MapViewProps } from './MapView';
import { drawingOfShape, type DrawnShape } from './shapes';
import { boundsOf, ZonesMap } from './ZonesMap';

// jsdom has no WebGL: a map that records its sources and layers, and loads when the test says.
const fake = vi.hoisted(() => {
  const setData = vi.fn();
  const map = {
    sources: new Map<string, unknown>(),
    layers: [] as unknown[],
    fitted: [] as unknown[],
    addSource(id: string, source: unknown) {
      this.sources.set(id, source);
    },
    addLayer(layer: unknown) {
      this.layers.push(layer);
    },
    fitBounds(...args: unknown[]) {
      this.fitted.push(args);
    },
    getSource(id: string) {
      return this.sources.has(id) ? { setData } : undefined;
    },
  };
  const state: { props?: MapViewProps; unload?: () => void } = {};
  return { map, setData, state };
});

vi.mock('./MapView', () => ({
  MapView: (props: MapViewProps) => {
    fake.state.props = props;
    return null;
  },
}));

const center = { lon: -100.3161, lat: 25.6866 };
const building: DrawnShape = { kind: 'circle', center, radiusM: 150 };
const yard: DrawnShape = {
  kind: 'polygon',
  ring: [
    { lon: -100.318, lat: 25.6866 },
    { lon: -100.317, lat: 25.6866 },
    { lon: -100.317, lat: 25.6875 },
  ],
};

function load() {
  act(() => {
    fake.state.unload = fake.state.props?.onReady?.(fake.map as never) ?? undefined;
  });
}

describe('ZonesMap (UX-092; BLK-F1-010 part 10g-1)', () => {
  beforeEach(() => {
    fake.map.sources.clear();
    fake.map.layers.length = 0;
    fake.map.fitted.length = 0;
    fake.setData.mockClear();
  });

  it('shows each zone with its fill and outline, and frames them all', () => {
    render(
      <ZonesMap
        center={center}
        label="Zonas de Planta"
        zones={[
          { id: 'a', shape: building },
          { id: 'b', shape: yard },
        ]}
      />,
    );
    expect(fake.state.props).toMatchObject({ center, zoom: 15, label: 'Zonas de Planta' });

    load();

    expect(fake.map.sources.get('jornada-zones')).toEqual({
      type: 'geojson',
      data: {
        type: 'FeatureCollection',
        features: [
          { ...drawingOfShape(building), id: 'a', properties: { id: 'a' } },
          { ...drawingOfShape(yard), id: 'b', properties: { id: 'b' } },
        ],
      },
    });
    expect(fake.map.layers).toEqual([
      {
        id: 'jornada-zones-fill',
        type: 'fill',
        source: 'jornada-zones',
        paint: { 'fill-color': '#0F4C81', 'fill-opacity': 0.15 },
      },
      {
        id: 'jornada-zones-line',
        type: 'line',
        source: 'jornada-zones',
        paint: { 'line-color': '#0F4C81', 'line-width': 2 },
      },
    ]);
    expect(fake.map.fitted).toEqual([
      [
        boundsOf([
          { id: 'a', shape: building },
          { id: 'b', shape: yard },
        ]),
        { padding: 48, maxZoom: 17, duration: 0 },
      ],
    ]);
  });

  it('opens at the work site without zones', () => {
    render(<ZonesMap center={center} zoom={4} zones={[]} />);
    expect(fake.state.props).toMatchObject({ center, zoom: 4 });

    load();

    expect(fake.map.fitted).toEqual([]);
    expect(fake.map.sources.get('jornada-zones')).toEqual({
      type: 'geojson',
      data: { type: 'FeatureCollection', features: [] },
    });
  });

  it('shows the zones again when they change, on the same map', () => {
    const { rerender } = render(
      <ZonesMap center={center} zones={[{ id: 'a', shape: building }]} />,
    );
    load();

    rerender(<ZonesMap center={center} zones={[{ id: 'b', shape: yard }]} />);

    expect(fake.setData).toHaveBeenLastCalledWith({
      type: 'FeatureCollection',
      features: [{ ...drawingOfShape(yard), id: 'b', properties: { id: 'b' } }],
    });
  });

  it('frames the box of every vertex', () => {
    const bounds = boundsOf([{ id: 'b', shape: yard }]);

    expect(bounds).toEqual([
      [-100.318, 25.6866],
      [-100.317, 25.6875],
    ]);
    expect(boundsOf([])).toBeNull();
  });
});
