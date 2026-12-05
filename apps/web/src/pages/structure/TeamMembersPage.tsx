import {
  getTeamMembersListQueryKey,
  teamMembersList,
  type ApiProblem,
  type TeamMemberView,
  type TeamView,
} from '@jornada/api-client';
import { Button, DataTable, EmptyState, ErrorState, formatLocalDate } from '@jornada/ui-web';
import { useInfiniteQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { UserPlus, UsersRound } from 'lucide-react';
import { useId, useMemo, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useParams } from 'react-router';
import { serverToday } from '../policies/group';
import { membersStateOf, membershipStatus } from '../policies/PolicyGroupMembersPage';
import { lastDayOf } from '../schedules/AssignmentsPage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE } from '../schedules/paging';
import { TEAMS, teamMembersPath, useTeam } from './team';

/**
 * The memberships of a team by the name of the worker, a page at a time (07: GET /teams/{id}/members with `cursor`). Its key starts with the key of the
 * list, so adding or ending a membership, which invalidate that key, read them again.
 */
function useMemberPages(teamId: string) {
  return useInfiniteQuery<
    Awaited<ReturnType<typeof teamMembersList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof teamMembersList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getTeamMembersListQueryKey(teamId, { limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      teamMembersList(teamId, pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/** A page about a team: its heading, the way back to the teams, and the team once it is read (or why it is not). */
export function TeamPage({
  teamId,
  title,
  children,
}: {
  teamId: string;
  title: (name: string) => string;
  children: (team: TeamView) => ReactNode;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const team = useTeam(teamId);
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {team.isSuccess ? title(team.data.name) : t(($) => $.page.structure.teams.members.team)}
      </h1>
      {team.isPending && <LoadingRows />}
      {team.isError && (
        <>
          {team.error.status === 404 ? (
            <p className="rounded-card border border-border p-4" role="alert">
              {t(($) => $.page.structure.teams.form.notFound)}
            </p>
          ) : (
            <ErrorState onRetry={() => void team.refetch()} supportCode={team.error.supportCode} />
          )}
          <div>
            <Link className="text-primary underline underline-offset-4" to={TEAMS}>
              {t(($) => $.page.structure.teams.members.backToTeams)}
            </Link>
          </div>
        </>
      )}
      {team.isSuccess && children(team.data)}
    </section>
  );
}

/**
 * UX-094 (RF-ADM-005, D38): the members of a team, past and in force, with the days of each membership. Reading them asks for Organization.Manage (07:
 * GET /teams/{id}/members), and only the workers in the scope of the person appear (07 §2.3); the same permission adds a worker or ends a membership in
 * force, and the API checks that the team is in the scope of the person.
 */
export function TeamMembersPage() {
  const { t } = useTranslation();
  const { teamId = '' } = useParams();
  return (
    <TeamPage
      teamId={teamId}
      title={(name) => t(($) => $.page.structure.teams.members.title, { name })}
    >
      {(team) => <Members team={team} />}
    </TeamPage>
  );
}

function Members({ team }: { team: TeamView }) {
  const { t } = useTranslation();
  const message = membersStateOf(useLocation().state);
  const list = useMemberPages(team.id);
  const members = list.data?.pages.flatMap((page) => page.items) ?? [];
  const today = serverToday();
  const columns = useMemo<ColumnDef<TeamMemberView>[]>(
    () => [
      { header: t(($) => $.page.structure.teams.members.list.name), accessorKey: 'displayName' },
      {
        header: t(($) => $.page.structure.teams.members.list.from),
        id: 'from',
        cell: ({ row }) => (
          <span className="tabular-nums">{formatLocalDate(row.original.validFrom)}</span>
        ),
      },
      {
        header: t(($) => $.page.structure.teams.members.list.lastDay),
        id: 'lastDay',
        cell: ({ row }) =>
          row.original.validTo === null ? (
            t(($) => $.page.structure.teams.members.list.noEnd)
          ) : (
            <span className="tabular-nums">{formatLocalDate(lastDayOf(row.original.validTo))}</span>
          ),
      },
      {
        header: t(($) => $.page.structure.teams.members.list.status),
        id: 'status',
        cell: ({ row }) =>
          t(($) => $.page.structure.teams.members.statuses[membershipStatus(row.original, today)]),
      },
      {
        header: () => (
          <span className="sr-only">{t(($) => $.page.structure.teams.members.list.end)}</span>
        ),
        id: 'end',
        cell: ({ row }) =>
          row.original.validTo === null ? (
            <Link
              aria-label={t(($) => $.page.structure.teams.members.list.endMember, {
                name: row.original.displayName,
              })}
              className="text-primary underline underline-offset-4"
              to={`${teamMembersPath(team.id)}/${encodeURIComponent(row.original.employeeId)}/terminar`}
            >
              {t(($) => $.page.structure.teams.members.list.end)}
            </Link>
          ) : null,
      },
    ],
    [t, team.id, today],
  );

  return (
    <>
      <div className="flex flex-wrap items-start justify-between gap-4">
        <p className="max-w-prose text-muted-foreground">
          {t(($) => $.page.structure.teams.members.intro)}
        </p>
        {team.status === 'Active' && (
          <Button asChild>
            <Link to={`${teamMembersPath(team.id)}/nuevo`}>
              <UserPlus aria-hidden="true" />
              {t(($) => $.page.structure.teams.members.add)}
            </Link>
          </Button>
        )}
      </div>
      {team.status !== 'Active' && (
        <p className="rounded-card border border-border p-4">
          {t(($) => $.page.structure.teams.members.inactive)}
        </p>
      )}
      {message !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {'added' in message
            ? t(($) => $.page.structure.teams.members.added, {
                name: message.added.name,
                date: formatLocalDate(message.added.from),
              })
            : t(($) => $.page.structure.teams.members.ended, {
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
          body={t(($) => $.page.structure.teams.members.empty.body)}
          icon={UsersRound}
          title={t(($) => $.page.structure.teams.members.empty.title)}
        />
      )}
      {list.isSuccess && members.length > 0 && (
        <DataTable
          caption={t(($) => $.page.structure.teams.members.list.caption, { name: team.name })}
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
            {t(($) => $.page.structure.teams.members.list.more)}
          </Button>
        </div>
      )}
      <div>
        <Link className="text-primary underline underline-offset-4" to={TEAMS}>
          {t(($) => $.page.structure.teams.members.backToTeams)}
        </Link>
      </div>
    </>
  );
}
