import { serverNow } from '@jornada/api-client';
import { Button, EmptyState, PeriodPicker, formatLocalDate } from '@jornada/ui-web';
import { ArrowLeft, CalendarX, SearchX } from 'lucide-react';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, Navigate, useParams, useSearchParams } from 'react-router';
import { useSession } from '../../app/session';
import { PROPOSAL_PERMISSIONS, proposalPath } from '../corrections/corrections';
import { todayOf, useWeekStart, validDate } from '../reports/reports';
import { LoadingRows } from '../schedules/SchedulesPage';
import { WorkdaysFailure } from './MyWorkdayPages';
import { WorkdayDay, WorkdayDaysTable } from './WorkdayDay';
import {
  byDate,
  dayText,
  employeeDayPath,
  employeeWeekPath,
  failureOf,
  useEmployeeWorkday,
  useEmployeeWorkdays,
  weekRange,
} from './workdays';

/**
 * 07 answers 404 alike to a worker out of the scope, of another tenant or that does not exist, and to a day out of the scope: the page says "No
 * encontrada o fuera de tu alcance" and never which one it was.
 */
function NotFoundOrOutOfScope() {
  const { t } = useTranslation();
  return (
    <EmptyState
      body={t(($) => $.page.workdays.employee.notFound.body)}
      icon={SearchX}
      title={t(($) => $.page.workdays.employee.notFound.title)}
    />
  );
}

/**
 * UX-055 in the web of managers and HR (`/personas/{employeeId}/jornada`; 07 `GET /employees/{employeeId}/workdays`, Punch.View, the API keeps to the
 * scope): the workdays of a worker week by week, with ‹ › to move and the week in the address (`?semana=`, any day of it; the current one leaves it
 * out), one row per date up to today, each that has a workday a link to its day. The first day of the week is that of the tenant (`useWeekStart`),
 * never a constant. SUPUESTO (`PA-022-6`): the API gives no name, work site, schedule or agreement of the worker with the workdays, so the header
 * shows none of them.
 */
export function EmployeeWorkdaysPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const { employeeId = '' } = useParams();
  const [today] = useState(() => todayOf(serverNow()));
  const [search, setSearch] = useSearchParams();
  const day = validDate(search.get('semana')) ?? today;
  const weekStart = useWeekStart(true, today);
  const weekStartDay = weekStart.data ?? null;
  const range = weekStartDay === null ? null : weekRange(day, weekStartDay, today);
  const workdays = useEmployeeWorkdays(employeeId, range);
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.workdays.employee.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.workdays.employee.intro)}
      </p>
      {range === null || weekStartDay === null ? (
        weekStart.isPending || weekStart.isFetching ? (
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.reports.choice.weekLoading)}
          </p>
        ) : (
          <div className="flex flex-wrap items-center gap-2" role="alert">
            <p>{t(($) => $.page.workdays.employee.weekStartFailed)}</p>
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
          <PeriodPicker
            granularity="week"
            onChange={(value) => {
              const date = validDate(value);
              if (date !== null) {
                setSearch(date === today ? {} : { semana: date }, { replace: true });
              }
            }}
            value={day}
            weekStartDay={weekStartDay}
          />
          {/* 09 §8.2: what the new week brought is announced; the focus stays on the arrows. */}
          <p aria-live="polite" className="sr-only">
            {workdays.isSuccess
              ? t(($) => $.page.workdays.employee.loaded, { count: workdays.data.items.length })
              : ''}
          </p>
          {range.shown.length === 0 ? (
            <EmptyState
              body={t(($) => $.page.workdays.employee.empty.body)}
              icon={CalendarX}
              title={t(($) => $.page.workdays.employee.empty.title)}
            />
          ) : workdays.isPending ? (
            <LoadingRows />
          ) : workdays.isError ? (
            failureOf(workdays.error) === 'notFound' ? (
              <NotFoundOrOutOfScope />
            ) : (
              <WorkdaysFailure error={workdays.error} onRetry={() => void workdays.refetch()} />
            )
          ) : workdays.data.items.length === 0 ? (
            <EmptyState
              body={t(($) => $.page.workdays.employee.empty.body)}
              icon={CalendarX}
              title={t(($) => $.page.workdays.employee.empty.title)}
            />
          ) : (
            <WorkdayDaysTable
              caption={t(($) => $.page.workdays.employee.caption, {
                from: formatLocalDate(range.from),
                to: formatLocalDate(range.to),
              })}
              linkOf={(date) => employeeDayPath(employeeId, date)}
              range={range}
              workdays={byDate(workdays.data.items)}
            />
          )}
        </>
      )}
    </section>
  );
}

/**
 * The day of a worker in UX-055 (`/personas/{employeeId}/jornada/2026-12-10`; 07 `GET /employees/{employeeId}/workdays/{workdayDate}`, Punch.View):
 * the state and the totals of the day and `WorkdayTimeline` with the evidence of each punch and every step of each correction, who did it and when.
 * "Proponer corrección" (F-10, BLK-F1-022 part 22d) leads to its sheet only for whoever holds the permissions of the proposal over others: without them
 * the button does not exist (RF-COR-002 CA2), and the API decides anyway (the scope, the policy that lets a manager propose).
 */
export function EmployeeWorkdayPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const { employeeId = '', workdayDate = '' } = useParams();
  const date = validDate(workdayDate);
  const day = useEmployeeWorkday(employeeId, date);
  const overOthers = new Set(useSession().permissionsOverOthers);
  const proposes = PROPOSAL_PERMISSIONS.every((permission) => overOthers.has(permission));
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <div>
        <Link
          className="inline-flex min-h-touch items-center gap-1 text-primary underline underline-offset-4"
          to={employeeWeekPath(employeeId, date)}
        >
          <ArrowLeft aria-hidden="true" className="size-4" />
          {t(($) => $.page.workdays.employee.week)}
        </Link>
      </div>
      <h1 className="text-title font-semibold" id={headingId}>
        {date === null
          ? t(($) => $.page.workdays.employee.title)
          : t(($) => $.page.workdays.employee.dayTitle, { day: dayText(t, date) })}
      </h1>
      {date === null ? (
        <NotFoundOrOutOfScope />
      ) : day.isPending ? (
        <LoadingRows />
      ) : day.isError ? (
        failureOf(day.error) === 'notFound' ? (
          <NotFoundOrOutOfScope />
        ) : (
          <WorkdaysFailure error={day.error} onRetry={() => void day.refetch()} />
        )
      ) : (
        <>
          {proposes && (
            <div>
              <Button asChild>
                <Link to={proposalPath(employeeId, date)}>
                  {t(($) => $.page.corrections.propose.action)}
                </Link>
              </Button>
            </div>
          )}
          <WorkdayDay showEvidence showVersions viewer="other" workday={day.data} />
        </>
      )}
    </section>
  );
}

/**
 * The neutral link of N-14 escalated (`/employees/{employeeId}/workdays/{workdayDate}`, the resource of 07; `PA-021-27`): the web takes it to the day of
 * UX-055, replacing it in the history, where the permission and the scope are checked as for any other way in.
 */
export function WorkdayLinkRedirect() {
  const { employeeId = '', workdayDate = '' } = useParams();
  return <Navigate replace to={employeeDayPath(employeeId, workdayDate)} />;
}
