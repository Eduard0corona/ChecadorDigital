import { act, render } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { MapViewProps } from './MapView';
import { drawingOfShape, type DrawnShape } from './shapes';
import { boundsOf, ZonesMap } from './ZonesMap';

// jsdom has no WebGL: a map that records its sources and layers, and loads when the test says.
const fake = vi.hoisted(() => {
  const setData = vi.fn();
  const canvas = { style: { cursor: '' } };
  const map = {
    sources: new Map<string, unknown>(),
    layers: [] as unknown[],
    fitted: [] as unknown[],
    clicks: new Set<(event: unknown) => void>(),
    on(type: string, listener: (event: unknown) => void) {
      if (type === 'click') {
        this.clicks.add(listener);
      }
    },
    off(type: string, listener: (event: unknown) => void) {
      if (type === 'click') {
        this.clicks.delete(listener);
      }
    },
    click(lng: number, lat: number) {
      for (const listener of this.clicks) {
        listener({ lngLat: { wrap: () => ({ lng: ((lng + 540) % 360) - 180, lat }) } });
      }
    },
    getCanvas() {
      return canvas;
    },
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
      return this.sources.has(id)
        ? {
            setData: (data: unknown) => {
              setData(id, data);
            },
          }
        : undefined;
    },
  };
  const state: { props?: MapViewProps; unload?: () => void } = {};
  return { map, canvas, setData, state };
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

describe('ZonesMap (UX-092; BLK-F1-010 parts 10g-1 and 10g-2)', () => {
  beforeEach(() => {
    fake.map.sources.clear();
    fake.map.layers.length = 0;
    fake.map.fitted.length = 0;
    fake.map.clicks.clear();
    fake.canvas.style.cursor = '';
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
      {
        id: 'jornada-point',
        type: 'circle',
        source: 'jornada-point',
        paint: {
          'circle-radius': 7,
          'circle-color': '#374151',
          'circle-stroke-color': '#FFFFFF',
          'circle-stroke-width': 2,
        },
      },
    ]);
    expect(fake.map.sources.get('jornada-point')).toEqual({
      type: 'geojson',
      data: { type: 'FeatureCollection', features: [] },
    });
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

  it('frames the zones that arrive after the map is ready: the list can come later than the map', () => {
    const { rerender } = render(<ZonesMap center={center} zoom={4} zones={[]} />);
    load();
    expect(fake.map.fitted).toEqual([]);

    rerender(<ZonesMap center={center} zoom={4} zones={[{ id: 'a', shape: building }]} />);

    expect(fake.setData).toHaveBeenLastCalledWith('jornada-zones', {
      type: 'FeatureCollection',
      features: [{ ...drawingOfShape(building), id: 'a', properties: { id: 'a' } }],
    });
    expect(fake.map.fitted).toEqual([
      [boundsOf([{ id: 'a', shape: building }]), { padding: 48, maxZoom: 17, duration: 0 }],
    ]);
  });

  it('shows the zones again when they change, on the same map, and frames them only when they move', () => {
    const { rerender } = render(
      <ZonesMap center={center} zones={[{ id: 'a', shape: building }]} />,
    );
    load();

    rerender(<ZonesMap center={center} zones={[{ id: 'b', shape: yard }]} />);

    expect(fake.setData).toHaveBeenLastCalledWith('jornada-zones', {
      type: 'FeatureCollection',
      features: [{ ...drawingOfShape(yard), id: 'b', properties: { id: 'b' } }],
    });
    expect(fake.map.fitted).toEqual([
      [boundsOf([{ id: 'a', shape: building }]), { padding: 48, maxZoom: 17, duration: 0 }],
      [boundsOf([{ id: 'b', shape: yard }]), { padding: 48, maxZoom: 17, duration: 0 }],
    ]);

    // The same zone read again (a new list, the same box) leaves the map where the person moved it.
    rerender(<ZonesMap center={center} zones={[{ id: 'b', shape: { ...yard } }]} />);
    expect(fake.map.fitted).toHaveLength(2);
  });

  it('picks the point clicked only when asked, wrapped to the world the person sees, and shows the point given', () => {
    const onPick = vi.fn();
    const { rerender, unmount } = render(<ZonesMap center={center} zones={[]} />);
    load();

    fake.map.click(-100.3, 25.6);
    expect(onPick).not.toHaveBeenCalled();
    expect(fake.canvas.style.cursor).toBe('');

    rerender(<ZonesMap center={center} onPick={onPick} zones={[]} />);
    expect(fake.canvas.style.cursor).toBe('crosshair');
    fake.map.click(259.7, 25.6);
    expect(onPick).toHaveBeenCalledTimes(1);
    const [picked] = onPick.mock.calls[0] as [{ lon: number; lat: number }];
    expect(picked.lon).toBeCloseTo(-100.3, 9);
    expect(picked.lat).toBe(25.6);

    rerender(
      <ZonesMap center={center} onPick={onPick} point={{ lon: -100.3, lat: 25.6 }} zones={[]} />,
    );
    expect(fake.setData).toHaveBeenLastCalledWith('jornada-point', {
      type: 'FeatureCollection',
      features: [
        {
          type: 'Feature',
          properties: {},
          geometry: { type: 'Point', coordinates: [-100.3, 25.6] },
        },
      ],
    });

    rerender(<ZonesMap center={center} point={null} zones={[]} />);
    expect(fake.canvas.style.cursor).toBe('');
    expect(fake.setData).toHaveBeenLastCalledWith('jornada-point', {
      type: 'FeatureCollection',
      features: [],
    });

    act(() => {
      fake.state.unload?.();
    });
    unmount();
    expect(fake.map.clicks.size).toBe(0);
  });

  it('opens with the point and the pointer for picking when it starts with them', () => {
    render(
      <ZonesMap center={center} onPick={vi.fn()} point={{ lon: -100.3, lat: 25.6 }} zones={[]} />,
    );
    load();

    expect(fake.canvas.style.cursor).toBe('crosshair');
    expect(fake.map.sources.get('jornada-point')).toEqual({
      type: 'geojson',
      data: {
        type: 'FeatureCollection',
        features: [
          {
            type: 'Feature',
            properties: {},
            geometry: { type: 'Point', coordinates: [-100.3, 25.6] },
          },
        ],
      },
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
