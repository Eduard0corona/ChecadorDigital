import {
  approvalsApprove,
  approvalsReject,
  serverNow,
  type ApiProblem,
  type ApprovalContextEntry,
  type ApprovalDecisionView,
  type ApprovalInboxItem,
} from '@jornada/api-client';
import { Button, ConfirmWithReasonDialog, EmptyState, ErrorState } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CheckCheck, ListFilter, UserRound } from 'lucide-react';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { DRAFT_TTL_MINUTES, discardDraft, readDraft, saveDraft } from '../../app/drafts';
import { useIdempotencyKey } from '../../app/idempotency';
import { useSession } from '../../app/session';
import { kindText, proposedText, punchValueText, reasonText } from '../corrections/corrections';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { dayText } from '../workdays/workdays';
import {
  COMMENT_MAX,
  INBOX_ROOT,
  KNOWN_TYPES,
  REJECT_DRAFT,
  approvalFromOf,
  contextTexts,
  correctionCardOf,
  dayInSentence,
  decisionFailure,
  isDueSoon,
  keepsAttempt,
  keptRejectionOf,
  leaves,
  readsAgain,
  sessionTexts,
  stepPath,
  typeOf,
  urgencyOf,
  useInbox,
  type DecisionFailure,
  type KeptRejection,
  type CorrectionCard,
  type TypeFilter,
} from './approvals';

type Translate = ReturnType<typeof useTranslation>['t'];
type Action = 'Approve' | 'Reject';

/** One decision as it goes to the API: the step as the inbox read it (its etag goes in If-Match) and, for a rejection, its comment. */
interface Attempt {
  item: ApprovalInboxItem;
  action: Action;
  comment: string | null;
}

/** What the page says after a decision: done (also when it had gone through and its answer was lost) or why not, with the attempt to send again. */
type Outcome =
  | { kind: 'decided'; text: string }
  | { kind: 'applied' }
  | {
      kind: 'refused';
      failure: DecisionFailure;
      attempt: Attempt;
      supportCode: string | null;
      detail: string | null;
    };

/** The name and the day a decision is said with ("Lupita García", "jueves 14/01/2027"); only a correction this web reads has actions. */
function subjectOf(t: Translate, item: ApprovalInboxItem) {
  const card = correctionCardOf(item);
  return {
    name: item.employee.displayName ?? t(($) => $.page.approvals.card.someone),
    day: card === null ? '' : dayInSentence(t, card.workdayDate),
  };
}

/**
 * UX-051 "Bandeja de aprobaciones" (RN-200, RN-203; BLK-F2-004 part 4f-1): every step that waits for the decision of the person (07 GET
 * /approvals/inbox, all its pages), in the order of the API (the one that escalates first at the top), with the filters by type and "Vencen hoy" and
 * their counters over what was read (SUPUESTO 103). Each card is a region with its heading (name and type), the key datum of its subject, its context,
 * its urgency, "Aprobar" / "Rechazar" when the API allows them and "Ver más" to its page (UX-052); a step this web cannot read shows a generic card
 * without actions (SUPUESTO 105). Back from the page of a step, the focus goes to its card, or to the title of the list once it left (SUPUESTO 128).
 *
 * A decision goes with the etag of the inbox (07 §1.6: If-Match) and its Idempotency-Key (07 §1.4): an answer that was lost or a first request still
 * running keeps the key, and "Intentar de nuevo" sends it again; any other answer is final and the next decision takes a new key. "Rechazar" asks for
 * its comment first (09 §2.5). The API decides who decides what (404 outside the scope, 403, 409 when someone else decided first): the page is never the
 * barrier. The result is said in a live region; when the card leaves, the focus goes to the heading of the card that takes its place, or to the title
 * of the list, never to the body of the page (WCAG 2.4.3). A rejection refused because the session ended keeps its comment for the way to the sign-in
 * and back (09 §2 "Sesión vencida", `app/drafts.ts`), and "Rechazar" opens again with it, still unsent, when its step is still in the inbox (SUPUESTO
 * 113).
 */
export function ApprovalsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const listId = useId();
  const typesId = useId();
  const queryClient = useQueryClient();
  const { query, items } = useInbox();
  const [type, setType] = useState<TypeFilter | 'all'>('all');
  const [dueSoon, setDueSoon] = useState(false);
  const [left, setLeft] = useState<ReadonlySet<string>>(() => new Set());
  const [rejecting, setRejecting] = useState<ApprovalInboxItem | null>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const [now, setNow] = useState(serverNow);
  const listRef = useRef<HTMLHeadingElement>(null);
  const headings = useRef(new Map<string, HTMLHeadingElement>());
  // The card a decision was about, and where it was: once it leaves, the focus goes to the card in its place (or to the title of the list).
  const refocus = useRef<{ stepId: string; index: number } | null>(null);
  // The card whose page the person comes back from ("Volver a la bandeja"): its heading takes the focus once, when the inbox is read again (SUPUESTO 128).
  const from = approvalFromOf(useLocation().state);
  const returned = useRef(false);
  const keys = useIdempotencyKey();
  const { tenantId, userId } = useSession();
  // What the person wrote to reject a step before signing in again: read once, then out of the browser at once.
  const [kept] = useState(() => keptRejectionOf(readDraft({ tenantId, userId }, REJECT_DRAFT)));
  useEffect(() => {
    if (kept !== null) {
      discardDraft({ tenantId, userId }, REJECT_DRAFT);
    }
  }, [kept, tenantId, userId]);
  // The kept rejection while "Rechazar" shows it again; checked once, when the whole inbox was read.
  const [restoring, setRestoring] = useState<KeptRejection | null>(null);
  const [checked, setChecked] = useState(false);
  // Whether the comment of a rejection refused by a 401 is kept: true, false when the browser refused, null when nothing is kept.
  const [drafted, setDrafted] = useState<boolean | null>(null);
  const readAgain = () => void queryClient.invalidateQueries({ queryKey: [INBOX_ROOT] });
  const leave = (stepId: string) => {
    setLeft((before) => new Set(before).add(stepId));
  };

  // The urgency of each card follows the clock (once a minute); it is not in a live region, so it is never announced (09 §8.2).
  useEffect(() => {
    const id = setInterval(() => {
      setNow(serverNow());
    }, 60_000);
    return () => {
      clearInterval(id);
    };
  }, []);

  const visible = items.filter((item) => !left.has(item.stepId));
  const ofType = (filter: TypeFilter | 'all') => (item: ApprovalInboxItem) =>
    filter === 'all' || typeOf(item) === filter;
  const due = (item: ApprovalInboxItem) => !dueSoon || isDueSoon(item, now);
  const shown = visible.filter((item) => ofType(type)(item) && due(item));
  const countOf = (filter: TypeFilter | 'all') =>
    visible.filter((item) => ofType(filter)(item) && due(item)).length;
  const dueCount = visible.filter((item) => ofType(type)(item) && isDueSoon(item, now)).length;
  const filters: readonly (TypeFilter | 'all')[] = [
    'all',
    ...KNOWN_TYPES,
    ...(type === 'other' || visible.some((item) => typeOf(item) === 'other')
      ? (['other'] as const)
      : []),
  ];

  // A rejection kept before signing in again opens once the whole inbox was read, if its step is still there and can be rejected; otherwise it is
  // forgotten without being shown (decided, cancelled or out of the person's reach meanwhile). The state is adjusted while rendering (React: "storing
  // information from previous renders"), not in an effect, and only once.
  if (kept !== null && !checked && query.isSuccess && !query.hasNextPage) {
    setChecked(true);
    const item = visible.find((candidate) => candidate.stepId === kept.stepId);
    if (
      item !== undefined &&
      correctionCardOf(item) !== null &&
      item.allowedActions.includes('Reject')
    ) {
      setRestoring(kept);
      setRejecting(item);
    }
  }

  useEffect(() => {
    const target = refocus.current;
    if (
      target === null ||
      rejecting !== null ||
      shown.some((item) => item.stepId === target.stepId)
    ) {
      return;
    }

    refocus.current = null;
    const active = document.activeElement;
    if (active instanceof HTMLElement && active !== document.body && active.isConnected) {
      return;
    }

    const next = shown[target.index];
    (next === undefined
      ? listRef.current
      : (headings.current.get(next.stepId) ?? listRef.current)
    )?.focus();
  });

  // Back from the page of a step, whose link is gone: once the inbox was read again (all its pages, or its error), the focus goes to that card if it is
  // still there, and to the title of the list if not (decided, cancelled or out of reach meanwhile).
  useEffect(() => {
    const settled = query.isError || (query.isSuccess && !query.hasNextPage && !query.isFetching);
    if (from === null || returned.current || rejecting !== null || !settled) {
      return;
    }

    returned.current = true;
    (headings.current.get(from) ?? listRef.current)?.focus();
  });

  const decide = useMutation<ApprovalDecisionView, ApiProblem, Attempt>({
    mutationFn: ({ item, action, comment }) => {
      const options = {
        headers: {
          'Idempotency-Key': keys({ stepId: item.stepId, etag: item.etag, action, comment }),
          'If-Match': item.etag,
        },
      };
      return action === 'Approve'
        ? approvalsApprove(item.stepId, { comment: null, changes: null }, options)
        : approvalsReject(item.stepId, { comment: comment ?? '' }, options);
    },
    onMutate: ({ item }) => {
      setOutcome(null);
      discardDraft({ tenantId, userId }, REJECT_DRAFT);
      setDrafted(null);
      refocus.current = {
        stepId: item.stepId,
        index: Math.max(
          0,
          shown.findIndex((shownItem) => shownItem.stepId === item.stepId),
        ),
      };
    },
    onSuccess: (_, { item, action }) => {
      keys.reset();
      leave(item.stepId);
      const subject = subjectOf(t, item);
      setOutcome({
        kind: 'decided',
        text:
          action === 'Approve'
            ? t(($) => $.page.approvals.result.approved, subject)
            : t(($) => $.page.approvals.result.rejected, subject),
      });
      readAgain();
    },
    onError: (error, attempt) => {
      const failure = decisionFailure(error);
      if (failure === 'applied') {
        // Decided already and its answer lost (07 §1.4): not an error; the inbox read again no longer has it.
        keys.reset();
        leave(attempt.item.stepId);
        setOutcome({ kind: 'applied' });
        readAgain();
        return;
      }

      if (!keepsAttempt(failure)) {
        keys.reset();
      }

      if (failure === 'session' && attempt.action === 'Reject' && attempt.comment !== null) {
        setDrafted(
          saveDraft({ tenantId, userId }, REJECT_DRAFT, {
            stepId: attempt.item.stepId,
            comment: attempt.comment,
          }),
        );
      }

      if (leaves(failure)) {
        leave(attempt.item.stepId);
      }

      setOutcome({
        kind: 'refused',
        failure,
        attempt,
        supportCode: failure === 'other' ? error.supportCode : null,
        detail: failure === 'invalid' ? (error.problem.detail ?? null) : null,
      });
      if (readsAgain(failure)) {
        readAgain();
      }
    },
  });

  const said =
    outcome?.kind === 'decided'
      ? outcome.text
      : outcome?.kind === 'applied'
        ? t(($) => $.page.approvals.result.applied)
        : '';
  const refused = outcome?.kind === 'refused' ? outcome : null;
  const failure = refused?.failure;
  const refusalText =
    failure === undefined || failure === 'session'
      ? ''
      : (refused?.detail ?? t(($) => $.page.approvals.refused[failure]));
  const session = sessionTexts(t);
  // The comment kept for the step "Rechazar" shows, if any.
  const restored = restoring !== null && restoring.stepId === rejecting?.stepId ? restoring : null;
  const start = (attempt: Attempt) => {
    if (!decide.isPending) {
      decide.mutate(attempt);
    }
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.approvals.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.approvals.intro)}</p>
      <p
        aria-label={t(($) => $.page.approvals.result.label)}
        className={
          said === '' ? 'max-w-prose' : 'max-w-prose rounded-card border border-border p-4'
        }
        role="status"
      >
        {said}
      </p>
      {refused !== null &&
        (refused.failure === 'session' ? (
          <div className="rounded-card border border-border p-4">
            <ReauthNotice expired sessionEnded texts={session}>
              {drafted !== null && (
                <p className="max-w-prose">
                  {drafted
                    ? t(($) => $.page.approvals.draft.kept, { minutes: DRAFT_TTL_MINUTES })
                    : t(($) => $.page.approvals.draft.notKept)}
                </p>
              )}
            </ReauthNotice>
          </div>
        ) : (
          <div
            className="flex max-w-prose flex-col gap-3 rounded-card border border-destructive p-4"
            role="alert"
          >
            <p>
              {refusalText}
              {refused.supportCode !== null && (
                <span className="block text-note tabular-nums">
                  {t(($) => $.state.error.supportCode, { code: refused.supportCode })}
                </span>
              )}
            </p>
            {keepsAttempt(refused.failure) && (
              <div>
                <Button
                  aria-busy={decide.isPending}
                  disabled={decide.isPending}
                  onClick={() => {
                    // This button goes with the failure it retries: the focus waits on the card it decides (or the title of the list).
                    (headings.current.get(refused.attempt.item.stepId) ?? listRef.current)?.focus();
                    start(refused.attempt);
                  }}
                  type="button"
                  variant="outline"
                >
                  {t(($) => $.page.approvals.retry)}
                </Button>
              </div>
            )}
          </div>
        ))}
      <h2 className="text-heading font-semibold" id={listId} ref={listRef} tabIndex={-1}>
        {t(($) => $.page.approvals.listTitle)}
      </h2>
      {visible.length > 0 && (
        <div className="flex flex-wrap items-center gap-2">
          <div aria-labelledby={typesId} className="flex flex-wrap gap-2" role="group">
            <span className="sr-only" id={typesId}>
              {t(($) => $.page.approvals.filters.types)}
            </span>
            {filters.map((filter) => (
              <Button
                aria-pressed={type === filter}
                key={filter}
                onClick={() => {
                  setType(filter);
                }}
                type="button"
                variant={type === filter ? 'default' : 'outline'}
              >
                {filter === 'all'
                  ? t(($) => $.page.approvals.filters.all)
                  : t(($) => $.page.approvals.filters[filter])}{' '}
                <span className="tabular-nums">{countOf(filter)}</span>
              </Button>
            ))}
          </div>
          <Button
            aria-pressed={dueSoon}
            onClick={() => {
              setDueSoon((before) => !before);
            }}
            type="button"
            variant={dueSoon ? 'default' : 'outline'}
          >
            {t(($) => $.page.approvals.filters.dueSoon)}{' '}
            <span className="tabular-nums">{dueCount}</span>
          </Button>
          <p className="w-full text-note text-muted-foreground">
            {t(($) => $.page.approvals.filters.dueSoonHelp)}
          </p>
        </div>
      )}
      {query.isPending && <LoadingRows />}
      {query.isError &&
        (query.error.status === 401 ? (
          <ReauthNotice expired sessionEnded texts={session} />
        ) : (
          <ErrorState
            onRetry={() => {
              // The error goes away with its button once the inbox is read: the focus waits on the title of the list.
              listRef.current?.focus();
              void query.refetch();
            }}
            supportCode={query.error.supportCode}
          />
        ))}
      {query.isSuccess && !query.hasNextPage && visible.length === 0 && (
        <EmptyState
          body={t(($) => $.page.approvals.empty.body)}
          icon={CheckCheck}
          title={t(($) => $.page.approvals.empty.title)}
        />
      )}
      {visible.length > 0 && shown.length === 0 && (
        <EmptyState
          body={t(($) => $.page.approvals.filtered.body)}
          icon={ListFilter}
          title={t(($) => $.page.approvals.filtered.title)}
        />
      )}
      {shown.length > 0 && (
        <>
          <ul aria-labelledby={listId} className="flex flex-col gap-3">
            {shown.map((item) => (
              <li key={item.stepId}>
                <ApprovalCard
                  busy={decide.isPending}
                  headingRef={(element) => {
                    if (element === null) {
                      headings.current.delete(item.stepId);
                    } else {
                      headings.current.set(item.stepId, element);
                    }
                  }}
                  item={item}
                  now={now}
                  onApprove={() => {
                    start({ item, action: 'Approve', comment: null });
                  }}
                  onReject={() => {
                    if (!decide.isPending) {
                      setRejecting(item);
                    }
                  }}
                />
              </li>
            ))}
          </ul>
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.approvals.notes.zone)}
          </p>
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.approvals.notes.estimated)}
          </p>
        </>
      )}
      <ConfirmWithReasonDialog
        confirmLabel={t(($) => $.page.approvals.reject.confirm)}
        maxChars={COMMENT_MAX}
        minChars={1}
        onConfirm={async (comment) => {
          if (rejecting === null) {
            return;
          }

          try {
            await decide.mutateAsync({ item: rejecting, action: 'Reject', comment });
          } catch {
            // Said by its outcome; the dialog closes on any answer.
          }
        }}
        initialReason={restored === null ? undefined : { text: restored.comment }}
        onOpenChange={(open) => {
          if (!open) {
            setRejecting(null);
            setRestoring(null);
          }
        }}
        open={rejecting !== null}
        reasonLabel={t(($) => $.page.approvals.reject.comment)}
        title={
          rejecting === null ? '' : t(($) => $.page.approvals.reject.title, subjectOf(t, rejecting))
        }
        warningText={
          restored === null
            ? t(($) => $.page.approvals.reject.warning)
            : `${t(($) => $.page.approvals.draft.restored)} ${t(($) => $.page.approvals.reject.warning)}`
        }
      />
    </section>
  );
}

interface ApprovalCardProps {
  item: ApprovalInboxItem;
  now: number;
  /** A decision is under way: the buttons stay where they are (and keep the focus) but do nothing. */
  busy: boolean;
  headingRef: (element: HTMLHeadingElement | null) => void;
  onApprove: () => void;
  onReject: () => void;
}

/**
 * One card of UX-051 (09 §2.4 `ApprovalCard`): its initials, the name and the type as the heading of its region, the key datum of a correction (its
 * day, what it changes, the value in force and the proposed one in the zone of the workday, never moved by the browser), its reason, the context chips
 * 07 defines, the urgency and "Escalada a ti", the actions the API allows and "Ver más" (UX-052, part 4f-3a-1). Another type, or a card of a shape
 * this web does not know, shows a generic text and no actions (SUPUESTO 105), and its page. Who delegated the step is not shown (SUPUESTO 108).
 */
function ApprovalCard({ item, now, busy, headingRef, onApprove, onReject }: ApprovalCardProps) {
  const { t } = useTranslation();
  const headingId = useId();
  const card = correctionCardOf(item);
  const type = typeOf(item);
  const name = item.employee.displayName ?? t(($) => $.page.approvals.card.unnamed);
  const urgency = urgencyOf(t, item.dueAt, now);
  const subject = subjectOf(t, item);
  const can = (action: Action) => card !== null && item.allowedActions.includes(action);

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <div className="flex items-center gap-3">
        <span
          aria-hidden="true"
          className="flex size-10 shrink-0 items-center justify-center rounded-full bg-muted font-semibold"
        >
          {item.employee.initials ?? <UserRound className="size-5" />}
        </span>
        <h3 className="text-heading font-semibold" id={headingId} ref={headingRef} tabIndex={-1}>
          {t(($) => $.page.approvals.card.heading, {
            name,
            type: t(($) => $.page.approvals.types[type]),
          })}
        </h3>
      </div>
      <StepDatum card={card} context={item.context} />
      {(urgency !== null || item.escalated) && (
        <p className="flex flex-wrap gap-x-4 text-note">
          {urgency !== null && (
            <span className={urgency.overdue ? 'font-semibold text-status-danger' : undefined}>
              {urgency.text}
            </span>
          )}
          {item.escalated && (
            <span className="font-semibold">{t(($) => $.page.approvals.card.escalated)}</span>
          )}
        </p>
      )}
      <div className="flex flex-wrap items-center gap-2">
        {can('Approve') && (
          <Button
            aria-disabled={busy}
            aria-label={t(($) => $.page.approvals.card.approveLabel, subject)}
            onClick={onApprove}
            type="button"
          >
            {t(($) => $.page.approvals.card.approve)}
          </Button>
        )}
        {can('Reject') && (
          <Button
            aria-disabled={busy}
            aria-label={t(($) => $.page.approvals.card.rejectLabel, subject)}
            onClick={onReject}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.approvals.card.reject)}
          </Button>
        )}
        <Link
          aria-label={
            card === null
              ? t(($) => $.page.approvals.card.moreOther, subject)
              : t(($) => $.page.approvals.card.moreLabel, subject)
          }
          className="inline-flex min-h-touch items-center px-2 text-primary underline underline-offset-4"
          to={stepPath(item.stepId)}
        >
          {t(($) => $.page.approvals.card.more)}
        </Link>
      </div>
    </section>
  );
}

/**
 * The key datum of a step, as its card and its page show it: for a correction, its day, what it changes, the value in force and the proposed one in
 * the zone of the workday (never moved by the browser), its reason and whether it is late; for anything else, a generic text (SUPUESTO 105). Then the
 * context chips 07 defines.
 */
export function StepDatum({
  card,
  context,
}: {
  card: CorrectionCard | null;
  context: readonly ApprovalContextEntry[];
}) {
  const { t } = useTranslation();
  const chips = contextTexts(t, context);
  return (
    <>
      {card === null ? (
        <p className="text-muted-foreground">{t(($) => $.page.approvals.card.unknown)}</p>
      ) : (
        <div className="flex flex-col gap-1">
          <p className="font-medium">
            {dayText(t, card.workdayDate)} · {kindText(t, card.kind)}
          </p>
          <p className="tabular-nums">
            {t(($) => $.page.corrections.values.inForceLabel)}{' '}
            {card.inForce === null
              ? t(($) => $.page.corrections.values.none)
              : punchValueText(t, card.inForce, card.workdayDate, false)}{' '}
            <span aria-hidden="true">→</span> {t(($) => $.page.corrections.values.proposedLabel)}{' '}
            {proposedText(t, { ...card, original: card.inForce })}
          </p>
          <p>
            {t(($) => $.page.approvals.card.reason, { reason: reasonText(t, card.reasonCode) })}
          </p>
          {card.isExtemporaneous && <p>{t(($) => $.page.corrections.detail.extemporaneous)}</p>}
        </div>
      )}
      {chips.length > 0 && (
        <ul
          aria-label={t(($) => $.page.approvals.card.context.label)}
          className="flex flex-wrap gap-2"
        >
          {chips.map((text) => (
            <li className="rounded-full bg-muted px-3 py-1 text-note" key={text}>
              {text}
            </li>
          ))}
        </ul>
      )}
    </>
  );
}
