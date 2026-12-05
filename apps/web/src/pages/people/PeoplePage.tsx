import {
  employeesList,
  getEmployeesListQueryKey,
  type ApiProblem,
  type EmployeeSummary,
  type EmployeesListParams,
} from '@jornada/api-client';
import {
  Button,
  DataTable,
  EmptyState,
  ErrorState,
  FormField,
  controlClasses,
} from '@jornada/ui-web';
import { useInfiniteQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { Plus, Users } from 'lucide-react';
import { useDeferredValue, useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useWorkSites } from '../employers/EmployerRegistrationsPage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE } from '../schedules/paging';
import { useAllDepartments } from '../structure/department';
import { NEW_PERSON, STATUSES, isStatus, personPath, personSavedOf, type Status } from './person';

type Translate = ReturnType<typeof useTranslation>['t'];

/** A worker as the table shows them: the summary of the API, and the names of their work site and department (read apart, so they travel in the row). */
interface PersonRow {
  person: EmployeeSummary;
  workSite: string;
  department: string;
}

/** The filters of the list: the start of a name or a whole number, the status (both when `all`) and the work site (any when empty). */
interface Filters {
  search: string;
  status: Status | 'all';
  workSiteId: string;
}

/** The status of a worker in words; one this web does not know yet is shown as the API names it. */
export function statusLabel(t: Translate, status: string): string {
  return isStatus(status) ? t(($) => $.page.people.statuses[status]) : status;
}

/**
 * The workers of the scope of the person that match the filters, by family name and a page at a time (07: GET /employees with `search`, `status`,
 * `workSiteId` and `cursor`). Its key starts with the key of the list, so registering a worker, which invalidates that key, reads them again.
 */
function usePeople(filters: Filters) {
  const params: EmployeesListParams = {
    ...(filters.search === '' ? {} : { search: filters.search }),
    ...(filters.status === 'all' ? {} : { status: filters.status }),
    ...(filters.workSiteId === '' ? {} : { workSiteId: filters.workSiteId }),
  };
  return useInfiniteQuery<
    Awaited<ReturnType<typeof employeesList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof employeesList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getEmployeesListQueryKey({ ...params, limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) => employeesList(pageParams(params, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-077, the workers (RF-ADM-006): the table of the workers of the scope of the person with their number, name, work site, department, position, how
 * they mark and their status, filtered by a name or number, the status and the work site; and the way to register a new one. Reading the workers asks
 * for Organization.Manage (07: "HR, ADM"); the API keeps to the scope of the person. The table shows only what the summary of the API gives: the manager,
 * the work mode, the account and the agreement of each worker arrive with the reads that give them (see the note of the block).
 */
export function PeoplePage() {
  const { t } = useTranslation();
  const headingId = useId();
  const filtersId = useId();
  const saved = personSavedOf(useLocation().state);
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState<Status | 'all'>('Active');
  const [workSiteId, setWorkSiteId] = useState('');
  const query = useDeferredValue(search.trim());
  const filters: Filters = { search: query, status, workSiteId };
  const list = usePeople(filters);
  const sites = useWorkSites();
  const departments = useAllDepartments();
  const siteNames = new Map(sites.items.map((site) => [site.id, site.name]));
  const departmentNames = new Map(departments.items.map((item) => [item.id, item.name]));
  const filtered = query !== '' || status !== 'Active' || workSiteId !== '';
  // A name not known yet says why instead of showing an identifier: the names are still being read, their reading failed (the error above offers to
  // read them again), or the site or department is no longer listed.
  const nameOf = (
    names: Map<string, string>,
    source: typeof sites.query | typeof departments.query,
    id: string | null,
    unknown: string,
  ) => {
    if (id === null) {
      return t(($) => $.page.people.list.none);
    }

    const name = names.get(id);
    if (name !== undefined) {
      return name;
    }

    if (source.isError) {
      return t(($) => $.page.people.list.unreadName);
    }

    return source.isPending || source.hasNextPage
      ? t(($) => $.page.people.list.loadingName)
      : unknown;
  };
  const rows: PersonRow[] =
    list.data?.pages
      .flatMap((page) => page.items)
      .map((person) => ({
        person,
        workSite: nameOf(
          siteNames,
          sites.query,
          person.workSiteId,
          t(($) => $.page.people.list.unknownSite),
        ),
        department: nameOf(
          departmentNames,
          departments.query,
          person.departmentId,
          t(($) => $.page.people.list.unknownDepartment),
        ),
      })) ?? [];
  const namesFailed = sites.query.isError
    ? sites.query
    : departments.query.isError
      ? departments.query
      : null;

  // The columns change only with the language: the names that arrive later travel in the rows, so the table never mounts its cells again for them.
  const columns = useMemo<ColumnDef<PersonRow>[]>(
    () => [
      {
        header: t(($) => $.page.people.list.number),
        id: 'number',
        cell: ({ row }) =>
          row.original.person.employeeNumber === null ? (
            t(($) => $.page.people.list.none)
          ) : (
            <span className="font-mono">{row.original.person.employeeNumber}</span>
          ),
      },
      {
        header: t(($) => $.page.people.list.name),
        id: 'name',
        // The way to the record of the worker (UX-078).
        cell: ({ row }) => (
          <Link
            className="text-primary underline underline-offset-4"
            to={personPath(row.original.person.id)}
          >
            {row.original.person.displayName}
          </Link>
        ),
      },
      {
        header: t(($) => $.page.people.list.workSite),
        id: 'workSite',
        cell: ({ row }) => row.original.workSite,
      },
      {
        header: t(($) => $.page.people.list.department),
        id: 'department',
        cell: ({ row }) => row.original.department,
      },
      {
        header: t(($) => $.page.people.list.position),
        id: 'position',
        cell: ({ row }) => row.original.person.position ?? t(($) => $.page.people.list.none),
      },
      {
        header: t(($) => $.page.people.list.channel),
        id: 'channel',
        cell: ({ row }) =>
          row.original.person.usesKioskOnly
            ? t(($) => $.page.people.channels.kiosk)
            : t(($) => $.page.people.channels.app),
      },
      {
        header: t(($) => $.page.people.list.status),
        id: 'status',
        cell: ({ row }) => statusLabel(t, row.original.person.status),
      },
    ],
    [t],
  );
  const siteChoices = [...sites.items].sort((a, b) => a.name.localeCompare(b.name, 'es-MX'));

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.people.title)}
        </h1>
        <Button asChild>
          <Link to={NEW_PERSON}>
            <Plus aria-hidden="true" />
            {t(($) => $.page.people.add)}
          </Link>
        </Button>
      </div>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.people.intro)}</p>
      {saved !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {saved.kioskOnly
            ? t(($) => $.page.people.createdKiosk, { name: saved.name })
            : t(($) => $.page.people.created, { name: saved.name })}
        </p>
      )}
      <div aria-labelledby={filtersId} className="flex flex-col gap-2" role="search">
        <h2 className="sr-only" id={filtersId}>
          {t(($) => $.page.people.filters.label)}
        </h2>
        <div className="grid gap-4 sm:grid-cols-3">
          <FormField
            description={t(($) => $.page.people.filters.searchHelp)}
            id="personas-buscar"
            label={t(($) => $.page.people.filters.search)}
          >
            {(control) => (
              <input
                autoComplete="off"
                className={controlClasses}
                onChange={(event) => {
                  setSearch(event.target.value);
                }}
                type="search"
                value={search}
                {...control}
              />
            )}
          </FormField>
          <FormField id="personas-situacion" label={t(($) => $.page.people.filters.status)}>
            {(control) => (
              <select
                className={controlClasses}
                onChange={(event) => {
                  const value = event.target.value;
                  setStatus(isStatus(value) ? value : 'all');
                }}
                value={status}
                {...control}
              >
                {STATUSES.map((item) => (
                  <option key={item} value={item}>
                    {t(($) => $.page.people.filters.statuses[item])}
                  </option>
                ))}
                <option value="all">{t(($) => $.page.people.filters.statuses.all)}</option>
              </select>
            )}
          </FormField>
          <FormField id="personas-centro" label={t(($) => $.page.people.filters.workSite)}>
            {(control) => (
              <select
                className={controlClasses}
                onChange={(event) => {
                  setWorkSiteId(event.target.value);
                }}
                value={workSiteId}
                {...control}
              >
                <option value="">{t(($) => $.page.people.filters.allSites)}</option>
                {siteChoices.map((site) => (
                  <option key={site.id} value={site.id}>
                    {site.name}
                  </option>
                ))}
              </select>
            )}
          </FormField>
        </div>
      </div>
      {namesFailed !== null && (
        <ErrorState
          body={t(($) => $.page.people.namesError.body)}
          onRetry={() => {
            if (sites.query.isError) {
              void sites.query.refetch();
            }

            if (departments.query.isError) {
              void departments.query.refetch();
            }
          }}
          supportCode={namesFailed.error.supportCode}
          title={t(($) => $.page.people.namesError.title)}
        />
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && rows.length === 0 && (
        <EmptyState
          body={
            filtered ? t(($) => $.page.people.noMatch.body) : t(($) => $.page.people.empty.body)
          }
          icon={Users}
          title={
            filtered ? t(($) => $.page.people.noMatch.title) : t(($) => $.page.people.empty.title)
          }
        />
      )}
      {list.isSuccess && rows.length > 0 && (
        <DataTable
          caption={t(($) => $.page.people.list.caption)}
          columns={columns}
          data={rows}
          getRowId={(row) => row.person.id}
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
            {t(($) => $.page.people.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}
