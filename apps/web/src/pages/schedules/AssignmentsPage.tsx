import {
  getScheduleAssignmentsListQueryKey,
  scheduleAssignmentsList,
  type ApiProblem,
  type ScheduleAssignmentView,
} from '@jornada/api-client';
import {
  Button,
  DataTable,
  EmptyState,
  ErrorState,
  addDays,
  formatLocalDate,
} from '@jornada/ui-web';
import { useInfiniteQuery, type InfiniteData } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { CalendarRange, Plus } from 'lucide-react';
import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { pageParams, PAGE_SIZE, type Page } from './paging';
import { rotationAssignedMessage } from './RotationsPage';
import { LoadingRows, MANAGE_PERMISSION } from './SchedulesPage';
import { SchedulesTabs } from './SchedulesTabs';
import { levelLabel, useEveryWorkSchedule, useTargetNames, type TargetName } from './targets';

/** What the pages of a new assignment or of an end leave to the list: what they did, for its message. */
export type AssignmentsState =
  | { assigned: { code: string; target: string } }
  | { ended: { code: string; lastDay: string } }
  | { ended: { crew: string; lastDay: string } };

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

function messageOf(state: unknown, t: ReturnType<typeof useTranslation>['t']): string | null {
  if (!isRecord(state)) {
    return null;
  }

  const { assigned, ended } = state;
  if (
    isRecord(assigned) &&
    typeof assigned.code === 'string' &&
    typeof assigned.target === 'string'
  ) {
    return t(($) => $.page.schedules.assignments.assigned, {
      code: assigned.code,
      target: assigned.target,
    });
  }

  if (isRecord(ended) && typeof ended.code === 'string' && typeof ended.lastDay === 'string') {
    return t(($) => $.page.schedules.assignments.ended, {
      code: ended.code,
      date: formatLocalDate(ended.lastDay),
    });
  }

  // An assignment of a rotation has no template: its message names the crew, as its confirmation does (MINOR of #408).
  if (isRecord(ended) && typeof ended.crew === 'string' && typeof ended.lastDay === 'string') {
    return t(($) => $.page.schedules.assignments.endedRotation, {
      crew: ended.crew,
      date: formatLocalDate(ended.lastDay),
    });
  }

  return null;
}

/** The last day an assignment covers: the day before its end, which the API gives as the first day it no longer covers (half-open, 06 §5.1). */
export function lastDayOf(validTo: string): string {
  return addDays(validTo, -1);
}

/**
 * The assignments of the tenant by their first day, a page at a time (07: GET /schedule-assignments with `cursor`). Its key starts with the key of the
 * list, so a new assignment or an end, which invalidate that key, read them again.
 */
function useAssignmentPages() {
  return useInfiniteQuery<
    Page<ScheduleAssignmentView>,
    ApiProblem,
    InfiniteData<Page<ScheduleAssignmentView>, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: [...getScheduleAssignmentsListQueryKey({ limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      scheduleAssignmentsList(pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-095, minimal (10 BLK-F1-004: "crear un horario fijo y asignarlo"): which template applies to whom and from when (RF-TUR-010). Each assignment shows
 * its level, the name of its target, its template and the days it covers; the most specific level wins on a day (RN-040), which the API resolves. An
 * assignment is never edited: it ends, and another one starts.
 */
export function AssignmentsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const state: unknown = useLocation().state;
  const message = rotationAssignedMessage(state, t) ?? messageOf(state, t);
  const list = useAssignmentPages();
  const assignments = useMemo(
    () => list.data?.pages.flatMap((page) => page.items) ?? [],
    [list.data],
  );
  const nameOf = useTargetNames(assignments);
  const schedules = useEveryWorkSchedule();
  const scheduleOf = (assignment: ScheduleAssignmentView): TargetName => {
    if (assignment.workScheduleId === null) {
      // An assignment of a rotation (BLK-F2-003 part 3e) names its crew; the screens of the rotations come later.
      return t(($) => $.page.schedules.assignments.list.rotation, {
        crew: assignment.crewCode ?? '',
      });
    }

    const schedule = schedules.items.find((item) => item.id === assignment.workScheduleId);
    if (schedule !== undefined) {
      return `${schedule.code} · ${schedule.name}`;
    }

    // Still on its way while a page may hold it; a list that failed has no name to wait for.
    return !schedules.query.isError && (schedules.query.isPending || schedules.query.hasNextPage)
      ? undefined
      : null;
  };
  const targetOf = (assignment: ScheduleAssignmentView): TargetName =>
    assignment.targetType === 'Tenant'
      ? t(($) => $.page.schedules.assignments.levels.Tenant)
      : nameOf(assignment);
  const columns: ColumnDef<ScheduleAssignmentView>[] = [
    {
      header: t(($) => $.page.schedules.assignments.list.level),
      id: 'level',
      cell: ({ row }) => levelLabel(t, row.original.targetType),
    },
    {
      header: t(($) => $.page.schedules.assignments.list.target),
      id: 'target',
      cell: ({ row }) => (
        <Name
          name={targetOf(row.original)}
          unknown={t(($) => $.page.schedules.assignments.list.unknownTarget)}
        />
      ),
    },
    {
      header: t(($) => $.page.schedules.assignments.list.schedule),
      id: 'schedule',
      cell: ({ row }) => (
        <Name
          name={scheduleOf(row.original)}
          unknown={t(($) => $.page.schedules.assignments.list.unknownSchedule)}
        />
      ),
    },
    {
      header: t(($) => $.page.schedules.assignments.list.from),
      id: 'from',
      cell: ({ row }) => (
        <span className="whitespace-nowrap tabular-nums">
          {formatLocalDate(row.original.validFrom)}
        </span>
      ),
    },
    {
      header: t(($) => $.page.schedules.assignments.list.to),
      id: 'to',
      cell: ({ row }) => (
        <span className="whitespace-nowrap tabular-nums">
          {row.original.validTo === null
            ? t(($) => $.page.schedules.assignments.list.noEnd)
            : formatLocalDate(lastDayOf(row.original.validTo))}
        </span>
      ),
    },
    ...(canManage
      ? [
          {
            header: t(($) => $.page.schedules.assignments.list.actions),
            id: 'actions',
            cell: ({ row }: { row: { original: ScheduleAssignmentView } }) => (
              <Link
                aria-label={t(($) => $.page.schedules.assignments.list.endLabel, {
                  schedule:
                    scheduleOf(row.original) ??
                    t(($) => $.page.schedules.assignments.list.unknownSchedule),
                  target:
                    targetOf(row.original) ??
                    t(($) => $.page.schedules.assignments.list.unknownTarget),
                })}
                className="text-primary underline underline-offset-4"
                to={`/configuracion/horarios/asignaciones/${row.original.id}/terminar`}
              >
                {t(($) => $.page.schedules.assignments.list.end)}
              </Link>
            ),
          } satisfies ColumnDef<ScheduleAssignmentView>,
        ]
      : []),
  ];

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.schedules.title)}
        </h1>
        {canManage && (
          <Button asChild>
            <Link to="/configuracion/horarios/asignaciones/nueva">
              <Plus aria-hidden="true" />
              {t(($) => $.page.schedules.assignments.newAssignment)}
            </Link>
          </Button>
        )}
      </div>
      <SchedulesTabs />
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.schedules.assignments.intro)}
      </p>
      {message !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {message}
        </p>
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && assignments.length === 0 && (
        <EmptyState
          body={canManage ? t(($) => $.page.schedules.assignments.empty.body) : undefined}
          icon={CalendarRange}
          title={t(($) => $.page.schedules.assignments.empty.title)}
        />
      )}
      {list.isSuccess && assignments.length > 0 && (
        <DataTable
          caption={t(($) => $.page.schedules.assignments.list.caption)}
          columns={columns}
          data={assignments}
          getRowId={(assignment) => assignment.id}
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
            {t(($) => $.page.schedules.assignments.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}

/** A name that may still be on its way (a short placeholder) or that cannot be read (the reason, muted). */
function Name({ name, unknown }: { name: TargetName; unknown: string }) {
  const { t } = useTranslation();
  if (name === undefined) {
    return <span className="text-muted-foreground">{t(($) => $.state.loading)}</span>;
  }

  return name === null ? <span className="text-muted-foreground">{unknown}</span> : <>{name}</>;
}
