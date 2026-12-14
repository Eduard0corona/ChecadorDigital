import {
  getPunchesGetQueryKey,
  punchesGet,
  type ApiProblem,
  type PunchDetail,
  type PunchReviewItem,
} from '@jornada/api-client';
import type { QueryClient } from '@tanstack/react-query';
import type { useTranslation } from 'react-i18next';
import { mayHaveArrived } from '../../app/idempotency';
import { reasonTexts } from './punchReviews';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * The most punches a batch validates: 07 `POST /punch-reviews/validate-batch` takes 1 to 50 (`ValidatePunchBatchHandler.MaxItems`, 18c-3) and answers
 * 400 to more. The web never sends more: "Seleccionar todos" stops at 50, and once 50 are marked the other boxes wait for the next batch.
 */
export const BATCH_LIMIT = 50;

/**
 * Whether a punch has a signal of severity High (RN-143): UX-071 ("la validación masiva excluye señales de severidad alta salvo que se marquen una por
 * una") leaves it out of "Seleccionar todos", and only its own box puts it in the batch. Its highest severity says it; a signal High without it (a
 * signal whose code the person does not see, RN-143) counts too, so a doubt keeps the punch out of the bulk selection.
 */
export const isHighRisk = (item: PunchReviewItem) =>
  item.maxSeverity === 'High' || item.signals.some((signal) => signal.severity === 'High');

/** The state of a punch as far as the page knows it (its row says it). */
export type StatusOf = (item: PunchReviewItem) => string;

/** Whether a punch can go in a batch: only the ones still under review (RN-180, `UnderReview → Valid`), as far as the page knows. */
export const canBatch = (item: PunchReviewItem, statusOf: StatusOf) =>
  statusOf(item) === 'UnderReview';

/**
 * The batch: the punches marked that are still under review, in the order of the list. A punch validated meanwhile (here, or found settled by a read)
 * leaves it by itself; the same marks always give the same batch, so the same body (and the same `Idempotency-Key`, 07 §1.4) goes again on a retry.
 */
export function batchOf(
  items: readonly PunchReviewItem[],
  selected: ReadonlySet<string>,
  statusOf: StatusOf,
): PunchReviewItem[] {
  return items.filter((item) => selected.has(item.punch.punchId) && canBatch(item, statusOf));
}

/** The punches "Seleccionar todos" can mark: the ones under review that are not of risk High, in the order of the list. */
const bulkOf = (items: readonly PunchReviewItem[], statusOf: StatusOf) =>
  items.filter((item) => canBatch(item, statusOf) && !isHighRisk(item));

/**
 * "Seleccionar todos": the batch as it is (with the punches of risk High marked one by one) plus every other punch under review that is not of risk
 * High, in the order of the list, up to `BATCH_LIMIT`.
 */
export function selectAll(
  items: readonly PunchReviewItem[],
  selected: ReadonlySet<string>,
  statusOf: StatusOf,
): Set<string> {
  const next = new Set(batchOf(items, selected, statusOf).map((item) => item.punch.punchId));
  for (const item of bulkOf(items, statusOf)) {
    if (next.size >= BATCH_LIMIT) {
      break;
    }

    next.add(item.punch.punchId);
  }

  return next;
}

/**
 * The box "Seleccionar todos" (a checkbox with its mixed state): checked when every punch it can mark is in the batch, or the batch is full; mixed when
 * the batch has some and not those; disabled when there is nothing it could mark (every punch under review is of risk High, or none is left). Checked,
 * it empties the batch; otherwise it fills it (`selectAll`).
 */
export function selectAllState(
  items: readonly PunchReviewItem[],
  selected: ReadonlySet<string>,
  statusOf: StatusOf,
): { checked: boolean; mixed: boolean; disabled: boolean } {
  const batch = batchOf(items, selected, statusOf);
  const bulk = bulkOf(items, statusOf);
  const disabled = bulk.length === 0;
  const checked =
    !disabled &&
    batch.length > 0 &&
    (batch.length >= BATCH_LIMIT || bulk.every((item) => selected.has(item.punch.punchId)));
  return { checked, mixed: !disabled && batch.length > 0 && !checked, disabled };
}

/**
 * The reasons of the batch for its confirmation (UX-071: "confirmación que muestra el conteo y los motivos incluidos"): each reason in plain words as
 * the column "Motivo" says it, with how many punches of the batch have it, in the order they first appear (the list goes from the highest risk).
 */
export function includedReasons(
  t: Translate,
  batch: readonly PunchReviewItem[],
): { text: string; count: number }[] {
  const counts = new Map<string, number>();
  for (const item of batch) {
    for (const text of new Set(reasonTexts(t, item))) {
      counts.set(text, (counts.get(text) ?? 0) + 1);
    }
  }

  return [...counts].map(([text, count]) => ({ text, count }));
}

/** Why the API did not validate one punch of the batch (07 `PunchValidationOutcome.outcome`). */
export type ItemFailure = 'ownPunch' | 'notUnderReview' | 'busy' | 'failed';

/** The outcome that validated a punch. */
export const VALIDATED = 'Validated';

/**
 * The failure of one punch of the batch by its outcome, or null when it was validated: `ConflictOfInterest` (a punch of the reviewer, RN-170),
 * `InvalidStateTransition` (no longer under review, RN-180), `PunchBusy` (another change of its worker was being recorded: send it again), and anything
 * else this web does not know yet is "no se validó", never a code.
 */
export function itemFailureOf(outcome: string | undefined): ItemFailure | null {
  switch (outcome) {
    case VALIDATED:
      return null;
    case 'ConflictOfInterest':
      return 'ownPunch';
    case 'InvalidStateTransition':
      return 'notUnderReview';
    case 'PunchBusy':
      return 'busy';
    default:
      return 'failed';
  }
}

/** Why a batch got no results (07 `POST /punch-reviews/validate-batch` answered something else than 200). */
export type BatchFailure =
  'offline' | 'serverError' | 'running' | 'applied' | 'gone' | 'forbidden' | 'invalid' | 'failed';

/**
 * The failure of a batch by the answer of the API. No answer or a 5xx: it may have been validated (`mayHaveArrived`), so it is never said as "not
 * validated". A 409 with `Retry-After`: the first request of the key is still running; without it, the batch already happened and its answer was lost
 * (07 §1.4). 404: some punch does not exist or is out of reach, and none was validated (18c-3, SEC-003). 403: no permission. 400: a batch the API does
 * not take (the web keeps it from 1 to 50 punches, each once). Anything else, with its support code.
 */
export function batchFailure(error: ApiProblem): BatchFailure {
  if (error.isNetworkError) {
    return 'offline';
  }

  if (mayHaveArrived(error)) {
    return 'serverError';
  }

  switch (error.status) {
    case 409:
      return error.retryAfter !== null ? 'running' : 'applied';
    case 404:
      return 'gone';
    case 403:
      return 'forbidden';
    case 400:
      return 'invalid';
    default:
      return 'failed';
  }
}

/**
 * Whether the same batch may go again with its key: its answer was lost or it is still running. Any other answer is final (07 §1.4: the API keeps the
 * answer of a key, and repeats it for 24 h), so the next batch is another operation with a new key.
 */
export const keepsKey = (failure: BatchFailure) =>
  failure === 'offline' || failure === 'serverError' || failure === 'running';

/** Whether the punches of a batch are read again: it may have been validated (its answer lost), or it was (409 without `Retry-After`). */
export const readsAgain = (failure: BatchFailure) =>
  failure === 'offline' || failure === 'serverError' || failure === 'applied';

/** How many details a batch reads again at once, so 50 punches never go out as 50 requests together. */
const READS_AT_ONCE = 5;

/**
 * Reads again the detail of each punch (07 `GET /punches/{punchId}`, Punch.View) after a batch whose answer was lost or said a punch was no longer
 * under review, and tells the page the state each one has now when it is not the one the list gave (its row says it, and it leaves the batch). A read
 * that fails leaves the row as it was: opening the punch reads it again. Only for whoever reads the punches of others; the API decides anyway.
 */
export async function readStatuses(
  queryClient: QueryClient,
  items: readonly PunchReviewItem[],
  onStatus: (punchId: string, status: string) => void,
) {
  const queue = [...items];
  const next = async (): Promise<void> => {
    const item = queue.shift();
    if (item === undefined) {
      return;
    }

    const punchId = item.punch.punchId;
    try {
      const detail = await queryClient.query<PunchDetail, ApiProblem>({
        queryKey: getPunchesGetQueryKey(punchId),
        queryFn: ({ signal }) => punchesGet(punchId, { signal }),
        staleTime: 0,
      });
      if (detail.status !== item.punch.status) {
        onStatus(punchId, detail.status);
      }
    } catch {
      // The row keeps what it said; the person sees it and may open it.
    }

    await next();
  };
  await Promise.all(Array.from({ length: Math.min(READS_AT_ONCE, queue.length) }, next));
}
