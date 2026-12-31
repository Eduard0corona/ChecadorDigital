import { cn } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { NavLink } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { DELEGATIONS, DELEGATION_PERMISSION } from './delegation';
import { MANAGERS, MANAGE_PERMISSION, STRUCTURE } from './department';
import { ROUTES, useRoutesAccess } from './route';
import { TEAMS } from './team';

/** The look of a section: the current one is underlined (and `aria-current="page"`, which NavLink sets). */
const tabClasses = ({ isActive }: { isActive: boolean }) =>
  cn(
    '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
    isActive ? 'border-primary font-semibold text-primary' : 'border-transparent',
  );

/**
 * The sections of Estructura (UX-094) that exist so far: the tree of departments and the teams, read with Organization.View; for whoever reads the
 * workers (Organization.Manage, 07: GET /employees/{id}/manager), their direct managers; and, for whoever holds Approval.Decide over others (07:
 * GET /approval-delegations), the delegations of approvals; and, for whoever reads the routes of approval (Policy.Configure, 07: GET /approval-routes)
 * or asks "¿A quién llegaría?" (Approval.Reassign and Organization.Manage; part 4k-3), the routes.
 */
export function StructureTabs() {
  const { t } = useTranslation();
  const readsWorkers = useHoldsOverOthers(MANAGE_PERMISSION);
  const readsDelegations = useHoldsOverOthers(DELEGATION_PERMISSION);
  const routes = useRoutesAccess();
  // Five sections may not fit in one row of a narrow window: they wrap rather than scroll the page sideways (09 §8.5, WCAG 1.4.10).
  return (
    <nav
      aria-label={t(($) => $.page.structure.tabs.label)}
      className="flex flex-wrap gap-2 border-b border-border"
    >
      <NavLink className={tabClasses} end to={STRUCTURE}>
        {t(($) => $.page.structure.tabs.departments)}
      </NavLink>
      <NavLink className={tabClasses} to={TEAMS}>
        {t(($) => $.page.structure.tabs.teams)}
      </NavLink>
      {readsWorkers && (
        <NavLink className={tabClasses} to={MANAGERS}>
          {t(($) => $.page.structure.tabs.managers)}
        </NavLink>
      )}
      {readsDelegations && (
        <NavLink className={tabClasses} to={DELEGATIONS}>
          {t(($) => $.page.structure.tabs.delegations)}
        </NavLink>
      )}
      {(routes.lists || routes.simulates) && (
        <NavLink className={tabClasses} to={ROUTES}>
          {t(($) => $.page.structure.tabs.routes)}
        </NavLink>
      )}
    </nav>
  );
}
