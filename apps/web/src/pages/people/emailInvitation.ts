import type { ApiProblem, EmployeeView, InvitationView } from '@jornada/api-client';
import { mayHaveArrived, sameKeyConflict } from '../../app/idempotency';
import { canReprint } from './invitations';

/** The channel of an invitation by e-mail (07: `InviteEmployeeDraft.channel`, `InvitationView.channel`). */
export const EMAIL_CHANNEL = 'Email';

/** 07 POST /invitations/resend: from 1 to 100 invitations a request (BLK-F1-009 part 9e). */
export const MAX_RESENT = 100;

/** A worker an invitation by e-mail is about: their id for the API, their name for the page and its messages. */
export interface EmailWorker {
  employeeId: string;
  name: string;
}

/** An invitation sent by e-mail again: its id for the API, and its worker. */
export interface ResentInvitation extends EmailWorker {
  invitationId: string;
}

/**
 * What human resources ask: the invitation of one worker by e-mail (07: POST /employees/{employeeId}/invitations) or open invitations by e-mail sent
 * again (07: POST /invitations/resend).
 */
export type EmailRequest =
  { kind: 'invite'; worker: EmailWorker } | { kind: 'resend'; invitations: ResentInvitation[] };

/** The workers of a request, in its order. */
export const workersOf = (request: EmailRequest): EmailWorker[] =>
  request.kind === 'invite' ? [request.worker] : request.invitations;

/**
 * The body that names the operation for its `Idempotency-Key` (07 §1.4): the same request sent again (after a lost answer or an error of the server)
 * keeps its key, and the API repeats its first answer instead of asking twice.
 */
export const keyBodyOf = (request: EmailRequest): unknown =>
  request.kind === 'invite'
    ? { invite: request.worker.employeeId, channel: EMAIL_CHANNEL }
    : { resend: request.invitations.map((invitation) => invitation.invitationId) };

/**
 * Whether the record of a worker offers "Invitar por correo": one in force, whose relation has no termination (one on a later day counts too: the API
 * refuses it as `EmployeeTerminated`), who does not mark only at a kiosk and has an e-mail. Whether they already activated their account is not in the
 * record: the API refuses it (409 `AccountActivated`) and the page says so.
 */
export const canInviteByEmail = (person: EmployeeView) =>
  receivesInvitations(person) && (person.email ?? '') !== '';

/** Whether a worker of the record could get an invitation by e-mail if their data had an e-mail: the record says where to add it. */
export const lacksEmail = (person: EmployeeView) =>
  receivesInvitations(person) && (person.email ?? '') === '';

const receivesInvitations = (person: EmployeeView) =>
  person.status === 'Active' &&
  !person.usesKioskOnly &&
  person.employment !== null &&
  person.employment.terminationDate === null;

/** Whether an invitation can be sent by e-mail again: one still open (also once its code expired) that went by e-mail. A printed one is printed again. */
export const canResend = (invitation: InvitationView) =>
  invitation.channel === EMAIL_CHANNEL && canReprint(invitation);

/** Why the API did not take a request of invitations by e-mail, or `applied` when it already had and its answer was lost. */
export type EmailFailure =
  | 'offline'
  | 'serverError'
  | 'running'
  | 'applied'
  | 'reauth'
  | 'dpa'
  | 'channelOff'
  | 'kioskOnly'
  | 'withoutEmail'
  | 'sentRecently'
  | 'terminated'
  | 'activated'
  | 'revoked'
  | 'notByEmail'
  | 'changed'
  | 'forbidden'
  | 'notFound'
  | 'invalid'
  | 'failed';

/**
 * The failure of an answer of the API to an invitation by e-mail or a resend (07; BLK-F1-009 part 9e). Each one by its stable code and reason, never
 * by its text:
 * - no answer or a 5xx: it may have arrived (`mayHaveArrived`), so it goes again with the same key; the 409 `Conflict` of that key says whether it is
 *   still running or was already done (`sameKeyConflict`);
 * - 401: the session ended, or the API asks to confirm the identity;
 * - 409 `DpaNotAccepted` (PRV-001), and `InvalidStateTransition` by its reason: a termination, an account already activated, an invitation no longer
 *   open or not sent by e-mail;
 * - 422: e-mail off in this environment (`InvitationChannelUnavailable`, D58), a worker of the kiosk only, without e-mail, or invited by e-mail a few
 *   minutes ago;
 * - 403, 404 and 400 (a request the page never builds; it says so with its support code).
 */
export function emailFailure(error: ApiProblem): EmailFailure {
  if (mayHaveArrived(error)) {
    return error.isNetworkError ? 'offline' : 'serverError';
  }

  const conflict = sameKeyConflict(error);
  if (conflict !== null) {
    return conflict;
  }

  switch (error.status) {
    case 401:
      return 'reauth';
    case 403:
      return 'forbidden';
    case 404:
      return 'notFound';
    case 400:
      return 'invalid';
    case 409:
      return conflictFailure(error);
    case 422:
      switch (error.code) {
        case 'InvitationChannelUnavailable':
          return 'channelOff';
        case 'EmployeeKioskOnly':
          return 'kioskOnly';
        case 'EmployeeWithoutEmail':
          return 'withoutEmail';
        case 'InvitationSentRecently':
          return 'sentRecently';
        default:
          return 'failed';
      }
    default:
      return 'failed';
  }
}

function conflictFailure(error: ApiProblem): EmailFailure {
  if (error.code === 'DpaNotAccepted') {
    return 'dpa';
  }

  if (error.code !== 'InvalidStateTransition') {
    return 'failed';
  }

  switch (error.reason) {
    case 'EmployeeTerminated':
      return 'terminated';
    case 'AccountActivated':
      return 'activated';
    case 'InvitationRevoked':
      return 'revoked';
    case 'InvitationNotByEmail':
      return 'notByEmail';
    default:
      return 'changed';
  }
}

/** Whether a failure keeps the request and its key, so "Intentar de nuevo" sends the same body with the same key: it may have arrived, or still runs. */
export const keepsAttempt = (failure: EmailFailure) =>
  failure === 'offline' || failure === 'serverError' || failure === 'running';

/**
 * Whether the page reads its workers and invitations again after a failure: any final answer, since the API may have said that something changed.
 * Never after a 401, which says nothing of them: with the session ended the reading would answer 401 too.
 */
export const readsAgain = (failure: EmailFailure) => failure !== 'reauth' && !keepsAttempt(failure);

/** Whether a failure shows its support code: one the page cannot explain. */
export const showsSupportCode = (failure: EmailFailure) =>
  failure === 'failed' || failure === 'serverError' || failure === 'invalid';

/**
 * The worker a refusal is about, by the id the problem carries (07 §1.3: `employeeId` for a rule of a worker, `invitationId` for one of an invitation),
 * among the workers of the request (the only one of a request of one); null when it names none of them. Its name never comes from the API: the problem
 * carries no personal data.
 */
export function refusedWorker(error: ApiProblem, request: EmailRequest): EmailWorker | null {
  const workers = workersOf(request);
  if (workers.length === 1) {
    return workers[0] ?? null;
  }

  const { employeeId, invitationId } = error.problem as {
    employeeId?: unknown;
    invitationId?: unknown;
  };
  return (
    (request.kind === 'resend' ? request.invitations : []).find(
      (invitation) =>
        invitation.invitationId === invitationId || invitation.employeeId === employeeId,
    ) ?? null
  );
}
