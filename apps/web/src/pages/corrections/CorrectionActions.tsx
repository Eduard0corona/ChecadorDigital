import {
  correctionsResolve,
  correctionsWithdraw,
  getCorrectionsGetQueryKey,
  type ApiProblem,
  type CorrectionAnswer,
  type CorrectionDetail,
  type CorrectionResolution,
} from '@jornada/api-client';
import { Button, ConfirmDialog, ConfirmWithReasonDialog } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  DRAFT_TTL_MINUTES,
  discardDraft,
  readDraft,
  saveDraft,
  type DraftFields,
} from '../../app/drafts';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useRecentAuthentication, useSession } from '../../app/session';
import { ReauthNotice } from '../network/ReauthNotice';
import {
  CORRECTIONS_ROOT,
  EVIDENCE_MAX,
  EVIDENCE_MIN,
  JUSTIFICATION_MAX,
  JUSTIFICATION_MIN,
  actionFailure,
  actionsFor,
  keepsAttempt,
  proposalOf,
  proposalPath,
  proposedText,
  proposesAgain,
  showsSupportCode,
  type ActionFailure,
} from './corrections';

type Translate = ReturnType<typeof useTranslation>['t'];

/** What the last action answered: a result (`failure` null) or why it was not done. */
interface Outcome {
  text: string;
  failure: ActionFailure | null;
  supportCode: string | null;
}

/** The texts of the last resolution, while the same body may go again with its key (`keepsAttempt`) or after signing in again. */
interface KeptResolution {
  justification: string;
  evidence: string;
}

/** The name of the draft of "Aplicar sin acuerdo" of a correction (`app/drafts.ts`): its id, never a name. */
const resolveDraftName = (correctionId: string) => `correction.resolve:${correctionId}`;

/** "Aplicar sin acuerdo" as a draft kept it, or null: its two texts within their limits; "Entiendo las consecuencias" is never kept. */
function resolutionOf(fields: DraftFields | null): KeptResolution | null {
  const justification = fields?.justification;
  const evidence = fields?.evidence;
  return justification === undefined || evidence === undefined
    ? null
    : {
        justification: justification.slice(0, JUSTIFICATION_MAX),
        evidence: evidence.slice(0, EVIDENCE_MAX),
      };
}

/** The text of each failure, about the correction named by its worker and workday (09 §2.5). */
function failureText(t: Translate, failure: ActionFailure): string {
  return t(($) => $.page.corrections.actions.failure[failure]);
}

/**
 * The actions of HR on a correction that the worker rejected or did not answer (09 UX-072; RN-164, RN-187), one at a time and never in batch: "Retirar"
 * (the punch and its value in force do not change), "Nueva propuesta" (a link to the sheet of UX-055, `proposesAgain`, BLK-F1-022 part 22d) and
 * "Aplicar sin acuerdo" (the correction applied in dispute, with a justification of 30 characters or more, its evidence described in words and "Entiendo
 * las consecuencias", after a recent authentication: 07 §2.2). Each goes once per key (07 §1.4):
 * an answer that was lost, a request still running or a worker whose record was busy keeps the key and what was written, so it goes again as it was;
 * any other answer is final, and the correction and its lists are read again, except a 401: it says how to sign in again (to confirm the identity, or
 * because the session ended, 09 §2.5) and keeps the key and the texts, also for the way to the sign-in and back (`app/drafts.ts`), so "Aplicar sin
 * acuerdo" opens with them, still unsent and with its box unticked, once the person returns. The dialog closes when the API answers, whatever it answers, and the result
 * is said here (`role="status"`, or `role="alert"` for a failure), where a screen reader hears it once the focus is back on the button. Only for whoever the
 * API lets (`actionsFor`); the API decides anyway.
 */
export function CorrectionActionsPanel({
  correction,
  folio,
  name,
}: {
  correction: CorrectionDetail;
  folio: string | null;
  name: string | null;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const session = useSession();
  const recent = useRecentAuthentication();
  const actions = actionsFor(correction, new Set(session.permissionsOverOthers));
  const again = proposesAgain(correction, new Set(session.permissionsOverOthers));
  const resolveKey = useIdempotencyKey();
  const withdrawKey = useIdempotencyKey();
  const id = correction.correctionId;
  const scope = { tenantId: session.tenantId, userId: session.userId };
  const draftName = resolveDraftName(id);
  // What the person wrote to apply it without agreement before signing in again: read once, then out of the browser at once.
  const [restored] = useState(() => resolutionOf(readDraft(scope, draftName)));
  const { tenantId, userId } = scope;
  useEffect(() => {
    if (restored !== null) {
      discardDraft({ tenantId, userId }, draftName);
    }
  }, [restored, tenantId, userId, draftName]);
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const [kept, setKept] = useState<KeptResolution | null>(restored);
  // Whether the texts are kept for the way to the sign-in: true, false when the browser refused, null when nothing is kept.
  const [drafted, setDrafted] = useState<boolean | null>(null);
  const [resolving, setResolving] = useState(false);
  const [withdrawing, setWithdrawing] = useState(false);
  const [reauth, setReauth] = useState<'needed' | 'expired' | 'ended' | null>(null);
  const readAgain = () => {
    void queryClient.invalidateQueries({ queryKey: [CORRECTIONS_ROOT] });
    void queryClient.invalidateQueries({
      queryKey: getCorrectionsGetQueryKey(encodeURIComponent(id)),
    });
  };
  const failed = (error: ApiProblem) => {
    const failure = actionFailure(error);
    // An authentication that expired meanwhile, or a session that ended, is said by the way to sign in again, alone.
    setReauth(
      failure !== 'reauth' ? null : error.code === 'ReauthenticationRequired' ? 'expired' : 'ended',
    );
    setOutcome(
      failure === 'reauth'
        ? null
        : {
            text: failureText(t, failure),
            // An action already done whose answer was lost is not a failure: it is said as a result.
            failure: failure === 'applied' ? null : failure,
            supportCode: showsSupportCode(failure) ? error.supportCode : null,
          },
    );

    // A 401 says nothing of the correction: read again, a session that ended would answer 401 too and the page would hide this way to sign in again.
    if (failure !== 'reauth' && !keepsAttempt(failure)) {
      readAgain();
    }

    return failure;
  };

  const resolve = useMutation<CorrectionResolution, ApiProblem, KeptResolution>({
    mutationFn: ({ justification, evidence }) => {
      const body = { justification, evidenceText: evidence };
      return correctionsResolve(
        encodeURIComponent(id),
        body,
        withIdempotencyKey(resolveKey({ id, ...body })),
      );
    },
    onMutate: () => {
      setOutcome(null);
    },
    onSuccess: () => {
      resolveKey.reset();
      setKept(null);
      discardDraft(scope, draftName);
      setDrafted(null);
      setOutcome({
        text:
          folio === null
            ? t(($) => $.page.corrections.actions.resolved)
            : t(($) => $.page.corrections.actions.resolvedFolio, { folio }),
        failure: null,
        supportCode: null,
      });
      readAgain();
    },
    onError: (error, attempt) => {
      const failure = failed(error);
      if (failure === 'reauth') {
        // Nothing was done (07 §1.4: the API forgets the key of a refused request): the same texts go again, with the same key, once signed in.
        setKept(attempt);
        setDrafted(saveDraft(scope, draftName, { ...attempt }));
        return;
      }

      discardDraft(scope, draftName);
      setDrafted(null);
      if (keepsAttempt(failure)) {
        setKept(attempt);
      } else {
        resolveKey.reset();
        setKept(null);
      }
    },
  });

  const withdraw = useMutation<CorrectionAnswer, ApiProblem>({
    mutationFn: () =>
      correctionsWithdraw(encodeURIComponent(id), withIdempotencyKey(withdrawKey({ id }))),
    onMutate: () => {
      setOutcome(null);
    },
    onSuccess: () => {
      withdrawKey.reset();
      setOutcome({
        text: t(($) => $.page.corrections.actions.withdrawn),
        failure: null,
        supportCode: null,
      });
      readAgain();
    },
    onError: (error) => {
      if (!keepsAttempt(failed(error))) {
        withdrawKey.reset();
      }
    },
  });

  // Without an action, the panel stays only to say the answer of the last one (the correction read again no longer waits for HR).
  if (!actions.resolve && !actions.withdraw && outcome === null && reauth === null) {
    return null;
  }

  const subject =
    name === null
      ? t(($) => $.page.corrections.actions.subjectNoName, {
          value: proposedText(t, proposalOf(correction)),
        })
      : t(($) => $.page.corrections.actions.subject, {
          name,
          value: proposedText(t, proposalOf(correction)),
        });
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-3">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.corrections.actions.heading)}
      </h2>
      {(actions.resolve || actions.withdraw) && (
        <>
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.corrections.actions.help)}
          </p>
          <div className="flex flex-wrap gap-3">
            {actions.withdraw && (
              <Button
                disabled={resolve.isPending || withdraw.isPending}
                onClick={() => {
                  setWithdrawing(true);
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.corrections.actions.withdraw)}
              </Button>
            )}
            {again && (
              // "Nueva propuesta" (09 UX-072, BLK-F1-022 part 22d): the sheet of UX-055 prefilled with this one, or with the time the worker gave.
              <Button asChild variant="outline">
                <Link
                  to={proposalPath(
                    correction.employeeId,
                    correction.workdayDate,
                    correction.correctionId,
                  )}
                >
                  {t(($) => $.page.corrections.propose.again)}
                </Link>
              </Button>
            )}
            {actions.resolve && (
              <Button
                disabled={resolve.isPending || withdraw.isPending}
                onClick={() => {
                  if (recent) {
                    setReauth(null);
                    setResolving(true);
                  } else {
                    setReauth('needed');
                    // Texts still unsent (an earlier 401, or a draft read back) wait again for the way to confirm the identity.
                    if (kept !== null) {
                      setDrafted(saveDraft(scope, draftName, { ...kept }));
                    }
                  }
                }}
                type="button"
                variant="destructive"
              >
                {t(($) => $.page.corrections.actions.resolve)}
              </Button>
            )}
          </div>
        </>
      )}
      {reauth !== null && (
        <div className="rounded-card border border-border p-4">
          {/* Always the sign-in that confirms the identity, also when the session ended: "Aplicar sin acuerdo" needs it anyway (07 §2.2). */}
          <ReauthNotice
            expired={reauth !== 'needed'}
            texts={
              reauth === 'ended'
                ? {
                    title: t(($) => $.page.corrections.actions.session.title),
                    body: t(($) => $.page.corrections.actions.session.expired),
                    expired: t(($) => $.page.corrections.actions.session.expired),
                    action: t(($) => $.page.corrections.actions.session.action),
                  }
                : {
                    title: t(($) => $.page.corrections.actions.reauth.title),
                    body: t(($) => $.page.corrections.actions.reauth.body),
                    expired: t(($) => $.page.corrections.actions.reauth.expired),
                  }
            }
          >
            {drafted !== null && (
              <p className="max-w-prose">
                {drafted
                  ? t(($) => $.page.corrections.actions.draft.kept, { minutes: DRAFT_TTL_MINUTES })
                  : t(($) => $.page.corrections.actions.draft.notKept)}
              </p>
            )}
          </ReauthNotice>
        </div>
      )}
      {restored !== null && kept !== null && outcome === null && actions.resolve && (
        <p className="max-w-prose font-medium">
          {t(($) => $.page.corrections.actions.draft.restored)}
        </p>
      )}
      <p
        aria-label={t(($) => $.page.corrections.actions.resultLabel)}
        className="max-w-prose text-body"
        role="status"
      >
        {outcome?.failure === null ? outcome.text : ''}
      </p>
      {outcome?.failure != null && (
        <p className="max-w-prose text-status-danger" role="alert">
          {outcome.text}
          {outcome.supportCode !== null && (
            <span className="block text-note tabular-nums">
              {t(($) => $.state.error.supportCode, { code: outcome.supportCode })}
            </span>
          )}
        </p>
      )}
      <ConfirmWithReasonDialog
        acknowledgeLabel={t(($) => $.page.corrections.actions.dialog.acknowledge)}
        confirmLabel={t(($) => $.page.corrections.actions.resolve)}
        evidenceDescription={t(($) => $.page.corrections.actions.dialog.evidenceHelp)}
        evidenceLabel={t(($) => $.page.corrections.actions.dialog.evidence)}
        evidenceMaxChars={EVIDENCE_MAX}
        evidenceMinChars={EVIDENCE_MIN}
        initialReason={
          kept === null ? undefined : { text: kept.justification, evidence: kept.evidence }
        }
        maxChars={JUSTIFICATION_MAX}
        minChars={JUSTIFICATION_MIN}
        onConfirm={async (justification, _catalog, evidence) => {
          try {
            await resolve.mutateAsync({ justification, evidence: evidence ?? '' });
          } catch {
            // Said by its outcome; the dialog closes on any answer.
          }
        }}
        onOpenChange={setResolving}
        open={resolving}
        reasonLabel={t(($) => $.page.corrections.actions.dialog.justification)}
        title={t(($) => $.page.corrections.actions.dialog.title)}
        warningText={[
          subject,
          t(($) => $.page.corrections.actions.dialog.warning),
          ...(correction.isExtemporaneous
            ? [t(($) => $.page.corrections.detail.extemporaneous)]
            : []),
        ].join(' ')}
      />
      <ConfirmDialog
        confirmLabel={t(($) => $.page.corrections.actions.withdraw)}
        description={`${subject} ${t(($) => $.page.corrections.actions.withdrawDialog.body)}`}
        onConfirm={async () => {
          try {
            await withdraw.mutateAsync();
          } catch {
            // Said by its outcome; the dialog closes on any answer.
          }
        }}
        onOpenChange={setWithdrawing}
        open={withdrawing}
        title={t(($) => $.page.corrections.actions.withdrawDialog.title)}
      />
    </section>
  );
}
