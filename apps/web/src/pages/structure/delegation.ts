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

/** The permission of the three operations of the delegations (07 API-Approvals: `GET`, `POST /approval-delegations`, `POST /{id}/end`). */
export const DELEGATION_PERMISSION = 'Approval.Decide';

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
