import type { ApiProblem, MySummaryView } from '@jornada/api-client';
import { formatDuration } from '@jornada/i18n';
import { ErrorState } from '@jornada/ui-web';
import type { UseQueryResult } from '@tanstack/react-query';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { countOf } from '../home/dashboard';
import { formatCount } from '../reports/reports';
import { LoadingRows } from '../schedules/SchedulesPage';
import {
  countOfMetric,
  minutesOfMetric,
  signedDuration,
  whenOf,
  type HistoryView,
} from './workdays';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The notices of 07 `GET /me/summary` the page knows how to say (the legend of D54, DD-2); another one is left out. */
function noticeText(t: Translate, notice: string): string | null {
  switch (notice) {
    case 'AuthorizedAbsencesNotRecorded':
      return t(($) => $.page.workdays.history.summary.notice.AuthorizedAbsencesNotRecorded);
    case 'AuthorizedOvertimeNotRecorded':
      return t(($) => $.page.workdays.history.summary.notice.AuthorizedOvertimeNotRecorded);
    default:
      return null;
  }
}

/**
 * The summary of the period of UX-020 (item 3; 07 `GET /me/summary`, BLK-F1-027 part 27b-2), for the week or the month shown: worked against
 * scheduled ("38 h 10 min de 46 h 00 min programadas"), its difference, the days without a record ("Sin registro", never an absence: D63), with a
 * provisional calculation or a punch under review (one count, with its help), corrected, in dispute and incomplete, and the lates and the overtime, which say that they are not calculated yet while the API has no
 * source for them (`null`, never 0: BLK-F2-005, BLK-F2-011), with the legend of D54. A figure without a source says "Sin dato".
 */
export function HistorySummary({
  mode,
  summary,
  zone,
}: {
  mode: HistoryView['mode'];
  summary: UseQueryResult<MySummaryView, ApiProblem>;
  /** The zone of reference of the days shown (05 §2.4), for the moment of the figures; that of the API without days. */
  zone: string;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="text-body font-semibold" id={headingId}>
        {mode === 'week'
          ? t(($) => $.page.workdays.history.summary.week)
          : t(($) => $.page.workdays.history.summary.month)}
      </h2>
      {summary.isPending ? (
        <LoadingRows />
      ) : summary.isError ? (
        <ErrorState
          onRetry={() => void summary.refetch()}
          supportCode={summary.error.supportCode}
        />
      ) : (
        <SummaryFigures summary={summary.data} zone={zone} />
      )}
    </section>
  );
}

function SummaryFigures({ summary, zone }: { summary: MySummaryView; zone: string }) {
  const { t } = useTranslation();
  const noticesId = useId();
  const totals = summary.totals;
  const days = countOf(totals.days) ?? 0;
  const worked = minutesOfMetric(totals.workedHours);
  const scheduled = minutesOfMetric(totals.scheduledHours);
  const unavailable = t(($) => $.page.workdays.history.summary.unavailable);
  const count = (value: number | null) => (value === null ? unavailable : formatCount(value));
  const lates = countOfMetric(totals.lates);
  const notified = countOfMetric(totals.notifiedLates);
  const overtime = minutesOfMetric(totals.overtimeHours);
  const provisional = minutesOfMetric(totals.provisionalHours) ?? 0;
  const disputed = minutesOfMetric(totals.disputedHours) ?? 0;
  // A row may carry a help of its own, a second description of its term (`dd`), under its value.
  const rows: [string, string, string?][] = [
    [
      t(($) => $.page.workdays.history.summary.difference),
      worked === null || scheduled === null
        ? unavailable
        : signedDuration(countOf(totals.differenceMinutes) ?? 0),
    ],
    [
      t(($) => $.page.workdays.history.summary.withoutRecord),
      count(countOfMetric(totals.daysWithoutRecord)),
    ],
    [
      t(($) => $.page.workdays.history.summary.underReview),
      count(countOfMetric(totals.underReviewDays)),
      t(($) => $.page.workdays.history.summary.underReviewHelp),
    ],
    [
      t(($) => $.page.workdays.history.summary.corrected),
      count(countOfMetric(totals.correctedDays)),
    ],
    [t(($) => $.page.workdays.history.summary.disputed), count(countOfMetric(totals.disputedDays))],
    [
      t(($) => $.page.workdays.history.summary.incomplete),
      count(countOfMetric(totals.incompleteDays)),
    ],
    [
      t(($) => $.page.workdays.history.summary.lates),
      lates === null
        ? t(($) => $.page.workdays.history.summary.notYet.lates)
        : notified === null
          ? formatCount(lates)
          : t(($) => $.page.workdays.history.summary.latesNotified, {
              lates: formatCount(lates),
              notified: formatCount(notified),
            }),
    ],
    [
      t(($) => $.page.workdays.history.summary.overtime),
      overtime === null
        ? t(($) => $.page.workdays.history.summary.notYet.overtime)
        : formatDuration(overtime),
    ],
  ];
  const notices = summary.notices.flatMap((notice) => noticeText(t, notice) ?? []);
  return (
    <>
      {days === 0 ? (
        <p>{t(($) => $.page.workdays.history.summary.none)}</p>
      ) : (
        <>
          <p className="text-title font-semibold tabular-nums">
            {worked === null
              ? unavailable
              : scheduled === null
                ? t(($) => $.page.workdays.history.summary.workedOnly, {
                    worked: formatDuration(worked),
                  })
                : t(($) => $.page.workdays.history.summary.worked, {
                    worked: formatDuration(worked),
                    scheduled: formatDuration(scheduled),
                  })}
          </p>
          <dl className="grid max-w-xl grid-cols-[auto_1fr] gap-x-6 gap-y-1">
            {rows.map(([term, value, help]) => (
              <div className="contents" key={term}>
                <dt className="text-muted-foreground">{term}</dt>
                <dd className="tabular-nums">{value}</dd>
                {help !== undefined && (
                  <dd className="col-start-2 max-w-prose text-note text-muted-foreground">
                    {help}
                  </dd>
                )}
              </div>
            ))}
          </dl>
          {provisional > 0 && (
            <p>
              {t(($) => $.page.workdays.history.summary.provisional, {
                duration: formatDuration(provisional),
              })}
            </p>
          )}
          {disputed > 0 && (
            <p>
              {t(($) => $.page.workdays.history.summary.disputedHours, {
                duration: formatDuration(disputed),
              })}
            </p>
          )}
        </>
      )}
      {notices.length > 0 && (
        <div className="flex flex-col gap-1">
          <h3 className="text-body font-semibold" id={noticesId}>
            {t(($) => $.page.workdays.history.summary.notices)}
          </h3>
          <ul aria-labelledby={noticesId} className="list-disc pl-5 text-note">
            {notices.map((notice) => (
              <li key={notice}>{notice}</li>
            ))}
          </ul>
        </div>
      )}
      {summary.dataAsOf !== null && (
        <p className="text-note text-muted-foreground">
          {t(($) => $.page.workdays.history.summary.dataAsOf, {
            ...whenOf(summary.dataAsOf, zone),
          })}
        </p>
      )}
    </>
  );
}
