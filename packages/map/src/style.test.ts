import { describe, expect, it } from 'vitest';
import { BASEMAP_ATTRIBUTION, basemapStyle } from './style';

const origin = 'https://app.example.mx';

describe('the style of the base map (ADR-022, D45; BLK-F1-010 part 10f-2)', () => {
  it('asks for every tile, glyph and icon to the own origin, never to a provider', () => {
    const style = basemapStyle(origin, 'es-MX');

    expect(style.glyphs).toBe(`${origin}/api/v1/map/glyphs/{fontstack}/{range}.pbf`);
    expect(style.sprite).toBe(`${origin}/api/v1/map/sprites/light`);
    expect(style.sources).toEqual({
      protomaps: {
        type: 'vector',
        url: `pmtiles://${origin}/api/v1/map/basemap`,
        attribution: BASEMAP_ATTRIBUTION,
      },
    });
    const urls = JSON.stringify(style).match(/https?:\/\/[^"\\ ]+/g) ?? [];
    // Only the own origin and the links of the attribution, which are links and not requests.
    expect(urls.filter((url) => !url.startsWith(origin))).toEqual([
      'https://protomaps.com',
      'https://www.openstreetmap.org/copyright',
    ]);
  });

  it('always credits OpenStreetMap as the ODbL asks, and Protomaps', () => {
    expect(BASEMAP_ATTRIBUTION).toContain('© OpenStreetMap contributors');
    expect(BASEMAP_ATTRIBUTION).toContain('https://www.openstreetmap.org/copyright');
    expect(BASEMAP_ATTRIBUTION).toContain('Protomaps');
  });

  it('writes the labels in the language of the person where OpenStreetMap has it', () => {
    const names = (language: string) =>
      JSON.stringify(
        basemapStyle(origin, language)
          .layers.filter((layer) => layer.type === 'symbol')
          .map((layer) => layer.layout?.['text-field']),
      );

    expect(names('es-MX')).toContain('name:es');
    expect(names('en')).toContain('name:en');
  });

  it('has the layers of the light flavor of Protomaps over its only source', () => {
    const style = basemapStyle(origin, 'es-MX');

    expect(style.version).toBe(8);
    expect(style.layers.length).toBeGreaterThan(10);
    expect(
      style.layers.every(
        (layer) =>
          layer.type === 'background' || ('source' in layer && layer.source === 'protomaps'),
      ),
    ).toBe(true);
  });
});
