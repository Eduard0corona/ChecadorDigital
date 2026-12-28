import {
  getTimesheetsGetMineQueryKey,
  getTimesheetsListMineQueryKey,
  serverNow,
  timesheetsAcknowledge,
  timesheetsObject,
  useTimesheetsGetMine,
  type ApiProblem,
  type TimesheetAcknowledgement,
  type TimesheetAcknowledgementRequest,
  type TimesheetDayView,
  type TimesheetDetail,
  type TimesheetObjection,
  type TimesheetObjectionRequest,
  type TimesheetWorkdayView,
} from '@jornada/api-client';
import { formatDate, formatDuration, formatTime } from '@jornada/i18n';
import { Button, EmptyState, formatLocalDate } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, CalendarClock, FileX, Info } from 'lucide-react';
import { useId, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useSession } from '../../app/session';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { daysLeft, wallOf } from '../corrections/proposal';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { WorkdaysFailure } from '../workdays/MyWorkdayPages';
import {
  OWN_WORKDAYS_PERMISSION,
  dayKindChipOf,
  dayText,
  failureOf,
  flagText,
  timeText,
  typeText,
  useMyWorkdays,
} from '../workdays/workdays';
import { timesheetStatusText } from './MyTimesheetsPage';
import {
  MY_TIMESHEETS_PATH,
  answerFailure,
  answerable,
  datesOf,
  disputedCount,
  hasEstimated,
  hasNoRecord,
  inDoubt,
  isOpen,
  isSuperseded,
  myTimesheetPath,
  rangeOf,
  showsCode,
  totalsOf,
  underReviewCount,
  weekEndOf,
  type AnswerFailure,
} from './timesheets';

type Translate = ReturnType<typeof useTranslation>['t'];

/** What the last answer said: a result (`failure` null) or why it was not recorded. */
interface Outcome {
  text: string;
  failure: AnswerFailure | null;
  supportCode: string | null;
}

/** One answer as it goes to the API: its kind and its body. While its outcome is in doubt it is frozen, with its key (07 §1.4). */
type Attempt =
  | { kind: 'acknowledge'; body: TimesheetAcknowledgementRequest }
  | { kind: 'object'; body: TimesheetObjectionRequest };

/**
 * UX-024 in the web of the worker (09 §3.2 `/mi/semana/{id}`, F-12; RF-COR-009, D14, D21, D29, D37; BLK-F1-028 part 28g-1): one version of the weekly
 * summary as the API gives it (07 `GET /me/timesheets/{id}`, 28e-2), the document that was hashed, read day by day; the version and when it was
 * delivered; the notice of a newer version; the totals the document holds; "Sin registro" on a date without punches; the term and "Sí, estoy de
 * acuerdo" / "No, quiero objetar", which answer with the `contentSha256` of what is shown (RN-188). A version that is not theirs is the 404 of one that
 * does not exist.
 */
export function MyTimesheetPage() {
  const { t } = useTranslation();
  const { timesheetId = '' } = useParams();
  const detail = useTimesheetsGetMine(encodeURIComponent(timesheetId));
  const back = (
    <Link
      className="inline-flex min-h-touch items-center gap-1 self-start text-primary underline underline-offset-4"
      to={MY_TIMESHEETS_PATH}
    >
      <ArrowLeft aria-hidden="true" className="size-4" />
      {t(($) => $.page.myTimesheet.back)}
    </Link>
  );
  if (detail.isPending) {
    return (
      <section aria-busy="true" className="flex flex-col gap-4">
        {back}
        <LoadingRows />
      </section>
    );
  }

  if (detail.isError) {
    return (
      <section className="flex flex-col gap-4">
        {back}
        {failureOf(detail.error) === 'notFound' ? (
          <EmptyState
            body={t(($) => $.page.myTimesheet.notFound.body)}
            icon={FileX}
            title={t(($) => $.page.myTimesheet.notFound.title)}
          />
        ) : (
          <WorkdaysFailure error={detail.error} onRetry={() => void detail.refetch()} />
        )}
      </section>
    );
  }

  return <MyTimesheet back={back} detail={detail.data} key={detail.data.timesheetId} />;
}

function MyTimesheet({ detail, back }: { detail: TimesheetDetail; back: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  const session = useSession();
  const dates = datesOf(detail.content);
  const canReadDays = session.permissions.includes(OWN_WORKDAYS_PERMISSION);
  // The zone of the worker that week: the document holds instants only, and their workdays carry the zone (RN-003). SUPUESTO: the zone of the last
  // workday of the week, as the week closes in the zone of its last date (`PA-028-2`); the zone of reference, said as such, without one.
  const workdays = useMyWorkdays(
    { from: detail.weekStart, to: weekEndOf(detail.weekStart), shown: dates },
    canReadDays,
  );
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  // Answered here: the buttons leave at once, before the version is read again, so a second press answers nothing.
  const [answered, setAnswered] = useState(false);
  // Until the zone is known no time is shown, nor can the version be answered: no time is read in one zone and then moves to another under the answer.
  if (canReadDays && workdays.isLoading) {
    return (
      <section aria-busy="true" className="flex flex-col gap-4">
        {back}
        <LoadingRows />
      </section>
    );
  }

  const known = workdays.data?.items.at(-1)?.referenceTimeZone ?? null;
  const zone = known ?? REFERENCE_ZONE;
  const now = serverNow();
  const superseded = isSuperseded(detail);
  const open = isOpen(detail, now);
  const answers = !answered && answerable(detail, now, session.permissions);
  const version = String(detail.version);
  const totals = totalsOf(detail.content);
  const underReview = underReviewCount(detail.content);
  const disputed = disputedCount(detail.content);
  const left = daysLeft(detail.responseDueAt, now, zone);
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-6">
      {back}
      <div className="flex flex-col gap-2">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.myTimesheet.title, {
            from: formatLocalDate(detail.weekStart),
            to: formatLocalDate(weekEndOf(detail.weekStart)),
          })}
        </h1>
        <p>
          {t(($) => $.page.myTimesheet.version, {
            version,
            date: formatDate(detail.deliveredAt, zone),
            time: formatTime(detail.deliveredAt, zone),
          })}
        </p>
        <p className="font-medium">{timesheetStatusText(t, detail.status)}</p>
      </div>
      {superseded && (
        <div className="flex max-w-prose flex-col gap-2 rounded-card border border-status-review bg-status-review-background p-4">
          <h2 className="font-semibold">{t(($) => $.page.myTimesheet.superseded.title)}</h2>
          <p>{t(($) => $.page.myTimesheet.superseded.body)}</p>
          {detail.supersededById !== null && (
            <Link
              className="inline-flex min-h-touch items-center self-start text-primary underline underline-offset-4"
              to={myTimesheetPath(detail.supersededById)}
            >
              {t(($) => $.page.myTimesheet.superseded.link)}
            </Link>
          )}
        </div>
      )}
      {Number(detail.version) > 1 && (
        <p className="flex max-w-prose items-start gap-2">
          <Info aria-hidden="true" className="mt-0.5 size-5 shrink-0" />
          {t(($) => $.page.myTimesheet.updated, { date: formatDate(detail.generatedAt, zone) })}
        </p>
      )}
      <p className="max-w-prose text-note text-muted-foreground">
        {known !== null
          ? t(($) => $.page.myTimesheet.zone, { zone })
          : t(($) => $.page.myTimesheet.zoneFallback, { zone })}
      </p>
      <Totals totals={totals} />
      {(underReview > 0 || disputed > 0 || hasEstimated(detail.content)) && (
        <ul className="flex max-w-prose flex-col gap-1">
          {underReview > 0 && (
            <li>{t(($) => $.page.myTimesheet.notices.underReview, { count: underReview })}</li>
          )}
          {disputed > 0 && (
            <li>{t(($) => $.page.myTimesheet.notices.disputed, { count: disputed })}</li>
          )}
          {hasEstimated(detail.content) && (
            <li className="text-note text-muted-foreground">
              {t(($) => $.page.myTimesheet.notices.estimated)}
            </li>
          )}
        </ul>
      )}
      <Days days={detail.content.days} zone={zone} />
      {detail.status === 'Pending' && !superseded && open && (
        <p className="flex max-w-prose items-start gap-2 font-medium">
          <CalendarClock aria-hidden="true" className="mt-0.5 size-5 shrink-0" />
          {t(($) => $.page.myTimesheet.due, {
            day: dayText(t, wallOf(detail.responseDueAt, zone).date),
            time: formatTime(detail.responseDueAt, zone),
            left:
              left <= 0
                ? t(($) => $.page.myTimesheet.leftToday)
                : t(($) => $.page.myTimesheet.left, { count: left }),
          })}
        </p>
      )}
      <p
        aria-label={t(($) => $.page.myTimesheet.resultLabel)}
        className="max-w-prose font-medium"
        role="status"
      >
        {outcome?.failure === null ? outcome.text : ''}
      </p>
      {answers ? (
        <Answer
          detail={detail}
          onAnswered={() => {
            setAnswered(true);
          }}
          onOutcome={setOutcome}
        />
      ) : (
        // Once answered here, its state waits for the version read again, so it never says "Espera tu respuesta" under the result.
        (!answered || detail.status !== 'Pending') && (
          <State detail={detail} open={open} zone={zone} />
        )
      )}
      {outcome?.failure != null && outcome.failure !== 'session' && (
        <p className="max-w-prose text-status-danger" role="alert">
          {outcome.text}
          {outcome.supportCode !== null && (
            <span className="block text-note tabular-nums">
              {t(($) => $.state.error.supportCode, { code: outcome.supportCode })}
            </span>
          )}
        </p>
      )}
    </section>
  );
}

/** UX-024 item 2 as pairs of label and value (A11y): what the document holds; what it does not calculate yet is said, never shown as zero. */
function Totals({ totals }: { totals: ReturnType<typeof totalsOf> }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.myTimesheet.totals.heading)}
      </h2>
      <dl className="grid max-w-prose grid-cols-[auto_1fr] gap-x-4 gap-y-1">
        <dt className="font-medium">{t(($) => $.page.myTimesheet.totals.worked)}</dt>
        <dd className="tabular-nums">{formatDuration(totals.effective)}</dd>
        <dt className="font-medium">{t(($) => $.page.myTimesheet.totals.scheduled)}</dt>
        <dd className="tabular-nums">{formatDuration(totals.scheduled)}</dd>
        {totals.provisional > 0 && (
          <>
            <dt className="font-medium">{t(($) => $.page.myTimesheet.totals.provisional)}</dt>
            <dd className="tabular-nums">{formatDuration(totals.provisional)}</dd>
          </>
        )}
        {totals.disputed > 0 && (
          <>
            <dt className="font-medium">{t(($) => $.page.myTimesheet.totals.disputed)}</dt>
            <dd className="tabular-nums">{formatDuration(totals.disputed)}</dd>
          </>
        )}
      </dl>
      <p className="max-w-prose text-note text-muted-foreground">
        {t(($) => $.page.myTimesheet.totals.absent)}
      </p>
    </section>
  );
}

/** The entry and the exit of a workday in words, with what it lacks; the punches in order when it has neither. */
function workdayHours(t: Translate, workday: TimesheetWorkdayView, zone: string): string {
  const { start, end } = rangeOf(workday);
  if (start !== null && end !== null) {
    return t(($) => $.page.myTimesheet.days.range, {
      from: timeText(t, start, zone),
      to: timeText(t, end, zone),
    });
  }

  if (start !== null) {
    return t(($) => $.page.myTimesheet.days.noEnd, { from: timeText(t, start, zone) });
  }

  if (end !== null) {
    return t(($) => $.page.myTimesheet.days.noStart, { to: timeText(t, end, zone) });
  }

  return workday.punches
    .map(
      (punch) =>
        `${typeText(t, { type: punch.type, breakType: null })} ${timeText(t, punch, zone)}`,
    )
    .join(t(($) => $.page.myTimesheet.separator));
}

/** The badges of a workday: its flags (RN-031), a punch under review and a change applied without the agreement of the worker; each once. */
function badgesOf(t: Translate, workday: TimesheetWorkdayView, day: TimesheetDayView): string[] {
  const texts = workday.flags.flatMap((flag) => {
    const text = flagText(t, flag);
    return text === null ? [] : [text];
  });
  if (workday.punches.some((punch) => punch.status === 'UnderReview')) {
    texts.push(t(($) => $.page.myTimesheet.days.underReview));
  }

  if (day.corrections.some((correction) => correction.status === 'EmployerResolved')) {
    texts.push(t(($) => $.page.myTimesheet.days.disputedChange));
  }

  return [...new Set(texts)];
}

/** UX-024 item 3: one line per date of the week, "Sin registro" on a date without punches (D63), each workday with its hours, total and badges. */
function Days({ days, zone }: { days: TimesheetDayView[]; zone: string }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.myTimesheet.days.heading)}
      </h2>
      <ol className="flex flex-col divide-y divide-border rounded-card border border-border">
        {days.map((day) => {
          const chip = day.workdays[0] === undefined ? null : dayKindChipOf(t, day.workdays[0]);
          return (
            <li className="flex flex-col gap-1 p-3" key={day.date}>
              <p className="font-medium">{dayText(t, day.date)}</p>
              {hasNoRecord(day) ? (
                <p>
                  {chip === null
                    ? t(($) => $.page.myTimesheet.days.noRecord)
                    : `${t(($) => $.page.myTimesheet.days.noRecord)} · ${chip}`}
                </p>
              ) : (
                day.workdays.map((workday) => (
                  <div
                    className="flex flex-wrap items-baseline gap-x-3 gap-y-1"
                    key={workday.ordinal}
                  >
                    <span className="tabular-nums">{workdayHours(t, workday, zone)}</span>
                    <span className="tabular-nums">
                      {t(($) => $.page.myTimesheet.days.total, {
                        duration: formatDuration(Number(workday.effectiveMinutes) || 0),
                      })}
                    </span>
                    {badgesOf(t, workday, day).map((badge) => (
                      <span
                        className="rounded-full border border-border px-2 text-note"
                        key={badge}
                      >
                        {badge}
                      </span>
                    ))}
                  </div>
                ))
              )}
            </li>
          );
        })}
      </ol>
    </section>
  );
}

/** The statuses of the case an objection opened (06 ENT-TimesheetObjectionCase); any other is said as registered. */
const CASE_STATUSES = ['Open', 'InProgress', 'Resolved'] as const;

/** Where a version stands once it no longer waits for the worker (09 UX-024 "Estados"): the answer, the case of the objection, or "Sin respuesta". */
function State({ detail, open, zone }: { detail: TimesheetDetail; open: boolean; zone: string }) {
  const { t } = useTranslation();
  const answer = detail.answer;
  const text = (() => {
    if (answer !== null) {
      const when = {
        date: formatDate(answer.recordedAt, zone),
        time: formatTime(answer.recordedAt, zone),
      };
      switch (answer.response) {
        case 'Acknowledged':
          return t(($) => $.page.myTimesheet.state.acknowledged, when);
        case 'Objected':
          return t(($) => $.page.myTimesheet.state.objected, {
            ...when,
            days: (answer.objectedDates ?? [])
              .map((date) => dayText(t, date))
              .join(t(($) => $.page.myTimesheet.separator)),
          });
        case 'NoResponse':
          return t(($) => $.page.myTimesheet.state.noResponse);
        default:
          return t(($) => $.page.myTimesheet.state.other);
      }
    }

    // A version still Pending past its term is "Sin respuesta" (D14), although TimesheetDeadlineJob has not written it yet.
    if (detail.status === 'NoResponse' || (detail.status === 'Pending' && !open)) {
      return t(($) => $.page.myTimesheet.state.noResponse);
    }

    return isSuperseded(detail) ? null : t(($) => $.page.myTimesheet.state.other);
  })();
  const objectionCase = detail.objectionCase;
  const caseStatus =
    objectionCase === null
      ? null
      : (CASE_STATUSES.find((status) => status === objectionCase.status) ?? 'other');
  const caseText = caseStatus === null ? null : t(($) => $.page.myTimesheet.state.case[caseStatus]);
  if (text === null && caseText === null) {
    return null;
  }

  return (
    <div className="flex max-w-prose flex-col gap-1 rounded-card border border-border p-4">
      {text !== null && <p>{text}</p>}
      {caseText !== null && <p className="font-medium">{caseText}</p>}
    </div>
  );
}

/**
 * "Sí, estoy de acuerdo" and "No, quiero objetar" (09 UX-024 item 6), of the same size and always in that order. Each answer sends the
 * `contentSha256` of what the page shows (RN-188) with its `Idempotency-Key` (07 §1.4). While the outcome of an answer is in doubt (in flight, no
 * usable answer, a 5xx, the same key still running or the week busy) that answer is frozen: the other one cannot be chosen, the days cannot change,
 * and pressing its button again sends the same body with the same key, so the API never records two. An objection needs at least one day (D29).
 */
function Answer({
  detail,
  onOutcome,
  onAnswered,
}: {
  detail: TimesheetDetail;
  onOutcome: (outcome: Outcome | null) => void;
  onAnswered: () => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const sheetId = useId();
  const helpId = useId();
  const errorId = useId();
  const queryClient = useQueryClient();
  const keys = useIdempotencyKey();
  const id = detail.timesheetId;
  const dates = datesOf(detail.content);
  const [objecting, setObjecting] = useState(false);
  const [chosen, setChosen] = useState<string[]>([]);
  const [missingDay, setMissingDay] = useState(false);
  const [frozen, setFrozen] = useState<Attempt | null>(null);
  const [sessionEnded, setSessionEnded] = useState(false);
  const sending = useRef(false);
  const readAgain = () => {
    void queryClient.invalidateQueries({
      queryKey: getTimesheetsGetMineQueryKey(encodeURIComponent(id)),
    });
    void queryClient.invalidateQueries({ queryKey: [getTimesheetsListMineQueryKey()[0]] });
  };
  const answer = useMutation<TimesheetAcknowledgement | TimesheetObjection, ApiProblem, Attempt>({
    mutationFn: (attempt) => {
      const options = withIdempotencyKey(keys({ id, ...attempt }));
      return attempt.kind === 'acknowledge'
        ? timesheetsAcknowledge(encodeURIComponent(id), attempt.body, options)
        : timesheetsObject(encodeURIComponent(id), attempt.body, options);
    },
    onMutate: (attempt) => {
      onOutcome(null);
      setSessionEnded(false);
      setFrozen(attempt);
    },
    onSuccess: (answered, attempt) => {
      keys.reset();
      setFrozen(null);
      onOutcome({
        text:
          attempt.kind === 'acknowledge'
            ? t(($) => $.page.myTimesheet.acknowledged, { version: String(detail.version) })
            : t(($) => $.page.myTimesheet.objected, {
                count: 'objectedDays' in answered ? Number(answered.objectedDays) : chosen.length,
              }),
        failure: null,
        supportCode: null,
      });
      onAnswered();
      readAgain();
    },
    onError: (error) => {
      const failure = answerFailure(error);
      if (!inDoubt(failure)) {
        // An answer of the API: the next attempt is another operation, with another key.
        keys.reset();
        setFrozen(null);
      }

      if (failure === 'session') {
        setSessionEnded(true);
        onOutcome({ text: '', failure, supportCode: null });
        return;
      }

      if (failure === 'applied') {
        onAnswered();
      }

      if (
        failure === 'applied' ||
        failure === 'changed' ||
        failure === 'state' ||
        failure === 'gone'
      ) {
        readAgain();
      }

      onOutcome({
        text: t(($) => $.page.myTimesheet.failure[failure]),
        // An answer already recorded whose confirmation was lost is not a failure: it is said as a result.
        failure: failure === 'applied' ? null : failure,
        supportCode: showsCode(failure) ? error.supportCode : null,
      });
    },
    onSettled: () => {
      sending.current = false;
    },
  });
  const send = (attempt: Attempt) => {
    // One request per press: a second press while the first one runs sends nothing.
    if (sending.current) {
      return;
    }

    sending.current = true;
    answer.mutate(attempt);
  };
  const busy = answer.isPending;
  const toggle = (date: string) => {
    setMissingDay(false);
    setChosen((current) =>
      current.includes(date) ? current.filter((each) => each !== date) : [...current, date],
    );
  };
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.myTimesheet.question)}
      </h2>
      <div
        aria-label={t(($) => $.page.myTimesheet.actions)}
        className="flex flex-wrap gap-3"
        role="group"
      >
        <Button
          aria-busy={busy && frozen?.kind === 'acknowledge'}
          className="min-w-52"
          disabled={busy || frozen?.kind === 'object'}
          onClick={() => {
            send(
              frozen?.kind === 'acknowledge'
                ? frozen
                : { kind: 'acknowledge', body: { contentSha256: detail.contentSha256 } },
            );
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.myTimesheet.acknowledge)}
        </Button>
        <Button
          aria-controls={objecting ? sheetId : undefined}
          aria-expanded={objecting}
          className="min-w-52"
          disabled={busy || frozen !== null}
          onClick={() => {
            setObjecting(!objecting);
            setMissingDay(false);
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.myTimesheet.object)}
        </Button>
      </div>
      {sessionEnded && (
        <div className="rounded-card border border-border p-4">
          <ReauthNotice
            expired
            sessionEnded
            texts={{
              title: t(($) => $.page.myTimesheet.session.title),
              body: t(($) => $.page.myTimesheet.session.body),
              expired: t(($) => $.page.myTimesheet.session.body),
              action: t(($) => $.page.myTimesheet.session.action),
            }}
          />
        </div>
      )}
      {objecting && (
        <section
          aria-labelledby={`${sheetId}-heading`}
          className="flex flex-col gap-4 rounded-card border border-border p-4"
          id={sheetId}
        >
          <h3 className="text-heading font-semibold" id={`${sheetId}-heading`}>
            {t(($) => $.page.myTimesheet.objection.heading)}
          </h3>
          <form
            className="flex flex-col gap-4"
            noValidate
            onSubmit={(event) => {
              event.preventDefault();
              if (frozen?.kind === 'object') {
                send(frozen);
                return;
              }

              if (chosen.length === 0) {
                setMissingDay(true);
                return;
              }

              send({
                kind: 'object',
                body: {
                  contentSha256: detail.contentSha256,
                  // In the order of the week, each once (the API orders them anyway, D29).
                  days: dates.filter((date) => chosen.includes(date)).map((date) => ({ date })),
                },
              });
            }}
          >
            <fieldset
              aria-describedby={missingDay ? `${helpId} ${errorId}` : helpId}
              className="flex flex-col gap-2"
              disabled={busy || frozen !== null}
            >
              <legend className="mb-1 text-label font-medium">
                {t(($) => $.page.myTimesheet.objection.legend)}
              </legend>
              <p className="text-note text-muted-foreground" id={helpId}>
                {t(($) => $.page.myTimesheet.objection.help)}
              </p>
              {dates.map((date) => (
                <label className="flex min-h-touch items-center gap-3" key={date}>
                  <input
                    checked={chosen.includes(date)}
                    className="size-5"
                    onChange={() => {
                      toggle(date);
                    }}
                    type="checkbox"
                    value={date}
                  />
                  {dayText(t, date)}
                </label>
              ))}
              {missingDay && (
                <p className="text-status-danger" id={errorId} role="alert">
                  {t(($) => $.page.myTimesheet.objection.required)}
                </p>
              )}
            </fieldset>
            <div className="flex flex-wrap gap-2">
              <Button aria-busy={busy && frozen?.kind === 'object'} disabled={busy} type="submit">
                {t(($) => $.page.myTimesheet.objection.submit)}
              </Button>
              <Button
                disabled={busy || frozen !== null}
                onClick={() => {
                  setObjecting(false);
                  setChosen([]);
                  setMissingDay(false);
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.myTimesheet.objection.cancel)}
              </Button>
            </div>
          </form>
        </section>
      )}
    </section>
  );
}
