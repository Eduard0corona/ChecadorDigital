import {
  getPolicyGroupsGetQueryKey,
  policyGroupsGet,
  serverNow,
  type ApiProblem,
  type PolicyGroupView,
} from '@jornada/api-client';
import { useQuery } from '@tanstack/react-query';

/** Where the groups of policies are listed. */
export const GROUPS = '/configuracion/politicas/grupos';

/** Where the members of a group are listed. */
export const membersPath = (groupId: string) => `${GROUPS}/${encodeURIComponent(groupId)}/miembros`;

/** A group of policies read from the API (07: GET /policy-groups/{policyGroupId}), shared by its form and the pages of its members. */
export function usePolicyGroup(groupId: string) {
  return useQuery<PolicyGroupView, ApiProblem>({
    queryKey: getPolicyGroupsGetQueryKey(groupId),
    queryFn: ({ signal }) => policyGroupsGet(groupId, { signal }),
  });
}

/** Today in the zone of the browser, as an ISO date (`yyyy-mm-dd`): the day whose members a change reaches, and the first day of a new member. */
export function todayOf(now: Date): string {
  const parts = new Intl.DateTimeFormat('en-US', {
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).formatToParts(now);
  const part = (type: Intl.DateTimeFormatPartTypes) =>
    parts.find((item) => item.type === type)?.value ?? '';
  return `${part('year')}-${part('month')}-${part('day')}`;
}

/** Today by the clock of the server (the `Date` header of the API, never the clock of the device, which may be ahead or behind) in the zone of the browser. */
export function serverToday(): string {
  return todayOf(new Date(serverNow()));
}
