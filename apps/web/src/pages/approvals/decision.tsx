import {
  approvalsApprove,
  approvalsReject,
  type ApiProblem,
  type ApprovalDecisionView,
} from '@jornada/api-client';
import { Button, ConfirmWithReasonDialog } from '@jornada/ui-web';
import { useMutation } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { DRAFT_TTL_MINUTES, discardDraft, readDraft, saveDraft } from '../../app/drafts';
import { useIdempotencyKey } from '../../app/idempotency';
import { useSession } from '../../app/session';
import { ReauthNotice } from '../network/ReauthNotice';
import {
  COMMENT_MAX,
  REJECT_DRAFT,
  decisionFailure,
  keepsAttempt,
  keptRejectionOf,
  problemText,
  sessionTexts,
  subjectOf,
  type DecidableStep,
  type DecisionFailure,
  type KeptRejection,
} from './approvals';
import type { CorrectionChanges } from './counterProposal';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * One decision as it goes to the API: the step as the page read it (its etag goes in If-Match), for a rejection its comment, and for "Aprobar con otro
 * valor" its `changes` (07: `{"proposed":{…}}` for a correction, RN-187), which an approval as it was never carries.
 */
export type Attempt =
  | { item: DecidableStep; action: 'Approve'; comment: null }
  | { item: DecidableStep; action: 'ApproveWithChanges'; comment: null; changes: CorrectionChanges }
  | { item: DecidableStep; action: 'Reject'; comment: string };

export type Action = Attempt['action'];

/** How the API answered a decision: done, done before with its answer lost (07 §1.4: 409 `Conflict` without `Retry-After`), or why not. */
export type Answer = 'decided' | 'applied' | DecisionFailure;

/** What a page says after a decision: done (also when it had gone through and its answer was lost) or why not, with the attempt to send again. */
export type Outcome =
  | { kind: 'decided'; text: string }
  | { kind: 'applied' }
  | {
      kind: 'refused';
      failure: DecisionFailure;
      attempt: Attempt;
      supportCode: string | null;
      detail: string | null;
    };

export type Refused = Extract<Outcome, { kind: 'refused' }>;

/** Why a decision was refused, in the words of the inbox: the `detail` of a 422, or the text of its failure. */
export function refusalText(t: Translate, refused: Refused): string {
  const { failure } = refused;
  return failure === 'session'
    ? ''
    : (refused.detail ?? t(($) => $.page.approvals.refused[failure]));
}

/**
 * What the person wrote to reject a step before signing in again (SUPUESTO 113): read once, then out of the browser at once. With `stepId`, only the
 * draft of that step is taken (the page of one step, SUPUESTO 133); the draft of another step stays for the inbox.
 */
export function useKeptRejection(stepId?: string): KeptRejection | null {
  const { tenantId, userId } = useSession();
  const [kept] = useState(() => {
    const found = keptRejectionOf(readDraft({ tenantId, userId }, REJECT_DRAFT));
    return found !== null && (stepId === undefined || found.stepId === stepId) ? found : null;
  });
  useEffect(() => {
    if (kept !== null) {
      discardDraft({ tenantId, userId }, REJECT_DRAFT);
    }
  }, [kept, tenantId, userId]);
  return kept;
}

/**
 * "Aprobar" and "Rechazar" of a step, from its card or from its page (BLK-F2-004 parts 4f-1b and 4f-3a-2; SUPUESTO 111 and 131). A decision goes with the
 * etag the page read (07 §1.6: If-Match) and its Idempotency-Key (07 §1.4), one per step, etag, action and comment: an answer that was lost or a first
 * request still running keeps the key, so "Intentar de nuevo" sends the same; any other answer is final and the next decision takes a new key. A
 * rejection refused because the session ended keeps its comment for the way to the sign-in and back (09 §2 "Sesión vencida", `app/drafts.ts`). The page
 * says the outcome and does the rest (`onAnswer`): what leaves, what it reads again, where the focus goes.
 */
export function useDecision({
  onStart,
  onAnswer,
}: {
  onStart?: (attempt: Attempt) => void;
  onAnswer: (attempt: Attempt, answer: Answer) => void;
}) {
  const { t } = useTranslation();
  const keys = useIdempotencyKey();
  const { tenantId, userId } = useSession();
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  // Whether the comment of a rejection refused by a 401 is kept: true, false when the browser refused, null when nothing is kept.
  const [drafted, setDrafted] = useState<boolean | null>(null);
  const mutation = useMutation<ApprovalDecisionView, ApiProblem, Attempt>({
    mutationFn: (attempt) => {
      const { item, action, comment } = attempt;
      const changes = attempt.action === 'ApproveWithChanges' ? attempt.changes : null;
      // One key per step, etag, action, comment and changes: another counterproposal is another operation (07 §1.4: 422 IdempotencyKeyReused).
      const options = {
        headers: {
          'Idempotency-Key': keys({
            stepId: item.stepId,
            etag: item.etag,
            action,
            comment,
            changes,
          }),
          'If-Match': item.etag,
        },
      };
      return attempt.action === 'Reject'
        ? approvalsReject(item.stepId, { comment: attempt.comment }, options)
        : approvalsApprove(item.stepId, { comment: null, changes }, options);
    },
    onMutate: (attempt) => {
      setOutcome(null);
      // Only the comment kept for this step goes: the page of one step leaves the one of another step for the inbox (SUPUESTO 133).
      if (
        keptRejectionOf(readDraft({ tenantId, userId }, REJECT_DRAFT))?.stepId ===
        attempt.item.stepId
      ) {
        discardDraft({ tenantId, userId }, REJECT_DRAFT);
      }
      setDrafted(null);
      onStart?.(attempt);
    },
    onSuccess: (_, attempt) => {
      keys.reset();
      const subject = subjectOf(t, attempt.item);
      setOutcome({
        kind: 'decided',
        text:
          attempt.action === 'Approve'
            ? t(($) => $.page.approvals.result.approved, subject)
            : attempt.action === 'ApproveWithChanges'
              ? t(($) => $.page.approvals.result.approvedWithChanges, subject)
              : t(($) => $.page.approvals.result.rejected, subject),
      });
      onAnswer(attempt, 'decided');
    },
    onError: (error, attempt) => {
      const failure = decisionFailure(error);
      if (failure === 'applied') {
        // Decided already and its answer lost (07 §1.4): not an error.
        keys.reset();
        setOutcome({ kind: 'applied' });
        onAnswer(attempt, 'applied');
        return;
      }

      if (!keepsAttempt(failure)) {
        keys.reset();
      }

      if (failure === 'session' && attempt.action === 'Reject') {
        setDrafted(
          saveDraft({ tenantId, userId }, REJECT_DRAFT, {
            stepId: attempt.item.stepId,
            comment: attempt.comment,
          }),
        );
      }

      setOutcome({
        kind: 'refused',
        failure,
        attempt,
        supportCode: failure === 'other' ? error.supportCode : null,
        detail: failure === 'invalid' ? problemText(error) : null,
      });
      onAnswer(attempt, failure);
    },
  });

  return {
    outcome,
    drafted,
    pending: mutation.isPending,
    /** Sends a decision, unless one is under way. */
    start: (attempt: Attempt) => {
      if (!mutation.isPending) {
        mutation.mutate(attempt);
      }
    },
    /** Sends a rejection from its dialog, which closes on any answer: the outcome says it. */
    confirm: async (attempt: Attempt) => {
      try {
        await mutation.mutateAsync(attempt);
      } catch {
        // Said by its outcome.
      }
    },
  };
}

/**
 * Why a decision did nothing: the way to sign in again (with what became of the comment of a rejection), or the reason in an `alert`, with its support
 * code and "Intentar de nuevo" when the same decision may go again with the same key.
 */
export function DecisionRefusal({
  refused,
  drafted,
  busy,
  text,
  onRetry,
}: {
  refused: Refused;
  drafted: boolean | null;
  busy: boolean;
  text: string;
  onRetry: () => void;
}) {
  const { t } = useTranslation();
  if (refused.failure === 'session') {
    return (
      <div className="rounded-card border border-border p-4">
        <ReauthNotice expired sessionEnded texts={sessionTexts(t)}>
          {drafted !== null && (
            <p className="max-w-prose">
              {drafted
                ? t(($) => $.page.approvals.draft.kept, { minutes: DRAFT_TTL_MINUTES })
                : t(($) => $.page.approvals.draft.notKept)}
            </p>
          )}
        </ReauthNotice>
      </div>
    );
  }

  return (
    <div
      className="flex max-w-prose flex-col gap-3 rounded-card border border-destructive p-4"
      role="alert"
    >
      <p>
        {text}
        {refused.supportCode !== null && (
          <span className="block text-note tabular-nums">
            {t(($) => $.state.error.supportCode, { code: refused.supportCode })}
          </span>
        )}
      </p>
      {keepsAttempt(refused.failure) && (
        <div>
          <Button
            aria-busy={busy}
            disabled={busy}
            onClick={onRetry}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.approvals.retry)}
          </Button>
        </div>
      )}
    </div>
  );
}

/** "Rechazar" of a step: its comment is mandatory, trimmed, of 1 to 1,000 characters (09 §2.5), and a comment kept before signing in comes back in it. */
export function RejectDialog({
  item,
  restored,
  onConfirm,
  onClose,
}: {
  item: DecidableStep | null;
  restored: KeptRejection | null;
  onConfirm: (item: DecidableStep, comment: string) => Promise<void>;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  return (
    <ConfirmWithReasonDialog
      confirmLabel={t(($) => $.page.approvals.reject.confirm)}
      initialReason={restored === null ? undefined : { text: restored.comment }}
      maxChars={COMMENT_MAX}
      minChars={1}
      onConfirm={async (comment) => {
        if (item !== null) {
          await onConfirm(item, comment);
        }
      }}
      onOpenChange={(open) => {
        if (!open) {
          onClose();
        }
      }}
      open={item !== null}
      reasonLabel={t(($) => $.page.approvals.reject.comment)}
      title={item === null ? '' : t(($) => $.page.approvals.reject.title, subjectOf(t, item))}
      warningText={
        restored === null
          ? t(($) => $.page.approvals.reject.warning)
          : `${t(($) => $.page.approvals.draft.restored)} ${t(($) => $.page.approvals.reject.warning)}`
      }
    />
  );
}
