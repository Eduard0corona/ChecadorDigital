import {
  getTimesheetsProgressQueryKey,
  serverNow,
  timesheetsProgress,
  type ApiProblem,
  type TimesheetProgress,
  type TimesheetProgressItem,
  type TimesheetsProgressParams,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import {
  Button,
  EmptyState,
  KpiTile,
  PeriodPicker,
  addDays,
  formatLocalDate,
  startOfWeek,
} from '@jornada/ui-web';
import { useInfiniteQuery } from '@tanstack/react-query';
import { CalendarCheck } from 'lucide-react';
import { type ReactNode, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { offsetText, shownStatus } from '../my/timesheets';
import { formatCount, formatRate, todayOf, useWeekStart, validDate } from '../reports/reports';
import { LoadingRows } from '../schedules/SchedulesPage';
import { weekdayText } from '../reviews/evidence';
import { WorkdaysFailure } from '../workdays/MyWorkdayPages';
import {
  countsOf,
  lastClosedWeek,
  progressStatusOf,
  rateOf,
  type ProgressStatus,
} from './progress';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The size of a page of the list (07 §1.5: 50 by default). */
const PAGE_SIZE = 50;

/** The status of a version in the words of HR (09 §2.5 `timesheet.ack.*`, `correction.status.pendingEmployee` for HR); any other says so. */
function statusText(t: Translate, status: string): string {
  const known = progressStatusOf(status);
  return known === null
    ? t(($) => $.page.timesheetProgress.status.other)
    : t(($) => $.page.timesheetProgress.status[known]);
}

/** An instant in the zone of reference with its offset, "14/12/2026 00:00 (UTC−06:00)": never read as the zone of the worker. */
function stamp(t: Translate, instant: string): string {
  return t(($) => $.page.timesheetProgress.stamp, {
    date: formatDate(instant, REFERENCE_ZONE),
    time: formatTime(instant, REFERENCE_ZONE),
    offset: offsetText(instant, REFERENCE_ZONE),
  });
}

/**
 * The conformity view for HR and managers (no UX id yet, PA-028-60) (BLK-F1-028 part 28g-2a; 09 §3.5 "Asistencia"; 07 `GET /timesheets`, Timesheet.View over others): the conformity of the
 * weekly summaries of one week in the scope of the person, which the API decides (D63): the counts of MET-046 and the last version of each worker, a
 * page at a time. The week goes in the address (`?semana=`, any day of it) and opens on the last one that ended; its first day is that of the tenant
 * (`useWeekStart`, RN-006). A counter filters the list (`?estado=`, 07 `status`), never the counts. A version past its term without an answer is
 * "Sin respuesta", never agreed (D14). The cases of objection are part 28g-2b.
 */
export function TimesheetProgressPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const [today] = useState(() => todayOf(serverNow()));
  const [search, setSearch] = useSearchParams();
  const weekStart = useWeekStart(true, today);
  const weekStartDay = weekStart.data ?? null;
  const asked = validDate(search.get('semana'));
  const filter = progressStatusOf(search.get('estado') ?? '');
  // The rule read is the one in force today (`useWeekStart`), not evidence of the rule of a past week (RN-006 has validities; recommendation of comment
  // 8166089565, PA-028-61): a date of the address is never moved to another first day; one that is not a first day under today's rule is said so.
  const week = weekStartDay === null ? null : (asked ?? lastClosedWeek(today, weekStartDay));
  const aligned = week === null || weekStartDay === null ? null : startOfWeek(week, weekStartDay);
  const go = (next: { week: string; filter: ProgressStatus | null }) => {
    setSearch(
      { semana: next.week, ...(next.filter === null ? {} : { estado: next.filter }) },
      { replace: true },
    );
  };
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.nav.timesheetProgress)}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.timesheetProgress.intro)}
      </p>
      {week === null || weekStartDay === null || aligned === null ? (
        weekStart.isPending || weekStart.isFetching ? (
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.timesheetProgress.weekLoading)}
          </p>
        ) : (
          <div className="flex flex-wrap items-center gap-2" role="alert">
            <p>{t(($) => $.page.timesheetProgress.weekStartFailed)}</p>
            <Button
              onClick={() => {
                void weekStart.refetch();
              }}
              type="button"
              variant="outline"
            >
              {t(($) => $.state.error.retry)}
            </Button>
          </div>
        )
      ) : aligned !== week ? (
        <Unresolved aligned={aligned} asked={week} filter={filter} />
      ) : (
        <>
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.timesheetProgress.rule, { weekday: weekdayText(t, week) })}
          </p>
          <PeriodPicker
            granularity="week"
            onChange={(value) => {
              const date = validDate(value);
              if (date !== null) {
                go({ week: startOfWeek(date, weekStartDay), filter });
              }
            }}
            value={week}
            weekStartDay={weekStartDay}
          />
          <Progress
            filter={filter}
            key={week}
            onFilter={(next) => {
              go({ week, filter: next });
            }}
            week={week}
          />
        </>
      )}
    </section>
  );
}

/**
 * A week of the address that is not a first day under the rule read today: it cannot be resolved without ambiguity, since it may have been the first
 * day under an earlier rule. Nothing is asked of `GET /timesheets` and the address is kept; the week that starts by today's rule is offered as a choice.
 */
function Unresolved({
  asked,
  aligned,
  filter,
}: {
  asked: string;
  aligned: string;
  filter: ProgressStatus | null;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const search = new URLSearchParams({
    semana: aligned,
    ...(filter === null ? {} : { estado: filter }),
  });
  return (
    <section
      aria-labelledby={headingId}
      className="flex max-w-prose flex-col gap-2 rounded-card border border-status-review bg-status-review-background p-4"
    >
      <h2 className="font-semibold" id={headingId}>
        {t(($) => $.page.timesheetProgress.unresolved.title)}
      </h2>
      <p>
        {t(($) => $.page.timesheetProgress.unresolved.body, {
          date: formatLocalDate(asked),
          weekday: weekdayText(t, aligned),
        })}
      </p>
      <Link
        className="inline-flex min-h-touch items-center self-start text-primary underline underline-offset-4"
        to={{ search: `?${search.toString()}` }}
      >
        {t(($) => $.page.timesheetProgress.unresolved.link, { date: formatLocalDate(aligned) })}
      </Link>
    </section>
  );
}

/** The progress of a week (07 GET /timesheets), its pages by cursor: read when asked, never polled. */
function useProgress(week: string, filter: ProgressStatus | null) {
  const params: TimesheetsProgressParams = {
    weekStart: week,
    ...(filter === null ? {} : { status: [filter] }),
    limit: PAGE_SIZE,
  };
  return useInfiniteQuery<
    TimesheetProgress,
    ApiProblem,
    { pages: TimesheetProgress[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getTimesheetsProgressQueryKey(params), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      timesheetsProgress(pageParam === null ? params : { ...params, cursor: pageParam }, {
        signal,
      }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
    // A new filter of the same week keeps the previous answer on screen until its own arrives, so the
    // counters (the same for every filter) never leave the page under the focus (WCAG 2.4.3, 3.2.2).
    // Another week never borrows them: its counts would be shown under the new week.
    placeholderData: (previous, previousQuery) =>
      sameWeek(previousQuery?.queryKey, week) ? previous : undefined,
  });
}

/** Whether a progress query key (07 GET /timesheets) reads the week given. */
function sameWeek(queryKey: readonly unknown[] | undefined, week: string): boolean {
  const params = queryKey?.[1];
  return (
    typeof params === 'object' &&
    params !== null &&
    (params as TimesheetsProgressParams).weekStart === week
  );
}

/** The counters of the week and the list of its workers. */
function Progress({
  week,
  filter,
  onFilter,
}: {
  week: string;
  filter: ProgressStatus | null;
  onFilter: (filter: ProgressStatus | null) => void;
}) {
  const { t } = useTranslation();
  const countersId = useId();
  const progress = useProgress(week, filter);
  // The last answer of this week (the component is keyed by the week): the counters are the same for every filter, so a filter
  // whose first read fails keeps them, with the failure inside the list (WCAG 2.4.3). Another week never borrows them.
  const [lastOfWeek, setLastOfWeek] = useState<{ pages: TimesheetProgress[] } | null>(null);
  // Only a transient failure (no network, 429, 5xx) keeps what was read of the week. A 401, a 403 or any other refusal, of the
  // first read, of a filter, of a next page or of a read again, forgets it and shows the refusal as such, so nothing read under the
  // previous authorization stays on screen (recommendation 8166801951; review 5080590530).
  const error = progress.error;
  const refused =
    error !== null && !(error.isNetworkError || error.status === 429 || error.status >= 500);
  if (refused) {
    if (lastOfWeek !== null) {
      setLastOfWeek(null);
    }
    return <WorkdaysFailure error={error} onRetry={() => void progress.refetch()} />;
  }
  if (progress.data !== undefined && progress.data !== lastOfWeek) {
    setLastOfWeek(progress.data);
  }
  if (progress.isPending) {
    return <LoadingRows />;
  }

  // Only a read with nothing of this week on screen replaces the page: a next page, a read again or a new filter that failed
  // keep the counters and the focus, and say so next to them (WCAG 2.4.3).
  // A transient failure of a new filter keeps the counters of the week, with the failure in the place of the rows.
  const failed = progress.data === undefined ? progress.error : null;
  const shown = progress.data ?? lastOfWeek;
  if (shown === null) {
    return failed === null ? (
      <LoadingRows />
    ) : (
      <WorkdaysFailure error={failed} onRetry={() => void progress.refetch()} />
    );
  }
  const filterFailed = failed !== null;

  const first = shown.pages[0];
  const items = filterFailed ? [] : shown.pages.flatMap((page) => page.items);
  const counts = first === undefined ? null : countsOf(first.counts);
  if (counts === null || counts.issued === 0) {
    return (
      <EmptyState
        body={t(($) => $.page.timesheetProgress.empty.body)}
        icon={CalendarCheck}
        title={t(($) => $.page.timesheetProgress.empty.title, { date: formatLocalDate(week) })}
      />
    );
  }

  const rated = (count: number | null) => {
    const rate = formatRate(rateOf(count, counts.closed));
    return rate === null || counts.closed === null
      ? t(($) => $.page.timesheetProgress.counters.noBase)
      : t(($) => $.page.timesheetProgress.counters.rate, {
          rate,
          closed: formatCount(counts.closed),
        });
  };
  const figure = (count: number | null) => (count === null ? null : formatCount(count));
  const tiles: {
    key: string;
    label: string;
    value: string | null;
    detail?: string;
    filter?: ProgressStatus;
  }[] = [
    {
      key: 'issued',
      label: t(($) => $.page.timesheetProgress.counters.issued),
      value: figure(counts.issued),
    },
    {
      key: 'pending',
      label: t(($) => $.page.timesheetProgress.counters.pending),
      value: figure(counts.pending),
      filter: 'Pending',
    },
    {
      key: 'acknowledged',
      label: t(($) => $.page.timesheetProgress.counters.acknowledged),
      value: figure(counts.acknowledged),
      detail: rated(counts.acknowledged),
      filter: 'Acknowledged',
    },
    {
      key: 'objected',
      label: t(($) => $.page.timesheetProgress.counters.objected),
      value: figure(counts.objected),
      detail: rated(counts.objected),
      filter: 'Objected',
    },
    {
      key: 'noResponse',
      label: t(($) => $.page.timesheetProgress.counters.noResponse),
      value: figure(counts.noResponse),
      detail: rated(counts.noResponse),
      filter: 'NoResponse',
    },
    {
      key: 'anyVersion',
      label: t(($) => $.page.timesheetProgress.counters.anyVersion),
      // Only the figure: the API counts it over every summary issued, also a week whose last version still waits, so it is not a
      // part of "respondidos o vencidos" and a rate over them could pass 100 % (MET-046 does not fix its base; review 5080601765).
      value: figure(counts.acknowledgedAnyVersion),
    },
    {
      key: 'objectedDates',
      label: t(($) => $.page.timesheetProgress.counters.objectedDates),
      value: figure(counts.objectedDates),
    },
  ];
  return (
    <>
      <section aria-labelledby={countersId} className="flex flex-col gap-3">
        <h2 className="text-body font-semibold" id={countersId}>
          {t(($) => $.page.timesheetProgress.counters.title)}
        </h2>
        <p className="max-w-prose text-note text-muted-foreground">
          {t(($) => $.page.timesheetProgress.counters.help)}
        </p>
        <ul
          aria-labelledby={countersId}
          className="grid grid-cols-[repeat(auto-fill,minmax(10rem,1fr))] gap-3"
        >
          {tiles.map((tile) => {
            const tileFilter = tile.filter;
            return (
              <li className="flex" key={tile.key}>
                <KpiTile
                  className="flex-1"
                  detail={tile.detail}
                  label={tile.label}
                  value={tile.value}
                  {...(tileFilter === undefined
                    ? {}
                    : {
                        // Touching the tile of the filter applied shows everybody again; the focus stays on the tile.
                        onToggle: () => {
                          onFilter(filter === tileFilter ? null : tileFilter);
                        },
                        pressed: filter === tileFilter,
                      })}
                />
              </li>
            );
          })}
        </ul>
      </section>
      <Workers
        filter={filter}
        hasMore={!filterFailed && progress.hasNextPage}
        items={items}
        loadingMore={progress.isFetchingNextPage}
        onMore={() => void progress.fetchNextPage()}
        onShowAll={() => {
          onFilter(null);
        }}
        failure={
          failed === null ? null : (
            <WorkdaysFailure error={failed} onRetry={() => void progress.refetch()} />
          )
        }
        moreFailed={progress.isFetchNextPageError}
        stale={progress.isRefetchError}
        updating={progress.isPlaceholderData}
        week={week}
      />
    </>
  );
}

/** The last version of each worker, as the API gives them (by worker, the counts above). */
function Workers({
  week,
  items,
  filter,
  hasMore,
  loadingMore,
  onMore,
  onShowAll,
  failure,
  moreFailed,
  stale,
  updating,
}: {
  week: string;
  items: TimesheetProgressItem[];
  filter: ProgressStatus | null;
  hasMore: boolean;
  loadingMore: boolean;
  onMore: () => void;
  onShowAll: () => void;
  /** The first read of the filter failed: the counters of the week stay, and the failure takes the place of the rows. */
  failure: ReactNode;
  /** The next page failed: the rows already read stay, with a notice next to the button. */
  moreFailed: boolean;
  /** A read again failed: what is on screen is the last read that arrived. */
  stale: boolean;
  /** The rows on screen are of the previous filter: they are not shown under the new one. */
  updating: boolean;
}) {
  const { t } = useTranslation();
  const titleId = useId();
  const titleRef = useRef<HTMLHeadingElement>(null);
  // The status of each version is the one of the API; the one of a Pending whose term ended while the page is open is "Sin respuesta" (D14).
  const now = serverNow();
  return (
    <section aria-busy={updating} aria-labelledby={titleId} className="flex flex-col gap-3">
      <h2 className="text-body font-semibold" id={titleId} ref={titleRef} tabIndex={-1}>
        {t(($) => $.page.timesheetProgress.list.title)}
      </h2>
      {filter !== null && (
        <div className="flex flex-wrap items-center gap-2">
          <p>
            {t(($) => $.page.timesheetProgress.list.filtered, { label: statusText(t, filter) })}
          </p>
          <Button
            onClick={() => {
              // The button leaves with the filter: the focus goes to the title of the list, not to the body.
              onShowAll();
              titleRef.current?.focus();
            }}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.timesheetProgress.list.showAll)}
          </Button>
        </div>
      )}
      <p className="max-w-prose text-note text-muted-foreground">
        {t(($) => $.page.timesheetProgress.zone, { zone: REFERENCE_ZONE })}
      </p>
      <p aria-live="polite" className="sr-only">
        {updating || failure !== null
          ? ''
          : t(($) => $.page.timesheetProgress.list.loaded, { count: items.length })}
      </p>
      {failure !== null ? (
        failure
      ) : updating ? (
        <LoadingRows />
      ) : items.length === 0 ? (
        <p>{t(($) => $.page.timesheetProgress.emptyFiltered)}</p>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full text-left">
            <caption className="sr-only">
              {t(($) => $.page.timesheetProgress.list.caption, {
                from: formatLocalDate(week),
                to: formatLocalDate(addDays(week, 6)),
              })}
            </caption>
            <thead>
              <tr className="border-b border-border">
                <th className="p-2" scope="col">
                  {t(($) => $.page.timesheetProgress.list.employee)}
                </th>
                <th className="p-2" scope="col">
                  {t(($) => $.page.timesheetProgress.list.version)}
                </th>
                <th className="p-2" scope="col">
                  {t(($) => $.page.timesheetProgress.list.status)}
                </th>
                <th className="p-2" scope="col">
                  {t(($) => $.page.timesheetProgress.list.delivered)}
                </th>
                <th className="p-2" scope="col">
                  {t(($) => $.page.timesheetProgress.list.due)}
                </th>
                <th className="p-2" scope="col">
                  {t(($) => $.page.timesheetProgress.list.case)}
                </th>
              </tr>
            </thead>
            <tbody>
              {items.map((item) => (
                <tr className="border-b border-border" key={item.timesheetId}>
                  <th className="p-2 font-medium" scope="row">
                    {item.employee.displayName}
                  </th>
                  <td className="p-2 tabular-nums">{String(item.version)}</td>
                  <td className="p-2">{statusText(t, shownStatus(item, now))}</td>
                  <td className="p-2 tabular-nums">{stamp(t, item.deliveredAt)}</td>
                  <td className="p-2 tabular-nums">{stamp(t, item.responseDueAt)}</td>
                  <td className="p-2">
                    {item.objectionCaseId === null
                      ? t(($) => $.page.timesheetProgress.list.noCase)
                      : t(($) => $.page.timesheetProgress.list.hasCase)}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {!updating && hasMore && (
        <div>
          <Button
            aria-busy={loadingMore}
            disabled={loadingMore}
            onClick={onMore}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.timesheetProgress.list.more)}
          </Button>
          {moreFailed && <p role="alert">{t(($) => $.page.timesheetProgress.list.moreFailed)}</p>}
        </div>
      )}
      {stale && !moreFailed && (
        <p className="text-note text-muted-foreground" role="status">
          {t(($) => $.page.timesheetProgress.list.stale)}
        </p>
      )}
    </section>
  );
}
