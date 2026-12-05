import type { EmployeeSummary } from '@jornada/api-client';
import { PEOPLE } from './person';

/** Where the printed invitations of the chosen workers are issued and printed (BLK-F1-009 part 9c). */
export const PRINT_INVITATIONS = `${PEOPLE}/invitaciones/imprimir`;

/** 07 POST /invitations/print: from 1 to 100 workers a print (part 9b). */
export const MAX_PRINTED = 100;

/** A worker chosen in the list: their id, for the API, and their name, for the page and its messages. */
export interface ChosenWorker {
  id: string;
  name: string;
}

/** What the list leaves to the page of the sheets: the workers chosen, in the order they were chosen. */
export interface PrintInvitationsState {
  workers: ChosenWorker[];
}

/**
 * Whether a worker of the list can get a printed invitation: one in force who does not mark only at a kiosk (RF-ADM-006 CA1: without e-mail nor
 * mobile there is no account to activate). The API refuses the others, and one who already activated, which the list does not know yet.
 */
export const canInvite = (person: EmployeeSummary) =>
  person.status === 'Active' && !person.usesKioskOnly;

/** The chosen workers of the state of the route, or null when it brings none (the page was opened by its address). */
export function chosenWorkersOf(state: unknown): ChosenWorker[] | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const workers = (state as { workers?: unknown }).workers;
  if (!Array.isArray(workers) || workers.length === 0) {
    return null;
  }

  const valid = workers.filter(
    (item): item is ChosenWorker =>
      typeof item === 'object' &&
      item !== null &&
      typeof (item as { id?: unknown }).id === 'string' &&
      typeof (item as { name?: unknown }).name === 'string',
  );
  return valid.length === workers.length ? valid : null;
}
