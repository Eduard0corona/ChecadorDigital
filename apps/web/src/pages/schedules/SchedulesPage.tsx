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

/** The permission of the writes on the templates (07: POST /work-schedules); reading needs Policy.View, which the route asks for. */
export const MANAGE_PERMISSION = 'Policy.Manage';

/** What the page of a new template leaves to the list when it saves one: its code, for the message of the list. */
export interface CreatedState {
  created: string;
}

function createdCode(state: unknown): string | null {
  return typeof state === 'object' &&
    state !== null &&
    typeof (state as Partial<CreatedState>).created === 'string'
    ? (state as CreatedState).created
    : null;
}

/** The most templates a page of the API holds (07: `limit` from 1 to 200): the list asks for the next page only when the person wants it. */
export const PAGE_SIZE = 200;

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
    queryFn: ({ pageParam, signal }) =>
      workSchedulesList(
        pageParam === null ? { limit: PAGE_SIZE } : { limit: PAGE_SIZE, cursor: pageParam },
        { signal },
      ),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-095, minimal (10 BLK-F1-004: "crear un horario fijo y asignarlo"): the templates of schedule of the tenant with the figures of their last version,
 * computed by the API with the legal parameters in force (RN-045, RN-047), and the way to a new one. Editing a template in use creates a version, and
 * the assignments arrive with the next part of the block.
 */
export function SchedulesPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const created = createdCode(useLocation().state);
  const list = useAllWorkSchedules();
  const schedules = list.data?.pages.flatMap((page) => page.items) ?? [];
  const columns = useMemo<ColumnDef<WorkScheduleSummary>[]>(
    () => [
      {
        header: t('page.schedules.list.code'),
        accessorKey: 'code',
        cell: ({ row }) => <span className="whitespace-nowrap">{row.original.code}</span>,
      },
      { header: t('page.schedules.list.name'), accessorKey: 'name' },
      {
        header: t('page.schedules.list.kind'),
        id: 'kind',
        cell: ({ row }) => kindLabel(t, row.original.kind),
      },
      {
        header: t('page.schedules.list.workdayType'),
        id: 'workdayType',
        cell: ({ row }) =>
          row.original.kind === 'Unscheduled'
            ? t('page.schedules.list.noWorkday')
            : workdayTypeLabel(t, row.original.lastVersion.scheduledWorkdayType),
      },
      {
        header: t('page.schedules.list.weekly'),
        id: 'weekly',
        cell: ({ row }) => (
          <span className="whitespace-nowrap tabular-nums">
            {duration(row.original.lastVersion.weeklyScheduledMinutes)}
          </span>
        ),
      },
      {
        header: t('page.schedules.list.validFrom'),
        id: 'validFrom',
        cell: ({ row }) => (
          <span className="flex flex-wrap items-center gap-2 whitespace-nowrap">
            {formatLocalDate(row.original.lastVersion.validFrom)}
            {row.original.lastVersion.warnings.length > 0 && (
              <span className="text-muted-foreground">{t('page.schedules.list.warnings')}</span>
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
          {t('page.schedules.title')}
        </h1>
        {canManage && (
          <Button asChild>
            <Link to="/configuracion/horarios/nuevo">
              <Plus aria-hidden="true" />
              {t('page.schedules.newSchedule')}
            </Link>
          </Button>
        )}
      </div>
      <p className="max-w-prose text-muted-foreground">{t('page.schedules.intro')}</p>
      {created !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {t('page.schedules.created', { code: created })}
        </p>
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && schedules.length === 0 && (
        <EmptyState
          body={canManage ? t('page.schedules.empty.body') : undefined}
          icon={CalendarDays}
          title={t('page.schedules.empty.title')}
        />
      )}
      {list.isSuccess && schedules.length > 0 && (
        <DataTable
          caption={t('page.schedules.list.caption')}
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
            {t('page.schedules.list.more')}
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
      return t(`page.schedules.kinds.${kind}`);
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
      return t(`page.schedules.workdayTypes.${type}`);
    default:
      return type;
  }
}

function LoadingRows() {
  const { t } = useTranslation();
  return (
    <div aria-busy="true" className="flex flex-col gap-2 rounded-card border border-border p-4">
      <p className="sr-only" role="status">
        {t('state.loading')}
      </p>
      {Array.from({ length: 4 }, (_, index) => (
        <div className="h-8 animate-pulse rounded-field bg-muted" key={index} />
      ))}
    </div>
  );
}
