import { cn } from '@jornada/ui-web';
import type { SelectorKey } from 'i18next';
import { keyFromSelector } from 'i18next';
import { useTranslation } from 'react-i18next';
import { NavLink } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { LEGAL_HOLDS, VIEW_PERMISSION } from './legalHolds';

/** The look of a tab: the current one is underlined (and `aria-current="page"`, which NavLink sets). */
const tabClasses = ({ isActive }: { isActive: boolean }) =>
  cn(
    '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
    isActive ? 'border-primary font-semibold text-primary' : 'border-transparent',
  );

/** A tab of UX-099, with the permission that reads it. */
interface PrivacyTab {
  path: string;
  label: SelectorKey;
  permission: string;
}

/**
 * The tabs of UX-099 that exist, in the order of 09 ("Solicitudes ARCO", "Retención", "Retención por litigio"). SUPUESTO (part 33j-3): today only the
 * last one; part 33j-2 puts "Solicitudes ARCO" first and BLK-F2-001 "Retención" second, each with its route under `/configuracion/privacidad` and the
 * permission its API reads with, and `/configuracion/privacidad` then opens the first tab the person reads.
 */
export const privacyTabs: readonly PrivacyTab[] = [
  {
    path: LEGAL_HOLDS,
    label: keyFromSelector(($) => $.page.privacy.tabs.legalHolds),
    permission: VIEW_PERMISSION,
  },
];

/** The tabs of "Privacidad" that the session reads. */
export function PrivacyTabs() {
  const { t } = useTranslation();
  return (
    <nav
      aria-label={t(($) => $.page.privacy.tabs.label)}
      className="flex gap-2 border-b border-border"
    >
      {privacyTabs.map((tab) => (
        <PrivacyTabLink key={tab.path} tab={tab} />
      ))}
    </nav>
  );
}

function PrivacyTabLink({ tab }: { tab: PrivacyTab }) {
  const { t } = useTranslation();
  if (!useHoldsOverOthers(tab.permission)) {
    return null;
  }

  return (
    <NavLink className={tabClasses} to={tab.path}>
      {t(tab.label)}
    </NavLink>
  );
}
