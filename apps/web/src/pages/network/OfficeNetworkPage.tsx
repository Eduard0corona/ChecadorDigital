import {
  allowedIpRangesDeactivate,
  allowedIpRangesList,
  getAllowedIpRangesListQueryKey,
  type AllowedIpRangeView,
  type ApiProblem,
} from '@jornada/api-client';
import { Button, DataTable, EmptyState, ErrorState, formatLocalDate } from '@jornada/ui-web';
import {
  useInfiniteQuery,
  useMutation,
  useQueryClient,
  type InfiniteData,
} from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { Network, Plus } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useHoldsOverOthers, useRecentAuthentication } from '../../app/session';
import { lastDayOf } from '../schedules/AssignmentsPage';
import { pageParams, PAGE_SIZE, type Page } from '../schedules/paging';
import { LoadingRows } from '../schedules/SchedulesPage';
import { useTargetNames, type TargetName } from '../schedules/targets';
import { ReauthNotice } from './ReauthNotice';

/** The permission of the writes on the networks (07: POST /allowed-ip-ranges and its deactivation, "ADM (reauth)"), which the menu asks for. */
export const MANAGE_PERMISSION = 'AllowedIpRange.Manage';

export const LIST = '/configuracion/red';

/** What the form leaves to the list when it adds a network: its CIDR, for the message of the list. */
export interface AddedState {
  added: string;
}

function addedOf(state: unknown): string | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const added = (state as { added?: unknown }).added;
  return typeof added === 'string' ? added : null;
}

type Translate = ReturnType<typeof useTranslation>['t'];

/** The state of a network in words; one this web does not know yet is shown as the API names it. */
function statusLabel(t: Translate, status: string): string {
  return status === 'Active' || status === 'Inactive'
    ? t(`page.network.statuses.${status}`)
    : status;
}

/**
 * The networks of the tenant by label, a page at a time (07: GET /allowed-ip-ranges with `cursor`), only the active ones unless the person asks for
 * all. Its key starts with the key of the list, so adding or deactivating a network, which invalidate that key, read them again.
 */
function useNetworkPages(includeInactive: boolean) {
  const params = includeInactive ? {} : { status: 'Active' };
  return useInfiniteQuery<
    Page<AllowedIpRangeView>,
    ApiProblem,
    InfiniteData<Page<AllowedIpRangeView>, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: [...getAllowedIpRangesListQueryKey({ ...params, limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      allowedIpRangesList(pageParams(params, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-092, the section "Red de la oficina" (RF-VER-009, 05 §7.6): the networks from which a web punch counts as made at the office, of the whole
 * organization or of a work site, with the days they count. A network is never edited: the administrator adds another one and deactivates the old
 * one, which a punch that matched it keeps (06 `Punch.AllowedIpRangeId`). Adding and deactivating ask for a recent authentication (07 §2.2).
 */
export function OfficeNetworkPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const location = useLocation();
  const added = addedOf(location.state);
  const [includeInactive, setIncludeInactive] = useState(false);
  const [deactivated, setDeactivated] = useState<string | null>(null);
  const [chosen, setChosen] = useState<AllowedIpRangeView | null>(null);
  const list = useNetworkPages(includeInactive);
  const ranges = useMemo(() => list.data?.pages.flatMap((page) => page.items) ?? [], [list.data]);
  const targets = useMemo(
    () => ranges.map((range) => ({ targetType: range.scopeType, targetId: range.scopeId })),
    [ranges],
  );
  const nameOf = useTargetNames(targets);
  const scopeOf = (range: AllowedIpRangeView): TargetName =>
    range.scopeType === 'Tenant'
      ? t('page.network.wholeTenant')
      : nameOf({ targetType: range.scopeType, targetId: range.scopeId });
  const message =
    deactivated !== null
      ? t('page.network.deactivated', { cidr: deactivated })
      : added !== null
        ? t('page.network.added', { cidr: added })
        : null;

  const columns: ColumnDef<AllowedIpRangeView>[] = [
    {
      header: t('page.network.list.cidr'),
      id: 'cidr',
      cell: ({ row }) => <span className="font-mono">{row.original.cidr}</span>,
    },
    { header: t('page.network.list.label'), id: 'label', cell: ({ row }) => row.original.label },
    {
      header: t('page.network.list.scope'),
      id: 'scope',
      cell: ({ row }) => (
        <Name name={scopeOf(row.original)} unknown={t('page.network.list.unknownSite')} />
      ),
    },
    {
      header: t('page.network.list.from'),
      id: 'from',
      cell: ({ row }) => (
        <span className="whitespace-nowrap tabular-nums">
          {formatLocalDate(row.original.validFrom)}
        </span>
      ),
    },
    {
      header: t('page.network.list.to'),
      id: 'to',
      cell: ({ row }) => (
        <span className="whitespace-nowrap tabular-nums">
          {row.original.validTo === null
            ? t('page.network.list.noEnd')
            : formatLocalDate(lastDayOf(row.original.validTo))}
        </span>
      ),
    },
    {
      header: t('page.network.list.status'),
      id: 'status',
      cell: ({ row }) => statusLabel(t, row.original.status),
    },
    ...(canManage
      ? [
          {
            header: t('page.network.list.actions'),
            id: 'actions',
            cell: ({ row }: { row: { original: AllowedIpRangeView } }) =>
              row.original.status === 'Active' ? (
                <Button
                  aria-label={t('page.network.list.deactivateLabel', {
                    cidr: row.original.cidr,
                    label: row.original.label,
                  })}
                  onClick={() => {
                    setDeactivated(null);
                    setChosen(row.original);
                  }}
                  type="button"
                  variant="link"
                >
                  {t('page.network.list.deactivate')}
                </Button>
              ) : null,
          } satisfies ColumnDef<AllowedIpRangeView>,
        ]
      : []),
  ];

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t('page.network.title')}
        </h1>
        {canManage && (
          <Button asChild>
            <Link to={`${LIST}/nueva`}>
              <Plus aria-hidden="true" />
              {t('page.network.add')}
            </Link>
          </Button>
        )}
      </div>
      <p className="max-w-prose text-muted-foreground">{t('page.network.intro')}</p>
      {message !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {message}
        </p>
      )}
      {chosen !== null && (
        <Deactivate
          key={chosen.id}
          onCancel={() => {
            setChosen(null);
          }}
          onDone={(cidr) => {
            setChosen(null);
            setDeactivated(cidr);
          }}
          range={chosen}
        />
      )}
      <label className="flex min-h-touch items-center gap-2">
        <input
          checked={includeInactive}
          className="size-4"
          onChange={(event) => {
            setIncludeInactive(event.target.checked);
          }}
          type="checkbox"
        />
        {t('page.network.showInactive')}
      </label>
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && ranges.length === 0 && (
        <EmptyState
          body={t('page.network.empty.body')}
          icon={Network}
          title={t('page.network.empty.title')}
        />
      )}
      {list.isSuccess && ranges.length > 0 && (
        <DataTable
          caption={t('page.network.list.caption')}
          columns={columns}
          data={ranges}
          getRowId={(range) => range.id}
          height={480}
        />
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
            {t('page.network.list.more')}
          </Button>
        </div>
      )}
    </section>
  );
}

/** What the API answered to a deactivation that the panel shows in its place. */
type Failure =
  | { kind: 'reauth' }
  | { kind: 'changed' }
  | { kind: 'notFound' }
  | { kind: 'other'; problem: ApiProblem };

/**
 * The confirmation of a deactivation (07: POST /allowed-ip-ranges/{id}/deactivate) with the ETag of the network as the list read it (07 §1.6:
 * If-Match), so a network changed by someone else in between is not deactivated blind. Without a recent authentication it asks to confirm the identity
 * first. The panel takes the focus when it opens, so a keyboard or a screen reader lands on the question.
 */
function Deactivate({
  range,
  onCancel,
  onDone,
}: {
  range: AllowedIpRangeView;
  onCancel: () => void;
  onDone: (cidr: string) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const recent = useRecentAuthentication();
  const [failure, setFailure] = useState<Failure | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
  }, []);

  const deactivate = useMutation<AllowedIpRangeView, ApiProblem, AllowedIpRangeView>({
    mutationFn: (chosen) =>
      allowedIpRangesDeactivate(chosen.id, { headers: { 'If-Match': chosen.etag } }),
    onSuccess: async (done) => {
      await queryClient.invalidateQueries({ queryKey: getAllowedIpRangesListQueryKey() });
      onDone(done.cidr);
    },
    onError: async (error) => {
      if (error.status === 401) {
        // 05 §8.3: the authentication went past its window; the API refused the deactivation, and nothing was written.
        setFailure({ kind: 'reauth' });
        return;
      }

      if (error.status === 412 || error.status === 404) {
        setFailure({ kind: error.status === 412 ? 'changed' : 'notFound' });
        await queryClient.invalidateQueries({ queryKey: getAllowedIpRangesListQueryKey() });
        return;
      }

      setFailure({ kind: 'other', problem: error });
    },
  });

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {t('page.network.deactivate.title', { cidr: range.cidr })}
      </h2>
      {!recent || failure?.kind === 'reauth' ? (
        <ReauthNotice expired={failure?.kind === 'reauth'} />
      ) : (
        <>
          <p className="max-w-prose">{t('page.network.deactivate.body', { label: range.label })}</p>
          {failure?.kind === 'changed' && (
            <p role="alert">{t('page.network.deactivate.changed')}</p>
          )}
          {failure?.kind === 'notFound' && (
            <p role="alert">{t('page.network.deactivate.notFound')}</p>
          )}
          {failure?.kind === 'other' &&
            (failure.problem.status === 403 ? (
              <ErrorState
                body={t('page.network.deactivate.forbidden.body')}
                supportCode={failure.problem.supportCode}
                title={t('page.network.deactivate.forbidden.title')}
              />
            ) : (
              <ErrorState supportCode={failure.problem.supportCode} />
            ))}
        </>
      )}
      <div className="flex flex-wrap gap-2">
        {recent &&
          failure?.kind !== 'reauth' &&
          failure?.kind !== 'changed' &&
          failure?.kind !== 'notFound' && (
            <Button
              aria-busy={deactivate.isPending}
              disabled={deactivate.isPending}
              onClick={() => {
                setFailure(null);
                deactivate.mutate(range);
              }}
              type="button"
            >
              {t('page.network.deactivate.confirm')}
            </Button>
          )}
        <Button onClick={onCancel} type="button" variant="outline">
          {t('page.network.deactivate.cancel')}
        </Button>
      </div>
    </section>
  );
}

/** A name that may still be on its way (a short placeholder) or that cannot be read (the reason, muted). */
function Name({ name, unknown }: { name: TargetName; unknown: string }) {
  const { t } = useTranslation();
  if (name === undefined) {
    return <span className="text-muted-foreground">{t('state.loading')}</span>;
  }

  return name === null ? <span className="text-muted-foreground">{unknown}</span> : <>{name}</>;
}
