import { serverNow, useApprovalsGet, type ApprovalStepDetail } from '@jornada/api-client';
import { Button, EmptyState, ErrorState, StatusBadge } from '@jornada/ui-web';
import { ArrowLeft, FileX, UserRound } from 'lucide-react';
import { useEffect, useId, useRef, useState, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useParams } from 'react-router';
import { APPROVALS_PATH } from '../../app/menu';
import { useHoldsOverOthers } from '../../app/session';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { StepDatum } from './ApprovalsPage';
import { CounterProposal } from './CounterProposal';
import { StepContextPanel, StepTimeline, useStepSubject } from './StepContext';
import {
  correctionCardOf,
  leaves,
  openedText,
  readsAgain,
  reassignFromOf,
  resolutionText,
  sessionTexts,
  stepBadge,
  subjectOf,
  typeOf,
  urgencyOf,
  type KeptRejection,
} from './approvals';
import { counterKindOf, type CorrectionChanges } from './counterProposal';
import {
  DecisionRefusal,
  RejectDialog,
  refusalText,
  useDecision,
  useKeptRejection,
  type Action,
  type Refused,
} from './decision';
import {
  NewStepLink,
  REASSIGN_PERMISSION,
  ReassignForm,
  ReassignRefusal,
  readsAgainAfterReassign,
  reassignText,
  useReassign,
  type ReassignReason,
} from './reassign';

/**
 * UX-052 "Resolver solicitud o aviso" in the web (BLK-F2-004 parts 4f-3a-1 and 4f-3a-2; 07 `GET /approvals/{stepId}`): one step with its person, type
 * and status (a word, never color alone), the same datum and context as its card, when it began to wait and, while it waits, its urgency, "Aprobar" and
 * "Rechazar". A step that no longer waits says who resolved it and when, read only (SUPUESTO 127). Its id is the only thing in the address; the API
 * answers 404 to a step that does not exist and to one out of the person's reach alike, and the page never says which (SUPUESTO 129).
 *
 * The decision is the one of the inbox (`useDecision`, SUPUESTO 111 and 131): If-Match with the etag of the detail, the same Idempotency-Key after an
 * answer that was lost or a first request still running, a new key after any other answer, and the comment of a rejection kept when the session ends.
 * After any answer the page reads the step again, says the result in its `status` region and moves the focus there (SUPUESTO 132); the inbox reads
 * itself again when the person goes back to it.
 *
 * "Aprobar con otro valor" (part 4f-3b-1, SUPUESTO 134 to 137) is the same decision with the `changes` of a correction (RN-187): offered only here, on a
 * correction whose kind has a value to propose, when the API allows `ApproveWithChanges`; its form opens under the actions.
 *
 * Part 4f-3b-2: the panel of context by type and the whole timeline (SUPUESTO 186 and 187), and "Reasignar" for whoever holds Approval.Reassign over
 * others (A-4; PA-F2-004-40, option (a)): a step that waits goes to HR of the scope of its worker with a code of the reason (SUPUESTO 184 and 185). Its
 * result is said in its own `status` region, which takes the focus; the old step, read again, says it was passed to another person, and a link leads to
 * the new one. The card of the inbox opens this page with the form of "Reasignar" already open.
 */
export function ApprovalStepPage() {
  const { stepId = '' } = useParams();
  // One instance per step: following "Ver la solicitud reasignada" (or any link to another step) must not carry the
  // outcome, the kept rejection check or the open forms of the step it came from, and the new step's title takes focus.
  return <ApprovalStepView key={stepId} stepId={stepId} />;
}

function ApprovalStepView({ stepId }: { readonly stepId: string }) {
  const { t } = useTranslation();
  const headingId = useId();
  const view = useApprovalsGet(encodeURIComponent(stepId));
  // A read that failed hides what was read before: a step resolved meanwhile must not look pending (SUPUESTO 129).
  const detail = view.isError ? undefined : view.data;
  const titleRef = useRef<HTMLHeadingElement>(null);
  const resultRef = useRef<HTMLParagraphElement>(null);
  const answered = useRef(false);
  const [rejecting, setRejecting] = useState<ApprovalStepDetail | null>(null);
  const kept = useKeptRejection(stepId);
  const [restoring, setRestoring] = useState<KeptRejection | null>(null);
  const [checked, setChecked] = useState(false);
  // "Aprobar con otro valor" open under the actions, and its button, which takes the focus back when it closes without sending.
  const [proposing, setProposing] = useState(false);
  const counterButton = useRef<HTMLButtonElement>(null);
  // "Reasignar" (part 4f-3b-2): open from the card of the inbox, or with its button; its result has its own region, which takes the focus.
  const canReassign = useHoldsOverOthers(REASSIGN_PERMISSION);
  const location = useLocation();
  const [reassigning, setReassigning] = useState(() => reassignFromOf(location.state));
  const reassignButton = useRef<HTMLButtonElement>(null);
  const reassignResultRef = useRef<HTMLParagraphElement>(null);
  const reassignAnswered = useRef(false);
  const loaded = detail !== undefined;

  // 09 §8.2: on a new page the focus goes to its title. Only when nothing else holds it (the link that led here, or the button of an error, is gone).
  useEffect(() => {
    const active = document.activeElement;
    if (loaded && (active === null || active === document.body || !active.isConnected)) {
      titleRef.current?.focus();
    }
  }, [loaded]);

  const decision = useDecision({
    onAnswer: (_, answer) => {
      const done = answer === 'decided' || answer === 'applied';
      if (done || readsAgain(answer)) {
        void view.refetch();
      }

      // Done, or no longer the person's to decide: the counterproposal closes. Any other answer keeps it open with its values, to send again or fix.
      if (done || leaves(answer)) {
        setProposing(false);
      }

      // The button that sent it may be gone with the step decided: the focus goes to the result, where the answer is said (WCAG 2.4.3), once the
      // dialog of a rejection closed and gave the focus back to its button.
      answered.current = true;
    },
  });
  const { outcome, drafted } = decision;
  useEffect(() => {
    if (answered.current && rejecting === null) {
      answered.current = false;
      resultRef.current?.focus();
    }
  });

  const reassign = useReassign({
    onAnswer: (answer) => {
      const done = answer === 'done' || answer === 'applied';
      if (done || readsAgainAfterReassign(answer)) {
        void view.refetch();
      }

      // Done, or a step that is no longer the person's to pass: the form closes. Any other answer keeps it open, to send again.
      if (done || answer === 'gone' || answer === 'notAllowed') {
        setReassigning(false);
      }

      reassignAnswered.current = true;
    },
  });
  useEffect(() => {
    if (reassignAnswered.current) {
      reassignAnswered.current = false;
      reassignResultRef.current?.focus();
    }
  });
  const reassignRefused = reassign.outcome?.kind === 'refused' ? reassign.outcome : null;
  const reassignSaid = reassignText(
    t,
    reassign.outcome,
    reassign.pending,
    detail?.employee.displayName ?? t(($) => $.page.approvals.card.someone),
  );

  // A rejection of this step kept before signing in again opens once the step is read, if it still waits and can be rejected; otherwise it is
  // forgotten without being shown (SUPUESTO 133). Adjusted while rendering, once, as in the inbox.
  if (kept !== null && !checked && detail !== undefined) {
    setChecked(true);
    if (
      detail.status === 'Pending' &&
      correctionCardOf(detail) !== null &&
      detail.allowedActions.includes('Reject')
    ) {
      setRestoring(kept);
      setRejecting(detail);
    }
  }

  const refused = outcome?.kind === 'refused' ? outcome : null;
  const said = decision.pending
    ? t(($) => $.page.approvals.detail.sending)
    : outcome?.kind === 'decided'
      ? outcome.text
      : outcome?.kind === 'applied'
        ? t(($) => $.page.approvals.detail.applied)
        : '';
  // Why a decision did nothing, in the words of this page: a step resolved meanwhile says by whom once it is read again (UX-052).
  const refusal = (failed: Refused) => {
    const resolution = detail === undefined ? null : resolutionText(t, detail);
    switch (failed.failure) {
      case 'resolved':
        return resolution === null
          ? t(($) => $.page.approvals.detail.refused.resolved)
          : t(($) => $.page.approvals.detail.refused.resolvedBy, { resolution });
      case 'changed':
        return t(($) => $.page.approvals.detail.refused.changed);
      case 'gone':
        return t(($) => $.page.approvals.detail.refused.gone);
      default:
        return refusalText(t, failed);
    }
  };

  return (
    <section
      aria-labelledby={detail === undefined ? undefined : headingId}
      className="flex max-w-4xl flex-col gap-4"
    >
      <Link
        className="inline-flex items-center gap-1 self-start text-primary underline underline-offset-4"
        state={{ approvalFrom: stepId }}
        to={APPROVALS_PATH}
      >
        <ArrowLeft aria-hidden="true" className="size-4" />
        {t(($) => $.page.approvals.detail.back)}
      </Link>
      {detail !== undefined && (
        <StepHeader detail={detail} headingId={headingId} titleRef={titleRef} />
      )}
      <p
        aria-label={t(($) => $.page.approvals.result.label)}
        className={
          said === '' ? 'max-w-prose' : 'max-w-prose rounded-card border border-border p-4'
        }
        ref={resultRef}
        role="status"
        tabIndex={-1}
      >
        {said}
      </p>
      {refused !== null && (
        <DecisionRefusal
          busy={decision.pending}
          drafted={drafted}
          onRetry={() => {
            // This button goes with the failure it retries: the focus waits in the result, where the answer is said.
            resultRef.current?.focus();
            decision.start(refused.attempt);
          }}
          refused={refused}
          text={refusal(refused)}
        />
      )}
      <p
        aria-label={t(($) => $.page.approvals.detail.reassign.resultLabel)}
        className={
          reassignSaid === '' ? 'max-w-prose' : 'max-w-prose rounded-card border border-border p-4'
        }
        ref={reassignResultRef}
        role="status"
        tabIndex={-1}
      >
        {reassignSaid}
      </p>
      {reassign.outcome?.kind === 'done' && <NewStepLink stepId={reassign.outcome.newStepId} />}
      {reassignRefused !== null && (
        <ReassignRefusal
          busy={reassign.pending}
          onRetry={() => {
            reassignResultRef.current?.focus();
            reassign.start(reassignRefused.attempt);
          }}
          outcome={reassignRefused}
        />
      )}
      {view.isPending && <LoadingRows />}
      {view.isError &&
        (view.error.status === 404 ? (
          <EmptyState
            body={t(($) => $.page.approvals.detail.notFound.body)}
            icon={FileX}
            title={t(($) => $.page.approvals.detail.notFound.title)}
          />
        ) : view.error.status === 401 ? (
          <ReauthNotice expired sessionEnded texts={sessionTexts(t)} />
        ) : (
          <ErrorState onRetry={() => void view.refetch()} supportCode={view.error.supportCode} />
        ))}
      {detail !== undefined && (
        <StepBody
          busy={decision.pending}
          counterButton={counterButton}
          detail={detail}
          onApprove={() => {
            decision.start({ item: detail, action: 'Approve', comment: null });
          }}
          onCounter={(changes) => {
            decision.start({ item: detail, action: 'ApproveWithChanges', comment: null, changes });
          }}
          onPropose={(open) => {
            setProposing(open);
            if (!open) {
              // Closed without sending: the focus goes back to the button that opened it.
              counterButton.current?.focus();
            }
          }}
          onReject={() => {
            if (!decision.pending) {
              setRejecting(detail);
            }
          }}
          proposing={proposing}
          reassignBusy={reassign.pending}
          reassignButton={reassignButton}
          reassignOffered={canReassign}
          reassigning={reassigning}
          onReassign={(reasonCode) => {
            reassign.start({ step: detail, reasonCode });
          }}
          onReassignOpen={(open) => {
            setReassigning(open);
            if (!open) {
              reassignButton.current?.focus();
            }
          }}
        />
      )}
      <RejectDialog
        item={rejecting}
        onClose={() => {
          setRejecting(null);
          setRestoring(null);
        }}
        onConfirm={(item, comment) => decision.confirm({ item, action: 'Reject', comment })}
        restored={restoring}
      />
    </section>
  );
}

/** The heading of UX-052: the initials, "name · type" as the title of the page, and the status as a badge with its word. */
function StepHeader({
  detail,
  headingId,
  titleRef,
}: {
  detail: ApprovalStepDetail;
  headingId: string;
  titleRef: RefObject<HTMLHeadingElement | null>;
}) {
  const { t } = useTranslation();
  const badge = stepBadge(detail.status);
  return (
    <div className="flex flex-wrap items-center gap-3">
      <span
        aria-hidden="true"
        className="flex size-10 shrink-0 items-center justify-center rounded-full bg-muted font-semibold"
      >
        {detail.employee.initials ?? <UserRound className="size-5" />}
      </span>
      <h1 className="text-title font-semibold" id={headingId} ref={titleRef} tabIndex={-1}>
        {t(($) => $.page.approvals.card.heading, {
          name: detail.employee.displayName ?? t(($) => $.page.approvals.card.unnamed),
          type: t(($) => $.page.approvals.types[typeOf(detail)]),
        })}
      </h1>
      <StatusBadge label={badge.label} status={badge.status} />
    </div>
  );
}

/**
 * What the step is and where it stands: who resolved it and when once it no longer waits; its datum and context as on its card; when it began to wait
 * and, while it waits, its urgency, "Escalada a ti" and the actions the API allows. Nothing is offered on a step that no longer waits, whatever its list
 * of actions says. "Aprobar con otro valor" also needs a correction whose kind has a value to propose (SUPUESTO 134).
 */
function StepBody({
  detail,
  busy,
  proposing,
  counterButton,
  onApprove,
  onPropose,
  onCounter,
  onReject,
  reassignOffered,
  reassigning,
  reassignBusy,
  reassignButton,
  onReassignOpen,
  onReassign,
}: {
  detail: ApprovalStepDetail;
  busy: boolean;
  proposing: boolean;
  reassignOffered: boolean;
  reassigning: boolean;
  reassignBusy: boolean;
  reassignButton: RefObject<HTMLButtonElement | null>;
  onReassignOpen: (open: boolean) => void;
  onReassign: (reasonCode: ReassignReason) => void;
  counterButton: RefObject<HTMLButtonElement | null>;
  onApprove: () => void;
  onPropose: (open: boolean) => void;
  onCounter: (changes: CorrectionChanges) => void;
  onReject: () => void;
}) {
  const { t } = useTranslation();
  const dataId = useId();
  const card = correctionCardOf(detail);
  const pending = detail.status === 'Pending';
  const resolution = resolutionText(t, detail);
  const opened = openedText(t, detail.openedAt);
  const urgency = pending ? urgencyOf(t, detail.dueAt, serverNow()) : null;
  const subject = subjectOf(t, detail);
  const can = (action: Action) =>
    pending && card !== null && detail.allowedActions.includes(action);
  const kind = card === null ? null : counterKindOf(card);
  const counters = can('ApproveWithChanges') && kind !== null;
  // "Reasignar" needs no card this web reads: any step that waits, for whoever holds Approval.Reassign; the API decides (PA-F2-004-40, option (a)).
  const reassigns = pending && reassignOffered;
  const subjectRead = useStepSubject(detail);

  return (
    <>
      {resolution !== null && (
        <div className="flex max-w-prose flex-col gap-1 rounded-card border border-border p-4">
          <p>{resolution}</p>
          {detail.resolution?.withChanges === true && (
            <p>{t(($) => $.page.approvals.detail.resolution.withChanges)}</p>
          )}
        </div>
      )}
      <section aria-labelledby={dataId} className="flex flex-col gap-3">
        <h2 className="text-heading font-semibold" id={dataId}>
          {t(($) => $.page.approvals.detail.dataTitle)}
        </h2>
        <StepDatum card={card} context={detail.context} />
        {opened !== null && <p className="text-note">{opened}</p>}
        {(urgency !== null || (pending && detail.escalated)) && (
          <p className="flex flex-wrap gap-x-4 text-note">
            {urgency !== null && (
              <span className={urgency.overdue ? 'font-semibold text-status-danger' : undefined}>
                {urgency.text}
              </span>
            )}
            {pending && detail.escalated && (
              <span className="font-semibold">{t(($) => $.page.approvals.card.escalated)}</span>
            )}
          </p>
        )}
      </section>
      <StepContextPanel detail={detail} subject={subjectRead} />
      <StepTimeline detail={detail} subject={subjectRead} />
      {(can('Approve') || counters || can('Reject') || reassigns) && (
        <div className="flex flex-wrap gap-2">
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
          {counters && (
            <Button
              aria-expanded={proposing}
              aria-label={t(($) => $.page.approvals.detail.counter.actionLabel, subject)}
              onClick={() => {
                onPropose(!proposing);
              }}
              ref={counterButton}
              type="button"
              variant="outline"
            >
              {t(($) => $.page.approvals.detail.counter.action)}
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
          {reassigns && (
            <Button
              aria-expanded={reassigning}
              aria-label={t(($) => $.page.approvals.detail.reassign.actionLabel, {
                name: subject.name,
              })}
              onClick={() => {
                onReassignOpen(!reassigning);
              }}
              ref={reassignButton}
              type="button"
              variant="outline"
            >
              {t(($) => $.page.approvals.detail.reassign.action)}
            </Button>
          )}
        </div>
      )}
      {reassigns && reassigning && (
        <ReassignForm
          busy={reassignBusy}
          name={subject.name}
          onCancel={() => {
            onReassignOpen(false);
          }}
          onSubmit={onReassign}
        />
      )}
      {counters && proposing && card !== null && (
        <CounterProposal
          busy={busy}
          card={card}
          detail={detail}
          kind={kind}
          onCancel={() => {
            onPropose(false);
          }}
          onSubmit={onCounter}
        />
      )}
      <p className="max-w-prose text-note text-muted-foreground">
        {t(($) => $.page.approvals.detail.zone)}
      </p>
      {card !== null && (
        <p className="max-w-prose text-note text-muted-foreground">
          {t(($) => $.page.approvals.notes.estimated)}
        </p>
      )}
    </>
  );
}
