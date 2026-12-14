import { buttonVariants, cn } from '@jornada/ui-web';
import { Bell } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { NavLink } from 'react-router';
import { NOTIFICATIONS_PATH, badgeText, unreadLabel, useUnreadCount } from './notifications';

/**
 * The bell of the header of every page (09 §3.1, of the app: "La campana (UX-040) está en el encabezado de todas las pestañas"; the web of the worker
 * has the same screens, §3.2, and the web of managers lists "Mis notificaciones (UX-040)", §3.4; RF-NOT-002 CA1; BLK-F1-021 part 21d): a link to the
 * inbox with the number of unread notifications on its badge and in its name ("3 notificaciones sin leer", UX-040 A11y). The shell shows it to
 * whoever holds `Notification.ManageOwn`; the API answers each person with their own notifications only.
 *
 * When the number grows (a notification arrived while the page was open), a polite region says the new label once; it says nothing when it falls
 * (the person read them) nor on the first count. SUPUESTO: 09 §8.2 announces "resultados importantes" and never counters of time on their own; a new
 * notification is the first kind, and the count changes at most once a minute.
 */
export function NotificationBell() {
  const { t } = useTranslation();
  const { count } = useUnreadCount();
  const [seen, setSeen] = useState<number | null>(null);
  const [announcement, setAnnouncement] = useState('');
  // The count of the previous render, kept in state (React: "storing information from previous renders"), so only a rise is announced; a fall empties
  // the region, so it never keeps a number that is no longer true.
  if (count !== null && count !== seen) {
    setAnnouncement(seen !== null && count > seen ? unreadLabel(t, count) : '');
    setSeen(count);
  }

  const label = unreadLabel(t, count);
  return (
    <>
      {/* The name of the link is its text for screen readers ("3 notificaciones sin leer", UX-040 A11y), and what is seen ("Notificaciones" and the
      badge) is hidden from them, never an aria-label over visible text: a name that does not hold the visible text in its order fails WCAG 2.5.3
      (axe `label-content-name-mismatch` on "Notificaciones3"), and hiding the badge alone does not change what axe reads as visible. The name still
      holds the visible word "notificaciones", so a person who says it to a voice control reaches the link. */}
      <NavLink
        className={({ isActive }) =>
          cn(buttonVariants({ variant: 'ghost' }), isActive && 'bg-accent font-semibold')
        }
        to={NOTIFICATIONS_PATH}
      >
        <Bell aria-hidden="true" />
        <span aria-hidden="true">{t(($) => $.app.notifications.label)}</span>
        {count !== null && count > 0 && (
          <span
            aria-hidden="true"
            className="min-w-6 rounded-full bg-primary px-1.5 text-center text-note font-semibold tabular-nums text-primary-foreground"
          >
            {badgeText(count)}
          </span>
        )}
        <span className="sr-only">{label}</span>
      </NavLink>
      <span className="sr-only" role="status">
        {announcement}
      </span>
    </>
  );
}
