import {
  approvalDelegationsList,
  getApprovalDelegationsListQueryKey,
  type ApprovalDelegationParty,
  type ApprovalDelegationView,
} from '@jornada/api-client';
import type { useTranslation } from 'react-i18next';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import { STRUCTURE } from './department';

/** Where the delegations of approvals are listed (UX-094, "Delegaciones"). */
export const DELEGATIONS = `${STRUCTURE}/delegaciones`;

/** Where a delegation is registered (UX-094, "Delegaciones"; BLK-F2-004 part 4g-2). */
export const NEW_DELEGATION = `${DELEGATIONS}/nueva`;

/** The permission of the three operations of the delegations (07 API-Approvals: `GET`, `POST /approval-delegations`, `POST /{id}/end`). */
export const DELEGATION_PERMISSION = 'Approval.Decide';

/**
 * What the form of a new delegation leaves to the list when the API registered it: the names of who delegates and who decides in their place, or that
 * it had been registered already and its answer was lost (07 §1.4: the 409 `Conflict` of its key without `Retry-After`).
 */
export type DelegationCreated = { delegator: string; delegate: string } | { before: true };

export function delegationCreatedOf(state: unknown): DelegationCreated | null {
  const created =
    typeof state === 'object' && state !== null
      ? (state as { delegationCreated?: unknown }).delegationCreated
      : undefined;
  if (typeof created !== 'object' || created === null) {
    return null;
  }

  const { delegator, delegate, before } = created as Record<string, unknown>;
  if (before === true) {
    return { before };
  }

  return typeof delegator === 'string' && typeof delegate === 'string'
    ? { delegator, delegate }
    : null;
}

/**
 * The kinds a delegation covers, in the order of `RouteSubjectKind` (06 ENT-ApprovalRoute `SubjectKind`), which the API accepts by their exact names.
 * SUPUESTO 96 of the note: 07 gives no list of them, so the web repeats the one of the API; a kind the API adds and the web does not know is shown by
 * its name and never offered.
 */
export const SUBJECT_KINDS = [
  'LateArrivalPermission',
  'EarlyDeparture',
  'HourlyLeave',
  'Vacation',
  'Leave',
  'MedicalLeave',
  'Overtime',
  'PunchCorrection',
  'OvertimeRatification',
  'Justification',
  'WorkModeException',
  'BusinessTrip',
] as const;

export type SubjectKind = (typeof SUBJECT_KINDS)[number];

export const isSubjectKind = (name: string): name is SubjectKind =>
  (SUBJECT_KINDS as readonly string[]).includes(name);

/** The kinds chosen in the order of `SUBJECT_KINDS`, whatever the order they were checked in: the same choice is the same body, and the same key. */
export const orderedKinds = (chosen: readonly string[]): SubjectKind[] =>
  SUBJECT_KINDS.filter((kind) => chosen.includes(kind));

/**
 * Where a delegation is in its days, by today: programmed (its first day is after today), current, past (its last day is before today) or ended before
 * its last day (`Ended`). The days of the API are local dates of the zone of the work site of the manager, compared as text with today in the zone of
 * the browser (SUPUESTO 97): the API decides whether it can still be ended. A state this web does not know is null.
 */
export type DelegationPhase = 'Scheduled' | 'Current' | 'Past' | 'Ended';

export function delegationPhase(
  delegation: Pick<ApprovalDelegationView, 'status' | 'startDate' | 'endDate'>,
  today: string,
): DelegationPhase | null {
  if (delegation.status === 'Ended') {
    return 'Ended';
  }

  if (delegation.status !== 'Active') {
    return null;
  }

  return delegation.startDate > today
    ? 'Scheduled'
    : delegation.endDate < today
      ? 'Past'
      : 'Current';
}

/** Whether a delegation is one of those the tab shows first (UX-094: "activas y programadas"), the ones that can still be ended. */
export const isOpen = (delegation: ApprovalDelegationView, today: string) => {
  const phase = delegationPhase(delegation, today);
  return phase === 'Scheduled' || phase === 'Current';
};

/**
 * Every delegation the person sees (07: `GET /approval-delegations`, all its pages): the API has no filter by state (SUPUESTO 98), so the tab reads them
 * all and shows the open ones unless the person asks for the rest. Its key starts with the key of the list, so a change invalidates it.
 */
export function useAllDelegations() {
  return usePages<ApprovalDelegationView>({
    queryKey: [...getApprovalDelegationsListQueryKey({ limit: PAGE_SIZE }), 'all'],
    fetchPage: (cursor, signal) => approvalDelegationsList(pageParams({}, cursor), { signal }),
  });
}

/** The name of a person of a delegation as the tenant shows it, or "Sin nombre" when Organization has none (the API never says more). */
export const partyName = (
  t: ReturnType<typeof useTranslation>['t'],
  party: ApprovalDelegationParty,
) => party.displayName ?? t(($) => $.page.structure.delegations.unnamed);
