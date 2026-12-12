import {
  getPolicyGroupMembersListQueryKey,
  policyGroupMembersList,
  type ApiProblem,
  type PolicyGroupMemberView,
  type PolicyGroupView,
} from '@jornada/api-client';
import { Button, DataTable, EmptyState, ErrorState, formatLocalDate } from '@jornada/ui-web';
import { useInfiniteQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { UserPlus, UsersRound } from 'lucide-react';
import { useId, useMemo, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useParams } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { lastDayOf } from '../schedules/AssignmentsPage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE } from '../schedules/paging';
import { GROUPS, membersPath, serverToday, usePolicyGroup } from './group';
import { CONFIGURE_PERMISSION } from './VerificationRulesPage';

/** What adding or ending a membership leaves to the list of members, for its message: the name of the worker and the day. */
export type MembersState =
  { added: { name: string; from: string } } | { ended: { name: string; lastDay: string } };

/** The message that adding or ending a membership left to the list of members, if the state of the navigation holds one. */
export function membersStateOf(state: unknown): MembersState | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const { added, ended } = state as { added?: unknown; ended?: unknown };
  const fields = (value: unknown, day: string) =>
    typeof value === 'object' &&
    value !== null &&
    typeof (value as Record<string, unknown>).name === 'string' &&
    typeof (value as Record<string, unknown>)[day] === 'string';
  if (fields(added, 'from')) {
    return { added: added as { name: string; from: string } };
  }

  return fields(ended, 'lastDay') ? { ended: ended as { name: string; lastDay: string } } : null;
}

/** Where a membership stands on a day: it has not started, it is in force, or it ended (its `validTo`, the first day out, is that day or before). */
export function membershipStatus(
  member: Pick<PolicyGroupMemberView, 'validFrom' | 'validTo'>,
  today: string,
): 'Upcoming' | 'Active' | 'Ended' {
  if (member.validTo !== null && member.validTo <= today) {
    return 'Ended';
  }

  return member.validFrom > today ? 'Upcoming' : 'Active';
}

/**
 * The memberships of a group by the name of the worker, a page at a time (07: GET /policy-groups/{id}/members with `cursor`). Its key starts with the
 * key of the list, so adding or ending a membership, which invalidate that key, read them again.
 */
function useMemberPages(groupId: string) {
  return useInfiniteQuery<
    Awaited<ReturnType<typeof policyGroupMembersList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof policyGroupMembersList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getPolicyGroupMembersListQueryKey(groupId, { limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      policyGroupMembersList(groupId, pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/** A page about a group: its heading, the way back to the groups, and the group once it is read (or why it is not). */
export function GroupPage({
  groupId,
  title,
  children,
}: {
  groupId: string;
  title: (name: string) => string;
  children: (group: PolicyGroupView) => ReactNode;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const group = usePolicyGroup(groupId);
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {group.isSuccess ? title(group.data.name) : t(($) => $.page.policies.members.group)}
      </h1>
      {group.isPending && <LoadingRows />}
      {group.isError && (
        <>
          {group.error.status === 404 ? (
            <p className="rounded-card border border-border p-4" role="alert">
              {t(($) => $.page.policies.groups.form.notFound)}
            </p>
          ) : (
            <ErrorState
              onRetry={() => void group.refetch()}
              supportCode={group.error.supportCode}
            />
          )}
          <div>
            <Link className="text-primary underline underline-offset-4" to={GROUPS}>
              {t(($) => $.page.policies.members.backToGroups)}
            </Link>
          </div>
        </>
      )}
      {group.isSuccess && children(group.data)}
    </section>
  );
}

/**
 * UX-096, partial ("Grupos: … miembros manuales"; RF-ADM-012): the members of a group, past and in force, with the days of each membership. Only the
 * workers in the scope of the person appear (07 §2.3); whoever configures the policies adds a worker or ends a membership in force.
 */
export function PolicyGroupMembersPage() {
  const { t } = useTranslation();
  const { groupId = '' } = useParams();
  return (
    <GroupPage
      groupId={groupId}
      title={(name) => t(($) => $.page.policies.members.title, { name })}
    >
      {(group) => <Members group={group} />}
    </GroupPage>
  );
}

function Members({ group }: { group: PolicyGroupView }) {
  const { t } = useTranslation();
  const canConfigure = useHoldsOverOthers(CONFIGURE_PERMISSION);
  const message = membersStateOf(useLocation().state);
  const list = useMemberPages(group.id);
  const members = list.data?.pages.flatMap((page) => page.items) ?? [];
  const today = serverToday();
  const columns = useMemo<ColumnDef<PolicyGroupMemberView>[]>(
    () => [
      { header: t(($) => $.page.policies.members.list.name), accessorKey: 'displayName' },
      {
        header: t(($) => $.page.policies.members.list.from),
        id: 'from',
        cell: ({ row }) => (
          <span className="tabular-nums">{formatLocalDate(row.original.validFrom)}</span>
        ),
      },
      {
        header: t(($) => $.page.policies.members.list.lastDay),
        id: 'lastDay',
        cell: ({ row }) =>
          row.original.validTo === null ? (
            t(($) => $.page.policies.members.list.noEnd)
          ) : (
            <span className="tabular-nums">{formatLocalDate(lastDayOf(row.original.validTo))}</span>
          ),
      },
      {
        header: t(($) => $.page.policies.members.list.status),
        id: 'status',
        cell: ({ row }) =>
          t(($) => $.page.policies.members.statuses[membershipStatus(row.original, today)]),
      },
      ...(canConfigure
        ? [
            {
              header: () => (
                <span className="sr-only">{t(($) => $.page.policies.members.list.end)}</span>
              ),
              id: 'end',
              cell: ({ row }) =>
                row.original.validTo === null ? (
                  <Link
                    aria-label={t(($) => $.page.policies.members.list.endMember, {
                      name: row.original.displayName,
                    })}
                    className="text-primary underline underline-offset-4"
                    to={`${membersPath(group.id)}/${encodeURIComponent(row.original.employeeId)}/terminar`}
                  >
                    {t(($) => $.page.policies.members.list.end)}
                  </Link>
                ) : null,
            } satisfies ColumnDef<PolicyGroupMemberView>,
          ]
        : []),
    ],
    [t, canConfigure, group.id, today],
  );

  return (
    <>
      <div className="flex flex-wrap items-start justify-between gap-4">
        <p className="max-w-prose text-muted-foreground">
          {t(($) => $.page.policies.members.intro)}
        </p>
        {canConfigure && group.status === 'Active' && (
          <Button asChild>
            <Link to={`${membersPath(group.id)}/nuevo`}>
              <UserPlus aria-hidden="true" />
              {t(($) => $.page.policies.members.add)}
            </Link>
          </Button>
        )}
      </div>
      {canConfigure && group.status !== 'Active' && (
        <p className="rounded-card border border-border p-4">
          {t(($) => $.page.policies.members.inactive)}
        </p>
      )}
      {message !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {'added' in message
            ? t(($) => $.page.policies.members.added, {
                name: message.added.name,
                date: formatLocalDate(message.added.from),
              })
            : t(($) => $.page.policies.members.ended, {
                name: message.ended.name,
                date: formatLocalDate(message.ended.lastDay),
              })}
        </p>
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && members.length === 0 && (
        <EmptyState
          body={t(($) => $.page.policies.members.empty.body)}
          icon={UsersRound}
          title={t(($) => $.page.policies.members.empty.title)}
        />
      )}
      {list.isSuccess && members.length > 0 && (
        <DataTable
          caption={t(($) => $.page.policies.members.list.caption, { name: group.name })}
          columns={columns}
          data={members}
          getRowId={(member) => `${member.employeeId}:${member.validFrom}`}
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
            {t(($) => $.page.policies.members.list.more)}
          </Button>
        </div>
      )}
      <div>
        <Link className="text-primary underline underline-offset-4" to={GROUPS}>
          {t(($) => $.page.policies.members.backToGroups)}
        </Link>
      </div>
    </>
  );
}
