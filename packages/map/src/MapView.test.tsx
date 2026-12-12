import { createI18n } from '@jornada/i18n';
import { render, screen } from '@testing-library/react';
import type { ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { MapView } from './MapView';
import { BASEMAP_ATTRIBUTION, basemapStyle } from './style';

// jsdom has no WebGL: a map that records what it is asked.
const fake = vi.hoisted(() => {
  class FakeMap {
    static instances: FakeMap[] = [];
    readonly controls: { control: unknown; position: string }[] = [];
    readonly listeners = new Map<string, () => void>();
    readonly remove = vi.fn();
    constructor(readonly options: Record<string, unknown>) {
      FakeMap.instances.push(this);
    }
    addControl(control: unknown, position: string) {
      this.controls.push({ control, position });
      return this;
    }
    once(event: string, listener: () => void) {
      this.listeners.set(event, listener);
      return this;
    }
  }
  class NavigationControl {
    constructor(readonly options: unknown) {}
  }
  class AttributionControl {
    constructor(readonly options: unknown) {}
  }
  return { FakeMap, NavigationControl, AttributionControl };
});

vi.mock('maplibre-gl', () => ({
  Map: fake.FakeMap,
  NavigationControl: fake.NavigationControl,
  AttributionControl: fake.AttributionControl,
}));
vi.mock('./runtime', () => ({ ensureMapRuntime: vi.fn() }));

const i18n = createI18n();
const renderWithI18n = (node: ReactNode) =>
  render(<I18nextProvider i18n={i18n}>{node}</I18nextProvider>);
const center = { lon: -100.3161, lat: 25.6866 };

describe('MapView (ADR-022, D45; BLK-F1-010 part 10f-2)', () => {
  beforeEach(() => {
    fake.FakeMap.instances.length = 0;
  });

  it('is a region named "Mapa" unless it is given another name', () => {
    const { rerender } = renderWithI18n(<MapView center={center} zoom={15} />);
    expect(screen.getByRole('region', { name: 'Mapa' })).toBeInTheDocument();

    rerender(
      <I18nextProvider i18n={i18n}>
        <MapView center={center} zoom={15} label="Mapa para dibujar la zona" />
      </I18nextProvider>,
    );
    expect(screen.getByRole('region', { name: 'Mapa para dibujar la zona' })).toBeInTheDocument();
  });

  it('opens over the base map of the own origin, where it is told, with the controls in Spanish and the attribution always open', async () => {
    const runtime = await import('./runtime');
    renderWithI18n(<MapView center={center} zoom={15} />);

    expect(runtime.ensureMapRuntime).toHaveBeenCalled();
    const [map] = fake.FakeMap.instances;
    expect(map?.options.container).toBe(screen.getByRole('region'));
    expect(map?.options).toMatchObject({
      style: basemapStyle(window.location.origin, 'es-MX'),
      center: [-100.3161, 25.6866],
      zoom: 15,
      attributionControl: false,
      locale: {
        'NavigationControl.ZoomIn': 'Acercar',
        'NavigationControl.ZoomOut': 'Alejar',
        'Map.Title': 'Mapa',
      },
    });
    expect(map?.controls).toEqual([
      { control: new fake.NavigationControl({ showCompass: false }), position: 'top-right' },
      // Not compact, and in the control itself: the credit of OpenStreetMap is always visible, even before (or without) the archive (ODbL, ADR-022 §2;
      // TST-097), since MapLibre takes the attribution of a vector source from its TileJSON.
      {
        control: new fake.AttributionControl({
          compact: false,
          customAttribution: BASEMAP_ATTRIBUTION,
        }),
        position: 'bottom-right',
      },
    ]);
  });

  it('is created once: a new center or zoom does not move it nor create another', () => {
    const { rerender } = renderWithI18n(<MapView center={center} zoom={15} />);

    rerender(
      <I18nextProvider i18n={i18n}>
        <MapView center={{ lon: -99.1332, lat: 19.4326 }} zoom={10} />
      </I18nextProvider>,
    );

    expect(fake.FakeMap.instances).toHaveLength(1);
  });

  it('hands the map to onReady when its style is loaded, and runs what onReady returns before it goes away', () => {
    const release = vi.fn();
    const onReady = vi.fn(() => release);
    const { unmount } = renderWithI18n(<MapView center={center} zoom={15} onReady={onReady} />);
    const [map] = fake.FakeMap.instances;

    expect(onReady).not.toHaveBeenCalled();
    map?.listeners.get('load')?.();
    expect(onReady).toHaveBeenCalledWith(map);

    unmount();
    expect(release).toHaveBeenCalledTimes(1);
    expect(map?.remove).toHaveBeenCalledTimes(1);
    expect(release.mock.invocationCallOrder[0]).toBeLessThan(
      map?.remove.mock.invocationCallOrder[0] ?? 0,
    );
  });

  it('goes away without onReady when the style never loaded', () => {
    const onReady = vi.fn(() => vi.fn());
    const { unmount } = renderWithI18n(<MapView center={center} zoom={15} onReady={onReady} />);

    unmount();

    expect(onReady).not.toHaveBeenCalled();
    expect(fake.FakeMap.instances[0]?.remove).toHaveBeenCalledTimes(1);
  });
});
