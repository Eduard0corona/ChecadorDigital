import {
  getTimesheetsGetMineQueryKey,
  getTimesheetsListMineQueryKey,
  serverNow,
  timesheetsAcknowledge,
  timesheetsObject,
  useTimesheetsGetMine,
  type ApiProblem,
  type TimesheetAcknowledgement,
  type TimesheetDayView,
  type TimesheetDetail,
  type TimesheetObjection,
  type TimesheetPunchView,
  type TimesheetWorkdayView,
} from '@jornada/api-client';
import { formatDate, formatDuration, formatTime } from '@jornada/i18n';
import { Button, EmptyState, formatLocalDate, localDateOf } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, CalendarClock, FileX, Info } from 'lucide-react';
import {
  useEffect,
  useId,
  useRef,
  useState,
  type Dispatch,
  type ReactNode,
  type SetStateAction,
} from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useSession } from '../../app/session';
import { REFERENCE_ZONE } from '../authority/authorityExport';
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
  displayZoneOf,
  disputedCount,
  hasEstimated,
  inDoubt,
  isOpen,
  isSuperseded,
  mayResend,
  myTimesheetPath,
  offsetText,
  rangeOf,
  showsCode,
  shownStatus,
  totalsOf,
  underReviewCount,
  weekEndOf,
  type AnswerAttempt,
  type AnswerFailure,
  type DisplayZone,
} from './timesheets';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * What the last answer said: `recorded` when the API answered it (proven: its time is the one the version read again shows), `unverified` when the
 * request of its key was already done and its answer lost (pending verification, never said as accepted), or why it was not recorded.
 */
interface Outcome {
  kind: 'recorded' | 'unverified' | 'failure';
  text: string;
  failure: AnswerFailure | null;
  supportCode: string | null;
  /** The status the API answered with a `recorded` answer, shown in the header until the version read again says it (review 5078354760 of #580). */
  status?: string;
}

/** An instant in the display zone with its offset, "14/12/2026 a las 00:00 (UTC−06:00)" (`PA-028-57`): never ambiguous. */
function stamp(t: Translate, instant: string, zone: string): string {
  return t(($) => $.page.myTimesheet.stamp, {
    date: formatDate(instant, zone),
    time: formatTime(instant, zone),
    offset: offsetText(instant, zone),
  });
}

/**
 * UX-024 in the web of the worker (09 §3.2 `/mi/semana/{id}`, F-12; RF-COR-009, D14, D21, D29, D37; BLK-F1-028 part 28g-1): one version of the weekly
 * summary as the API gives it (07 `GET /me/timesheets/{id}`, 28e-2), the document that was hashed, read day by day; the version with its generation and
 * its delivery; the notice of a newer version; the totals the document holds; "Sin registro" on a date without punches; the term and "Sí, estoy de
 * acuerdo" / "No, quiero objetar", which answer with the `contentSha256` of what is shown (RN-188). A version that is not theirs is the 404 of one that
 * does not exist. Once shown, a failed read again keeps it on the page and says that what was recorded is pending verification.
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
  if (detail.data !== undefined) {
    return (
      <MyTimesheet
        back={back}
        detail={detail.data}
        key={detail.data.timesheetId}
        readFailed={detail.isRefetchError}
      />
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

  return (
    <section aria-busy="true" className="flex flex-col gap-4">
      {back}
      <LoadingRows />
    </section>
  );
}

function MyTimesheet({
  detail,
  back,
  readFailed,
}: {
  detail: TimesheetDetail;
  back: ReactNode;
  readFailed: boolean;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const session = useSession();
  const dates = datesOf(detail.content);
  const canReadDays = session.permissions.includes(OWN_WORKDAYS_PERMISSION);
  // The version keeps no zone (`PA-028-57`): its workdays read today give only a zone to display its instants, never "the zone of that week". It is
  // optional: without Punch.ViewOwn, or when the read fails, the page shows the instants with their offset in the zone of reference and says so.
  const workdays = useMyWorkdays(
    { from: detail.weekStart, to: weekEndOf(detail.weekStart), shown: dates },
    canReadDays,
  );
  // Chosen once, when the version is presented, and kept while it is shown: a read again of the workdays (or of the version) never moves a time under
  // an answer in flight.
  const [display, setDisplay] = useState<DisplayZone | null>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  // Answered here: the buttons leave at once, before the version is read again, so a second press answers nothing.
  const [answered, setAnswered] = useState(false);
  // Whether an answer of this page is in flight or in doubt: then it stays on the page past the term, as "Pendiente de verificar", and the backend is
  // read again; the state shown is never a local calculation over an answer that may have been recorded (comment 8162261522 of #580).
  const [doubtful, setDoubtful] = useState(false);
  const doubt = useRef(false);
  useEffect(() => {
    doubt.current = doubtful;
  }, [doubtful]);
  const queryClient = useQueryClient();
  const [, setTick] = useState(0);
  const due = Date.parse(detail.responseDueAt);
  const id = detail.timesheetId;
  // The term ends while the page is open: one render at the first millisecond after it, so the list and the detail never show "Espera tu respuesta"
  // past it; with an answer in doubt, the version is read again.
  useEffect(() => {
    const left = due - serverNow();
    if (left < 0) {
      return undefined;
    }

    const timer = setTimeout(
      () => {
        setTick((n) => n + 1);
        if (doubt.current) {
          void queryClient.invalidateQueries({
            queryKey: getTimesheetsGetMineQueryKey(encodeURIComponent(id)),
          });
        }
      },
      Math.min(left + 1, 2_147_483_647),
    );
    return () => {
      clearTimeout(timer);
    };
  }, [due, id, queryClient]);
  const settled = !canReadDays || !workdays.isLoading;
  if (display === null && settled) {
    setDisplay(displayZoneOf(workdays.isSuccess ? workdays.data.items : undefined, REFERENCE_ZONE));
  }

  if (display === null) {
    return (
      <section aria-busy="true" className="flex flex-col gap-4">
        {back}
        <LoadingRows />
      </section>
    );
  }

  const zone = display.zone;
  const now = serverNow();
  const superseded = isSuperseded(detail);
  // By the instants of the server only (`now <= responseDueAt`): the term is never rebuilt from dates of a zone.
  const open = isOpen(detail, now);
  // An attempt in force on the page: only while the answer is still offered (never after a 200 or a lost confirmation, review 5078354760 of #580).
  const verifying = !answered && doubtful && detail.status === 'Pending' && !superseded;
  // What the last answer said, as long as the server has not settled it (review 5078480317 of #580): once the version read again is no longer
  // Pending or was replaced, a message of doubt (no answer, a 5xx, the same key running, the week busy, a lost confirmation) is dropped, and only the
  // state of the server is said.
  const shown = settledByServer(outcome, detail.status !== 'Pending' || superseded);
  const answers = !answered && (answerable(detail, now, session.permissions) || verifying);
  const version = String(detail.version);
  const totals = totalsOf(detail.content);
  const underReview = underReviewCount(detail.content);
  const disputed = disputedCount(detail.content);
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
            generated: stamp(t, detail.generatedAt, zone),
            delivered: stamp(t, detail.deliveredAt, zone),
          })}
        </p>
        <p className="font-medium">
          {headerStatus(t, { detail, now, open, verifying, outcome: shown })}
        </p>
        <p className="text-note text-muted-foreground">
          {t(($) => $.page.myTimesheet.reference, { id: detail.timesheetId })}
        </p>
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
          {t(($) => $.page.myTimesheet.updated, { generated: stamp(t, detail.generatedAt, zone) })}
        </p>
      )}
      <p className="max-w-prose text-note text-muted-foreground">
        {display.source === 'workdays'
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
            day: dayText(t, localDateOf(detail.responseDueAt, zone)),
            time: formatTime(detail.responseDueAt, zone),
            offset: offsetText(detail.responseDueAt, zone),
            zone,
          })}
        </p>
      )}
      <p
        aria-label={t(($) => $.page.myTimesheet.resultLabel)}
        className="max-w-prose font-medium"
        role="status"
      >
        {shown !== null && shown.kind !== 'failure' ? shown.text : ''}
        {shown !== null && shown.kind !== 'failure' && readFailed && (
          <span className="block">{t(($) => $.page.myTimesheet.readFailed)}</span>
        )}
      </p>
      {verifying && !open && (
        <p className="max-w-prose font-medium" role="status">
          {t(($) => $.page.myTimesheet.expiredInDoubt)}
        </p>
      )}
      {answers ? (
        <Answer
          detail={detail}
          onDoubt={setDoubtful}
          onAnswered={() => {
            setAnswered(true);
          }}
          onOutcome={setOutcome}
        />
      ) : (
        // Once answered here, its state waits for the version read again, so it never says "Espera tu respuesta" under the result.
        (!answered || detail.status !== 'Pending') && (
          <State detail={detail} now={now} zone={zone} />
        )
      )}
      {shown?.kind === 'failure' && shown.failure !== 'session' && (
        <p className="max-w-prose text-status-danger" role="alert">
          {shown.text}
          {shown.supportCode !== null && (
            <span className="block text-note tabular-nums">
              {t(($) => $.state.error.supportCode, { code: shown.supportCode })}
            </span>
          )}
        </p>
      )}
    </section>
  );
}

/** The outcome still worth saying once the server state is `resolved`: never one in doubt, which the version read again answered. */
function settledByServer(outcome: Outcome | null, resolved: boolean): Outcome | null {
  if (!resolved || outcome === null) {
    return outcome;
  }

  const doubtful =
    outcome.kind === 'unverified' ||
    (outcome.kind === 'failure' && outcome.failure !== null && inDoubt(outcome.failure));
  return doubtful ? null : outcome;
}

/**
 * The status the header says (D14; reviews 5078058012 and 5078354760 of #580): while the version still reads `Pending`, an answer the API recorded
 * here says its status, a lost confirmation is "Pendiente de verificar", and an attempt in doubt past the term too; otherwise `shownStatus`.
 */
function headerStatus(
  t: Translate,
  state: {
    detail: TimesheetDetail;
    now: number;
    open: boolean;
    verifying: boolean;
    outcome: Outcome | null;
  },
): string {
  const { detail, now, open, verifying, outcome } = state;
  if (detail.status === 'Pending' && outcome?.kind === 'recorded' && outcome.status !== undefined) {
    return timesheetStatusText(t, outcome.status);
  }

  if (detail.status === 'Pending' && (outcome?.kind === 'unverified' || (verifying && !open))) {
    return t(($) => $.page.myTimesheet.verifying);
  }

  return timesheetStatusText(t, shownStatus(detail, now));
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

/**
 * A time of a workday in the display zone: "(estimada)" when it is one (RN-007, D50), its date when the zone shows it on another date than the date
 * of the workday of the document (which is kept), and its offset when `withOffset` (the offsets of the workday differ: a change of the clock).
 */
function pointText(
  t: Translate,
  punch: TimesheetPunchView,
  date: string,
  zone: string,
  withOffset: boolean,
): string {
  const local = localDateOf(punch.occurredAt, zone);
  const time = timeText(t, punch, zone);
  const dated =
    local === date
      ? time
      : t(($) => $.page.myTimesheet.days.otherDate, { time, date: formatLocalDate(local) });
  return withOffset ? `${dated} ${offsetText(punch.occurredAt, zone)}` : dated;
}

/**
 * The entry and the exit of a workday in words, with what it lacks; the punches in order when it has neither. One offset at the end when every time
 * of the workday has the same, each its own otherwise (`PA-028-57`).
 */
function workdayHours(
  t: Translate,
  workday: TimesheetWorkdayView,
  date: string,
  zone: string,
): string {
  const offsets = new Set(workday.punches.map((punch) => offsetText(punch.occurredAt, zone)));
  const each = offsets.size > 1;
  const point = (punch: TimesheetPunchView) => pointText(t, punch, date, zone, each);
  const { start, end } = rangeOf(workday);
  const text =
    start !== null && end !== null
      ? t(($) => $.page.myTimesheet.days.range, { from: point(start), to: point(end) })
      : start !== null
        ? t(($) => $.page.myTimesheet.days.noEnd, { from: point(start) })
        : end !== null
          ? t(($) => $.page.myTimesheet.days.noStart, { to: point(end) })
          : workday.punches
              .map(
                (punch) => `${typeText(t, { type: punch.type, breakType: null })} ${point(punch)}`,
              )
              .join(t(($) => $.page.myTimesheet.separator));
  const [only] = [...offsets];
  return each || only === undefined ? text : `${text} (${only})`;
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

/** "Sin registro" (D63), with the kind of the date when its workday says it ("Descanso", "No laborable", "Festivo"). */
function noRecordText(t: Translate, workday: TimesheetWorkdayView | undefined): string {
  const text = t(($) => $.page.myTimesheet.days.noRecord);
  const chip = workday === undefined ? null : dayKindChipOf(t, workday);
  return chip === null ? text : `${text} · ${chip}`;
}

/**
 * UX-024 item 3: one line per date of the week, the date of the document (never recomputed in a zone), "Sin registro" on a date without punches
 * (D63), each workday with its hours, total and badges.
 */
function Days({ days, zone }: { days: TimesheetDayView[]; zone: string }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.myTimesheet.days.heading)}
      </h2>
      <ol className="flex flex-col divide-y divide-border rounded-card border border-border">
        {days.map((day) => (
          <li className="flex flex-col gap-1 p-3" key={day.date}>
            <p className="font-medium">{dayText(t, day.date)}</p>
            {day.workdays.length === 0 ? (
              <p>{noRecordText(t, undefined)}</p>
            ) : (
              // One line per workday (RN-005: a double shift), each with the total of the document; one without punches is "Sin registro" with
              // its kind, never hidden, never an absence and never a punch the document does not hold (review 5078058815 of #580).
              day.workdays.map((workday) => (
                <div
                  className="flex flex-wrap items-baseline gap-x-3 gap-y-1"
                  key={workday.ordinal}
                >
                  <span className="tabular-nums">
                    {workday.punches.length === 0
                      ? noRecordText(t, workday)
                      : workdayHours(t, workday, day.date, zone)}
                  </span>
                  <span className="tabular-nums">
                    {t(($) => $.page.myTimesheet.days.total, {
                      duration: formatDuration(Number(workday.effectiveMinutes) || 0),
                    })}
                  </span>
                  {badgesOf(t, workday, day).map((badge) => (
                    <span className="rounded-full border border-border px-2 text-note" key={badge}>
                      {badge}
                    </span>
                  ))}
                </div>
              ))
            )}
          </li>
        ))}
      </ol>
    </section>
  );
}

/** The statuses of the case an objection opened (06 ENT-TimesheetObjectionCase); any other is said as registered. */
const CASE_STATUSES = ['Open', 'InProgress', 'Resolved'] as const;

/**
 * Where a version stands once it no longer waits for the worker (09 UX-024 "Estados"), as the server says it: the answer with the time it recorded,
 * the case of the objection, or "Sin respuesta" (never accepted, D14). A replaced version keeps its answer and its case as evidence.
 */
function State({ detail, now, zone }: { detail: TimesheetDetail; now: number; zone: string }) {
  const { t } = useTranslation();
  const answer = detail.answer;
  const text = (() => {
    if (answer !== null) {
      const when = stamp(t, answer.recordedAt, zone);
      switch (answer.response) {
        case 'Acknowledged':
          return t(($) => $.page.myTimesheet.state.acknowledged, { when });
        case 'Objected':
          return t(($) => $.page.myTimesheet.state.objected, {
            when,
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
    if (shownStatus(detail, now) === 'NoResponse') {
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
 * "Sí, estoy de acuerdo" and "No, quiero objetar" (09 UX-024 item 6), of the same size and always in that order. Each answer is one attempt
 * `{version, kind, body, key}` (`AnswerAttempt`) with the `contentSha256` of what the page shows (RN-188) and its `Idempotency-Key` (07 §1.4). While
 * the outcome of an attempt is in doubt (in flight, no usable answer, a 5xx, the same key still running or the week busy) it is the only one: `send`
 * itself refuses any other (the contrary answer, other days), whichever control or key starts it, the days cannot change, and pressing its button
 * again sends the very same attempt. Agreeing closes the objection sheet. An answer of the API is taken only for the attempt in force. An objection
 * needs at least one day (D29) and no reason: the API keeps only the dates (`PA-028-56`).
 */
function Answer({
  detail,
  onDoubt,
  onOutcome,
  onAnswered,
}: {
  detail: TimesheetDetail;
  onDoubt: (inDoubt: boolean) => void;
  onOutcome: Dispatch<SetStateAction<Outcome | null>>;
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
  const version = String(detail.version);
  const dates = datesOf(detail.content);
  const [objecting, setObjecting] = useState(false);
  const [chosen, setChosen] = useState<string[]>([]);
  const [missingDay, setMissingDay] = useState(false);
  // The attempt in force: in flight or in doubt. The ref is what `send` and the answers check; the state is what the page shows.
  const current = useRef<AnswerAttempt | null>(null);
  const [frozen, setFrozen] = useState<AnswerAttempt | null>(null);
  const [sessionEnded, setSessionEnded] = useState(false);
  const sending = useRef(false);
  // The page keeps this answer past the term while an attempt is in force.
  useEffect(() => {
    onDoubt(frozen !== null);
  }, [frozen, onDoubt]);
  // Leaving the page, or the answer leaving it, ends any doubt of the page: what the server says is read again.
  useEffect(
    () => () => {
      onDoubt(false);
      // The attempt leaves with the answer: a message of doubt about it does not outlive it (review 5078480317 of #580).
      onOutcome((said) =>
        said?.kind === 'failure' && said.failure !== null && inDoubt(said.failure) ? null : said,
      );
    },
    [onDoubt, onOutcome],
  );
  const readAgain = () => {
    void queryClient.invalidateQueries({
      queryKey: getTimesheetsGetMineQueryKey(encodeURIComponent(id)),
    });
    void queryClient.invalidateQueries({ queryKey: [getTimesheetsListMineQueryKey()[0]] });
  };
  const release = () => {
    keys.reset();
    current.current = null;
    setFrozen(null);
    onDoubt(false);
  };
  const answer = useMutation<
    TimesheetAcknowledgement | TimesheetObjection,
    ApiProblem,
    AnswerAttempt
  >({
    mutationFn: (attempt) => {
      const options = withIdempotencyKey(attempt.key);
      return attempt.kind === 'acknowledge'
        ? timesheetsAcknowledge(encodeURIComponent(id), attempt.body, options)
        : timesheetsObject(encodeURIComponent(id), attempt.body, options);
    },
    onSettled: () => {
      sending.current = false;
    },
  });
  const recorded = (
    answered: TimesheetAcknowledgement | TimesheetObjection,
    attempt: AnswerAttempt,
  ) => {
    if (current.current !== attempt) {
      return;
    }

    release();
    const status = timesheetStatusText(t, answered.status);
    onOutcome({
      kind: 'recorded',
      text:
        'objectedDays' in answered
          ? t(($) => $.page.myTimesheet.objected, {
              count: Number(answered.objectedDays),
              version: attempt.version,
              status,
            })
          : t(($) => $.page.myTimesheet.acknowledged, { version: attempt.version, status }),
      failure: null,
      supportCode: null,
      status: answered.status,
    });
    onAnswered();
    readAgain();
  };
  const refused = (error: ApiProblem, attempt: AnswerAttempt) => {
    if (current.current !== attempt) {
      return;
    }

    const failure = answerFailure(error);
    if (!inDoubt(failure)) {
      // An answer of the API: the next attempt is another operation, with another key.
      release();
    }

    if (failure === 'session') {
      setSessionEnded(true);
      onOutcome({ kind: 'failure', text: '', failure, supportCode: null });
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
      // The request of the key was done and its answer lost: pending verification, never said as accepted.
      kind: failure === 'applied' ? 'unverified' : 'failure',
      text: t(($) => $.page.myTimesheet.failure[failure]),
      failure: failure === 'applied' ? null : failure,
      supportCode: showsCode(failure) ? error.supportCode : null,
    });
  };
  const send = (attempt: AnswerAttempt) => {
    // One request per press: a second press while the first one runs sends nothing. While an attempt is in doubt, only that very attempt goes again.
    if (sending.current || (current.current !== null && current.current !== attempt)) {
      return;
    }

    sending.current = true;
    current.current = attempt;
    setFrozen(attempt);
    onOutcome(null);
    setSessionEnded(false);
    answer.mutate(attempt, {
      onSuccess: (answered) => {
        recorded(answered, attempt);
      },
      onError: (error) => {
        refused(error, attempt);
      },
    });
  };
  // A new attempt carries its key, from the whole of what makes it one operation (07 §1.4).
  const acknowledgement = (): AnswerAttempt => {
    const body = { contentSha256: detail.contentSha256 };
    return {
      version,
      kind: 'acknowledge',
      body,
      key: keys({ id, version, kind: 'acknowledge', body }),
    };
  };
  const objection = (days: { date: string }[]): AnswerAttempt => {
    const body = { contentSha256: detail.contentSha256, days };
    return { version, kind: 'object', body, key: keys({ id, version, kind: 'object', body }) };
  };
  const agree = () => {
    if (!mayResend(current.current, 'acknowledge')) {
      return;
    }

    const attempt = current.current ?? acknowledgement();
    // Agreeing closes the objection sheet: its days are not sent, nor kept for later.
    setObjecting(false);
    setChosen([]);
    setMissingDay(false);
    send(attempt);
  };
  const object = () => {
    if (!mayResend(current.current, 'object')) {
      return;
    }

    if (current.current !== null) {
      send(current.current);
      return;
    }

    if (chosen.length === 0) {
      setMissingDay(true);
      return;
    }

    // In the order of the week, each once (the API orders them anyway, D29).
    send(objection(dates.filter((date) => chosen.includes(date)).map((date) => ({ date }))));
  };
  const busy = answer.isPending;
  const toggle = (date: string) => {
    if (current.current !== null) {
      return;
    }

    setMissingDay(false);
    setChosen((now) => (now.includes(date) ? now.filter((each) => each !== date) : [...now, date]));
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
          onClick={agree}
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
              object();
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
              <Button
                aria-busy={busy && frozen?.kind === 'object'}
                disabled={busy || frozen?.kind === 'acknowledge'}
                type="submit"
              >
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
