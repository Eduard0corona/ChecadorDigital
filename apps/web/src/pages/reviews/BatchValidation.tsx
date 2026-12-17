import {
  punchReviewsValidateBatch,
  type ApiProblem,
  type PunchReviewItem,
  type PunchValidationBatchResult,
} from '@jornada/api-client';
import { Button, ConfirmDialog, FormField, cn, controlClasses } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { OctagonAlert } from 'lucide-react';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import {
  BATCH_LIMIT,
  batchFailure,
  batchOf,
  includedReasons,
  isHighRisk,
  itemFailureOf,
  keepsKey,
  readStatuses,
  readsAgain,
  selectAll,
  selectAllState,
  type BatchFailure,
  type ItemFailure,
  type StatusOf,
} from './batch';
import { readAgain } from './evidence';
import { whenText } from './punchReviews';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The longest comment of a batch (07 `PunchValidationBatchRequest.comment`, as the single validation: up to 1,000 characters). */
const COMMENT_LIMIT = 1000;

/**
 * What the last batch answered, for the punches it was about, and whether their states were read again (`readsDetail`: only for whoever reads the
 * punches of others), so no text says "te mostramos su estado" when nothing was read.
 */
export type BatchOutcome =
  | {
      kind: 'results';
      total: number;
      validated: number;
      failures: { item: PunchReviewItem; failure: ItemFailure }[];
      readsDetail: boolean;
    }
  | {
      kind: 'failure';
      failure: BatchFailure;
      count: number;
      supportCode: string | null;
      readsDetail: boolean;
    };

/**
 * "Validar seleccionados" (07 `POST /punch-reviews/validate-batch`, PunchReview.Resolve; RN-206: "permitidas en … validación de marcajes en
 * revisión"): each punch of the batch is validated as by "Validar" (RN-170: a change of state, not a correction), and one that cannot be does not stop
 * the others. One `Idempotency-Key` per batch (07 §1.4): the same punches and comment sent again after a lost answer keep it, and any final answer
 * drops it. A lost answer (no connection, a 5xx) may hide a batch the API did validate, so it is never said as "not validated": the punches are read
 * again and their rows say what the API holds. After the results, only the punches worth sending again (`PunchBusy`) stay marked. A batch already
 * applied whose answer was lost (409 without `Retry-After`) is read again too; for a role that cannot read the punches (no Punch.View) its marks go
 * instead, and the text asks to apply the filters again (MINOR 4908542219 of #388). Used by the page, which owns the marks.
 */
export function useBatchValidation({
  onStatus,
  onKeep,
  readsDetail,
}: {
  /** A state of a punch learnt here: its row says it, and it leaves the batch. */
  onStatus: (punchId: string, status: string) => void;
  /** The marks after a batch with results. */
  onKeep: (keep: ReadonlySet<string>) => void;
  /** Whether the person reads the punches of others (Punch.View), so the punches can be read again. */
  readsDetail: boolean;
}) {
  const queryClient = useQueryClient();
  const keyFor = useIdempotencyKey();
  const [outcome, setOutcome] = useState<BatchOutcome | null>(null);
  const [comment, setComment] = useState('');
  const mutation = useMutation<
    PunchValidationBatchResult,
    ApiProblem,
    { items: readonly PunchReviewItem[]; comment: string | null }
  >({
    mutationFn: ({ items, comment: text }) => {
      const body = { punchIds: items.map((item) => item.punch.punchId), comment: text };
      return punchReviewsValidateBatch(body, withIdempotencyKey(keyFor(body)));
    },
    onMutate: () => {
      setOutcome(null);
    },
    onSuccess: ({ results }, { items }) => {
      keyFor.reset();
      setComment('');
      const byId = new Map(results.map((result) => [result.punchId, result]));
      const failures: { item: PunchReviewItem; failure: ItemFailure }[] = [];
      const keep = new Set<string>();
      const settled: PunchReviewItem[] = [];
      for (const item of items) {
        const result = byId.get(item.punch.punchId);
        const failure = itemFailureOf(result?.outcome);
        if (failure === null) {
          onStatus(item.punch.punchId, result?.decision?.status ?? 'Valid');
          // Its detail and history, when this page read them, say it too (never waited for).
          void readAgain(queryClient, item);
          continue;
        }

        failures.push({ item, failure });
        if (failure === 'busy') {
          keep.add(item.punch.punchId);
        } else if (failure === 'notUnderReview') {
          settled.push(item);
        }
      }

      onKeep(keep);
      setOutcome({
        kind: 'results',
        total: items.length,
        validated: items.length - failures.length,
        failures,
        readsDetail,
      });
      if (readsDetail && settled.length > 0) {
        void readStatuses(queryClient, settled, onStatus);
      }
    },
    onError: (error, { items }) => {
      const failure = batchFailure(error);
      if (!keepsKey(failure)) {
        keyFor.reset();
      }

      if (failure === 'applied') {
        setComment('');
        if (!readsDetail) {
          // Done, and nothing can tell which of them were validated: their rows would stay marked "En revisión" with nothing to send again.
          onKeep(new Set());
        }
      }

      setOutcome({
        kind: 'failure',
        failure,
        count: items.length,
        supportCode:
          failure === 'serverError' || failure === 'invalid' || failure === 'failed'
            ? error.supportCode
            : null,
        readsDetail,
      });
      if (readsDetail && readsAgain(failure)) {
        void readStatuses(queryClient, items, onStatus);
      }
    },
  });
  const send = async (items: readonly PunchReviewItem[]) => {
    const trimmed = comment.trim();
    try {
      await mutation.mutateAsync({ items, comment: trimmed === '' ? null : trimmed });
    } catch {
      // Said by its outcome.
    }
  };
  return { mutation, outcome, comment, setComment, send };
}

/** "Validar seleccionados" and the result of the last batch (see `useBatchValidation`). */
export type BatchValidation = ReturnType<typeof useBatchValidation>;

/** The marks of the rows of the inbox, for whoever validates (PunchReview.Resolve). */
export interface Selection {
  /** The punches marked (a punch no longer under review stays out of the batch by itself, `batchOf`). */
  selected: ReadonlySet<string>;
  onChange: (selected: ReadonlySet<string>) => void;
  statusOf: StatusOf;
  /** The id of the help of the batch, which describes the boxes of the punches of risk High. */
  helpId: string;
  /** The id of the note that says the batch is full, which describes the boxes that wait for the next batch. */
  limitId: string;
}

/**
 * The box "Seleccionar todos" in the header of the column of the boxes: checked, mixed or not (a native checkbox with `indeterminate`, which a screen
 * reader says as "mixed"). It never marks a punch of risk High (UX-071), and stops at 50 (`BATCH_LIMIT`).
 */
export function SelectAllBox({
  items,
  selection,
}: {
  items: readonly PunchReviewItem[];
  selection: Selection;
}) {
  const { t } = useTranslation();
  const box = useRef<HTMLInputElement>(null);
  const { selected, onChange, statusOf, helpId } = selection;
  const state = selectAllState(items, selected, statusOf);
  useEffect(() => {
    if (box.current !== null) {
      box.current.indeterminate = state.mixed;
    }
  }, [state.mixed]);

  return (
    <input
      aria-describedby={helpId}
      aria-label={t(($) => $.page.punchReviews.batch.selectAll)}
      checked={state.checked}
      className="size-6"
      disabled={state.disabled}
      onChange={() => {
        onChange(state.checked ? new Set() : selectAll(items, selected, statusOf));
      }}
      ref={box}
      type="checkbox"
    />
  );
}

/**
 * The box of a row: only for a punch still under review. A punch of risk High says that "Seleccionar todos" leaves it out, and only this box puts it in
 * the batch (UX-071); once the batch is full, the boxes not marked wait for the next one and say why.
 */
export function RowBox({
  item,
  selection,
  full,
}: {
  item: PunchReviewItem;
  selection: Selection;
  /** Whether the batch already has `BATCH_LIMIT` punches. */
  full: boolean;
}) {
  const { t } = useTranslation();
  const highRiskId = useId();
  const { selected, onChange, helpId, limitId } = selection;
  const id = item.punch.punchId;
  const checked = selected.has(id);
  const waits = full && !checked;
  const describedBy = [isHighRisk(item) ? highRiskId : null, waits ? limitId : helpId]
    .filter((part) => part !== null)
    .join(' ');
  return (
    <>
      <input
        aria-describedby={describedBy}
        aria-label={t(($) => $.page.punchReviews.batch.select, {
          name: item.employee.displayName,
          when: whenText(t, item.punch),
        })}
        checked={checked}
        className="size-6"
        disabled={waits}
        onChange={() => {
          const next = new Set(selected);
          if (checked) {
            next.delete(id);
          } else {
            next.add(id);
          }

          onChange(next);
        }}
        type="checkbox"
      />
      {isHighRisk(item) && (
        <span className="sr-only" id={highRiskId}>
          {t(($) => $.page.punchReviews.batch.highRisk)}
        </span>
      )}
    </>
  );
}

/** The text of each failure of a punch of the batch, by its folio (09 §2.5); its state is said only when it was read again (`readsDetail`). */
function itemText(
  t: Translate,
  item: PunchReviewItem,
  failure: ItemFailure,
  readsDetail: boolean,
): string {
  const values = { folio: item.punch.folio, name: item.employee.displayName };
  switch (failure) {
    case 'ownPunch':
      return t(($) => $.page.punchReviews.batch.result.item.ownPunch, values);
    case 'notUnderReview':
      return readsDetail
        ? t(($) => $.page.punchReviews.batch.result.item.notUnderReview, values)
        : t(($) => $.page.punchReviews.batch.result.item.notUnderReviewUnread, values);
    case 'busy':
      return t(($) => $.page.punchReviews.batch.result.item.busy, values);
    case 'failed':
      return t(($) => $.page.punchReviews.batch.result.item.failed, values);
  }
}

/** The text of a batch that got no results; the states are said only when they were read again (`readsDetail`). */
function failureText(
  t: Translate,
  failure: BatchFailure,
  count: number,
  readsDetail: boolean,
): string {
  switch (failure) {
    case 'offline':
      return t(($) => $.page.punchReviews.batch.result.offline, { count });
    case 'serverError':
      return t(($) => $.page.punchReviews.batch.result.serverError, { count });
    case 'running':
      return t(($) => $.page.punchReviews.batch.result.running);
    case 'applied':
      return readsDetail
        ? t(($) => $.page.punchReviews.batch.result.applied)
        : t(($) => $.page.punchReviews.batch.result.appliedUnread);
    case 'gone':
      return t(($) => $.page.punchReviews.batch.result.gone);
    case 'forbidden':
      return t(($) => $.page.punchReviews.batch.result.forbidden);
    case 'invalid':
      return t(($) => $.page.punchReviews.batch.result.invalid);
    case 'failed':
      return t(($) => $.page.punchReviews.batch.result.failed);
  }
}

/** How many punches of the batch were validated, said in `role="status"`. */
function summaryText(t: Translate, outcome: BatchOutcome & { kind: 'results' }): string {
  const { total, validated } = outcome;
  if (validated === total) {
    return t(($) => $.page.punchReviews.batch.result.validated, { count: total });
  }

  return validated === 0
    ? t(($) => $.page.punchReviews.batch.result.none, { count: total })
    : t(($) => $.page.punchReviews.batch.result.partial, { count: validated, total });
}

/**
 * The batch over the list (UX-071: selección múltiple → "Validar seleccionados (12)" con confirmación que muestra el conteo y los motivos incluidos):
 * how to mark, the button with the count, the note when the batch is full, the confirmation, and the result of the last batch. The result is said once
 * the confirmation closed (the page behind a modal dialog is inert, and a screen reader would not hear it): how many were validated in
 * `role="status"`, and each punch that was not, by its folio, in `role="alert"` (09 §2.5). The button stays focusable with nothing marked
 * (`aria-disabled`), so the focus goes back to it when the confirmation closes (09 §8.2).
 */
export function BatchBar({
  items,
  selection,
  batch,
}: {
  items: readonly PunchReviewItem[];
  selection: Selection;
  batch: BatchValidation;
}) {
  const { t } = useTranslation();
  const commentId = useId();
  const reasonsId = useId();
  // The batch shown in the confirmation, kept as it was when it opened: the answer changes the rows before the dialog closes.
  const [shown, setShown] = useState<readonly PunchReviewItem[] | null>(null);
  // While the confirmation is open the result waits, and it is said once the dialog closed.
  const [quiet, setQuiet] = useState(false);
  const { selected, statusOf, helpId, limitId } = selection;
  const current = batchOf(items, selected, statusOf);
  const count = current.length;
  const outcome = quiet ? null : batch.outcome;
  const reasons = shown === null ? [] : includedReasons(t, shown);
  const high = shown?.filter(isHighRisk).length ?? 0;

  return (
    <div className="flex flex-col gap-3 rounded-card border border-border p-3">
      <p className="text-note text-muted-foreground" id={helpId}>
        {t(($) => $.page.punchReviews.batch.help)}
      </p>
      <div className="flex flex-wrap items-center gap-3">
        <Button
          aria-describedby={count >= BATCH_LIMIT ? `${helpId} ${limitId}` : helpId}
          aria-disabled={count === 0 ? true : undefined}
          className="aria-disabled:cursor-not-allowed aria-disabled:opacity-50"
          onClick={() => {
            if (count > 0) {
              setShown(current);
            }
          }}
          type="button"
        >
          {t(($) => $.page.punchReviews.batch.validate, { count })}
        </Button>
        {count >= BATCH_LIMIT && (
          <p className="text-note font-medium" id={limitId}>
            {t(($) => $.page.punchReviews.batch.limit)}
          </p>
        )}
      </div>
      <p
        aria-label={t(($) => $.page.punchReviews.batch.result.label)}
        className="text-body"
        role="status"
      >
        {outcome?.kind === 'results' ? summaryText(t, outcome) : ''}
      </p>
      {outcome?.kind === 'results' && outcome.failures.length > 0 && (
        <div className="text-status-danger" role="alert">
          <p>
            {t(($) => $.page.punchReviews.batch.result.failures, {
              count: outcome.failures.length,
            })}
          </p>
          <ul className="mt-1 flex list-disc flex-col gap-1 pl-6">
            {outcome.failures.map(({ item, failure }) => (
              <li key={item.punch.punchId}>{itemText(t, item, failure, outcome.readsDetail)}</li>
            ))}
          </ul>
        </div>
      )}
      {outcome?.kind === 'failure' && (
        <p className="text-status-danger" role="alert">
          {failureText(t, outcome.failure, outcome.count, outcome.readsDetail)}
          {outcome.supportCode !== null && (
            <span className="block text-note tabular-nums">
              {t(($) => $.state.error.supportCode, { code: outcome.supportCode })}
            </span>
          )}
        </p>
      )}
      <ConfirmDialog
        confirmLabel={t(($) => $.page.punchReviews.batch.dialog.confirm, {
          count: shown?.length ?? 0,
        })}
        description={t(($) => $.page.punchReviews.batch.dialog.body)}
        onClosed={() => {
          setQuiet(false);
        }}
        onConfirm={async () => {
          if (shown !== null) {
            setQuiet(true);
            await batch.send(shown);
          }
        }}
        onOpenChange={(open) => {
          if (!open) {
            setShown(null);
          }
        }}
        open={shown !== null}
        title={t(($) => $.page.punchReviews.batch.dialog.title, { count: shown?.length ?? 0 })}
      >
        <section aria-labelledby={reasonsId} className="flex flex-col gap-1">
          <h3 className="text-label font-semibold" id={reasonsId}>
            {t(($) => $.page.punchReviews.batch.dialog.reasons)}
          </h3>
          <ul className="flex list-disc flex-col gap-1 pl-6">
            {reasons.map((reason) => (
              <li key={reason.text}>
                {t(($) => $.page.punchReviews.batch.dialog.reason, {
                  reason: reason.text,
                  count: reason.count,
                })}
              </li>
            ))}
          </ul>
        </section>
        {high > 0 && (
          <p className="flex items-start gap-2 font-medium">
            <OctagonAlert aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
            {t(($) => $.page.punchReviews.batch.dialog.highRisk, { count: high })}
          </p>
        )}
        <FormField
          description={t(($) => $.page.punchReviews.batch.dialog.commentHelp)}
          id={commentId}
          label={t(($) => $.page.punchReviews.batch.dialog.comment)}
        >
          {(control) => (
            <textarea
              {...control}
              className={cn(controlClasses, 'min-h-20 py-2')}
              maxLength={COMMENT_LIMIT}
              onChange={(event) => {
                batch.setComment(event.target.value);
              }}
              value={batch.comment}
            />
          )}
        </FormField>
      </ConfirmDialog>
    </div>
  );
}
