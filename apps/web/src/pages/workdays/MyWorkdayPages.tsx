import { serverNow, type ApiProblem, type WorkdayCorrectionView } from '@jornada/api-client';
import { Button, EmptyState, ErrorState, PeriodPicker, formatMonth } from '@jornada/ui-web';
import { ArrowLeft, CalendarX, Lock } from 'lucide-react';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams, useSearchParams } from 'react-router';
import { myCorrectionPath } from '../corrections/corrections';
import { todayOf, validDate } from '../reports/reports';
import { LoadingRows } from '../schedules/SchedulesPage';
import { WorkdayDay, WorkdayDaysTable } from './WorkdayDay';
import {
  byDate,
  dayText,
  failureOf,
  monthRange,
  myDayPath,
  myHistoryPath,
  useMyWorkday,
  useMyWorkdays,
  validMonth,
} from './workdays';

/** A list or a day the API did not give: no permission over themselves, or anything else with its support code and "Reintentar". */
export function WorkdaysFailure({ error, onRetry }: { error: ApiProblem; onRetry: () => void }) {
  const { t } = useTranslation();
  return failureOf(error) === 'forbidden' ? (
    <EmptyState icon={Lock} title={t(($) => $.state.forbidden)} />
  ) : (
    <ErrorState onRetry={onRetry} supportCode={error.supportCode} />
  );
}

/**
 * The minimum of UX-020 in the web (`/mi/historial`, 09 §3.2 `[WT]`): the calculated workdays of the worker month by month, one row per date up to today,
 * each one that has a workday a link to its day (UX-021). The month goes in the address (`?mes=2026-11`), and the current one leaves it out. SUPUESTO:
 * the rest of UX-020 (filters, "Recientes", the pending items, the week) arrives with its own part; this list only leads to the day.
 */
export function MyHistoryPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const [today] = useState(() => todayOf(serverNow()));
  const [search, setSearch] = useSearchParams();
  const current = today.slice(0, 7);
  const month = validMonth(search.get('mes')) ?? current;
  const range = monthRange(month, today);
  const workdays = useMyWorkdays(range);
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.nav.myHistory)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.workdays.history.intro)}</p>
      <PeriodPicker
        granularity="month"
        onChange={(value) => {
          const date = validDate(value);
          if (date !== null) {
            const next = date.slice(0, 7);
            setSearch(next === current ? {} : { mes: next }, { replace: true });
          }
        }}
        value={`${month}-01`}
      />
      {range.shown.length === 0 ? (
        <EmptyState
          body={t(($) => $.page.workdays.history.empty.body)}
          icon={CalendarX}
          title={t(($) => $.page.workdays.history.empty.title)}
        />
      ) : workdays.isPending ? (
        <LoadingRows />
      ) : workdays.isError ? (
        <WorkdaysFailure error={workdays.error} onRetry={() => void workdays.refetch()} />
      ) : workdays.data.items.length === 0 ? (
        <EmptyState
          body={t(($) => $.page.workdays.history.empty.body)}
          icon={CalendarX}
          title={t(($) => $.page.workdays.history.empty.title)}
        />
      ) : (
        <WorkdayDaysTable
          caption={t(($) => $.page.workdays.history.caption, {
            period: formatMonth(`${month}-01`),
          })}
          linkOf={myDayPath}
          range={range}
          workdays={byDate(workdays.data.items)}
        />
      )}
    </section>
  );
}

/** "Volver a Mi historial", to the month of the day. */
function BackToHistory({ date }: { date: string | null }) {
  const { t } = useTranslation();
  return (
    <div>
      <Link
        className="inline-flex min-h-touch items-center gap-1 text-primary underline underline-offset-4"
        to={myHistoryPath(date === null ? null : date.slice(0, 7))}
      >
        <ArrowLeft aria-hidden="true" className="size-4" />
        {t(($) => $.page.workdays.history.back)}
      </Link>
    </div>
  );
}

/**
 * UX-021 in the web of the worker (`/mi/historial/2026-12-10`; 07 `GET /me/workdays/{workdayDate}`, Punch.ViewOwn): the state and the totals of the
 * day and `WorkdayTimeline`, read as their own ("Aplicada sin tu acuerdo · en disputa", "Tu nota"). "Ver historial de cambios" shows every step of
 * each correction, and each correction leads to its page (UX-023, BLK-F1-022 part 22d): "Revisar y responder este cambio" while it waits for the worker.
 * A date without a calculated workday answers 404: "No hay una jornada calculada de ese día". SUPUESTO (`PA-022-14`): "¿Algo está mal?" (UX-022) is not
 * in the web yet, since no read of 07 gives the worker the id of their own record that `POST /corrections` asks for, so the day does not offer it.
 */
export function MyWorkdayPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const { workdayDate = '' } = useParams();
  const date = validDate(workdayDate);
  const day = useMyWorkday(date);
  const [versions, setVersions] = useState(false);
  const title = (
    <h1 className="text-title font-semibold" id={headingId}>
      {date === null
        ? t(($) => $.nav.myHistory)
        : t(($) => $.page.workdays.mine.title, { day: dayText(t, date) })}
    </h1>
  );
  const notFound = (
    <EmptyState
      body={t(($) => $.page.workdays.mine.notFound.body)}
      icon={CalendarX}
      title={t(($) => $.page.workdays.mine.notFound.title)}
    />
  );
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <BackToHistory date={date} />
      {title}
      {date === null ? (
        notFound
      ) : day.isPending ? (
        <LoadingRows />
      ) : day.isError ? (
        failureOf(day.error) === 'notFound' ? (
          notFound
        ) : (
          <WorkdaysFailure error={day.error} onRetry={() => void day.refetch()} />
        )
      ) : (
        <>
          {day.data.corrections.length > 0 && (
            <div>
              <Button
                onClick={() => {
                  setVersions(!versions);
                }}
                type="button"
                variant="outline"
              >
                {versions
                  ? t(($) => $.page.workdays.mine.hideHistory)
                  : t(($) => $.page.workdays.mine.showHistory)}
              </Button>
            </div>
          )}
          <WorkdayDay
            correctionLink={(correction) => <CorrectionLink correction={correction} />}
            showVersions={versions}
            viewer="self"
            workday={day.data}
          />
        </>
      )}
    </section>
  );
}

/** The way from a correction of the day to its page (UX-023): to answer it while it waits for the worker, to read it whole otherwise. */
function CorrectionLink({ correction }: { correction: WorkdayCorrectionView }) {
  const { t } = useTranslation();
  const answers = correction.status === 'PendingEmployee' && correction.origin !== 'Employee';
  return (
    <Link
      className="inline-flex min-h-touch items-center self-start text-primary underline underline-offset-4"
      to={myCorrectionPath(correction.correctionId)}
    >
      {answers
        ? t(($) => $.page.workdays.timeline.correction.respond)
        : t(($) => $.page.workdays.timeline.correction.open)}
    </Link>
  );
}
