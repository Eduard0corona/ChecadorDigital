import {
  apiFetchFile,
  getReportsExportUrl,
  serverNow,
  type ApiFile,
  type ApiProblem,
  type ReportsExportParams,
} from '@jornada/api-client';
import {
  Button,
  EmptyState,
  ErrorState,
  FormField,
  PeriodPicker,
  ScopeFilterBar,
  controlClasses,
  type ScopeDimension,
} from '@jornada/ui-web';
import { useMutation, type UseQueryResult } from '@tanstack/react-query';
import { Download, FunnelX, Lock, SearchX } from 'lucide-react';
import { useId, useMemo, useRef, useState, type ReactNode, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { browser } from '../../app/browser';
import { useIdempotencyKey } from '../../app/idempotency';
import { useHoldsOverOthers, useSession } from '../../app/session';
import { countOf } from '../home/dashboard';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { BackgroundExport } from './BackgroundExport';
import { ReportResults } from './ReportResults';
import {
  GROUPS,
  PERIODS,
  SCOPE_KEYS,
  WORK_MODES,
  choiceFromSearch,
  exportFailure,
  exportFileName,
  formatCount,
  hasFilters,
  normalized,
  oneOf,
  periodRange,
  reportFailure,
  reportParams,
  reportsFor,
  reportTitle,
  searchOf,
  splitsFor,
  todayOf,
  useReport,
  useScopeCatalog,
  useWeekStart,
  validDate,
  withinReports,
  withoutFilters,
  type ExportFailure,
  type ReportAlias,
  type ReportChoice,
  type ReportRange,
  type ScopeKey,
} from './reports';
import { SavedFiltersPanel } from './SavedFiltersPanel';

/**
 * UX-111 "Reportes" básicos in the web (09 UX-111, §2.4, §6; RF-REP-003, RF-REP-006, RF-REP-010, RF-REP-011, RF-REP-012; BLK-F1-032 part 32g-3, plan
 * item 13): the selector of Asistencia (with its matrix, REP-004/005), Horas trabajadas vs. programadas (REP-010) and Calidad y defendibilidad del
 * registro (REP-019); the period D/S/M with `PeriodPicker`, its split and its grouping; the filters by unit with `ScopeFilterBar` and by work mode; the
 * filters saved in this browser; "Exportar CSV" with Report.Export (07 `GET /reports/{reportCode}/export`). The report and its filters live in the
 * address (ids and codes, never a name), so a link or a saved filter opens the same report. The permissions only shape the page: the API decides what
 * each person reads (05 §8.5, RF-REP-011).
 */
export function ReportsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const [search, setSearch] = useSearchParams();
  const { roles } = useSession();
  const reports = reportsFor(roles);
  const choice = useMemo(() => withinReports(choiceFromSearch(search), reports), [search, reports]);
  const [today] = useState(() => todayOf(serverNow()));
  const weekStart = useWeekStart(choice.period === 'week', today);
  const range = periodRange(choice.period, choice.date ?? today, weekStart.data ?? null, today);
  const params = range === null ? null : reportParams(choice, range);
  const report = useReport(choice.report, params);
  const canExport = useHoldsOverOthers('Report.Export');
  const resultsHeading = useRef<HTMLHeadingElement>(null);
  const change = (next: ReportChoice) => {
    // Replaced, not pushed: each select would otherwise leave a step in the history of the browser.
    setSearch(searchOf(normalized(next)), { replace: true });
  };
  const clearFilters = () => {
    change(withoutFilters(choice));
    // The button leaves with the filters: the focus goes to the report they narrowed (09 §8.2).
    requestAnimationFrame(() => {
      resultsHeading.current?.focus();
    });
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-6">
      <div className="flex flex-col gap-2">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.reports.title)}
        </h1>
        <p className="max-w-prose text-muted-foreground">{t(($) => $.page.reports.intro)}</p>
      </div>
      <ChoiceForm
        choice={choice}
        onChange={change}
        reports={reports}
        today={today}
        weekStart={weekStart}
      />
      <ScopeFilters choice={choice} onChange={change} onClear={clearFilters} />
      <SavedFiltersPanel
        onApply={(saved) => {
          setSearch(searchOf(choiceFromSearch(new URLSearchParams(saved))), { replace: true });
        }}
        search={searchOf(choice, false).toString()}
      />
      {canExport && range !== null && (
        <ExportReport choice={choice} key={searchOf(choice).toString()} range={range} />
      )}
      <Results
        choice={choice}
        heading={resultsHeading}
        onClear={clearFilters}
        report={report}
        today={today}
        waiting={range === null}
      />
    </section>
  );
}

/** The report, its view, the kind of period and the period, its split and its grouping; each change reads the report of the new choice. */
function ChoiceForm({
  choice,
  onChange,
  reports,
  today,
  weekStart,
}: {
  choice: ReportChoice;
  onChange: (choice: ReportChoice) => void;
  reports: readonly ReportAlias[];
  today: string;
  weekStart: UseQueryResult<number | null, ApiProblem>;
}) {
  const { t } = useTranslation();
  const splits = splitsFor(choice.period, choice.matrix);
  return (
    <fieldset className="flex flex-wrap items-end gap-4">
      <legend className="sr-only">{t(($) => $.page.reports.choice.legend)}</legend>
      <FormField id="reportes-reporte" label={t(($) => $.page.reports.choice.report)}>
        {(control) => (
          <select
            {...control}
            className={controlClasses}
            onChange={(event) => {
              onChange({ ...choice, report: oneOf(reports, event.target.value) ?? choice.report });
            }}
            value={choice.report}
          >
            <option value="attendance">{t(($) => $.page.reports.choice.reports.attendance)}</option>
            <option value="worked-vs-scheduled">
              {t(($) => $.page.reports.choice.reports.workedVsScheduled)}
            </option>
            {reports.includes('record-quality') && (
              <option value="record-quality">
                {t(($) => $.page.reports.choice.reports.recordQuality)}
              </option>
            )}
          </select>
        )}
      </FormField>
      {choice.report === 'attendance' && (
        <FormField id="reportes-vista" label={t(($) => $.page.reports.choice.view)}>
          {(control) => (
            <select
              {...control}
              className={controlClasses}
              onChange={(event) => {
                onChange({ ...choice, matrix: event.target.value === 'matrix' });
              }}
              value={choice.matrix ? 'matrix' : 'summary'}
            >
              <option value="summary">{t(($) => $.page.reports.choice.views.summary)}</option>
              <option value="matrix">{t(($) => $.page.reports.choice.views.matrix)}</option>
            </select>
          )}
        </FormField>
      )}
      <FormField id="reportes-periodo" label={t(($) => $.page.reports.choice.period)}>
        {(control) => (
          <select
            {...control}
            className={controlClasses}
            onChange={(event) => {
              onChange({ ...choice, period: oneOf(PERIODS, event.target.value) ?? choice.period });
            }}
            value={choice.period}
          >
            {PERIODS.map((period) => (
              <option key={period} value={period}>
                {t(($) => $.page.reports.choice.periods[period])}
              </option>
            ))}
          </select>
        )}
      </FormField>
      <PeriodControl choice={choice} onChange={onChange} today={today} weekStart={weekStart} />
      {splits.length > 0 && (
        <FormField id="reportes-desglose" label={t(($) => $.page.reports.choice.split)}>
          {(control) => (
            <select
              {...control}
              className={controlClasses}
              onChange={(event) => {
                onChange({ ...choice, split: oneOf(splits, event.target.value) });
              }}
              value={choice.split ?? ''}
            >
              <option value="">{t(($) => $.page.reports.choice.splits.none)}</option>
              {splits.map((split) => (
                <option key={split} value={split}>
                  {t(($) => $.page.reports.choice.splits[split])}
                </option>
              ))}
            </select>
          )}
        </FormField>
      )}
      {!choice.matrix && (
        <FormField id="reportes-agrupar" label={t(($) => $.page.reports.choice.groupBy)}>
          {(control) => (
            <select
              {...control}
              className={controlClasses}
              onChange={(event) => {
                onChange({ ...choice, groupBy: oneOf(GROUPS, event.target.value) });
              }}
              value={choice.groupBy ?? ''}
            >
              <option value="">{t(($) => $.page.reports.choice.groups.none)}</option>
              {GROUPS.map((group) => (
                <option key={group} value={group}>
                  {t(($) => $.page.reports.choice.groups[group])}
                </option>
              ))}
            </select>
          )}
        </FormField>
      )}
    </fieldset>
  );
}

/**
 * The period with ‹ › (`PeriodPicker`). A week needs the first day of the week of the tenant, which the API says (`useWeekStart`): until then the
 * picker waits, and it says so if the API could not tell it. Today is kept out of the address, so a saved link always opens the period in progress.
 */
function PeriodControl({
  choice,
  onChange,
  today,
  weekStart,
}: {
  choice: ReportChoice;
  onChange: (choice: ReportChoice) => void;
  today: string;
  weekStart: UseQueryResult<number | null, ApiProblem>;
}) {
  const { t } = useTranslation();
  const weekStartDay = weekStart.data ?? null;
  if (choice.period === 'week' && weekStartDay === null) {
    return weekStart.isPending || weekStart.isFetching ? (
      <p className="text-note text-muted-foreground">
        {t(($) => $.page.reports.choice.weekLoading)}
      </p>
    ) : (
      <div className="flex flex-wrap items-center gap-2" role="alert">
        <p>{t(($) => $.page.reports.choice.weekFailed)}</p>
        <Button
          onClick={() => {
            void weekStart.refetch();
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.state.error.retry)}
        </Button>
      </div>
    );
  }

  return (
    <PeriodPicker
      granularity={choice.period}
      onChange={(value) => {
        const date = validDate(value);
        if (date !== null) {
          onChange({ ...choice, date: date === today ? null : date });
        }
      }}
      value={choice.date ?? today}
      {...(weekStartDay === null ? {} : { weekStartDay })}
    />
  );
}

/** The id a select of the bar holds; null for "Todos". */
const idOf = (value: string | undefined) => (value === undefined || value === '' ? null : value);

const SCOPE_LABELS = {
  employerId: 'employer',
  workSiteId: 'workSite',
  departmentId: 'department',
  teamId: 'team',
} as const satisfies Record<ScopeKey, string>;

/**
 * The filters by unit (`ScopeFilterBar`, with the catalog of the organization for whoever reads it, Organization.View) and by work mode, which anybody
 * may narrow. A unit of the address that the lists do not have keeps its place as "La unidad elegida"; a unit the person cannot read by name is said in
 * words, so the report never looks wider than it is. "Limpiar filtros" removes them all and keeps the report and the period.
 */
function ScopeFilters({
  choice,
  onChange,
  onClear,
}: {
  choice: ReportChoice;
  onChange: (choice: ReportChoice) => void;
  onClear: () => void;
}) {
  const { t } = useTranslation();
  const readsCatalog = useHoldsOverOthers('Organization.View');
  const catalog = useScopeCatalog(readsCatalog);
  const scopeDimensions: ScopeDimension[] = readsCatalog
    ? SCOPE_KEYS.map((key) => {
        const options = catalog.options[key];
        const id = choice[key];
        return {
          key,
          label: t(($) => $.page.reports.filters[SCOPE_LABELS[key]]),
          options:
            id === null || options.some((option) => option.value === id)
              ? options
              : [...options, { value: id, label: t(($) => $.page.reports.filters.unknownOption) }],
        };
      })
    : [];
  const dimensions: ScopeDimension[] = [
    ...scopeDimensions,
    {
      key: 'workMode',
      label: t(($) => $.page.reports.filters.workMode),
      options: WORK_MODES.map((mode) => ({
        value: mode,
        label: t(($) => $.page.reports.filters.workModes[mode]),
      })),
    },
  ];
  const hiddenScope = !readsCatalog && SCOPE_KEYS.some((key) => choice[key] !== null);
  return (
    <div className="flex flex-col gap-2">
      <ScopeFilterBar
        dimensions={dimensions}
        onChange={(value) => {
          onChange({
            ...choice,
            ...(readsCatalog
              ? {
                  employerId: idOf(value.employerId),
                  workSiteId: idOf(value.workSiteId),
                  departmentId: idOf(value.departmentId),
                  teamId: idOf(value.teamId),
                }
              : {}),
            workMode: oneOf(WORK_MODES, value.workMode ?? null),
          });
        }}
        value={{
          employerId: choice.employerId ?? '',
          workSiteId: choice.workSiteId ?? '',
          departmentId: choice.departmentId ?? '',
          teamId: choice.teamId ?? '',
          workMode: choice.workMode ?? '',
        }}
      />
      {readsCatalog && (
        <p className="max-w-prose text-note text-muted-foreground">
          {catalog.loading
            ? t(($) => $.page.reports.filters.loadingOptions)
            : catalog.failed
              ? t(($) => $.page.reports.filters.optionsFailed)
              : t(($) => $.page.reports.filters.catalogNote)}
        </p>
      )}
      {hiddenScope && (
        <p className="max-w-prose text-note">{t(($) => $.page.reports.filters.hiddenScope)}</p>
      )}
      {hasFilters(choice) && (
        <div>
          <Button onClick={onClear} type="button" variant="outline">
            <FunnelX aria-hidden="true" />
            {t(($) => $.page.reports.filters.clear)}
          </Button>
        </div>
      )}
    </div>
  );
}

/**
 * The report of the choice (07 `GET /reports/{reportCode}`): its rows in pages, or what the API answered instead. The heading always names the report,
 * so the focus has a place to go back to; while another choice is read the previous report stays on screen with "Actualizando…", and the end of the
 * read is said once (WCAG 4.1.3), never on each page.
 */
function Results({
  choice,
  report,
  today,
  waiting,
  heading,
  onClear,
}: {
  choice: ReportChoice;
  report: ReturnType<typeof useReport>;
  today: string;
  /** Whether the dates are not known yet (the first day of the week). */
  waiting: boolean;
  heading: RefObject<HTMLHeadingElement | null>;
  onClear: () => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const pages = report.data?.pages ?? [];
  const first = pages[0];
  const ready =
    first === undefined || report.isPlaceholderData
      ? ''
      : t(($) => $.page.reports.result.ready, {
          count: countOf(first.rowCount) ?? 0,
          value: formatCount(countOf(first.rowCount) ?? 0),
        });
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h2 className="text-body font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {first === undefined
          ? reportTitle(t, choice.report, choice.matrix ? 'matrix' : 'summary')
          : reportTitle(t, first.alias, first.view)}
        {report.isPlaceholderData && (
          <span className="font-normal text-muted-foreground"> · {t(($) => $.state.loading)}</span>
        )}
      </h2>
      <p className="sr-only" role="status">
        {ready}
      </p>
      {first !== undefined ? (
        <ReportResults
          choiceKey={searchOf(choice).toString()}
          hasNextPage={report.hasNextPage}
          loadingMore={report.isFetchingNextPage}
          moreFailed={report.isFetchNextPageError}
          onMore={() => void report.fetchNextPage()}
          pages={pages}
          today={today}
        />
      ) : report.isError ? (
        <ReportFailureView
          error={report.error}
          filtered={hasFilters(choice)}
          onClear={onClear}
          onRetry={() => void report.refetch()}
        />
      ) : (
        // While the first day of the week is read, the period says so; nothing is read yet.
        !waiting && <LoadingRows />
      )}
    </section>
  );
}

/**
 * What the API answered instead of the report: 403 "Sin acceso"; 404 of a filtered report, a unit the tenant does not have, with "Limpiar filtros"; 422
 * `ReportTooLarge`, more than 10,000 rows, which asks to narrow it without a retry; anything else with its code and a retry.
 */
function ReportFailureView({
  error,
  filtered,
  onRetry,
  onClear,
}: {
  error: ApiProblem;
  filtered: boolean;
  onRetry: () => void;
  onClear: () => void;
}) {
  const { t } = useTranslation();
  switch (reportFailure(error, filtered)) {
    case 'forbidden':
      return <EmptyState icon={Lock} title={t(($) => $.state.forbidden)} />;
    case 'notFound':
      return (
        <EmptyState
          action={
            <Button onClick={onClear} type="button" variant="outline">
              <FunnelX aria-hidden="true" />
              {t(($) => $.page.reports.filters.clear)}
            </Button>
          }
          body={t(($) => $.page.reports.result.notFound.body)}
          icon={SearchX}
          title={t(($) => $.page.reports.result.notFound.title)}
        />
      );
    case 'tooLarge':
      return (
        <ErrorState
          body={t(($) => $.page.reports.result.tooLarge.body)}
          title={t(($) => $.page.reports.result.tooLarge.title)}
        />
      );
    case 'other':
      return <ErrorState onRetry={onRetry} supportCode={error.supportCode} />;
  }
}

/**
 * "Exportar CSV" (09 UX-111 "Exportar", RF-REP-012; 07 `GET /reports/{reportCode}/export`, part 32e-1): the report of the choice with every row, in a
 * CSV with the separator of the API (comma). The file arrives whole, untouched (its BOM included), and the browser saves it under the name the API gives
 * it (`REP-005_desde_hasta.csv`); nothing of a person is in the address. It needs a recent sign-in, which only the API decides: its 401 offers to
 * confirm the identity and come back here with the same filters. More than 10,000 lines is 422 `ReportTooLarge`: the page offers to generate the same
 * report in the background (`BackgroundExport`, part 32i-2), or to narrow it.
 */
function ExportReport({ choice, range }: { choice: ReportChoice; range: ReportRange }) {
  const { t } = useTranslation();
  const helpId = useId();
  const [saved, setSaved] = useState<string | null>(null);
  const [failure, setFailure] = useState<ExportFailure | null>(null);
  // The key of the request in the background lives with the choice (this block is keyed by it), not with the block that shows the 422.
  const keyFor = useIdempotencyKey();
  // And the key of each body asked for in the background, which outlives the block that shows the 422 (review of #495).
  const [backgroundKeys] = useState(() => new Map<string, string>());
  // While the request in the background has no answer, "Exportar CSV" waits: it would replace that block and let the same report be asked for twice.
  const [backgroundPending, setBackgroundPending] = useState(false);
  const exporting = useMutation<
    ApiFile,
    ApiProblem,
    { report: string; params: ReportsExportParams; fallback: string }
  >({
    mutationFn: ({ report, params }) =>
      apiFetchFile(getReportsExportUrl(report, params), 'text/csv'),
    onMutate: () => {
      setSaved(null);
      setFailure(null);
    },
    onSuccess: (file, { fallback }) => {
      const name = file.fileName ?? fallback;
      browser.saveFile(name, file.blob);
      setSaved(name);
    },
    onError: (error) => {
      setFailure(exportFailure(error));
    },
  });
  const start = () => {
    exporting.mutate({
      report: choice.report,
      params: reportParams(choice, range),
      fallback: exportFileName(choice, range),
    });
  };

  return (
    <div className="flex flex-col items-start gap-2">
      <Button
        aria-busy={exporting.isPending}
        aria-describedby={helpId}
        disabled={exporting.isPending || backgroundPending}
        onClick={start}
        type="button"
        variant="outline"
      >
        <Download aria-hidden="true" />
        {exporting.isPending
          ? t(($) => $.page.reports.export.busy)
          : t(($) => $.page.reports.export.button)}
      </Button>
      <p className="max-w-prose text-note text-muted-foreground" id={helpId}>
        {t(($) => $.page.reports.export.help)}
      </p>
      {/* The result of what the person asked for (WCAG 4.1.3). */}
      <p className="text-note" role="status">
        {saved !== null && t(($) => $.page.reports.export.done, { name: saved })}
      </p>
      {failure !== null && (
        <ExportFailureView
          background={
            <BackgroundExport
              choice={choice}
              keyFor={keyFor}
              keys={backgroundKeys}
              onPending={setBackgroundPending}
              range={range}
            />
          }
          failure={failure}
          onRetry={start}
        />
      )}
    </div>
  );
}

function ExportFailureView({
  failure,
  onRetry,
  background,
}: {
  failure: ExportFailure;
  onRetry: () => void;
  /** What a report too large for the CSV on screen offers instead. */
  background: ReactNode;
}) {
  const { t } = useTranslation();
  switch (failure.kind) {
    case 'reauth':
      return (
        <div className="w-full rounded-card border border-border p-4">
          <ReauthNotice
            expired
            texts={{
              title: t(($) => $.page.reports.export.reauth.title),
              body: t(($) => $.page.reports.export.reauth.body),
              expired: t(($) => $.page.reports.export.reauth.expired),
            }}
          />
        </div>
      );
    case 'tooLarge':
      return background;
    case 'rateLimited':
      return (
        <ErrorState
          body={
            failure.seconds === null
              ? t(($) => $.page.reports.export.rateLimited.bodyNoTime)
              : t(($) => $.page.reports.export.rateLimited.body, { seconds: failure.seconds })
          }
          className="w-full"
          onRetry={onRetry}
          title={t(($) => $.page.reports.export.rateLimited.title)}
        />
      );
    case 'offline':
      return (
        <ErrorState
          body={t(($) => $.page.reports.export.offline.body)}
          className="w-full"
          onRetry={onRetry}
          title={t(($) => $.page.reports.export.offline.title)}
        />
      );
    case 'forbidden':
      return (
        <ErrorState
          body={t(($) => $.page.reports.export.forbidden.body)}
          className="w-full"
          title={t(($) => $.page.reports.export.forbidden.title)}
        />
      );
    case 'other':
      return (
        <ErrorState
          body={t(($) => $.page.reports.export.failed.body)}
          className="w-full"
          onRetry={onRetry}
          supportCode={failure.problem.supportCode}
          title={t(($) => $.page.reports.export.failed.title)}
        />
      );
  }
}
