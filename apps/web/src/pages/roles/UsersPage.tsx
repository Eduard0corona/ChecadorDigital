import {
  getUsersListQueryKey,
  usersList,
  type ApiProblem,
  type UsersListParams,
  type UserView,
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
import { UserCog } from 'lucide-react';
import { useDeferredValue, useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE } from '../schedules/paging';
import { membershipLabel, RoleChips } from './RoleChips';
import {
  MEMBERSHIP_STATUSES,
  isMembershipStatus,
  userRolesPath,
  useScopeLabel,
  type MembershipStatus,
  type Scoped,
} from './roles';

/** A person as the table shows them: the view of the API and the words of the scopes of their roles (read apart, so they travel in the row). */
interface UserRow {
  user: UserView;
  scopeLabel: (scoped: Scoped) => string;
}

/**
 * The people of the tenant that match the filters, by name and a page at a time (07: GET /users with `search`, `status` and `cursor`). Its key starts
 * with the key of the list, so a change of roles, which invalidates that key, reads them again.
 */
function useUsers(search: string, status: MembershipStatus | 'all') {
  const params: UsersListParams = {
    ...(search === '' ? {} : { search }),
    ...(status === 'all' ? {} : { status }),
  };
  return useInfiniteQuery<
    Awaited<ReturnType<typeof usersList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof usersList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getUsersListQueryKey({ ...params, limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) => usersList(pageParams(params, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-098, the tab "Usuarios" (RF-ADM-011): the people of the tenant with their roles in force or to come as chips with their scope and days, the state
 * of their membership and whether their account has a second factor (SEC-024). Reading them asks for Role.Manage (07: ADM). The e-mail and the phone
 * never come: the API does not give them. Each person leads to their roles and their history.
 */
export function UsersPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const filtersId = useId();
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState<MembershipStatus | 'all'>('Active');
  const query = useDeferredValue(search.trim());
  const list = useUsers(query, status);
  const scopes = useScopeLabel();
  const filtered = query !== '' || status !== 'Active';
  const rows: UserRow[] =
    list.data?.pages
      .flatMap((page) => page.items)
      .map((user) => ({ user, scopeLabel: scopes.label })) ?? [];

  // The columns change only with the language: the names of the scopes, which arrive later, travel in the rows.
  const columns = useMemo<ColumnDef<UserRow>[]>(
    () => [
      {
        header: t(($) => $.page.roles.list.name),
        id: 'name',
        cell: ({ row }) => (
          <Link
            className="text-primary underline underline-offset-4"
            to={userRolesPath(row.original.user.id)}
          >
            {row.original.user.displayName}
          </Link>
        ),
      },
      {
        header: t(($) => $.page.roles.list.roles),
        id: 'roles',
        cell: ({ row }) => (
          <RoleChips roles={row.original.user.roles} scopeLabel={row.original.scopeLabel} />
        ),
      },
      {
        header: t(($) => $.page.roles.list.status),
        id: 'status',
        cell: ({ row }) => membershipLabel(t, row.original.user.status),
      },
      {
        header: t(($) => $.page.roles.list.mfa),
        id: 'mfa',
        cell: ({ row }) =>
          row.original.user.hasMfa ? t(($) => $.page.roles.mfa.on) : t(($) => $.page.roles.mfa.off),
      },
    ],
    [t],
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.roles.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.roles.intro)}</p>
      <div aria-labelledby={filtersId} className="flex flex-col gap-2" role="search">
        <h2 className="sr-only" id={filtersId}>
          {t(($) => $.page.roles.filters.label)}
        </h2>
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            description={t(($) => $.page.roles.filters.searchHelp)}
            id="roles-buscar"
            label={t(($) => $.page.roles.filters.search)}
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
          <FormField id="roles-estado" label={t(($) => $.page.roles.filters.status)}>
            {(control) => (
              <select
                className={controlClasses}
                onChange={(event) => {
                  const value = event.target.value;
                  setStatus(isMembershipStatus(value) ? value : 'all');
                }}
                value={status}
                {...control}
              >
                {MEMBERSHIP_STATUSES.map((item) => (
                  <option key={item} value={item}>
                    {t(($) => $.page.roles.filters.statuses[item])}
                  </option>
                ))}
                <option value="all">{t(($) => $.page.roles.filters.statuses.all)}</option>
              </select>
            )}
          </FormField>
        </div>
      </div>
      {scopes.failed !== null && (
        <ErrorState
          body={t(($) => $.page.roles.namesError.body)}
          onRetry={scopes.retry}
          supportCode={scopes.failed.error?.supportCode}
          title={t(($) => $.page.roles.namesError.title)}
        />
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && rows.length === 0 && (
        <EmptyState
          body={filtered ? t(($) => $.page.roles.noMatch.body) : t(($) => $.page.roles.empty.body)}
          icon={UserCog}
          title={
            filtered ? t(($) => $.page.roles.noMatch.title) : t(($) => $.page.roles.empty.title)
          }
        />
      )}
      {list.isSuccess && rows.length > 0 && (
        <DataTable
          caption={t(($) => $.page.roles.list.caption)}
          columns={columns}
          data={rows}
          getRowId={(row) => row.user.id}
          height={480}
          rowHeight={56}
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
            {t(($) => $.page.roles.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}
