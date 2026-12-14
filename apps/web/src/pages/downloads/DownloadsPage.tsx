import {
  exportsList,
  getExportsListQueryKey,
  type ApiProblem,
  type ExportPage,
  type ExportSummary,
  type ExportView,
} from '@jornada/api-client';
import {
  Button,
  EmptyState,
  ErrorState,
  StatusBadge,
  controlClasses,
  formatLocalDate,
} from '@jornada/ui-web';
import { useInfiniteQuery, type InfiniteData } from '@tanstack/react-query';
import { Inbox, RefreshCw } from 'lucide-react';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useHoldsOverOthers, useSession } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import { CancelExport } from './CancelExport';
import { CopyButton } from './CopyButton';
import {
  EXPORTS_PAGE_SIZE,
  EXPORT_KINDS,
  EXPORT_STATUSES,
  REFRESH_MS,
  canCancel,
  dateTime,
  dayAndTime,
  exportPath,
  inProgress,
  isOwn,
  isReport,
  kindLabel,
  shownStatus,
  statusBadge,
  statusLabel,
} from './exports';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The filters of the list (07 `GET /exports?kind=&status=`): the exact names of the API, or none. */
export interface Filters {
  kind: string;
  status: string;
}

/** The id of the cancel button of an export, where the focus goes back when the person keeps it. */
const cancelButtonId = (exportId: string) => `cancelar-${exportId}`;

/** The heading of the message of a cancellation, where the focus goes once the API cancelled it. */
const CANCELLED_ID = 'exportacion-cancelada';

/**
 * The exports the person sees, a page at a time and the newest first (07: `GET /exports` with `cursor`, which belongs to the filters that made it: other
 * filters start again from the first page). While one of them waits or is generated, the pages are read again every REFRESH_MS while the page is in view.
 * The tab "Exportaciones" of the audit log (UX-076, part 29k) reads the same list with it.
 */
export function useExports(filters: Filters) {
  const params = {
    ...(filters.kind === '' ? {} : { kind: filters.kind }),
    ...(filters.status === '' ? {} : { status: filters.status }),
    limit: EXPORTS_PAGE_SIZE,
  };
  return useInfiniteQuery<
    ExportPage,
    ApiProblem,
    InfiniteData<ExportPage, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: [...getExportsListQueryKey(params), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      exportsList(pageParam === null ? params : { ...params, cursor: pageParam }, { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
    refetchInterval: (query) =>
      query.state.data?.pages.some((page) => page.items.some((item) => inProgress(item.status)))
        ? REFRESH_MS
        : false,
  });
}

/**
 * UX-113, "Centro de descargas" (09 §5.6, F-19; RF-REP-012 CA1, RF-AUT-005; BLK-F1-029 part 29j-2): the exports the person asked for, or all of the
 * tenant for its administrator (07 API-Exports: "Solicitante, ADM"), with who asked for each and when, its status, until when its files live, and its
 * folio to copy (a report has none: "Sin folio", BLK-F1-032 part 32i-2). Each one opens its page, where its files are downloaded; its requester cancels
 * it here while it waits in the queue. The API decides who sees what: the page shows what it answers.
 */
export function DownloadsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const { userId } = useSession();
  const exportsForAuthority = useHoldsOverOthers('Export.Authority');
  const [filters, setFilters] = useState<Filters>({ kind: '', status: '' });
  const [cancelling, setCancelling] = useState<ExportSummary | null>(null);
  const [cancelled, setCancelled] = useState<ExportView | null>(null);
  const cancelledRef = useRef<HTMLParagraphElement>(null);
  useEffect(() => {
    if (cancelled !== null) {
      cancelledRef.current?.focus();
    }
  }, [cancelled]);

  const list = useExports(filters);
  const items = list.data?.pages.flatMap((page) => page.items) ?? [];
  const filtered = filters.kind !== '' || filters.status !== '';
  const keep = (exportId: string) => {
    setCancelling(null);
    // 09 §8.2: back to the button that opened the question, if it is still there.
    requestAnimationFrame(() => {
      document.getElementById(cancelButtonId(exportId))?.focus();
    });
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.downloads.title)}
        </h1>
        <Button
          aria-busy={list.isRefetching}
          disabled={list.isPending || list.isRefetching}
          onClick={() => void list.refetch()}
          type="button"
          variant="outline"
        >
          <RefreshCw aria-hidden="true" />
          {t(($) => $.page.downloads.refresh)}
        </Button>
      </div>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.downloads.intro)}</p>
      <FiltersBar
        filters={filters}
        onChange={(next) => {
          setCancelling(null);
          setFilters(next);
        }}
      />
      {cancelled !== null && (
        <p
          className="rounded-card border border-border p-4"
          id={CANCELLED_ID}
          ref={cancelledRef}
          role="status"
          tabIndex={-1}
        >
          {cancelledText(t, cancelled.summary)}
        </p>
      )}
      {cancelling !== null && (
        <CancelExport
          key={cancelling.exportId}
          onCancelled={(view) => {
            setCancelling(null);
            setCancelled(view);
          }}
          onKeep={() => {
            keep(cancelling.exportId);
          }}
          summary={cancelling}
        />
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && items.length === 0 && (
        <EmptyState
          action={
            !filtered && exportsForAuthority ? (
              <Button asChild variant="outline">
                <Link to="/autoridad">{t(($) => $.page.downloads.empty.action)}</Link>
              </Button>
            ) : undefined
          }
          body={
            filtered
              ? t(($) => $.page.downloads.empty.filteredBody)
              : t(($) => $.page.downloads.empty.body)
          }
          icon={Inbox}
          title={
            filtered
              ? t(($) => $.page.downloads.empty.filteredTitle)
              : t(($) => $.page.downloads.empty.title)
          }
        />
      )}
      {list.isSuccess && items.length > 0 && (
        <>
          <ExportsTable
            items={items}
            onCancel={(summary) => {
              setCancelled(null);
              setCancelling(summary);
            }}
            userId={userId}
          />
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.downloads.zone)}{' '}
            {items.some((item) => inProgress(item.status)) &&
              t(($) => $.page.downloads.autoRefresh)}
          </p>
        </>
      )}
      {list.hasNextPage && (
        <div>
          <Button
            aria-busy={list.isFetchingNextPage}
            disabled={list.isFetchingNextPage}
            onClick={() => void list.fetchNextPage()}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.downloads.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}

/**
 * The kind and the status to filter by, with the exact names of the API (07 `GET /exports?kind=&status=`); also the filters of the tab "Exportaciones"
 * of the audit log (UX-076, part 29k), over the same list.
 */
export function FiltersBar({
  filters,
  onChange,
}: {
  filters: Filters;
  onChange: (filters: Filters) => void;
}) {
  const { t } = useTranslation();
  const kindId = useId();
  const statusId = useId();
  return (
    <fieldset className="flex flex-wrap gap-4">
      <legend className="sr-only">{t(($) => $.page.downloads.filters.label)}</legend>
      <div className="flex flex-col gap-1">
        <label className="text-label font-medium" htmlFor={kindId}>
          {t(($) => $.page.downloads.filters.kind)}
        </label>
        <select
          className={controlClasses}
          id={kindId}
          onChange={(event) => {
            onChange({ ...filters, kind: event.target.value });
          }}
          value={filters.kind}
        >
          <option value="">{t(($) => $.page.downloads.filters.all)}</option>
          {EXPORT_KINDS.map((kind) => (
            <option key={kind} value={kind}>
              {kindLabel(t, kind)}
            </option>
          ))}
        </select>
      </div>
      <div className="flex flex-col gap-1">
        <label className="text-label font-medium" htmlFor={statusId}>
          {t(($) => $.page.downloads.filters.status)}
        </label>
        <select
          className={controlClasses}
          id={statusId}
          onChange={(event) => {
            onChange({ ...filters, status: event.target.value });
          }}
          value={filters.status}
        >
          <option value="">{t(($) => $.page.downloads.filters.all)}</option>
          {EXPORT_STATUSES.map((status) => (
            <option key={status} value={status}>
              {statusLabel(t, status)}
            </option>
          ))}
        </select>
      </div>
    </fieldset>
  );
}

/**
 * The exports in a plain table: few rows a page, each of several lines (the kind and its period, who and when, the status and until when, the folio),
 * which the fixed rows of the virtualized `DataTable` would cut. Its columns have headers (09 §8.2), and the status is an icon and a word (09 §2.4).
 */
function ExportsTable({
  items,
  userId,
  onCancel,
}: {
  items: readonly ExportSummary[];
  userId: string;
  onCancel: (summary: ExportSummary) => void;
}) {
  const { t } = useTranslation();
  return (
    <div className="overflow-auto rounded-card border border-border">
      <table className="w-full border-collapse text-body-dense">
        <caption className="sr-only">{t(($) => $.page.downloads.list.caption)}</caption>
        <thead className="bg-muted">
          <tr>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.downloads.list.export)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.downloads.list.requestedBy)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.downloads.list.status)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.downloads.list.folio)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              <span className="sr-only">{t(($) => $.page.downloads.list.actions)}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {items.map((item) => (
            <ExportRow item={item} key={item.exportId} onCancel={onCancel} userId={userId} />
          ))}
        </tbody>
      </table>
    </div>
  );
}

function ExportRow({
  item,
  userId,
  onCancel,
}: {
  item: ExportSummary;
  userId: string;
  onCancel: (summary: ExportSummary) => void;
}) {
  const { t } = useTranslation();
  const when = dayAndTime(item.requestedAt);
  const status = shownStatus(item);
  const badge = statusBadge(status);
  return (
    <tr className="border-t border-border align-top">
      <th className="px-3 py-2 text-left font-normal" scope="row">
        <span className="flex flex-col gap-1">
          <span className="font-medium">{exportName(t, item)}</span>
          {item.from !== null && item.to !== null && (
            <span className="text-muted-foreground">
              {t(($) => $.page.downloads.list.period, {
                from: formatLocalDate(item.from),
                to: formatLocalDate(item.to),
              })}
            </span>
          )}
        </span>
      </th>
      <td className="px-3 py-2">
        <span className="flex flex-col gap-1">
          <span>{requesterName(t, item, userId)}</span>
          <span className="text-muted-foreground tabular-nums">
            {dateTime(t, item.requestedAt)}
          </span>
        </span>
      </td>
      <td className="px-3 py-2">
        <span className="flex flex-col items-start gap-1">
          {badge === null ? (
            <span>{status}</span>
          ) : (
            <StatusBadge label={badge.label} size="sm" status={badge.status} />
          )}
          {item.filesAvailable && (
            <span className="text-muted-foreground tabular-nums">
              {t(($) => $.page.downloads.list.availableUntil, dayAndTime(item.expiresAt))}
            </span>
          )}
        </span>
      </td>
      <td className="px-3 py-2">
        <span className="flex flex-col items-start gap-1">
          {isReport(item) ? (
            <span className="text-muted-foreground">{t(($) => $.page.downloads.list.noFolio)}</span>
          ) : (
            <>
              <span className="font-mono text-note break-all">{item.exportId}</span>
              <CopyButton
                label={t(($) => $.page.downloads.list.copyFolio, when)}
                value={item.exportId}
              />
            </>
          )}
          {item.manifestSha256 !== null && (
            <>
              <span className="text-note text-muted-foreground">
                {t(($) => $.page.downloads.list.packageHash)}
              </span>
              <span className="font-mono text-note break-all">{item.manifestSha256}</span>
              <CopyButton
                label={t(($) => $.page.downloads.list.copyHash, when)}
                value={item.manifestSha256}
              />
            </>
          )}
        </span>
      </td>
      <td className="px-3 py-2">
        <span className="flex flex-col items-start gap-2">
          <Link
            aria-label={t(($) => $.page.downloads.list.detailsLabel, when)}
            className="text-primary underline underline-offset-4"
            to={exportPath(item.exportId)}
          >
            {t(($) => $.page.downloads.list.details)}
          </Link>
          {canCancel(item, userId) && (
            <Button
              aria-label={t(($) => $.page.downloads.list.cancelLabel, when)}
              className="min-h-9 px-3"
              id={cancelButtonId(item.exportId)}
              onClick={() => {
                onCancel(item);
              }}
              type="button"
              variant="outline"
            >
              {t(($) => $.page.downloads.list.cancel)}
            </Button>
          )}
        </span>
      </td>
    </tr>
  );
}

/** The name of an export in the list: its kind, and the report it holds when it is a report (UX-113: "nombre"). */
export function exportName(t: Translate, item: Pick<ExportSummary, 'kind' | 'reportCode'>) {
  const kind = kindLabel(t, item.kind);
  return item.reportCode === null
    ? kind
    : t(($) => $.page.downloads.list.report, { kind, code: item.reportCode });
}

/** What the page says once an export was cancelled: its folio, but for a report, which has none (part 32i-2). */
export function cancelledText(
  t: Translate,
  summary: Pick<ExportSummary, 'kind' | 'requestedAt' | 'exportId'>,
): string {
  const when = dayAndTime(summary.requestedAt);
  return isReport(summary)
    ? t(($) => $.page.downloads.cancel.doneReport, when)
    : t(($) => $.page.downloads.cancel.done, { ...when, folio: summary.exportId });
}

/** Who asked for an export: "Tú" for the person of the session, their name for anybody else, and a note when they left the tenant. */
export function requesterName(
  t: Translate,
  item: Pick<ExportSummary, 'requestedBy'>,
  userId: string,
): string {
  if (isOwn(item, userId)) {
    return t(($) => $.page.downloads.list.self);
  }

  return item.requestedBy.displayName ?? t(($) => $.page.downloads.list.unknownRequester);
}
