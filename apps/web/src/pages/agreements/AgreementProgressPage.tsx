import {
  agreementsAcceptanceProgress,
  getAgreementsAcceptanceProgressQueryKey,
  type AgreementActView,
  type AgreementProgress,
  type AgreementProgressItem,
  type AgreementVersionSummary,
  type AgreementsAcceptanceProgressParams,
  type ApiProblem,
} from '@jornada/api-client';
import { LOCALE, formatDate, formatTime } from '@jornada/i18n';
import {
  Button,
  DataTable,
  EmptyState,
  ErrorState,
  FormField,
  StatusBadge,
  controlClasses,
} from '@jornada/ui-web';
import type { StatusName } from '@jornada/tokens';
import { keepPreviousData, useInfiniteQuery, type InfiniteData } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { keyFromSelector, type SelectorKey } from 'i18next';
import { Users } from 'lucide-react';
import { useId, useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { useEmployer } from '../employers/employer';
import { LoadingRows } from '../schedules/SchedulesPage';
import { PAGE_SIZE, pageParams } from '../schedules/paging';
import { MANAGE_PERMISSION, REFERENCE_ZONE, agreementPath } from './agreement';
import {
  PROGRESS_STATUSES,
  RECORD_PERMISSION,
  acceptedShare,
  isHrChannel,
  isProgressStatus,
  registrableOf,
  type ProgressStatus,
} from './progress';
import { RecordAcceptance, whoOf } from './RecordAcceptance';

/** The filter of the list: one standing, or all of them. */
type Filter = ProgressStatus | 'all';

/** The badge of each standing: icon and text, never color alone (09 §2.4). "Sin convenio aceptado" is the word of 09 §2.5. */
const STATUS_BADGES: Record<ProgressStatus, { status: StatusName; label: SelectorKey }> = {
  WithoutAgreement: {
    status: 'incomplete',
    label: keyFromSelector(($) => $.agreement.status.missing),
  },
  Accepted: {
    status: 'valid',
    label: keyFromSelector(($) => $.page.agreements.progress.statuses.Accepted),
  },
  PendingReacceptance: {
    status: 'incomplete',
    label: keyFromSelector(($) => $.page.agreements.progress.statuses.PendingReacceptance),
  },
  Declined: {
    status: 'danger',
    label: keyFromSelector(($) => $.page.agreements.progress.statuses.Declined),
  },
};

/** The counters of the totals, in the order of RN-168, with the field of `totals` each one reads. */
const COUNTERS = [
  { field: 'workers', label: keyFromSelector(($) => $.page.agreements.progress.summary.workers) },
  {
    field: 'accepted',
    label: keyFromSelector(($) => $.page.agreements.progress.summary.accepted),
  },
  {
    field: 'withoutAgreement',
    label: keyFromSelector(($) => $.page.agreements.progress.summary.withoutAgreement),
  },
  {
    field: 'pendingReacceptance',
    label: keyFromSelector(($) => $.page.agreements.progress.summary.pendingReacceptance),
  },
  {
    field: 'declined',
    label: keyFromSelector(($) => $.page.agreements.progress.summary.declined),
  },
] as const;

const percentFormat = new Intl.NumberFormat(LOCALE, { style: 'percent', maximumFractionDigits: 0 });

/**
 * The progress of an agreement, a page at a time and with the standing chosen (07: GET /agreements/{id}/acceptance-progress with `status`, `limit` and
 * `cursor`). Changing the filter keeps the pages read until the new ones arrive, so the totals (which never depend on the filter) stay on screen while
 * the list says it is being read. Its key starts with the key of the progress, so a registration, which invalidates that key, reads it again.
 */
function useProgress(agreementId: string, filter: Filter) {
  const params: AgreementsAcceptanceProgressParams = filter === 'all' ? {} : { status: filter };
  return useInfiniteQuery<
    AgreementProgress,
    ApiProblem,
    InfiniteData<AgreementProgress, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: [
      ...getAgreementsAcceptanceProgressQueryKey(agreementId, { ...params, limit: PAGE_SIZE }),
      'pages',
    ],
    queryFn: ({ pageParam, signal }) =>
      agreementsAcceptanceProgress(agreementId, pageParams(params, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
    placeholderData: keepPreviousData,
  });
}

type ProgressQuery = ReturnType<typeof useProgress>;

/** The standing of a worker in words; one this web does not know yet is shown as the API names it. */
function StandingBadge({ status }: { status: string }) {
  if (!isProgressStatus(status)) {
    return <span>{status}</span>;
  }

  const badge = STATUS_BADGES[status];
  return <StatusBadge label={badge.label} size="sm" status={badge.status} />;
}

/** A worker of the pages read as the table shows them, with the way to register their acceptance when it applies (it travels in the row). */
interface Row {
  item: AgreementProgressItem;
  onRecord: (() => void) | null;
  updating: boolean;
}

/** The frame of the page: its title, the way back to the agreement for whoever edits it, and what goes under them. */
function Frame({ agreementId, children }: { agreementId: string; children: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  const canEdit = useHoldsOverOthers(MANAGE_PERMISSION);
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <header className="flex flex-col gap-2">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.agreements.progress.title)}
        </h1>
        {canEdit && (
          <div>
            <Link
              className="text-primary underline underline-offset-4"
              to={agreementPath(agreementId)}
            >
              {t(($) => $.page.agreements.progress.back)}
            </Link>
          </div>
        )}
      </header>
      {children}
    </section>
  );
}

/**
 * UX-097, "Avance" (RF-ADM-013 CA1, RN-168, RN-189; BLK-F1-020 part 20i-2): the workers with a labour relation in force today at the employer of the
 * agreement and within reach of the person, the share that accepted it and how many are in each standing, and the list by employee number with the
 * standing of each one, the version they accepted and the one they have pending, filtered by one standing and read a page at a time. Whoever may
 * register an acceptance on paper, CCT or regulation (`Agreement.RecordAcceptance`) does it from the row of a worker whose pending version is the one in
 * force.
 *
 * SUPUESTO: the route asks only for `Agreement.View`, the permission of its endpoint (HR and the auditor in their scope, the administrator), and the
 * way back to the editor appears only with `Agreement.Manage`. The links to it are in the list and the editor of 20i-1, which keep `Agreement.Manage`:
 * the agreements are listed only with it (07: GET /agreements, "ADM"), so the entry of the settings keeps it too, and HR opens the progress by its link.
 */
export function AgreementProgressPage() {
  const { t } = useTranslation();
  const { agreementId = '' } = useParams();
  const [filter, setFilter] = useState<Filter>('all');
  const progress = useProgress(agreementId, filter);
  // The newest page read says the version in force and the totals now; the totals never depend on the filter.
  const latest = progress.data?.pages.at(-1);

  if (latest === undefined) {
    return (
      <Frame agreementId={agreementId}>
        {progress.isError ? (
          progress.error.status === 404 ? (
            <p className="rounded-card border border-border p-4" role="alert">
              {t(($) => $.page.agreements.editor.notFound)}
            </p>
          ) : (
            <ErrorState
              onRetry={() => void progress.refetch()}
              supportCode={progress.error.supportCode}
            />
          )
        ) : (
          <LoadingRows />
        )}
      </Frame>
    );
  }

  return (
    <Frame agreementId={agreementId}>
      <Progress
        agreementId={agreementId}
        filter={filter}
        latest={latest}
        onFilter={setFilter}
        query={progress}
      />
    </Frame>
  );
}

/** The progress once a page arrived: the employer, the version in force, the totals, the registration open, the filter and the list. */
function Progress({
  agreementId,
  latest,
  filter,
  onFilter,
  query,
}: {
  agreementId: string;
  latest: AgreementProgress;
  filter: Filter;
  onFilter: (filter: Filter) => void;
  query: ProgressQuery;
}) {
  const { t } = useTranslation();
  const filtersId = useId();
  const canRecord = useHoldsOverOthers(RECORD_PERMISSION);
  // The registration open: a worker and the version in force when it was opened, which is the one it sends and the one its confirmation names. A
  // version published meanwhile does not change it under the person: the API refuses it (409), and the progress is read again.
  const [recording, setRecording] = useState<{
    item: AgreementProgressItem;
    version: AgreementVersionSummary;
  } | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const inForce = latest.versionInForce;

  const rows: Row[] = (query.data?.pages ?? []).flatMap((page) =>
    page.items.map((item) => {
      const registrable = registrableOf(item, inForce);
      return {
        item,
        updating: registrable === 'updating',
        onRecord:
          canRecord && registrable === 'record' && inForce !== null
            ? () => {
                setNotice(null);
                setRecording({ item, version: inForce });
              }
            : null,
      };
    }),
  );

  // The columns change only with the language and the permission: the way to register travels in the rows.
  const columns = useMemo<ColumnDef<Row>[]>(() => {
    const versionCell = (value: number | string | null) =>
      value === null ? (
        <span className="text-muted-foreground">
          {t(($) => $.page.agreements.progress.list.none)}
        </span>
      ) : (
        <span className="tabular-nums">{String(value)}</span>
      );
    const shown: ColumnDef<Row>[] = [
      {
        header: t(($) => $.page.agreements.progress.list.number),
        id: 'number',
        cell: ({ row }) => <span className="font-mono">{row.original.item.employeeNumber}</span>,
      },
      {
        header: t(($) => $.page.agreements.progress.list.name),
        id: 'name',
        cell: ({ row }) =>
          row.original.item.displayName ?? (
            <span className="text-muted-foreground">
              {t(($) => $.page.agreements.progress.list.unnamed)}
            </span>
          ),
      },
      {
        header: t(($) => $.page.agreements.progress.list.status),
        id: 'status',
        cell: ({ row }) => <StandingBadge status={row.original.item.status} />,
      },
      {
        header: t(($) => $.page.agreements.progress.list.accepted),
        id: 'accepted',
        cell: ({ row }) => versionCell(row.original.item.acceptedVersionNumber),
      },
      {
        header: t(($) => $.page.agreements.progress.list.pending),
        id: 'pending',
        cell: ({ row }) => versionCell(row.original.item.pendingVersionNumber),
      },
    ];
    if (!canRecord) {
      return shown;
    }

    return [
      ...shown,
      {
        header: () => (
          <span className="sr-only">{t(($) => $.page.agreements.progress.list.actions)}</span>
        ),
        id: 'actions',
        cell: ({ row }) => {
          const { item, onRecord, updating } = row.original;
          if (onRecord !== null) {
            return (
              <Button
                aria-label={t(($) => $.page.agreements.progress.list.recordFor, {
                  name: whoOf(t, item),
                })}
                onClick={onRecord}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.agreements.progress.list.record)}
              </Button>
            );
          }

          return updating ? (
            <span className="text-note text-muted-foreground">
              {t(($) => $.page.agreements.progress.list.updating)}
            </span>
          ) : null;
        },
      },
    ];
  }, [t, canRecord]);

  // A registration answers after its panel may have given way to another person's (its callbacks run unmounted): it closes only its own panel,
  // so what is being written for someone else stays, and the notice names who was registered.
  const recorded = (act: AgreementActView, item: AgreementProgressItem) => {
    const channel = act.channel;
    setRecording((open) => (open?.item.employeeId === item.employeeId ? null : open));
    setNotice(
      t(($) => $.page.agreements.record.done, {
        who: whoOf(t, item),
        number: String(act.versionNumber),
        channel: isHrChannel(channel)
          ? t(($) => $.page.agreements.record.channels[channel])
          : channel,
        date: formatDate(act.recordedAt, REFERENCE_ZONE),
        time: formatTime(act.recordedAt, REFERENCE_ZONE),
      }),
    );
  };

  return (
    <>
      <EmployerLine employerId={latest.employerId} />
      <VersionInForce version={inForce} />
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.agreements.progress.intro)}
      </p>
      <Summary progress={latest} />
      {notice !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {notice}
        </p>
      )}
      {recording !== null && (
        <RecordAcceptance
          agreementId={agreementId}
          item={recording.item}
          key={`${recording.item.employeeId}:${recording.version.id}`}
          onCancel={() => {
            setRecording(null);
          }}
          onDone={(act) => {
            recorded(act, recording.item);
          }}
          version={recording.version}
        />
      )}
      <div aria-labelledby={filtersId} className="flex flex-col gap-2" role="search">
        <h2 className="sr-only" id={filtersId}>
          {t(($) => $.page.agreements.progress.filters.label)}
        </h2>
        <div className="grid gap-4 sm:grid-cols-3">
          <FormField id="avance-estado" label={t(($) => $.page.agreements.progress.filters.status)}>
            {(control) => (
              <select
                className={controlClasses}
                onChange={(event) => {
                  const value = event.target.value;
                  onFilter(isProgressStatus(value) ? value : 'all');
                }}
                value={filter}
                {...control}
              >
                <option value="all">{t(($) => $.page.agreements.progress.filters.all)}</option>
                {PROGRESS_STATUSES.map((status) => (
                  <option key={status} value={status}>
                    {t(STATUS_BADGES[status].label)}
                  </option>
                ))}
              </select>
            )}
          </FormField>
        </div>
      </div>
      <List columns={columns} filter={filter} query={query} rows={rows} />
    </>
  );
}

/** The employer of the agreement by its legal name (07: GET /employers/{id}, `Organization.View`, which HR, the auditor and the administrator hold). */
function EmployerLine({ employerId }: { employerId: string }) {
  const { t } = useTranslation();
  const employer = useEmployer(employerId);
  return (
    <p>
      {t(($) => $.page.agreements.editor.employer, {
        name: employer.data?.legalName ?? t(($) => $.page.agreements.editor.employerUnknown),
      })}
    </p>
  );
}

/** The version in force with its number, its date (in the time of Mexico City) and its full SHA-256, or that there is none to accept. */
function VersionInForce({ version }: { version: AgreementVersionSummary | null }) {
  const { t } = useTranslation();
  if (version === null) {
    return (
      <p className="text-muted-foreground">{t(($) => $.page.agreements.progress.noVersion)}</p>
    );
  }

  return (
    <div className="flex flex-col gap-2">
      <p>
        {t(($) => $.page.agreements.editor.inForce, {
          number: String(version.versionNumber),
          date: formatDate(version.publishedAt, REFERENCE_ZONE),
        })}
      </p>
      <dl className="grid gap-x-6 gap-y-1 sm:grid-cols-[auto_minmax(0,1fr)]">
        <dt className="font-medium">{t(($) => $.page.agreements.progress.sha)}</dt>
        <dd>
          <code className="break-all">{version.contentSha256}</code>
        </dd>
      </dl>
    </div>
  );
}

/**
 * The totals of the progress (UX-097, "% aceptado"): the share of the workers within reach that have nothing pending, and how many are in each
 * standing, in numbers and in words. They count every worker within reach, whatever the filter of the list.
 */
function Summary({ progress }: { progress: AgreementProgress }) {
  const { t } = useTranslation();
  const headingId = useId();
  const share = acceptedShare(progress.totals);
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId}>
        {t(($) => $.page.agreements.progress.summary.heading)}
      </h2>
      {share === null ? (
        <EmptyState icon={Users} title={t(($) => $.page.agreements.progress.summary.nobody)} />
      ) : (
        <>
          <p className="text-heading font-semibold tabular-nums">
            {t(($) => $.page.agreements.progress.summary.share, {
              percent: percentFormat.format(share),
            })}
          </p>
          <p className="tabular-nums">
            {t(($) => $.page.agreements.progress.summary.shareDetail, {
              accepted: String(progress.totals.accepted),
              workers: String(progress.totals.workers),
            })}
          </p>
          <dl className="grid grid-cols-2 gap-3 sm:grid-cols-5">
            {COUNTERS.map((counter) => (
              <div className="flex flex-col gap-1 rounded-card bg-muted p-3" key={counter.field}>
                <dt className="text-note text-muted-foreground">{t(counter.label)}</dt>
                <dd className="text-heading font-semibold tabular-nums">
                  {String(progress.totals[counter.field])}
                </dd>
              </div>
            ))}
          </dl>
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.agreements.progress.summary.help)}
          </p>
        </>
      )}
    </section>
  );
}

/** The table of the workers of the pages read, or why there is none, and the way to the next page. */
function List({
  columns,
  rows,
  filter,
  query,
}: {
  columns: ColumnDef<Row>[];
  rows: Row[];
  filter: Filter;
  query: ProgressQuery;
}) {
  const { t } = useTranslation();
  if (query.isPlaceholderData) {
    return <LoadingRows />;
  }

  if (query.isError && !query.isFetchNextPageError) {
    return (
      <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
    );
  }

  return (
    <>
      {rows.length === 0 ? (
        // Without the filter, the totals already said that nobody is within reach.
        filter !== 'all' && (
          <p className="text-muted-foreground">
            {t(($) => $.page.agreements.progress.list.noMatch)}
          </p>
        )
      ) : (
        <DataTable
          caption={t(($) => $.page.agreements.progress.list.caption)}
          columns={columns}
          data={rows}
          getRowId={(row) => row.item.employeeId}
          height={480}
          rowHeight={64}
        />
      )}
      {query.isFetchNextPageError && (
        <ErrorState
          onRetry={() => void query.fetchNextPage()}
          supportCode={query.error.supportCode}
        />
      )}
      {query.hasNextPage && !query.isFetchNextPageError && (
        <div>
          <Button
            aria-busy={query.isFetchingNextPage}
            disabled={query.isFetchingNextPage}
            onClick={() => void query.fetchNextPage()}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.agreements.progress.list.more)}
          </Button>
        </div>
      )}
    </>
  );
}
