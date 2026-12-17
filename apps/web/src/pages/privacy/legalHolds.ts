import type { ApiProblem, LegalHoldView, LegalHoldsListParams } from '@jornada/api-client';
import { mayHaveArrived } from '../../app/idempotency';

/** The tab "Retención por litigio" of UX-099 (09 §3.5: "Privacidad: ARCO y retención", under Configuración). */
export const LEGAL_HOLDS = '/configuracion/privacidad/retencion-por-litigio';

/** The page of UX-099: today it opens its only tab (`App.tsx`). */
export const PRIVACY = '/configuracion/privacidad';

/** Who reads the holds (07 §2.3: `Retention.View`, HR and the auditor in their scope, the administrator in the whole tenant). */
export const VIEW_PERMISSION = 'Retention.View';

/**
 * Who places a hold (`LegalHold.Manage`, 33d): the administrator, and HR only with an explicit grant, which the session does not tell apart, so the web
 * shows the action to both and the API answers 404 to HR until the grants exist (SUPUESTO of part 33j-3).
 */
export const PLACE_PERMISSION = 'LegalHold.Manage';

/** Who releases one (07: `POST /legal-holds/{id}/release`, "ADM — reauth"; `Retention.Manage`, only the administrator). */
export const RELEASE_PERMISSION = 'Retention.Manage';

/** The kinds of scope of 06 ENT-LegalHold, from the narrowest to the widest, by the exact names the API reads. */
export const SCOPE_TYPES = ['Employee', 'WorkSite', 'Employer', 'Tenant'] as const;

export type ScopeType = (typeof SCOPE_TYPES)[number];

/** The states of a hold (06 ENT-LegalHold `Status`). */
export const STATUSES = ['Active', 'Released'] as const;

export type HoldStatus = (typeof STATUSES)[number];

/**
 * The categories of data a hold freezes (06 ENT-RetentionPolicy `DataCategory`, `Compliance.Contracts.Retention.DataCategory`), in their order, which is
 * also the order the API answers them in. A hold names at least one (D56): none is chosen beforehand.
 */
export const CATEGORIES = [
  'TimeRecord',
  'Requests',
  'Location',
  'Selfie',
  'Network',
  'RiskSignals',
  'HealthDocuments',
  'Audit',
  'Account',
  'Notifications',
] as const;

export type Category = (typeof CATEGORIES)[number];

/** The longest case reference (06 ENT-LegalHold `CaseReference` nvc(120); the API measures it without the spaces of its ends). */
export const CASE_REFERENCE_MAX = 120;

/** The longest reason of a hold and of its release (06 `Reason` and `ReleaseReason` nvc(400)). */
export const REASON_MAX = 400;

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** The words of the address for the filters of the list, so a link names them in Spanish. */
const STATUS_SLUGS: Record<HoldStatus, string> = { Active: 'activos', Released: 'levantados' };

const SCOPE_SLUGS: Record<ScopeType, string> = {
  Employee: 'trabajador',
  WorkSite: 'centro',
  Employer: 'razon-social',
  Tenant: 'organizacion',
};

/** The names of the filters in the address. */
export const PARAM = { status: 'estado', scope: 'alcance', subject: 'sujeto' } as const;

/** The filters of the list that the API offers (07: GET /legal-holds with `status`, `scopeType` and `scopeId`). */
export interface HoldFilters {
  status: HoldStatus | null;
  scopeType: ScopeType | null;
  /** One worker, work site or employer: only with its kind, never with the whole tenant (it has a single subject, its own). */
  scopeId: string | null;
}

export const NO_FILTERS: HoldFilters = { status: null, scopeType: null, scopeId: null };

function fromSlug<T extends string>(slugs: Record<T, string>, value: string | null): T | null {
  const found = (Object.keys(slugs) as T[]).find((key) => slugs[key] === value);
  return found ?? null;
}

/**
 * The filters an address says, checked: an unknown word is left out, and a subject that is not a GUID or comes without its kind (or with the whole
 * tenant) too, so the list never asks what the API would answer 400 to. Whatever the address says, the API decides what the person reads.
 */
export function filtersFromSearch(search: URLSearchParams): HoldFilters {
  const status = fromSlug(STATUS_SLUGS, search.get(PARAM.status));
  const scopeType = fromSlug(SCOPE_SLUGS, search.get(PARAM.scope));
  const subject = search.get(PARAM.subject);
  const scopeId =
    scopeType !== null && scopeType !== 'Tenant' && subject !== null && GUID.test(subject)
      ? subject.toLowerCase()
      : null;
  return { status, scopeType, scopeId };
}

/** The address of some filters: only those given, always in the same order. */
export function searchOf(filters: HoldFilters): URLSearchParams {
  const search = new URLSearchParams();
  if (filters.status !== null) {
    search.set(PARAM.status, STATUS_SLUGS[filters.status]);
  }

  if (filters.scopeType !== null) {
    search.set(PARAM.scope, SCOPE_SLUGS[filters.scopeType]);
    if (filters.scopeId !== null && filters.scopeType !== 'Tenant') {
      search.set(PARAM.subject, filters.scopeId);
    }
  }

  return search;
}

/** The address of the list with the holds of one subject (the link of a detail, and where a placement that lost its answer sends the person). */
export function subjectLink(scopeType: string, scopeId: string | null): string {
  const type = SCOPE_TYPES.find((known) => known === scopeType) ?? null;
  const search = searchOf({
    status: null,
    scopeType: type,
    scopeId: type === 'Tenant' ? null : scopeId,
  });
  const text = search.toString();
  return text === '' ? LEGAL_HOLDS : `${LEGAL_HOLDS}?${text}`;
}

/** The params of the list for some filters (without the page, which `pageParams` adds). */
export function listParams(filters: HoldFilters): LegalHoldsListParams {
  const params: LegalHoldsListParams = {};
  if (filters.status !== null) {
    params.status = filters.status;
  }

  if (filters.scopeType !== null) {
    params.scopeType = filters.scopeType;
    if (filters.scopeId !== null) {
      params.scopeId = filters.scopeId;
    }
  }

  return params;
}

/** The period of a hold, as the list says it: every day, from a day, until a day, or both (inclusive, 06 ENT-LegalHold). */
export type Period =
  | { kind: 'all' }
  | { kind: 'since'; from: string }
  | { kind: 'until'; to: string }
  | { kind: 'between'; from: string; to: string };

export function periodOf(hold: Pick<LegalHoldView, 'periodFrom' | 'periodTo'>): Period {
  if (hold.periodFrom !== null && hold.periodTo !== null) {
    return { kind: 'between', from: hold.periodFrom, to: hold.periodTo };
  }

  if (hold.periodFrom !== null) {
    return { kind: 'since', from: hold.periodFrom };
  }

  return hold.periodTo !== null ? { kind: 'until', to: hold.periodTo } : { kind: 'all' };
}

/**
 * Why a placement or a release did not go through, from the answer of the API (33d: `LegalHoldEndpoints`, the middlewares of `Idempotency-Key` and
 * `If-Match`):
 *
 * - no connection or a 5xx: the API may have done it before its answer was lost (07 §1.4, `mayHaveArrived`), so it is never said as "not done";
 * - 401: the authentication went past its window (07 §2.2), nothing was written;
 * - 400: a field the API refused, said on its field when it names one;
 * - 403: no permission; 404: the hold, or the subject of a new one, does not exist in the tenant or is out of reach (the same answer for both, 07 §1.3);
 * - 409 `RetentionBusy`: another operation of retention of the tenant holds the lock; 409 `InvalidStateTransition`: the hold is no longer active;
 *   another 409 with `Retry-After`: the first request of the same key is still running; without it, that request was already done and its answer lost;
 * - 412: the hold changed since it was read; 428: the request lacked `If-Match` or `Idempotency-Key` (a fault of the web, never of the person);
 * - anything else (a 422 `IdempotencyKeyReused`), with its support code.
 */
export type HoldFailure =
  | 'unreachable'
  | 'reauth'
  | 'invalid'
  | 'forbidden'
  | 'notFound'
  | 'busy'
  | 'released'
  | 'running'
  | 'applied'
  | 'changed'
  | 'precondition'
  | 'other';

export function holdFailureOf(error: ApiProblem): HoldFailure {
  if (mayHaveArrived(error)) {
    return 'unreachable';
  }

  switch (error.status) {
    case 401:
      return 'reauth';
    case 400:
      return 'invalid';
    case 403:
      return 'forbidden';
    case 404:
      return 'notFound';
    case 409:
      if (error.code === 'RetentionBusy') {
        return 'busy';
      }

      if (error.code === 'InvalidStateTransition') {
        return 'released';
      }

      return error.retryAfter === null ? 'applied' : 'running';
    case 412:
      return 'changed';
    case 428:
      return 'precondition';
    default:
      return 'other';
  }
}

/**
 * Whether the list is read again after a failure: what the hold is now (it changed, it was released, it is gone), whether the operation happened after
 * all (an answer that was lost), or what the web lacked to ask again (428: the `ETag` of the list it read).
 */
export function readsAgainAfter(failure: HoldFailure): boolean {
  return (
    failure === 'unreachable' ||
    failure === 'notFound' ||
    failure === 'released' ||
    failure === 'applied' ||
    failure === 'changed' ||
    failure === 'precondition'
  );
}

/** The fields of a new hold the API reports errors on (07 §1.3 `errors`), as the API names them. */
export const DRAFT_FIELDS = [
  'scopeType',
  'scopeId',
  'categories',
  'periodFrom',
  'periodTo',
  'caseReference',
  'reason',
] as const;

export type DraftField = (typeof DRAFT_FIELDS)[number];

/** The errors of a 400 on the fields of the form, joined per field; the rest of the body (or none) is left to the error state. */
export function fieldErrors(error: ApiProblem): { field: DraftField; message: string }[] {
  if (error.status !== 400) {
    return [];
  }

  return Object.entries(error.problem.errors ?? {}).flatMap(([key, messages]) => {
    const field = DRAFT_FIELDS.find((known) => known === key);
    return field === undefined ? [] : [{ field, message: messages.join(' ') }];
  });
}

/** Two ids, whatever case each was written in (the API writes them in lower case; an address may not). */
export const sameId = (left: string | null, right: string | null): boolean =>
  left !== null && right !== null && left.toLowerCase() === right.toLowerCase();
