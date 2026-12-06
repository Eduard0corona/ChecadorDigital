import { ZonesMap, type LngLat } from '@jornada/map';
import { COUNTRY_ZOOM, MEXICO, SITE_ZOOM } from '../zones/zone';

/**
 * The map where the point of a work site is picked (UX-092 "ubicación con pin manual"; BLK-F1-010 part 10g-3): it opens at the point, or at all of
 * Mexico without one, shows it, and gives the point of each click. Its own chunk, loaded when the person opens it: the form of a work site does not
 * carry MapLibre for whoever only writes the coordinates.
 */
export function SiteLocationMap({
  point,
  onPick,
  label,
}: {
  point: LngLat | null;
  onPick: (point: LngLat) => void;
  label: string;
}) {
  return (
    <ZonesMap
      center={point ?? MEXICO}
      className="h-80 w-full rounded-card border border-border"
      label={label}
      onPick={onPick}
      point={point}
      zones={[]}
      zoom={point === null ? COUNTRY_ZOOM : SITE_ZOOM}
    />
  );
}
