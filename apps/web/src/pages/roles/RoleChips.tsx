import type { RoleAssignmentView } from '@jornada/api-client';
import { formatLocalDate } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { isAssignmentStatus, isMembershipStatus, isRoleCode, type Scoped } from './roles';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The name of a role; one this web does not know yet is shown as the API names it. */
export function roleLabel(t: Translate, role: string): string {
  return isRoleCode(role) ? t(($) => $.page.roles.names[role]) : role;
}

/** The state of the membership of a person in words; one this web does not know yet is shown as the API names it. */
export function membershipLabel(t: Translate, status: string): string {
  return isMembershipStatus(status) ? t(($) => $.page.roles.membership[status]) : status;
}

/** The state of an assignment in words; one this web does not know yet is shown as the API names it. */
export function assignmentStatusLabel(t: Translate, status: string): string {
  return isAssignmentStatus(status) ? t(($) => $.page.roles.assignmentStatus[status]) : status;
}

/**
 * The roles of a person as chips (UX-098): the role and its scope, and its days when they bound it (from a day still to come, until its last day, or
 * both for one still to come that also ends, so a temporary access never looks endless). Each chip is plain text, so a screen reader reads it whole.
 */
export function RoleChips({
  roles,
  scopeLabel,
}: {
  roles: readonly RoleAssignmentView[];
  scopeLabel: (scoped: Scoped) => string;
}) {
  const { t } = useTranslation();
  if (roles.length === 0) {
    return <span className="text-muted-foreground">{t(($) => $.page.roles.noRoles)}</span>;
  }

  return (
    <ul className="flex flex-wrap gap-1">
      {roles.map((role) => {
        const days = chipDays(t, role);
        return (
          <li className="rounded-full border border-border bg-muted px-2 py-0.5" key={role.id}>
            {[roleLabel(t, role.role), scopeLabel(role), days]
              .filter((part) => part !== null)
              .join(' · ')}
          </li>
        );
      })}
    </ul>
  );
}

/** The days of a chip: from a day still to come, until its last day, both, or none for one in force without an end. */
function chipDays(t: Translate, role: RoleAssignmentView): string | null {
  if (role.status === 'Scheduled') {
    return role.validTo === null
      ? t(($) => $.page.roles.chip.from, { date: formatLocalDate(role.validFrom) })
      : t(($) => $.page.roles.chip.between, {
          from: formatLocalDate(role.validFrom),
          to: formatLocalDate(role.validTo),
        });
  }
  return role.validTo === null
    ? null
    : t(($) => $.page.roles.chip.until, { date: formatLocalDate(role.validTo) });
}
