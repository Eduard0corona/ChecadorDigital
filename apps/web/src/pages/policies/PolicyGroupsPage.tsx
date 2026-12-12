import {
  getPolicyGroupsListQueryKey,
  policyGroupsList,
  type ApiProblem,
  type PolicyGroupView,
} from '@jornada/api-client';
import { Button, DataTable, EmptyState, ErrorState } from '@jornada/ui-web';
import { useInfiniteQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { Plus, UsersRound } from 'lucide-react';
import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE } from '../schedules/paging';
import { GROUPS, membersPath } from './group';
import { PoliciesTabs } from './PoliciesTabs';
import { CONFIGURE_PERMISSION } from './VerificationRulesPage';

/** What the form of a group leaves to the list when it saves one: its name, and whether it is new, for the message of the list. */
export interface GroupSavedState {
  group: { name: string; created: boolean };
}

function savedOf(state: unknown): GroupSavedState['group'] | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const group = (state as { group?: unknown }).group;
  return typeof group === 'object' &&
    group !== null &&
    typeof (group as { name?: unknown }).name === 'string' &&
    typeof (group as { created?: unknown }).created === 'boolean'
    ? (group as GroupSavedState['group'])
    : null;
}

type Translate = ReturnType<typeof useTranslation>['t'];

/** The way members join a group in words; one this web does not know yet is shown as the API names it. */
function membershipLabel(t: Translate, mode: string): string {
  return mode === 'Manual' ? t(($) => $.page.policies.groups.membershipModes.Manual) : mode;
}

/** The state of a group in words; one this web does not know yet is shown as the API names it. */
function statusLabel(t: Translate, status: string): string {
  return status === 'Active' || status === 'Inactive'
    ? t(($) => $.page.policies.groups.statuses[status])
    : status;
}

/**
 * The groups of the tenant by name, a page at a time (07: GET /policy-groups with `cursor`). Its key starts with the key of the list, so saving a group,
 * which invalidates that key, reads them again, and so do the names of the groups of the assignments of schedule.
 */
function usePolicyGroups() {
  return useInfiniteQuery<
    Awaited<ReturnType<typeof policyGroupsList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof policyGroupsList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getPolicyGroupsListQueryKey({ limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) => policyGroupsList(pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-096, partial ("Grupos: nombre, prioridad, miembros manuales"; RF-ADM-012, RN-220): the groups of policies of the tenant with their priority, and
 * the way to their members, to a new one or to change one.
 */
export function PolicyGroupsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canConfigure = useHoldsOverOthers(CONFIGURE_PERMISSION);
  const readsMembers = useHoldsOverOthers('Organization.Manage');
  const saved = savedOf(useLocation().state);
  const list = usePolicyGroups();
  const groups = list.data?.pages.flatMap((page) => page.items) ?? [];
  const columns = useMemo<ColumnDef<PolicyGroupView>[]>(
    () => [
      { header: t(($) => $.page.policies.groups.list.name), accessorKey: 'name' },
      {
        header: t(($) => $.page.policies.groups.list.priority),
        id: 'priority',
        cell: ({ row }) => <span className="tabular-nums">{String(row.original.priority)}</span>,
      },
      {
        header: t(($) => $.page.policies.groups.list.membership),
        id: 'membership',
        cell: ({ row }) => membershipLabel(t, row.original.membershipMode),
      },
      {
        header: t(($) => $.page.policies.groups.list.status),
        id: 'status',
        cell: ({ row }) => statusLabel(t, row.original.status),
      },
      ...(readsMembers
        ? [
            {
              header: () => (
                <span className="sr-only">{t(($) => $.page.policies.groups.list.members)}</span>
              ),
              id: 'members',
              cell: ({ row }) => (
                <Link
                  aria-label={t(($) => $.page.policies.groups.list.membersOf, {
                    name: row.original.name,
                  })}
                  className="text-primary underline underline-offset-4"
                  to={membersPath(row.original.id)}
                >
                  {t(($) => $.page.policies.groups.list.members)}
                </Link>
              ),
            } satisfies ColumnDef<PolicyGroupView>,
          ]
        : []),
      ...(canConfigure
        ? [
            {
              header: () => (
                <span className="sr-only">{t(($) => $.page.policies.groups.list.edit)}</span>
              ),
              id: 'edit',
              cell: ({ row }) => (
                <Link
                  aria-label={t(($) => $.page.policies.groups.list.editGroup, {
                    name: row.original.name,
                  })}
                  className="text-primary underline underline-offset-4"
                  to={`${GROUPS}/${encodeURIComponent(row.original.id)}/editar`}
                >
                  {t(($) => $.page.policies.groups.list.edit)}
                </Link>
              ),
            } satisfies ColumnDef<PolicyGroupView>,
          ]
        : []),
    ],
    [t, canConfigure, readsMembers],
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.policies.title)}
        </h1>
        {canConfigure && (
          <Button asChild>
            <Link to={`${GROUPS}/nuevo`}>
              <Plus aria-hidden="true" />
              {t(($) => $.page.policies.groups.newGroup)}
            </Link>
          </Button>
        )}
      </div>
      <PoliciesTabs />
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.policies.groups.intro)}</p>
      {saved !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {saved.created
            ? t(($) => $.page.policies.groups.created, { name: saved.name })
            : t(($) => $.page.policies.groups.saved, { name: saved.name })}
        </p>
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && groups.length === 0 && (
        <EmptyState
          body={t(($) => $.page.policies.groups.empty.body)}
          icon={UsersRound}
          title={t(($) => $.page.policies.groups.empty.title)}
        />
      )}
      {list.isSuccess && groups.length > 0 && (
        <DataTable
          caption={t(($) => $.page.policies.groups.list.caption)}
          columns={columns}
          data={groups}
          getRowId={(group) => group.id}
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
            {t(($) => $.page.policies.groups.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}
