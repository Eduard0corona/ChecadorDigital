import type { ApiProblem, ObjectionCaseSummary } from '@jornada/api-client';
import { Button, ErrorState } from '@jornada/ui-web';
import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSession } from '../../app/session';
import {
  activityOf,
  draftOf,
  keepDraft,
  isNewer,
  reconcile,
  send,
  showsEffect,
  useCaseActivity,
  type CaseIntent,
} from './caseActivity';
import { EXPLANATION_MAX_LENGTH } from './cases';

/**
 * Taking and closing a case of objection from its page (BLK-F1-028 part 28g-2b-2b; 07 `POST /timesheet-objection-cases/{caseId}/assign` and `/resolve`,
 * each with its `Idempotency-Key`). HR takes an open case, or takes over one that someone else took; any person of HR in reach closes a case already
 * taken as `NoChangeNeeded`, with the explanation the worker receives when they ask for their data. `CorrectionsResolved` is not offered: no correction is
 * linked to a case yet (part 28f-2), and the API answers 409 to it.
 *
 * One intent at a time per case (recommendation 8188444395 of the authorized assistant): the action, the body and the key are frozen when it starts,
 * in the store of the session epoch (`caseActivity.ts`), and nothing else can start until it ends, checked synchronously before anything is sent (a
 * double click, Enter or both buttons send one request). An answer that was lost or the same key still running keep that intent open: asking again
 * sends exactly it, and a read that shows its effect closes it; a read that does not show it proves nothing. After a transition the API did, nothing
 * is offered until a newer read arrives. The API decides who may act and on which state, every time; a refusal of the person goes to the page.
 */
export function ObjectionCaseActions({
  caseId,
  summary,
  readAt,
  onDenied,
}: {
  /** The id of the case as the page reads it and keys its cache (never `summary.objectionCaseId`, which may differ in case). */
  caseId: string;
  summary: ObjectionCaseSummary;
  /** How many reads of the detail have arrived (`dataUpdateCount`): the read shown is the last of them. */
  readAt: number;
  /** The API refused the person on a case (401, 403, 404): the page hides it if it is still the case shown. */
  onDenied: (caseId: string, error: ApiProblem) => void;
}) {
  const { t } = useTranslation();
  const session = useSession();
  const client = useQueryClient();
  const headingId = useId();
  const explanationId = useId();
  const counterId = useId();
  const errorId = useId();
  const { intent, notice, readBefore, suspended } = useCaseActivity(client, caseId);
  // The text starts from what was left for this case in the epoch (a remount does not lose it) and goes back there on every change.
  const [explanation, setExplanation] = useState(() => draftOf(client, caseId));
  const [missing, setMissing] = useState(false);

  // A newer read that shows the effect of an intent whose outcome was unknown closes it, without sending anything again.
  useEffect(() => {
    const open = activityOf(client, caseId);
    if (
      open.intent !== null &&
      open.intent.state !== 'sending' &&
      open.readBefore !== null &&
      isNewer(client, caseId, open.readBefore) &&
      showsEffect(open.intent, summary, session.userId)
    ) {
      reconcile(client, caseId);
    }
  }, [client, caseId, readAt, summary, session.userId]);

  /** Starts an intent, unless one is open or the read is not newer than the last transition: checked on the store, not on a render. */
  const start = (action: CaseIntent['action'], text: string | null) => {
    const now = activityOf(client, caseId);
    if (now.intent !== null || !isNewer(client, caseId, now.readBefore)) {
      return;
    }

    void send(
      client,
      { caseId, action, explanation: text, key: crypto.randomUUID(), state: 'sending' },
      onDenied,
    );
  };

  const retry = () => {
    const now = activityOf(client, caseId);
    if (
      now.intent !== null &&
      now.intent.state !== 'sending' &&
      isNewer(client, caseId, now.suspended)
    ) {
      // The reads are counted again when this answer arrives: nothing is offered from the read shown after the lost answer.
      void send(client, now.intent, onDenied);
    }
  };

  const confirmed =
    notice?.kind === 'assigned' ||
    notice?.kind === 'resolved' ||
    notice?.kind === 'applied' ||
    notice?.kind === 'reconciled';
  const message =
    notice === null ? null : notice.kind === 'other' ? (
      <ErrorState supportCode={notice.problem.supportCode} />
    ) : (
      <p
        aria-live={confirmed ? 'polite' : undefined}
        className="text-body"
        role={confirmed ? 'status' : 'alert'}
      >
        {t(($) => $.page.objectionCases.actions.notice[notice.kind])}
      </p>
    );

  if (summary.status === 'Resolved' && intent === null) {
    return message;
  }

  // An open intent of a case whose access another refusal put in doubt is not sent again until a newer read of it.
  const held = !isNewer(client, caseId, suspended);
  const waiting = intent !== null;
  // `readAt` changes with every read, so the panel draws again and asks.
  const stale = readAt >= 0 && !isNewer(client, caseId, readBefore);
  const locked = waiting || stale;
  const mine = summary.assignedTo !== null && summary.assignedTo.userId === session.userId;
  const takenByOther = summary.status === 'InProgress' && !mine;
  const shown = intent?.action === 'resolve' ? (intent.explanation ?? '') : explanation;
  const tooLong = shown.length > EXPLANATION_MAX_LENGTH;
  return (
    <section
      aria-labelledby={headingId}
      className="flex max-w-prose flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.objectionCases.actions.title)}
      </h2>
      {message}
      {intent !== null && intent.state !== 'sending' && (
        <div className="flex flex-col items-start gap-2" role="alert">
          <p className="text-body">
            {intent.state === 'running'
              ? t(($) => $.page.objectionCases.actions.running)
              : intent.action === 'resolve'
                ? t(($) => $.page.objectionCases.actions.uncertainResolve)
                : t(($) => $.page.objectionCases.actions.uncertain)}
          </p>
          {held && (
            <p className="text-note text-muted-foreground">
              {t(($) => $.page.objectionCases.actions.suspended)}
            </p>
          )}
          <Button disabled={held} onClick={retry} type="button" variant="outline">
            {t(($) => $.page.objectionCases.actions.retry)}
          </Button>
        </div>
      )}
      {stale && !waiting && (
        <p className="text-note text-muted-foreground">
          {t(($) => $.page.objectionCases.actions.reading)}
        </p>
      )}
      {mine ? (
        <p className="text-body">{t(($) => $.page.objectionCases.actions.mine)}</p>
      ) : (
        <div className="flex flex-col items-start gap-2">
          {takenByOther && (
            <p className="text-body">{t(($) => $.page.objectionCases.actions.takeOver)}</p>
          )}
          <Button
            aria-busy={intent?.action === 'assign' && intent.state === 'sending'}
            disabled={locked}
            onClick={() => {
              start('assign', null);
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
            if (activityOf(client, caseId).intent !== null) {
              return;
            }

            if (explanation.trim() === '') {
              setMissing(true);
              return;
            }

            if (explanation.length > EXPLANATION_MAX_LENGTH) {
              return;
            }

            start('resolve', explanation);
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
            id={explanationId}
            onChange={(event) => {
              setExplanation(event.target.value);
              keepDraft(client, caseId, event.target.value);
              setMissing(false);
            }}
            readOnly={locked}
            value={shown}
          />
          <p className="text-note tabular-nums text-muted-foreground" id={counterId}>
            {t(($) => $.page.objectionCases.actions.counter, {
              count: shown.length,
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
            <Button
              aria-busy={intent?.action === 'resolve' && intent.state === 'sending'}
              disabled={locked}
              type="submit"
              variant="outline"
            >
              {t(($) => $.page.objectionCases.actions.resolve)}
            </Button>
          </div>
        </form>
      )}
    </section>
  );
}
