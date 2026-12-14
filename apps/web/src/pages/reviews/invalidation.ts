import type { ApiProblem } from '@jornada/api-client';

/**
 * The reasons of a correction (07 `PunchInvalidationRequest.reasonCode`, as in `POST /corrections`): the catalogue of `ProposeCorrectionValidator`
 * (BLK-F1-019 part 19c-2: the one of UX-022), in its order. The API answers 400 to any other value.
 */
export const CORRECTION_REASONS = [
  'ForgotToPunch',
  'NoSignal',
  'AppFailure',
  'KioskFailure',
  'Other',
] as const;

export type CorrectionReason = (typeof CORRECTION_REASONS)[number];

/** The longest text of the reason (07 `reasonText`: up to 1,000 characters, `PunchNoteKinds.TextMaxLength`). */
export const REASON_MAX = 1000;

/**
 * The shortest text of the reason the dialog takes. SUPUESTO: 10 characters, as the comment of a worker who does not accept a correction (09 UX-023:
 * "comentario obligatorio (mín. 10 caracteres)"); the API asks only for a text that is not blank. The worker reads it with the proposal (RF-COR-003).
 */
export const REASON_MIN = 10;

/** Why "Proponer invalidación" did not end with a proposal (07 `POST /punches/{punchId}/request-invalidation`), from the answer of the API. */
export type InvalidationFailure =
  | 'notUnderReview'
  | 'alreadyOpen'
  | 'busy'
  | 'running'
  | 'applied'
  | 'ownPunch'
  | 'forbidden'
  | 'gone'
  | 'sequence'
  | 'offline'
  | 'serverError'
  | 'failed';

/**
 * The failure of a proposal by the answer of the API (BLK-F1-019 part 19f-2, `ProposeCorrectionHandler`):
 *
 * - no connection or a 5xx: the API may have made it before its answer was lost (07 §1.4, `mayHaveArrived`), so neither is ever said as "not proposed";
 * - 409 with `Retry-After`: the first request of the same key is still running; 409 `InvalidStateTransition`: the punch is no longer under review;
 *   `CorrectionAlreadyOpen`: it has a correction the person cannot replace (RN-160); `PunchBusy`: another change of its worker was being recorded; any
 *   other 409 (the `Conflict` of `IdempotencyKeyMiddleware` without `Retry-After`): the proposal of that key was already made and its answer lost;
 * - 403 `ConflictOfInterest`: the punch of the person themselves (RN-170, RN-201); any other 403, no permission;
 * - 404: the punch does not exist or is out of the reach of `Correction.Propose` (a manager whose company policy does not let them propose, RN-161);
 * - 422 `CorrectionInvalidSequence`: without it, the workday would be out of sequence (RN-022);
 * - anything else (a 400, another 422), with its support code.
 */
export function invalidationFailure(error: ApiProblem): InvalidationFailure {
  if (error.isNetworkError) {
    return 'offline';
  }

  if (error.status >= 500) {
    return 'serverError';
  }

  switch (error.status) {
    case 409:
      if (error.retryAfter !== null) {
        return 'running';
      }

      switch (error.code) {
        case 'InvalidStateTransition':
          return 'notUnderReview';
        case 'CorrectionAlreadyOpen':
          return 'alreadyOpen';
        case 'PunchBusy':
          return 'busy';
        default:
          return 'applied';
      }

    case 403:
      return error.code === 'ConflictOfInterest' ? 'ownPunch' : 'forbidden';
    case 404:
      return 'gone';
    case 422:
      return error.code === 'CorrectionInvalidSequence' ? 'sequence' : 'failed';
    default:
      return 'failed';
  }
}

/**
 * Whether the same attempt (the same punch, reason and text) goes again with its `Idempotency-Key`, and the dialog opens again with that reason: its
 * answer was lost, it is still running, or the API recorded nothing and asks to try again (`PunchBusy`; the API forgets the key of a 4xx that committed
 * nothing). Any other answer is final, and the next attempt is another operation with a new key.
 */
export const keepsAttempt = (failure: InvalidationFailure) =>
  failure === 'offline' || failure === 'serverError' || failure === 'running' || failure === 'busy';

/**
 * Whether the punch is read again after the answer, so its row and its panel say where it is now: it may have been proposed (lost answer), it was
 * (applied), it is no longer under review, it is gone, or it has an open correction.
 */
export const readsAgainAfter = (failure: InvalidationFailure) =>
  failure === 'offline' ||
  failure === 'serverError' ||
  failure === 'applied' ||
  failure === 'notUnderReview' ||
  failure === 'gone' ||
  failure === 'alreadyOpen';

/** Whether the failure is said with the support code of its answer: the ones nobody expects. */
export const showsSupportCode = (failure: InvalidationFailure) =>
  failure === 'serverError' || failure === 'failed';
