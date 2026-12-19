import {
  correctionsAccept,
  correctionsReject,
  getCorrectionsGetQueryKey,
  getCorrectionsListMineQueryKey,
  getMeGetWorkdayQueryKey,
  serverNow,
  useCorrectionsGet,
  useCorrectionsListMine,
  type ApiProblem,
  type CorrectionAcceptance,
  type CorrectionDetail,
  type CorrectionRejection,
  type CorrectionRejectionRequest,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import {
  Button,
  EmptyState,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, CalendarClock, FileX } from 'lucide-react';
import { useCallback, useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { z } from 'zod';
import {
  DRAFT_TTL_MINUTES,
  discardDraft,
  readDraft,
  saveDraft,
  type DraftFields,
} from '../../app/drafts';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useSession } from '../../app/session';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { ReauthNotice } from '../network/ReauthNotice';
import { REASON_MAX, REASON_MIN } from '../reviews/invalidation';
import { LoadingRows } from '../schedules/SchedulesPage';
import { CorrectionBadge } from '../workdays/WorkdayTimeline';
import { MY_HISTORY_PATH, dayText, statusText, useMyWorkday, zoneOf } from '../workdays/workdays';
import { Timeline, Values, actorText, type Evidence } from './CorrectionPage';
import { RESPOND_PERMISSION, myCorrectionPath, reasonText } from './corrections';
import {
  datesAround,
  daysLeft,
  proposalFailure,
  retriesSame,
  showsCode,
  wallInstant,
  wallOf,
  type ProposalFailure,
} from './proposal';

type Translate = ReturnType<typeof useTranslation>['t'];

/** How many changes waiting for the worker the page reads to say "1 de 3" (07 §1.5, the size of a page by default). */
const PENDING_LIMIT = 50;

/** What the last answer said: a result (`failure` null) or why it was not recorded. */
interface Outcome {
  text: string;
  failure: ProposalFailure | null;
  supportCode: string | null;
}

/**
 * UX-023 in the web of the worker (09 §3.2 `/mi/correcciones/{id}`, F-10; RF-COR-002 CA1, RF-COR-003, RF-COR-005, D14): the change their employer
 * proposes to their record (07 `GET /corrections/{correctionId}`), what was recorded against what is proposed, the reason, who proposed it and when, the
 * time left to answer, the fixed explanation and "Acepto el cambio" / "No acepto", one change at a time ("Cambio 1 de 3"; there is no "aceptar todas").
 * Where N-07, N-08 and N-10 lead (`PA-021-16`). The API decides who answers; a change that is not theirs is the 404 of one that does not exist.
 */
export function MyCorrectionPage() {
  const { t } = useTranslation();
  const { correctionId = '' } = useParams();
  const detail = useCorrectionsGet(encodeURIComponent(correctionId));
  const back = (
    <Link
      className="inline-flex min-h-touch items-center gap-1 self-start text-primary underline underline-offset-4"
      to={MY_HISTORY_PATH}
    >
      <ArrowLeft aria-hidden="true" className="size-4" />
      {t(($) => $.page.myCorrection.back)}
    </Link>
  );
  if (detail.isPending) {
    return (
      <section className="flex flex-col gap-4">
        {back}
        <LoadingRows />
      </section>
    );
  }

  if (detail.isError) {
    return (
      <section className="flex flex-col gap-4">
        {back}
        {detail.error.status === 404 ? (
          <EmptyState
            body={t(($) => $.page.myCorrection.notFound.body)}
            icon={FileX}
            title={t(($) => $.page.myCorrection.notFound.title)}
          />
        ) : (
          <ErrorState
            onRetry={() => void detail.refetch()}
            supportCode={detail.error.supportCode}
          />
        )}
      </section>
    );
  }

  return <MyCorrection back={back} correction={detail.data} key={detail.data.correctionId} />;
}

const ORIGINS = ['Hr', 'Manager', 'Objection', 'Employee'] as const;

function titleOf(t: Translate, origin: string): string {
  const known = ORIGINS.find((each) => each === origin);
  return known === undefined
    ? t(($) => $.page.myCorrection.title.other)
    : t(($) => $.page.myCorrection.title[known]);
}

function MyCorrection({ correction, back }: { correction: CorrectionDetail; back: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  const session = useSession();
  const workdayDate = correction.punch?.workdayDate ?? correction.workdayDate;
  // The day of the worker: the evidence of the time recorded and the zone of the workday, which the correction does not carry (`PA-022-10`).
  const day = useMyWorkday(workdayDate);
  const pending = useCorrectionsListMine({ status: ['PendingEmployee'], limit: PENDING_LIMIT });
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  // Answered here: the buttons leave at once, before the change is read again, so a second press answers nothing.
  const [answered, setAnswered] = useState(false);
  const zone = day.isSuccess ? zoneOf(day.data) : REFERENCE_ZONE;
  const waits = correction.status === 'PendingEmployee';
  const left =
    correction.responseDueAt === null
      ? null
      : daysLeft(correction.responseDueAt, serverNow(), zone);
  const answers =
    !answered &&
    waits &&
    (left === null || left >= 0) &&
    correction.origin !== 'Employee' &&
    session.permissions.includes(RESPOND_PERMISSION);
  const { tenantId, userId } = session;
  // A change that no longer waits for this person has no use for what they wrote to reject it before signing in again (09 §2.5): it is forgotten.
  useEffect(() => {
    if (!day.isLoading && !answers) {
      discardDraft({ tenantId, userId }, rejectDraftName(correction.correctionId));
    }
  }, [day.isLoading, answers, tenantId, userId, correction.correctionId]);
  // Until the day is read, its zone is not known: no date or time of the change is shown, nor can it be answered, so no time is read in one zone and
  // then moves to another under the answer (RN-007, D14). If the day cannot be read, the reference zone is used and the page says so.
  if (day.isLoading) {
    return (
      <section aria-busy="true" className="flex flex-col gap-4">
        {back}
        <LoadingRows />
      </section>
    );
  }
  const recorded = correction.punch;
  const own =
    recorded === null || !day.isSuccess
      ? undefined
      : day.data.punches.find((punch) => punch.punchId === recorded.punchId);
  const evidence: Evidence = recorded === null || own !== undefined ? 'known' : 'unknown';
  const items = pending.data?.items ?? [];
  const index = items.findIndex((item) => item.correctionId === correction.correctionId);
  const others = items.filter((item) => item.correctionId !== correction.correctionId);
  const next = others[index === -1 ? 0 : index % others.length];
  const proposedAt = {
    date: formatDate(correction.proposedAt, zone),
    time: formatTime(correction.proposedAt, zone),
  };
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-6">
      {back}
      {index !== -1 && items.length > 1 && (
        <p className="text-note font-medium text-muted-foreground">
          {t(($) => $.page.myCorrection.position, { index: index + 1, count: items.length })}
        </p>
      )}
      <div className="flex flex-col gap-2">
        <h1 className="text-title font-semibold" id={headingId}>
          {titleOf(t, correction.origin)}
        </h1>
        <p>{t(($) => $.page.myCorrection.day, { day: dayText(t, workdayDate) })}</p>
        <p>
          <CorrectionBadge status={correction.status} text={statusText(t, correction, 'self')} />
        </p>
      </div>
      <Values
        correction={correction}
        evidence={evidence}
        recordedEstimated={own?.original.isEstimated === true}
      />
      <dl className="grid max-w-prose grid-cols-[auto_1fr] gap-x-4 gap-y-2">
        <dt className="font-medium">{t(($) => $.page.myCorrection.reason)}</dt>
        <dd>
          {`${reasonText(t, correction.reason.code)}: ${correction.reason.text ?? t(($) => $.page.myCorrection.textErased)}`}
        </dd>
        <dt className="font-medium">{t(($) => $.page.myCorrection.proposedBy)}</dt>
        <dd>
          {t(($) => $.page.myCorrection.byAt, {
            who: actorText(t, correction.proposedBy),
            ...proposedAt,
          })}
        </dd>
      </dl>
      <p className="max-w-prose text-note text-muted-foreground">
        {day.isSuccess
          ? t(($) => $.page.myCorrection.zone, { zone })
          : t(($) => $.page.myCorrection.zoneFallback, { zone })}
      </p>
      {waits && correction.responseDueAt !== null && left !== null && left >= 0 && (
        <p className="flex max-w-prose items-start gap-2 font-medium">
          <CalendarClock aria-hidden="true" className="mt-0.5 size-5 shrink-0" />
          {t(($) => $.page.myCorrection.due, {
            day: dayText(t, wallOf(correction.responseDueAt, zone).date),
            time: formatTime(correction.responseDueAt, zone),
            left:
              left === 0
                ? t(($) => $.page.myCorrection.leftToday)
                : t(($) => $.page.myCorrection.left, { count: left }),
          })}
        </p>
      )}
      {answers && (
        <>
          <p className="max-w-prose">{t(($) => $.page.myCorrection.explanation)}</p>
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.myCorrection.noTacit)}
          </p>
        </>
      )}
      <p
        aria-label={t(($) => $.page.myCorrection.resultLabel)}
        className="max-w-prose font-medium"
        role="status"
      >
        {outcome?.failure === null ? outcome.text : ''}
      </p>
      {answers ? (
        <Answer
          correction={correction}
          onAnswered={() => {
            setAnswered(true);
          }}
          onOutcome={setOutcome}
          zone={zone}
        />
      ) : (
        <State correction={correction} expired={waits && left !== null && left < 0} />
      )}
      {outcome?.failure != null && (
        <p className="max-w-prose text-status-danger" role="alert">
          {outcome.text}
          {outcome.supportCode !== null && (
            <span className="block text-note tabular-nums">
              {t(($) => $.state.error.supportCode, { code: outcome.supportCode })}
            </span>
          )}
        </p>
      )}
      {next !== undefined && (
        <div className="flex flex-col gap-1">
          {index === -1 && (
            <p>{t(($) => $.page.myCorrection.remaining, { count: others.length })}</p>
          )}
          <Link
            className="inline-flex min-h-touch items-center self-start text-primary underline underline-offset-4"
            to={myCorrectionPath(next.correctionId)}
          >
            {t(($) => $.page.myCorrection.next)}
          </Link>
        </div>
      )}
      <Timeline steps={correction.timeline} />
    </section>
  );
}

/**
 * Where a change stands once it no longer waits for the worker (09 UX-023 "Estados"): the term ended, accepted, not accepted, applied without their
 * agreement (the purple card of the dispute, with the justification of HR), withdrawn; and the requests of the worker themselves.
 */
function State({ correction, expired }: { correction: CorrectionDetail; expired: boolean }) {
  const { t } = useTranslation();
  const request = correction.origin === 'Employee';
  if (correction.status === 'EmployerResolved') {
    const step = correction.timeline.filter((each) => each.eventType === 'EmployerResolved').at(-1);
    return (
      <div className="flex max-w-prose flex-col gap-2 rounded-card border-l-4 border-status-dispute bg-status-dispute-background p-4 text-status-dispute">
        <p className="font-semibold">{t(($) => $.page.myCorrection.state.resolved)}</p>
        {step?.note != null && (
          <p>{t(($) => $.page.myCorrection.state.justification, { text: step.note })}</p>
        )}
        {step?.evidence != null && (
          <p>{t(($) => $.page.myCorrection.state.evidence, { text: step.evidence })}</p>
        )}
      </div>
    );
  }

  const text = (() => {
    switch (correction.status) {
      case 'PendingEmployee':
        return expired
          ? t(($) => $.page.myCorrection.state.expired)
          : t(($) => $.page.myCorrection.state.other);
      case 'NoResponse':
        return t(($) => $.page.myCorrection.state.expired);
      case 'Accepted':
        return request
          ? t(($) => $.page.myCorrection.state.requestApproved)
          : t(($) => $.page.myCorrection.state.accepted);
      case 'Rejected':
        return request
          ? t(($) => $.page.myCorrection.state.requestRejected)
          : t(($) => $.page.myCorrection.state.rejected);
      case 'Withdrawn':
        return request
          ? t(($) => $.page.myCorrection.state.requestWithdrawn)
          : t(($) => $.page.myCorrection.state.withdrawn);
      case 'PendingApproval':
        return t(($) => $.page.myCorrection.state.approval);
      default:
        return t(($) => $.page.myCorrection.state.other);
    }
  })();
  return <p className="max-w-prose rounded-card border border-border p-4">{text}</p>;
}

const CLOCK = /^([01]\d|2[0-3]):[0-5]\d$/;

/** The kinds whose rejection may say the right time (09 UX-023 "¿Cuál es la hora correcta?"; 07: never for an invalidation). */
const COUNTER_KINDS = ['ChangeTime', 'AddPunch'];

/** "No acepto" as it is written: the comment and the right time as typed (a day and the clock of the zone of the workday). */
interface RejectValues {
  comment: string;
  counterDate: string;
  counterTime: string;
}

/** The name of the draft of "No acepto" of a change (`app/drafts.ts`): its id, never a name. */
const rejectDraftName = (correctionId: string) => `correction.reject:${correctionId}`;

/**
 * "No acepto" as a draft kept it, or null when it holds none: the comment within its limit, the time as typed (the sheet checks it again) and, for its
 * day, only one the sheet offers (`datesAround`), so nothing kept moves a time to a day the person did not choose.
 */
function rejectValuesOf(fields: DraftFields | null, workdayDate: string): RejectValues | null {
  if (fields === null) {
    return null;
  }

  const { comment, counterDate, counterTime } = fields;
  if (comment === undefined || counterTime === undefined) {
    return null;
  }

  return {
    comment: comment.slice(0, REASON_MAX),
    counterDate:
      counterDate !== undefined && datesAround(workdayDate).includes(counterDate)
        ? counterDate
        : workdayDate,
    counterTime: counterTime.slice(0, 5),
  };
}

/**
 * Why an answer needs a new sign-in, and which answer (07 §2.2, 09 §2.5): to confirm the identity when the API says so (`ReauthenticationRequired`), or
 * because the session of the browser ended (any other 401).
 */
interface SignIn {
  reason: 'reauth' | 'session';
  answer: 'accept' | 'reject';
}

const signInReason = (error: ApiProblem): SignIn['reason'] =>
  error.code === 'ReauthenticationRequired' ? 'reauth' : 'session';

/** What the notice of a new sign-in says for each answer. */
function signInTexts(t: Translate, signIn: SignIn) {
  if (signIn.reason === 'session') {
    const text = t(($) => $.page.myCorrection.session[signIn.answer]);
    return {
      title: t(($) => $.page.myCorrection.session.title),
      body: text,
      expired: text,
      action: t(($) => $.page.myCorrection.session.action),
    };
  }

  return signIn.answer === 'accept'
    ? {
        title: t(($) => $.page.myCorrection.reauth.title),
        body: t(($) => $.page.myCorrection.reauth.body),
        expired: t(($) => $.page.myCorrection.reauth.expired),
      }
    : {
        title: t(($) => $.page.myCorrection.reauthReject.title),
        body: t(($) => $.page.myCorrection.reauthReject.body),
        expired: t(($) => $.page.myCorrection.reauthReject.expired),
      };
}

/**
 * "Acepto el cambio" and "No acepto" (09 UX-023), the same size and always in that order, once each per key (07 §1.4). Accepting sends the
 * `contentSha256` of what the page shows (RN-161: the hash covers exactly what was shown); when the policy asks for a recent authentication the API
 * answers 401 and the page leads to the sign-in, keeping the key (07 does not keep that answer). "No acepto" opens the comment (10 to 1,000 characters)
 * and the optional right time, which goes as a counterproposal (07 `counterProposal`, a request of the worker). A 401 to either answer says how to
 * sign in again (to confirm the identity, or because the session ended) and keeps the key and what was written; what was written to reject is also
 * kept for the way to the sign-in and back (09 §2.5 "Sesión vencida", `app/drafts.ts`), and comes back here, still unsent, once the person returns.
 */
function Answer({
  correction,
  zone,
  onOutcome,
  onAnswered,
}: {
  correction: CorrectionDetail;
  zone: string;
  onOutcome: (outcome: Outcome | null) => void;
  onAnswered: () => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const { tenantId, userId } = useSession();
  const acceptKey = useIdempotencyKey();
  const rejectKey = useIdempotencyKey();
  const id = correction.correctionId;
  const workdayDate = correction.punch?.workdayDate ?? correction.workdayDate;
  const draftName = rejectDraftName(id);
  // What the person wrote to reject this change before signing in again: read once, then out of the browser at once.
  const [restored] = useState(() =>
    rejectValuesOf(readDraft({ tenantId, userId }, draftName), workdayDate),
  );
  useEffect(() => {
    if (restored !== null) {
      discardDraft({ tenantId, userId }, draftName);
    }
  }, [restored, tenantId, userId, draftName]);
  const [rejecting, setRejecting] = useState(restored !== null);
  const [signIn, setSignIn] = useState<SignIn | null>(null);
  // Whether what was written to reject is kept for the way to the sign-in: true, false when the browser refused, null when nothing is kept.
  const [kept, setKept] = useState<boolean | null>(null);
  const sending = useRef(false);
  const keep = useCallback(
    (values: RejectValues) => {
      setKept(saveDraft({ tenantId, userId }, draftName, { ...values }));
    },
    [tenantId, userId, draftName],
  );
  const forget = () => {
    discardDraft({ tenantId, userId }, draftName);
    setKept(null);
  };
  const readAgain = () => {
    void queryClient.invalidateQueries({
      queryKey: getCorrectionsGetQueryKey(encodeURIComponent(id)),
    });
    void queryClient.invalidateQueries({ queryKey: [getCorrectionsListMineQueryKey()[0]] });
    void queryClient.invalidateQueries({ queryKey: getMeGetWorkdayQueryKey(workdayDate) });
  };
  const failed = (error: ApiProblem, keys: { reset: () => void }) => {
    const failure = proposalFailure(error);
    if (!retriesSame(failure) && failure !== 'reauth') {
      keys.reset();
      readAgain();
    }

    onOutcome(
      failure === 'reauth'
        ? null
        : {
            text: t(($) => $.page.myCorrection.failure[failure]),
            // An answer already recorded whose confirmation was lost is not a failure: it is said as a result.
            failure: failure === 'applied' ? null : failure,
            supportCode: showsCode(failure) ? error.supportCode : null,
          },
    );
    return failure;
  };

  const accept = useMutation<CorrectionAcceptance, ApiProblem>({
    mutationFn: () => {
      const body = { contentSha256: correction.contentSha256 };
      return correctionsAccept(
        encodeURIComponent(id),
        body,
        withIdempotencyKey(acceptKey({ id, ...body })),
      );
    },
    onMutate: () => {
      onOutcome(null);
      setSignIn(null);
    },
    onSuccess: (accepted) => {
      acceptKey.reset();
      const when = {
        date: formatDate(accepted.recordedAt, zone),
        time: formatTime(accepted.recordedAt, zone),
      };
      const folio = correction.punch?.folio ?? null;
      onOutcome({
        text:
          folio === null
            ? t(($) => $.page.myCorrection.accepted, when)
            : t(($) => $.page.myCorrection.acceptedFolio, { ...when, folio }),
        failure: null,
        supportCode: null,
      });
      onAnswered();
      readAgain();
    },
    onError: (error) => {
      setSignIn(
        failed(error, acceptKey) === 'reauth'
          ? { reason: signInReason(error), answer: 'accept' }
          : null,
      );
    },
    onSettled: () => {
      sending.current = false;
    },
  });

  const reject = useMutation<
    CorrectionRejection,
    ApiProblem,
    { body: CorrectionRejectionRequest; values: RejectValues }
  >({
    mutationFn: ({ body }) =>
      correctionsReject(
        encodeURIComponent(id),
        body,
        withIdempotencyKey(rejectKey({ id, ...body })),
      ),
    onMutate: () => {
      onOutcome(null);
      setSignIn(null);
    },
    onSuccess: (rejected) => {
      rejectKey.reset();
      forget();
      onOutcome({
        text:
          rejected.counterProposalId === null
            ? t(($) => $.page.myCorrection.rejected)
            : t(($) => $.page.myCorrection.rejectedCounter),
        failure: null,
        supportCode: null,
      });
      onAnswered();
      readAgain();
    },
    onSettled: () => {
      sending.current = false;
    },
  });

  const busy = accept.isPending || reject.isPending;
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h2 className="sr-only" id={headingId}>
        {t(($) => $.page.myCorrection.actions)}
      </h2>
      <div className="flex flex-wrap gap-3">
        <Button
          aria-busy={accept.isPending}
          className="min-w-44"
          disabled={busy}
          onClick={() => {
            // One request per press: a second press while the first one runs sends nothing.
            if (sending.current) {
              return;
            }

            sending.current = true;
            accept.mutate();
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.myCorrection.accept)}
        </Button>
        <Button
          aria-expanded={rejecting}
          className="min-w-44"
          disabled={busy}
          onClick={() => {
            setRejecting(!rejecting);
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.myCorrection.reject)}
        </Button>
      </div>
      {signIn !== null && (
        <div className="rounded-card border border-border p-4">
          <ReauthNotice
            expired
            sessionEnded={signIn.reason === 'session'}
            texts={signInTexts(t, signIn)}
          >
            {signIn.answer === 'reject' && kept !== null && (
              <p className="max-w-prose">
                {kept
                  ? t(($) => $.page.myCorrection.draft.kept, { minutes: DRAFT_TTL_MINUTES })
                  : t(($) => $.page.myCorrection.draft.notKept)}
              </p>
            )}
          </ReauthNotice>
        </div>
      )}
      {rejecting && (
        <RejectForm
          correction={correction}
          initial={restored}
          onCancel={() => {
            forget();
            setRejecting(false);
            if (signIn?.answer === 'reject') {
              setSignIn(null);
            }
          }}
          // After a 401, every change keeps the draft up to date until the person leaves for the sign-in.
          onKeep={signIn?.answer === 'reject' ? keep : undefined}
          onSubmit={(body, values, setError) => {
            if (sending.current) {
              return;
            }

            sending.current = true;
            reject.mutate(
              { body, values },
              {
                onError: (error) => {
                  const failure = failed(error, rejectKey);
                  if (failure === 'reauth') {
                    setSignIn({ reason: signInReason(error), answer: 'reject' });
                    keep(values);
                    return;
                  }

                  // Any other answer ends the way to the sign-in: what is written stays in the sheet, not in the browser.
                  forget();
                  if (failure === 'invalid') {
                    placeRejectErrors(error, setError);
                  }
                },
              },
            );
          }}
          pending={reject.isPending}
          zone={zone}
        />
      )}
    </section>
  );
}

type RejectField = 'comment' | 'counterTime';

/** The errors of a 400 of 07 on the fields of the rejection: the comment, and those of the counterproposal (`counterProposal…`) on its time. */
function placeRejectErrors(
  error: ApiProblem,
  setError: (field: RejectField, message: string) => void,
): void {
  Object.entries(error.problem.errors ?? {}).forEach(([key, messages]) => {
    if (key === 'comment') {
      setError('comment', messages.join(' '));
    } else if (key.startsWith('counterProposal')) {
      setError('counterTime', messages.join(' '));
    }
  });
}

/**
 * The sheet "No acepto" (09 UX-023): the comment and, for a time, the right one in the zone of the workday (never that of the browser). `initial` is
 * what a draft kept before the person signed in again (it says so); `onKeep` receives every change while that draft is kept.
 */
function RejectForm({
  correction,
  zone,
  pending,
  initial,
  onKeep,
  onSubmit,
  onCancel,
}: {
  correction: CorrectionDetail;
  zone: string;
  pending: boolean;
  initial: RejectValues | null;
  onKeep: ((values: RejectValues) => void) | undefined;
  onSubmit: (
    body: CorrectionRejectionRequest,
    values: RejectValues,
    setError: (field: RejectField, message: string) => void,
  ) => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const formIds = {
    comment: `${headingId}-comentario`,
    counterDate: `${headingId}-dia`,
    counterTime: `${headingId}-hora`,
  };
  const workdayDate = correction.punch?.workdayDate ?? correction.workdayDate;
  const counters = COUNTER_KINDS.includes(correction.kind);
  const schema = useMemo(
    () =>
      z
        .object({
          comment: z
            .string()
            .trim()
            .min(
              REASON_MIN,
              t(($) => $.page.myCorrection.rejectForm.commentError),
            )
            .max(
              REASON_MAX,
              t(($) => $.page.myCorrection.rejectForm.commentError),
            ),
          counterDate: z.string(),
          counterTime: z.string(),
        })
        .superRefine((values, context) => {
          if (values.counterTime === '') {
            return;
          }

          const at = wallInstant(values.counterDate, values.counterTime, zone);
          const message = !CLOCK.test(values.counterTime)
            ? t(($) => $.page.myCorrection.rejectForm.counterError)
            : at === null
              ? t(($) => $.page.myCorrection.rejectForm.counterSkipped)
              : Date.parse(at) > serverNow()
                ? t(($) => $.page.myCorrection.rejectForm.counterFuture)
                : correction.proposed.occurredAt !== null &&
                    Date.parse(correction.proposed.occurredAt) === Date.parse(at)
                  ? t(($) => $.page.myCorrection.rejectForm.counterSame)
                  : null;
          if (message !== null) {
            context.addIssue({ code: 'custom', path: ['counterTime'], message });
          }
        }),
    [t, zone, correction.proposed.occurredAt],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: initial ?? { comment: '', counterDate: workdayDate, counterTime: '' },
  });
  useEffect(() => {
    form.setFocus('comment');
  }, [form]);
  // Read at each change, so the draft holds what the sheet shows when the person leaves for the sign-in.
  const changed = () => {
    onKeep?.(form.getValues());
  };
  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? (['comment', 'counterTime'] as const).flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: formIds[field], message }] : [];
        })
      : [];
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-4 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.myCorrection.rejectForm.heading)}
      </h2>
      {initial !== null && (
        <p className="max-w-prose font-medium">{t(($) => $.page.myCorrection.draft.restored)}</p>
      )}
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-4"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            const at =
              values.counterTime === ''
                ? null
                : wallInstant(values.counterDate, values.counterTime, zone);
            onSubmit(
              {
                comment: values.comment,
                counterProposal:
                  at === null
                    ? null
                    : {
                        punchType:
                          correction.kind === 'AddPunch' ? correction.proposed.punchType : null,
                        occurredAt: at,
                        workdayDate: null,
                      },
              },
              form.getValues(),
              (field, message) => {
                form.setError(field, { message }, { shouldFocus: true });
              },
            );
          })(event)
        }
      >
        <FormField
          description={t(($) => $.page.myCorrection.rejectForm.commentHelp)}
          error={errors.comment?.message}
          id={formIds.comment}
          label={t(($) => $.page.myCorrection.rejectForm.comment)}
          required
        >
          {(control) => (
            <textarea
              className={`${controlClasses} min-h-24`}
              maxLength={REASON_MAX}
              {...control}
              {...form.register('comment', { onChange: changed })}
            />
          )}
        </FormField>
        {counters && (
          <fieldset className="flex flex-col gap-3">
            <legend className="mb-1 text-label font-medium">
              {t(($) => $.page.myCorrection.rejectForm.counter)}
            </legend>
            <p className="text-note text-muted-foreground">
              {t(($) => $.page.myCorrection.rejectForm.counterHelp)}
            </p>
            <div className="grid gap-4 sm:grid-cols-2">
              <FormField
                id={formIds.counterDate}
                label={t(($) => $.page.myCorrection.rejectForm.counterDate)}
              >
                {(control) => (
                  <select
                    className={controlClasses}
                    {...control}
                    {...form.register('counterDate', { onChange: changed })}
                  >
                    {datesAround(workdayDate).map((each) => (
                      <option key={each} value={each}>
                        {dayText(t, each)}
                      </option>
                    ))}
                  </select>
                )}
              </FormField>
              <FormField
                error={errors.counterTime?.message}
                id={formIds.counterTime}
                label={t(($) => $.page.myCorrection.rejectForm.counterTime, { zone })}
              >
                {(control) => (
                  <input
                    className={`${controlClasses} tabular-nums`}
                    inputMode="numeric"
                    {...control}
                    {...form.register('counterTime', { onChange: changed })}
                  />
                )}
              </FormField>
            </div>
          </fieldset>
        )}
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={pending} disabled={pending} type="submit">
            {t(($) => $.page.myCorrection.rejectForm.submit)}
          </Button>
          <Button onClick={onCancel} type="button" variant="outline">
            {t(($) => $.page.myCorrection.rejectForm.cancel)}
          </Button>
        </div>
      </form>
    </section>
  );
}
