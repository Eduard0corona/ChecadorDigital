import {
  departmentsList,
  employersList,
  getDepartmentsListQueryKey,
  getEmployersListQueryKey,
  getReportsGetQueryKey,
  getTeamsListQueryKey,
  getWorkSitesListQueryKey,
  reportsGet,
  teamsList,
  workSitesList,
  type ApiProblem,
  type ReportAttendanceView,
  type ReportExportDraft,
  type ReportFiguresView,
  type ReportMetricView,
  type ReportRecordQualityView,
  type ReportRowView,
  type ReportView,
  type ReportWorkedTimeView,
  type ReportsGetParams,
} from '@jornada/api-client';
import { LOCALE, formatDuration } from '@jornada/i18n';
import { addDays, addMonths, formatLocalDate, localDateOf, startOfWeek } from '@jornada/ui-web';
import {
  keepPreviousData,
  useInfiniteQuery,
  useQuery,
  type InfiniteData,
} from '@tanstack/react-query';
import type { useTranslation } from 'react-i18next';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { countOf, readsRecordQuality } from '../home/dashboard';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The reports of UX-111 "básicos" (09 UX-111, 10 BLK-F1-032 plan item 13), by their alias in 07 `GET /reports/{reportCode}`. */
export const REPORTS = ['attendance', 'worked-vs-scheduled', 'record-quality'] as const;
export type ReportAlias = (typeof REPORTS)[number];

const WITHOUT_RECORD_QUALITY: readonly ReportAlias[] = REPORTS.filter(
  (report) => report !== 'record-quality',
);

/**
 * The reports the page offers to a session with these roles (the same list, by identity, for the same answer): REP-019 only to its audience
 * (`readsRecordQuality`, 04 §4; the API answers 404 to anyone else, as for a report that does not exist, BLK-F1-032 part 32d-2).
 */
export function reportsFor(roles: readonly string[]): readonly ReportAlias[] {
  return readsRecordQuality(roles) ? REPORTS : WITHOUT_RECORD_QUALITY;
}

/** A choice with a report the session is offered: a link or a saved filter of another report opens the default one. */
export function withinReports(choice: ReportChoice, reports: readonly ReportAlias[]): ReportChoice {
  return reports.includes(choice.report)
    ? choice
    : normalized({ ...choice, report: DEFAULT_CHOICE.report });
}

/** The code of 04 of each report, for the name of its CSV when the API names none (it always does: `REP-005_desde_hasta.csv`, part 32e-1). */
const REPORT_CODES: Record<ReportAlias, string> = {
  attendance: 'REP-005',
  'worked-vs-scheduled': 'REP-010',
  'record-quality': 'REP-019',
};

/** The code of the attendance matrix (04 REP-004), which 07 gives as `attendance?view=matrix`. */
const MATRIX_CODE = 'REP-004';

/** The kinds of period of `PeriodPicker` (09 §2.4: D/S/M). */
export const PERIODS = ['day', 'week', 'month'] as const;
export type Period = (typeof PERIODS)[number];

/** How a period is split into rows (07 `granularity`); none is the whole period in one row. */
export const SPLITS = ['day', 'week'] as const;
export type Split = (typeof SPLITS)[number];

/** The units the rows are grouped by (07 `groupBy`). */
export const GROUPS = [
  'employer',
  'workSite',
  'department',
  'team',
  'manager',
  'employee',
] as const;
export type GroupBy = (typeof GROUPS)[number];

/** The work modes of 07 `workMode` (RN-140). */
export const WORK_MODES = ['onSite', 'remote', 'field'] as const;
export type WorkMode = (typeof WORK_MODES)[number];

/** The filters by a unit of the organization (07 `employerId`, `workSiteId`, `departmentId` with its sub-areas, `teamId`). */
export const SCOPE_KEYS = ['employerId', 'workSiteId', 'departmentId', 'teamId'] as const;
export type ScopeKey = (typeof SCOPE_KEYS)[number];

/** What the person chose on the page: everything the address carries (ids and codes only, never a name). */
export interface ReportChoice {
  report: ReportAlias;
  /** The matrix of REP-004 instead of the summary; attendance only. */
  matrix: boolean;
  period: Period;
  /** A day of the period, `YYYY-MM-DD`; null for today. */
  date: string | null;
  split: Split | null;
  groupBy: GroupBy | null;
  employerId: string | null;
  workSiteId: string | null;
  departmentId: string | null;
  teamId: string | null;
  workMode: WorkMode | null;
}

/** The report of a page opened without filters: attendance of the month in progress (04 §5: the default granularity of HR is "mes"). */
export const DEFAULT_CHOICE: ReportChoice = {
  report: 'attendance',
  matrix: false,
  period: 'month',
  date: null,
  split: null,
  groupBy: null,
  employerId: null,
  workSiteId: null,
  departmentId: null,
  teamId: null,
  workMode: null,
};

/** The names of the parameters of the address, in Spanish like the rest of the web (`?centro=`, `?razonSocial=`). */
const PARAM = {
  report: 'reporte',
  view: 'vista',
  period: 'periodo',
  date: 'fecha',
  split: 'desglose',
  groupBy: 'agrupar',
  employerId: 'razonSocial',
  workSiteId: 'centro',
  departmentId: 'area',
  teamId: 'equipo',
  workMode: 'modalidad',
} as const;

const REPORT_SLUGS: Record<ReportAlias, string> = {
  attendance: 'asistencia',
  'worked-vs-scheduled': 'horas',
  'record-quality': 'calidad',
};
const PERIOD_SLUGS: Record<Period, string> = { day: 'dia', week: 'semana', month: 'mes' };
const SPLIT_SLUGS: Record<Split, string> = { day: 'dia', week: 'semana' };
const GROUP_SLUGS: Record<GroupBy, string> = {
  employer: 'razonSocial',
  workSite: 'centro',
  department: 'area',
  team: 'equipo',
  manager: 'jefe',
  employee: 'persona',
};
const WORK_MODE_SLUGS: Record<WorkMode, string> = {
  onSite: 'presencial',
  remote: 'remoto',
  field: 'campo',
};
const MATRIX_SLUG = 'matriz';

/** The first and the last date 07 takes. */
const FIRST_DATE = '2000-01-01';
const LAST_DATE = '2099-12-31';

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function fromSlug<T extends string>(slugs: Record<T, string>, slug: string | null): T | null {
  return (Object.keys(slugs) as T[]).find((key) => slugs[key] === slug) ?? null;
}

/** A value of a list of codes, or null for anything else (a select of the page, a saved filter). */
export function oneOf<T extends string>(values: readonly T[], value: string | null): T | null {
  return values.find((item) => item === value) ?? null;
}

/** A date `YYYY-MM-DD` that exists and that 07 takes; null otherwise. */
export function validDate(value: string | null): string | null {
  if (
    value === null ||
    !/^\d{4}-\d{2}-\d{2}$/.test(value) ||
    value < FIRST_DATE ||
    value > LAST_DATE
  ) {
    return null;
  }

  try {
    return addDays(value, 0) === value ? value : null;
  } catch {
    return null;
  }
}

function guid(value: string | null): string | null {
  return value !== null && GUID.test(value) ? value.toLowerCase() : null;
}

/** The splits a period takes: a day has none; a week, by day; a month, by day or by week. The matrix is always one column per day. */
export function splitsFor(period: Period, matrix: boolean): readonly Split[] {
  if (matrix || period === 'day') {
    return [];
  }

  return period === 'week' ? ['day'] : SPLITS;
}

/**
 * The choice an address says, checked: an unknown report, period or unit is left out (the defaults apply), an id that is not a GUID too, and a split
 * or a grouping the report does not take as well (07: the matrix takes neither). Whatever the address says, the API decides what the person reads.
 */
export function choiceFromSearch(search: URLSearchParams): ReportChoice {
  const report = fromSlug(REPORT_SLUGS, search.get(PARAM.report)) ?? DEFAULT_CHOICE.report;
  const matrix = report === 'attendance' && search.get(PARAM.view) === MATRIX_SLUG;
  const period = fromSlug(PERIOD_SLUGS, search.get(PARAM.period)) ?? DEFAULT_CHOICE.period;
  const split = fromSlug(SPLIT_SLUGS, search.get(PARAM.split));
  return {
    report,
    matrix,
    period,
    date: validDate(search.get(PARAM.date)),
    split: split !== null && splitsFor(period, matrix).includes(split) ? split : null,
    groupBy: matrix ? null : fromSlug(GROUP_SLUGS, search.get(PARAM.groupBy)),
    employerId: guid(search.get(PARAM.employerId)),
    workSiteId: guid(search.get(PARAM.workSiteId)),
    departmentId: guid(search.get(PARAM.departmentId)),
    teamId: guid(search.get(PARAM.teamId)),
    workMode: fromSlug(WORK_MODE_SLUGS, search.get(PARAM.workMode)),
  };
}

/**
 * The address of a choice: only what differs from the defaults, always in the same order, so the same report has the same address. Without the date
 * for a saved filter, which shows the period in progress each time it is applied.
 */
export function searchOf(choice: ReportChoice, withDate = true): URLSearchParams {
  const search = new URLSearchParams();
  const set = (name: string, value: string | null) => {
    if (value !== null) {
      search.set(name, value);
    }
  };
  set(PARAM.report, choice.report === DEFAULT_CHOICE.report ? null : REPORT_SLUGS[choice.report]);
  set(PARAM.view, choice.matrix ? MATRIX_SLUG : null);
  set(PARAM.period, choice.period === DEFAULT_CHOICE.period ? null : PERIOD_SLUGS[choice.period]);
  set(PARAM.date, withDate ? choice.date : null);
  set(PARAM.split, choice.split === null ? null : SPLIT_SLUGS[choice.split]);
  set(PARAM.groupBy, choice.groupBy === null ? null : GROUP_SLUGS[choice.groupBy]);
  for (const key of SCOPE_KEYS) {
    set(PARAM[key], choice[key]);
  }

  set(PARAM.workMode, choice.workMode === null ? null : WORK_MODE_SLUGS[choice.workMode]);
  return search;
}

/** A choice after a change, checked again: another report or period drops the split or the grouping it does not take. */
export function normalized(choice: ReportChoice): ReportChoice {
  return choiceFromSearch(searchOf(choice));
}

/** Whether the choice narrows the report by a unit or a work mode ("Limpiar filtros"). */
export function hasFilters(choice: ReportChoice): boolean {
  return SCOPE_KEYS.some((key) => choice[key] !== null) || choice.workMode !== null;
}

/** The choice without its filters by unit and work mode: the same report and period. */
export function withoutFilters(choice: ReportChoice): ReportChoice {
  return {
    ...choice,
    employerId: null,
    workSiteId: null,
    departmentId: null,
    teamId: null,
    workMode: null,
  };
}

/** Today in the zone of reference by the clock of the server, as the API decides today (S7, like `monthToDate`). */
export function todayOf(now: number): string {
  return localDateOf(new Date(now).toISOString(), REFERENCE_ZONE);
}

/** The dates of a report: its period, cut at today while it is in progress (the days ahead have nothing to tell yet). */
export interface ReportRange {
  from: string;
  to: string;
  /** Whether `to` is today because the period is in progress. */
  untilToday: boolean;
}

/**
 * The dates of the period of a day: that day; its week, from the first day of the week of the tenant (`week_start_day`, never a constant: null while it
 * is not known); or its month. A period in progress ends today; one ahead keeps its dates (its cells are "Pendiente").
 */
export function periodRange(
  period: Period,
  anchor: string,
  weekStartDay: number | null,
  today: string,
): ReportRange | null {
  let from: string;
  let to: string;
  switch (period) {
    case 'day':
      from = anchor;
      to = anchor;
      break;
    case 'week':
      if (weekStartDay === null) {
        return null;
      }

      from = startOfWeek(anchor, weekStartDay);
      to = addDays(from, 6);
      break;
    case 'month':
      from = `${anchor.slice(0, 8)}01`;
      to = addDays(addMonths(from, 1), -1);
      break;
  }

  from = from < FIRST_DATE ? FIRST_DATE : from;
  to = to > LAST_DATE ? LAST_DATE : to;
  const untilToday = from <= today && today < to;
  return { from, to: untilToday ? today : to, untilToday };
}

/** The parameters of 07 for a choice and its dates: only what was chosen, ids and codes, never a name (SEC-047). */
export function reportParams(choice: ReportChoice, range: ReportRange): ReportsGetParams {
  const params: ReportsGetParams = { from: range.from, to: range.to };
  if (choice.matrix) {
    params.view = 'matrix';
  }

  if (choice.split !== null) {
    params.granularity = choice.split;
  }

  if (choice.groupBy !== null) {
    params.groupBy = choice.groupBy;
  }

  for (const key of SCOPE_KEYS) {
    const id = choice[key];
    if (id !== null) {
      params[key] = id;
    }
  }

  if (choice.workMode !== null) {
    params.workMode = choice.workMode;
  }

  return params;
}

/** The fallback name of the CSV of a choice, the one the API gives (`REP-005_2026-12-01_2026-12-10.csv`). */
export function exportFileName(choice: ReportChoice, range: ReportRange): string {
  const code = choice.matrix ? MATRIX_CODE : REPORT_CODES[choice.report];
  return `${code}_${range.from}_${range.to}.csv`;
}

const WEEK_DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

/** The ISO day (1 Monday … 7 Sunday) of the `weekStart` of a report (`Monday`…); null for anything else. */
export function isoWeekStart(name: string | null): number | null {
  const index = WEEK_DAYS.indexOf(name ?? '');
  return index < 0 ? null : index + 1;
}

/**
 * The first day of the week of the tenant (`week_start_day` of the regulatory catalog, RN-006), for the dates of a week: the API says it in `weekStart`
 * of a weekly report, so a report of today by week with one row tells it. Read once, and only for a week.
 */
export function useWeekStart(enabled: boolean, today: string) {
  const params: ReportsGetParams = { from: today, to: today, granularity: 'week', limit: 1 };
  return useQuery<number | null, ApiProblem>({
    queryKey: [...getReportsGetQueryKey('attendance', params), 'weekStart'],
    queryFn: async ({ signal }) =>
      isoWeekStart((await reportsGet('attendance', params, { signal })).weekStart),
    enabled,
    staleTime: Infinity,
  });
}

/** The rows a page of the report holds (07: up to 200; "Cargar más filas" follows `nextCursor`). */
export const REPORT_PAGE_SIZE = 100;

/** The key of a report with its pages: apart from the one of the generated hook (`useReportsGet`), whose data is one bare page. */
export const reportKey = (report: ReportAlias, params: ReportsGetParams) =>
  [...getReportsGetQueryKey(report, params), 'pages'] as const;

/**
 * A report of a choice (07 `GET /reports/{reportCode}`, Report.View): its pages of rows, the totals, notices, highlights, legend and columns of the
 * first one. Read once: a report of a period is not polled (S1). Another choice keeps the report of the previous one on screen until its own arrives
 * (`keepPreviousData`), so the selectors never leave the page under the focus; the page shows each report by what the API says it is.
 */
export function useReport(report: ReportAlias, params: ReportsGetParams | null) {
  return useInfiniteQuery<
    ReportView,
    ApiProblem,
    InfiniteData<ReportView, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: reportKey(report, params ?? {}),
    queryFn: ({ pageParam, signal }) =>
      reportsGet(
        report,
        {
          ...params,
          limit: REPORT_PAGE_SIZE,
          ...(pageParam === null ? {} : { cursor: pageParam }),
        },
        { signal },
      ),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
    placeholderData: keepPreviousData,
    enabled: params !== null,
  });
}

/** The key of a row: its group and its period (the person, in the matrix). */
export const rowId = (row: ReportRowView) => `${row.groupId ?? '-'}:${row.periodStart}`;

/** The rows of the pages read, each once (the cursor goes by key; a row is never twice, but a page read again must not repeat it). */
export function rowsOf(pages: readonly ReportView[]): ReportRowView[] {
  const seen = new Set<string>();
  return pages
    .flatMap((page) => page.rows)
    .filter((row) => {
      const id = rowId(row);
      if (seen.has(id)) {
        return false;
      }

      seen.add(id);
      return true;
    });
}

/** An option of a filter by unit: its id and its name. */
export interface ScopeOption {
  value: string;
  label: string;
}

const byLabel = (left: ScopeOption, right: ScopeOption) =>
  left.label.localeCompare(right.label, LOCALE);

/**
 * The units of the organization for the filters (07 `GET /employers`, `/work-sites`, `/departments`, `/teams`, Organization.View), every page, by
 * name. They are the catalog of the tenant, not of the scope of the person: a unit outside their scope narrows the report to nothing (07). Whoever
 * does not read the catalog (the manager, payroll) filters by work mode only; the API keeps the report within their scope anyway.
 */
export function useScopeCatalog(enabled: boolean) {
  const employers = usePages({
    queryKey: [...getEmployersListQueryKey({ limit: PAGE_SIZE }), 'reports'],
    fetchPage: (cursor, signal) => employersList(pageParams({}, cursor), { signal }),
    enabled,
  });
  const workSites = usePages({
    queryKey: [...getWorkSitesListQueryKey({ limit: PAGE_SIZE }), 'reports'],
    fetchPage: (cursor, signal) => workSitesList(pageParams({}, cursor), { signal }),
    enabled,
  });
  const departments = usePages({
    queryKey: [...getDepartmentsListQueryKey({ limit: PAGE_SIZE }), 'reports'],
    fetchPage: (cursor, signal) => departmentsList(pageParams({}, cursor), { signal }),
    enabled,
  });
  const teams = usePages({
    queryKey: [...getTeamsListQueryKey({ limit: PAGE_SIZE }), 'reports'],
    fetchPage: (cursor, signal) => teamsList(pageParams({}, cursor), { signal }),
    enabled,
  });
  const queries = [employers.query, workSites.query, departments.query, teams.query];
  return {
    options: {
      employerId: employers.items
        .map((item) => ({ value: item.id, label: item.legalName }))
        .sort(byLabel),
      workSiteId: workSites.items
        .map((item) => ({ value: item.id, label: item.name }))
        .sort(byLabel),
      departmentId: departments.items
        .map((item) => ({ value: item.id, label: item.name }))
        .sort(byLabel),
      teamId: teams.items.map((item) => ({ value: item.id, label: item.name })).sort(byLabel),
    } satisfies Record<ScopeKey, ScopeOption[]>,
    loading: enabled && queries.some((query) => query.isPending),
    failed: queries.some((query) => query.isError),
  };
}

/** A figure of a row as the page shows it: null as a whole when the metric has no source (S2); its value null over an empty base ("—"). */
export interface Figure {
  value: number | null;
  numerator: number | null;
  denominator: number | null;
}

/** How a figure is written: a count, a rate (0 to 1), hours, hours with their sign (the difference) or minutes. */
export type MetricKind = 'count' | 'rate' | 'hours' | 'signedHours' | 'minutes';

/** The metrics of the screen, by the key of their label in `page.reports.metrics`. */
export type MetricKey =
  | 'scheduledDays'
  | 'expectedDays'
  | 'attendanceRate'
  | 'daysWithoutRecord'
  | 'workedDayRate'
  | 'orphanDays'
  | 'orphanRate'
  | 'scheduledHours'
  | 'expectedHours'
  | 'workedHours'
  | 'differenceHours'
  | 'provisionalHours'
  | 'disputedHours'
  | 'hoursPerWorkedDay'
  | 'incompleteWorkdays'
  | 'incompleteRate'
  | 'overdueIncomplete'
  | 'validRate'
  | 'underReviewRate'
  | 'correctedWorkdayRate'
  | 'disputedWorkdays'
  | 'disputedRate'
  | 'disputedMinutes'
  | 'agreementRate'
  | 'withoutAgreement'
  | 'pendingReacceptance';

/** A metric of the screen: its label, how it is written and where the figures of a row carry it. */
export interface MetricSpec {
  key: MetricKey;
  kind: MetricKind;
  read: (figures: ReportFiguresView) => Figure | null;
}

function figureOf(metric: ReportMetricView | null): Figure | null {
  return metric === null
    ? null
    : {
        value: countOf(metric.value),
        numerator: countOf(metric.numerator),
        denominator: countOf(metric.denominator),
      };
}

function attendance(key: MetricKey & keyof ReportAttendanceView, kind: MetricKind): MetricSpec {
  return {
    key,
    kind,
    read: (figures) => (figures.attendance === null ? null : figureOf(figures.attendance[key])),
  };
}

function workedTime(
  key: MetricKey & Exclude<keyof ReportWorkedTimeView, 'differenceHours'>,
  kind: MetricKind,
): MetricSpec {
  return {
    key,
    kind,
    read: (figures) => (figures.workedTime === null ? null : figureOf(figures.workedTime[key])),
  };
}

function recordQuality(
  key: MetricKey & Exclude<keyof ReportRecordQualityView, 'agreementCut'>,
  kind: MetricKind,
): MetricSpec {
  return {
    key,
    kind,
    read: (figures) =>
      figures.recordQuality === null ? null : figureOf(figures.recordQuality[key]),
  };
}

/** REP-005 (and the matrix): every metric of MET-002/003/004/058 the report carries, in the order of the CSV of part 32e-1. */
const ATTENDANCE_METRICS: readonly MetricSpec[] = [
  attendance('scheduledDays', 'count'),
  attendance('expectedDays', 'count'),
  attendance('attendanceRate', 'rate'),
  attendance('daysWithoutRecord', 'count'),
  attendance('workedDayRate', 'rate'),
  attendance('orphanDays', 'count'),
  attendance('orphanRate', 'rate'),
];

/** REP-010: every metric of MET-010..016 and MET-020 the report carries, with the difference (worked minus scheduled, part 32d-1 S). */
const WORKED_METRICS: readonly MetricSpec[] = [
  workedTime('scheduledHours', 'hours'),
  workedTime('expectedHours', 'hours'),
  workedTime('workedHours', 'hours'),
  {
    key: 'differenceHours',
    kind: 'signedHours',
    read: (figures) =>
      figures.workedTime === null
        ? null
        : {
            value: countOf(figures.workedTime.differenceHours),
            numerator: null,
            denominator: null,
          },
  },
  workedTime('provisionalHours', 'hours'),
  workedTime('disputedHours', 'hours'),
  workedTime('hoursPerWorkedDay', 'hours'),
  workedTime('incompleteWorkdays', 'count'),
];

/**
 * REP-019 on the screen: the figures of the record that a reviewer reads first (incomplete, valid and under review, corrected, disputed, agreement and
 * orphans), in the order of the CSV of part 32e-1, which carries every metric of the report.
 */
const QUALITY_METRICS: readonly MetricSpec[] = [
  recordQuality('incompleteWorkdays', 'count'),
  recordQuality('incompleteRate', 'rate'),
  recordQuality('overdueIncomplete', 'count'),
  recordQuality('validRate', 'rate'),
  recordQuality('underReviewRate', 'rate'),
  recordQuality('correctedWorkdayRate', 'rate'),
  recordQuality('disputedWorkdays', 'count'),
  recordQuality('disputedRate', 'rate'),
  recordQuality('disputedMinutes', 'minutes'),
  recordQuality('agreementRate', 'rate'),
  recordQuality('withoutAgreement', 'count'),
  recordQuality('pendingReacceptance', 'count'),
  recordQuality('orphanDays', 'count'),
];

/** The metrics of a report as the API names it (`alias`); none for one this web does not know yet. */
export function metricsOf(alias: string): readonly MetricSpec[] {
  switch (alias) {
    case 'attendance':
      return ATTENDANCE_METRICS;
    case 'worked-vs-scheduled':
      return WORKED_METRICS;
    case 'record-quality':
      return QUALITY_METRICS;
    default:
      return [];
  }
}

/** The metrics the totals give a source for: one without a source (null, S2) is no tile and no column, never 0. */
export function shownMetrics(
  specs: readonly MetricSpec[],
  totals: ReportFiguresView,
): MetricSpec[] {
  return specs.filter((spec) => spec.read(totals) !== null);
}

const COUNT_FORMAT = new Intl.NumberFormat(LOCALE);
const RATE_FORMAT = new Intl.NumberFormat(LOCALE, { style: 'percent', maximumFractionDigits: 1 });

/** A count with the separators of es-MX ("1,204"). */
export function formatCount(count: number): string {
  return COUNT_FORMAT.format(count);
}

/** A number of minutes as a duration of 09 §2.5 ("41 h 30 min"), with "+" or "−" when the sign counts. */
function formatMinutes(minutes: number, signed: boolean): string {
  const text = formatDuration(Math.abs(minutes));
  if (minutes < 0) {
    return `−${text}`;
  }

  return signed && minutes > 0 ? `+${text}` : text;
}

/** A value of a metric as the page writes it: "1,204", "96.4 %", "41 h 30 min", "+1 h 30 min", "45 min". */
export function formatMetric(kind: MetricKind, value: number): string {
  switch (kind) {
    case 'count':
      return formatCount(value);
    case 'rate':
      return RATE_FORMAT.format(value);
    case 'hours':
      return formatMinutes(Math.round(value * 60), false);
    case 'signedHours':
      return formatMinutes(Math.round(value * 60), true);
    case 'minutes':
      return formatMinutes(Math.round(value), false);
  }
}

/** A rate as written ("82 %"); null over an empty base. */
export function formatRate(value: number | null): string | null {
  return value === null ? null : RATE_FORMAT.format(value);
}

/** "41 de 50": what a rate is made of, when the API gives both. */
export function rateDetail(t: Translate, figure: Figure): string | undefined {
  return figure.numerator === null || figure.denominator === null
    ? undefined
    : t(($) => $.page.reports.result.rateDetail, {
        numerator: formatCount(figure.numerator),
        denominator: formatCount(figure.denominator),
      });
}

/** The dates of a row or a report: "01/12/2026", or "01/12/2026 – 07/12/2026". */
export function periodText(start: string, end: string): string {
  return start === end
    ? formatLocalDate(start)
    : `${formatLocalDate(start)} – ${formatLocalDate(end)}`;
}

/** The unit of a row: its name, "Sin equipo" for the group without one, or "Nombre no disponible" when Organization does not have it. */
export function groupText(t: Translate, groupBy: GroupBy, row: ReportRowView): string {
  if (row.groupId === null) {
    return t(($) => $.page.reports.result.noGroup[groupBy]);
  }

  return row.groupName ?? t(($) => $.page.reports.result.noName);
}

/** The name of a report in the words of its selector; "Matriz por persona y día" for the matrix. */
export function reportTitle(t: Translate, alias: string, view: string): string {
  if (view === 'matrix') {
    return t(($) => $.page.reports.choice.views.matrix);
  }

  switch (alias) {
    case 'worked-vs-scheduled':
      return t(($) => $.page.reports.choice.reports.workedVsScheduled);
    case 'record-quality':
      return t(($) => $.page.reports.choice.reports.recordQuality);
    default:
      return t(($) => $.page.reports.choice.reports.attendance);
  }
}

/** The notices of 07 the page knows how to say (S3); another one is left out. */
export function noticeText(t: Translate, notice: string): string | null {
  switch (notice) {
    case 'AuthorizedAbsencesNotRecorded':
      return t(($) => $.page.reports.result.notice.AuthorizedAbsencesNotRecorded);
    case 'AuthorizedOvertimeNotRecorded':
      return t(($) => $.page.reports.result.notice.AuthorizedOvertimeNotRecorded);
    case 'EnforceabilityNotEvaluated':
      return t(($) => $.page.reports.result.notice.EnforceabilityNotEvaluated);
    default:
      return null;
  }
}

/** The statuses of a cell of the matrix (07, part 32d-1b), in the order of the legend of 04. */
export const MATRIX_STATUSES = [
  'Attended',
  'Incomplete',
  'UnderReview',
  'WithoutRecord',
  'Pending',
  'Rest',
  'Holiday',
  'Remote',
  'NoSchedule',
  'Exempt',
  'NotInForce',
] as const;
export type MatrixStatus = (typeof MATRIX_STATUSES)[number];

/** A status of the matrix this web knows; null for none or one it does not know yet ("Sin dato"). */
export function matrixStatus(status: string | null): MatrixStatus | null {
  return oneOf(MATRIX_STATUSES, status);
}

/** The statuses of the legend in the order the API gives (`legend`), the ones this web knows; the order of 04 when it gives none. */
export function legendOf(legend: readonly string[] | null): MatrixStatus[] {
  return legend === null
    ? [...MATRIX_STATUSES]
    : legend.flatMap((status) => {
        const known = matrixStatus(status);
        return known === null ? [] : [known];
      });
}

/** The statuses where a worked segment is news: a day without hours scheduled ("Trabajó en un día sin programar"). */
export const OFF_STATUSES: readonly MatrixStatus[] = ['Rest', 'Holiday', 'NoSchedule'];

/** What the API answered instead of a report. */
export type ReportFailure = 'forbidden' | 'notFound' | 'tooLarge' | 'other';

/**
 * The failure of a report by the answer of the API (07 `GET /reports/{reportCode}`): 403; 404 of a filtered report, a unit the tenant does not have (an
 * old link or saved filter: without filters a 404 is no unit's fault, so it is an error with its code); 422 `ReportTooLarge` over 10,000 rows; anything
 * else with its code.
 */
export function reportFailure(error: ApiProblem, filtered: boolean): ReportFailure {
  if (error.status === 403) {
    return 'forbidden';
  }

  if (error.status === 404 && filtered) {
    return 'notFound';
  }

  return error.code === 'ReportTooLarge' ? 'tooLarge' : 'other';
}

/** What the API answered to the export instead of the file. */
export type ExportFailure =
  | { kind: 'reauth' | 'tooLarge' | 'offline' | 'forbidden' }
  | { kind: 'rateLimited'; seconds: number | null }
  | { kind: 'other'; problem: ApiProblem };

/** The failure of an export by the answer of the API (07 `GET /reports/{reportCode}/export`, part 32e-1). */
export function exportFailure(error: ApiProblem): ExportFailure {
  // 05 §8.3, 07 §2.2: 401 ReauthenticationRequired, with the challenge of RFC 9470, when the sign-in is not recent; a session that ended altogether is
  // also a 401, and the same sign-in serves both.
  if (error.status === 401) {
    return { kind: 'reauth' };
  }

  if (error.isNetworkError) {
    return { kind: 'offline' };
  }

  // Only "too large" says to narrow the report: any other 422 (an option without a source) is an error with its code.
  if (error.code === 'ReportTooLarge') {
    return { kind: 'tooLarge' };
  }

  if (error.status === 429) {
    const seconds = Number(error.retryAfter);
    return {
      kind: 'rateLimited',
      seconds: Number.isInteger(seconds) && seconds > 0 ? seconds : null,
    };
  }

  if (error.status === 403) {
    return { kind: 'forbidden' };
  }

  return { kind: 'other', problem: error };
}

/**
 * The formats of a report in the background (07 `POST /exports/reports`: "CSV (UTF-8 con BOM), XLSX o PDF"; BLK-F1-032 part 32j-2). The PDF waits for
 * QuestPDF (D62) and the API answers it with 422, so it is not offered. CSV comes first: it is what the page exported before this part.
 */
export const BACKGROUND_FORMATS = ['csv', 'xlsx'] as const;
export type BackgroundFormat = (typeof BACKGROUND_FORMATS)[number];

/**
 * The body of `POST /exports/reports` for a choice and its dates (07 API-Exports, BLK-F1-032 part 32i-1): the same report as "Exportar CSV", by its
 * alias, with the same parameters and every row, in the format chosen (part 32j-2; CSV unless said) and the separator of the API (comma), which the
 * XLSX keeps but does not use. Ids and codes only, never a name (SEC-047). Every field is written, null when not chosen, so the same choice in the same
 * format is the same body and keeps its `Idempotency-Key`, and another format is another body with its own key: another file.
 */
export function backgroundDraft(
  choice: ReportChoice,
  range: ReportRange,
  format: BackgroundFormat = 'csv',
): ReportExportDraft {
  const params = reportParams(choice, range);
  return {
    reportCode: choice.report,
    from: params.from ?? null,
    to: params.to ?? null,
    granularity: params.granularity ?? null,
    groupBy: params.groupBy ?? null,
    mode: null,
    view: params.view ?? null,
    employerId: params.employerId ?? null,
    workSiteId: params.workSiteId ?? null,
    departmentId: params.departmentId ?? null,
    teamId: params.teamId ?? null,
    managerId: null,
    managerReach: null,
    employeeId: null,
    workMode: params.workMode ?? null,
    format,
    separator: 'comma',
  };
}

/** What the API answered to the request of a report in the background instead of `202 ExportAccepted`. */
export type BackgroundFailure =
  | { kind: 'reauth' }
  | {
      kind: 'offline' | 'optionNotAvailable' | 'forbidden' | 'notFound' | 'conflict' | 'applied';
    }
  | { kind: 'rateLimited'; seconds: number | null }
  | { kind: 'other'; problem: ApiProblem };

/**
 * The failure of the request of a report in the background by the answer of the API (07 `POST /exports/reports`, part 32i-1): 401 for a sign-in that
 * is not recent; no answer; 422 `ReportOptionNotAvailable` (an option that the file in the background does not have yet); 403; 404 for a report or a
 * filter the person no longer reaches; 409 of the same `Idempotency-Key`, still running with `Retry-After` and done without it (its answer was lost);
 * 429 of the quota of exports of the tenant; anything else with its code. A 5xx may have queued it: the same body keeps its key, so asking again never
 * queues it twice (07 §1.4).
 */
export function backgroundFailure(error: ApiProblem): BackgroundFailure {
  if (error.status === 401) {
    return { kind: 'reauth' };
  }

  if (error.isNetworkError) {
    return { kind: 'offline' };
  }

  if (error.code === 'ReportOptionNotAvailable') {
    return { kind: 'optionNotAvailable' };
  }

  switch (error.status) {
    case 403:
      return { kind: 'forbidden' };
    case 404:
      return { kind: 'notFound' };
    case 409:
      return { kind: error.retryAfter === null ? 'applied' : 'conflict' };
    case 429: {
      const seconds = Number(error.retryAfter);
      return {
        kind: 'rateLimited',
        seconds: Number.isInteger(seconds) && seconds > 0 ? seconds : null,
      };
    }
    default:
      return { kind: 'other', problem: error };
  }
}
