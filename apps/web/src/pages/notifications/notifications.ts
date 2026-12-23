import {
  getMyNotificationsListQueryKey,
  myNotificationsList,
  serverNow,
  useMyNotificationsList,
  type ApiProblem,
  type MyNotificationPage,
  type MyNotificationsListParams,
} from '@jornada/api-client';
import { formatDate } from '@jornada/i18n';
import { useInfiniteQuery, type InfiniteData, type QueryClient } from '@tanstack/react-query';
import {
  Bell,
  CircleAlert,
  CircleCheck,
  CircleX,
  FileSignature,
  PencilLine,
  type LucideIcon,
} from 'lucide-react';
import type { useTranslation } from 'react-i18next';
import { REFERENCE_ZONE } from '../authority/authorityExport';

type Translate = ReturnType<typeof useTranslation>['t'];

/** UX-040 in the web (09 §3.2: `/mi/notificaciones`), the inbox the bell of the header opens. */
export const NOTIFICATIONS_PATH = '/mi/notificaciones';

/**
 * The permission of the four operations of the in-app center (07 API-Notifications, `x-permission` of 21c): every role of a tenant holds it over
 * themselves (the row S of 07 §2.3), the roles of the platform do not. It shows the bell and opens the inbox; the API refuses anything else anyway.
 */
export const NOTIFICATION_PERMISSION = 'Notification.ManageOwn';

/**
 * The counter of the bell (RF-NOT-002 CA1, `PA-021-13`): the count of 07 §1.5 over the person's own list, `unread=true&includeTotal=true` with one
 * item, so the answer is small and its `total` is the number of unread notifications.
 */
export const UNREAD_COUNT_PARAMS = {
  unread: true,
  includeTotal: true,
  limit: 1,
} as const satisfies MyNotificationsListParams;

/**
 * How often the counter and the inbox are read again while the page is in view (React Query does not while it is hidden), besides every time the
 * page comes back into view. SUPUESTO: one minute, without a socket (05: no broker nor push to the web); the quota `read` of a person is 600 a
 * minute, and a notification of F1 is never urgent by the minute (09 §7.2: all "Diferible").
 */
export const NOTIFICATIONS_REFRESH_MS = 60_000;

/** The notifications a page of the inbox holds (07 §1.5: 1 to 200, 50 by default): the default of the API, the rest with "Cargar más". */
export const NOTIFICATIONS_PAGE_SIZE = 50;

/** Every query of the in-app center (the counter and the pages of the inbox) starts with the path of the list. */
const LIST_KEY = getMyNotificationsListQueryKey()[0];

/** Reads the counter and the inbox again: after a notification is marked read, or all of them. */
export function invalidateNotifications(queryClient: QueryClient): Promise<void> {
  return queryClient.invalidateQueries({ queryKey: [LIST_KEY] });
}

/** The number of unread notifications of an answer of the counter, or null without one (`total` may arrive as text: an integer of the contract). */
export function unreadCountOf(page: Pick<MyNotificationPage, 'total'> | undefined): number | null {
  if (page?.total === undefined || page.total === null) {
    return null;
  }

  const count = Number(page.total);
  return Number.isSafeInteger(count) && count >= 0 ? count : null;
}

/**
 * The counter of the bell, refreshed when the page comes back into view and every NOTIFICATIONS_REFRESH_MS while it is in view (the app turns the
 * first off for every other query). The inbox reads the same query, so both say the same number.
 */
export function useUnreadCount() {
  const query = useMyNotificationsList(UNREAD_COUNT_PARAMS, {
    query: { refetchOnWindowFocus: 'always', refetchInterval: NOTIFICATIONS_REFRESH_MS },
  });
  return { query, count: unreadCountOf(query.data) };
}

/**
 * The accessible name of the bell (UX-040 A11y: "3 notificaciones sin leer"), in the singular for one; "Notificaciones" with none or while the count
 * is not known, so the link still says where it goes.
 */
export function unreadLabel(t: Translate, count: number | null): string {
  return count === null || count === 0
    ? t(($) => $.app.notifications.label)
    : t(($) => $.app.notifications.unread, { count });
}

/** The number on the badge of the bell: up to 99, then "99+" (the label says the exact number). */
export function badgeText(count: number): string {
  return count > 99 ? '99+' : String(count);
}

/** The filter of the inbox by its read mark (`unread` of 07: `true`, `false` or none; RF-NOT-002 "Leídas y no leídas"). */
export const READ_FILTERS = ['all', 'unread', 'read'] as const;
export type ReadFilter = (typeof READ_FILTERS)[number];

export const isReadFilter = (value: string): value is ReadFilter =>
  (READ_FILTERS as readonly string[]).includes(value);

/** The query of a filter of the inbox: `unread` only when it filters (the cursor of the API belongs to it, so another filter starts again). */
export function listParams(filter: ReadFilter): MyNotificationsListParams {
  return filter === 'all'
    ? { limit: NOTIFICATIONS_PAGE_SIZE }
    : { unread: filter === 'unread', limit: NOTIFICATIONS_PAGE_SIZE };
}

/**
 * The inbox of a filter, a page at a time and the newest first (07: `GET /me/notifications` with `cursor`; "Cargar más" asks for the next page). Read
 * again like the counter: a notification that arrives while the inbox is open appears in it within NOTIFICATIONS_REFRESH_MS.
 */
export function useNotificationPages(filter: ReadFilter) {
  const params = listParams(filter);
  return useInfiniteQuery<
    MyNotificationPage,
    ApiProblem,
    InfiniteData<MyNotificationPage, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: [...getMyNotificationsListQueryKey(params), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      myNotificationsList(pageParam === null ? params : { ...params, cursor: pageParam }, {
        signal,
      }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
    refetchOnWindowFocus: 'always',
    refetchInterval: NOTIFICATIONS_REFRESH_MS,
  });
}

/**
 * Only a visible ASCII path that starts with exactly one `/` and has no `\` (never `//` nor `/\`, which a browser reads as another host): the same
 * rule the API keeps for `DeepLink` (`CK_Notification_DeepLink`, 21b). Such a path always resolves against the origin of the page, never another one.
 */
const ROUTE = /^\/(?!\/)[!-~]*$/;

/**
 * The route of the web a notification opens, or null when its link is not one (UX-040: "abrir notificación"). The API only writes routes of the app
 * (21b), but the web never follows anything else: not an absolute URL, not a path without scheme of another host, not `javascript:`, not a relative
 * path. The route stays in the web (React Router), so following it never leaves the page.
 */
export function internalRoute(link: string): string | null {
  return ROUTE.test(link) && !link.includes('\\') ? link : null;
}

const MINUTE_MS = 60_000;
const HOUR_MS = 60 * MINUTE_MS;
const DAY_MS = 24 * HOUR_MS;

/** Up to how many days the inbox says "Hace N días"; older, the date. */
const RELATIVE_DAYS = 7;

/** When a notification arrived, as UX-040 asks (hora relativa), and whether that is a date of the zone of reference rather than a lapse. */
export interface ArrivedAt {
  text: string;
  isDate: boolean;
}

/**
 * When a notification arrived, by the clock of the server (`serverNow`), never the one of the device: "Hace un momento", "Hace 5 min", "Hace 2 h",
 * "Hace 3 días", and from a week on its date in the time of Mexico City ("El 03/12/2026"; the session carries no zone, so the page says so).
 */
export function arrivedAt(t: Translate, createdAt: string, now: number = serverNow()): ArrivedAt {
  const elapsed = now - Date.parse(createdAt);
  if (!Number.isFinite(elapsed) || elapsed < MINUTE_MS) {
    return { text: t(($) => $.page.notifications.time.now), isDate: false };
  }

  if (elapsed < HOUR_MS) {
    return {
      text: t(($) => $.page.notifications.time.minutes, {
        count: Math.floor(elapsed / MINUTE_MS),
      }),
      isDate: false,
    };
  }

  if (elapsed < DAY_MS) {
    return {
      text: t(($) => $.page.notifications.time.hours, { count: Math.floor(elapsed / HOUR_MS) }),
      isDate: false,
    };
  }

  const days = Math.floor(elapsed / DAY_MS);
  if (days < RELATIVE_DAYS) {
    return { text: t(($) => $.page.notifications.time.days, { count: days }), isDate: false };
  }

  return {
    text: t(($) => $.page.notifications.time.date, {
      date: formatDate(createdAt, REFERENCE_ZONE),
    }),
    isDate: true,
  };
}

/**
 * The icon of each event of the catalog (UX-040: "icono por tipo"), with the concepts of 09 §2.3: a correction, the agreement, a missing punch
 * (incompleta), a punch validated (válido) and a punch invalidated (invalidado, RF-MAR-012 CA2). Decorative: the title says what it is. An
 * event this web does not know yet has none here and shows the bell (`DEFAULT_EVENT_ICON`).
 */
export const eventIcons: Readonly<Partial<Record<string, LucideIcon>>> = {
  CorrectionProposed: PencilLine,
  CorrectionReminder: PencilLine,
  CorrectionResponded: PencilLine,
  CorrectionEmployerResolved: PencilLine,
  AgreementPending: FileSignature,
  MissingPunchDetected: CircleAlert,
  PunchReviewed: CircleCheck,
  PunchInvalidated: CircleX,
};

/** The icon of an event this web does not know yet. */
export const DEFAULT_EVENT_ICON: LucideIcon = Bell;
