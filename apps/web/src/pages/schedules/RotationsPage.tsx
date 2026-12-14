import {
  getShiftRotationsListQueryKey,
  shiftRotationsList,
  type ApiProblem,
  type ShiftRotationCrewView,
  type ShiftRotationView,
} from '@jornada/api-client';
import { Button, DataTable, EmptyState, ErrorState, formatLocalDate } from '@jornada/ui-web';
import { useInfiniteQuery, type InfiniteData } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { Plus, Repeat } from 'lucide-react';
import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { pageParams, PAGE_SIZE, type Page } from './paging';
import { LoadingRows, MANAGE_PERMISSION } from './SchedulesPage';
import { SchedulesTabs } from './SchedulesTabs';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The section of the rotations of Horarios. */
export const ROTATIONS = '/configuracion/horarios/rotaciones';

/** The page of a rotation. */
export const rotationPath = (id: string) => `${ROTATIONS}/${encodeURIComponent(id)}`;

/** The page of a new assignment with a crew of a rotation already chosen. */
export const assignRotationPath = (id: string, crew: string) =>
  `/configuracion/horarios/asignaciones/nueva?rotacion=${encodeURIComponent(id)}&cuadrilla=${encodeURIComponent(crew)}`;

/** What the form of a rotation leaves to its page when it saves it: its name and whether it is new, for the message of the page. */
export interface RotationSavedState {
  savedRotation: { name: string; created: boolean };
}

/** What the page of a new assignment leaves to the list when it assigns a rotation: its name, the crew and the target, for the message of the list. */
export interface RotationAssignedState {
  assignedRotation: { name: string; crew: string; target: string };
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

/** The saved rotation of the state of a navigation, or `null`. */
export function rotationSavedOf(state: unknown): RotationSavedState['savedRotation'] | null {
  const saved = isRecord(state) ? state.savedRotation : undefined;
  return isRecord(saved) && typeof saved.name === 'string' && typeof saved.created === 'boolean'
    ? { name: saved.name, created: saved.created }
    : null;
}

/** The message of the list of assignments after a rotation was assigned, or `null` when the state is about something else. */
export function rotationAssignedMessage(state: unknown, t: Translate): string | null {
  const assigned = isRecord(state) ? state.assignedRotation : undefined;
  return isRecord(assigned) &&
    typeof assigned.name === 'string' &&
    typeof assigned.crew === 'string' &&
    typeof assigned.target === 'string'
    ? t(($) => $.page.schedules.rotations.assignment.assigned, {
        name: assigned.name,
        crew: assigned.crew,
        target: assigned.target,
      })
    : null;
}

/** A count of the API, which may come as text (`int32` of the contract, "integer or string"). */
export function countOf(value: number | string): number {
  return typeof value === 'number' ? value : Number(value);
}

/** The status of a rotation in words; one this web does not know yet is shown as the API names it. */
export function rotationStatusLabel(t: Translate, status: string): string {
  switch (status) {
    case 'Active':
    case 'Inactive':
      return t(($) => $.page.schedules.rotations.statuses[status]);
    default:
      return status;
  }
}

/** The crews of a rotation in words: "A (desfase 0), B (desfase 7)". */
export function crewsLabel(t: Translate, crews: readonly ShiftRotationCrewView[]): string {
  return crews
    .map((crew) =>
      t(($) => $.page.schedules.rotations.list.crew, {
        code: crew.crewCode,
        offset: String(crew.offsetDays),
      }),
    )
    .join(', ');
}

/**
 * The rotations of the tenant by name, a page at a time (07: GET /shift-rotations with `cursor`). Its key starts with the key of the list, so saving a
 * rotation, which invalidates that key, reads them again.
 */
function useRotationPages() {
  return useInfiniteQuery<
    Page<ShiftRotationView>,
    ApiProblem,
    InfiniteData<Page<ShiftRotationView>, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: [...getShiftRotationsListQueryKey({ limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) => shiftRotationsList(pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-095, rotations (RF-TUR-003; BLK-F2-003 part 3m-1): the rotations of the tenant with the length of their cycle, their anchor, their crews and their
 * status, and the way to a new one. Each one opens its page, with its cycle, its preview and the assignment of each crew.
 */
export function RotationsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const list = useRotationPages();
  const rotations = useMemo(
    () => list.data?.pages.flatMap((page) => page.items) ?? [],
    [list.data],
  );
  const columns = useMemo<ColumnDef<ShiftRotationView>[]>(
    () => [
      {
        header: t(($) => $.page.schedules.rotations.list.name),
        id: 'name',
        cell: ({ row }) => (
          <Link
            className="text-primary underline underline-offset-4"
            to={rotationPath(row.original.id)}
          >
            {row.original.name}
          </Link>
        ),
      },
      {
        header: t(($) => $.page.schedules.rotations.list.cycle),
        id: 'cycle',
        cell: ({ row }) => (
          <span className="tabular-nums">{String(row.original.cycleLengthDays)}</span>
        ),
      },
      {
        header: t(($) => $.page.schedules.rotations.list.anchor),
        id: 'anchor',
        cell: ({ row }) => (
          <span className="whitespace-nowrap tabular-nums">
            {formatLocalDate(row.original.anchorDate)}
          </span>
        ),
      },
      {
        header: t(($) => $.page.schedules.rotations.list.crews),
        id: 'crews',
        cell: ({ row }) => crewsLabel(t, row.original.crews),
      },
      {
        header: t(($) => $.page.schedules.rotations.list.status),
        id: 'status',
        cell: ({ row }) => (
          <span className="flex flex-wrap items-center gap-2">
            {rotationStatusLabel(t, row.original.status)}
            {(row.original.warnings?.length ?? 0) > 0 && (
              <span className="text-muted-foreground">
                {t(($) => $.page.schedules.rotations.list.warnings)}
              </span>
            )}
          </span>
        ),
      },
    ],
    [t],
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.schedules.title)}
        </h1>
        {canManage && (
          <Button asChild>
            <Link to={`${ROTATIONS}/nueva`}>
              <Plus aria-hidden="true" />
              {t(($) => $.page.schedules.rotations.newRotation)}
            </Link>
          </Button>
        )}
      </div>
      <SchedulesTabs />
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.schedules.rotations.intro)}
      </p>
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && rotations.length === 0 && (
        <EmptyState
          body={canManage ? t(($) => $.page.schedules.rotations.empty.body) : undefined}
          icon={Repeat}
          title={t(($) => $.page.schedules.rotations.empty.title)}
        />
      )}
      {list.isSuccess && rotations.length > 0 && (
        <DataTable
          caption={t(($) => $.page.schedules.rotations.list.caption)}
          columns={columns}
          data={rotations}
          getRowId={(rotation) => rotation.id}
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
            {t(($) => $.page.schedules.rotations.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}
