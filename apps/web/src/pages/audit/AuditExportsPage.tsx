import { useAuditEntriesList, useExportsGet, type ExportSummary } from '@jornada/api-client';
import { Button, EmptyState, ErrorState, StatusBadge, formatLocalDate } from '@jornada/ui-web';
import { ChevronDown, ChevronRight, Inbox } from 'lucide-react';
import { Fragment, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useSession } from '../../app/session';
import {
  FiltersBar,
  exportName,
  requesterName,
  useExports,
  type Filters,
} from '../downloads/DownloadsPage';
import { dateTime, dayAndTime, exportPath, shownStatus, statusBadge } from '../downloads/exports';
import { LoadingRows } from '../schedules/SchedulesPage';
import { ActorCell, AuditLogLayout, CsvButton } from './AuditLogPage';
import {
  AUDIT_PAGE_SIZE,
  AUDIT_PATH,
  EXPORT_ENTITY,
  actionLabel,
  csvName,
  exportsCsv,
  reasonLabel,
  scopeFile,
} from './auditLog';

/**
 * The tab "Exportaciones" of UX-076 (RF-AUT-005: "quién exportó qué y por qué"): the exports the API shows to the person (07 `GET /exports`, "Solicitante,
 * ADM": their own, and all of the tenant to its administrator), with who asked for each and when, its reason, its status and its folio, filtered by kind
 * and status and "Cargar más" over the cursor of the API. Each row opens what it covers and its actions in the log (who asked for it, generated links,
 * downloaded or cancelled it). Whoever reads the whole log finds the actions on every export of the tenant in "Acciones", which this tab links to.
 */
export function AuditExportsPage() {
  const { t } = useTranslation();
  const { userId } = useSession();
  const [filters, setFilters] = useState<Filters>({ kind: '', status: '' });
  const list = useExports(filters);
  const items = list.data?.pages.flatMap((page) => page.items) ?? [];
  const filtered = filters.kind !== '' || filters.status !== '';
  return (
    <AuditLogLayout>
      <p className="max-w-prose">{t(($) => $.page.auditLog.exports.intro)}</p>
      <p className="max-w-prose">
        {t(($) => $.page.auditLog.exports.allActions)}{' '}
        <Link
          className="text-primary underline underline-offset-4"
          state={{ entityType: EXPORT_ENTITY }}
          to={AUDIT_PATH}
        >
          {t(($) => $.page.auditLog.exports.allActionsLink)}
        </Link>
      </p>
      <FiltersBar filters={filters} onChange={setFilters} />
      {list.isPending && <LoadingRows />}
      {list.isError &&
        (list.error.isNetworkError ? (
          <ErrorState
            body={t(($) => $.page.auditLog.exports.offlineBody)}
            onRetry={() => void list.refetch()}
            title={t(($) => $.page.auditLog.failure.offlineTitle)}
          />
        ) : (
          <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
        ))}
      {list.isSuccess && items.length === 0 && (
        <EmptyState
          body={
            filtered
              ? t(($) => $.page.auditLog.exports.empty.filteredBody)
              : t(($) => $.page.auditLog.exports.empty.body)
          }
          icon={Inbox}
          title={
            filtered
              ? t(($) => $.page.auditLog.exports.empty.filteredTitle)
              : t(($) => $.page.auditLog.exports.empty.title)
          }
        />
      )}
      {list.isSuccess && items.length > 0 && (
        <>
          <div className="flex flex-wrap items-start justify-between gap-4">
            <p aria-live="polite" className="text-body" role="status">
              {t(($) => $.page.auditLog.exports.loaded, { count: items.length })}{' '}
              {list.hasNextPage && t(($) => $.page.auditLog.list.moreAvailable)}
            </p>
            <CsvButton
              done={(count) => t(($) => $.page.auditLog.exports.csvDone, { count })}
              help={t(($) => $.page.auditLog.exports.csvHelp)}
              helpMore={list.hasNextPage ? t(($) => $.page.auditLog.exports.csvHelpMore) : null}
              make={() => exportsCsv(t, items)}
              name={() => csvName('exportaciones')}
              rows={items.length}
            />
          </div>
          <ExportsTable items={items} userId={userId} />
          <p className="text-note text-muted-foreground">{t(($) => $.page.auditLog.zone)}</p>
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
            {t(($) => $.page.auditLog.list.more)}
          </Button>
        </div>
      )}
    </AuditLogLayout>
  );
}

/** The id of the detail of an export, which its button controls. */
const detailsId = (exportId: string) => `bitacora-exportacion-${exportId}`;

function ExportsTable({ items, userId }: { items: readonly ExportSummary[]; userId: string }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState<ReadonlySet<string>>(new Set());
  const toggle = (exportId: string) => {
    setOpen((current) => {
      const next = new Set(current);
      if (!next.delete(exportId)) {
        next.add(exportId);
      }

      return next;
    });
  };

  return (
    <div className="overflow-auto rounded-card border border-border">
      <table className="w-full border-collapse text-body-dense">
        <caption className="sr-only">{t(($) => $.page.auditLog.exports.caption)}</caption>
        <thead className="bg-muted">
          <tr>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              <span className="sr-only">{t(($) => $.page.auditLog.list.details)}</span>
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.downloads.list.export)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.downloads.list.requestedBy)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.auditLog.exports.reason)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.downloads.list.status)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.downloads.list.folio)}
            </th>
          </tr>
        </thead>
        <tbody>
          {items.map((item) => {
            const expanded = open.has(item.exportId);
            return (
              <Fragment key={item.exportId}>
                <ExportRow
                  expanded={expanded}
                  item={item}
                  onToggle={() => {
                    toggle(item.exportId);
                  }}
                  userId={userId}
                />
                {expanded && (
                  <tr className="border-t border-border bg-muted/40" id={detailsId(item.exportId)}>
                    <td className="px-3 py-3" colSpan={6}>
                      <ExportAuditDetails exportId={item.exportId} />
                    </td>
                  </tr>
                )}
              </Fragment>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function ExportRow({
  item,
  userId,
  expanded,
  onToggle,
}: {
  item: ExportSummary;
  userId: string;
  expanded: boolean;
  onToggle: () => void;
}) {
  const { t } = useTranslation();
  const status = shownStatus(item);
  const badge = statusBadge(status);
  const Icon = expanded ? ChevronDown : ChevronRight;
  return (
    <tr className="border-t border-border align-top">
      <td className="px-1 py-1">
        <Button
          aria-controls={expanded ? detailsId(item.exportId) : undefined}
          aria-expanded={expanded}
          aria-label={t(($) => $.page.auditLog.exports.expand, dayAndTime(item.requestedAt))}
          className="min-h-9 px-2"
          onClick={onToggle}
          type="button"
          variant="ghost"
        >
          <Icon aria-hidden="true" />
        </Button>
      </td>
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
        {item.reasonCode === null ? (
          <span className="text-muted-foreground">{t(($) => $.page.auditLog.list.noReason)}</span>
        ) : (
          reasonLabel(t, item.reasonCode)
        )}
      </td>
      <td className="px-3 py-2">
        {badge === null ? (
          <span>{status}</span>
        ) : (
          <StatusBadge label={badge.label} size="sm" status={badge.status} />
        )}
      </td>
      <td className="px-3 py-2">
        <span className="font-mono text-note break-all">{item.exportId}</span>
      </td>
    </tr>
  );
}

/**
 * What an export covers (07 `GET /exports/{exportId}`: its reference, the sensitive data it includes, when it was generated) and its actions in the log
 * (07 `GET /audit-entries?entityType=ExportJob&entityId=`): who asked for it, generated a link or downloaded a file, and when. A 404 of the log says
 * that none of them is within reach (a scope narrower than the tenant reaches only the entries of its workers).
 */
function ExportAuditDetails({ exportId }: { exportId: string }) {
  const { t } = useTranslation();
  const view = useExportsGet(encodeURIComponent(exportId));
  const actions = useAuditEntriesList({
    entityType: EXPORT_ENTITY,
    entityId: exportId,
    limit: AUDIT_PAGE_SIZE,
  });
  const authority = view.data?.authority ?? null;
  const sensitive =
    authority === null
      ? []
      : [
          ...(authority.includeSensitive.coordinates
            ? [t(($) => $.page.downloads.detail.coordinates)]
            : []),
          ...(authority.includeSensitive.selfies
            ? [t(($) => $.page.downloads.detail.selfies)]
            : []),
        ];
  return (
    <div className="flex flex-col gap-4">
      {view.isPending && <LoadingRows />}
      {view.isError && (
        <ErrorState onRetry={() => void view.refetch()} supportCode={view.error.supportCode} />
      )}
      {view.isSuccess && (
        <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[max-content_1fr]">
          {authority !== null && (
            <>
              <dt className="font-medium">{t(($) => $.page.auditLog.exports.details.reference)}</dt>
              <dd className="break-all">{authority.reference}</dd>
              <dt className="font-medium">{t(($) => $.page.auditLog.exports.details.sensitive)}</dt>
              <dd>
                {sensitive.length === 0
                  ? t(($) => $.page.auditLog.exports.details.noSensitive)
                  : sensitive.join(', ')}
              </dd>
            </>
          )}
          {view.data.completedAt !== null && (
            <>
              <dt className="font-medium">
                {t(($) => $.page.auditLog.exports.details.completedAt)}
              </dt>
              <dd className="tabular-nums">{dateTime(t, view.data.completedAt)}</dd>
            </>
          )}
        </dl>
      )}
      <section className="flex flex-col gap-2">
        <h3 className="font-semibold">{t(($) => $.page.auditLog.exports.details.actions)}</h3>
        {actions.isPending && <LoadingRows />}
        {actions.isError &&
          (actions.error.status === 404 ? (
            <p>{t(($) => $.page.auditLog.exports.details.noActions)}</p>
          ) : (
            <ErrorState
              onRetry={() => void actions.refetch()}
              supportCode={actions.error.supportCode}
            />
          ))}
        {actions.isSuccess && actions.data.items.length === 0 && (
          <p>{t(($) => $.page.auditLog.exports.details.noActions)}</p>
        )}
        {actions.isSuccess && actions.data.nextCursor !== null && (
          // Newest first: what a full page leaves out are the oldest actions, the request among them (RF-AUT-005, PRV-035).
          <p>
            {t(($) => $.page.auditLog.exports.details.more, { limit: AUDIT_PAGE_SIZE })}{' '}
            <Link
              className="text-primary underline underline-offset-4"
              state={{ entityType: EXPORT_ENTITY, entityId: exportId }}
              to={AUDIT_PATH}
            >
              {t(($) => $.page.auditLog.exports.details.moreLink)}
            </Link>
          </p>
        )}
        {actions.isSuccess && actions.data.items.length > 0 && (
          <div className="overflow-auto rounded-field border border-border bg-background">
            <table className="w-full border-collapse text-body-dense">
              <caption className="sr-only">
                {t(($) => $.page.auditLog.exports.details.actionsCaption)}
              </caption>
              <thead>
                <tr>
                  <th className="px-3 py-2 text-left font-semibold" scope="col">
                    {t(($) => $.page.auditLog.list.when)}
                  </th>
                  <th className="px-3 py-2 text-left font-semibold" scope="col">
                    {t(($) => $.page.auditLog.list.actor)}
                  </th>
                  <th className="px-3 py-2 text-left font-semibold" scope="col">
                    {t(($) => $.page.auditLog.list.action)}
                  </th>
                  <th className="px-3 py-2 text-left font-semibold" scope="col">
                    {t(($) => $.page.auditLog.exports.details.file)}
                  </th>
                </tr>
              </thead>
              <tbody>
                {actions.data.items.map((entry) => (
                  <tr className="border-t border-border align-top" key={String(entry.seq)}>
                    <th className="px-3 py-2 text-left font-normal tabular-nums" scope="row">
                      {dateTime(t, entry.occurredAt)}
                    </th>
                    <td className="px-3 py-2">
                      <ActorCell actor={entry.actor} />
                    </td>
                    <td className="px-3 py-2">{actionLabel(t, entry.action)}</td>
                    <td className="px-3 py-2 break-all">
                      {scopeFile(entry.scope) ?? t(($) => $.page.auditLog.exports.details.noFile)}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
      <div>
        <Link className="text-primary underline underline-offset-4" to={exportPath(exportId)}>
          {t(($) => $.page.auditLog.exports.details.downloads)}
        </Link>
      </div>
    </div>
  );
}
