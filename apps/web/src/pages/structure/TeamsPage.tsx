import {
  getTeamsListQueryKey,
  teamsList,
  type ApiProblem,
  type TeamView,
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
import { useTargetNames, type TargetName } from '../schedules/targets';
import { MANAGE_PERMISSION } from './department';
import { StructureTabs } from './StructureTabs';
import { NEW_TEAM, editTeamPath, teamMembersPath, teamSavedOf } from './team';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The state of a team in words; one this web does not know yet is shown as the API names it. */
function statusLabel(t: Translate, status: string): string {
  return status === 'Active' || status === 'Inactive'
    ? t(($) => $.page.structure.teams.statuses[status])
    : status;
}

/**
 * The leader of a team in words: their name, "Sin responsable", or, for whoever cannot read the workers (07: GET /employees asks for
 * Organization.Manage), only that it has one.
 */
function leaderLabel(t: Translate, team: TeamView, name: TargetName): string {
  if (team.leaderEmployeeId === null) {
    return t(($) => $.page.structure.teams.list.noLeader);
  }

  if (name === undefined) {
    return t(($) => $.page.structure.teams.list.leaderLoading);
  }

  return name ?? t(($) => $.page.structure.teams.list.leaderHidden);
}

/** A team as the list shows it: the team and its leader in words. */
interface TeamRow {
  team: TeamView;
  leader: string;
}

/**
 * The teams of the tenant by name, a page at a time (07: GET /teams with `cursor`), active and inactive. Its key starts with the key of the list, so
 * saving one, which invalidates that key, reads them again.
 */
function useTeams() {
  return useInfiniteQuery<
    Awaited<ReturnType<typeof teamsList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof teamsList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getTeamsListQueryKey({ limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) => teamsList(pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-094, the teams (RF-ADM-005): each with its leader and its state. Whoever holds Organization.View reads them; whoever holds Organization.Manage
 * also sees the names of the leaders, creates and changes teams, and opens their members. A team is never deleted, and the API has no way to deactivate
 * one yet. The API answers 403 to a team out of the scope of human resources.
 */
export function TeamsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const teamsId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const saved = teamSavedOf(useLocation().state);
  const list = useTeams();
  const teams = useMemo(() => list.data?.pages.flatMap((page) => page.items) ?? [], [list.data]);
  const leaders = useMemo(
    () => teams.map((team) => ({ targetType: 'Employee', targetId: team.leaderEmployeeId })),
    [teams],
  );
  const nameOf = useTargetNames(leaders);
  // The name of the leader travels in the row, not in the columns: the names arrive after the teams, and columns that changed with them would mount
  // every cell again (the link the person is about to press among them).
  const rows: TeamRow[] = teams.map((team) => ({
    team,
    leader: leaderLabel(
      t,
      team,
      nameOf({ targetType: 'Employee', targetId: team.leaderEmployeeId }),
    ),
  }));
  const columns = useMemo<ColumnDef<TeamRow>[]>(
    () => [
      {
        header: t(($) => $.page.structure.teams.list.name),
        id: 'name',
        cell: ({ row }) => row.original.team.name,
      },
      {
        header: t(($) => $.page.structure.teams.list.leader),
        id: 'leader',
        cell: ({ row }) => row.original.leader,
      },
      {
        header: t(($) => $.page.structure.teams.list.status),
        id: 'status',
        cell: ({ row }) => statusLabel(t, row.original.team.status),
      },
      ...(canManage
        ? [
            {
              header: () => (
                <span className="sr-only">{t(($) => $.page.structure.teams.list.actions)}</span>
              ),
              id: 'actions',
              cell: ({ row }) => (
                <div className="flex flex-wrap gap-4">
                  <Link
                    aria-label={t(($) => $.page.structure.teams.list.membersLabel, {
                      name: row.original.team.name,
                    })}
                    className="text-primary underline underline-offset-4"
                    to={teamMembersPath(row.original.team.id)}
                  >
                    {t(($) => $.page.structure.teams.list.members)}
                  </Link>
                  <Link
                    aria-label={t(($) => $.page.structure.teams.list.editLabel, {
                      name: row.original.team.name,
                    })}
                    className="text-primary underline underline-offset-4"
                    to={editTeamPath(row.original.team.id)}
                  >
                    {t(($) => $.page.structure.teams.list.edit)}
                  </Link>
                </div>
              ),
            } satisfies ColumnDef<TeamRow>,
          ]
        : []),
    ],
    [t, canManage],
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.structure.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.structure.intro)}</p>
      <StructureTabs />
      <section aria-labelledby={teamsId} className="flex flex-col gap-4">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <h2 className="text-heading font-semibold" id={teamsId}>
            {t(($) => $.page.structure.teams.title)}
          </h2>
          {canManage && (
            <Button asChild>
              <Link to={NEW_TEAM}>
                <Plus aria-hidden="true" />
                {t(($) => $.page.structure.teams.add)}
              </Link>
            </Button>
          )}
        </div>
        <p className="max-w-prose text-muted-foreground">
          {t(($) => $.page.structure.teams.intro)}
        </p>
        {saved !== null && (
          <p className="rounded-card border border-border p-4" role="status">
            {saved.created
              ? t(($) => $.page.structure.teams.created, { name: saved.name })
              : t(($) => $.page.structure.teams.saved, { name: saved.name })}
          </p>
        )}
        {list.isPending && <LoadingRows />}
        {list.isError && (
          <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
        )}
        {list.isSuccess && teams.length === 0 && (
          <EmptyState
            body={t(($) => $.page.structure.teams.empty.body)}
            icon={UsersRound}
            title={t(($) => $.page.structure.teams.empty.title)}
          />
        )}
        {list.isSuccess && teams.length > 0 && (
          <DataTable
            caption={t(($) => $.page.structure.teams.list.caption)}
            columns={columns}
            data={rows}
            getRowId={(row) => row.team.id}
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
              {t(($) => $.page.structure.teams.list.more)}
            </Button>
          </div>
        )}
      </section>
    </section>
  );
}
