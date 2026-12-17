import {
  getWorkSchedulesListQueryKey,
  workSchedulesList,
  type ApiProblem,
  type WorkScheduleSummary,
} from '@jornada/api-client';
import { formatDuration } from '@jornada/i18n';
import { Button, DataTable, EmptyState, ErrorState, formatLocalDate } from '@jornada/ui-web';
import { useInfiniteQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { CalendarDays, Plus } from 'lucide-react';
import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { pageParams, PAGE_SIZE } from './paging';
import { SchedulesTabs } from './SchedulesTabs';
import { describeSchedule, readSchedule } from './summary';
import { modeOfKind, newVersionPath, versionSavedOf } from './version';

/** The permission of the writes on the templates (07: POST /work-schedules); reading needs Policy.View, which the route asks for. */
export const MANAGE_PERMISSION = 'Policy.Manage';

/** What the page of a new template leaves to the list when it saves one: its code, for the message of the list, and its id, to assign it. */
export interface CreatedState {
  created: { id: string; code: string };
}

function createdOf(state: unknown): CreatedState['created'] | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const created = (state as { created?: unknown }).created;
  return typeof created === 'object' &&
    created !== null &&
    typeof (created as { id?: unknown }).id === 'string' &&
    typeof (created as { code?: unknown }).code === 'string'
    ? (created as CreatedState['created'])
    : null;
}

/** Minutes of the API, which may come as text (`int32` of the contract, "integer or string"), as a duration; one that is not a count is shown as it came. */
function duration(value: number | string): string {
  const minutes = typeof value === 'number' ? value : Number(value);
  return Number.isInteger(minutes) && minutes >= 0 ? formatDuration(minutes) : String(value);
}

/**
 * The templates of the tenant by name, a page at a time (07: GET /work-schedules with `cursor`). Its key starts with the key of the list, so saving a
 * template, which invalidates that key, reads them again.
 */
function useAllWorkSchedules() {
  return useInfiniteQuery<
    Awaited<ReturnType<typeof workSchedulesList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof workSchedulesList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getWorkSchedulesListQueryKey({ limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) => workSchedulesList(pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-095 (10 BLK-F1-004: "crear un horario fijo y asignarlo"; BLK-F2-003 parts 3m-3 and 3m-4): the templates of schedule of the tenant with their kind,
 * their schedule in words and the figures of their last version, computed by the API with the legal parameters in force (RN-045, RN-047), the way to a
 * new one and, for each template with a schedule, to a new version of it from a day ("editar una plantilla en uso pide fecha efectiva y crea versión").
 * The assignments of the templates are another section of Horarios.
 */
export function SchedulesPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const location = useLocation();
  const created = createdOf(location.state);
  const savedVersion = versionSavedOf(location.state);
  const list = useAllWorkSchedules();
  const schedules = list.data?.pages.flatMap((page) => page.items) ?? [];
  const columns = useMemo<ColumnDef<WorkScheduleSummary>[]>(
    () => [
      {
        header: t(($) => $.page.schedules.list.code),
        accessorKey: 'code',
        cell: ({ row }) => <span className="whitespace-nowrap">{row.original.code}</span>,
      },
      { header: t(($) => $.page.schedules.list.name), accessorKey: 'name' },
      {
        header: t(($) => $.page.schedules.list.kind),
        id: 'kind',
        cell: ({ row }) => kindLabel(t, row.original.kind),
      },
      {
        // The schedule as the definition of the last version says it (the days and their segments, the band and the target of a flexible one).
        header: t(($) => $.page.schedules.list.schedule),
        id: 'schedule',
        cell: ({ row }) => describeSchedule(t, readSchedule(row.original.lastVersion.definition)),
      },
      {
        header: t(($) => $.page.schedules.list.workdayType),
        id: 'workdayType',
        cell: ({ row }) =>
          row.original.kind === 'Unscheduled'
            ? t(($) => $.page.schedules.list.noWorkday)
            : workdayTypeLabel(t, row.original.lastVersion.scheduledWorkdayType),
      },
      {
        header: t(($) => $.page.schedules.list.weekly),
        id: 'weekly',
        cell: ({ row }) => (
          <span className="whitespace-nowrap tabular-nums">
            {duration(row.original.lastVersion.weeklyScheduledMinutes)}
          </span>
        ),
      },
      {
        header: t(($) => $.page.schedules.list.validFrom),
        id: 'validFrom',
        cell: ({ row }) => (
          <span className="flex flex-wrap items-center gap-2 whitespace-nowrap">
            {formatLocalDate(row.original.lastVersion.validFrom)}
            {row.original.lastVersion.warnings.length > 0 && (
              <span className="text-muted-foreground">
                {t(($) => $.page.schedules.list.warnings)}
              </span>
            )}
          </span>
        ),
      },
      // A new version is a write of the templates (07: POST /work-schedules/{workScheduleId}/versions): the way to it is shown to whom may write them,
      // and the API decides. A template without a schedule has nothing to change, and a kind this web does not know is not written here.
      ...(canManage
        ? [
            {
              header: t(($) => $.page.schedules.list.actions),
              id: 'actions',
              cell: ({ row }) =>
                modeOfKind(row.original.kind) === null ? null : (
                  <Link
                    aria-label={t(($) => $.page.schedules.list.newVersionLabel, {
                      code: row.original.code,
                    })}
                    className="whitespace-nowrap text-primary underline underline-offset-4"
                    to={newVersionPath(row.original.id)}
                  >
                    {t(($) => $.page.schedules.list.newVersion)}
                  </Link>
                ),
            } satisfies ColumnDef<WorkScheduleSummary>,
          ]
        : []),
    ],
    [t, canManage],
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.schedules.title)}
        </h1>
        {canManage && (
          <Button asChild>
            <Link to="/configuracion/horarios/nuevo">
              <Plus aria-hidden="true" />
              {t(($) => $.page.schedules.newSchedule)}
            </Link>
          </Button>
        )}
      </div>
      <SchedulesTabs />
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.schedules.intro)}</p>
      {created !== null && (
        <div
          className="flex flex-wrap items-center justify-between gap-2 rounded-card border border-border p-4"
          role="status"
        >
          <p>{t(($) => $.page.schedules.created, { code: created.code })}</p>
          {canManage && (
            <Link
              className="text-primary underline underline-offset-4"
              to={`/configuracion/horarios/asignaciones/nueva?plantilla=${encodeURIComponent(created.id)}`}
            >
              {t(($) => $.page.schedules.assignCreated)}
            </Link>
          )}
        </div>
      )}
      {savedVersion !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.schedules.versioned, {
            number: savedVersion.number,
            code: savedVersion.code,
            date: formatLocalDate(savedVersion.validFrom),
          })}
        </p>
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && schedules.length === 0 && (
        <EmptyState
          body={canManage ? t(($) => $.page.schedules.empty.body) : undefined}
          icon={CalendarDays}
          title={t(($) => $.page.schedules.empty.title)}
        />
      )}
      {list.isSuccess && schedules.length > 0 && (
        <DataTable
          caption={t(($) => $.page.schedules.list.caption)}
          columns={columns}
          data={schedules}
          getRowId={(schedule) => schedule.id}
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
            {t(($) => $.page.schedules.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}

type Translate = ReturnType<typeof useTranslation>['t'];

/** The kind of a template in words; a kind this web does not know yet is shown as the API names it. */
export function kindLabel(t: Translate, kind: string): string {
  switch (kind) {
    case 'Fixed':
    case 'WeeklyVariable':
    case 'Flexible':
    case 'Unscheduled':
      return t(($) => $.page.schedules.kinds[kind]);
    default:
      return kind;
  }
}

/** The type of workday of RN-045 in words ("Diurna"); one this web does not know yet is shown as the API names it. */
export function workdayTypeLabel(t: Translate, type: string): string {
  switch (type) {
    case 'Day':
    case 'Night':
    case 'Mixed':
      return t(($) => $.page.schedules.workdayTypes[type]);
    default:
      return type;
  }
}

/** The rows of a list while it is read. */
export function LoadingRows() {
  const { t } = useTranslation();
  return (
    <div aria-busy="true" className="flex flex-col gap-2 rounded-card border border-border p-4">
      <p className="sr-only" role="status">
        {t(($) => $.state.loading)}
      </p>
      {Array.from({ length: 4 }, (_, index) => (
        <div className="h-8 animate-pulse rounded-field bg-muted" key={index} />
      ))}
    </div>
  );
}
