import {
  correctionsList,
  getCorrectionsListQueryKey,
  type ApiProblem,
  type CorrectionDetail,
  type CorrectionPage,
  type CorrectionsListParams,
  type CorrectionSummary,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { formatLocalDate, type StatusBadgeProps, type StatusLabelKey } from '@jornada/ui-web';
import { useInfiniteQuery, type InfiniteData } from '@tanstack/react-query';
import { keyFromSelector } from 'i18next';
import type { useTranslation } from 'react-i18next';
import { mayHaveArrived, sameKeyConflict } from '../../app/idempotency';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { CORRECTION_REASONS } from '../reviews/invalidation';
import { isOneOf, typeText } from '../reviews/punchReviews';
import { WORKDAYS_PERMISSION, employeeDayPath } from '../workdays/workdays';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The path of UX-072 "Correcciones y disputas" (09 §3.5: "Asistencia — … Correcciones y disputas (UX-072)"). */
export const CORRECTIONS_PATH = '/asistencia/correcciones';

/** The page of one correction: its id is the only thing in the address (SEC-047). */
export const correctionPath = (correctionId: string) =>
  `${CORRECTIONS_PATH}/${encodeURIComponent(correctionId)}`;

/** "Nueva corrección" of UX-072 (09 UX-072: the worker and the workday, then the sheet of UX-055; BLK-F1-022 part 22d). */
export const NEW_CORRECTION_PATH = `${CORRECTIONS_PATH}/nueva`;

/**
 * The sheet "Proponer corrección" of a day of UX-055 (09 F-10), and "Nueva propuesta" of UX-072 with the correction it replaces (`?reemplaza=`). Only ids
 * and dates go in the address (SEC-047).
 */
export const proposalPath = (employeeId: string, date: string, replaces: string | null = null) =>
  `${employeeDayPath(employeeId, date)}/proponer${replaces === null ? '' : `?reemplaza=${encodeURIComponent(replaces)}`}`;

/** A change proposed to the worker (09 §3.2: `/mi/correcciones/{id}`, UX-023), where N-07, N-08 and N-10 lead (`PA-021-16`). */
export const myCorrectionPath = (correctionId: string) =>
  `/mi/correcciones/${encodeURIComponent(correctionId)}`;

/** The answers of the worker to a proposal (07 `accept`, `reject`): Correction.RespondOwn, over themselves only (column S). */
export const RESPOND_PERMISSION = 'Correction.RespondOwn';

/** The permission the API reads the corrections of others with (07 `GET /corrections`, `GET /corrections/{correctionId}`). */
export const VIEW_PERMISSION = 'Correction.View';

/** HR and the administration: whoever resolves without the agreement of the worker (07 `POST /corrections/{correctionId}/resolve`, RN-164). */
export const RESOLVE_PERMISSION = 'Correction.Resolve';

/** Whoever proposes and withdraws over others (07 `POST /corrections/{correctionId}/withdraw`). */
export const PROPOSE_PERMISSION = 'Correction.Propose';

/** The corrections of a page: the size 07 §1.5 gives a page by default; "Cargar más" brings the rest. */
export const CORRECTION_PAGE_SIZE = 50;

/** The justification of a resolution without agreement: at least 30 characters (09 UX-072) and at most 1,000 (07, 06 ENT-PunchNote). */
export const JUSTIFICATION_MIN = 30;
export const JUSTIFICATION_MAX = 1000;

/**
 * The evidence described in words (07: `evidenceText`, required while there are no attachments, `PA-019-2` = b), at most 1,000 characters. SUPUESTO: at
 * least 10, as the text of a reason of the catalogue (`REASON_MIN`): the API asks only for a text that is not empty.
 */
export const EVIDENCE_MIN = 10;
export const EVIDENCE_MAX = 1000;

/** The origins of the employer (07 `CorrectionOrigin`): a proposal that waits for the worker; `Employee` is a request of the worker. */
export const EMPLOYER_ORIGINS = ['Manager', 'Hr', 'Objection'] as const;

/**
 * The tabs of UX-072 that the API can tell apart (07 `GET /corrections?status=&origin=`), in the order of 09. "No aceptadas" is a proposal of the employer
 * that the worker rejected: a request of the worker rejected by whoever approves it is also `Rejected`, but it is no disagreement of the worker.
 * "Solicitadas por trabajadores" are the requests that wait for approval (read only: they are approved in the inbox of approvals). "Lotes" has no API
 * yet (RF-COR-006, BLK-F2-012).
 */
export const TABS = [
  { id: 'waiting', slug: 'esperando', status: ['PendingEmployee'], origin: null },
  { id: 'rejected', slug: 'no-aceptadas', status: ['Rejected'], origin: EMPLOYER_ORIGINS },
  { id: 'noResponse', slug: 'sin-respuesta', status: ['NoResponse'], origin: null },
  { id: 'disputed', slug: 'en-disputa', status: ['EmployerResolved'], origin: null },
  { id: 'requested', slug: 'solicitadas', status: ['PendingApproval'], origin: ['Employee'] },
] as const;

export type Tab = (typeof TABS)[number];

/** The tab of the address (`?pestana=`); the first one without it or with one this web does not know. */
export const tabOf = (slug: string | null): Tab => TABS.find((tab) => tab.slug === slug) ?? TABS[0];

/** The query of 07 for a tab: its statuses, its origins and the first page. */
export const tabParams = (tab: Tab): CorrectionsListParams => ({
  status: [...tab.status],
  ...(tab.origin === null ? {} : { origin: [...tab.origin] }),
  limit: CORRECTION_PAGE_SIZE,
});

/** The key of the pages of a tab; the counter of the tab and its list share it. */
export const correctionsKey = (params: CorrectionsListParams) =>
  [...getCorrectionsListQueryKey(params), 'pages'] as const;

/** The first element of every key of the lists of corrections, to read them all again after an action. */
export const CORRECTIONS_ROOT = getCorrectionsListQueryKey()[0];

/** The corrections of a tab a page at a time (07 `GET /corrections` with `cursor`, which belongs to the filters that made it). */
export function useCorrections(params: CorrectionsListParams) {
  return useInfiniteQuery<
    CorrectionPage,
    ApiProblem,
    InfiniteData<CorrectionPage, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: correctionsKey(params),
    queryFn: ({ pageParam, signal }) =>
      correctionsList(pageParam === null ? params : { ...params, cursor: pageParam }, { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/** The kinds of 07 `CorrectionKind`. */
const KINDS = [
  'AddPunch',
  'ChangeTime',
  'ChangeType',
  'InvalidatePunch',
  'ReassignWorkdayDate',
] as const;

/** What a correction changes, in words; "Otro cambio" for a kind this web does not know. */
export function kindText(t: Translate, kind: string): string {
  return isOneOf(KINDS, kind)
    ? t(($) => $.page.corrections.kind[kind])
    : t(($) => $.page.corrections.kind.other);
}

const ORIGINS = ['Employee', 'Manager', 'Hr', 'Objection'] as const;

/** Where a correction comes from, in words. */
export function originText(t: Translate, origin: string): string {
  return isOneOf(ORIGINS, origin)
    ? t(($) => $.page.corrections.origin[origin])
    : t(($) => $.page.corrections.origin.other);
}

/** A reason of the catalogue in words (`correction.reason`); its code for one this web does not know. */
export function reasonText(t: Translate, code: string): string {
  return isOneOf(CORRECTION_REASONS, code) ? t(($) => $.correction.reason[code]) : code;
}

const EVENTS = [
  'Proposed',
  'Requested',
  'ApprovedAsIs',
  'ApprovedWithChanges',
  'Accepted',
  'Rejected',
  'CounterProposed',
  'NoResponse',
  'Withdrawn',
  'EmployerResolved',
] as const;

/** A step of the timeline of a correction in words (07 `CorrectionEventType`). */
export function eventText(t: Translate, eventType: string): string {
  return isOneOf(EVENTS, eventType)
    ? t(($) => $.page.corrections.timeline.event[eventType])
    : t(($) => $.page.corrections.timeline.event.other);
}

/**
 * The badge of a status (icon and word, never color alone, 09 §2.4), as the day of 22b shows it: waiting, applied, in dispute, or closed without
 * applying. A request of the worker rejected by whoever approves it says "Rechazada", never "No aceptada por el trabajador".
 */
export function statusLook(
  status: string,
  origin: string,
): { status: StatusBadgeProps['status']; label: StatusLabelKey } {
  switch (status) {
    case 'PendingEmployee':
      return {
        status: 'pending',
        label: keyFromSelector(($) => $.correction.status.pendingEmployee),
      };
    case 'PendingApproval':
      return {
        status: 'pending',
        label: keyFromSelector(($) => $.correction.status.pendingApproval),
      };
    case 'Accepted':
      return { status: 'corrected', label: keyFromSelector(($) => $.correction.status.accepted) };
    case 'EmployerResolved':
      return {
        status: 'dispute',
        label: keyFromSelector(($) => $.correction.status.employerResolved),
      };
    case 'Rejected':
      return origin === 'Employee'
        ? { status: 'invalid', label: keyFromSelector(($) => $.request.status.rejected) }
        : { status: 'invalid', label: keyFromSelector(($) => $.correction.status.rejected) };
    case 'NoResponse':
      return { status: 'invalid', label: keyFromSelector(($) => $.correction.status.noResponse) };
    case 'Withdrawn':
      return { status: 'invalid', label: keyFromSelector(($) => $.correction.status.withdrawn) };
    default:
      return { status: 'invalid', label: keyFromSelector(($) => $.page.corrections.unknownStatus) };
  }
}

const WALL = /^(\d{4}-\d{2}-\d{2})T(\d{2}:\d{2})/;

/**
 * A time of the API in the zone of the workday (07 `OffsetDateTime`, `2027-01-15T09:00:00.000-06:00`) as its wall clock says it: "09:00", and with its
 * date when it is not the workday ("09:00 del 16/01/2027"). Never through the zone of the browser. An estimated time says so in its text (RN-007, D50).
 */
export function wallTimeText(
  t: Translate,
  referenceTime: string,
  workdayDate: string,
  estimated: boolean,
): string {
  const match = WALL.exec(referenceTime);
  if (match === null) {
    return referenceTime;
  }

  const [, date = '', clock = ''] = match;
  const time =
    date === workdayDate
      ? clock
      : t(($) => $.page.corrections.values.timeOnDate, {
          time: clock,
          date: formatLocalDate(date),
        });
  return estimated ? t(($) => $.time.estimated, { time }) : time;
}

/** A value of a punch: its type and its time ("Salida 18:00"), the time estimated when the caller knows it is. */
export function punchValueText(
  t: Translate,
  value: { punchType: string; referenceTime: string },
  workdayDate: string,
  estimated: boolean,
): string {
  return t(($) => $.page.corrections.values.punch, {
    type: typeText(t, value.punchType),
    time: wallTimeText(t, value.referenceTime, workdayDate, estimated),
  });
}

/**
 * What a correction proposes, in words. A proposed time is declared by whoever proposes it, so it is always "(estimada)" (RN-007; D50: the server never
 * observed it), whatever it replaces.
 */
export function proposedText(
  t: Translate,
  correction: Pick<
    CorrectionSummary,
    'kind' | 'workdayDate' | 'original' | 'proposed' | 'proposedLocal'
  >,
): string {
  const { proposed, proposedLocal, workdayDate, original } = correction;
  const type = proposed.punchType ?? original?.punchType ?? null;
  switch (correction.kind) {
    case 'InvalidatePunch':
      return t(($) => $.page.corrections.values.invalidate);
    case 'ReassignWorkdayDate':
      return proposed.workdayDate === null
        ? t(($) => $.page.corrections.values.unknown)
        : t(($) => $.page.corrections.values.reassign, {
            date: formatLocalDate(proposed.workdayDate),
          });
    case 'ChangeType':
      return type === null
        ? t(($) => $.page.corrections.values.unknown)
        : t(($) => $.page.corrections.values.type, { type: typeText(t, type) });
    default:
      return proposedLocal === null || type === null
        ? t(($) => $.page.corrections.values.unknown)
        : punchValueText(
            t,
            { punchType: type, referenceTime: proposedLocal.referenceTime },
            workdayDate,
            true,
          );
  }
}

/** The fields of a detail that `proposedText` reads as it reads a row of the list. */
export const proposalOf = (correction: CorrectionDetail) => ({
  kind: correction.kind,
  workdayDate: correction.workdayDate,
  original: correction.punch?.original ?? null,
  proposed: correction.proposed,
  proposedLocal: correction.proposedLocal,
});

/** An instant of the API in the zone of reference of the page ("10/12/2026 18:05"), as the other lists of HR say theirs. */
export function instantText(t: Translate, instant: string): string {
  return t(($) => $.page.corrections.dateTime, {
    date: formatDate(instant, REFERENCE_ZONE),
    time: formatTime(instant, REFERENCE_ZONE),
  });
}

/** The actions of HR on a correction (RN-164, RN-187), from its state and the permissions the session holds over others. */
export interface CorrectionActions {
  /** "Aplicar sin acuerdo" (07 `POST /corrections/{correctionId}/resolve`). */
  resolve: boolean;
  /** "Retirar" (07 `POST /corrections/{correctionId}/withdraw`). */
  withdraw: boolean;
}

/**
 * What HR may do with a correction (RN-187): a proposal of the employer that the worker rejected or did not answer waits for HR, who withdraws it or
 * applies it without agreement, one at a time. Only for whoever the API lets (07: `Correction.Resolve`, HR and the administration; the withdrawal also with
 * `Correction.Propose`), so no button leads to a 403 for lack of permission; the API decides anyway (the scope, a conflict of interest, a counterproposal
 * that still waits).
 */
export function actionsFor(
  correction: { status: string; origin: string },
  permissionsOverOthers: ReadonlySet<string>,
): CorrectionActions {
  const awaitsHr =
    (correction.status === 'Rejected' || correction.status === 'NoResponse') &&
    correction.origin !== 'Employee';
  const resolves = awaitsHr && permissionsOverOthers.has(RESOLVE_PERMISSION);
  return {
    resolve: resolves,
    withdraw: resolves && permissionsOverOthers.has(PROPOSE_PERMISSION),
  };
}

/** What proposing a correction asks for over others: the permission of the proposal, the one of the route of 07 and the read of the day of UX-055. */
export const PROPOSAL_PERMISSIONS = [PROPOSE_PERMISSION, 'Correction.Create', WORKDAYS_PERMISSION];

/** "Nueva corrección" of UX-072 also searches the worker (07 `GET /employees`, Organization.Manage: HR and the administration). */
export const NEW_CORRECTION_PERMISSIONS = [...PROPOSAL_PERMISSIONS, 'Organization.Manage'];

/**
 * "Nueva propuesta" (09 UX-072, F-10 "RH hace nueva propuesta"; RN-164): a proposal of the employer that the worker rejected or did not answer, for HR
 * that may also propose (07 `POST /corrections`, Correction.Propose and Correction.Create) and read the day it is proposed on (Punch.View). 07 lets the
 * new one take the place of the old one only for HR (RN-187), hence `Correction.Resolve` as for the other actions.
 */
export function proposesAgain(
  correction: { status: string; origin: string },
  permissionsOverOthers: ReadonlySet<string>,
): boolean {
  return (
    actionsFor(correction, permissionsOverOthers).resolve &&
    PROPOSAL_PERMISSIONS.every((permission) => permissionsOverOthers.has(permission))
  );
}

/** Why an action was not done, or why its answer is not known (07 API-Corrections, §1.4). */
export type ActionFailure =
  | 'offline'
  | 'serverError'
  | 'reauth'
  | 'ownRecord'
  | 'forbidden'
  | 'gone'
  | 'running'
  | 'applied'
  | 'state'
  | 'notApplicable'
  | 'busy'
  | 'invalid'
  | 'failed';

/** The failure of an answer of the API to "Aplicar sin acuerdo" or "Retirar". */
export function actionFailure(error: ApiProblem): ActionFailure {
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
      return error.code === 'ConflictOfInterest' ? 'ownRecord' : 'forbidden';
    case 404:
      return 'gone';
    case 400:
      return 'invalid';
    case 409:
      switch (error.code) {
        case 'InvalidStateTransition':
          return 'state';
        case 'CorrectionNotApplicable':
          return 'notApplicable';
        case 'PunchBusy':
          return 'busy';
        default:
          return 'failed';
      }
    default:
      return 'failed';
  }
}

/**
 * Whether the same body goes again with its key: the answer was lost (`offline`, `serverError`), the first request still runs, or another change of the
 * worker was being recorded. Anything else is an answer, and the next attempt is another operation.
 */
export const keepsAttempt = (failure: ActionFailure) =>
  failure === 'offline' || failure === 'serverError' || failure === 'running' || failure === 'busy';

/** Whether a failure shows its support code: one the page cannot explain. */
export const showsSupportCode = (failure: ActionFailure) =>
  failure === 'failed' || failure === 'serverError';
