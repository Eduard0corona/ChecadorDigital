import {
  approvalRoutesList,
  getApprovalRoutesListQueryKey,
  type ApprovalRouteEscalation,
  type ApprovalRouteLevel,
  type ApprovalRouteView,
} from '@jornada/api-client';
import { formatDuration } from '@jornada/i18n';
import { formatLocalDate } from '@jornada/ui-web';
import { useTranslation } from 'react-i18next';
import { useHoldsOverOthers } from '../../app/session';
import { lastDayOf } from '../schedules/AssignmentsPage';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import { levelLabel, useTargetNames, type Target } from '../schedules/targets';
import { isSubjectKind } from './delegation';
import { STRUCTURE } from './department';

type Translate = ReturnType<typeof useTranslation>['t'];

/** Where the routes of approval are read (UX-094, "Rutas"; BLK-F2-004 part 4k-1). */
export const ROUTES = `${STRUCTURE}/rutas`;

/** Where a new route is created (UX-094, "Rutas"; BLK-F2-004 part 4k-2). */
export const NEW_ROUTE = `${ROUTES}/nueva`;

/** Where the next version of the series of a version is written (UX-094, "Nueva versión"; BLK-F2-004 part 4k-2b). */
export const nextVersionPath = (routeId: string) => `${ROUTES}/${routeId}/version`;

/** The permission of `GET /approval-routes` (07 API-Admin-Policies, "ADM"; `SUPUESTO` 151 of the note): the administrator only. */
export const ROUTE_PERMISSION = 'Policy.Configure';

/**
 * The permissions of the simulator: `GET /employees/{id}/approval-preview` asks for Approval.Reassign (`SUPUESTO` 160) and finding the person asks for
 * Organization.Manage (07: GET /employees), as the form of a new delegation.
 */
export const PREVIEW_PERMISSIONS = ['Approval.Reassign', 'Organization.Manage'] as const;

/**
 * What the person reaches in "Rutas" (UX-094; BLK-F2-004 part 4k-3, `PA-F2-004-68` (b), recommendation of the authorized assistant of Eduardo, comment
 * 8252457844 of #601): `lists` reads the list and writes (Policy.Configure, as before) and `simulates` asks "¿A quién llegaría?" (both permissions of
 * the simulator over others, `SUPUESTO` 229). HR with both simulates without the list. The tab and the page are for whoever has either; the API decides
 * anyway (403, and 404 outside the scope of Approval.Reassign).
 */
export function useRoutesAccess(): { lists: boolean; simulates: boolean } {
  const lists = useHoldsOverOthers(ROUTE_PERMISSION);
  const reassigns = useHoldsOverOthers(PREVIEW_PERMISSIONS[0]);
  const findsPeople = useHoldsOverOthers(PREVIEW_PERMISSIONS[1]);
  return { lists, simulates: reassigns && findsPeople };
}

/**
 * Every version of every route (07: `GET /approval-routes`, all its pages), in the order of the API: by kind, scope, first day and id. Its key starts
 * with the key of the list, so the editor (part 4k-2) invalidates it.
 */
export function useAllRoutes() {
  return usePages<ApprovalRouteView>({
    queryKey: [...getApprovalRoutesListQueryKey({ limit: PAGE_SIZE }), 'all'],
    fetchPage: (cursor, signal) => approvalRoutesList(pageParams({}, cursor), { signal }),
  });
}

/** The versions of one route (a kind at a scope), in the order the API gave them. */
export interface RouteSeries {
  key: string;
  subjectKind: string;
  scopeType: string;
  scopeId: string | null;
  versions: ApprovalRouteView[];
}

/**
 * The version a next version replaces: the last one of the series of the version `routeId` names (the one without an end, or the greatest number),
 * since `PUT /approval-routes/{routeId}` takes only the last one (07: 409 `InvalidStateTransition` otherwise); null when no version has that id.
 */
export function lastOfSeries(
  routes: readonly ApprovalRouteView[],
  routeId: string,
): ApprovalRouteView | null {
  const named = routes.find((one) => one.id === routeId);
  if (named === undefined) {
    return null;
  }

  return routes
    .filter(
      (one) =>
        one.subjectKind === named.subjectKind &&
        one.scopeType === named.scopeType &&
        one.scopeId === named.scopeId,
    )
    .reduce((last, one) => (Number(one.version) > Number(last.version) ? one : last));
}

/** The versions grouped by kind and scope, keeping the order of the API for the series and their versions. */
export function seriesOf(routes: readonly ApprovalRouteView[]): RouteSeries[] {
  const byKey = new Map<string, RouteSeries>();
  for (const route of routes) {
    const key = `${route.subjectKind}/${route.scopeType}/${route.scopeId ?? '-'}`;
    const series = byKey.get(key);
    if (series === undefined) {
      byKey.set(key, {
        key,
        subjectKind: route.subjectKind,
        scopeType: route.scopeType,
        scopeId: route.scopeId,
        versions: [route],
      });
    } else {
      series.versions.push(route);
    }
  }

  return [...byKey.values()];
}

/** A kind of request in words (the twelve of `SUBJECT_KINDS`); one this web does not know is shown by its name. */
export const kindLabel = (t: Translate, kind: string) =>
  isSubjectKind(kind) ? t(($) => $.page.structure.delegations.kinds[kind]) : kind;

const ASSIGNEES = [
  'DirectManager',
  'ManagerOfManager',
  'HrOfScope',
  'SpecificUser',
  'PolicyReference',
] as const;

const isAssignee = (name: string): name is (typeof ASSIGNEES)[number] =>
  (ASSIGNEES as readonly string[]).includes(name);

/** Who decides a level, or who an escalation goes to, in words (06 ENT-ApprovalRoute `assignee`); a name this web does not know, as the API gives it. */
export const assigneeLabel = (t: Translate, assignee: string | null | undefined) =>
  assignee == null
    ? t(($) => $.page.structure.routes.unknown)
    : isAssignee(assignee)
      ? t(($) => $.page.structure.routes.assignees[assignee])
      : assignee;

/** A duration of the canonical text of a route (`PT48H`, `PT90M`, `PT1H30M`) in minutes, or null for any other text. */
export function minutesOf(duration: string): number | null {
  const parts = /^PT(?:(\d+)H)?(?:(\d+)M)?$/.exec(duration);
  if (parts === null || (parts[1] === undefined && parts[2] === undefined)) {
    return null;
  }

  return Number(parts[1] ?? '0') * 60 + Number(parts[2] ?? '0');
}

/** A duration as 09 §2.5 writes it ("48 h 00 min"), or as the API gives it when the web cannot read it. */
export function durationLabel(duration: string): string {
  const minutes = minutesOf(duration);
  return minutes === null ? duration : formatDuration(minutes);
}

/**
 * The threshold of a conditional level (06: `when` with one fact, `days` or `minutes`, and `gt`, strictly greater), or null for a level that always
 * applies. A fact this web does not know is shown by its name and value.
 */
export function thresholdLabel(t: Translate, level: ApprovalRouteLevel): string | null {
  // The API leaves an absent member out of its answer (`JsonIgnore` `WhenWritingNull`): undefined is as null (part 4k-2b).
  if (level.when == null) {
    return null;
  }

  return Object.entries(level.when)
    .map(([fact, threshold]) => {
      const value = String(threshold.gt ?? '');
      return fact === 'days'
        ? t(($) => $.page.structure.routes.when.days, { value })
        : fact === 'minutes'
          ? t(($) => $.page.structure.routes.when.minutes, { value })
          : t(($) => $.page.structure.routes.when.other, { fact, value });
    })
    .join(', ');
}

/** Who decides a level as the route configures it: its kind, or the key of the policy of a reference. */
export function configuredLabel(t: Translate, level: ApprovalRouteLevel): string {
  if (
    level.assignee === 'PolicyReference' &&
    level.policy === 'Correction.employee_request_approver'
  ) {
    return t(($) => $.page.structure.routes.correctionPolicy);
  }

  return assigneeLabel(t, level.assignee);
}

/** The escalation of a version in words: the notice of `NoticeOnly`, or the window, its clock, the lead and the destinations in order. */
export function escalationLabel(t: Translate, escalation: ApprovalRouteEscalation): string {
  if (escalation.mode === 'NoticeOnly') {
    return t(($) => $.page.structure.routes.escalation.noticeOnly, {
      notify: assigneeLabel(t, escalation.notify),
    });
  }

  if (escalation.mode !== 'Escalation' || escalation.window == null) {
    return escalation.mode ?? t(($) => $.page.structure.routes.unknown);
  }

  const clock =
    escalation.clock === 'Business'
      ? t(($) => $.page.structure.routes.escalation.business)
      : escalation.clock === 'Natural'
        ? t(($) => $.page.structure.routes.escalation.natural)
        : (escalation.clock ?? '');
  const destinations = (escalation.destinations ?? [])
    .map((destination) => assigneeLabel(t, destination))
    .join(t(($) => $.page.structure.routes.escalation.then));
  const said = t(($) => $.page.structure.routes.escalation.window, {
    window: durationLabel(escalation.window),
    clock,
    destinations,
  });
  return escalation.leadBeforeStart == null
    ? said
    : `${said} ${t(($) => $.page.structure.routes.escalation.lead, {
        lead: durationLabel(escalation.leadBeforeStart),
      })}`;
}

/** The days of a version: from its first day, and to the day before the next one starts when it has an end (06: `[validFrom, validTo)`). */
export function validityLabel(
  t: Translate,
  version: { validFrom: string; validTo: string | null },
): string {
  return version.validTo === null
    ? t(($) => $.page.structure.routes.validFrom, { from: formatLocalDate(version.validFrom) })
    : t(($) => $.page.structure.routes.validRange, {
        from: formatLocalDate(version.validFrom),
        to: formatLocalDate(lastDayOf(version.validTo)),
      });
}

/**
 * The scope of a route in words: its kind and, but for the whole organization, the name of its employer or group when the person can read it (the
 * lists of Organization and of the policies, `useTargetNames`); without it, the kind alone.
 */
export function useScopeLabel(targets: readonly Target[]) {
  const { t } = useTranslation();
  const names = useTargetNames(targets);
  return (target: Target) => {
    const level = levelLabel(t, target.targetType);
    const name = names(target);
    return typeof name === 'string' ? `${level}: ${name}` : level;
  };
}
