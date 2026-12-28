import { useBffGetSession, useBffLogout } from '@jornada/api-client';
import { Button, ErrorState, cn } from '@jornada/ui-web';
import { LogOut, Moon } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { NavLink, Outlet, useLocation } from 'react-router';
import { NotificationBell } from '../pages/notifications/NotificationBell';
import { NOTIFICATION_PERMISSION } from '../pages/notifications/notifications';
import { browser, signInUrl } from './browser';
import { clearDrafts, sweepDrafts } from './drafts';
import { hasEntryBelow, menuFor } from './menu';
import { SessionContext } from './session';
import { useCacheFor } from './sessionCache';
import { applyTheme, readTheme, type Theme } from './theme';

/**
 * The frame of every page of the web: the session of the BFF (without one, the sign-in starts and comes back here), the menu by permission
 * (09 §3.5), the bell of the notifications (UX-040, for whoever holds `Notification.ManageOwn`), the theme and the sign-out. The pages read the session
 * with `useSession`.
 */
export function Shell() {
  const { t } = useTranslation();
  const location = useLocation();
  const session = useBffGetSession({ query: { retry: false, staleTime: 60_000 } });
  const unauthenticated = session.error?.isUnauthenticated === true;
  const tenantId = session.data?.tenantId;
  const userId = session.data?.userId;
  // The cache holds data of one identity only: under another person or tenant, nothing of the previous one is rendered (`sessionCache.ts`).
  const cacheReady = useCacheFor(session.data);

  useEffect(() => {
    if (unauthenticated) {
      browser.assign(signInUrl(location));
    }
  }, [unauthenticated, location]);

  // The drafts kept for the way to the sign-in (09 §2.5, `drafts.ts`) are only of the person of this session, and only while young.
  useEffect(() => {
    if (tenantId !== undefined && userId !== undefined) {
      sweepDrafts({ tenantId, userId });
    }
  }, [tenantId, userId]);

  if (session.isPending || unauthenticated || (session.isSuccess && !cacheReady)) {
    return (
      <p className="p-8 text-muted-foreground" role="status">
        {t(($) => $.app.loadingSession)}
      </p>
    );
  }

  if (session.isError) {
    return (
      <main className="p-8">
        <ErrorState
          onRetry={() => void session.refetch()}
          supportCode={session.error.supportCode}
        />
      </main>
    );
  }

  const items = menuFor(
    new Set(session.data.permissionsOverOthers),
    new Set(session.data.permissions),
  );
  return (
    <SessionContext value={session.data}>
      <a
        className="sr-only focus:not-sr-only focus:absolute focus:left-4 focus:top-4 focus:rounded-field focus:bg-background focus:p-2"
        href="#content"
      >
        {t(($) => $.app.skipToContent)}
      </a>
      <div className="flex min-h-screen flex-col md:flex-row">
        <nav
          aria-label={t(($) => $.app.mainMenu)}
          className="border-b border-border bg-muted md:w-64 md:border-r md:border-b-0 print:hidden"
        >
          <p className="px-4 py-4 text-title font-semibold">{t(($) => $.app.name)}</p>
          <ul className="flex flex-wrap gap-1 px-2 pb-2 md:flex-col">
            {items.map((item) => (
              <li key={item.path}>
                <NavLink
                  className={({ isActive }) =>
                    cn(
                      'flex min-h-touch items-center gap-2 rounded-field px-3 text-body hover:bg-accent',
                      isActive && 'bg-background font-semibold text-primary',
                    )
                  }
                  end={item.path === '/' || hasEntryBelow(item.path)}
                  to={item.path}
                >
                  <item.icon aria-hidden="true" className="size-5" />
                  {t(item.label)}
                </NavLink>
              </li>
            ))}
          </ul>
        </nav>
        <div className="flex flex-1 flex-col">
          <header
            aria-label={t(($) => $.app.userMenu)}
            className="flex flex-wrap items-center justify-end gap-2 border-b border-border px-4 py-2 print:hidden"
          >
            {/* 09 §3.1 and §3.2: the bell is in the header of every page. Only for whoever the in-app center is (every role of a tenant over themselves, never
            the platform); the API answers each person with their own notifications anyway. */}
            {session.data.permissions.includes(NOTIFICATION_PERMISSION) && <NotificationBell />}
            <ThemeSwitch />
            <SignOut />
          </header>
          {/* Printed, a page is only its content (the invitations of BLK-F1-009 part 9c): no menu, no header, no margin of its own. */}
          <main className="flex-1 p-4 md:p-8 print:p-0" id="content" tabIndex={-1}>
            <Outlet />
          </main>
        </div>
      </div>
    </SessionContext>
  );
}

function ThemeSwitch() {
  const { t } = useTranslation();
  const [theme, setTheme] = useState<Theme>(readTheme);
  const toggle = () => {
    const next: Theme = theme === 'dark' ? 'light' : 'dark';
    applyTheme(next, true);
    setTheme(next);
  };

  return (
    <Button aria-pressed={theme === 'dark'} onClick={toggle} variant="ghost">
      <Moon aria-hidden="true" />
      {t(($) => $.app.theme.dark)}
    </Button>
  );
}

function SignOut() {
  const { t } = useTranslation();
  const logout = useBffLogout({
    mutation: {
      onSuccess: (result) => {
        browser.assign(result.endSessionUrl ?? '/');
      },
    },
  });
  return (
    <Button
      disabled={logout.isPending}
      onClick={() => {
        // Signing out leaves nothing written behind in this tab (09 §2.5 drafts).
        clearDrafts();
        logout.mutate();
      }}
      variant="outline"
    >
      <LogOut aria-hidden="true" />
      {t(($) => $.app.signOut)}
    </Button>
  );
}
