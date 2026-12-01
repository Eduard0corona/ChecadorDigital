import type { StatusName } from '@jornada/tokens';

/**
 * Example data of the reference page: what a list of the API would answer (07 §1.5), generated here so the page needs no backend. Nothing here is a
 * person: the names are numbers.
 */
export interface SampleRecord {
  id: string;
  folio: string;
  worker: string;
  instantUtc: string;
  captureZone: string;
  status: StatusName;
  employer: string;
  site: string;
}

/** The first day of the week of the example tenant (in the product it comes from the regulatory catalog, `week_start_day`). */
export const sampleWeekStartDay = 1;

/** The zone of reference of the example work sites. */
export const sampleReferenceZone = 'America/Mexico_City';

export const sampleEmployers = [
  { value: 'e1', label: 'Comercial del Norte' },
  { value: 'e2', label: 'Servicios del Bajío' },
];

export const sampleSites = [
  { value: 's1', label: 'Monterrey Centro' },
  { value: 's2', label: 'Tijuana Otay' },
  { value: 's3', label: 'León Industrial' },
];

const statuses: StatusName[] = [
  'valid',
  'valid',
  'valid',
  'review',
  'pending',
  'corrected',
  'incomplete',
  'dispute',
  'invalid',
  'danger',
];

/** 240 records of one week, in a fixed order: the page is the same in every capture. */
export const sampleRecords: SampleRecord[] = Array.from({ length: 240 }, (_, index) => {
  const site = sampleSites[index % sampleSites.length] ?? sampleSites[0];
  const minutes = 7 * 60 + ((index * 7) % 180);
  const day = 9 + (index % 5);
  return {
    id: `r${String(index + 1).padStart(4, '0')}`,
    folio: `J-2026-${String(100000 + index * 37).padStart(6, '0')}`,
    worker: `Trabajador ${String((index % 60) + 1).padStart(3, '0')}`,
    instantUtc: new Date(
      Date.UTC(2026, 10, day, 6 + Math.floor(minutes / 60), minutes % 60),
    ).toISOString(),
    captureZone: site?.value === 's2' ? 'America/Tijuana' : 'America/Mexico_City',
    status: statuses[index % statuses.length] ?? 'valid',
    employer: index % 3 === 0 ? 'e2' : 'e1',
    site: site?.value ?? 's1',
  };
});
