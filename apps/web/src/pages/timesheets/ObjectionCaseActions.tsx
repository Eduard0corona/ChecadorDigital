import {
  timesheetObjectionCasesAssign,
  timesheetObjectionCasesResolve,
  type ApiProblem,
  type ObjectionCaseSummary,
  type ObjectionCaseTransition,
} from '@jornada/api-client';
import { Button, ErrorState } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  mayHaveArrived,
  sameKeyConflict,
  useIdempotencyKey,
  withIdempotencyKey,
} from '../../app/idempotency';
import { useSession } from '../../app/session';
import { EXPLANATION_MAX_LENGTH, isDenial, readCasesAgain } from './cases';

/** What the API answered to a transition, as the panel says it; `null` while nothing failed. */
type Failure =
  | {
      kind:
        'conflictOfInterest' | 'stale' | 'busy' | 'uncertain' | 'running' | 'applied' | 'invalid';
    }
  | { kind: 'other'; problem: ApiProblem };

type Action = 'assign' | 'resolve';

/** How the panel reads an error of the API; a refusal of access (401, 403 other than a conflict of interest, 404) goes to the page instead. */
function failureOf(error: ApiProblem): Failure {
  if (mayHaveArrived(error)) {
    return { kind: 'uncertain' };
  }

  const sameKey = sameKeyConflict(error);
  if (sameKey !== null) {
    return { kind: sameKey };
  }

  if (error.status === 403 && error.code === 'ConflictOfInterest') {
    return { kind: 'conflictOfInterest' };
  }

  if (error.status === 409 && error.code === 'TimesheetBusy') {
    return { kind: 'busy' };
  }

  if (error.status === 409 && error.code === 'InvalidStateTransition') {
    return { kind: 'stale' };
  }

  if (error.status === 400) {
    return { kind: 'invalid' };
  }

  return { kind: 'other', problem: error };
}

/**
 * Taking and closing a case of objection from its page (BLK-F1-028 part 28g-2b-2b; 07 `POST /timesheet-objection-cases/{caseId}/assign` and `/resolve`,
 * each with its `Idempotency-Key`). HR takes an open case, or takes over one that someone else took; any person of HR in reach closes a case already
 * taken as `NoChangeNeeded`, with the explanation the worker receives when they ask for their data. `CorrectionsResolved` is not offered: no correction is
 * linked to a case yet (part 28f-2), and the API answers 409 to it.
 *
 * The API decides who may act and on which state, every time (D63; the lock of the week of the worker, 07 §1.3): the panel shows its answer and reads
 * the case again, never infers the state on its own. A refusal of access goes to the page, which stops showing the case and forgets every case it
 * kept (recommendation 8185955527). An answer that was lost (the network, a 5xx) may have done the transition: the same action keeps its key, so asking
 * again cannot do it twice, and the case is read again so its state shows what happened.
 */
export function ObjectionCaseActions({
  summary,
  onDenied,
}: {
  summary: ObjectionCaseSummary;
  /** The API refused the person (401, 403, 404): the page hides the case. */
  onDenied: (error: ApiProblem) => void;
}) {
  const { t } = useTranslation();
  const session = useSession();
  const queryClient = useQueryClient();
  const headingId = useId();
  const explanationId = useId();
  const counterId = useId();
  const errorId = useId();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [done, setDone] = useState<Action | null>(null);
  const [explanation, setExplanation] = useState('');
  const [missing, setMissing] = useState(false);
  const assignKey = useIdempotencyKey();
  const resolveKey = useIdempotencyKey();
  const caseId = summary.objectionCaseId;

  const settle = async (action: Action, error: ApiProblem | null) => {
    if (error !== null && isDenial(error) && error.code !== 'ConflictOfInterest') {
      onDenied(error);
      return;
    }

    const next = error === null ? null : failureOf(error);
    setFailure(next);
    if (error === null) {
      (action === 'assign' ? assignKey : resolveKey).reset();
      setDone(action);
      if (action === 'resolve') {
        setExplanation('');
      }
    }

    // What the transition changed, or what changed meanwhile, comes from the API, never from the panel.
    if (next?.kind !== 'conflictOfInterest') {
      await readCasesAgain(queryClient);
    }
  };

  const assign = useMutation<ObjectionCaseTransition, ApiProblem>({
    mutationFn: () =>
      timesheetObjectionCasesAssign(
        encodeURIComponent(caseId),
        withIdempotencyKey(assignKey({ assign: caseId })),
      ),
    onSuccess: () => settle('assign', null),
    onError: (error) => settle('assign', error),
  });
  const resolve = useMutation<ObjectionCaseTransition, ApiProblem, string>({
    mutationFn: (text) => {
      const body = { resolutionCode: 'NoChangeNeeded', explanation: text };
      return timesheetObjectionCasesResolve(
        encodeURIComponent(caseId),
        body,
        withIdempotencyKey(resolveKey({ resolve: caseId, ...body })),
      );
    },
    onSuccess: () => settle('resolve', null),
    onError: (error) => settle('resolve', error),
  });

  if (summary.status === 'Resolved') {
    return done === 'resolve' ? (
      <p aria-live="polite" className="text-body" role="status">
        {t(($) => $.page.objectionCases.actions.resolved)}
      </p>
    ) : null;
  }

  const busy = assign.isPending || resolve.isPending;
  const mine = summary.assignedTo !== null && summary.assignedTo.userId === session.userId;
  const takenByOther = summary.status === 'InProgress' && !mine;
  const tooLong = explanation.length > EXPLANATION_MAX_LENGTH;
  return (
    <section
      aria-labelledby={headingId}
      className="flex max-w-prose flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.objectionCases.actions.title)}
      </h2>
      {done === 'assign' && failure === null && (
        <p aria-live="polite" className="text-body" role="status">
          {t(($) => $.page.objectionCases.actions.assigned)}
        </p>
      )}
      {failure !== null &&
        (failure.kind === 'other' ? (
          <ErrorState supportCode={failure.problem.supportCode} />
        ) : (
          <p className="text-body" role="alert">
            {t(($) => $.page.objectionCases.actions.failure[failure.kind])}
          </p>
        ))}
      {mine ? (
        <p className="text-body">{t(($) => $.page.objectionCases.actions.mine)}</p>
      ) : (
        <div className="flex flex-col items-start gap-2">
          {takenByOther && (
            <p className="text-body">{t(($) => $.page.objectionCases.actions.takeOver)}</p>
          )}
          <Button
            aria-busy={assign.isPending}
            disabled={busy}
            onClick={() => {
              setFailure(null);
              setDone(null);
              assign.mutate();
            }}
            type="button"
          >
            {t(($) => $.page.objectionCases.actions.assign)}
          </Button>
        </div>
      )}
      {summary.status === 'InProgress' && (
        <form
          className="flex flex-col gap-2"
          noValidate
          onSubmit={(event) => {
            event.preventDefault();
            if (explanation.trim() === '') {
              setMissing(true);
              return;
            }

            if (tooLong) {
              return;
            }

            setFailure(null);
            setDone(null);
            resolve.mutate(explanation);
          }}
        >
          <label className="font-semibold" htmlFor={explanationId}>
            {t(($) => $.page.objectionCases.actions.explanation)}
          </label>
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.objectionCases.actions.explanationHint)}
          </p>
          <textarea
            aria-describedby={`${counterId}${missing || tooLong ? ` ${errorId}` : ''}`}
            aria-invalid={missing || tooLong}
            aria-required="true"
            className="min-h-32 rounded-card border border-border bg-background p-2 text-body"
            disabled={busy}
            id={explanationId}
            onChange={(event) => {
              setExplanation(event.target.value);
              setMissing(false);
            }}
            value={explanation}
          />
          <p className="text-note tabular-nums text-muted-foreground" id={counterId}>
            {t(($) => $.page.objectionCases.actions.counter, {
              count: explanation.length,
              max: EXPLANATION_MAX_LENGTH.toLocaleString('es-MX'),
            })}
          </p>
          {(missing || tooLong) && (
            <p className="text-body text-destructive" id={errorId}>
              {missing
                ? t(($) => $.page.objectionCases.actions.missing)
                : t(($) => $.page.objectionCases.actions.tooLong)}
            </p>
          )}
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.objectionCases.actions.corrections)}
          </p>
          <div>
            <Button aria-busy={resolve.isPending} disabled={busy} type="submit" variant="outline">
              {t(($) => $.page.objectionCases.actions.resolve)}
            </Button>
          </div>
        </form>
      )}
    </section>
  );
}
