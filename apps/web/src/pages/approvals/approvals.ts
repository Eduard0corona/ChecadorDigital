import {
  approvalsInbox,
  getApprovalsInboxQueryKey,
  type ApprovalContextEntry,
  type ApprovalInboxItem,
} from '@jornada/api-client';
import { formatDate, formatDuration, formatTime } from '@jornada/i18n';
import type { useTranslation } from 'react-i18next';
import { z } from 'zod';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { validDate } from '../reports/reports';
import { isOneOf } from '../reviews/punchReviews';
import { PAGE_SIZE, pageParams, usePages } from '../schedules/paging';

type Translate = ReturnType<typeof useTranslation>['t'];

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

const MINUTE = 60_000;

/**
 * "Vencen hoy": SUPUESTO 104 of the note, what the API calls `dueToday` (`ApprovalInboxHandler.DueSoon`): the steps that escalate in the next 24 hours by
 * the clock of the server, also the ones whose time already passed.
 */
export const DUE_SOON_MS = 24 * 60 * MINUTE;

export const isDueSoon = (item: Pick<ApprovalInboxItem, 'dueAt'>, now: number) =>
  Date.parse(item.dueAt) <= now + DUE_SOON_MS;

/**
 * When a step escalates, in words (UX-051: "Vence en 2 h"): within a day, how long is left ("Vence en 2 h 05 min") or since when it passed ("Venció hace
 * 40 min"); further, its date and time in the zone of reference of the page (SUPUESTO 104). Null for a time that is not one.
 */
export function urgencyOf(
  t: Translate,
  dueAt: string,
  now: number,
): { text: string; overdue: boolean } | null {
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
