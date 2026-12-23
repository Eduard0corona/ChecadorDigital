import {
  employeesList,
  employersList,
  getEmployeesListQueryKey,
  getEmployersListQueryKey,
  getPolicyGroupsListQueryKey,
  getShiftRotationsListQueryKey,
  getTeamsListQueryKey,
  getWorkSchedulesListQueryKey,
  getWorkSitesListQueryKey,
  policyGroupsList,
  shiftRotationsList,
  teamsList,
  workSchedulesList,
  workSitesList,
  type ShiftRotationView,
  type WorkScheduleSummary,
} from '@jornada/api-client';
import type { useTranslation } from 'react-i18next';
import { useHoldsOverOthers } from '../../app/session';
import { pageParams, PAGE_SIZE, usePages } from './paging';

/**
 * The levels a schedule is assigned to from the web (06 ENT-ScheduleAssignment), from the widest to the most specific (RN-040). Among the groups of
 * policies of a worker, the API picks the one with the highest priority (BLK-F1-005).
 */
export const ASSIGNABLE_LEVELS = [
  'Tenant',
  'Employer',
  'WorkSite',
  'Team',
  'PolicyGroup',
  'Employee',
] as const;

export type AssignableLevel = (typeof ASSIGNABLE_LEVELS)[number];

type Translate = ReturnType<typeof useTranslation>['t'];

/** A level in words ("Centro de trabajo"); one this web does not know yet is shown as the API names it. */
export function levelLabel(t: Translate, level: string): string {
  switch (level) {
    case 'Tenant':
    case 'Employer':
    case 'WorkSite':
    case 'Team':
    case 'Employee':
    case 'PolicyGroup':
      return t(($) => $.page.schedules.assignments.levels[level]);
    default:
      return level;
  }
}

/** Something an assignment names: its level and, but for the whole tenant, its id. */
export interface Target {
  targetType: string;
  targetId: string | null;
}

/** The name of a target: its name, `null` when it cannot be read (no permission, or not found), `undefined` while it is being read. */
export type TargetName = string | null | undefined;

/**
 * The names of the targets of some assignments, read from the lists of Organization (07: employers, work sites and teams with Organization.View,
 * groups of policies with Policy.View, workers with Organization.Manage). The lists are read page by page only while a name is missing, and only for
 * the levels that appear. Whoever cannot read a list sees the level without the name. The summaries of the workers carry their name and number only
 * (never the CURP, RFC or NSS of `GET /employees/{id}`). The whole tenant has no name: its level says it.
 */
export function useTargetNames(targets: readonly Target[]): (target: Target) => TargetName {
  const readsStructure = useHoldsOverOthers('Organization.View');
  const readsPolicies = useHoldsOverOthers('Policy.View');
  const readsWorkers = useHoldsOverOthers('Organization.Manage');
  const idsOf = (level: string) =>
    targets.flatMap((target) =>
      target.targetType === level && target.targetId !== null ? [target.targetId] : [],
    );
  const employers = usePagedNames(
    [...getEmployersListQueryKey({ limit: PAGE_SIZE }), 'names'],
    (cursor, signal) => employersList(pageParams({}, cursor), { signal }),
    idsOf('Employer'),
    readsStructure,
    (employer) => employer.legalName,
  );
  const workSites = usePagedNames(
    [...getWorkSitesListQueryKey({ limit: PAGE_SIZE }), 'names'],
    (cursor, signal) => workSitesList(pageParams({}, cursor), { signal }),
    idsOf('WorkSite'),
    readsStructure,
    (site) => site.name,
  );
  const teams = usePagedNames(
    [...getTeamsListQueryKey({ limit: PAGE_SIZE }), 'names'],
    (cursor, signal) => teamsList(pageParams({}, cursor), { signal }),
    idsOf('Team'),
    readsStructure,
    (team) => team.name,
  );
  const policyGroups = usePagedNames(
    [...getPolicyGroupsListQueryKey({ limit: PAGE_SIZE }), 'names'],
    (cursor, signal) => policyGroupsList(pageParams({}, cursor), { signal }),
    idsOf('PolicyGroup'),
    readsPolicies,
    (group) => group.name,
  );
  const employees = usePagedNames(
    [...getEmployeesListQueryKey({ limit: PAGE_SIZE }), 'names'],
    (cursor, signal) => employeesList(pageParams({}, cursor), { signal }),
    idsOf('Employee'),
    readsWorkers,
    (employee) => employee.displayName,
  );
  const byLevel: Partial<Record<string, PagedNames>> = {
    Employer: employers,
    WorkSite: workSites,
    Team: teams,
    PolicyGroup: policyGroups,
    Employee: employees,
  };

  return (target) => {
    const level = target.targetId === null ? undefined : byLevel[target.targetType];
    if (level === undefined || target.targetId === null) {
      return null;
    }

    return level.names.get(target.targetId) ?? (level.reading ? undefined : null);
  };
}

interface PagedNames {
  names: Map<string, string>;
  reading: boolean;
}

function usePagedNames<T extends { id: string }>(
  queryKey: readonly unknown[],
  fetchPage: (
    cursor: string | null,
    signal: AbortSignal,
  ) => Promise<{ items: T[]; nextCursor: string | null }>,
  ids: readonly string[],
  allowed: boolean,
  nameOf: (item: T) => string,
): PagedNames {
  const enabled = allowed && ids.length > 0;
  const complete = (read: readonly T[]) => ids.every((id) => read.some((item) => item.id === id));
  const { query, items } = usePages({ queryKey, fetchPage, enabled, complete });
  return {
    names: new Map(items.map((item) => [item.id, nameOf(item)])),
    // Still reading while the first page or a next one that may hold a missing name is on its way.
    reading:
      enabled && !query.isError && (query.isPending || (query.hasNextPage && !complete(items))),
  };
}

/** Every template of the tenant, for the names of the assignments and the choices of a new one. */
export function useEveryWorkSchedule() {
  return usePages<WorkScheduleSummary>({
    queryKey: [...getWorkSchedulesListQueryKey({ limit: PAGE_SIZE }), 'every'],
    fetchPage: (cursor, signal) => workSchedulesList(pageParams({}, cursor), { signal }),
  });
}

/**
 * Every rotation of the tenant, or those of a status (07: GET /shift-rotations, by name), for the choices of a new assignment. Its key starts with the
 * key of the list, so saving a rotation, which invalidates that key, reads them again.
 */
export function useEveryShiftRotation(options: { status?: 'Active'; enabled?: boolean } = {}) {
  const params = options.status === undefined ? {} : { status: options.status };
  return usePages<ShiftRotationView>({
    queryKey: [...getShiftRotationsListQueryKey({ ...params, limit: PAGE_SIZE }), 'every'],
    fetchPage: (cursor, signal) => shiftRotationsList(pageParams(params, cursor), { signal }),
    enabled: options.enabled,
  });
}

/** A choice of a field: what is sent and what is read. */
export interface Choice {
  id: string;
  label: string;
}

/**
 * The active employers, work sites, teams or groups of policies, for the target of a new assignment (07: Organization.View, or Policy.View for the
 * groups; `status=Active`), read page by page; only the list of the level chosen is read.
 */
export function useStructureChoices(level: string) {
  const employers = usePages({
    queryKey: [...getEmployersListQueryKey({ status: 'Active', limit: PAGE_SIZE }), 'choices'],
    fetchPage: (cursor, signal) =>
      employersList(pageParams({ status: 'Active' }, cursor), { signal }),
    enabled: level === 'Employer',
  });
  const workSites = usePages({
    queryKey: [...getWorkSitesListQueryKey({ status: 'Active', limit: PAGE_SIZE }), 'choices'],
    fetchPage: (cursor, signal) =>
      workSitesList(pageParams({ status: 'Active' }, cursor), { signal }),
    enabled: level === 'WorkSite',
  });
  const teams = usePages({
    queryKey: [...getTeamsListQueryKey({ status: 'Active', limit: PAGE_SIZE }), 'choices'],
    fetchPage: (cursor, signal) => teamsList(pageParams({ status: 'Active' }, cursor), { signal }),
    enabled: level === 'Team',
  });
  const policyGroups = usePages({
    queryKey: [...getPolicyGroupsListQueryKey({ status: 'Active', limit: PAGE_SIZE }), 'choices'],
    fetchPage: (cursor, signal) =>
      policyGroupsList(pageParams({ status: 'Active' }, cursor), { signal }),
    enabled: level === 'PolicyGroup',
  });
  switch (level) {
    case 'Employer':
      return {
        query: employers.query,
        choices: employers.items.map((item) => ({ id: item.id, label: item.legalName })),
      };
    case 'WorkSite':
      return {
        query: workSites.query,
        choices: workSites.items.map((item) => ({ id: item.id, label: item.name })),
      };
    case 'Team':
      return {
        query: teams.query,
        choices: teams.items.map((item) => ({ id: item.id, label: item.name })),
      };
    case 'PolicyGroup':
      return {
        query: policyGroups.query,
        choices: policyGroups.items.map((item) => ({ id: item.id, label: item.name })),
      };
    default:
      return null;
  }
}
