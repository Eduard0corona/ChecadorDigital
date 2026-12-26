import {
  approvalsReassign,
  type ApiProblem,
  type ApprovalReassignmentView,
  type ApprovalStepDetail,
} from '@jornada/api-client';
import { Button } from '@jornada/ui-web';
import { useMutation } from '@tanstack/react-query';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { mayHaveArrived, sameKeyConflict, useIdempotencyKey } from '../../app/idempotency';
import { ReauthNotice } from '../network/ReauthNotice';
import { problemText, sessionTexts, stepPath } from './approvals';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The permission of `POST /approvals/{stepId}/reassign` (07 API-Approvals: HR of their scope and ADM, A-4). */
export const REASSIGN_PERMISSION = 'Approval.Reassign';

/** The reasons of a reassignment, the closed catalog of the API (`ApprovalReassignmentReasons`, PA-F2-004-15 option (b)), in its order. */
export const REASSIGN_REASONS = [
  'ApproverUnavailable',
  'WrongApprover',
  'ApproverConflict',
  'Other',
] as const;

export type ReassignReason = (typeof REASSIGN_REASONS)[number];

/**
 * Why a reassignment did nothing, or why its answer is not known (07 §1.3 and §1.4, SUPUESTO 91 and 185); `applied` when it went through and its answer
 * was lost (409 `Conflict` without `Retry-After`), which is no failure.
 */
export type ReassignFailure =
  | 'session'
  | 'running'
  | 'unknown'
  | 'ownRecord'
  | 'forbidden'
  | 'gone'
  | 'notAllowed'
  | 'changed'
  | 'invalid'
  | 'other';

export function reassignFailure(error: ApiProblem): ReassignFailure | 'applied' {
  if (error.status === 401) {
    return 'session';
  }

  const conflict = sameKeyConflict(error);
  if (conflict !== null) {
    return conflict;
  }

  if (mayHaveArrived(error)) {
    return 'unknown';
  }

  switch (error.status) {
    case 400:
      return 'invalid';
    case 403:
      return error.code === 'ConflictOfInterest' ? 'ownRecord' : 'forbidden';
    case 404:
      return 'gone';
    case 409:
      // The step no longer waits, it already waits for HR of the scope, or the target does not decide approvals of this worker.
      return error.code === 'InvalidStateTransition' ? 'notAllowed' : 'other';
    case 412:
      return 'changed';
    default:
      return 'other';
  }
}

/** The same reassignment goes again with the same key (07 §1.4): the first may still be running, or may have gone through with its answer lost. */
export const keepsReassignment = (failure: ReassignFailure) =>
  failure === 'running' || failure === 'unknown';

/** The step the page shows may no longer be the one of the API: it is read again. */
export const readsAgainAfterReassign = (failure: ReassignFailure) =>
  failure === 'gone' || failure === 'notAllowed' || failure === 'changed' || failure === 'unknown';

/** One reassignment as it goes to the API: the step as the page read it (its etag goes in If-Match) and the code of the reason. */
export interface Reassignment {
  step: Pick<ApprovalStepDetail, 'stepId' | 'etag'>;
  reasonCode: ReassignReason;
}

export type ReassignOutcome =
  | { kind: 'done'; newStepId: string }
  | { kind: 'applied' }
  | {
      kind: 'refused';
      failure: ReassignFailure;
      attempt: Reassignment;
      supportCode: string | null;
      detail: string | null;
    };

/**
 * "Reasignar" of a step (A-4, RN-205; 07 `POST /approvals/{stepId}/reassign`; BLK-F2-004 part 4f-3b-2, SUPUESTO 184 and 185): to HR of the scope of the
 * worker, with a code of the reason (PA-F2-004-60, option (a)). It goes with the etag the page read (If-Match) and its Idempotency-Key, one per step, etag
 * and reason: an answer that was lost or a first request still running keeps the key, so "Intentar de nuevo" sends the same; any other answer is final.
 * The API decides who reassigns what (404 outside the scope, 403 `ConflictOfInterest`, 409): the page is never the barrier (SEC-028).
 */
export function useReassign({
  onAnswer,
}: {
  onAnswer: (answer: 'done' | 'applied' | ReassignFailure) => void;
}) {
  const keys = useIdempotencyKey();
  const [outcome, setOutcome] = useState<ReassignOutcome | null>(null);
  const mutation = useMutation<ApprovalReassignmentView, ApiProblem, Reassignment>({
    mutationFn: ({ step, reasonCode }) =>
      approvalsReassign(
        step.stepId,
        { assignee: 'HrOfScope', reasonCode, userId: null },
        {
          headers: {
            'Idempotency-Key': keys({ stepId: step.stepId, etag: step.etag, reasonCode }),
            'If-Match': step.etag,
          },
        },
      ),
    onMutate: () => {
      setOutcome(null);
    },
    onSuccess: (view) => {
      keys.reset();
      setOutcome({ kind: 'done', newStepId: view.stepId });
      onAnswer('done');
    },
    onError: (error, attempt) => {
      const failure = reassignFailure(error);
      if (failure === 'applied') {
        keys.reset();
        setOutcome({ kind: 'applied' });
        onAnswer('applied');
        return;
      }

      if (!keepsReassignment(failure)) {
        keys.reset();
      }

      setOutcome({
        kind: 'refused',
        failure,
        attempt,
        supportCode: failure === 'other' ? error.supportCode : null,
        detail: failure === 'invalid' ? problemText(error) : null,
      });
      onAnswer(failure);
    },
  });

  return {
    outcome,
    pending: mutation.isPending,
    start: (attempt: Reassignment) => {
      if (!mutation.isPending) {
        mutation.mutate(attempt);
      }
    },
  };
}

/** What a reassignment says once it was answered, in a sentence (empty while nothing was sent). */
export function reassignText(
  t: Translate,
  outcome: ReassignOutcome | null,
  pending: boolean,
  name: string,
) {
  if (pending) {
    return t(($) => $.page.approvals.detail.reassign.sending);
  }

  switch (outcome?.kind) {
    case 'done':
      return t(($) => $.page.approvals.detail.reassign.done, { name });
    case 'applied':
      return t(($) => $.page.approvals.detail.reassign.applied);
    default:
      return '';
  }
}

/**
 * Why a reassignment did nothing: the way to sign in again, or the reason in an `alert`, with its support code and "Intentar de nuevo" when the same
 * reassignment may go again with the same key.
 */
export function ReassignRefusal({
  outcome,
  busy,
  onRetry,
}: {
  outcome: Extract<ReassignOutcome, { kind: 'refused' }>;
  busy: boolean;
  onRetry: () => void;
}) {
  const { t } = useTranslation();
  const { failure } = outcome;
  if (failure === 'session') {
    return (
      <div className="rounded-card border border-border p-4">
        <ReauthNotice expired sessionEnded texts={sessionTexts(t)} />
      </div>
    );
  }

  return (
    <div
      className="flex max-w-prose flex-col gap-3 rounded-card border border-destructive p-4"
      role="alert"
    >
      <p>
        {outcome.detail ?? t(($) => $.page.approvals.detail.reassign.refused[failure])}
        {outcome.supportCode !== null && (
          <span className="block text-note tabular-nums">
            {t(($) => $.state.error.supportCode, { code: outcome.supportCode })}
          </span>
        )}
      </p>
      {keepsReassignment(failure) && (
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

/** "Ver la solicitud reasignada": the new step, which now waits for HR of the scope. */
export function NewStepLink({ stepId }: { stepId: string }) {
  const { t } = useTranslation();
  return (
    <Link
      className="inline-flex min-h-touch items-center self-start text-primary underline underline-offset-4"
      to={stepPath(stepId)}
    >
      {t(($) => $.page.approvals.detail.reassign.newStep)}
    </Link>
  );
}

/**
 * The form of "Reasignar" (SUPUESTO 184): who the step goes to (HR of the scope of the worker, the only target the web offers, PA-F2-004-60) and why,
 * from the catalog of the API, with no reason chosen at first; a reason is required before sending, and the error takes the focus. Its heading takes the
 * focus when it opens (09 §8.2).
 */
export function ReassignForm({
  name,
  busy,
  onSubmit,
  onCancel,
}: {
  name: string;
  busy: boolean;
  onSubmit: (reasonCode: ReassignReason) => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const reasonsId = useId();
  const errorId = useId();
  const titleRef = useRef<HTMLHeadingElement>(null);
  const reasonsRef = useRef<HTMLFieldSetElement>(null);
  const [reason, setReason] = useState<ReassignReason | null>(null);
  const [missing, setMissing] = useState(false);

  useEffect(() => {
    titleRef.current?.focus();
  }, []);

  return (
    <section
      aria-labelledby={headingId}
      className="flex max-w-prose flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId} ref={titleRef} tabIndex={-1}>
        {t(($) => $.page.approvals.detail.reassign.title)}
      </h2>
      <p>{t(($) => $.page.approvals.detail.reassign.target, { name })}</p>
      <p className="text-note text-muted-foreground">
        {t(($) => $.page.approvals.detail.reassign.intro)}
      </p>
      <form
        className="flex flex-col gap-3"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          if (reason === null) {
            setMissing(true);
            reasonsRef.current?.focus();
            return;
          }

          if (!busy) {
            onSubmit(reason);
          }
        }}
      >
        <fieldset
          aria-describedby={missing ? errorId : undefined}
          className="flex flex-col gap-1"
          id={reasonsId}
          ref={reasonsRef}
          tabIndex={-1}
        >
          <legend className="mb-2 text-label font-medium">
            {t(($) => $.page.approvals.detail.reassign.reason)}
            <span className="text-muted-foreground"> {t(($) => $.form.required)}</span>
          </legend>
          {REASSIGN_REASONS.map((code) => (
            <label className="flex min-h-touch items-center gap-2" key={code}>
              <input
                checked={reason === code}
                className="size-5"
                name={reasonsId}
                onChange={() => {
                  setReason(code);
                  setMissing(false);
                }}
                type="radio"
                value={code}
              />
              {t(($) => $.page.approvals.detail.reassign.reasons[code])}
            </label>
          ))}
          {missing && (
            <p className="text-label text-status-danger" id={errorId}>
              {t(($) => $.page.approvals.detail.reassign.reasonMissing)}
            </p>
          )}
        </fieldset>
        <div className="flex flex-wrap gap-2">
          <Button aria-disabled={busy} type="submit">
            {t(($) => $.page.approvals.detail.reassign.submit)}
          </Button>
          <Button onClick={onCancel} type="button" variant="outline">
            {t(($) => $.page.approvals.detail.reassign.cancel)}
          </Button>
        </div>
      </form>
    </section>
  );
}
