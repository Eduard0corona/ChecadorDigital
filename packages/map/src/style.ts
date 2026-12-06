import { layers, namedFlavor } from '@protomaps/basemaps';
import type { StyleSpecification } from 'maplibre-gl';

/** The archive PMTiles of Mexico, read by ranges (BLK-F1-010 part 10f-1). */
export const BASEMAP_PATH = '/api/v1/map/basemap';

/** The glyphs of the style, one font and one block of 256 code points per request, as MapLibre writes them. */
export const GLYPHS_PATH = '/api/v1/map/glyphs/{fontstack}/{range}.pbf';

/** The icons of the style: `light.json`, `light.png` and their `@2x`. */
export const SPRITES_PATH = '/api/v1/map/sprites';

/** The flavor of the base map: the light one of Protomaps, whose icons operation publishes (docs/operations/mapa-base.md). */
export const BASEMAP_FLAVOR = 'light';

/**
 * The attribution the map always shows (ADR-022 §2): the data is a Produced Work of OpenStreetMap under the ODbL, and the style is Protomaps'. Links,
 * not requests: nothing leaves the own origin unless someone follows one.
 */
export const BASEMAP_ATTRIBUTION =
  '<a href="https://protomaps.com" target="_blank" rel="noopener noreferrer">Protomaps</a> ' +
  '<a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer">© OpenStreetMap contributors</a>';

/**
 * The style of the base map (ADR-022, D45): every URL is of the own origin, so no provider of tiles, fonts or icons sees the zone someone looks at
 * (the CSP allows nothing else). The labels go in the language of the person where OpenStreetMap has it.
 *
 * @param origin The origin of the page (`window.location.origin`): MapLibre wants absolute URLs.
 * @param language The language of the person, as i18next writes it (`es-MX`).
 */
export function basemapStyle(origin: string, language: string): StyleSpecification {
  return {
    version: 8,
    glyphs: `${origin}${GLYPHS_PATH}`,
    sprite: `${origin}${SPRITES_PATH}/${BASEMAP_FLAVOR}`,
    sources: {
      protomaps: {
        type: 'vector',
        url: `pmtiles://${origin}${BASEMAP_PATH}`,
        attribution: BASEMAP_ATTRIBUTION,
      },
    },
    layers: layers('protomaps', namedFlavor(BASEMAP_FLAVOR), {
      lang: language.split('-')[0] ?? 'es',
    }),
  };
}
