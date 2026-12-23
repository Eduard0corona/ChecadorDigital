import { serverNow } from '@jornada/api-client';
import { Button, EmptyState, PeriodPicker, formatLocalDate, formatMonth } from '@jornada/ui-web';
import { CalendarX } from 'lucide-react';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { useSession } from '../../app/session';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { todayOf, validDate } from '../reports/reports';
import { LoadingRows } from '../schedules/SchedulesPage';
import { HistorySummary } from './HistorySummary';
import { MonthCalendar } from './MonthCalendar';
import { SessionEndedNotice, WorkdaysFailure } from './MyWorkdayPages';
import { WorkdayDaysTable } from './WorkdayDay';
import {
  MY_SUMMARY_PERMISSION,
  byDate,
  historySearchOf,
  historyViewOf,
  monthRange,
  myDayPath,
  useMySummary,
  useMyWeekStart,
  useMyWorkdays,
  weekRange,
  type DayRange,
  type HistoryView,
} from './workdays';

/**
 * UX-020 in the web of the worker (`/mi/historial`, 09 §3.2 `[WT]`; BLK-F1-022 part 22b and BLK-F1-027 part 27g-1): "Semana | Mes" (item 1), the
 * period with ‹ › (item 2), its summary from 07 `GET /me/summary` (item 3), the week as one row per day with its badges (item 4, `WorkdayDaysTable`) and
 * the month as a calendar with an icon per day and its legend (item 5, `MonthCalendar`), with its alternative list (A11y). A day leads to UX-021. The
 * month is what `/mi/historial` opens (`?mes=`) and the week goes in `?semana=` (any day of it). The first day of the week is that of the tenant, as
 * the summary says it (`useMyWeekStart`), never a constant. Without Report.View (the summary over themselves) the page is the month as a list, as in
 * part 22b. A read that answers 401 leaves "Tu sesión terminó" alone on the page, without the ways to read again (09 §2.5; part 22e-1).
 *
 * SUPUESTO: "Descargar mi registro (PDF)" (item 6, → UX-042) is not offered: the certificate (BLK-F1-027 parts 27e-1 and 27f, D62) and its section of
 * UX-042 (part 27g-2) do not exist yet, and a button that leads to no PDF would promise one. The web has no offline mode (S-09): the cache of 31 days
 * and "Actualizado al …" are of the app (part 27h).
 */
export function MyHistoryPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const session = useSession();
  const [today] = useState(() => todayOf(serverNow()));
  const [search, setSearch] = useSearchParams();
  const canSummarize = session.permissions.includes(MY_SUMMARY_PERMISSION);
  const asked = historyViewOf(search, today);
  // Without the summary nothing tells the first day of the week: the month of the day asked, as a list.
  const view: HistoryView =
    canSummarize || asked.mode === 'month'
      ? asked
      : { mode: 'month', month: asked.day.slice(0, 7) };
  const weekStart = useMyWeekStart(canSummarize, today);
  const weekStartDay = canSummarize ? (weekStart.data ?? null) : null;
  const range: DayRange | null =
    view.mode === 'month'
      ? monthRange(view.month, today)
      : weekStartDay === null
        ? null
        : weekRange(view.day, weekStartDay, today);
  const workdays = useMyWorkdays(range);
  const summary = useMySummary(range, view.mode, canSummarize);
  const sessionEnded = [weekStart, workdays, summary].some((query) => query.error?.status === 401);
  const go = (next: HistoryView) => {
    setSearch(historySearchOf(next, today), { replace: true });
  };

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.nav.myHistory)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.workdays.history.intro)}</p>
      {sessionEnded ? (
        <SessionEndedNotice />
      ) : (
        <>
          <div className="flex flex-wrap items-center gap-3">
            {canSummarize && <ModeSwitch onChange={go} today={today} view={view} />}
            {view.mode === 'month' ? (
              <PeriodPicker
                granularity="month"
                onChange={(value) => {
                  const date = validDate(value);
                  if (date !== null) {
                    go({ mode: 'month', month: date.slice(0, 7) });
                  }
                }}
                value={`${view.month}-01`}
              />
            ) : (
              weekStartDay !== null && (
                <PeriodPicker
                  granularity="week"
                  onChange={(value) => {
                    const date = validDate(value);
                    if (date !== null) {
                      go({ mode: 'week', day: date });
                    }
                  }}
                  value={view.day}
                  weekStartDay={weekStartDay}
                />
              )
            )}
          </div>
          {range === null ? (
            weekStart.isPending ? (
              <p className="text-note text-muted-foreground">
                {t(($) => $.page.workdays.history.weekStartLoading)}
              </p>
            ) : (
              <div className="flex flex-wrap items-center gap-2" role="alert">
                <p>{t(($) => $.page.workdays.history.weekStartFailed)}</p>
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
          ) : (
            <>
              {/* 09 §8.2: what the new period brought is announced; the focus stays on the arrows. */}
              <p aria-live="polite" className="sr-only">
                {workdays.isSuccess
                  ? view.mode === 'week'
                    ? t(($) => $.page.workdays.history.loaded.week, {
                        count: workdays.data.items.length,
                      })
                    : t(($) => $.page.workdays.history.loaded.month, {
                        count: workdays.data.items.length,
                      })
                  : ''}
              </p>
              {canSummarize && range.shown.length > 0 && (
                <HistorySummary
                  mode={view.mode}
                  summary={summary}
                  zone={workdays.data?.items.at(0)?.referenceTimeZone ?? REFERENCE_ZONE}
                />
              )}
              <HistoryDays
                range={range}
                view={view}
                weekStartDay={weekStartDay}
                weekStartPending={canSummarize && weekStart.isPending}
                workdays={workdays}
                today={today}
              />
            </>
          )}
        </>
      )}
    </section>
  );
}

/** UX-020 item 1: the segmented "Semana | Mes", two buttons that say which one is pressed. A week opens on today or on the first day of its month. */
function ModeSwitch({
  view,
  today,
  onChange,
}: {
  view: HistoryView;
  today: string;
  onChange: (view: HistoryView) => void;
}) {
  const { t } = useTranslation();
  return (
    <div
      aria-label={t(($) => $.page.workdays.history.modes.label)}
      className="inline-flex gap-1 rounded-card border border-border p-1"
      role="group"
    >
      <Button
        aria-pressed={view.mode === 'week'}
        onClick={() => {
          if (view.mode === 'month') {
            onChange({
              mode: 'week',
              day: view.month === today.slice(0, 7) ? today : `${view.month}-01`,
            });
          }
        }}
        type="button"
        variant={view.mode === 'week' ? 'default' : 'ghost'}
      >
        {t(($) => $.page.workdays.history.modes.week)}
      </Button>
      <Button
        aria-pressed={view.mode === 'month'}
        onClick={() => {
          if (view.mode === 'week') {
            onChange({ mode: 'month', month: view.day.slice(0, 7) });
          }
        }}
        type="button"
        variant={view.mode === 'month' ? 'default' : 'ghost'}
      >
        {t(($) => $.page.workdays.history.modes.month)}
      </Button>
    </div>
  );
}

/**
 * The days of the period: the week as rows (UX-020 item 4); the month as a calendar when the first day of the week is known, with "Ver como lista"
 * for its alternative list, or as that list alone. The change of view is announced (09 §8.2) without moving the focus.
 */
function HistoryDays({
  view,
  range,
  today,
  weekStartDay,
  weekStartPending,
  workdays,
}: {
  view: HistoryView;
  range: DayRange;
  today: string;
  weekStartDay: number | null;
  weekStartPending: boolean;
  workdays: ReturnType<typeof useMyWorkdays>;
}) {
  const { t } = useTranslation();
  const [asList, setAsList] = useState(false);
  const [announcement, setAnnouncement] = useState('');
  const empty =
    view.mode === 'week' ? (
      <EmptyState
        body={t(($) => $.page.workdays.history.weekEmpty.body)}
        icon={CalendarX}
        title={t(($) => $.page.workdays.history.weekEmpty.title)}
      />
    ) : (
      <EmptyState
        body={t(($) => $.page.workdays.history.empty.body)}
        icon={CalendarX}
        title={t(($) => $.page.workdays.history.empty.title)}
      />
    );
  if (range.shown.length === 0) {
    return empty;
  }

  if (workdays.isPending || (view.mode === 'month' && weekStartPending)) {
    return <LoadingRows />;
  }

  if (workdays.isError) {
    return <WorkdaysFailure error={workdays.error} onRetry={() => void workdays.refetch()} />;
  }

  if (workdays.data.items.length === 0) {
    return empty;
  }

  const days = byDate(workdays.data.items);
  const list = (
    <WorkdayDaysTable
      caption={
        view.mode === 'week'
          ? t(($) => $.page.workdays.history.weekCaption, {
              from: formatLocalDate(range.from),
              to: formatLocalDate(range.to),
            })
          : t(($) => $.page.workdays.history.caption, {
              period: formatMonth(`${view.month}-01`),
            })
      }
      linkOf={myDayPath}
      range={range}
      workdays={days}
    />
  );
  if (view.mode === 'week' || weekStartDay === null) {
    return list;
  }

  return (
    <div className="flex flex-col gap-3">
      <div>
        <Button
          onClick={() => {
            setAsList(!asList);
            setAnnouncement(
              asList
                ? t(($) => $.page.workdays.history.calendar.shownCalendar)
                : t(($) => $.page.workdays.history.calendar.shownList),
            );
          }}
          type="button"
          variant="outline"
        >
          {asList
            ? t(($) => $.page.workdays.history.calendar.asCalendar)
            : t(($) => $.page.workdays.history.calendar.asList)}
        </Button>
      </div>
      <p aria-live="polite" className="sr-only">
        {announcement}
      </p>
      {asList ? (
        list
      ) : (
        <MonthCalendar
          month={view.month}
          today={today}
          weekStartDay={weekStartDay}
          workdays={days}
        />
      )}
    </div>
  );
}
