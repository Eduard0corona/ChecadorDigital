import { cn } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { NavLink } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { OVERRIDE_VIEW, OVERRIDES } from './override';

/** The look of a section: the current one is underlined (and `aria-current="page"`, which NavLink sets). */
const tabClasses = ({ isActive }: { isActive: boolean }) =>
  cn(
    '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
    isActive ? 'border-primary font-semibold text-primary' : 'border-transparent',
  );

/**
 * The sections of Horarios (UX-095): the templates, the rotations, their assignments and the changes of shift by date (BLK-F2-003 part 3m-2), the last
 * one for whoever reads them (`ShiftOverride.View`). Hiding it is not the barrier: the API refuses whoever lacks the permission.
 */
export function SchedulesTabs() {
  const { t } = useTranslation();
  const readsOverrides = useHoldsOverOthers(OVERRIDE_VIEW);
  return (
    <nav
      aria-label={t(($) => $.page.schedules.tabs.label)}
      className="flex flex-wrap gap-2 border-b border-border"
    >
      <NavLink className={tabClasses} end to="/configuracion/horarios">
        {t(($) => $.page.schedules.tabs.templates)}
      </NavLink>
      <NavLink className={tabClasses} to="/configuracion/horarios/rotaciones">
        {t(($) => $.page.schedules.tabs.rotations)}
      </NavLink>
      <NavLink className={tabClasses} to="/configuracion/horarios/asignaciones">
        {t(($) => $.page.schedules.tabs.assignments)}
      </NavLink>
      {readsOverrides && (
        <NavLink className={tabClasses} to={OVERRIDES}>
          {t(($) => $.page.schedules.tabs.overrides)}
        </NavLink>
      )}
    </nav>
  );
}
