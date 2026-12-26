import {
  approvalsInbox,
  employeesList,
  getApprovalsInboxQueryKey,
  getEmployeesListQueryKey,
  type ApiProblem,
  type ApprovalContextEntry,
  type ApprovalInboxItem,
  type ApprovalStepDetail,
} from '@jornada/api-client';
import { formatDate, formatDuration, formatTime } from '@jornada/i18n';
import {
  formatLocalDate,
  isoWeekday,
  type StatusBadgeProps,
  type StatusLabelKey,
} from '@jornada/ui-web';
import { keyFromSelector } from 'i18next';
import type { useTranslation } from 'react-i18next';
import { z } from 'zod';
import type { DraftFields } from '../../app/drafts';
import { mayHaveArrived, sameKeyConflict } from '../../app/idempotency';
import { APPROVALS_PATH } from '../../app/menu';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { validDate } from '../reports/reports';
import { isOneOf } from '../reviews/punchReviews';
import { PAGE_SIZE, pageParams, usePages } from '../schedules/paging';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The most characters of the comment of a decision (07: "hasta 1,000 caracteres"; 06 ENT-RequestNote). */
export const COMMENT_MAX = 1000;

/**
 * The name of the draft of "Rechazar" (`app/drafts.ts`, 09 §2 "Sesión vencida": the draft is kept): one for the page, since one decision goes at a
 * time; the step it is about goes inside it, as an id.
 */
export const REJECT_DRAFT = 'approval.reject';

/** A rejection as its draft kept it: the step and its comment, trimmed. */
export interface KeptRejection {
  stepId: string;
  comment: string;
}

/** "Rechazar" as a draft kept it, or null when it holds none: a step and a comment within its limits (SUPUESTO 113). */
export function keptRejectionOf(fields: DraftFields | null): KeptRejection | null {
  const stepId = fields?.stepId ?? '';
  const comment = (fields?.comment ?? '').trim();
  return stepId !== '' && comment !== '' && comment.length <= COMMENT_MAX
    ? { stepId, comment }
    : null;
}

/** The first element of the keys of the inbox, to read it again after a decision. */
export const INBOX_ROOT = getApprovalsInboxQueryKey()[0];

/**
 * Every pending step of the person (07 `GET /approvals/inbox`, all its pages of 200, in the order of the API: the one that escalates first at the top).
 * SUPUESTO 103 of the note: the filters of the page work over the steps read, so their counters come from one read and the cursor of the API is never
 * one of another search.
 */
export function useInbox() {
  return usePages<ApprovalInboxItem>({
    queryKey: [...getApprovalsInboxQueryKey({ limit: PAGE_SIZE }), 'all'],
    fetchPage: (cursor, signal) => approvalsInbox(pageParams({}, cursor), { signal }),
  });
}

/** The permissions of the filter of scope of HR (UX-051 "RH: filtro de alcance"): reassigning, and reading the work sites and the people of one. */
export const SCOPE_FILTER_PERMISSIONS = [
  'Approval.Reassign',
  'Organization.View',
  'Organization.Manage',
] as const;

/**
 * The people assigned today to a work site (07 `GET /employees?workSiteId=…`, Organization.Manage, all its pages), as a set of ids, for the filter of
 * scope of the inbox; nothing is read without a site, and the set is given only once every page of that site was read. SUPUESTO 183 and
 * PA-F2-004-61: the filter is of presentation only, over the steps the API already gave; the API gives each person only the people of their scope,
 * and decides every step anyway (SEC-028). Only the ids are kept, in memory, under the tenant and the person (`owner`), so a set read by someone else
 * is never used.
 */
export function useSitePeople(workSiteId: string, owner: string) {
  const { query, items } = usePages({
    queryKey: [
      ...getEmployeesListQueryKey({ workSiteId, limit: PAGE_SIZE }),
      'approvals-scope',
      owner,
    ],
    fetchPage: (cursor, signal) => employeesList(pageParams({ workSiteId }, cursor), { signal }),
    enabled: workSiteId !== '',
  });
  const reading = workSiteId !== '' && !query.isError && (query.isPending || query.hasNextPage);
  return {
    query,
    reading,
    failed: workSiteId !== '' && query.isError,
    ids:
      workSiteId === '' || reading || query.isError
        ? null
        : new Set(items.map((person) => person.id)),
  };
}

/** The types of subject this web shows a card of (07 `subjectType`; today the port has only `PunchCorrection`, ADR-020). */
export const KNOWN_TYPES = ['PunchCorrection'] as const;

/** The type filter of a step: a type this web knows, or `other` for any other. */
export type TypeFilter = (typeof KNOWN_TYPES)[number] | 'other';

export const typeOf = (item: Pick<ApprovalInboxItem, 'subjectType'>): TypeFilter =>
  isOneOf(KNOWN_TYPES, item.subjectType) ? item.subjectType : 'other';

/** A local date that exists (`2027-11-14`): a card with another one is not read, so no date of it can break the page. */
const LOCAL_DATE = z.string().refine((value) => validDate(value) !== null);
const PUNCH_VALUE = z.object({
  punchType: z.string(),
  occurredAt: z.string(),
  referenceTime: z.string(),
});

/** The card of a correction (`CorrectionApprovalCard` of TimeTracking): ids, codes, dates and times, never free text. */
const CORRECTION_CARD = z.object({
  workdayDate: LOCAL_DATE,
  kind: z.string(),
  inForce: PUNCH_VALUE.nullable(),
  proposed: z.object({
    punchType: z.string().nullable(),
    occurredAt: z.string().nullable(),
    workdayDate: LOCAL_DATE.nullable(),
  }),
  proposedLocal: z.object({ referenceTime: z.string() }).nullable(),
  reasonCode: z.string(),
  isExtemporaneous: z.boolean(),
});

export type CorrectionCard = z.infer<typeof CORRECTION_CARD>;

/**
 * The card of a correction from the `summary` of its step, or null when it is not one this web can read (another type, or a card of another shape):
 * SUPUESTO 105 of the note, such a step shows a generic card without its actions, so nobody decides what the page cannot show.
 */
export function correctionCardOf(item: Pick<ApprovalInboxItem, 'subjectType' | 'summary'>) {
  if (item.subjectType !== 'PunchCorrection') {
    return null;
  }

  const card = CORRECTION_CARD.safeParse(item.summary);
  return card.success ? card.data : null;
}

const DAYS = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'] as const;

/** A local date inside a sentence: "jueves 14/11/2027", never moved by a zone (05 §2.4). */
export function dayInSentence(t: Translate, date: string): string {
  return t(($) => $.page.approvals.card.day, {
    weekday: t(($) => $.page.schedules.dayNames[DAYS[isoWeekday(date) - 1] ?? 'Mon']),
    date: formatLocalDate(date),
  });
}

/** What a step is about, as the inbox and the detail read it: enough to say it and to decide it. */
export type DecidableStep = Pick<
  ApprovalInboxItem,
  'stepId' | 'etag' | 'subjectType' | 'summary' | 'employee' | 'allowedActions'
>;

/** The name and the day a decision is said with ("Lupita García", "jueves 14/01/2027"); only a correction this web reads has actions. */
export function subjectOf(t: Translate, item: DecidableStep) {
  const card = correctionCardOf(item);
  return {
    name: item.employee.displayName ?? t(($) => $.page.approvals.card.someone),
    day: card === null ? '' : dayInSentence(t, card.workdayDate),
  };
}

/** "Tu sesión terminó" of the inbox and of the page of a step (09 §2 "Sesión vencida"). */
export function sessionTexts(t: Translate) {
  return {
    title: t(($) => $.page.approvals.session.title),
    body: t(($) => $.page.approvals.session.body),
    expired: t(($) => $.page.approvals.session.body),
    action: t(($) => $.page.approvals.session.action),
  };
}

/** The page of a step (UX-052; BLK-F2-004 part 4f-3a-1), below the inbox: its id only in the address. */
export const stepPath = (stepId: string) => `${APPROVALS_PATH}/${encodeURIComponent(stepId)}`;

/**
 * The step whose page the person comes back from to the inbox ("Volver a la bandeja" leaves it in the state of the navigation), so the inbox gives the
 * focus back to its card (SUPUESTO 128); null for any other state.
 */
export function approvalFromOf(state: unknown): string | null {
  const from =
    typeof state === 'object' && state !== null
      ? (state as { approvalFrom?: unknown }).approvalFrom
      : undefined;
  return typeof from === 'string' && from !== '' ? from : null;
}

/** Whether the page of a step opens with the form of "Reasignar" (the card of the inbox leaves it in the state of the navigation, part 4f-3b-2). */
export function reassignFromOf(state: unknown): boolean {
  return (
    typeof state === 'object' &&
    state !== null &&
    (state as { reassign?: unknown }).reassign === true
  );
}

/** The status of a step (06 ENT-ApprovalStep) as a badge of 09 §2.2, always with its word (SUPUESTO 126); one this web does not know says it no longer waits. */
export function stepBadge(status: string): {
  status: StatusBadgeProps['status'];
  label: StatusLabelKey;
} {
  switch (status) {
    case 'Pending':
      return { status: 'pending', label: keyFromSelector(($) => $.request.status.pending) };
    case 'Approved':
      return { status: 'valid', label: keyFromSelector(($) => $.request.status.approved) };
    case 'Rejected':
      return { status: 'invalid', label: keyFromSelector(($) => $.request.status.rejected) };
    case 'Cancelled':
      return { status: 'invalid', label: keyFromSelector(($) => $.request.status.cancelled) };
    case 'Superseded':
      return {
        status: 'invalid',
        label: keyFromSelector(($) => $.page.approvals.detail.status.Superseded),
      };
    case 'Skipped':
      return {
        status: 'invalid',
        label: keyFromSelector(($) => $.page.approvals.detail.status.Skipped),
      };
    default:
      return {
        status: 'invalid',
        label: keyFromSelector(($) => $.page.approvals.detail.status.other),
      };
  }
}

/** " el 15/01/2027 a las 21:30" in the zone of reference of the page, or nothing for a time that is not one (the row keeps none). */
function whenText(t: Translate, instant: string | null): string {
  return instant === null || Number.isNaN(Date.parse(instant))
    ? ''
    : t(($) => $.page.approvals.detail.resolution.at, {
        date: formatDate(instant, REFERENCE_ZONE),
        time: formatTime(instant, REFERENCE_ZONE),
      });
}

/** When the step began to wait, in a sentence; null for a time that is not one. */
export function openedText(t: Translate, openedAt: string): string | null {
  const when = whenText(t, openedAt);
  return when === '' ? null : t(($) => $.page.approvals.detail.opened, { when });
}

/**
 * What a step that no longer waits says (UX-052: "Esta solicitud ya la resolvió Roberto a las 10:12"), or null while it waits. SUPUESTO 127: the name
 * comes only from `resolution.by`, so a step resolved by the system (D14) or by someone who is no longer a member names nobody; `byYou` has its own words;
 * a cancelled step names nobody, since the API does not say who cancelled its subject (PA-F2-004-42).
 */
export function resolutionText(
  t: Translate,
  detail: Pick<ApprovalStepDetail, 'status' | 'resolution'>,
): string | null {
  if (detail.status === 'Pending') {
    return null;
  }

  const { at, by, byYou } = detail.resolution ?? { at: null, by: null, byYou: false };
  const when = whenText(t, at);
  const who = byYou ? 'you' : by === null ? 'nobody' : 'someone';
  const name = by ?? '';
  switch (detail.status) {
    case 'Approved':
    case 'Rejected':
      return t(($) => $.page.approvals.detail.resolution.decided[who], { name, when });
    case 'Superseded':
      return t(($) => $.page.approvals.detail.resolution.superseded[who], { name, when });
    case 'Cancelled':
      return t(($) => $.page.approvals.detail.resolution.cancelled, { when });
    case 'Skipped':
      return t(($) => $.page.approvals.detail.resolution.skipped, { when });
    default:
      return t(($) => $.page.approvals.detail.resolution.other, { when });
  }
}

const MINUTE = 60_000;

/**
 * "Vencen hoy": SUPUESTO 104 of the note, what the API calls `dueToday` (`ApprovalInboxHandler.DueSoon`): the steps that escalate in the next 24 hours by
 * the clock of the server, also the ones whose time already passed.
 */
export const DUE_SOON_MS = 24 * 60 * MINUTE;

export const isDueSoon = (item: Pick<ApprovalInboxItem, 'dueAt'>, now: number) =>
  item.dueAt !== null && Date.parse(item.dueAt) <= now + DUE_SOON_MS;

/**
 * When a step escalates, in words (UX-051: "Vence en 2 h"): within a day, how long is left ("Vence en 2 h 05 min") or since when it passed ("Venció hace
 * 40 min"); further, its date and time in the zone of reference of the page (SUPUESTO 104). A step without `dueAt` (a notice without escalation,
 * `NoticeOnly`, 07 API-Approvals) never escalates: "Sin vencimiento", never overdue (BLK-F2-004 part 4h-2b-2). Null for a time that is not one.
 */
export function urgencyOf(
  t: Translate,
  dueAt: string | null,
  now: number,
): { text: string; overdue: boolean } | null {
  if (dueAt === null) {
    return { overdue: false, text: t(($) => $.page.approvals.card.due.none) };
  }

  const due = Date.parse(dueAt);
  if (Number.isNaN(due)) {
    return null;
  }

  const left = due - now;
  const at = { date: formatDate(dueAt, REFERENCE_ZONE), time: formatTime(dueAt, REFERENCE_ZONE) };
  if (left > 0) {
    return {
      overdue: false,
      text:
        left < DUE_SOON_MS
          ? t(($) => $.page.approvals.card.due.in, {
              duration: formatDuration(Math.ceil(left / MINUTE)),
            })
          : t(($) => $.page.approvals.card.due.at, at),
    };
  }

  return {
    overdue: true,
    text:
      -left < DUE_SOON_MS
        ? t(($) => $.page.approvals.card.due.ago, {
            duration: formatDuration(Math.max(1, Math.floor(-left / MINUTE))),
          })
        : t(($) => $.page.approvals.card.due.passed, at),
  };
}

/** The codes of the context that 07 defines (API-Approvals: `{ "code": "LateArrivals90Days", "value": 3 }`). */
const CONTEXT_CODES = ['LateArrivals90Days'] as const;

/** The chips of the context of a step, in its order: only the codes 07 defines, each with a whole count; any other is left out. */
export function contextTexts(t: Translate, context: readonly ApprovalContextEntry[]): string[] {
  return context.flatMap(({ code, value }) => {
    const count = Number(value);
    return isOneOf(CONTEXT_CODES, code) && Number.isInteger(count) && count >= 0
      ? [t(($) => $.page.approvals.card.context[code], { count })]
      : [];
  });
}

/** Why a decision was not done, or why its answer is not known (07 API-Approvals and §1.4). */
export type DecisionFailure =
  | 'session'
  | 'running'
  | 'unknown'
  | 'resolved'
  | 'changed'
  | 'gone'
  | 'ownRecord'
  | 'forbidden'
  | 'invalid'
  | 'sequence'
  | 'other';

/**
 * The failure of an answer to "Aprobar" or "Rechazar"; `applied` when the decision was done and its answer lost (07 §1.4: 409 `Conflict` without
 * `Retry-After`), which is no failure.
 */
export function decisionFailure(error: ApiProblem): DecisionFailure | 'applied' {
  if (error.status === 401) {
    return 'session';
  }

  const conflict = sameKeyConflict(error);
  if (conflict !== null) {
    return conflict;
  }

  if (mayHaveArrived(error)) {
    return 'unknown';
  }

  switch (error.status) {
    case 403:
      return error.code === 'ConflictOfInterest' ? 'ownRecord' : 'forbidden';
    case 404:
      return 'gone';
    case 409:
      return error.code === 'RequestAlreadyResolved' ? 'resolved' : 'other';
    case 400:
      // The body did not fit: for "Aprobar con otro valor", the counterproposal (`changes.proposed.*`, part 4f-3b-1), which the API says by field.
      return 'invalid';
    case 412:
      return 'changed';
    case 422:
      switch (error.code) {
        case 'IdempotencyKeyReused':
          return 'other';
        case 'CorrectionInvalidSequence':
          // A counterproposal that leaves a punch of the workday out of sequence (RN-160, RN-022).
          return 'sequence';
        default:
          return 'invalid';
      }
    default:
      return 'other';
  }
}

/** What the API says of a body it refused: the messages of its fields (07 §1.3 `errors`), or its `detail`; null without either. */
export function problemText(error: ApiProblem): string | null {
  const messages = Object.values(error.problem.errors ?? {}).flat();
  return messages.length > 0 ? messages.join(' ') : (error.problem.detail ?? null);
}

/** The same decision goes again with the same key (07 §1.4): the first may still be running, or may have gone through with its answer lost. */
export const keepsAttempt = (failure: DecisionFailure) =>
  failure === 'running' || failure === 'unknown';

/** The inbox the page shows may no longer be the one of the API: it is read again. */
export const readsAgain = (failure: DecisionFailure) =>
  failure === 'resolved' || failure === 'changed' || failure === 'gone' || failure === 'unknown';

/** The step is no longer the person's to decide (decided by someone else, cancelled, or out of their reach): its card leaves at once. */
export const leaves = (failure: DecisionFailure) => failure === 'resolved' || failure === 'gone';
