import {
  getPunchReviewsListQueryKey,
  getWorkSitesListQueryKey,
  punchReviewsList,
  workSitesList,
  type ApiProblem,
  type PunchReviewItem,
  type PunchReviewPage,
  type PunchReviewsListParams,
  type PunchSummary,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { useInfiniteQuery, type InfiniteData } from '@tanstack/react-query';
import type { useTranslation } from 'react-i18next';
import { isEstimatedTime } from '../../app/punch';
import { PAGE_SIZE, pageParams, usePages } from '../schedules/paging';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The path of UX-071 "Revisión de marcajes": the section "Asistencia" of the menu (09 §3.5) opens on it. */
export const REVIEWS_PATH = '/asistencia';

/**
 * The punches a page of the inbox asks for. SUPUESTO: 50, the size 07 §1.5 gives a page by default; a reviewer works from the top of the list, and
 * "Cargar más" brings the rest.
 */
export const REVIEW_PAGE_SIZE = 50;

/** The names of the catalogue of 06 §3.6.1 (D35) in its order, the values of `time.RiskSignal.SignalCode` and of the filter `signal` of 07. */
export const SIGNAL_CODES = [
  'NearDuplicate',
  'OffTripDestination',
  'OutsideScheduleWork',
  'EvidenceReencoded',
  'ClockSkewExceeded',
  'PunchDuringAbsence',
  'LowLocationAccuracy',
  'ApproximateLocationOnly',
  'SelfieQualityLow',
  'SequenceGap',
  'ForeignSite',
  'KioskBurstPunches',
  'NewDeviceLogin',
  'IpLocationMismatch',
  'WeakKeyStorage',
  'TimeUnverifiable',
  'OfflineDelayExceeded',
  'OutOfSequence',
  'ImpossibleTravel',
  'SharedDevice',
  'DeviceMismatch',
  'QrTokenExpired',
  'AnonymizerIp',
  'DeviceIntegrityFailed',
  'DeviceRevokedAfterCapture',
  'KioskRevokedAfterCapture',
  'NewDevice',
  'EvidenceNotReceived',
  'MockLocationDetected',
  'QrTokenReplayed',
  'KioskPinMismatch',
  'FaceMismatch',
  'LivenessFailed',
  'KioskUnmanaged',
] as const;

export type SignalCode = (typeof SIGNAL_CODES)[number];

/** The severities of RN-143, the highest first. */
export const SEVERITIES = ['High', 'Medium', 'Low', 'Info'] as const;

export type Severity = (typeof SEVERITIES)[number];

/** The risks the filter offers: "riesgo Alto/Medio/Bajo" of UX-071 (an informative signal alone never sends a punch to review, RN-144). */
export const FILTER_SEVERITIES = ['High', 'Medium', 'Low'] as const satisfies readonly Severity[];

export type FilterSeverity = (typeof FILTER_SEVERITIES)[number];

/** The categories of 07 `StatusReasonCategory`: why a punch is under review when it has no signal that says it. */
export const REASON_CATEGORIES = [
  'LocationNotVerified',
  'TimeNotVerified',
  'DeviceNotVerified',
  'IdentityNotVerified',
  'OutOfSequence',
  'ManualReview',
] as const;

export type ReasonCategory = (typeof REASON_CATEGORIES)[number];

/** The methods a rule can ask for that the web names (`page.policies.methods`); any other one is "Otro método". */
export const NAMED_METHODS = [
  'RotatingQr',
  'Geofence',
  'FreeLocation',
  'WebIp',
  'SelfieEvidence',
] as const;

export type NamedMethod = (typeof NAMED_METHODS)[number];

/** The types of punch of 07 `PunchType`, by the key of their name (`punch.type`). */
const PUNCH_TYPES = {
  ClockIn: 'clockIn',
  ClockOut: 'clockOut',
  BreakStart: 'breakStart',
  BreakEnd: 'breakEnd',
} as const;

/** Whether a value of the API is one of the names this web knows. */
export const isOneOf = <T extends string>(values: readonly T[], value: string | null): value is T =>
  value !== null && (values as readonly string[]).includes(value);

/**
 * The filters of RF-VER-014 ("filtrable por centro, motivo, fecha y riesgo") over 07 `GET /punch-reviews`, one value each ('' for none). They live in
 * the state of the page, never in its address, as the other lists of the web (SEC-047). The status is always `UnderReview`: the inbox of 07.
 */
export interface ReviewFilters {
  severity: '' | FilterSeverity;
  signal: '' | SignalCode;
  workSiteId: string;
  from: string;
  to: string;
}

export const EMPTY_FILTERS: ReviewFilters = {
  severity: '',
  signal: '',
  workSiteId: '',
  from: '',
  to: '',
};

/** The first and the last business date the API takes (07 §1.5; `BusinessDates` of TimeTracking). */
export const FIRST_DAY = '1970-01-02';
export const LAST_DAY = '9999-12-30';

const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** A rule of the filters the browser checks before asking (the same ones the API answers with 400). */
export type FilterRule = 'dateOutOfRange' | 'toBeforeFrom';

/** The filters that break a rule, in the order of the form; empty when the API would take them. */
export function checkFilters(filters: ReviewFilters): { field: 'from' | 'to'; rule: FilterRule }[] {
  const outOfRange = (date: string) =>
    date !== '' && (!DATE.test(date) || date < FIRST_DAY || date > LAST_DAY);
  const found: { field: 'from' | 'to'; rule: FilterRule }[] = [];
  if (outOfRange(filters.from)) {
    found.push({ field: 'from', rule: 'dateOutOfRange' });
  }

  if (outOfRange(filters.to)) {
    found.push({ field: 'to', rule: 'dateOutOfRange' });
  } else if (filters.from !== '' && filters.to !== '' && filters.to < filters.from) {
    found.push({ field: 'to', rule: 'toBeforeFrom' });
  }

  return found;
}

/** Whether some filter narrows the inbox. */
export const isFiltered = (filters: ReviewFilters) =>
  Object.values(filters).some((value) => value !== '');

/** The query of 07 `GET /punch-reviews` for some filters: the inbox (`UnderReview`) and only what was chosen. */
export function reviewParams(filters: ReviewFilters): PunchReviewsListParams {
  return {
    status: ['UnderReview'],
    ...(filters.severity === '' ? {} : { severity: [filters.severity] }),
    ...(filters.signal === '' ? {} : { signal: [filters.signal] }),
    ...(filters.workSiteId === '' ? {} : { workSiteId: filters.workSiteId }),
    ...(filters.from === '' ? {} : { from: filters.from }),
    ...(filters.to === '' ? {} : { to: filters.to }),
    limit: REVIEW_PAGE_SIZE,
  };
}

/** The key of the pages some filters read. */
export const reviewsKey = (params: PunchReviewsListParams) =>
  [...getPunchReviewsListQueryKey(params), 'pages'] as const;

/**
 * The inbox a page at a time (07 `GET /punch-reviews` with `cursor`, which belongs to the filters that made it). Read again only when the person applies
 * the filters or retries: a reviewer decides on what they see, and a list that moves under them would make them lose their place.
 */
export function usePunchReviews(params: PunchReviewsListParams) {
  return useInfiniteQuery<
    PunchReviewPage,
    ApiProblem,
    InfiniteData<PunchReviewPage, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: reviewsKey(params),
    queryFn: ({ pageParam, signal }) =>
      punchReviewsList(pageParam === null ? params : { ...params, cursor: pageParam }, {
        signal,
      }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * The work sites of the filter, for whoever reads them (07 `GET /work-sites`, Organization.View): all their pages, by name. SUPUESTO: a manager, who
 * does not read the work sites, filters without them; the API already gives them only their team (05 §4.6).
 */
export function useWorkSiteOptions(enabled: boolean) {
  const { query, items } = usePages({
    queryKey: [...getWorkSitesListQueryKey({ limit: PAGE_SIZE }), 'punch-reviews'],
    fetchPage: (cursor, signal) => workSitesList(pageParams({}, cursor), { signal }),
    enabled,
  });
  return {
    // A page that failed stops the reading (`usePages`): the select is no longer busy, and the error says that the rest of the filters still work.
    loading: enabled && !query.isError && (query.isPending || query.hasNextPage),
    failed: query.isError,
    options: items
      .map((site) => ({ value: site.id, label: site.name }))
      .sort((left, right) => left.label.localeCompare(right.label, 'es-MX')),
  };
}

/** A signal in plain words (RF-VER-012), or "Otra señal de riesgo" for a name this web does not know. */
export function signalText(t: Translate, code: string | null): string {
  return isOneOf(SIGNAL_CODES, code)
    ? t(($) => $.riskSignal.code[code])
    : t(($) => $.riskSignal.unknown);
}

/** The risk of a punch in a word: its highest severity (06 ENT-PunchView `MaxSeverity`), "Sin señales" without one. */
export function severityText(t: Translate, severity: string | null): string {
  return isOneOf(SEVERITIES, severity)
    ? t(($) => $.riskSignal.severity[severity])
    : t(($) => $.riskSignal.severity.none);
}

/**
 * Why a punch is under review, in plain words: the category of its status (a failed method, a review reopened), unless one of its signals already says
 * it, and then each of its signals (by their code: whoever reads the inbox reviews that worker, RN-143). A failed method or a reopened review can put a
 * punch under review with no signal of its category (RN-144); a punch with neither says "Sin motivo registrado".
 */
export function reasonTexts(t: Translate, item: PunchReviewItem): string[] {
  const category = item.punch.statusReasonCategory ?? null;
  const signals = item.signals.map((signal) => signalText(t, signal.code));
  const explained = item.signals.some((signal) => signal.category === category);
  if (!isOneOf(REASON_CATEGORIES, category) || explained) {
    return signals.length > 0 ? signals : [t(($) => $.riskSignal.category.none)];
  }

  return [t(($) => $.riskSignal.category[category]), ...signals];
}

/** The methods of the rule of the punch in words, joined with " + " ("Ubicación en la zona del centro + Foto de evidencia"); "Ninguno" without one. */
export function methodText(t: Translate, punch: PunchSummary): string {
  const names = punch.verification.methods.map((result) =>
    isOneOf(NAMED_METHODS, result.method)
      ? t(($) => $.page.policies.methods[result.method as NamedMethod])
      : t(($) => $.page.punchReviews.list.otherMethod),
  );
  return names.length === 0 ? t(($) => $.page.punchReviews.list.noMethod) : names.join(' + ');
}

/** The type of the punch in words ("Entrada"); the code itself for a type this web does not know. */
export function typeText(t: Translate, type: string): string {
  return type in PUNCH_TYPES
    ? t(($) => $.punch.type[PUNCH_TYPES[type as keyof typeof PUNCH_TYPES]])
    : type;
}

/**
 * The day and the time of the punch in the zone of reference of its worker (RN-002), "13/01/2027, 08:57". An estimated time says so (RN-007,
 * "Presentación"): a time the server did not observe is never shown as if it were certified.
 */
export function whenText(t: Translate, punch: PunchSummary): string {
  const zone = punch.local.referenceTimeZone;
  const time = formatTime(punch.occurredAt, zone);
  return t(($) => $.page.punchReviews.list.dateTime, {
    date: formatDate(punch.occurredAt, zone),
    time: isEstimatedTime(punch) ? t(($) => $.time.estimated, { time }) : time,
  });
}

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;

/** How old a punch is (antigüedad, UX-071) at `now`: minutes under an hour, hours under two days, then days; never in the future. */
export function ageText(t: Translate, instant: string, now: number): string {
  const elapsed = Math.max(0, now - Date.parse(instant));
  if (elapsed < MINUTE) {
    return t(($) => $.page.punchReviews.age.now);
  }

  if (elapsed < HOUR) {
    return t(($) => $.page.punchReviews.age.minutes, { count: Math.floor(elapsed / MINUTE) });
  }

  if (elapsed < 2 * DAY) {
    return t(($) => $.page.punchReviews.age.hours, { count: Math.floor(elapsed / HOUR) });
  }

  return t(($) => $.page.punchReviews.age.days, { count: Math.floor(elapsed / DAY) });
}
