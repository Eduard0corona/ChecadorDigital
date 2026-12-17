import {
  getShiftOverridesListQueryKey,
  shiftOverridesList,
  type ApiProblem,
  type ShiftOverrideView,
} from '@jornada/api-client';
import {
  Button,
  DataTable,
  EmptyState,
  ErrorState,
  FormField,
  controlClasses,
  formatLocalDate,
} from '@jornada/ui-web';
import { useInfiniteQuery, type InfiniteData } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { CalendarClock, Plus } from 'lucide-react';
import { useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { WorkerSearch } from '../policies/WorkerSearch';
import {
  dayOf,
  isWorkdayDate,
  NEW_OVERRIDE,
  OVERRIDE_MANAGE,
  overrideState,
  overrideStateOf,
  readOverrideDefinition,
  type OverrideWorker,
} from './override';
import { pageParams, PAGE_SIZE, type Page } from './paging';
import { REST } from './rotation';
import { LoadingRows } from './SchedulesPage';
import { SchedulesTabs } from './SchedulesTabs';
import { describePosition, useShiftCatalogue, type ShiftCatalogue } from './shifts';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The ids of the controls of the page. */
const ids = {
  search: 'cambios-buscar',
  results: 'cambios-trabajador',
  from: 'cambios-desde',
  to: 'cambios-hasta',
} as const;

/** A day in words with its day of the week: "Miércoles 06/01/2027". */
function overrideDayLabel(t: Translate, date: string): string {
  return t(($) => $.page.schedules.overrides.list.day, {
    day: t(($) => $.page.schedules.days[dayOf(date)]),
    date: formatLocalDate(date),
  });
}

/**
 * What a change schedules in words: "Descanso", or the template and the day with its hours ("OFICINA · Lunes, 09:00 a 18:00"); while the templates are
 * read, the day and that its template is being read, and when they cannot be read (07: GET /work-schedules needs `Policy.View`), the day and that its
 * template is not available.
 */
function definitionLabel(t: Translate, value: unknown, catalogue: ShiftCatalogue): string {
  const position = readOverrideDefinition(value);
  if (position === null) {
    return t(($) => $.page.schedules.overrides.list.unreadable);
  }

  if (position === REST || catalogue.query.isSuccess) {
    return describePosition(t, position, catalogue);
  }

  const day = t(($) => $.page.schedules.days[position.day]);
  return catalogue.query.isError
    ? t(($) => $.page.schedules.overrides.list.unavailable, { day })
    : t(($) => $.page.schedules.overrides.list.loadingShift, { day });
}

/**
 * UX-095, changes of shift by date (RF-TUR-003 CA2, RN-040 step 1; BLK-F2-003 part 3m-2): the person finds a worker and sees their changes by date (07:
 * GET /employees/{employeeId}/shift-overrides, `ShiftOverride.View` within the scope of the person), each with what it schedules, the holiday it
 * designates to be worked (art. 75) and its reason, and the way to a new one (`ShiftOverride.Manage`). The worker search reads the summaries of the
 * workers only (07: GET /employees, name and number).
 */
export function ShiftOverridesPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(OVERRIDE_MANAGE);
  const passed = overrideStateOf(useLocation().state);
  const [worker, setWorker] = useState<OverrideWorker | null>(passed?.worker ?? null);
  const saved =
    passed?.savedDate !== undefined && worker?.id === passed.worker.id ? passed.savedDate : null;

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.schedules.title)}
        </h1>
        {canManage && (
          <Button asChild>
            <Link state={worker === null ? undefined : overrideState(worker)} to={NEW_OVERRIDE}>
              <Plus aria-hidden="true" />
              {t(($) => $.page.schedules.overrides.newOverride)}
            </Link>
          </Button>
        )}
      </div>
      <SchedulesTabs />
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.schedules.overrides.intro)}
      </p>
      {saved !== null && worker !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.schedules.overrides.saved, {
            name: worker.label,
            date: formatLocalDate(saved),
          })}
        </p>
      )}
      <div className="max-w-3xl">
        <WorkerSearch
          ids={ids}
          initial={passed?.worker}
          onSelect={setWorker}
          selected={worker?.id ?? ''}
        />
      </div>
      {worker !== null && <Overrides canManage={canManage} key={worker.id} worker={worker} />}
    </section>
  );
}

/** The dates of the list as written; each one is sent once it is a date the API reads, and the last one not before the first. */
function useRange() {
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const fromError = from !== '' && !isWorkdayDate(from);
  const toError = to !== '' && !isWorkdayDate(to);
  const rangeError = !fromError && !toError && from !== '' && to !== '' && to < from;
  return {
    from,
    to,
    setFrom,
    setTo,
    fromError,
    toError,
    rangeError,
    params:
      fromError || toError || rangeError
        ? null
        : { ...(from === '' ? {} : { from }), ...(to === '' ? {} : { to }) },
  };
}

/**
 * The changes of a worker by date, a page at a time (07 §1.5: `from` and `to` included, `cursor`). Its key starts with the key of the list of the worker,
 * so a new change, which invalidates that key, reads them again.
 */
function useOverridePages(employeeId: string, params: { from?: string; to?: string } | null) {
  return useInfiniteQuery<
    Page<ShiftOverrideView>,
    ApiProblem,
    InfiniteData<Page<ShiftOverrideView>, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: [
      ...getShiftOverridesListQueryKey(employeeId, { ...params, limit: PAGE_SIZE }),
      'pages',
    ],
    queryFn: ({ pageParam, signal }) =>
      shiftOverridesList(employeeId, pageParams(params ?? {}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
    enabled: params !== null,
  });
}

function Overrides({ worker, canManage }: { worker: OverrideWorker; canManage: boolean }) {
  const { t } = useTranslation();
  const headingId = useId();
  const range = useRange();
  const list = useOverridePages(worker.id, range.params);
  const asked = range.params !== null;
  const catalogue = useShiftCatalogue();
  const overrides = useMemo(
    () => list.data?.pages.flatMap((page) => page.items) ?? [],
    [list.data],
  );
  const columns: ColumnDef<ShiftOverrideView>[] = [
    {
      header: t(($) => $.page.schedules.overrides.list.date),
      id: 'date',
      cell: ({ row }) => (
        <span className="whitespace-nowrap tabular-nums">
          {overrideDayLabel(t, row.original.workdayDate)}
        </span>
      ),
    },
    {
      header: t(($) => $.page.schedules.overrides.list.shift),
      id: 'shift',
      cell: ({ row }) => definitionLabel(t, row.original.definition, catalogue),
    },
    {
      header: t(($) => $.page.schedules.overrides.list.holiday),
      id: 'holiday',
      cell: ({ row }) =>
        row.original.isHolidayWorkDesignation
          ? t(($) => $.page.schedules.overrides.list.designated)
          : '',
    },
    {
      header: t(($) => $.page.schedules.overrides.list.reason),
      id: 'reason',
      cell: ({ row }) =>
        row.original.reason ?? (
          <span className="text-muted-foreground">
            {t(($) => $.page.schedules.overrides.list.noReason)}
          </span>
        ),
    },
  ];

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h2 className="text-label font-semibold" id={headingId}>
        {t(($) => $.page.schedules.overrides.list.title, { name: worker.label })}
      </h2>
      <fieldset aria-describedby={`${ids.from}-help`} className="flex flex-col gap-2">
        <legend className="mb-1 text-label font-medium">
          {t(($) => $.page.schedules.overrides.list.filters)}
        </legend>
        <p className="text-note text-muted-foreground" id={`${ids.from}-help`}>
          {t(($) => $.page.schedules.overrides.list.filtersHelp)}
        </p>
        <div className="grid max-w-xl gap-4 sm:grid-cols-2">
          <FormField
            error={
              range.fromError ? t(($) => $.page.schedules.overrides.list.dateError) : undefined
            }
            id={ids.from}
            label={t(($) => $.page.schedules.overrides.list.from)}
          >
            {(control) => (
              <input
                className={controlClasses}
                onChange={(event) => {
                  range.setFrom(event.target.value);
                }}
                type="date"
                value={range.from}
                {...control}
              />
            )}
          </FormField>
          <FormField
            error={
              range.toError
                ? t(($) => $.page.schedules.overrides.list.dateError)
                : range.rangeError
                  ? t(($) => $.page.schedules.overrides.list.rangeError)
                  : undefined
            }
            id={ids.to}
            label={t(($) => $.page.schedules.overrides.list.to)}
          >
            {(control) => (
              <input
                className={controlClasses}
                onChange={(event) => {
                  range.setTo(event.target.value);
                }}
                type="date"
                value={range.to}
                {...control}
              />
            )}
          </FormField>
        </div>
      </fieldset>
      {/* While a date is not valid, nothing is asked for and nothing is shown: not even the changes read without it. */}
      {asked && list.isPending && <LoadingRows />}
      {asked && list.isError && (
        <ListFailure failure={list.error} onRetry={() => void list.refetch()} />
      )}
      {asked && list.isSuccess && overrides.length === 0 && (
        <EmptyState
          body={canManage ? t(($) => $.page.schedules.overrides.empty.body) : undefined}
          icon={CalendarClock}
          title={t(($) => $.page.schedules.overrides.empty.title)}
        />
      )}
      {asked && list.isSuccess && overrides.length > 0 && (
        <DataTable
          caption={t(($) => $.page.schedules.overrides.list.caption, { name: worker.label })}
          columns={columns}
          data={overrides}
          getRowId={(override) => override.id}
          height={480}
        />
      )}
      {asked && list.hasNextPage && (
        <div>
          <Button
            aria-busy={list.isFetchingNextPage}
            disabled={list.isFetchingNextPage}
            onClick={() => void list.fetchNextPage()}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.schedules.overrides.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}

/**
 * What the API refused of the list, in words where the page knows the reason (07: 404 of a worker that does not exist or is outside the scope of the
 * person, which look the same; 403 without `ShiftOverride.View`); otherwise the standard error with a way to retry.
 */
function ListFailure({ failure, onRetry }: { failure: ApiProblem; onRetry: () => void }) {
  const { t } = useTranslation();
  if (failure.status === 404 || failure.status === 403) {
    const known = failure.status === 404 ? 'notFound' : 'forbidden';
    return (
      <ErrorState
        body={t(($) => $.page.schedules.overrides.list[known].body)}
        supportCode={failure.supportCode}
        title={t(($) => $.page.schedules.overrides.list[known].title)}
      />
    );
  }

  return <ErrorState onRetry={onRetry} supportCode={failure.supportCode} />;
}
