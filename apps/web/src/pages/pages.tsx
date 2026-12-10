import { Button, EmptyState } from '@jornada/ui-web';
import { Construction, House, Lock, MapPinOff } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, Navigate } from 'react-router';
import {
  TEAM_TODAY_PATH,
  isOnlyWorker,
  startsOnHrDashboard,
  startsOnTeamToday,
  type NavKey,
} from '../app/menu';
import { useHoldsOverOthers, useSession, useTenantWebPerson } from '../app/session';
import { HrDashboardPage } from './home/HrDashboardPage';

/**
 * The start page of the web (09 §3.4, §3.5) by role, decision S19 of BLK-F1-032: the board of HR (UX-070, part 32g-1) for whoever reads the
 * organization over others; "Mi equipo hoy" (UX-050, part 32g-2) for whoever reads the team over others without it (a manager); the empty state of
 * 09 §2.5 for the others. A session that is only a worker lands on its portal instead (`/mi`, 09 §3.4 `[WT]`; BLK-F1-007 part 7e-1), where it registers
 * its day; whoever also manages others reaches it from the menu.
 */
export function HomePage() {
  const { t } = useTranslation();
  const session = useSession();
  const permissionsOverOthers = new Set(session.permissionsOverOthers);
  const permissions = new Set(session.permissions);
  if (isOnlyWorker(permissionsOverOthers, permissions)) {
    return <Navigate replace to="/mi" />;
  }

  if (startsOnHrDashboard(permissionsOverOthers, permissions)) {
    return <HrDashboardPage />;
  }

  if (startsOnTeamToday(permissionsOverOthers, permissions)) {
    return <Navigate replace to={TEAM_TODAY_PATH} />;
  }

  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t(($) => $.page.home.title)}</h1>
      <EmptyState
        body={t(($) => $.page.home.emptyBody)}
        icon={House}
        title={t(($) => $.page.home.emptyTitle)}
      />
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
        body={t(($) => $.page.section.comingBody)}
        icon={Construction}
        title={t(($) => $.page.section.comingTitle)}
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
  permission: string | readonly string[] | undefined;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  if (useHoldsOverOthers(permission)) {
    return children;
  }

  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t(($) => $.page.forbidden.title)}</h1>
      <EmptyState icon={Lock} title={t(($) => $.state.forbidden)} />
    </>
  );
}

/**
 * A page about the person themselves (the portal of the worker, `/mi`) opened without the permission it needs for them: the same informative page. The
 * menu never shows it, and the API refuses the data anyway (a punch without `Punch.Record` answers 403).
 */
export function RequireOwnPermission({
  permission,
  children,
}: {
  permission: string;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  if (useSession().permissions.includes(permission)) {
    return children;
  }

  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t(($) => $.page.forbidden.title)}</h1>
      <EmptyState icon={Lock} title={t(($) => $.state.forbidden)} />
    </>
  );
}

/**
 * A page for every person of a tenant in the web (the downloads center, UX-113) opened by a link from the portal of a worker only or from the platform:
 * the same informative page. The menu never shows it to them, and the API refuses the platform anyway.
 */
export function RequireTenantWebPerson({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  if (useTenantWebPerson()) {
    return children;
  }

  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t(($) => $.page.forbidden.title)}</h1>
      <EmptyState icon={Lock} title={t(($) => $.state.forbidden)} />
    </>
  );
}

export function NotFoundPage() {
  const { t } = useTranslation();
  return (
    <EmptyState
      action={
        <Button asChild variant="outline">
          <Link to="/">{t(($) => $.page.notFound.action)}</Link>
        </Button>
      }
      body={t(($) => $.page.notFound.body)}
      icon={MapPinOff}
      title={t(($) => $.page.notFound.title)}
    />
  );
}
