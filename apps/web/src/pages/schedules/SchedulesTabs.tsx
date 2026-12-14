import { cn } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { NavLink } from 'react-router';

/** The look of a section: the current one is underlined (and `aria-current="page"`, which NavLink sets). */
const tabClasses = ({ isActive }: { isActive: boolean }) =>
  cn(
    '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
    isActive ? 'border-primary font-semibold text-primary' : 'border-transparent',
  );

/** The three sections of Horarios (UX-095): the templates, the rotations and their assignments. */
export function SchedulesTabs() {
  const { t } = useTranslation();
  return (
    <nav
      aria-label={t(($) => $.page.schedules.tabs.label)}
      className="flex gap-2 border-b border-border"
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
    </nav>
  );
}
