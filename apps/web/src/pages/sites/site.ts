import {
  getWorkSitesGetQueryKey,
  workSitesGet,
  type ApiProblem,
  type WorkSiteView,
} from '@jornada/api-client';
import { useQuery } from '@tanstack/react-query';
import { isStateCode, type StateCode } from '../address';

/** Where the work sites are listed (UX-092). */
export const SITES = '/configuracion/centros';

/** Where a work site is changed. */
export const editPath = (workSiteId: string) => `${SITES}/${encodeURIComponent(workSiteId)}/editar`;

/** The permission of the writes on the work sites (07: POST and PUT /work-sites and the deactivation, "ADM, HR"); reading needs Organization.View. */
export const MANAGE_PERMISSION = 'Organization.Manage';

/** The kinds of a work site (RF-ADM-003; the API's `WorkSiteKinds`). */
export const KINDS = ['Office', 'Plant', 'Store', 'Warehouse', 'Site', 'Other'] as const;
export type Kind = (typeof KINDS)[number];

export const isKind = (value: string): value is Kind =>
  (KINDS as readonly string[]).includes(value);

/**
 * The IANA zones of Mexico (the API's `MexicoTimeZones`, the zones of zone1970.tab in Mexico), in the order of the catalogue: the only zones of a work
 * site. A zone the API holds and this list does not (a newer database of time zones) is still shown as the API names it.
 */
export const ZONES = [
  'America/Mexico_City',
  'America/Cancun',
  'America/Merida',
  'America/Monterrey',
  'America/Matamoros',
  'America/Chihuahua',
  'America/Ciudad_Juarez',
  'America/Ojinaga',
  'America/Mazatlan',
  'America/Bahia_Banderas',
  'America/Hermosillo',
  'America/Tijuana',
] as const;
export type Zone = (typeof ZONES)[number];

export const isZone = (value: string): value is Zone =>
  (ZONES as readonly string[]).includes(value);

/**
 * The zone the API suggests for a work site by its state when none is chosen (`MexicanTimeZones.Suggest`, RF-ADM-003 CA1: an address in Hermosillo
 * suggests America/Hermosillo): the zone of most of each state. The API stores the zone it suggests, so this table only tells the person which one it
 * will be; it is the same table, state by state.
 */
const SUGGESTED: Record<StateCode, Zone> = {
  '01': 'America/Mexico_City',
  '02': 'America/Tijuana',
  '03': 'America/Mazatlan',
  '04': 'America/Merida',
  '05': 'America/Monterrey',
  '06': 'America/Mexico_City',
  '07': 'America/Mexico_City',
  '08': 'America/Chihuahua',
  '09': 'America/Mexico_City',
  '10': 'America/Monterrey',
  '11': 'America/Mexico_City',
  '12': 'America/Mexico_City',
  '13': 'America/Mexico_City',
  '14': 'America/Mexico_City',
  '15': 'America/Mexico_City',
  '16': 'America/Mexico_City',
  '17': 'America/Mexico_City',
  '18': 'America/Mazatlan',
  '19': 'America/Monterrey',
  '20': 'America/Mexico_City',
  '21': 'America/Mexico_City',
  '22': 'America/Mexico_City',
  '23': 'America/Cancun',
  '24': 'America/Mexico_City',
  '25': 'America/Mazatlan',
  '26': 'America/Hermosillo',
  '27': 'America/Mexico_City',
  '28': 'America/Monterrey',
  '29': 'America/Mexico_City',
  '30': 'America/Mexico_City',
  '31': 'America/Merida',
  '32': 'America/Mexico_City',
};

/** The zone suggested for a state, or null while no state is chosen. */
export function suggestedZone(stateCode: string): Zone | null {
  return isStateCode(stateCode) ? SUGGESTED[stateCode] : null;
}

const CODE = /^[A-Z0-9][A-Z0-9_-]{0,31}$/;

/** Whether a code of a work site has the form the API accepts (`StructureVocabulary.StructureCode`): 1 to 32 upper-case letters, digits, - or _. */
export const isValidSiteCode = (code: string) => CODE.test(code);

/** A work site read from the API (07: GET /work-sites/{workSiteId}), for its form. */
export function useWorkSite(workSiteId: string) {
  return useQuery<WorkSiteView, ApiProblem>({
    queryKey: getWorkSitesGetQueryKey(workSiteId),
    queryFn: ({ signal }) => workSitesGet(workSiteId, { signal }),
  });
}

/** What the form of a work site leaves to the list when it saves one: its name, and whether it is new, for the message of the list. */
export interface SiteSavedState {
  site: { name: string; created: boolean };
}

export function siteSavedOf(state: unknown): SiteSavedState['site'] | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const site = (state as { site?: unknown }).site;
  return typeof site === 'object' &&
    site !== null &&
    typeof (site as { name?: unknown }).name === 'string' &&
    typeof (site as { created?: unknown }).created === 'boolean'
    ? (site as SiteSavedState['site'])
    : null;
}
