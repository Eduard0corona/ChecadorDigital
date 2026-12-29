import {
  getTimesheetObjectionCasesListQueryKey,
  timesheetObjectionCasesList,
  type ApiProblem,
  type ObjectionCasePage,
  type TimesheetObjectionCasesListParams,
} from '@jornada/api-client';
import {
  useInfiniteQuery,
  useQueryClient,
  type InfiniteData,
  type Query,
  type QueryClient,
} from '@tanstack/react-query';
import { useEffect } from 'react';

/** The inbox of the cases of objection (BLK-F1-028 part 28g-2b-2; no UX id yet, `PA-028-52`): its place in "Asistencia" (09 §3.5). */
export const OBJECTION_CASES_PATH = '/asistencia/casos-objecion';

/** The page of one case: only its id goes in the address (SEC-047). */
export const objectionCasePath = (caseId: string) =>
  `${OBJECTION_CASES_PATH}/${encodeURIComponent(caseId)}`;

/**
 * The permission the API reads the cases with (07 `GET /timesheet-objection-cases` and its detail, "HR, ADM"): Timesheet.Manage over others. A manager
 * with Timesheet.View, payroll, the auditor and support read no case (recommendation 8178846877, point 1).
 */
export const OBJECTION_CASES_PERMISSION = 'Timesheet.Manage';

/** The size of a page of the list (07 §1.5: 50 by default). */
export const CASE_PAGE_SIZE = 50;

/** The statuses of a case (RN-188). */
export const CASE_STATUSES = ['Open', 'InProgress', 'Resolved'] as const;

export type CaseStatus = (typeof CASE_STATUSES)[number];

export const caseStatusOf = (status: string): CaseStatus | null =>
  CASE_STATUSES.find((each) => each === status) ?? null;

/**
 * The tabs of the inbox: the cases still waiting (`Open` and `InProgress`, the ones HR acts on), the closed ones and all of them, each a query of 07
 * (`status` filters one or several statuses).
 */
export const CASE_TABS = [
  { id: 'waiting', slug: 'pendientes', status: ['Open', 'InProgress'] },
  { id: 'resolved', slug: 'resueltos', status: ['Resolved'] },
  { id: 'all', slug: 'todos', status: [] },
] as const;

export type CaseTab = (typeof CASE_TABS)[number];

/** The tab of the address (`?pestana=`); the first one without it or with one this web does not know. */
export const caseTabOf = (slug: string | null): CaseTab =>
  CASE_TABS.find((tab) => tab.slug === slug) ?? CASE_TABS[0];

/** The query of 07 for a tab: its statuses and the first page. */
export const caseTabParams = (tab: CaseTab): TimesheetObjectionCasesListParams => ({
  ...(tab.status.length === 0 ? {} : { status: [...tab.status] }),
  limit: CASE_PAGE_SIZE,
});

/** The cases of a tab a page at a time (07 `GET /timesheet-objection-cases` with `cursor`, which belongs to the filters that made it). */
export function useObjectionCases(params: TimesheetObjectionCasesListParams) {
  return useInfiniteQuery<
    ObjectionCasePage,
    ApiProblem,
    InfiniteData<ObjectionCasePage, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: [...getTimesheetObjectionCasesListQueryKey(params), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      timesheetObjectionCasesList(pageParam === null ? params : { ...params, cursor: pageParam }, {
        signal,
      }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/** The kinds of a transition of a case (06 ENT-AttendanceEvent `EventType`): taken or reassigned, or how it closed. */
export const TRANSITION_TYPES = ['Assigned', 'NoChangeNeeded', 'CorrectionsResolved'] as const;

export type TransitionType = (typeof TRANSITION_TYPES)[number];

export const transitionTypeOf = (type: string): TransitionType | null =>
  TRANSITION_TYPES.find((each) => each === type) ?? null;

/**
 * The states of the explanation of a close (part 28g-2b-1): its text, erased by the retention, or missing (an inconsistency of the data, never "without
 * explanation"). The web shows only what the API gives and infers nothing else.
 */
export const EXPLANATION_STATES = ['Available', 'Suppressed', 'Missing'] as const;

export type ExplanationState = (typeof EXPLANATION_STATES)[number];

export const explanationStateOf = (state: string): ExplanationState | null =>
  EXPLANATION_STATES.find((each) => each === state) ?? null;

/** The start of the key of every read of the cases (the list of each tab and each detail) in the cache of the web. */
const CASES_KEY = '/api/v1/timesheet-objection-cases';

/**
 * Whether the API refused the read itself (recommendation 8185955527 of the authorized assistant): the session ended (401), the person lost the
 * permission or the scope (403, D63) or the case is out of reach (404). Then nothing read before is shown; an error of the network or of the server
 * (5xx) is not a refusal, and what was already allowed stays with a notice that it may be out of date.
 */
export const isDenial = (error: ApiProblem | null): boolean =>
  error !== null && (error.status === 401 || error.status === 403 || error.status === 404);

/**
 * When the API refuses a read of the cases, forgets every case the web keeps (the other tabs, the other pages and the details), so neither another
 * tab nor coming back shows what was read before the refusal. The API stays the authority: the web forgets only once it learns of the refusal.
 */
export function useForgetCasesOnDenial(error: ApiProblem | null): void {
  const queryClient = useQueryClient();
  const denied = isDenial(error);
  useEffect(() => {
    if (denied) {
      queryClient.removeQueries({ predicate: isCaseQuery });
    }
  }, [denied, queryClient]);
}

/** Whether a query of the cache is a read of the cases (the list of a tab or a detail). */
export const isCaseQuery = (query: Query): boolean => {
  const [head] = query.queryKey;
  return typeof head === 'string' && head.startsWith(CASES_KEY);
};

/** Reads every case the web keeps again (the lists of the tabs and the details), after a transition or an answer that says the case changed. */
export const readCasesAgain = (queryClient: QueryClient) =>
  queryClient.invalidateQueries({ predicate: isCaseQuery });

/** The longest explanation of a close the API admits (06 `att.AttendanceNote`, 1,000 characters). */
export const EXPLANATION_MAX_LENGTH = 1000;
