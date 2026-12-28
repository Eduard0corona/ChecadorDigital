import {
  getTimesheetsListMineQueryKey,
  serverNow,
  timesheetsListMine,
  type ApiProblem,
  type TimesheetListItem,
  type TimesheetPage,
} from '@jornada/api-client';
import { Button, EmptyState, formatLocalDate } from '@jornada/ui-web';
import { useInfiniteQuery } from '@tanstack/react-query';
import { CalendarCheck } from 'lucide-react';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { LoadingRows } from '../schedules/SchedulesPage';
import { WorkdaysFailure } from '../workdays/MyWorkdayPages';
import { knownStatus, myTimesheetPath, shownStatus, weekEndOf } from './timesheets';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The size of a page of the list (07 §1.5: 50 by default). */
const PAGE_SIZE = 50;

/** The status of a version in words (RN-188); one this web does not know yet says so. */
export function timesheetStatusText(t: Translate, status: string): string {
  const known = knownStatus(status);
  return known === null
    ? t(($) => $.page.myTimesheets.status.other)
    : t(($) => $.page.myTimesheets.status[known]);
}

/** The versions of the worker, a page at a time (07 GET /me/timesheets with `cursor`): read when asked, never polled. */
function useMyTimesheets() {
  return useInfiniteQuery<
    TimesheetPage,
    ApiProblem,
    { pages: TimesheetPage[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getTimesheetsListMineQueryKey({ limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      timesheetsListMine(
        pageParam === null ? { limit: PAGE_SIZE } : { limit: PAGE_SIZE, cursor: pageParam },
        { signal },
      ),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * The list of UX-024 in the web of the worker (`/mi/semana`, 09 §3.2 `[WT]`; BLK-F1-028 part 28g-1): every version of their weekly summary as the API
 * orders them (the most recent week first and, in a week, the newest version first, `PA-028-34`), also the replaced ones, which stay as the evidence of
 * what was shown (RN-169). Each one with its week, its number and its status, leading to its page. The term is said on the page of the version, in the
 * zone of the worker: the list does not know it.
 */
export function MyTimesheetsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const list = useMyTimesheets();
  const items = list.data?.pages.flatMap((page) => page.items) ?? [];
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.nav.myTimesheets)}
      </h1>
      <p className="max-w-prose">{t(($) => $.page.myTimesheets.intro)}</p>
      {list.isPending && <LoadingRows />}
      {list.isError && <WorkdaysFailure error={list.error} onRetry={() => void list.refetch()} />}
      {list.isSuccess && items.length === 0 && (
        <EmptyState
          body={t(($) => $.page.myTimesheets.empty.body)}
          icon={CalendarCheck}
          title={t(($) => $.page.myTimesheets.empty.title)}
        />
      )}
      {items.length > 0 && (
        <ul className="flex flex-col gap-2">
          {items.map((item) => (
            <TimesheetRow item={item} key={item.timesheetId} />
          ))}
        </ul>
      )}
      {list.hasNextPage && (
        <div>
          <Button
            aria-busy={list.isFetchingNextPage}
            disabled={list.isFetchingNextPage}
            onClick={() => void list.fetchNextPage()}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.myTimesheets.more)}
          </Button>
        </div>
      )}
    </section>
  );
}

/** One version: the link names its week and its number (WCAG 2.5.3: the visible words are its name), and its status follows. */
function TimesheetRow({ item }: { item: TimesheetListItem }) {
  const { t } = useTranslation();
  const week = t(($) => $.page.myTimesheets.week, {
    from: formatLocalDate(item.weekStart),
    to: formatLocalDate(weekEndOf(item.weekStart)),
  });
  const version = t(($) => $.page.myTimesheets.version, { version: String(item.version) });
  // A Pending past its last instant is shown "Sin respuesta" (D14), by instants only: the list does not know the zone.
  const status = shownStatus(item, serverNow());
  return (
    <li className="flex flex-col gap-1 rounded-card border border-border p-4">
      <Link
        className="inline-flex min-h-touch items-center self-start font-medium text-primary underline underline-offset-4"
        to={myTimesheetPath(item.timesheetId)}
      >
        {`${week} · ${version}`}
      </Link>
      <p className={status === 'Pending' ? 'font-semibold' : 'text-muted-foreground'}>
        {timesheetStatusText(t, status)}
      </p>
    </li>
  );
}
