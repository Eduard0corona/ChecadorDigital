import {
  employeeAssignmentsList,
  employeesGet,
  getEmployeeAssignmentsListQueryKey,
  getEmployeesGetQueryKey,
  type ApiProblem,
  type AssignmentHistory,
  type EmployeeView,
} from '@jornada/api-client';
import { useQuery } from '@tanstack/react-query';

/** Where the workers are listed (UX-077) and where a new one is registered. */
export const PEOPLE = '/personas';
export const NEW_PERSON = `${PEOPLE}/nuevo`;

/** The record of a worker (UX-078): its personal data, and its labour data in the tab "Laboral". */
export const personPath = (employeeId: string) => `${PEOPLE}/${encodeURIComponent(employeeId)}`;
export const workPath = (employeeId: string) => `${personPath(employeeId)}/laboral`;
/** Where the adscription of a worker changes from a day (UX-078, "Laboral"). */
export const assignmentChangePath = (employeeId: string) => `${workPath(employeeId)}/adscripcion`;
/** The policies of a worker (UX-078, "Políticas"): their rule of verification and the method alternative to the photo (D27). */
export const policiesPath = (employeeId: string) => `${personPath(employeeId)}/politicas`;
/** The movements of a worker (UX-078, "Movimientos"): the termination, and where it is registered. */
export const movesPath = (employeeId: string) => `${personPath(employeeId)}/movimientos`;
export const terminationPath = (employeeId: string) => `${movesPath(employeeId)}/baja`;
export const transferPath = (employeeId: string) => `${movesPath(employeeId)}/transferencia`;
export const rehirePath = (employeeId: string) => `${movesPath(employeeId)}/reingreso`;

/**
 * The record of a worker with their personal data, their labour relation and their adscription of today (07: GET /employees/{employeeId}, with
 * Organization.Manage and the scope of the person). It carries the CURP, the RFC and the NSS in the clear, so only the record reads it, never a list.
 */
export function useEmployee(employeeId: string) {
  return useQuery<EmployeeView, ApiProblem>({
    queryKey: getEmployeesGetQueryKey(employeeId),
    queryFn: ({ signal }) => employeesGet(employeeId, { signal }),
  });
}

/** The adscriptions of a worker by their first day, each with its work site, department, position and days (07: GET /employees/{employeeId}/assignments). */
export function useAssignments(employeeId: string) {
  return useQuery<AssignmentHistory, ApiProblem>({
    queryKey: getEmployeeAssignmentsListQueryKey(employeeId),
    queryFn: ({ signal }) => employeeAssignmentsList(employeeId, { signal }),
  });
}

/** What the change of an adscription leaves to the record when it saves one: its first day, for the message of "Laboral". */
export interface AssignmentSavedState {
  assignment: { from: string };
}

export function assignmentSavedOf(state: unknown): string | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const assignment = (state as { assignment?: unknown }).assignment;
  return typeof assignment === 'object' &&
    assignment !== null &&
    typeof (assignment as { from?: unknown }).from === 'string'
    ? (assignment as AssignmentSavedState['assignment']).from
    : null;
}

/** What the termination leaves to the record when it registers one: the last day worked, for the message of "Movimientos". */
export interface TerminatedState {
  terminated: { lastDay: string };
}

export function terminatedOf(state: unknown): string | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const terminated = (state as { terminated?: unknown }).terminated;
  return typeof terminated === 'object' &&
    terminated !== null &&
    typeof (terminated as { lastDay?: unknown }).lastDay === 'string'
    ? (terminated as TerminatedState['terminated']).lastDay
    : null;
}

/** What a rehire or a transfer leaves to the record when it saves one: which move it was and the first day of the new relation. */
export interface MovedState {
  moved: { move: 'rehire' | 'transfer'; from: string };
}

export function movedOf(state: unknown): MovedState['moved'] | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const moved = (state as { moved?: unknown }).moved;
  if (typeof moved !== 'object' || moved === null) {
    return null;
  }

  const { move, from } = moved as { move?: unknown; from?: unknown };
  return (move === 'rehire' || move === 'transfer') && typeof from === 'string'
    ? { move, from }
    : null;
}

/**
 * The reasons of a termination (`EmployeeVocabulary.TerminationReasons`, BLK-F1-002 §5): plain categories for the reports, never the legal
 * qualification of a dismissal. `EmployerTransfer` is written by the system when a transfer closes a relation, so it is never offered.
 */
export const TERMINATION_REASONS = [
  'Resignation',
  'Dismissal',
  'MutualAgreement',
  'EndOfTerm',
  'Retirement',
  'Death',
  'Other',
] as const;
export type TerminationReason = (typeof TERMINATION_REASONS)[number];
/** The reason the system writes in a relation that a transfer to another employer closed. */
export const EMPLOYER_TRANSFER = 'EmployerTransfer';

export const isTerminationReason = (value: string): value is TerminationReason =>
  (TERMINATION_REASONS as readonly string[]).includes(value);

/** The permission of reading and registering workers (07: GET and POST /employees, "HR, ADM"). */
export const MANAGE_PERMISSION = 'Organization.Manage';

/** The statuses of a worker that the API filters by (`EmployeeVocabulary.EmployeeStatuses`). */
export const STATUSES = ['Active', 'Terminated'] as const;
export type Status = (typeof STATUSES)[number];

export const isStatus = (value: string): value is Status =>
  (STATUSES as readonly string[]).includes(value);

/** How often a worker is paid (`EmployeeVocabulary.PayPeriodFrequencies`), in the order of the API. */
export const PAY_PERIODS = ['Weekly', 'Biweekly14', 'Semimonthly', 'Monthly'] as const;
export type PayPeriod = (typeof PAY_PERIODS)[number];

/** The longest name of a person and position the API keeps (`OrganizationDbContext.PersonNameMaxLength` and `PositionMaxLength`). */
export const NAME_MAX = 100;
export const POSITION_MAX = 120;

const EMPLOYEE_NUMBER = /^[A-Z0-9][A-Z0-9_./-]{0,31}$/;

/** Whether an employee number has the form the API accepts (`EmployeeVocabulary.EmployeeNumber`): 1 to 32 capitals, digits, -, _, . or /. */
export const isValidEmployeeNumber = (number: string) => EMPLOYEE_NUMBER.test(number);

const NSS = /^[0-9]{11}$/;

/** Whether an NSS has the form the API accepts (`EmployeeVocabulary.NssDigits`): eleven digits; the check digit is the IMSS's to verify. */
export const isValidNss = (nss: string) => NSS.test(nss);

const PHONE = /^\+[1-9][0-9]{7,14}$/;

/**
 * A mobile phone as the API keeps it (E.164, `EmployeeVocabulary.Phone`): the spaces, hyphens, dots and parentheses the person writes are dropped,
 * and ten digits alone are a number of Mexico (+52). Anything else is returned as written, so the check says what is wrong with it.
 */
export function phoneOf(text: string): string {
  const compact = text.replace(/[\s().-]/g, '');
  return /^[0-9]{10}$/.test(compact) ? `+52${compact}` : compact;
}

/** Whether a phone, as `phoneOf` leaves it, is in E.164: + and 8 to 15 digits. */
export const isValidPhone = (phone: string) => PHONE.test(phone);

/**
 * Whether a text looks like one email address: no spaces, one @ with something before it and a domain with a dot after it, up to 254 characters. The
 * API checks it again with its own parser (`EmployeeVocabulary.IsEmail`) and says so in the field if it disagrees.
 */
export const isPlausibleEmail = (email: string) =>
  email.length <= 254 && /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email);

/**
 * The shape of a CURP of RENAPO (`EmployeeVocabulary.CurpShape`): four letters, the date of birth (AAMMDD), the sex (H, M or X), the state of birth
 * (or NE born abroad), three internal consonants, a character that tells the century and the check digit.
 */
const CURP =
  /^[A-Z][AEIOUX][A-Z]{2}[0-9]{2}(0[1-9]|1[0-2])(0[1-9]|[12][0-9]|3[01])[HMX](AS|BC|BS|CC|CL|CM|CS|CH|DF|DG|GT|GR|HG|JC|MC|MN|MS|NT|NL|OC|PL|QT|QR|SP|SL|SR|TC|TS|TL|VZ|YN|ZS|NE)[B-DF-HJ-NP-TV-Z]{3}[0-9A-Z][0-9]$/;

/** The alphabet of the check digit of RENAPO: the value of each character is its position. */
const CURP_ALPHABET = '0123456789ABCDEFGHIJKLMNÑOPQRSTUVWXYZ';

/**
 * Whether a text is a well-formed CURP, by the same rule as the API (`EmployeeVocabulary.IsCurp`): its shape, a date that exists (a digit in the 17th
 * character is the 1900s, a letter the 2000s) and the check digit (the weighted sum of the first 17 characters).
 */
export function isValidCurp(curp: string): boolean {
  if (!CURP.test(curp)) {
    return false;
  }

  const century = /[0-9]/.test(curp.charAt(16)) ? 1900 : 2000;
  const year = century + Number(curp.slice(4, 6));
  const month = Number(curp.slice(6, 8));
  const day = Number(curp.slice(8, 10));
  // Day 0 of the next month is the last day of this one.
  if (day > new Date(Date.UTC(year, month, 0)).getUTCDate()) {
    return false;
  }

  let sum = 0;
  for (let index = 0; index < 17; index++) {
    sum += CURP_ALPHABET.indexOf(curp.charAt(index)) * (18 - index);
  }

  return (10 - (sum % 10)) % 10 === Number(curp.charAt(17));
}

/** What the form of a new worker leaves to the list when it registers one: the name, and whether they mark only at a kiosk. */
export interface PersonSavedState {
  person: { name: string; kioskOnly: boolean };
}

export function personSavedOf(state: unknown): PersonSavedState['person'] | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const person = (state as { person?: unknown }).person;
  return typeof person === 'object' &&
    person !== null &&
    typeof (person as { name?: unknown }).name === 'string' &&
    typeof (person as { kioskOnly?: unknown }).kioskOnly === 'boolean'
    ? (person as PersonSavedState['person'])
    : null;
}
