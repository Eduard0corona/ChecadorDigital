import {
  ApiProblem,
  useMyNotificationsMarkAllRead,
  useMyNotificationsMarkRead,
  type MyNotificationView,
} from '@jornada/api-client';
import { Button, EmptyState, ErrorState, cn, controlClasses } from '@jornada/ui-web';
import { useQueryClient } from '@tanstack/react-query';
import { CheckCheck, Circle, Inbox } from 'lucide-react';
import { useEffect, useId, useRef, useState, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { isRetired } from '../../app/protectedCache';
import { LoadingRows } from '../schedules/SchedulesPage';
import {
  DEFAULT_EVENT_ICON,
  READ_FILTERS,
  arrivedAt,
  eventIcons,
  internalRoute,
  invalidateNotifications,
  isReadFilter,
  useNotificationPages,
  useUnreadCount,
  type ReadFilter,
} from './notifications';

type Translate = ReturnType<typeof useTranslation>['t'];

/** What the page says after an action: the result of "Marcar todo como leído", or why a notification did not open. */
type Notice =
  | { kind: 'allRead' }
  | { kind: 'markAllFailed'; supportCode: string | null }
  | { kind: 'openFailed'; notification: MyNotificationView; supportCode: string | null }
  | { kind: 'gone' }
  | { kind: 'noRoute' };

/**
 * UX-040 "Notificaciones", its tab Bandeja (09 §5; RF-NOT-002; BLK-F1-021 part 21d), at `/mi/notificaciones` (09 §3.2): what the person received in
 * the last 90 days, the newest first, a page at a time ("Cargar más"), with the unread ones in bold and marked "Sin leer" in words (never by weight or
 * color alone), the icon of each type, the full text the API builds (21c) and when it arrived. Opening one marks it read (`POST …/{id}/read`) and only
 * then follows its link inside the web; "Marcar todo como leído" marks the rest (`POST …/read-all`). The tab Preferencias is of BLK-F2-007, and the
 * filter by type waits for `PA-021-14`: neither is drawn. The API decides what the person sees: the page shows what it answers.
 */
export function NotificationsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const filterId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [filter, setFilter] = useState<ReadFilter>('all');
  const [notice, setNotice] = useState<Notice | null>(null);
  const [opening, setOpening] = useState<string | null>(null);
  const noticeRef = useRef<HTMLDivElement>(null);
  const list = useNotificationPages(filter);
  const { count } = useUnreadCount();
  const markRead = useMyNotificationsMarkRead();
  const markAll = useMyNotificationsMarkAllRead({
    mutation: {
      onSuccess: () => {
        setNotice({ kind: 'allRead' });
        void invalidateNotifications(queryClient);
      },
      onError: (error) => {
        setNotice({ kind: 'markAllFailed', supportCode: supportCodeOf(error) });
      },
    },
  });

  // The result of an action takes the focus (09 §8.2): "Marcar todo como leído" disappears once nothing is unread, and the focus would be lost with it.
  useEffect(() => {
    if (notice !== null) {
      noticeRef.current?.focus();
    }
  }, [notice]);

  /**
   * Opening a notification (UX-040: "abrir notificación (la marca leída)"; RF-NOT-002 CA1): first the mark, then its route. A link that is not a route
   * of the web is never followed, and the notification is left unread (SUPUESTO: the conservative choice keeps the notice of something the person may
   * still have to do). A mark that fails keeps the person here with the error, to retry; one that no longer exists (404) reads the list again.
   */
  const open = async (notification: MyNotificationView) => {
    const route = internalRoute(notification.deepLink);
    if (route === null) {
      setNotice({ kind: 'noRoute' });
      return;
    }

    setNotice(null);
    setOpening(notification.id);
    try {
      await markRead.mutateAsync({ notificationId: notification.id });
    } catch (error) {
      setOpening(null);
      if (error instanceof ApiProblem && error.status === 404) {
        setNotice({ kind: 'gone' });
        void invalidateNotifications(queryClient);
      } else {
        setNotice({ kind: 'openFailed', notification, supportCode: supportCodeOf(error) });
      }

      return;
    }

    // The mark of another session (its epoch ended while it was saved) leads nowhere under the new one (`app/protectedCache.ts`).
    if (isRetired(queryClient)) {
      return;
    }

    // A link to this same page (`/mi/notificaciones?…`) does not unmount it: the cards wait for nothing once the mark is saved.
    setOpening(null);
    void invalidateNotifications(queryClient);
    void navigate(route);
  };

  const items = list.data?.pages.flatMap((page) => page.items) ?? [];
  const showsDates = items.some((item) => arrivedAt(t, item.createdAt).isDate);
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.notifications.title)}
        </h1>
        {count !== null && count > 0 && (
          <Button
            aria-busy={markAll.isPending}
            disabled={markAll.isPending}
            onClick={() => {
              setNotice(null);
              markAll.mutate();
            }}
            variant="outline"
          >
            <CheckCheck aria-hidden="true" />
            {t(($) => $.page.notifications.markAll.action)}
          </Button>
        )}
      </div>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.notifications.intro)}</p>
      <div className="flex flex-col gap-1">
        <label className="text-label font-medium" htmlFor={filterId}>
          {t(($) => $.page.notifications.filter.label)}
        </label>
        <select
          className={cn(controlClasses, 'sm:max-w-xs')}
          id={filterId}
          onChange={(event) => {
            if (isReadFilter(event.target.value)) {
              setNotice(null);
              setFilter(event.target.value);
            }
          }}
          value={filter}
        >
          {READ_FILTERS.map((option) => (
            <option key={option} value={option}>
              {t(($) => $.page.notifications.filter[option])}
            </option>
          ))}
        </select>
      </div>
      {notice !== null && (
        <NoticeMessage
          notice={notice}
          noticeRef={noticeRef}
          onRetry={(notification) => void open(notification)}
        />
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && items.length === 0 && <EmptyInbox filter={filter} />}
      {list.isSuccess && items.length > 0 && (
        <>
          <ul
            aria-label={t(($) => $.page.notifications.list.label)}
            className="flex flex-col gap-2"
          >
            {items.map((item) => (
              <li key={item.id}>
                <NotificationItem
                  busy={opening === item.id}
                  disabled={opening !== null}
                  notification={item}
                  onOpen={() => void open(item)}
                />
              </li>
            ))}
          </ul>
          {showsDates && (
            <p className="text-note text-muted-foreground">{t(($) => $.page.notifications.zone)}</p>
          )}
        </>
      )}
      {list.hasNextPage && (
        <div>
          <Button
            aria-busy={list.isFetchingNextPage}
            disabled={list.isFetchingNextPage}
            onClick={() => void list.fetchNextPage()}
            variant="outline"
          >
            {t(($) => $.page.notifications.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}

/**
 * A notification of the inbox: one button that opens it, with its icon, its title (bold while unread), "Sin leer" in words beside it, its full text and
 * when it arrived. The whole card is the button, so it opens with the pointer, Enter or Space; its name is its text.
 */
function NotificationItem({
  notification,
  busy,
  disabled,
  onOpen,
}: {
  notification: MyNotificationView;
  busy: boolean;
  disabled: boolean;
  onOpen: () => void;
}) {
  const { t } = useTranslation();
  const unread = notification.readAt === null;
  const Icon = eventIcons[notification.eventCode] ?? DEFAULT_EVENT_ICON;
  const arrived = arrivedAt(t, notification.createdAt);
  return (
    <button
      aria-busy={busy}
      className={cn(
        'flex min-h-touch w-full items-start gap-3 rounded-card border border-border p-4 text-left hover:bg-accent focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring disabled:opacity-50',
        unread ? 'border-l-4 border-l-primary bg-background' : 'bg-muted/40',
      )}
      disabled={disabled}
      onClick={onOpen}
      type="button"
    >
      <Icon aria-hidden="true" className="mt-0.5 size-5 shrink-0 text-muted-foreground" />
      <span className="flex min-w-0 flex-1 flex-col gap-1">
        <span className="flex flex-wrap items-center gap-x-2 gap-y-1">
          <span className={cn('text-body', unread ? 'font-semibold' : 'font-normal')}>
            {notification.title}
          </span>
          {unread && (
            <span className="inline-flex items-center gap-1 text-note font-semibold text-primary">
              <Circle aria-hidden="true" className="size-2 fill-current" />
              {t(($) => $.page.notifications.list.unread)}
            </span>
          )}
        </span>
        <span className="text-body text-muted-foreground">{notification.body}</span>
        <time className="text-note text-muted-foreground" dateTime={notification.createdAt}>
          {arrived.text}
        </time>
      </span>
    </button>
  );
}

/** The empty inbox (UX-040: "No tienes notificaciones."), and the empty result of each filter. */
function EmptyInbox({ filter }: { filter: ReadFilter }) {
  const { t } = useTranslation();
  switch (filter) {
    case 'unread':
      return (
        <EmptyState
          body={t(($) => $.page.notifications.empty.unreadBody)}
          icon={Inbox}
          title={t(($) => $.page.notifications.empty.unreadTitle)}
        />
      );
    case 'read':
      return (
        <EmptyState
          body={t(($) => $.page.notifications.empty.readBody)}
          icon={Inbox}
          title={t(($) => $.page.notifications.empty.readTitle)}
        />
      );
    case 'all':
      return (
        <EmptyState
          body={t(($) => $.page.notifications.empty.body)}
          icon={Inbox}
          title={t(($) => $.page.notifications.empty.title)}
        />
      );
  }
}

/** The result of an action, in a region that takes the focus: a status when it went well, an alert when it did not. */
function NoticeMessage({
  notice,
  noticeRef,
  onRetry,
}: {
  notice: Notice;
  noticeRef: RefObject<HTMLDivElement | null>;
  onRetry: (notification: MyNotificationView) => void;
}) {
  const { t } = useTranslation();
  const failed = notice.kind !== 'allRead';
  return (
    <div
      className={cn(
        'flex flex-col items-start gap-2 rounded-card border p-4',
        failed ? 'border-status-danger' : 'border-border',
      )}
      ref={noticeRef}
      role={failed ? 'alert' : 'status'}
      tabIndex={-1}
    >
      <p>{noticeText(t, notice)}</p>
      {(notice.kind === 'openFailed' || notice.kind === 'markAllFailed') &&
        notice.supportCode !== null && (
          <p className="text-note tabular-nums text-muted-foreground">
            {t(($) => $.state.error.supportCode, { code: notice.supportCode })}
          </p>
        )}
      {notice.kind === 'openFailed' && (
        <Button
          onClick={() => {
            onRetry(notice.notification);
          }}
          variant="outline"
        >
          {t(($) => $.state.error.retry)}
        </Button>
      )}
    </div>
  );
}

function noticeText(t: Translate, notice: Notice): string {
  switch (notice.kind) {
    case 'allRead':
      return t(($) => $.page.notifications.markAll.done);
    case 'markAllFailed':
      return t(($) => $.page.notifications.markAll.failed);
    case 'openFailed':
      return t(($) => $.page.notifications.open.failed);
    case 'gone':
      return t(($) => $.page.notifications.open.gone);
    case 'noRoute':
      return t(($) => $.page.notifications.open.noRoute);
  }
}

/** The support code of an error of the API (09 §2.5), or null. */
function supportCodeOf(error: unknown): string | null {
  return error instanceof ApiProblem ? error.supportCode : null;
}
