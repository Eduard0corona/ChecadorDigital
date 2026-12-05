import { serverNow } from '@jornada/api-client';
import { localDateOf } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { useWorkSites } from '../employers/EmployerRegistrationsPage';
import { useAllEmployers } from '../sites/WorkSitesPage';
import { useAllDepartments } from '../structure/department';
import { useAllTeams } from '../structure/team';

/** The permission that reads and changes the roles of the people (07 API-Admin-Policies: `Role.Manage`, only the administrator). */
export const ROLES_PERMISSION = 'Role.Manage';

/** Where the people of the tenant are listed with their roles (UX-098, "Usuarios"). */
export const ROLES = '/configuracion/roles';

/** Where the roles of one person are shown, with their history. */
export const userRolesPath = (userId: string) => `${ROLES}/${encodeURIComponent(userId)}`;

/** The roles of the organization that an assignment may give (`RoleAssignmentRules.Scopes` of the API). */
export const ROLE_CODES = [
  'Employee',
  'HrGeneralist',
  'TenantAdmin',
  'Payroll',
  'Auditor',
  'DeviceAdmin',
  'ExecutiveViewer',
] as const;
export type RoleCode = (typeof ROLE_CODES)[number];
export const isRoleCode = (value: string): value is RoleCode =>
  (ROLE_CODES as readonly string[]).includes(value);

/** The scopes of an assignment (`AssignmentScope` of the API): the whole tenant, one unit, or the own records. */
export const SCOPE_TYPES = [
  'Tenant',
  'Employer',
  'WorkSite',
  'Department',
  'Team',
  'Self',
] as const;
export type ScopeType = (typeof SCOPE_TYPES)[number];
export const isScopeType = (value: string): value is ScopeType =>
  (SCOPE_TYPES as readonly string[]).includes(value);

/** The scopes each role takes (`RoleAssignmentRules.Scopes` of the API), in the order the form offers them. */
export const ROLE_SCOPES: Readonly<Record<RoleCode, readonly ScopeType[]>> = {
  Employee: ['Self'],
  HrGeneralist: ['Tenant', 'Employer', 'WorkSite', 'Department', 'Team'],
  TenantAdmin: ['Tenant'],
  Payroll: ['Tenant', 'Employer'],
  Auditor: ['Tenant', 'Employer', 'WorkSite'],
  DeviceAdmin: ['Tenant', 'WorkSite'],
  ExecutiveViewer: ['Tenant', 'Employer', 'WorkSite', 'Department'],
};

/** The role that always carries a last day (05 §8.5: the access of an auditor ends). */
export const BOUNDED_ROLE: RoleCode = 'Auditor';

/** Whether a scope names a unit (an employer, a work site, a department or a team) and not the whole tenant or the own records. */
export const hasUnit = (scope: ScopeType) => scope !== 'Tenant' && scope !== 'Self';

/** The zone where the days of the roles start and end (`AssignedRolesReader.ValidityZone` of the API). */
export const ROLES_ZONE = 'America/Mexico_City';

/** Today in the zone of the roles by the clock of the server: the first day a new role may take (the API refuses an earlier one). */
export function rolesToday(): string {
  return localDateOf(new Date(serverNow()).toISOString(), ROLES_ZONE);
}

/** The states of the membership of a person in the tenant (`MembershipStatus`), in the order of the filter. */
export const MEMBERSHIP_STATUSES = ['Active', 'Invited', 'Suspended', 'Revoked'] as const;
export type MembershipStatus = (typeof MEMBERSHIP_STATUSES)[number];
export const isMembershipStatus = (value: string): value is MembershipStatus =>
  (MEMBERSHIP_STATUSES as readonly string[]).includes(value);

/** The states of an assignment as the API computes them for today. */
export const ASSIGNMENT_STATUSES = ['Active', 'Scheduled', 'Ended', 'Revoked'] as const;
export type AssignmentStatus = (typeof ASSIGNMENT_STATUSES)[number];
export const isAssignmentStatus = (value: string): value is AssignmentStatus =>
  (ASSIGNMENT_STATUSES as readonly string[]).includes(value);

/** What an assignment names of its scope. */
export interface Scoped {
  scopeType: string;
  scopeId: string | null;
}

/**
 * The scope of an assignment in words: the whole organization, the own records, or the kind and the name of its unit. The units are read whole
 * (every employer, work site, department and team, active and inactive, because a role may keep a unit that was deactivated). A name not known yet
 * says why instead of showing an identifier: it is still being read, its reading failed (`failed` offers to read it again), or the unit is not listed.
 */
export function useScopeLabel() {
  const { t } = useTranslation();
  const employers = useAllEmployers();
  const sites = useWorkSites();
  const departments = useAllDepartments();
  const teams = useAllTeams();
  const sources = {
    Employer: {
      query: employers.query,
      names: new Map(employers.items.map((item) => [item.id, item.legalName])),
    },
    WorkSite: {
      query: sites.query,
      names: new Map(sites.items.map((item) => [item.id, item.name])),
    },
    Department: {
      query: departments.query,
      names: new Map(departments.items.map((item) => [item.id, item.name])),
    },
    Team: { query: teams.query, names: new Map(teams.items.map((item) => [item.id, item.name])) },
  };
  const failed = Object.values(sources).find((source) => source.query.isError)?.query ?? null;

  const label = ({ scopeType, scopeId }: Scoped): string => {
    if (scopeType === 'Tenant' || scopeType === 'Self') {
      return t(($) => $.page.roles.scopes[scopeType]);
    }

    if (
      scopeType !== 'Employer' &&
      scopeType !== 'WorkSite' &&
      scopeType !== 'Department' &&
      scopeType !== 'Team'
    ) {
      return scopeType;
    }

    const source = sources[scopeType];
    const known = scopeId === null ? undefined : source.names.get(scopeId);
    const name =
      known ??
      (source.query.isError
        ? t(($) => $.page.roles.unreadName)
        : source.query.isPending || source.query.hasNextPage
          ? t(($) => $.page.roles.loadingName)
          : t(($) => $.page.roles.unknownName));
    return t(($) => $.page.roles.scopes[scopeType], { name });
  };

  const retry = () => {
    for (const source of Object.values(sources)) {
      if (source.query.isError) {
        void source.query.refetch();
      }
    }
  };

  return { label, failed, retry };
}
