import {
  getEmployeesListQueryKey,
  getInvitationsListQueryKey,
  invitationsInvite,
  invitationsResend,
  type ApiProblem,
  type RequestedInvitations,
} from '@jornada/api-client';
import { Button, ConfirmDialog } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { QrCode } from 'lucide-react';
import { useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { DpaNotAcceptedNotice } from '../agreements/DpaNotice';
import { ReauthNotice } from '../network/ReauthNotice';
import {
  EMAIL_CHANNEL,
  emailFailure,
  keepsAttempt,
  keyBodyOf,
  readsAgain,
  refusedWorker,
  showsSupportCode,
  workersOf,
  type EmailFailure,
  type EmailRequest,
} from './emailInvitation';
import { PRINT_INVITATIONS, type PrintInvitationsState } from './invitations';

type Translate = ReturnType<typeof useTranslation>['t'];

/** What the API answered to the last request: done (`failure` null), done before with its answer lost (`applied`), or why it was not done. */
interface Outcome {
  request: EmailRequest;
  failure: EmailFailure | null;
  /** The code of the 401: `ReauthenticationRequired` asks to confirm the identity; any other says that the session ended (09 §2.5 "Sesión vencida"). */
  code: string | null;
  name: string;
  supportCode: string | null;
}

/** The result of a request in words: who it went for, never a code (the API answers none; 05 §8.4, D58). */
function doneText(t: Translate, request: EmailRequest): string {
  if (request.kind === 'invite') {
    return t(($) => $.page.people.invitations.email.invited, { name: request.worker.name });
  }

  const [only] = request.invitations;
  return request.invitations.length === 1 && only !== undefined
    ? t(($) => $.page.people.invitations.email.resent, { name: only.name })
    : t(($) => $.page.people.invitations.email.resentMany, { count: request.invitations.length });
}

/** A refusal the page says in words, about the worker it names (09 §2.5: what happened and what to do); a 401 and the DPA have their own notices. */
type Refusal = Exclude<EmailFailure, 'applied' | 'reauth' | 'dpa'>;

const refusalText = (t: Translate, refusal: Refusal, name: string) =>
  t(($) => $.page.people.invitations.email.failure[refusal], { name });

/** What the notice of a 401 says: the session ended, or the API asks to confirm the identity (`ReauthenticationRequired`). */
function reauthTexts(t: Translate, code: string | null) {
  if (code === 'ReauthenticationRequired') {
    return {
      title: t(($) => $.page.people.invitations.email.reauth.title),
      body: t(($) => $.page.people.invitations.email.reauth.expired),
      expired: t(($) => $.page.people.invitations.email.reauth.expired),
    };
  }

  return {
    title: t(($) => $.page.people.invitations.email.session.title),
    body: t(($) => $.page.people.invitations.email.session.expired),
    expired: t(($) => $.page.people.invitations.email.session.expired),
    action: t(($) => $.page.people.invitations.email.session.action),
  };
}

/** The confirmation of a request: what it is and what follows (the code before stops working), and the verb of its button (09 §2.5). */
function confirmation(t: Translate, request: EmailRequest) {
  if (request.kind === 'invite') {
    return {
      title: t(($) => $.page.people.invitations.email.inviteDialog.title, {
        name: request.worker.name,
      }),
      body: t(($) => $.page.people.invitations.email.inviteDialog.body),
      confirm: t(($) => $.page.people.invitations.email.inviteDialog.confirm),
    };
  }

  const [only] = request.invitations;
  if (request.invitations.length === 1 && only !== undefined) {
    return {
      title: t(($) => $.page.people.invitations.email.resendDialog.title, { name: only.name }),
      body: t(($) => $.page.people.invitations.email.resendDialog.body),
      confirm: t(($) => $.page.people.invitations.email.resendDialog.confirm),
    };
  }

  const count = request.invitations.length;
  return {
    title: t(($) => $.page.people.invitations.email.resendDialog.titleMany, { count }),
    body: t(($) => $.page.people.invitations.email.resendDialog.bodyMany),
    confirm: t(($) => $.page.people.invitations.email.resendDialog.confirmMany, { count }),
  };
}

/** The request of 07 with its `Idempotency-Key`: the invitation of one worker by e-mail, or open invitations sent by e-mail again. */
function send(request: EmailRequest, key: string): Promise<RequestedInvitations> {
  return request.kind === 'invite'
    ? invitationsInvite(
        request.worker.employeeId,
        { channel: EMAIL_CHANNEL },
        withIdempotencyKey(key),
      )
    : invitationsResend(
        { invitationIds: request.invitations.map((invitation) => invitation.invitationId) },
        withIdempotencyKey(key),
      );
}

/**
 * The invitations by e-mail of a page (BLK-F1-009 part 9e-2; RF-ADM-008, 05 §8.4 step 1, D58): `ask` opens the confirmation of a request, and `view`
 * is that confirmation and the result of the last request, where the page puts them. Each request goes once per key (07 §1.4): an answer that was
 * lost, a request still running or an error of the server keeps the key, and "Intentar de nuevo" sends the same body with it; any other answer is
 * final, and the lists of the workers and of the invitations are read again (their column "Cuenta" and their state), with whatever else the page shows
 * (`readAlso`: the record), except after a 401, which says nothing of them: with the session ended, reading would answer 401 too. The dialog closes when the
 * API answers, whatever it answers, and the focus goes back to the button that opened it; the result is said in a live region (`role="status"`, or
 * `role="alert"` for a failure) that exists from the first confirmation, so a screen reader hears it. "Intentar de nuevo" lives in the failure it tries
 * again, and a request clears the last result, so that each answer is said once and anew (the same failure again is a new alert, not text that did
 * not change). Before that button goes, it moves the focus to the region of the result (`tabIndex={-1}`, WCAG 2.4.3): it stays from the first
 * confirmation, through the request and its answer, and the answer is said there, in its text or in the alert right after it. It is empty when it
 * takes the focus (a failure is said in its alert, never in the region), so taking it says only its name, and never the result twice. The API never
 * answers the code: the page never has it. With e-mail off in the environment (D58), the failure says so and offers to print the invitation.
 */
export function useEmailInvitations(readAlso?: () => void): {
  ask: (request: EmailRequest) => void;
  view: ReactNode;
} {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const keys = useIdempotencyKey();
  const readAgain = () => {
    void queryClient.invalidateQueries({ queryKey: getEmployeesListQueryKey() });
    void queryClient.invalidateQueries({ queryKey: getInvitationsListQueryKey() });
    readAlso?.();
  };
  const [asking, setAsking] = useState<EmailRequest | null>(null);
  const [open, setOpen] = useState(false);
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const resultRef = useRef<HTMLParagraphElement>(null);

  const mutation = useMutation<RequestedInvitations, ApiProblem, EmailRequest>({
    mutationFn: (request) => send(request, keys(keyBodyOf(request))),
    onMutate: () => {
      setOutcome(null);
    },
    onSuccess: (_, request) => {
      keys.reset();
      setOutcome({ request, failure: null, code: null, name: '', supportCode: null });
      readAgain();
    },
    onError: (error, request) => {
      const failure = emailFailure(error);
      if (!keepsAttempt(failure)) {
        keys.reset();
      }

      setOutcome({
        request,
        failure,
        code: error.code,
        name:
          refusedWorker(error, request)?.name ?? t(($) => $.page.people.invitations.email.someone),
        supportCode: showsSupportCode(failure) ? error.supportCode : null,
      });
      if (readsAgain(failure)) {
        readAgain();
      }
    },
  });

  const shown = asking === null ? null : confirmation(t, asking);
  // What went through is said as a result, also when it had already gone and its answer was lost; anything else is a failure.
  const failure = outcome?.failure ?? null;
  const said =
    outcome === null
      ? ''
      : failure === null
        ? doneText(t, outcome.request)
        : failure === 'applied'
          ? t(($) => $.page.people.invitations.email.applied)
          : '';
  const refusal: Refusal | null =
    failure === null || failure === 'applied' || failure === 'reauth' || failure === 'dpa'
      ? null
      : failure;
  const workers = outcome === null ? [] : workersOf(outcome.request);
  const print: PrintInvitationsState = {
    workers: workers.map((worker) => ({ id: worker.employeeId, name: worker.name })),
  };
  const view = (
    <>
      {asking !== null && (
        <div className="flex flex-col gap-3">
          <p
            aria-label={t(($) => $.page.people.invitations.email.resultLabel)}
            className="max-w-prose"
            ref={resultRef}
            role="status"
            tabIndex={-1}
          >
            {said}
          </p>
          {outcome !== null && failure === 'reauth' && (
            <div className="rounded-card border border-border p-4">
              {/* A session that ended goes to a plain sign-in; only `ReauthenticationRequired` to the one that confirms the identity (as UX-023). */}
              <ReauthNotice
                expired
                sessionEnded={outcome.code !== 'ReauthenticationRequired'}
                texts={reauthTexts(t, outcome.code)}
              />
            </div>
          )}
          {failure === 'dpa' && (
            // PRV-001: nobody is invited until the data processing agreement in force is accepted.
            <DpaNotAcceptedNotice variant="refused" />
          )}
          {outcome !== null && refusal !== null && (
            <div
              className="flex max-w-prose flex-col gap-3 rounded-card border border-destructive p-4"
              role="alert"
            >
              <p>
                {refusalText(t, refusal, outcome.name)}
                {outcome.supportCode !== null && (
                  <span className="block text-note tabular-nums">
                    {t(($) => $.state.error.supportCode, { code: outcome.supportCode })}
                  </span>
                )}
              </p>
              {keepsAttempt(refusal) && (
                <div>
                  <Button
                    aria-busy={mutation.isPending}
                    disabled={mutation.isPending}
                    onClick={() => {
                      // This button goes with the failure it tries again: the focus waits in the result, where the answer is said.
                      resultRef.current?.focus();
                      mutation.mutate(outcome.request);
                    }}
                    type="button"
                    variant="outline"
                  >
                    {t(($) => $.page.people.invitations.email.retry)}
                  </Button>
                </div>
              )}
              {refusal === 'channelOff' && (
                // D58: e-mail is off in this environment; the printed invitation is the alternative, issued on the page of the sheets by its button.
                <div>
                  <Button asChild variant="outline">
                    <Link state={print} to={PRINT_INVITATIONS}>
                      <QrCode aria-hidden="true" />
                      {workers.length === 1
                        ? t(($) => $.page.people.invitations.email.printInstead)
                        : t(($) => $.page.people.invitations.email.printInsteadMany)}
                    </Link>
                  </Button>
                </div>
              )}
            </div>
          )}
        </div>
      )}
      <ConfirmDialog
        confirmLabel={shown?.confirm ?? ''}
        description={shown?.body}
        onConfirm={async () => {
          if (asking === null) {
            return;
          }

          try {
            await mutation.mutateAsync(asking);
          } catch {
            // Said by its outcome; the dialog closes on any answer.
          }
        }}
        onOpenChange={setOpen}
        open={open}
        title={shown?.title ?? ''}
      />
    </>
  );

  return {
    ask: (request) => {
      setAsking(request);
      setOpen(true);
    },
    view,
  };
}
