import { cn } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { NavLink } from 'react-router';
import { AGREEMENTS, DPA } from './agreement';
import { PRIVACY_NOTICES } from './privacyNotice';

/** The look of a section: the current one is underlined (and `aria-current="page"`, which NavLink sets). */
const tabClasses = ({ isActive }: { isActive: boolean }) =>
  cn(
    '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
    isActive ? 'border-primary font-semibold text-primary' : 'border-transparent',
  );

/**
 * The sections of UX-097: the agreements of the employers, their privacy notices (part 20i-3) and the data processing agreement of the tenant (PRV-001).
 * The progress of the acceptance is of each agreement, so it opens from its row and its editor (part 20i-2).
 */
export function AgreementsTabs() {
  const { t } = useTranslation();
  return (
    <nav
      aria-label={t(($) => $.page.agreements.tabs.label)}
      className="flex gap-2 border-b border-border"
    >
      <NavLink className={tabClasses} end to={AGREEMENTS}>
        {t(($) => $.page.agreements.tabs.agreements)}
      </NavLink>
      <NavLink className={tabClasses} to={PRIVACY_NOTICES}>
        {t(($) => $.page.agreements.tabs.privacyNotices)}
      </NavLink>
      <NavLink className={tabClasses} to={DPA}>
        {t(($) => $.page.agreements.tabs.dpa)}
      </NavLink>
    </nav>
  );
}
