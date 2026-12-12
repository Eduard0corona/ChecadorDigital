import type { EmployeeSummary, InvitationView } from '@jornada/api-client';
import { PEOPLE } from './person';

/** Where the printed invitations of the chosen workers are issued and printed (BLK-F1-009 part 9c). */
export const PRINT_INVITATIONS = `${PEOPLE}/invitaciones/imprimir`;

/** Where human resources follows who has not activated their account (BLK-F1-009 part 9i-1, UX-077 "Activación"). */
export const INVITATIONS = `${PEOPLE}/invitaciones`;

/** The states of an invitation (06 ENT-Invitation; 07 GET /invitations `status`), in the order the filter offers them. */
export const INVITATION_STATUSES = ['Sent', 'Expired', 'Activated', 'Revoked'] as const;

export type InvitationStatus = (typeof INVITATION_STATUSES)[number];

export const isInvitationStatus = (value: string): value is InvitationStatus =>
  (INVITATION_STATUSES as readonly string[]).includes(value);

/** The days since the sending the filter offers (07 `olderThanDays`; 0 is any): RF-ADM-008 CA2 reads "sin activar a los 3 días". */
export const WAITING_DAYS = [0, 3, 7, 14, 30] as const;

/** The days after which an invitation still waiting is late (RF-ADM-008 CA2): the default of the list of invitations and of the column "Cuenta". */
export const LATE_AFTER_DAYS = 3;

/** Whether an invitation can be printed again: one still waiting or whose code expired. An activated one needs none, and a cancelled one was replaced. */
export const canReprint = (invitation: InvitationView) =>
  invitation.status === 'Sent' || invitation.status === 'Expired';

const DAY_MS = 24 * 60 * 60 * 1000;

/** The whole days since the invitation was sent, at the instant given (the clock of the server), never fewer than 0. */
export const daysWaiting = (invitation: { sentAt: string }, now: number) =>
  Math.max(0, Math.floor((now - Date.parse(invitation.sentAt)) / DAY_MS));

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
 * mobile there is no account to activate) and has not activated their account yet. The API refuses the others too.
 */
export const canInvite = (person: EmployeeSummary) =>
  person.status === 'Active' && !person.usesKioskOnly && person.invitation?.status !== 'Activated';

/**
 * Where the account of a worker stands (UX-077 "cuenta"; part 9i-2): who left or marks only at a kiosk first, then their invitation, the latest that
 * counts as the API chooses it. One still waiting is late after `LATE_AFTER_DAYS` whole days by the clock of the server; a state this web does not
 * know yet travels as the API names it.
 */
export type AccountState =
  | {
      kind:
        'terminated' | 'kioskOnly' | 'notInvited' | 'active' | 'invited' | 'expired' | 'revoked';
    }
  | { kind: 'late'; days: number }
  | { kind: 'other'; status: string };

export function accountState(person: EmployeeSummary, now: number): AccountState {
  if (person.status === 'Terminated') {
    return { kind: 'terminated' };
  }

  if (person.usesKioskOnly) {
    return { kind: 'kioskOnly' };
  }

  const invitation = person.invitation;
  if (invitation === null) {
    return { kind: 'notInvited' };
  }

  switch (invitation.status) {
    case 'Activated':
      return { kind: 'active' };
    case 'Expired':
      return { kind: 'expired' };
    case 'Revoked':
      return { kind: 'revoked' };
    case 'Sent': {
      const days = daysWaiting(invitation, now);
      return days >= LATE_AFTER_DAYS ? { kind: 'late', days } : { kind: 'invited' };
    }
    default:
      return { kind: 'other', status: invitation.status };
  }
}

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
