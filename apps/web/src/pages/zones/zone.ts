import {
  geofencesList,
  getGeofencesListQueryKey,
  type GeofenceVersionView,
  type GeofenceView,
  type WorkSiteView,
} from '@jornada/api-client';
import type { DrawnShape, LngLat } from '@jornada/map';
import { useTranslation } from 'react-i18next';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import { SITES } from '../sites/site';

/** The permission of reading the zones of a work site and their history (07 API-Geofences: "O · A · O R · O R · R"). */
export const VIEW_PERMISSION = 'Geofence.View';

/** The permission of the writes on the zones (07: POST and PUT of a geofence and its deactivation, "HR, ADM (reauth)"). */
export const MANAGE_PERMISSION = 'Geofence.Manage';

/** The permission of reading a work site (07: GET /work-sites/{workSiteId}), for its name and its location. */
export const SITE_PERMISSION = 'Organization.View';

/** Where the zones of a work site are listed (UX-092, "Zonas para registrar"). */
export const zonesPath = (workSiteId: string) => `${SITES}/${encodeURIComponent(workSiteId)}/zonas`;

/** Where a new zone of a work site is drawn. */
export const newZonePath = (workSiteId: string) => `${zonesPath(workSiteId)}/nueva`;

/** Where a zone is changed: a new version, or only its name. */
export const changeZonePath = (workSiteId: string, geofenceId: string) =>
  `${zonesPath(workSiteId)}/${encodeURIComponent(geofenceId)}/cambiar`;

/** Where the versions of a zone are listed, the most recent first (07: GET /geofences/{geofenceId}/versions). */
export const zoneHistoryPath = (workSiteId: string, geofenceId: string) =>
  `${zonesPath(workSiteId)}/${encodeURIComponent(geofenceId)}/historial`;

/** The middle of Mexico, where a map opens when the work site has no location and there is no zone to frame. */
export const MEXICO: LngLat = { lon: -102.5528, lat: 23.6345 };

/** The zoom of the whole country. */
export const COUNTRY_ZOOM = 4;

/** The zoom of a work site: a few blocks. */
export const SITE_ZOOM = 16;

/** The longest name of a zone (06 `Geofence.Name` nvarchar(100)). */
export const NAME_MAX = 100;

/** The radius of a circle, in whole meters (03 RN-142, RF-ADM-004: 50 to 2,000 m). */
export const RADIUS_MIN = 50;
export const RADIUS_MAX = 2000;

/** The vertices of a polygon (RF-ADM-004: up to 50). */
export const VERTICES_MIN = 3;
export const VERTICES_MAX = 50;

/** A number of the API, which may come as a number or as its text (07 §1.4); null when it is not one. */
export function numberOf(value: number | string | null | undefined): number | null {
  if (value === null || value === undefined || value === '') {
    return null;
  }

  const number = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(number) ? number : null;
}

/** The location of a work site (its pin, RF-ADM-003), or null when it has none. */
export function siteLocation(site: Pick<WorkSiteView, 'latitude' | 'longitude'>): LngLat | null {
  const lat = numberOf(site.latitude);
  const lon = numberOf(site.longitude);
  return lat === null || lon === null ? null : { lon, lat };
}

/**
 * A version of a zone as the API keeps it (07 `GeofenceVersionView`) as a shape of the map: a circle by its center and radius, a polygon by its ring
 * without the closing vertex. Null for a shape this web does not know, or degrees it cannot read.
 */
export function shapeOfVersion(version: GeofenceVersionView): DrawnShape | null {
  if (version.shape === 'Circle') {
    const [lon, lat] = (version.center?.coordinates ?? []).map(numberOf);
    const radiusM = numberOf(version.radiusM);
    return lon === null ||
      lon === undefined ||
      lat === null ||
      lat === undefined ||
      radiusM === null
      ? null
      : { kind: 'circle', center: { lon, lat }, radiusM };
  }

  if (version.shape === 'Polygon') {
    const ring: LngLat[] = [];
    for (const position of version.polygon?.coordinates?.[0] ?? []) {
      const lon = numberOf(position[0]);
      const lat = numberOf(position[1]);
      if (lon === null || lat === null) {
        return null;
      }

      ring.push({ lon, lat });
    }

    const first = ring[0];
    const last = ring.at(-1);
    const open =
      ring.length > 1 && first?.lon === last?.lon && first?.lat === last?.lat
        ? ring.slice(0, -1)
        : ring;
    return open.length >= VERTICES_MIN ? { kind: 'polygon', ring: open } : null;
  }

  return null;
}

type Translate = ReturnType<typeof useTranslation>['t'];

/** The shape of a version of a zone in words, the text alternative of the map: "Círculo de 150 m", "Polígono de 8 vértices". */
export function versionShapeLabel(t: Translate, version: GeofenceVersionView | null): string {
  if (version === null) {
    return t(($) => $.page.zones.list.noVersion);
  }

  const shape = shapeOfVersion(version);
  if (shape === null) {
    return t(($) => $.page.zones.list.unknownShape);
  }

  return shape.kind === 'circle'
    ? t(($) => $.page.zones.list.circle, { radius: shape.radiusM.toLocaleString('es-MX') })
    : t(($) => $.page.zones.list.polygon, { count: shape.ring.length });
}

/** Where a shape is: the center of a circle, the middle of the box of a polygon. */
export function middleOf(shape: DrawnShape): LngLat {
  if (shape.kind === 'circle') {
    return shape.center;
  }

  const lons = shape.ring.map((point) => point.lon);
  const lats = shape.ring.map((point) => point.lat);
  return {
    lon: (Math.min(...lons) + Math.max(...lons)) / 2,
    lat: (Math.min(...lats) + Math.max(...lats)) / 2,
  };
}

/**
 * Every zone of a work site (07: GET /work-sites/{workSiteId}/geofences, all its pages), only the active ones unless `includeInactive`. A work site has
 * a few zones (a building and its parking lot), so the list and the map read them all. Its key starts with the key of the list, so saving or
 * deactivating a zone, which invalidate that key, read them again.
 */
export function useSiteZones(workSiteId: string, includeInactive: boolean) {
  const params = includeInactive ? {} : { status: 'Active' };
  return usePages<GeofenceView>({
    queryKey: [...getGeofencesListQueryKey(workSiteId, { ...params, limit: PAGE_SIZE }), 'all'],
    fetchPage: (cursor, signal) =>
      geofencesList(workSiteId, pageParams(params, cursor), { signal }),
  });
}

/** What the form of a zone leaves to the list when it saves one: its name, and whether it is new, for the message of the list. */
export interface ZoneSavedState {
  zone: { name: string; created: boolean };
}

export function zoneSavedOf(state: unknown): ZoneSavedState['zone'] | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const zone = (state as { zone?: unknown }).zone;
  return typeof zone === 'object' &&
    zone !== null &&
    typeof (zone as { name?: unknown }).name === 'string' &&
    typeof (zone as { created?: unknown }).created === 'boolean'
    ? (zone as ZoneSavedState['zone'])
    : null;
}

/** The words of the confirmation of the identity on the pages of the zones (07 §2.2: saving or deactivating a zone asks for a recent one). */
export function useReauthTexts() {
  const { t } = useTranslation();
  return {
    title: t(($) => $.page.zones.reauth.title),
    body: t(($) => $.page.zones.reauth.body),
    expired: t(($) => $.page.zones.reauth.expired),
  };
}
