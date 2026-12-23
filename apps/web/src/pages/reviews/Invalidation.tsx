import {
  punchReviewsRequestInvalidation,
  type ApiProblem,
  type CorrectionProposalResult,
  type PunchReviewItem,
} from '@jornada/api-client';
import { formatDate } from '@jornada/i18n';
import { ConfirmWithReasonDialog } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { readAgain } from './evidence';
import {
  CORRECTION_REASONS,
  REASON_MAX,
  REASON_MIN,
  invalidationFailure,
  keepsAttempt,
  readsAgainAfter,
  showsSupportCode,
  type InvalidationFailure,
} from './invalidation';

type Translate = ReturnType<typeof useTranslation>['t'];

/** What the last proposal answered, for the punch it was about. */
interface InvalidationOutcome {
  punchId: string;
  text: string;
  failure: InvalidationFailure | null;
  supportCode: string | null;
}

/** The reason of the last attempt, while it may go again as it was (`keepsAttempt`). */
interface KeptAttempt {
  punchId: string;
  reasonCode: string;
  reasonText: string;
}

/** The text of each failure of a proposal, about the punch named by its folio (09 §2.5). */
function failureText(t: Translate, failure: InvalidationFailure, item: PunchReviewItem): string {
  const values = { folio: item.punch.folio, name: item.employee.displayName };
  switch (failure) {
    case 'notUnderReview':
      return t(($) => $.page.punchReviews.invalidation.result.notUnderReview, values);
    case 'alreadyOpen':
      return t(($) => $.page.punchReviews.invalidation.result.alreadyOpen, values);
    case 'busy':
      return t(($) => $.page.punchReviews.invalidation.result.busy, values);
    case 'running':
      return t(($) => $.page.punchReviews.invalidation.result.running, values);
    case 'applied':
      return t(($) => $.page.punchReviews.invalidation.result.applied, values);
    case 'ownPunch':
      return t(($) => $.page.punchReviews.invalidation.result.ownPunch, values);
    case 'forbidden':
      return t(($) => $.page.punchReviews.invalidation.result.forbidden, values);
    case 'gone':
      return t(($) => $.page.punchReviews.invalidation.result.gone, values);
    case 'sequence':
      return t(($) => $.page.punchReviews.invalidation.result.sequence, values);
    case 'offline':
      return t(($) => $.page.punchReviews.invalidation.result.offline, values);
    case 'serverError':
      return t(($) => $.page.punchReviews.invalidation.result.serverError, values);
    case 'failed':
      return t(($) => $.page.punchReviews.invalidation.result.failed, values);
  }
}

/**
 * The result of a proposal made (RN-170): a proposal to the worker, never an invalidation. The punch stays under review and in the computation until
 * the worker accepts it, with the day by which they may answer (07 `responseDueAt`, in the zone of reference of the punch) when the API gives it.
 */
function proposedText(t: Translate, item: PunchReviewItem, proposal: CorrectionProposalResult) {
  const text = t(($) => $.page.punchReviews.invalidation.result.proposed, {
    folio: item.punch.folio,
    name: item.employee.displayName,
  });
  if (proposal.responseDueAt === null) {
    return text;
  }

  const due = t(($) => $.page.punchReviews.invalidation.result.due, {
    date: formatDate(proposal.responseDueAt, item.punch.local.referenceTimeZone),
  });
  return `${text} ${due}`;
}

/**
 * "Proponer invalidación" (07 `POST /punches/{punchId}/request-invalidation`, Correction.Propose; RN-170; BLK-F1-019 part 19f-2): the correction
 * `InvalidatePunch` proposed to the worker with a reason of the catalogue and its text. It is a proposal: the punch stays `UnderReview`, and counts,
 * until the worker accepts it, and nothing changes if they do not (D14). Once per key (07 §1.4): an attempt whose answer was lost (no connection, a 5xx:
 * `mayHaveArrived`), still running or refused because another change of the worker was being recorded keeps its key and its reason, so the dialog opens
 * again with them and the same body goes again; a lost answer is never said as "not proposed". After the answer the punch is read again when it may
 * have changed (`readsAgainAfter`), never waited for, and its row learns its state. Used by the page, which stays mounted while the panel comes and goes
 * with the inbox.
 */
export function useInvalidation(onStatus: (punchId: string, status: string) => void) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const keyFor = useIdempotencyKey();
  const [outcome, setOutcome] = useState<InvalidationOutcome | null>(null);
  const [kept, setKept] = useState<KeptAttempt | null>(null);
  const reread = (item: PunchReviewItem) => {
    void readAgain(queryClient, item).then((status) => {
      if (status !== undefined && status !== item.punch.status) {
        onStatus(item.punch.punchId, status);
      }
    });
  };
  const mutation = useMutation<
    CorrectionProposalResult,
    ApiProblem,
    { item: PunchReviewItem; reasonCode: string; reasonText: string }
  >({
    mutationFn: ({ item, reasonCode, reasonText }) => {
      const body = { reasonCode, reasonText };
      return punchReviewsRequestInvalidation(
        item.punch.punchId,
        body,
        withIdempotencyKey(keyFor({ punchId: item.punch.punchId, ...body })),
      );
    },
    onMutate: () => {
      setOutcome(null);
    },
    onSuccess: (proposal, { item }) => {
      keyFor.reset();
      setKept(null);
      setOutcome({
        punchId: item.punch.punchId,
        text: proposedText(t, item, proposal),
        failure: null,
        supportCode: null,
      });
      // Still under review, now with its open correction: its panel says so.
      reread(item);
    },
    onError: (error, { item, reasonCode, reasonText }) => {
      const failure = invalidationFailure(error);
      setOutcome({
        punchId: item.punch.punchId,
        text: failureText(t, failure, item),
        // A proposal already made whose answer was lost is not a failure: it is said as a result.
        failure: failure === 'applied' ? null : failure,
        supportCode: showsSupportCode(failure) ? error.supportCode : null,
      });
      if (keepsAttempt(failure)) {
        setKept({ punchId: item.punch.punchId, reasonCode, reasonText });
      } else {
        // Done, or refused for good: the next attempt is another operation.
        keyFor.reset();
        setKept(null);
      }

      if (readsAgainAfter(failure)) {
        reread(item);
      }
    },
  });
  const propose = async (item: PunchReviewItem, reasonCode: string, reasonText: string) => {
    try {
      await mutation.mutateAsync({ item, reasonCode, reasonText });
    } catch {
      // Said by its outcome.
    }
  };
  /** The reason of the last attempt on that punch, while it may go again as it was. */
  const keptFor = (punchId: string) =>
    kept?.punchId === punchId
      ? { text: kept.reasonText, catalogValue: kept.reasonCode }
      : undefined;
  return { mutation, outcome, propose, keptFor };
}

/** "Proponer invalidación" and the result of the last proposal (see `useInvalidation`). */
export type Invalidation = ReturnType<typeof useInvalidation>;

/**
 * The proposal of UX-071 ("abre la propuesta de corrección prellenada con motivo obligatorio"): the `ConfirmWithReasonDialog` of 09 §2.4 for the punch
 * it opened for, with the catalogue of reasons, the text (from 10 to 1,000 characters) and what happens said before anything is sent (RN-170: a
 * proposal to the worker, the punch stays under review and in the computation). It closes when the API answers, whatever it answers, and the focus goes
 * back to what opened it (09 §8.2); the result is said in the panel, where a screen reader hears it once the dialog closed.
 */
export function InvalidationDialog({
  item,
  openCorrection,
  onClose,
  invalidation,
}: {
  /** The punch the dialog is open for, or null while closed. */
  item: PunchReviewItem | null;
  /**
   * Whether its detail says it already has a correction without resolving (07 `PunchDetail.openCorrectionId`): a new proposal of its proposer or of HR
   * withdraws it and takes its place, anyone else's is refused (RN-160, RN-187), so the dialog says it before anything is sent.
   */
  openCorrection: boolean;
  onClose: () => void;
  invalidation: Invalidation;
}) {
  const { t } = useTranslation();
  const reasons = CORRECTION_REASONS.map((value) => ({
    value,
    label: t(($) => $.correction.reason[value]),
  }));
  return (
    <ConfirmWithReasonDialog
      confirmLabel={t(($) => $.page.punchReviews.invalidation.dialog.confirm)}
      initialReason={item === null ? undefined : invalidation.keptFor(item.punch.punchId)}
      maxChars={REASON_MAX}
      minChars={REASON_MIN}
      onConfirm={async (reasonText, reasonCode) => {
        if (item !== null && reasonCode !== undefined) {
          await invalidation.propose(item, reasonCode, reasonText);
        }
      }}
      onOpenChange={(open) => {
        if (!open) {
          onClose();
        }
      }}
      open={item !== null}
      reasonCatalog={reasons}
      title={
        item === null
          ? ''
          : t(($) => $.page.punchReviews.invalidation.dialog.title, { folio: item.punch.folio })
      }
      warningText={
        item === null
          ? undefined
          : [
              t(($) => $.page.punchReviews.invalidation.dialog.warning, {
                name: item.employee.displayName,
              }),
              ...(openCorrection
                ? [t(($) => $.page.punchReviews.invalidation.dialog.replaces)]
                : []),
            ].join(' ')
      }
    />
  );
}

/**
 * The result of the last proposal, whichever punch is open (J or K may have moved on before it arrived; 09 §2.5: it names the folio): a proposal made
 * (also one whose answer was lost after the API made it) in `role="status"`, anything else in `role="alert"` with the support code of an unexpected
 * failure.
 */
export function InvalidationResult({ invalidation }: { invalidation: Invalidation }) {
  const { t } = useTranslation();
  const outcome = invalidation.outcome;
  return (
    <>
      <p
        aria-label={t(($) => $.page.punchReviews.invalidation.result.label)}
        className="text-body"
        role="status"
      >
        {outcome?.failure === null ? outcome.text : ''}
      </p>
      {outcome?.failure != null && (
        <p className="text-status-danger" role="alert">
          {outcome.text}
          {outcome.supportCode !== null && (
            <span className="block text-note tabular-nums">
              {t(($) => $.state.error.supportCode, { code: outcome.supportCode })}
            </span>
          )}
        </p>
      )}
    </>
  );
}
