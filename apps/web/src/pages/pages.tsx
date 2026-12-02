import { Button, EmptyState } from '@jornada/ui-web';
import { Construction, House, Lock, MapPinOff } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import type { NavKey } from '../app/menu';
import { useHoldsOverOthers, useSession } from '../app/session';
import { PunchPanel } from './PunchPanel';

/**
 * The start page (09 §3.5, UX-070 arrives with its block): the punch of the person when their session may record one (`Punch.Record`, BLK-F0-012),
 * then the empty state of 09 §2.5. The API refuses the punch anyway to whoever does not hold the permission: the page is never the barrier.
 */
export function HomePage() {
  const { t } = useTranslation();
  const session = useSession();
  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t('page.home.title')}</h1>
      {session.permissions.includes('Punch.Record') && <PunchPanel />}
      <EmptyState body={t('page.home.emptyBody')} icon={House} title={t('page.home.emptyTitle')} />
    </>
  );
}

/** A section of the menu whose screens arrive with later blocks. */
export function SectionPage({ label }: { label: NavKey }) {
  const { t } = useTranslation();
  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t(label)}</h1>
      <EmptyState
        body={t('page.section.comingBody')}
        icon={Construction}
        title={t('page.section.comingTitle')}
      />
    </>
  );
}

/**
 * A section opened by a link without its permission over others: the informative page of 09 §2.5 ("Sin permiso"). The menu never shows it, and the
 * API refuses its data anyway.
 */
export function RequirePermission({
  permission,
  children,
}: {
  permission: string | undefined;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  if (useHoldsOverOthers(permission)) {
    return children;
  }

  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t('page.forbidden.title')}</h1>
      <EmptyState icon={Lock} title={t('state.forbidden')} />
    </>
  );
}

export function NotFoundPage() {
  const { t } = useTranslation();
  return (
    <EmptyState
      action={
        <Button asChild variant="outline">
          <Link to="/">{t('page.notFound.action')}</Link>
        </Button>
      }
      body={t('page.notFound.body')}
      icon={MapPinOff}
      title={t('page.notFound.title')}
    />
  );
}
