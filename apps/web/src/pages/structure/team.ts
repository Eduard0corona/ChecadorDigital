import {
  getTeamsGetQueryKey,
  getTeamsListQueryKey,
  teamsGet,
  teamsList,
  type ApiProblem,
  type TeamView,
} from '@jornada/api-client';
import { useQuery } from '@tanstack/react-query';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import { STRUCTURE } from './department';

/** Where the teams of the tenant are listed (UX-094). */
export const TEAMS = `${STRUCTURE}/equipos`;

/** Where a new team is created. */
export const NEW_TEAM = `${TEAMS}/nuevo`;

/** Where a team is changed. */
export const editTeamPath = (teamId: string) => `${TEAMS}/${encodeURIComponent(teamId)}/editar`;

/** Where the members of a team are listed. */
export const teamMembersPath = (teamId: string) =>
  `${TEAMS}/${encodeURIComponent(teamId)}/miembros`;

/** A team read from the API (07: GET /teams/{teamId}), shared by its form and the pages of its members. */
export function useTeam(teamId: string) {
  return useQuery<TeamView, ApiProblem>({
    queryKey: getTeamsGetQueryKey(teamId),
    queryFn: ({ signal }) => teamsGet(teamId, { signal }),
  });
}

/** What the form of a team leaves to the list when it saves one: its name, and whether it is new, for the message of the page. */
export interface TeamSavedState {
  team: { name: string; created: boolean };
}

export function teamSavedOf(state: unknown): TeamSavedState['team'] | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const team = (state as { team?: unknown }).team;
  return typeof team === 'object' &&
    team !== null &&
    typeof (team as { name?: unknown }).name === 'string' &&
    typeof (team as { created?: unknown }).created === 'boolean'
    ? (team as TeamSavedState['team'])
    : null;
}

/** Every team of the tenant (07: GET /teams, all its pages), for their names: the scope of a role of human resources may be a team (UX-098). */
export function useAllTeams() {
  return usePages<TeamView>({
    queryKey: [...getTeamsListQueryKey({ limit: PAGE_SIZE }), 'all'],
    fetchPage: (cursor, signal) => teamsList(pageParams({}, cursor), { signal }),
  });
}
