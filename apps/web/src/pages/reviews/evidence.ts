import {
  getPunchAnnotationsListQueryKey,
  getPunchesGetQueryKey,
  getPunchesListQueryKey,
  punchAnnotationsList,
  punchesGet,
  punchesList,
  type ApiProblem,
  type MethodResult,
  type PunchAnnotationList,
  type PunchDetail,
  type PunchReviewItem,
  type PunchSummary,
  type SignalView,
} from '@jornada/api-client';
import { formatTime } from '@jornada/i18n';
import { addDays, isoWeekday, localDateOf } from '@jornada/ui-web';
import { useQuery, type QueryClient } from '@tanstack/react-query';
import type { useTranslation } from 'react-i18next';
import { isEstimatedTime } from '../../app/punch';
import { pageParams, usePages } from '../schedules/paging';
import {
  NAMED_METHODS,
  REASON_CATEGORIES,
  SEVERITIES,
  isOneOf,
  signalText,
  type NamedMethod,
  type Severity,
} from './punchReviews';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * The days of the mini history of UX-071 ("mini historial de 14 días (patrón de horas y estados)"). SUPUESTO: the 14 business days that end on the day
 * of the punch reviewed, in the zone of reference of the worker, so the pattern is the one before the punch whatever its age.
 */
export const HISTORY_DAYS = 14;

/** The business day of a punch (RN-002: in the zone of reference of its worker), `YYYY-MM-DD`, the day the filters `from` and `to` of 07 read. */
export const businessDayOf = (punch: Pick<PunchSummary, 'occurredAt' | 'local'>) =>
  localDateOf(punch.occurredAt, punch.local.referenceTimeZone);

/** The first and the last day of the mini history of a punch, both included (07 §1.5: `from` and `to` are business dates). */
export function historyRange(punch: Pick<PunchSummary, 'occurredAt' | 'local'>) {
  const to = businessDayOf(punch);
  return { from: addDays(to, -(HISTORY_DAYS - 1)), to };
}

/** The days of the mini history, the day of the punch first (the order of 07 `GET /punches`, the newest first), each with its punches. */
export function historyDays(
  range: { from: string; to: string },
  punches: readonly PunchSummary[],
): { day: string; punches: PunchSummary[] }[] {
  const days = Array.from({ length: HISTORY_DAYS }, (_, index) => addDays(range.to, -index));
  return days.map((day) => ({
    day,
    punches: punches.filter((punch) => businessDayOf(punch) === day),
  }));
}

/** The states of a punch that the mini history counts (07 `PunchStatus`), in the order it says them. */
export const HISTORY_STATUSES = ['Valid', 'UnderReview', 'Invalidated'] as const;

export type HistoryStatus = (typeof HISTORY_STATUSES)[number];

/** How many punches of the history are in each state; a state the web does not know is not counted rather than named. */
export function statusCounts(punches: readonly PunchSummary[]): Record<HistoryStatus, number> {
  const counts: Record<HistoryStatus, number> = { Valid: 0, UnderReview: 0, Invalidated: 0 };
  for (const punch of punches) {
    if (isOneOf(HISTORY_STATUSES, punch.status)) {
      counts[punch.status] += 1;
    }
  }

  return counts;
}

/** The weekday of a business day in words ("Jueves"), with the names of the schedules. */
export function weekdayText(t: Translate, day: string): string {
  const names = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'] as const;
  const name = names[isoWeekday(day) - 1] ?? 'Mon';
  return t(($) => $.page.schedules.days[name]);
}

/** The time of a punch in the zone of reference of its worker, "08:57", or "08:57 (estimada)" when the server did not observe it (RN-007). */
export function timeText(t: Translate, punch: PunchSummary): string {
  const time = formatTime(punch.occurredAt, punch.local.referenceTimeZone);
  return isEstimatedTime(punch) ? t(($) => $.time.estimated, { time }) : time;
}

/**
 * Why a punch is under review, as the panel explains it: the category of its status when no signal says it (a failed method, a review reopened), then
 * each signal with its severity (RN-143), in the order of the catalogue the API keeps (the column "Motivo" of the list reads them the same way). A
 * signal without its code (someone who does not review that worker, RN-143) or one this web does not know is "Otra señal de riesgo", never a code.
 */
export function explainedReasons(
  t: Translate,
  punch: { statusReasonCategory: string | null; signals: readonly SignalView[] },
): { text: string; severity: Severity | null }[] {
  const category = punch.statusReasonCategory;
  const signals = punch.signals.map((signal) => ({
    text: signalText(t, signal.code),
    severity: isOneOf(SEVERITIES, signal.severity) ? signal.severity : null,
  }));
  const explained = punch.signals.some((signal) => signal.category === category);
  if (!isOneOf(REASON_CATEGORIES, category) || explained) {
    return signals;
  }

  return [{ text: t(($) => $.riskSignal.category[category]), severity: null }, ...signals];
}

/** The results of 07 `MethodResult`: a geofence answers Inside or Outside, the other methods Pass or Fail; any of them may be undecided. */
const METHOD_RESULTS = ['Pass', 'Fail', 'Inside', 'Outside', 'Indeterminate', 'Pending'] as const;

export type MethodOutcome = (typeof METHOD_RESULTS)[number];

/** Whether a result checked the punch, did not, or could not tell yet: the icon that goes with its words. */
export function outcomeOf(result: string): 'pass' | 'fail' | 'undecided' {
  return result === 'Pass' || result === 'Inside'
    ? 'pass'
    : result === 'Fail' || result === 'Outside'
      ? 'fail'
      : 'undecided';
}

/**
 * The result of one method in words, "Ubicación en la zona del centro: fuera de la zona del centro". Never the distance nor the point (D31, D34): 07
 * `PunchDetail` gives only `{method, result}`, and the exact location belongs to `GET /punches/{punchId}/location` (part 26d).
 */
export function methodResultText(t: Translate, result: MethodResult): string {
  const method = isOneOf(NAMED_METHODS, result.method)
    ? t(($) => $.page.policies.methods[result.method as NamedMethod])
    : t(($) => $.page.punchReviews.list.otherMethod);
  const outcome = isOneOf(METHOD_RESULTS, result.result)
    ? t(($) => $.page.punchReviews.evidence.methods.result[result.result as MethodOutcome])
    : t(($) => $.page.punchReviews.evidence.methods.result.unknown);
  return t(($) => $.page.punchReviews.evidence.methods.item, { method, result: outcome });
}

/** The channels of 07 `PunchDetail.channel`. */
const CHANNELS = ['App', 'Kiosk', 'Web', 'Correction', 'SupervisorAssisted'] as const;

/** How a punch arrived in words ("App del celular"); "Otro canal" for one this web does not know. */
export function channelText(t: Translate, channel: string): string {
  return isOneOf(CHANNELS, channel)
    ? t(($) => $.page.punchReviews.evidence.arrival.channels[channel])
    : t(($) => $.page.punchReviews.evidence.arrival.channels.unknown);
}

/** The step of "Siguiente" (J) and "Anterior" (K). */
export type Step = 1 | -1;

/**
 * The punch "Siguiente" or "Anterior" opens among the punches loaded, in the order of the list; with none open, "Siguiente" opens the first one and
 * "Anterior" the last one. Null at either end: the list does not wrap around, so the person knows they reached it.
 */
export function neighbourOf(
  items: readonly PunchReviewItem[],
  selectedId: string | null,
  step: Step,
): string | null {
  const index = items.findIndex((item) => item.punch.punchId === selectedId);
  const next = index === -1 ? (step === 1 ? 0 : items.length - 1) : index + step;
  return items[next]?.punch.punchId ?? null;
}

/** What a key of UX-071 does: "Validar" (V), "Proponer invalidación" (I), "Siguiente" (J) and "Anterior" (K). */
export type ShortcutAction = 'validate' | 'invalidate' | 'next' | 'previous';

const SHORTCUTS: Record<string, ShortcutAction> = {
  v: 'validate',
  i: 'invalidate',
  j: 'next',
  k: 'previous',
};

/**
 * The action of a key pressed on the page, or null. A shortcut is a single letter (WCAG 2.1.4), so it never acts while the person writes (a text field,
 * a list of choices, an editable area), while a dialog is open (the confirmation of the batch: wherever the focus is, a key never acts on the page
 * behind it), with Ctrl, Alt or Meta (the shortcuts of the browser and of assistive technology), or when something else already took the key. Holding
 * V down validates once, and holding I down opens "Proponer invalidación" once.
 */
export function shortcutOf(
  event: Pick<
    KeyboardEvent,
    'key' | 'altKey' | 'ctrlKey' | 'metaKey' | 'repeat' | 'target' | 'defaultPrevented'
  >,
): ShortcutAction | null {
  if (event.defaultPrevented || event.altKey || event.ctrlKey || event.metaKey) {
    return null;
  }

  const target = event.target;
  if (
    target instanceof HTMLElement &&
    (target.isContentEditable ||
      target.closest('input, textarea, select, [contenteditable="true"], dialog[open]') !== null)
  ) {
    return null;
  }

  // A modal dialog open: the page behind is inert, also when the focus fell out of the dialog (a click on its text leaves it on the body).
  if (document.querySelector('dialog[open]') !== null) {
    return null;
  }

  const action = SHORTCUTS[event.key.toLowerCase()] ?? null;
  return (action === 'validate' || action === 'invalidate') && event.repeat ? null : action;
}

/**
 * A folio as a person may write it (RF-MAR-012 CA1; 07 `GET /punches?folio=`): with or without the prefix `J-` and its hyphens, in any case, with
 * spaces. The browser checks only its shape (ten letters or digits after the prefix) and sends it as written; the API reads it (Crockford, 400 for
 * anything else).
 */
export function isFolioShape(text: string): boolean {
  const trimmed = text.trim();
  if (trimmed === '' || trimmed.length > 32) {
    return false;
  }

  const compact = trimmed.replace(/[\s-]/g, '').toUpperCase();
  return /^J?[0-9A-Z]{10}$/.test(compact);
}

/** The detail of the punch open (07 `GET /punches/{punchId}`, Punch.View): only for whoever reads punches of others, so nobody else asks for it. */
export function usePunchDetail(punchId: string | null, enabled: boolean) {
  return useQuery<PunchDetail, ApiProblem>({
    queryKey: getPunchesGetQueryKey(punchId ?? ''),
    queryFn: ({ signal }) => punchesGet(punchId ?? '', { signal }),
    enabled: enabled && punchId !== null,
  });
}

/** The notes of the worker on the punch (07 `GET /punches/{punchId}/annotations`, D30), the oldest first. */
export function usePunchNotes(punchId: string, enabled: boolean) {
  return useQuery<PunchAnnotationList, ApiProblem>({
    queryKey: getPunchAnnotationsListQueryKey(punchId),
    queryFn: ({ signal }) => punchAnnotationsList(punchId, { signal }),
    enabled,
  });
}

/** The key of the mini history of a worker, which a validation reads again (the punch validated is in it). */
export const historyKey = (employeeId: string, range: { from: string; to: string }) =>
  [
    ...getPunchesListQueryKey({ employeeId, from: range.from, to: range.to }),
    'review-history',
  ] as const;

/**
 * The detail and the history of a punch, read again after a decision on it, also when its panel is no longer open (J or K moved on before the answer):
 * its row and its panel say the state the API now holds. Gives the state read, or undefined when the punch was never read here (no `Punch.View`). A
 * validation never waits for it: the next "Validar" must not wait for the reads of the previous one.
 */
export async function readAgain(queryClient: QueryClient, item: PunchReviewItem) {
  const key = getPunchesGetQueryKey(item.punch.punchId);
  await Promise.all([
    queryClient.invalidateQueries({ queryKey: key, refetchType: 'all' }),
    queryClient.invalidateQueries({
      queryKey: historyKey(item.employee.employeeId, historyRange(item.punch)),
      refetchType: 'all',
    }),
  ]);
  return queryClient.getQueryData<PunchDetail>(key)?.status;
}

/**
 * The punches of a worker in the days of the mini history (07 `GET /punches?employeeId=&from=&to=`, Punch.View), every page: a worker punches a few
 * times a day, and a page holds 200 of them.
 */
export function usePunchHistory(
  employeeId: string,
  range: { from: string; to: string },
  enabled: boolean,
) {
  return usePages<PunchSummary>({
    queryKey: historyKey(employeeId, range),
    fetchPage: (cursor, signal) =>
      punchesList(pageParams({ employeeId, from: range.from, to: range.to }, cursor), { signal }),
    enabled,
  });
}

/** The punch a folio names (07 `GET /punches?folio=`, Punch.View), or null when none in reach has it. */
export async function findByFolio(folio: string, signal?: AbortSignal) {
  const page = await punchesList({ folio: folio.trim(), limit: 1 }, { signal });
  return page.items[0] ?? null;
}

/** Why "Validar" did not validate (07 `POST /punches/{punchId}/validate`), from the answer of the API. */
export type ValidationFailure =
  | 'notUnderReview'
  | 'running'
  | 'ownPunch'
  | 'forbidden'
  | 'gone'
  | 'offline'
  | 'serverError'
  | 'failed';

/**
 * The failure of a validation by the answer of the API: 409 `InvalidStateTransition` (no longer under review) or a 409 of the same key without
 * `Retry-After` (it was already done and its answer lost, 07 §1.4) mean the row is read again; a 409 with `Retry-After`, the first request of the key is
 * still running; 403 `ConflictOfInterest`, the punch of the reviewer themselves (RN-170); any other 403, no permission; 404, out of reach or gone. No
 * connection or a 5xx may have lost the answer after the API validated (07 §1.4, `mayHaveArrived`): neither is ever said as "not validated".
 */
export function validationFailure(error: ApiProblem): ValidationFailure {
  if (error.isNetworkError) {
    return 'offline';
  }

  switch (error.status) {
    case 409:
      return error.code !== 'InvalidStateTransition' && error.retryAfter !== null
        ? 'running'
        : 'notUnderReview';
    case 403:
      return error.code === 'ConflictOfInterest' ? 'ownPunch' : 'forbidden';
    case 404:
      return 'gone';
    default:
      return error.status >= 500 ? 'serverError' : 'failed';
  }
}
