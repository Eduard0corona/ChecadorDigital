import { cn } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { NavLink } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { MANAGERS, MANAGE_PERMISSION, STRUCTURE } from './department';
import { TEAMS } from './team';

/** The look of a section: the current one is underlined (and `aria-current="page"`, which NavLink sets). */
const tabClasses = ({ isActive }: { isActive: boolean }) =>
  cn(
    '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
    isActive ? 'border-primary font-semibold text-primary' : 'border-transparent',
  );

/**
 * The sections of Estructura (UX-094) that exist so far: the tree of departments and the teams, read with Organization.View, and, for whoever reads the
 * workers (Organization.Manage, 07: GET /employees/{id}/manager), their direct managers.
 */
export function StructureTabs() {
  const { t } = useTranslation();
  const readsWorkers = useHoldsOverOthers(MANAGE_PERMISSION);
  return (
    <nav
      aria-label={t(($) => $.page.structure.tabs.label)}
      className="flex gap-2 border-b border-border"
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
    </nav>
  );
}
