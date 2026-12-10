import type {
  ReportFiguresView,
  ReportHighlightView,
  ReportMatrixCellView,
  ReportMatrixColumnView,
  ReportRowView,
  ReportView,
} from '@jornada/api-client';
import { LOCALE, formatTime } from '@jornada/i18n';
import { Button, DataTable, EmptyState, KpiTile, cn, formatLocalDate } from '@jornada/ui-web';
import type { ColumnDef } from '@tanstack/react-table';
import {
  Bed,
  CalendarHeart,
  CalendarOff,
  CircleAlert,
  CircleCheck,
  CircleSlash,
  ClockAlert,
  FileSignature,
  Hourglass,
  House,
  Info,
  Minus,
  SearchCheck,
  SearchX,
  type LucideIcon,
} from 'lucide-react';
import { useEffect, useId, useRef, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { countOf } from '../home/dashboard';
import {
  GROUPS,
  OFF_STATUSES,
  formatCount,
  formatMetric,
  formatRate,
  groupText,
  legendOf,
  matrixStatus,
  metricsOf,
  noticeText,
  oneOf,
  periodText,
  rateDetail,
  reportTitle,
  rowId,
  rowsOf,
  shownMetrics,
  type MatrixStatus,
  type MetricSpec,
} from './reports';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * A report as the API answered it (07 `GET /reports/{reportCode}`): its dates, definitions and moment, the days provisional and in dispute it includes
 * ("Incluye 3 días provisionales"), its notices in words, the totals as tiles, the highlights of REP-019, and its rows in a table whose first column
 * stays fixed (the summary) or the matrix of REP-004 with its legend and its totals by date. A metric without a source (null, S2) is no tile and no
 * column, never 0; a scheduled day without a punch is "Sin registro", never an absence (S3).
 */
export function ReportResults({
  pages,
  today,
  choiceKey,
  hasNextPage,
  loadingMore,
  moreFailed,
  onMore,
}: {
  pages: readonly ReportView[];
  today: string;
  /** The choice the report was asked for, as its address says it: a new choice starts "Cargar más filas" again. */
  choiceKey: string;
  hasNextPage: boolean;
  loadingMore: boolean;
  moreFailed: boolean;
  onMore: () => void;
}) {
  const { t } = useTranslation();
  const detailId = useId();
  const first = pages[0];
  if (first === undefined) {
    return null;
  }

  const rows = rowsOf(pages);
  const rowCount = countOf(first.rowCount) ?? rows.length;
  const empty = rows.length === 0 && !hasNextPage;
  return (
    <>
      <ReportMeta report={first} today={today} />
      {empty ? (
        <EmptyState
          body={t(($) => $.page.reports.result.empty.body)}
          icon={SearchX}
          title={t(($) => $.page.reports.result.empty.title)}
        />
      ) : (
        <>
          <Totals report={first} />
          {first.highlights !== null && (
            <Highlights
              cut={first.totals.recordQuality?.agreementCut ?? null}
              highlights={first.highlights}
            />
          )}
          <section aria-labelledby={detailId} className="flex flex-col gap-3">
            <h3 className="text-body font-semibold" id={detailId}>
              {first.view === 'matrix'
                ? t(($) => $.page.reports.choice.views.matrix)
                : t(($) => $.page.reports.result.detail)}
            </h3>
            {first.view === 'matrix' ? (
              <>
                <MatrixLegend legend={first.legend} />
                <MatrixTable report={first} rows={rows} />
              </>
            ) : (
              <SummaryTable report={first} rows={rows} />
            )}
            <MoreRows
              hasNextPage={hasNextPage}
              key={choiceKey}
              loadingMore={loadingMore}
              moreFailed={moreFailed}
              onMore={onMore}
              rowCount={rowCount}
              shown={rows.length}
            />
          </section>
          {first.view === 'matrix' && first.columns !== null && (
            <DateTotals columns={first.columns} />
          )}
        </>
      )}
    </>
  );
}

/**
 * "Del 01/12/2026 al 10/12/2026 (hasta hoy) · Definiciones met/v1 · calculado a las 12:30", the days provisional and in dispute the report includes, and
 * its notices in words (one this web does not know yet is left out). The provisional days come first: they can still change (04 §1.3, n_prov).
 */
function ReportMeta({ report, today }: { report: ReportView; today: string }) {
  const { t } = useTranslation();
  const provisional = countOf(report.provisional) ?? 0;
  const disputed = countOf(report.disputed) ?? 0;
  const notices = report.notices.flatMap((notice) => {
    const text = noticeText(t, notice);
    return text === null ? [] : [{ notice, text }];
  });
  const range =
    report.from === report.to
      ? t(($) => $.page.reports.result.day, { date: formatLocalDate(report.from) })
      : t(($) => $.page.reports.result.range, {
          from: formatLocalDate(report.from),
          to: formatLocalDate(report.to),
        });
  const untilToday = report.from !== report.to && report.to === today;
  return (
    <div className="flex flex-col gap-2">
      <p className="text-note text-muted-foreground tabular-nums">
        {range}
        {untilToday && ` (${t(($) => $.page.reports.result.untilToday)})`} ·{' '}
        {t(($) => $.page.reports.result.definitions, { version: report.metricVersion })} ·{' '}
        {t(($) => $.page.reports.result.asOf, {
          time: formatTime(report.asOf, REFERENCE_ZONE),
        })}
      </p>
      {provisional > 0 && (
        <p className="font-medium">
          {t(($) => $.page.reports.result.provisional, {
            count: provisional,
            value: formatCount(provisional),
          })}
        </p>
      )}
      {disputed > 0 && (
        <p className="font-medium">
          {t(($) => $.page.reports.result.disputed, {
            count: disputed,
            value: formatCount(disputed),
          })}
        </p>
      )}
      {notices.length > 0 && (
        <ul aria-label={t(($) => $.page.reports.result.notices)} className="flex flex-col gap-1">
          {notices.map(({ notice, text }) => (
            <li className="flex max-w-prose items-start gap-2 text-note" key={notice}>
              <Info aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-muted-foreground" />
              <span>{text}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

/** The totals of the report as tiles: the people and worker-days, then each metric with a source, a rate with what it is made of ("41 de 50"). */
function Totals({ report }: { report: ReportView }) {
  const { t } = useTranslation();
  const id = useId();
  const totals = report.totals;
  const tiles: { key: string; label: string; value: string | null; detail?: string }[] = [
    {
      key: 'workers',
      label: t(($) => $.page.reports.result.workers),
      value: countText(totals.workers),
    },
    {
      key: 'workerDays',
      label: t(($) => $.page.reports.result.workerDays),
      value: countText(totals.workerDays),
    },
    ...shownMetrics(metricsOf(report.alias), totals).flatMap((spec) => {
      const figure = spec.read(totals);
      return figure === null
        ? []
        : [
            {
              key: spec.key,
              label: metricLabel(t, spec),
              value: figure.value === null ? null : formatMetric(spec.kind, figure.value),
              ...(spec.kind === 'rate' ? { detail: rateDetail(t, figure) } : {}),
            },
          ];
    }),
  ];
  return (
    <section aria-labelledby={id} className="flex flex-col gap-3">
      <h3 className="text-body font-semibold" id={id}>
        {t(($) => $.page.reports.result.totals)}
      </h3>
      <ul
        aria-labelledby={id}
        className="grid grid-cols-[repeat(auto-fill,minmax(11rem,1fr))] gap-3"
      >
        {tiles.map((tile) => (
          <li className="flex" key={tile.key}>
            <KpiTile
              className="flex-1"
              label={tile.label}
              value={tile.value}
              {...(tile.detail === undefined ? {} : { detail: tile.detail })}
            />
          </li>
        ))}
      </ul>
    </section>
  );
}

function countText(value: number | string): string | null {
  const count = countOf(value);
  return count === null ? null : formatCount(count);
}

/** The label of a metric of the screen. */
export function metricLabel(t: Translate, spec: MetricSpec): string {
  return t(($) => $.page.reports.metrics[spec.key]);
}

/** "—" read as "Sin dato": a rate over an empty base, a cell without a status. */
function NoValue() {
  const { t } = useTranslation();
  return (
    <>
      <span aria-hidden="true">—</span>
      <span className="sr-only">{t(($) => $.page.reports.result.noValue)}</span>
    </>
  );
}

/** A figure of a row: its value; "—" over an empty base; "No disponible" when the row has no source for a metric the totals have. */
function MetricCell({ spec, figures }: { spec: MetricSpec; figures: ReportFiguresView }) {
  const { t } = useTranslation();
  const figure = spec.read(figures);
  if (figure === null) {
    return (
      <span className="text-muted-foreground">{t(($) => $.page.reports.result.unavailable)}</span>
    );
  }

  return figure.value === null ? (
    <NoValue />
  ) : (
    <span className="tabular-nums whitespace-nowrap">{formatMetric(spec.kind, figure.value)}</span>
  );
}

/**
 * The summary in a table whose first column names the row and stays fixed (09 UX-111): the unit ("Sin equipo" for the group without one), the period
 * of the row when the report is split, the people and worker-days, and one column for each metric the totals have.
 */
function SummaryTable({ report, rows }: { report: ReportView; rows: ReportRowView[] }) {
  const { t } = useTranslation();
  const groupBy = oneOf(GROUPS, report.groupBy);
  const split = report.granularity !== 'period';
  const specs = shownMetrics(metricsOf(report.alias), report.totals);
  const columns: ColumnDef<ReportRowView>[] = [
    {
      id: 'row',
      header: () =>
        groupBy === null
          ? t(($) => $.page.reports.result.periodColumn)
          : t(($) => $.page.reports.choice.groups[groupBy]),
      cell: ({ row }) => {
        const period = periodText(row.original.periodStart, row.original.periodEnd);
        const name =
          groupBy === null
            ? split
              ? null
              : t(($) => $.page.reports.result.allScope)
            : groupText(t, groupBy, row.original);
        return (
          <span className="flex flex-col">
            {name !== null && <span className="font-medium">{name}</span>}
            {(split || name === null || groupBy === null) && (
              <span
                className={cn('tabular-nums', name !== null && 'text-note text-muted-foreground')}
              >
                {period}
              </span>
            )}
          </span>
        );
      },
    },
    {
      id: 'workers',
      header: () => t(($) => $.page.reports.result.workers),
      cell: ({ row }) => (
        <span className="tabular-nums">{countText(row.original.figures.workers)}</span>
      ),
    },
    {
      id: 'workerDays',
      header: () => t(($) => $.page.reports.result.workerDays),
      cell: ({ row }) => (
        <span className="tabular-nums">{countText(row.original.figures.workerDays)}</span>
      ),
    },
    ...specs.map((spec): ColumnDef<ReportRowView> => ({
      id: spec.key,
      header: () => metricLabel(t, spec),
      cell: ({ row }) => <MetricCell figures={row.original.figures} spec={spec} />,
    })),
  ];
  return (
    <DataTable
      caption={t(($) => $.page.reports.result.caption, {
        report: reportTitle(t, report.alias, report.view),
        from: formatLocalDate(report.from),
        to: formatLocalDate(report.to),
      })}
      columns={columns}
      data={rows}
      getRowId={rowId}
      height={520}
      rowHeader
      rowHeight={56}
    />
  );
}

/**
 * The look of each status of the matrix: the tokens of 09 §2.2 where one fits (Asistió and Remoto are a presence, valid; "Incompleta", like "Sin
 * registro", asks for attention, orange and never red: neither is an error nor an absence; "En revisión" is review) and neutral for the days without
 * hours scheduled; an icon of 09 §2.3 each (Remoto is `house`). The abbreviation and the word always go with them (RNF-014).
 */
const statusLooks: Record<MatrixStatus, { icon: LucideIcon; classes: string }> = {
  Attended: { icon: CircleCheck, classes: 'bg-status-valid-background text-status-valid' },
  Incomplete: {
    icon: CircleAlert,
    classes: 'bg-status-incomplete-background text-status-incomplete',
  },
  UnderReview: { icon: SearchCheck, classes: 'bg-status-review-background text-status-review' },
  WithoutRecord: {
    icon: ClockAlert,
    classes: 'bg-status-incomplete-background text-status-incomplete',
  },
  Pending: { icon: Hourglass, classes: 'bg-muted text-foreground' },
  Rest: { icon: Bed, classes: 'bg-muted text-foreground' },
  Holiday: { icon: CalendarHeart, classes: 'bg-muted text-foreground' },
  Remote: { icon: House, classes: 'bg-status-valid-background text-status-valid' },
  NoSchedule: { icon: CalendarOff, classes: 'bg-muted text-foreground' },
  Exempt: { icon: CircleSlash, classes: 'bg-muted text-foreground' },
  NotInForce: { icon: Minus, classes: 'bg-muted text-foreground' },
};

/** The marks of a cell, after its abbreviation: symbols, said in words. */
const MARKS = [
  { key: 'provisional', symbol: '*' },
  { key: 'corrected', symbol: '✎' },
  { key: 'disputed', symbol: '⚖' },
  { key: 'workedOff', symbol: '+' },
] as const;

type MarkKey = (typeof MARKS)[number]['key'];

function marksOf(cell: ReportMatrixCellView, status: MatrixStatus): MarkKey[] {
  return MARKS.filter(({ key }) =>
    key === 'workedOff' ? cell.worked && OFF_STATUSES.includes(status) : cell[key],
  ).map(({ key }) => key);
}

function statusWord(t: Translate, status: MatrixStatus): string {
  return t(($) => $.page.reports.matrix.statuses[status]);
}

function statusAbbreviation(t: Translate, status: MatrixStatus): string {
  return t(($) => $.page.reports.matrix.abbreviations[status]);
}

function markWord(t: Translate, mark: MarkKey): string {
  return t(($) => $.page.reports.matrix.marks[mark]);
}

/** A status as its icon and abbreviation on the color of its token; `children` after the abbreviation. */
function StatusChip({ status, children }: { status: MatrixStatus; children?: ReactNode }) {
  const { t } = useTranslation();
  const { icon: Icon, classes } = statusLooks[status];
  return (
    <span
      className={cn(
        'inline-flex items-center gap-0.5 rounded-field px-1 py-0.5 text-note font-medium whitespace-nowrap',
        classes,
      )}
      data-status={status}
    >
      <Icon aria-hidden="true" className="size-3.5 shrink-0" />
      <span aria-hidden="true">{statusAbbreviation(t, status)}</span>
      {children}
    </span>
  );
}

/** A cell of the matrix: icon + abbreviation + marks, said as the word and the marks ("Asistió, Provisional"); "—" without a status. */
function MatrixCell({ cell }: { cell: ReportMatrixCellView | undefined }) {
  const { t } = useTranslation();
  const status = matrixStatus(cell?.status ?? null);
  if (cell === undefined || status === null) {
    return <NoValue />;
  }

  const marks = marksOf(cell, status);
  return (
    <StatusChip status={status}>
      {marks.length > 0 && (
        <span aria-hidden="true">
          {MARKS.filter(({ key }) => marks.includes(key))
            .map(({ symbol }) => symbol)
            .join('')}
        </span>
      )}
      <span className="sr-only">
        {[statusWord(t, status), ...marks.map((mark) => markWord(t, mark))].join(', ')}
      </span>
    </StatusChip>
  );
}

/** The legend of the matrix (RNF-014, 09 UX-111 "leyenda de estados"): icon + abbreviation + word in the order the API gives, and the marks. */
function MatrixLegend({ legend }: { legend: readonly string[] | null }) {
  const { t } = useTranslation();
  const id = useId();
  const marksId = useId();
  return (
    <div className="flex flex-col gap-2 rounded-card border border-border p-3">
      <h4 className="text-note font-semibold" id={id}>
        {t(($) => $.page.reports.matrix.legend)}
      </h4>
      <ul aria-labelledby={id} className="flex flex-wrap gap-x-4 gap-y-2">
        {legendOf(legend).map((status) => (
          <li className="flex items-center gap-1 text-note" key={status}>
            <StatusChip status={status} />
            <span>{statusWord(t, status)}</span>
          </li>
        ))}
      </ul>
      <h4 className="text-note font-semibold" id={marksId}>
        {t(($) => $.page.reports.matrix.marksLegend)}
      </h4>
      <ul aria-labelledby={marksId} className="flex flex-wrap gap-x-4 gap-y-2">
        {MARKS.map(({ key, symbol }) => (
          <li className="flex items-center gap-1 text-note" key={key}>
            <span aria-hidden="true" className="font-semibold">
              {symbol}
            </span>
            <span>{markWord(t, key)}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

const WEEKDAY = new Intl.DateTimeFormat(LOCALE, { weekday: 'short', timeZone: 'UTC' });
const FULL_DATE = new Intl.DateTimeFormat(LOCALE, {
  weekday: 'long',
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  timeZone: 'UTC',
});
const utcDate = (date: string) => new Date(`${date}T00:00:00Z`);

/** The dates of the matrix: the ones of its columns, or each date of the range when the API gives none. */
function datesOf(report: ReportView): string[] {
  if (report.columns !== null) {
    return report.columns.map((column) => column.date);
  }

  const dates: string[] = [];
  for (
    let date = utcDate(report.from);
    date <= utcDate(report.to);
    date.setUTCDate(date.getUTCDate() + 1)
  ) {
    dates.push(date.toISOString().slice(0, 10));
  }

  return dates;
}

/**
 * The matrix of REP-004 (RF-REP-003): a row per person whose name stays fixed on the left, a column per date (its weekday and day shown, the whole date
 * said), the days of each status of the row and its attendance rate (MET-004).
 */
function MatrixTable({ report, rows }: { report: ReportView; rows: ReportRowView[] }) {
  const { t } = useTranslation();
  const dates = datesOf(report);
  const columns: ColumnDef<ReportRowView>[] = [
    {
      id: 'person',
      header: () => t(($) => $.page.reports.matrix.person),
      cell: ({ row }) => (
        <span className="font-medium whitespace-nowrap">
          {row.original.groupName ?? t(($) => $.page.reports.result.noName)}
        </span>
      ),
    },
    ...dates.map((date): ColumnDef<ReportRowView> => ({
      id: date,
      header: () => (
        <span className="flex flex-col items-center font-normal">
          <span aria-hidden="true" className="text-note">
            {WEEKDAY.format(utcDate(date))}
          </span>
          <span aria-hidden="true" className="tabular-nums">
            {date.slice(8, 10)}
          </span>
          <span className="sr-only">{FULL_DATE.format(utcDate(date))}</span>
        </span>
      ),
      cell: ({ row }) => (
        <MatrixCell cell={row.original.matrix?.cells.find((cell) => cell.date === date)} />
      ),
    })),
    {
      id: 'counts',
      header: () => t(($) => $.page.reports.matrix.counts),
      cell: ({ row }) => <StatusCounts row={row.original} />,
    },
    {
      id: 'attendanceRate',
      header: () => t(($) => $.page.reports.matrix.attendanceRate),
      cell: ({ row }) => {
        const metric = row.original.figures.attendance?.attendanceRate ?? null;
        if (metric === null) {
          return (
            <span className="text-muted-foreground">
              {t(($) => $.page.reports.result.unavailable)}
            </span>
          );
        }

        const rate = formatRate(countOf(metric.value));
        return rate === null ? <NoValue /> : <span className="tabular-nums">{rate}</span>;
      },
    },
  ];
  return (
    <DataTable
      caption={t(($) => $.page.reports.matrix.caption, {
        from: formatLocalDate(report.from),
        to: formatLocalDate(report.to),
      })}
      columns={columns}
      data={rows}
      getRowId={rowId}
      height={520}
      rowHeader
      rowHeight={48}
    />
  );
}

/** "A 18 · SR 2 · D 8", said as "Asistió: 18, Sin registro: 2, Descanso: 8". */
function StatusCounts({ row }: { row: ReportRowView }) {
  const { t } = useTranslation();
  const counts = (row.matrix?.statusCounts ?? []).flatMap((count) => {
    const status = matrixStatus(count.status);
    const days = countOf(count.days);
    return status === null || days === null || days === 0 ? [] : [{ status, days }];
  });
  if (counts.length === 0) {
    return <NoValue />;
  }

  return (
    <span className="whitespace-nowrap tabular-nums">
      <span aria-hidden="true">
        {counts
          .map(({ status, days }) => `${statusAbbreviation(t, status)} ${formatCount(days)}`)
          .join(' · ')}
      </span>
      <span className="sr-only">
        {counts
          .map(({ status, days }) =>
            t(($) => $.page.reports.matrix.countItem, {
              status: statusWord(t, status),
              value: formatCount(days),
            }),
          )
          .join(', ')}
      </span>
    </span>
  );
}

/** The totals of each date of the matrix (04 REP-004 "totales por columna"): scheduled, present and without a record. */
function DateTotals({ columns }: { columns: readonly ReportMatrixColumnView[] }) {
  const { t } = useTranslation();
  const id = useId();
  return (
    <section aria-labelledby={id} className="flex flex-col gap-3">
      <h3 className="text-body font-semibold" id={id}>
        {t(($) => $.page.reports.matrix.columns.title)}
      </h3>
      <div
        aria-labelledby={id}
        className="max-h-96 overflow-auto rounded-card border border-border focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring"
        role="region"
        // A frame that scrolls is reached with the keyboard to scroll it (WCAG 2.1.1; axe scrollable-region-focusable).
        // eslint-disable-next-line jsx-a11y/no-noninteractive-tabindex
        tabIndex={0}
      >
        <table className="w-full border-collapse text-body-dense">
          <caption className="sr-only">{t(($) => $.page.reports.matrix.columns.caption)}</caption>
          <thead className="sticky top-0 bg-muted">
            <tr>
              <th className="px-3 py-2 text-left font-semibold" scope="col">
                {t(($) => $.page.reports.matrix.columns.date)}
              </th>
              <th className="px-3 py-2 text-left font-semibold" scope="col">
                {t(($) => $.page.reports.matrix.columns.scheduled)}
              </th>
              <th className="px-3 py-2 text-left font-semibold" scope="col">
                {t(($) => $.page.reports.matrix.columns.present)}
              </th>
              <th className="px-3 py-2 text-left font-semibold" scope="col">
                {t(($) => $.page.reports.matrix.columns.withoutRecord)}
              </th>
            </tr>
          </thead>
          <tbody>
            {columns.map((column) => (
              <tr className="border-t border-border" key={column.date}>
                <th className="px-3 py-2 text-left font-normal tabular-nums" scope="row">
                  {formatLocalDate(column.date)}
                </th>
                <td className="px-3 py-2 tabular-nums">{countText(column.scheduled)}</td>
                <td className="px-3 py-2 tabular-nums">{countText(column.present)}</td>
                <td className="px-3 py-2 tabular-nums">{countText(column.withoutRecord)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}

/** The words of the status of the agreement of a worker of a highlight (RN-168); "Sin dato" for one this web does not know yet. */
function agreementWord(t: Translate, status: string): string {
  switch (status) {
    case 'WithoutAgreement':
      return t(($) => $.page.reports.highlights.statuses.WithoutAgreement);
    case 'Declined':
      return t(($) => $.page.reports.highlights.statuses.Declined);
    case 'PendingReacceptance':
      return t(($) => $.page.reports.highlights.statuses.PendingReacceptance);
    default:
      return t(($) => $.page.reports.highlights.statuses.unknown);
  }
}

/**
 * The highlights of REP-019 (07, part 32d-2): the work sites under 95 % of accepted agreements at the cut of the totals, each with its rate, how many
 * people lack one, why it is listed and those people with the status of their agreement. The API lists up to 200 people among every site, and says so.
 */
function Highlights({
  highlights,
  cut,
}: {
  highlights: readonly ReportHighlightView[];
  cut: string | null;
}) {
  const { t } = useTranslation();
  const id = useId();
  const total = highlights.reduce(
    (sum, highlight) => sum + (countOf(highlight.withoutAcceptedAgreement) ?? 0),
    0,
  );
  const shown = highlights.reduce((sum, highlight) => sum + highlight.workers.length, 0);
  return (
    <section aria-labelledby={id} className="flex flex-col gap-3">
      <h3 className="text-body font-semibold" id={id}>
        {t(($) => $.page.reports.highlights.title)}
      </h3>
      {cut !== null && (
        <p className="text-note text-muted-foreground tabular-nums">
          {t(($) => $.page.reports.highlights.cut, { date: formatLocalDate(cut) })}
        </p>
      )}
      {highlights.length === 0 ? (
        <p>{t(($) => $.page.reports.highlights.none)}</p>
      ) : (
        <ul className="grid gap-3 lg:grid-cols-2">
          {highlights.map((highlight) => (
            <HighlightCard highlight={highlight} key={highlight.workSiteId} />
          ))}
        </ul>
      )}
      {shown < total && (
        <p className="max-w-prose text-note text-muted-foreground">
          {t(($) => $.page.reports.highlights.partial, {
            shown: formatCount(shown),
            total: formatCount(total),
          })}
        </p>
      )}
    </section>
  );
}

function HighlightCard({ highlight }: { highlight: ReportHighlightView }) {
  const { t } = useTranslation();
  const name = highlight.workSiteName ?? t(($) => $.page.reports.highlights.noName);
  const rate = formatRate(countOf(highlight.agreementRate.value));
  const numerator = countOf(highlight.agreementRate.numerator);
  const denominator = countOf(highlight.agreementRate.denominator);
  const without = countOf(highlight.withoutAcceptedAgreement) ?? 0;
  const reasons = highlight.reasons.filter((reason) => reason === 'AgreementBelowThreshold');
  return (
    <li className="flex flex-col gap-2 rounded-card border border-border p-4">
      <h4 className="font-semibold">{name}</h4>
      <p className="tabular-nums">
        {rate === null
          ? t(($) => $.page.reports.highlights.rateNoValue)
          : t(($) => $.page.reports.highlights.rate, { value: rate })}
        {numerator !== null &&
          denominator !== null &&
          ` (${t(($) => $.page.reports.result.rateDetail, {
            numerator: formatCount(numerator),
            denominator: formatCount(denominator),
          })})`}
      </p>
      <p>
        {t(($) => $.page.reports.highlights.without, {
          count: without,
          value: formatCount(without),
        })}
      </p>
      {reasons.map((reason) => (
        <p
          className="inline-flex items-center gap-1 self-start rounded-full bg-status-incomplete-background px-2 py-0.5 text-note font-medium text-status-incomplete"
          key={reason}
        >
          <FileSignature aria-hidden="true" className="size-3.5" />
          {t(($) => $.page.reports.highlights.reasons.AgreementBelowThreshold)}
        </p>
      ))}
      {highlight.workers.length > 0 && (
        <ul
          aria-label={t(($) => $.page.reports.highlights.workers, { site: name })}
          className="flex flex-col gap-1 text-body-dense"
        >
          {highlight.workers.map((worker) => (
            <li className="flex flex-wrap justify-between gap-2" key={worker.employeeId}>
              <span>
                {worker.displayName ?? (
                  <span className="text-muted-foreground">
                    {t(($) => $.page.reports.highlights.noWorkerName)}
                  </span>
                )}
              </span>
              <span className="text-muted-foreground">
                {agreementWord(t, worker.agreementStatus)}
              </span>
            </li>
          ))}
        </ul>
      )}
    </li>
  );
}

/**
 * "Mostrando 100 de 240 filas" and "Cargar más filas" while the API has more (`nextCursor`). Once the last page the person asked for arrives the button
 * leaves, and the focus goes to the count, which then says every row is shown (09 §8.2). Only that read moves the focus, once: it is mounted again for
 * each choice (`key`), so a report of a single page that comes after another choice leaves the focus on the control that changed it (WCAG 3.2.2).
 */
function MoreRows({
  shown,
  rowCount,
  hasNextPage,
  loadingMore,
  moreFailed,
  onMore,
}: {
  shown: number;
  rowCount: number;
  hasNextPage: boolean;
  loadingMore: boolean;
  moreFailed: boolean;
  onMore: () => void;
}) {
  const { t } = useTranslation();
  const count = useRef<HTMLParagraphElement>(null);
  const asked = useRef(false);
  useEffect(() => {
    if (asked.current && !hasNextPage && !loadingMore) {
      asked.current = false;
      count.current?.focus();
    }
  }, [hasNextPage, loadingMore]);

  return (
    <div className="flex flex-col items-start gap-2">
      <p className="text-note text-muted-foreground tabular-nums" ref={count} tabIndex={-1}>
        {t(($) => $.page.reports.result.shown, {
          count: rowCount,
          shown: formatCount(shown),
          value: formatCount(rowCount),
        })}
      </p>
      {hasNextPage && (
        <Button
          aria-busy={loadingMore}
          disabled={loadingMore}
          onClick={() => {
            asked.current = true;
            onMore();
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.reports.result.more)}
        </Button>
      )}
      {moreFailed && <p role="alert">{t(($) => $.page.reports.result.moreFailed)}</p>}
    </div>
  );
}
