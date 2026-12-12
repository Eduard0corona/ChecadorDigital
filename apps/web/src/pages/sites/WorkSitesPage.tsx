import {
  employersList,
  getEmployersListQueryKey,
  getWorkSitesGetQueryKey,
  getWorkSitesListQueryKey,
  workSitesDeactivate,
  workSitesList,
  type ApiProblem,
  type EmployerView,
  type WorkSiteView,
} from '@jornada/api-client';
import { Button, DataTable, EmptyState, ErrorState } from '@jornada/ui-web';
import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { MapPin, Plus } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import { MANAGE_PERMISSION, SITES, editPath, isKind, siteSavedOf } from './site';

type Translate = ReturnType<typeof useTranslation>['t'];

/** Where a new network of the office is added for a work site (BLK-F1-007: "Red de la oficina"), and who may add it. */
const NEW_NETWORK = '/configuracion/red/nueva';
const NETWORK_PERMISSION = 'AllowedIpRange.Manage';

/** Who sees the zones of a work site (07 API-Geofences, BLK-F1-010 part 10g-1). */
const ZONES_PERMISSION = 'Geofence.View';
const zonesOf = (workSiteId: string) => `${SITES}/${encodeURIComponent(workSiteId)}/zonas`;

/** The kind of a work site in words; one this web does not know yet is shown as the API names it. */
function kindLabel(t: Translate, kind: string): string {
  return isKind(kind) ? t(($) => $.page.sites.kinds[kind]) : kind;
}

/** The state of a work site in words; one this web does not know yet is shown as the API names it. */
function statusLabel(t: Translate, status: string): string {
  return status === 'Active' || status === 'Inactive'
    ? t(($) => $.page.sites.statuses[status])
    : status;
}

/**
 * The work sites of the tenant by name, a page at a time (07: GET /work-sites with `cursor`), active and inactive. Its key starts with the key of the
 * list, so saving or deactivating one, which invalidate that key, read them again.
 */
function useSites() {
  return useInfiniteQuery<
    Awaited<ReturnType<typeof workSitesList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof workSitesList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getWorkSitesListQueryKey({ limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) => workSitesList(pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/** Every employer of the tenant (07: GET /employers, all its pages), active and inactive: their names, and the choices of the form of a work site. */
export function useAllEmployers() {
  return usePages<EmployerView>({
    queryKey: [...getEmployersListQueryKey({ limit: PAGE_SIZE }), 'all'],
    fetchPage: (cursor, signal) => employersList(pageParams({}, cursor), { signal }),
  });
}

/**
 * UX-092, the work sites of the tenant (RF-ADM-003): each with its code, its kind, its zone, the employers that operate at it and its state; and, for
 * whoever manages the organization, the way to a new one, to change one and to deactivate it. A work site is never deleted: the API has no DELETE.
 * Whoever manages the networks of the office adds one for a work site from its row, and whoever sees the zones opens them from it (BLK-F1-010).
 */
export function WorkSitesPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const canAddNetwork = useHoldsOverOthers(NETWORK_PERMISSION);
  const canSeeZones = useHoldsOverOthers(ZONES_PERMISSION);
  const saved = siteSavedOf(useLocation().state);
  const [deactivated, setDeactivated] = useState<string | null>(null);
  const [chosen, setChosen] = useState<WorkSiteView | null>(null);
  const list = useSites();
  const employers = useAllEmployers();
  const employerNames = useMemo(
    () => new Map(employers.items.map((employer) => [employer.id, employer.legalName])),
    [employers.items],
  );
  const sites = list.data?.pages.flatMap((page) => page.items) ?? [];
  // A name not known yet says why instead of showing an identifier: the employers are still being read, their reading failed (the error above
  // offers to read them again), or the employer is no longer listed.
  const employerOf = (employerId: string) =>
    employerNames.get(employerId) ??
    (employers.query.isError
      ? t(($) => $.page.sites.list.unreadEmployer)
      : employers.query.isPending || employers.query.hasNextPage
        ? t(($) => $.page.sites.list.loadingEmployer)
        : t(($) => $.page.sites.list.unknownEmployer));
  const message =
    deactivated !== null
      ? t(($) => $.page.sites.deactivated, { name: deactivated })
      : saved !== null
        ? saved.created
          ? t(($) => $.page.sites.created, { name: saved.name })
          : t(($) => $.page.sites.saved, { name: saved.name })
        : null;

  const columns: ColumnDef<WorkSiteView>[] = [
    { header: t(($) => $.page.sites.list.name), accessorKey: 'name' },
    {
      header: t(($) => $.page.sites.list.code),
      id: 'code',
      cell: ({ row }) => <span className="font-mono">{row.original.code}</span>,
    },
    {
      header: t(($) => $.page.sites.list.kind),
      id: 'kind',
      cell: ({ row }) => kindLabel(t, row.original.kind),
    },
    {
      header: t(($) => $.page.sites.list.timeZone),
      id: 'timeZone',
      cell: ({ row }) => <span className="font-mono">{row.original.timeZone}</span>,
    },
    {
      header: t(($) => $.page.sites.list.employers),
      id: 'employers',
      cell: ({ row }) => row.original.employerIds.map(employerOf).join(', '),
    },
    {
      header: t(($) => $.page.sites.list.status),
      id: 'status',
      cell: ({ row }) => statusLabel(t, row.original.status),
    },
    ...(canManage || canAddNetwork || canSeeZones
      ? [
          {
            header: t(($) => $.page.sites.list.actions),
            id: 'actions',
            cell: ({ row }: { row: { original: WorkSiteView } }) => (
              <div className="flex flex-wrap items-center gap-3">
                {canManage && (
                  <Link
                    aria-label={t(($) => $.page.sites.list.editLabel, {
                      name: row.original.name,
                    })}
                    className="text-primary underline underline-offset-4"
                    to={editPath(row.original.id)}
                  >
                    {t(($) => $.page.sites.list.edit)}
                  </Link>
                )}
                {canSeeZones && (
                  <Link
                    aria-label={t(($) => $.page.sites.list.zonesLabel, {
                      name: row.original.name,
                    })}
                    className="text-primary underline underline-offset-4"
                    to={zonesOf(row.original.id)}
                  >
                    {t(($) => $.page.sites.list.zones)}
                  </Link>
                )}
                {canAddNetwork && row.original.status === 'Active' && (
                  <Link
                    aria-label={t(($) => $.page.sites.list.networkLabel, {
                      name: row.original.name,
                    })}
                    className="text-primary underline underline-offset-4"
                    to={`${NEW_NETWORK}?centro=${encodeURIComponent(row.original.id)}`}
                  >
                    {t(($) => $.page.sites.list.network)}
                  </Link>
                )}
                {canManage && row.original.status === 'Active' && (
                  <Button
                    aria-label={t(($) => $.page.sites.list.deactivateLabel, {
                      name: row.original.name,
                    })}
                    onClick={() => {
                      setDeactivated(null);
                      setChosen(row.original);
                    }}
                    type="button"
                    variant="link"
                  >
                    {t(($) => $.page.sites.list.deactivate)}
                  </Button>
                )}
              </div>
            ),
          } satisfies ColumnDef<WorkSiteView>,
        ]
      : []),
  ];

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.sites.title)}
        </h1>
        {canManage && (
          <Button asChild>
            <Link to={`${SITES}/nuevo`}>
              <Plus aria-hidden="true" />
              {t(($) => $.page.sites.add)}
            </Link>
          </Button>
        )}
      </div>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.sites.intro)}</p>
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
          onDone={(name) => {
            setChosen(null);
            setDeactivated(name);
          }}
          site={chosen}
        />
      )}
      {employers.query.isError && (
        <ErrorState
          body={t(($) => $.page.sites.employersError.body)}
          onRetry={() => void employers.query.refetch()}
          supportCode={employers.query.error.supportCode}
          title={t(($) => $.page.sites.employersError.title)}
        />
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && sites.length === 0 && (
        <EmptyState
          body={t(($) => $.page.sites.empty.body)}
          icon={MapPin}
          title={t(($) => $.page.sites.empty.title)}
        />
      )}
      {list.isSuccess && sites.length > 0 && (
        <DataTable
          caption={t(($) => $.page.sites.list.caption)}
          columns={columns}
          data={sites}
          getRowId={(site) => site.id}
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
            {t(($) => $.page.sites.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}

/** What the API answered to a deactivation that the panel shows in its place. */
type Failure = { kind: 'changed' } | { kind: 'notFound' } | { kind: 'other'; problem: ApiProblem };

/**
 * The confirmation of a deactivation (07: POST /work-sites/{workSiteId}/deactivate) with the ETag of the work site as the list read it (07 §1.6:
 * If-Match), so a work site changed by someone else in between is not deactivated blind. The panel takes the focus when it opens.
 */
function Deactivate({
  site,
  onCancel,
  onDone,
}: {
  site: WorkSiteView;
  onCancel: () => void;
  onDone: (name: string) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
  }, []);

  const readAgain = () => queryClient.invalidateQueries({ queryKey: getWorkSitesListQueryKey() });
  const deactivate = useMutation<WorkSiteView, ApiProblem, WorkSiteView>({
    mutationFn: (chosen) =>
      workSitesDeactivate(chosen.id, { headers: { 'If-Match': chosen.etag } }),
    onSuccess: async (done) => {
      queryClient.setQueryData(getWorkSitesGetQueryKey(done.id), done);
      await readAgain();
      onDone(done.name);
    },
    onError: async (error) => {
      if (error.status === 412 || error.status === 404) {
        setFailure({ kind: error.status === 412 ? 'changed' : 'notFound' });
        await readAgain();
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
        {t(($) => $.page.sites.deactivate.title, { name: site.name })}
      </h2>
      <p className="max-w-prose">{t(($) => $.page.sites.deactivate.body)}</p>
      {failure?.kind === 'changed' && (
        <p role="alert">{t(($) => $.page.sites.deactivate.changed)}</p>
      )}
      {failure?.kind === 'notFound' && (
        <p role="alert">{t(($) => $.page.sites.deactivate.notFound)}</p>
      )}
      {failure?.kind === 'other' &&
        (failure.problem.status === 403 ? (
          <ErrorState
            body={t(($) => $.page.sites.deactivate.forbidden.body)}
            supportCode={failure.problem.supportCode}
            title={t(($) => $.page.sites.deactivate.forbidden.title)}
          />
        ) : (
          <ErrorState supportCode={failure.problem.supportCode} />
        ))}
      <div className="flex flex-wrap gap-2">
        {failure?.kind !== 'changed' && failure?.kind !== 'notFound' && (
          <Button
            aria-busy={deactivate.isPending}
            disabled={deactivate.isPending}
            onClick={() => {
              setFailure(null);
              deactivate.mutate(site);
            }}
            type="button"
          >
            {t(($) => $.page.sites.deactivate.confirm)}
          </Button>
        )}
        <Button onClick={onCancel} type="button" variant="outline">
          {t(($) => $.page.sites.deactivate.cancel)}
        </Button>
      </div>
    </section>
  );
}
