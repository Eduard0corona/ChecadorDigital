import { cn } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { NavLink } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';

/** The look of a section: the current one is underlined (and `aria-current="page"`, which NavLink sets). */
const tabClasses = ({ isActive }: { isActive: boolean }) =>
  cn(
    '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
    isActive ? 'border-primary font-semibold text-primary' : 'border-transparent',
  );

/**
 * The sections of Políticas (UX-096) that exist so far: the rules of verification, the groups and, for whoever reads the workers
 * (Organization.Manage), the effective policy of one of them.
 */
export function PoliciesTabs() {
  const { t } = useTranslation();
  const readsWorkers = useHoldsOverOthers('Organization.Manage');
  return (
    <nav
      aria-label={t(($) => $.page.policies.tabs.label)}
      className="flex gap-2 border-b border-border"
    >
      <NavLink className={tabClasses} end to="/configuracion/politicas">
        {t(($) => $.page.policies.tabs.rules)}
      </NavLink>
      <NavLink className={tabClasses} to="/configuracion/politicas/grupos">
        {t(($) => $.page.policies.tabs.groups)}
      </NavLink>
      {readsWorkers && (
        <NavLink className={tabClasses} to="/configuracion/politicas/efectiva">
          {t(($) => $.page.policies.tabs.effective)}
        </NavLink>
      )}
    </nav>
  );
}
