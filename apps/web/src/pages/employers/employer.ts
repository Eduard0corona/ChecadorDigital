import {
  employersGet,
  getEmployersGetQueryKey,
  type ApiProblem,
  type EmployerView,
} from '@jornada/api-client';
import { useQuery } from '@tanstack/react-query';

/** Where the employers are listed (UX-091). */
export const EMPLOYERS = '/configuracion/razones-sociales';

/** Where an employer is changed. */
export const editPath = (employerId: string) =>
  `${EMPLOYERS}/${encodeURIComponent(employerId)}/editar`;

/** Where the registrations of an employer with the IMSS are listed (UX-091). */
export const registrationsPath = (employerId: string) =>
  `${EMPLOYERS}/${encodeURIComponent(employerId)}/registros-patronales`;

/** The permission of the writes on the employers (07: POST and PUT /employers and the deactivation, "ADM"); reading needs Organization.View. */
export const MANAGE_PERMISSION = 'Employer.Manage';

/** The two types of person of an employer (06 `PersonType`). */
export const PERSON_TYPES = ['Moral', 'Physical'] as const;
export type PersonType = (typeof PERSON_TYPES)[number];

/** The two labour jurisdictions (06 `Jurisdiction`). */
export const JURISDICTIONS = ['Federal', 'Local'] as const;
export type Jurisdiction = (typeof JURISDICTIONS)[number];

/** The INEGI codes of the states, "01" to "32", in the order of the catalogue. */
export const STATE_CODES = [
  '01',
  '02',
  '03',
  '04',
  '05',
  '06',
  '07',
  '08',
  '09',
  '10',
  '11',
  '12',
  '13',
  '14',
  '15',
  '16',
  '17',
  '18',
  '19',
  '20',
  '21',
  '22',
  '23',
  '24',
  '25',
  '26',
  '27',
  '28',
  '29',
  '30',
  '31',
  '32',
] as const;
export type StateCode = (typeof STATE_CODES)[number];

export const isStateCode = (value: string | null): value is StateCode =>
  (STATE_CODES as readonly (string | null)[]).includes(value);

export const isPersonType = (value: string): value is PersonType =>
  (PERSON_TYPES as readonly string[]).includes(value);

export const isJurisdiction = (value: string): value is Jurisdiction =>
  (JURISDICTIONS as readonly string[]).includes(value);

const LETTERS = /^[A-ZÑ&]+$/;
const HOMOCLAVE = /^[A-Z0-9]{3}$/;
const SIX_DIGITS = /^\d{6}$/;

/** Whether `yyyymmdd` is a day that exists. */
function exists(year: number, month: number, day: number): boolean {
  const leap = (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0;
  const days = [31, leap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
  return month >= 1 && month <= 12 && day >= 1 && day <= (days[month - 1] ?? 0);
}

/**
 * Whether an RFC fits its type of person (RF-ADM-002 CA1), as the API checks it (`Rfc.IsValid`): three letters for a legal person or four for a natural
 * one (Ñ and & count as letters), the date of constitution or birth as AAMMDD that exists in some century, and a homoclave of three letters or digits.
 * The check digit is not recomputed: the SAT verifies it. It expects the RFC in upper case.
 */
export function isValidRfc(rfc: string, personType: PersonType): boolean {
  const letters = personType === 'Moral' ? 3 : 4;
  if (rfc.length !== letters + 9 || !LETTERS.test(rfc.slice(0, letters))) {
    return false;
  }

  const date = rfc.slice(letters, letters + 6);
  if (!SIX_DIGITS.test(date)) {
    return false;
  }

  const year = Number(date.slice(0, 2));
  const month = Number(date.slice(2, 4));
  const day = Number(date.slice(4, 6));
  if (!exists(2000 + year, month, day) && !exists(1900 + year, month, day)) {
    return false;
  }

  return HOMOCLAVE.test(rfc.slice(letters + 6));
}

const REGISTRATION_NUMBER = /^[A-Z0-9]\d{10}$/;

/**
 * Whether a number of a registration with the IMSS has the form the API accepts (`StructureVocabulary.RegistrationNumber`): 11 characters, the first a
 * letter or a digit and the other ten digits. The check digit is not recomputed: the IMSS verifies it. It expects the number in upper case.
 */
export const isValidRegistrationNumber = (number: string) => REGISTRATION_NUMBER.test(number);

/** An employer read from the API (07: GET /employers/{employerId}), for its form and its registrations. */
export function useEmployer(employerId: string) {
  return useQuery<EmployerView, ApiProblem>({
    queryKey: getEmployersGetQueryKey(employerId),
    queryFn: ({ signal }) => employersGet(employerId, { signal }),
  });
}

/** What the form of an employer leaves to the list when it saves one: its name, and whether it is new, for the message of the list. */
export interface EmployerSavedState {
  employer: { name: string; created: boolean };
}

export function savedOf(state: unknown): EmployerSavedState['employer'] | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const employer = (state as { employer?: unknown }).employer;
  return typeof employer === 'object' &&
    employer !== null &&
    typeof (employer as { name?: unknown }).name === 'string' &&
    typeof (employer as { created?: unknown }).created === 'boolean'
    ? (employer as EmployerSavedState['employer'])
    : null;
}

/** What the form of a registration leaves to the list when it saves one: its number, for the message of the list. */
export interface RegistrationSavedState {
  registration: { number: string };
}

export function registrationSavedOf(state: unknown): string | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const registration = (state as { registration?: unknown }).registration;
  return typeof registration === 'object' &&
    registration !== null &&
    typeof (registration as { number?: unknown }).number === 'string'
    ? (registration as RegistrationSavedState['registration']).number
    : null;
}
