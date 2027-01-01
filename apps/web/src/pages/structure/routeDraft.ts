import type {
  ApprovalRouteEscalation,
  ApprovalRouteLevel,
  ApprovalRouteView,
} from '@jornada/api-client';
import { isSubjectKind, type SubjectKind } from './delegation';
import { minutesOf } from './route';

/**
 * The rules of a route as the API checks them (`RouteRules.Validate` and `ApprovalRouteRules.Read` of the module Requests, part 4h-2a): the editor of part
 * 4k-2 only repeats them, so a person sees the mistake before sending; the API checks everything anyway and its 400 goes under each field.
 */

/** The most escalations of a route (RN-203: "máximo 2 escalamientos"; `RouteRules.MaxEscalations`). */
export const MAX_ESCALATIONS = 2;

/** The most hours of a window and the most minutes of a lead the canonical text writes (`RouteJson.MaxDurationComponent`). */
export const MAX_DURATION_COMPONENT = 999_999;

/** The greatest threshold the canonical text writes (`RouteJson.IsWritableThreshold`: a whole number from 0 to `int.MaxValue`). */
export const MAX_THRESHOLD = 2_147_483_647;

/** The key of the policy level 1 of `PunchCorrection` refers to (RN-161; `RouteRules.CorrectionApproverPolicy`). */
export const CORRECTION_POLICY = 'Correction.employee_request_approver';

/** Where an escalation may go (06: `ManagerOfManager` and `HrOfScope`, never a person). */
export const DESTINATIONS = ['ManagerOfManager', 'HrOfScope'] as const;

/** The kinds of scope of a route (06 ENT-ApprovalRoute). */
export const SCOPES = ['Tenant', 'Employer', 'PolicyGroup'] as const;

/** The mandatory levels of each kind (02 §5.3; `RouteRules.Mandatory`): never removed, replaced or given a threshold. */
const MANDATORY: Record<SubjectKind, readonly string[]> = {
  LateArrivalPermission: ['DirectManager'],
  EarlyDeparture: ['DirectManager'],
  HourlyLeave: ['DirectManager'],
  Vacation: ['DirectManager'],
  Leave: ['DirectManager', 'HrOfScope'],
  MedicalLeave: ['HrOfScope'],
  Overtime: ['DirectManager'],
  PunchCorrection: ['PolicyReference'],
  OvertimeRatification: ['DirectManager'],
  Justification: ['DirectManager'],
  WorkModeException: ['DirectManager'],
  BusinessTrip: ['DirectManager'],
};

/** Who may decide the optional level of a kind (`PA-F2-004-44`; `RouteRules.Optional`). */
const OPTIONAL: Partial<Record<SubjectKind, readonly string[]>> = {
  Justification: ['HrOfScope'],
  Vacation: ['HrOfScope'],
  Overtime: ['ManagerOfManager', 'HrOfScope', 'SpecificUser'],
  OvertimeRatification: ['ManagerOfManager', 'HrOfScope', 'SpecificUser'],
};

/** The fact a threshold of a kind names (`RouteRules.Facts`): a kind without one cannot activate its optional level. */
const FACT: Partial<Record<SubjectKind, 'days' | 'minutes'>> = {
  Vacation: 'days',
  Overtime: 'minutes',
  OvertimeRatification: 'minutes',
};

/** The kinds whose escalation may warn before the start asked (`RouteRules.KindsWithLead`). */
const WITH_LEAD: readonly SubjectKind[] = [
  'LateArrivalPermission',
  'EarlyDeparture',
  'HourlyLeave',
];

export const mandatoryOf = (kind: SubjectKind) => MANDATORY[kind];
export const optionalOf = (kind: SubjectKind) => OPTIONAL[kind] ?? [];
export const factOf = (kind: SubjectKind) => FACT[kind] ?? null;
export const hasLead = (kind: SubjectKind) => WITH_LEAD.includes(kind);
/** `MedicalLeave` has no row in RN-203: its notice to HR of the scope, without a window (PA-F2-004-50). */
export const noticeOnly = (kind: SubjectKind) => kind === 'MedicalLeave';

/** What the form holds: text, as the controls give it. */
export interface RouteValues {
  subjectKind: string;
  scopeType: string;
  scopeId: string;
  validFrom: string;
  optional: boolean;
  optionalAssignee: string;
  /** The user of a `SpecificUser` optional level, chosen from the active people of the tenant (part 4k-2c); empty otherwise. */
  optionalUserId: string;
  threshold: string;
  window: string;
  clock: string;
  firstDestination: string;
  secondDestination: string;
  lead: string;
}

const WHOLE = /^\d{1,10}$/;

/** A whole number written in a control (at most ten digits, as a threshold), or null; empty is `empty`. */
function whole(text: string, empty: number | null = null): number | null {
  const trimmed = text.trim();
  if (trimmed === '') {
    return empty;
  }

  return WHOLE.test(trimmed) ? Number(trimmed) : null;
}

/**
 * The minutes of a window written as hours and minutes (`48:00`, `1:30`), or null for any other text. At most six digits of hours: the most the canonical
 * text writes (`RouteJson.MaxDurationComponent`).
 */
export function windowMinutesOf(text: string): number | null {
  const parts = /^(\d{1,6}):([0-5]\d)$/.exec(text.trim());
  return parts === null ? null : Number(parts[1]) * 60 + Number(parts[2]);
}

/** The reasons, by field, the API would refuse the escalation and the levels of these values (the mirror of `RouteRules.Validate`). */
export type RouteIssue =
  | 'thresholdInvalid'
  | 'assigneeMissing'
  | 'userMissing'
  | 'windowInvalid'
  | 'windowZero'
  | 'clockMissing'
  | 'destinationMissing'
  | 'destinationRepeated'
  | 'leadInvalid';

/** The fields of those reasons: the window and the destinations are each one field of two controls. */
export type RouteIssueField =
  | 'optionalAssignee'
  | 'optionalUserId'
  | 'threshold'
  | 'window'
  | 'clock'
  | 'destinations'
  | 'lead';

export function routeIssues(
  kind: SubjectKind,
  values: RouteValues,
): { field: RouteIssueField; issue: RouteIssue }[] {
  const issues: { field: RouteIssueField; issue: RouteIssue }[] = [];
  if (values.optional && factOf(kind) !== null) {
    if (!optionalOf(kind).includes(values.optionalAssignee)) {
      issues.push({ field: 'optionalAssignee', issue: 'assigneeMissing' });
    } else if (values.optionalAssignee === 'SpecificUser' && values.optionalUserId === '') {
      // `RouteRules`: a `SpecificUser` always carries its user, and only it (part 4k-2c).
      issues.push({ field: 'optionalUserId', issue: 'userMissing' });
    }

    const threshold = whole(values.threshold);
    if (threshold === null || threshold > MAX_THRESHOLD) {
      issues.push({ field: 'threshold', issue: 'thresholdInvalid' });
    }
  }

  if (noticeOnly(kind)) {
    return issues;
  }

  const window = windowMinutesOf(values.window);
  if (window === null) {
    issues.push({ field: 'window', issue: 'windowInvalid' });
  } else if (window <= 0) {
    issues.push({ field: 'window', issue: 'windowZero' });
  }

  if (values.clock !== 'Natural' && values.clock !== 'Business') {
    issues.push({ field: 'clock', issue: 'clockMissing' });
  }

  const destinations = destinationsOf(values);
  if (destinations.length === 0) {
    issues.push({ field: 'destinations', issue: 'destinationMissing' });
  } else if (
    destinations.length > MAX_ESCALATIONS ||
    new Set(destinations).size !== destinations.length
  ) {
    issues.push({ field: 'destinations', issue: 'destinationRepeated' });
  }

  if (hasLead(kind)) {
    const lead = whole(values.lead, 0);
    if (lead === null || lead > MAX_DURATION_COMPONENT) {
      issues.push({ field: 'lead', issue: 'leadInvalid' });
    }
  }

  return issues;
}

/** The destinations chosen, in order (the first, then the second, if any). */
const destinationsOf = (values: RouteValues) =>
  [values.firstDestination, values.secondDestination].filter((one) => one !== '');

/** A window in the canonical text of the API (`PT48H`, `PT1H30M`, `PT90M` read back as `PT1H30M`). */
function windowText(minutes: number): string {
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  return `PT${hours > 0 ? `${String(hours)}H` : ''}${rest > 0 || hours === 0 ? `${String(rest)}M` : ''}`;
}

/** The levels of a kind with the values of the form: its mandatory levels, then the optional one when it is active (never fewer than one). */
export function levelsOf(kind: SubjectKind, values: RouteValues): ApprovalRouteLevel[] {
  const levels: ApprovalRouteLevel[] = mandatoryOf(kind).map((assignee, index) => ({
    level: index + 1,
    assignee,
    userId: null,
    policy: assignee === 'PolicyReference' ? CORRECTION_POLICY : null,
    when: null,
  }));
  const fact = factOf(kind);
  if (values.optional && fact !== null) {
    levels.push({
      level: levels.length + 1,
      assignee: values.optionalAssignee,
      userId: values.optionalAssignee === 'SpecificUser' ? values.optionalUserId : null,
      policy: null,
      when: { [fact]: { gt: Number(values.threshold.trim()) } },
    });
  }

  return levels;
}

/** The escalation of a kind with the values of the form: the notice of `MedicalLeave`, or the window, its clock, the destinations and the lead. */
export function escalationOf(kind: SubjectKind, values: RouteValues): ApprovalRouteEscalation {
  if (noticeOnly(kind)) {
    return {
      mode: 'NoticeOnly',
      window: null,
      clock: null,
      destinations: null,
      leadBeforeStart: null,
      notify: 'HrOfScope',
    };
  }

  const lead = whole(values.lead);
  return {
    mode: 'Escalation',
    window: windowText(windowMinutesOf(values.window) ?? 0),
    clock: values.clock,
    destinations: destinationsOf(values),
    leadBeforeStart: hasLead(kind) && lead !== null ? `PT${String(lead)}M` : null,
    notify: null,
  };
}

/** The values of a new route: nothing chosen yet. */
export const emptyValues: RouteValues = {
  subjectKind: '',
  scopeType: '',
  scopeId: '',
  validFrom: '',
  optional: false,
  optionalAssignee: '',
  optionalUserId: '',
  threshold: '',
  window: '',
  clock: '',
  firstDestination: '',
  secondDestination: '',
  lead: '',
};

/** How many mandatory levels a kind has; zero for a kind this web does not know. */
export const mandatoryCount = (kind: string) =>
  (MANDATORY as Partial<Record<string, readonly string[]>>)[kind]?.length ?? 0;

/**
 * What the editor leaves to the list once the API saved it: that it was saved, or that it was saved already and its answer was lost. Neutral, with no
 * name nor id of the route (part 4k-3, recommendation of the authorized assistant of Eduardo, comment 8260033446 of #603): the history outlives the
 * epoch of the session (the router is outside the tree of each epoch), so it never carries a label of a tenant; and the list consumes it once.
 */
export type RouteSaved = 'saved' | 'before' | 'equivalent' | 'equivalentLater' | 'unchanged';

export function routeSavedOf(state: unknown): RouteSaved | null {
  const saved =
    typeof state === 'object' && state !== null
      ? (state as { routeSaved?: unknown }).routeSaved
      : undefined;
  return saved === 'saved' ||
    saved === 'before' ||
    saved === 'equivalent' ||
    saved === 'equivalentLater' ||
    saved === 'unchanged'
    ? saved
    : null;
}

/** Without the canonical absent members (the API does not write a null), to compare what is sent with what the API keeps. */
export const canonical = (value: unknown) =>
  JSON.stringify(value, (_key, member: unknown) => (member === null ? undefined : member));

/**
 * The values of the form for the next version of a route (part 4k-2b): the levels and the escalation of the version it replaces, and an empty first
 * day, which the person writes and the API decides (`SUPUESTO` 247). Null when the form would not write them back exactly as they are: a kind this
 * web does not know or anything else this form does not edit; nothing of a version is dropped or changed without the person seeing it. The user of a
 * `SpecificUser` level comes back as it is; whether the session may see and choose it is decided by `preloadOf` (part 4k-2c, `SUPUESTO` 251).
 */
export function valuesOf(view: ApprovalRouteView): RouteValues | null {
  if (!isSubjectKind(view.subjectKind)) {
    return null;
  }

  const kind = view.subjectKind;
  const optional = view.levels[mandatoryOf(kind).length];
  const threshold = Object.values(optional?.when ?? {})[0]?.gt;
  // The API leaves an absent member out of its answer: undefined here, as a null.
  const { window, clock, destinations, leadBeforeStart } = view.escalation;
  const minutes = minutesOf(window ?? '');
  const lead = minutesOf(leadBeforeStart ?? '');
  const values: RouteValues = {
    subjectKind: kind,
    scopeType: view.scopeType,
    scopeId: view.scopeId ?? '',
    validFrom: '',
    optional: optional !== undefined,
    optionalAssignee: optional?.assignee ?? '',
    optionalUserId: optional?.userId ?? '',
    threshold: threshold === undefined || threshold === null ? '' : String(threshold),
    window:
      minutes === null
        ? ''
        : `${String(Math.floor(minutes / 60))}:${String(minutes % 60).padStart(2, '0')}`,
    clock: clock ?? '',
    firstDestination: destinations?.[0] ?? '',
    secondDestination: destinations?.[1] ?? '',
    lead: lead === null ? '' : String(lead),
  };
  return canonical(levelsOf(kind, values)) === canonical(view.levels) &&
    canonical(escalationOf(kind, values)) === canonical(view.escalation)
    ? values
    : null;
}
