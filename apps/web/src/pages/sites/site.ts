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
 * The zone the API suggests for a work site by its state when none is chosen and its municipality has no zone of its own (`MexicanTimeZones.Suggest`,
 * RF-ADM-003 CA1: an address in Hermosillo suggests America/Hermosillo): the zone of most of each state. The API stores the zone it suggests, so this table only tells the person which one it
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

/**
 * The municipalities whose zone differs from the one of their state, by their INEGI code (the API's `MexicanTimeZones.Exceptions`, BLK-F1-010 part
 * 10c-1, from the database of time zones 2026f): the border of Coahuila, Nuevo León and Tamaulipas (America/Matamoros) and of Chihuahua
 * (America/Ciudad_Juarez, America/Ojinaga), and Bahía de Banderas (America/Bahia_Banderas). The same table, municipality by municipality.
 */
const BY_MUNICIPALITY: Partial<Record<string, Zone>> = {
  '05002': 'America/Matamoros', // Acuña
  '05003': 'America/Matamoros', // Allende
  '05012': 'America/Matamoros', // Guerrero
  '05013': 'America/Matamoros', // Hidalgo
  '05014': 'America/Matamoros', // Jiménez
  '05019': 'America/Matamoros', // Morelos
  '05022': 'America/Matamoros', // Nava
  '05023': 'America/Matamoros', // Ocampo
  '05025': 'America/Matamoros', // Piedras Negras
  '05037': 'America/Matamoros', // Villa Unión
  '05038': 'America/Matamoros', // Zaragoza
  '08005': 'America/Ciudad_Juarez', // Ascensión
  '08015': 'America/Ojinaga', // Coyame del Sotol
  '08028': 'America/Ciudad_Juarez', // Guadalupe
  '08035': 'America/Ciudad_Juarez', // Janos
  '08037': 'America/Ciudad_Juarez', // Juárez
  '08042': 'America/Ojinaga', // Manuel Benavides
  '08052': 'America/Ojinaga', // Ojinaga
  '08053': 'America/Ciudad_Juarez', // Praxedis G. Guerrero
  '18020': 'America/Bahia_Banderas', // Bahía de Banderas
  '19005': 'America/Matamoros', // Anáhuac
  '28007': 'America/Matamoros', // Camargo
  '28014': 'America/Matamoros', // Guerrero
  '28015': 'America/Matamoros', // Gustavo Díaz Ordaz
  '28022': 'America/Matamoros', // Matamoros
  '28024': 'America/Matamoros', // Mier
  '28025': 'America/Matamoros', // Miguel Alemán
  '28027': 'America/Matamoros', // Nuevo Laredo
  '28032': 'America/Matamoros', // Reynosa
  '28033': 'America/Matamoros', // Río Bravo
  '28040': 'America/Matamoros', // Valle Hermoso
};

/** The zone of a municipality of the state given when it differs from the one of the state, or null (also for a municipality of another state). */
export function municipalityZone(
  stateCode: string,
  municipalityCode: string | null | undefined,
): Zone | null {
  return isStateCode(stateCode) && municipalityCode?.startsWith(stateCode) === true
    ? (BY_MUNICIPALITY[municipalityCode] ?? null)
    : null;
}

/**
 * The zone suggested for a state and, when known, its municipality (`MexicanTimeZones.Suggest`): the one of the municipality where it differs from the
 * state, the one of the state otherwise; null while no state is chosen.
 */
export function suggestedZone(stateCode: string, municipalityCode?: string | null): Zone | null {
  return isStateCode(stateCode)
    ? (municipalityZone(stateCode, municipalityCode) ?? SUGGESTED[stateCode])
    : null;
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
