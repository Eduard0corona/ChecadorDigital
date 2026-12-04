import { cn } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { NavLink } from 'react-router';

/** The look of a section: the current one is underlined (and `aria-current="page"`, which NavLink sets). */
const tabClasses = ({ isActive }: { isActive: boolean }) =>
  cn(
    '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
    isActive ? 'border-primary font-semibold text-primary' : 'border-transparent',
  );

/** The sections of Políticas (UX-096) that exist so far: the rules of verification and the groups. */
export function PoliciesTabs() {
  const { t } = useTranslation();
  return (
    <nav aria-label={t('page.policies.tabs.label')} className="flex gap-2 border-b border-border">
      <NavLink className={tabClasses} end to="/configuracion/politicas">
        {t('page.policies.tabs.rules')}
      </NavLink>
      <NavLink className={tabClasses} to="/configuracion/politicas/grupos">
        {t('page.policies.tabs.groups')}
      </NavLink>
    </nav>
  );
}
