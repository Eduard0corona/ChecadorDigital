import {
  exportsCancel,
  getExportsGetQueryKey,
  getExportsListQueryKey,
  type ApiProblem,
  type ExportSummary,
  type ExportView,
} from '@jornada/api-client';
import { Button, ErrorState } from '@jornada/ui-web';
import { useMutation, useQueryClient, type QueryClient } from '@tanstack/react-query';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { dayAndTime } from './exports';

/** What the API answered to a cancellation that the panel shows in its place. */
type Failure =
  | { kind: 'conflict' | 'notFound' | 'offline' | 'running' | 'applied' }
  | { kind: 'other'; problem: ApiProblem };

/** Reads the list and the export again: after a cancellation, or after a refusal that says the export changed meanwhile. */
export function readExportsAgain(queryClient: QueryClient, exportId: string) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: getExportsListQueryKey() }),
    queryClient.invalidateQueries({ queryKey: getExportsGetQueryKey(exportId) }),
  ]);
}

/**
 * The confirmation of a cancellation (07: `POST /exports/{exportId}/cancel` with its `Idempotency-Key`; only the requester, only while the export waits
 * in the queue). The panel takes the focus when it opens, so a keyboard or a screen reader lands on the question (09 §8.2). Asking again after an
 * answer that was lost keeps the key, so the API repeats its first answer instead of cancelling twice. A worker may take the export meanwhile (409
 * `InvalidStateTransition`), and anybody but its requester gets a 404: the panel says so, and the export is read again. The same key may also get the
 * 409 `Conflict` of `IdempotencyKeyMiddleware` (07 §1.4): with `Retry-After` the first cancellation is still running, so asking again is fine; without
 * it that cancellation already happened and its answer was lost, so asking again would get the same 409 forever: the panel says it may be cancelled
 * already and reads the export again, so its state shows the truth.
 */
export function CancelExport({
  summary,
  onKeep,
  onCancelled,
}: {
  summary: ExportSummary;
  /** The person keeps the export, or closes the panel after a refusal. */
  onKeep: () => void;
  /** The API cancelled it: the panel closes and the page says so. */
  onCancelled: (view: ExportView) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
  }, []);

  const keyFor = useIdempotencyKey();
  const cancel = useMutation<ExportView, ApiProblem, string>({
    mutationFn: (exportId) =>
      exportsCancel(exportId, withIdempotencyKey(keyFor({ cancel: exportId }))),
    onSuccess: async (view) => {
      await readExportsAgain(queryClient, view.summary.exportId);
      onCancelled(view);
    },
    onError: async (error) => {
      if (error.isNetworkError) {
        // The same export keeps its key: asking again cannot cancel it twice (07 §1.4).
        setFailure({ kind: 'offline' });
        return;
      }

      if (error.status === 409 && error.code === 'Conflict' && error.retryAfter !== null) {
        // The first cancellation of this key is still running: asking again with the same key is safe (07 §1.4).
        setFailure({ kind: 'running' });
        return;
      }

      const settledBy =
        error.status === 404
          ? 'notFound'
          : error.status !== 409
            ? null
            : error.code === 'InvalidStateTransition'
              ? 'conflict'
              : error.code === 'Conflict'
                ? 'applied'
                : null;
      if (settledBy !== null) {
        setFailure({ kind: settledBy });
        await readExportsAgain(queryClient, summary.exportId);
        return;
      }

      setFailure({ kind: 'other', problem: error });
    },
  });

  const settled =
    failure?.kind === 'conflict' || failure?.kind === 'notFound' || failure?.kind === 'applied';
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {t(($) => $.page.downloads.cancel.title, dayAndTime(summary.requestedAt))}
      </h2>
      <p className="max-w-prose">{t(($) => $.page.downloads.cancel.body)}</p>
      {failure?.kind === 'conflict' && (
        <p role="alert">{t(($) => $.page.downloads.cancel.conflict)}</p>
      )}
      {failure?.kind === 'notFound' && (
        <p role="alert">{t(($) => $.page.downloads.cancel.notFound)}</p>
      )}
      {failure?.kind === 'offline' && (
        <p role="alert">{t(($) => $.page.downloads.cancel.offline)}</p>
      )}
      {failure?.kind === 'running' && (
        <p role="alert">{t(($) => $.page.downloads.cancel.running)}</p>
      )}
      {failure?.kind === 'applied' && (
        <p role="alert">{t(($) => $.page.downloads.cancel.applied)}</p>
      )}
      {failure?.kind === 'other' && <ErrorState supportCode={failure.problem.supportCode} />}
      <div className="flex flex-wrap gap-2">
        {!settled && (
          <Button
            aria-busy={cancel.isPending}
            disabled={cancel.isPending}
            onClick={() => {
              setFailure(null);
              cancel.mutate(summary.exportId);
            }}
            type="button"
            variant="destructive"
          >
            {t(($) => $.page.downloads.cancel.confirm)}
          </Button>
        )}
        <Button disabled={cancel.isPending} onClick={onKeep} type="button" variant="outline">
          {settled
            ? t(($) => $.page.downloads.cancel.close)
            : t(($) => $.page.downloads.cancel.keep)}
        </Button>
      </div>
    </section>
  );
}
