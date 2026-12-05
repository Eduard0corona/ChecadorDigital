import {
  employersDeactivate,
  employersList,
  getEmployersGetQueryKey,
  getEmployersListQueryKey,
  type ApiProblem,
  type EmployerView,
} from '@jornada/api-client';
import { Button, DataTable, EmptyState, ErrorState } from '@jornada/ui-web';
import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { Building2, Plus } from 'lucide-react';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE } from '../schedules/paging';
import {
  EMPLOYERS,
  MANAGE_PERMISSION,
  editPath,
  isJurisdiction,
  isPersonType,
  registrationsPath,
  savedOf,
} from './employer';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The type of person in words; one this web does not know yet is shown as the API names it. */
function personTypeLabel(t: Translate, value: string): string {
  return isPersonType(value) ? t(($) => $.page.employers.personTypes[value]) : value;
}

/** The jurisdiction in words; one this web does not know yet is shown as the API names it. */
function jurisdictionLabel(t: Translate, value: string): string {
  return isJurisdiction(value) ? t(($) => $.page.employers.jurisdictions[value]) : value;
}

/** The state of an employer in words; one this web does not know yet is shown as the API names it. */
function statusLabel(t: Translate, status: string): string {
  return status === 'Active' || status === 'Inactive'
    ? t(($) => $.page.employers.statuses[status])
    : status;
}

/**
 * The employers of the tenant by name, a page at a time (07: GET /employers with `cursor`), active and inactive. Its key starts with the key of the
 * list, so saving or deactivating one, which invalidate that key, read them again.
 */
function useEmployers() {
  return useInfiniteQuery<
    Awaited<ReturnType<typeof employersList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof employersList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getEmployersListQueryKey({ limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) => employersList(pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-091, the employers of the tenant (RF-ADM-002): each with its RFC, its type of person, its jurisdiction and its state, and, for the administrator,
 * the way to a new one, to change one and to deactivate it. An employer is never deleted (RF-ADM-002 CA2): the API has no DELETE, and the screen
 * offers only the deactivation, which keeps its workers, its registrations and its history.
 */
export function EmployersPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const saved = savedOf(useLocation().state);
  const [deactivated, setDeactivated] = useState<string | null>(null);
  const [chosen, setChosen] = useState<EmployerView | null>(null);
  const list = useEmployers();
  const employers = list.data?.pages.flatMap((page) => page.items) ?? [];
  const message =
    deactivated !== null
      ? t(($) => $.page.employers.deactivated, { name: deactivated })
      : saved !== null
        ? saved.created
          ? t(($) => $.page.employers.created, { name: saved.name })
          : t(($) => $.page.employers.saved, { name: saved.name })
        : null;

  const columns: ColumnDef<EmployerView>[] = [
    { header: t(($) => $.page.employers.list.legalName), accessorKey: 'legalName' },
    {
      header: t(($) => $.page.employers.list.rfc),
      id: 'rfc',
      cell: ({ row }) => <span className="font-mono">{row.original.rfc}</span>,
    },
    {
      header: t(($) => $.page.employers.list.personType),
      id: 'personType',
      cell: ({ row }) => personTypeLabel(t, row.original.personType),
    },
    {
      header: t(($) => $.page.employers.list.jurisdiction),
      id: 'jurisdiction',
      cell: ({ row }) => jurisdictionLabel(t, row.original.jurisdiction),
    },
    {
      header: t(($) => $.page.employers.list.status),
      id: 'status',
      cell: ({ row }) => statusLabel(t, row.original.status),
    },
    {
      header: t(($) => $.page.employers.list.actions),
      id: 'actions',
      cell: ({ row }) => (
        <div className="flex flex-wrap items-center gap-3">
          <Link
            aria-label={t(($) => $.page.employers.list.registrationsLabel, {
              name: row.original.legalName,
            })}
            className="text-primary underline underline-offset-4"
            to={registrationsPath(row.original.id)}
          >
            {t(($) => $.page.employers.list.registrations)}
          </Link>
          {canManage && (
            <Link
              aria-label={t(($) => $.page.employers.list.editLabel, {
                name: row.original.legalName,
              })}
              className="text-primary underline underline-offset-4"
              to={editPath(row.original.id)}
            >
              {t(($) => $.page.employers.list.edit)}
            </Link>
          )}
          {canManage && row.original.status === 'Active' && (
            <Button
              aria-label={t(($) => $.page.employers.list.deactivateLabel, {
                name: row.original.legalName,
              })}
              onClick={() => {
                setDeactivated(null);
                setChosen(row.original);
              }}
              type="button"
              variant="link"
            >
              {t(($) => $.page.employers.list.deactivate)}
            </Button>
          )}
        </div>
      ),
    },
  ];

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.employers.title)}
        </h1>
        {canManage && (
          <Button asChild>
            <Link to={`${EMPLOYERS}/nueva`}>
              <Plus aria-hidden="true" />
              {t(($) => $.page.employers.add)}
            </Link>
          </Button>
        )}
      </div>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.employers.intro)}</p>
      {message !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {message}
        </p>
      )}
      {chosen !== null && (
        <Deactivate
          employer={chosen}
          key={chosen.id}
          onCancel={() => {
            setChosen(null);
          }}
          onDone={(name) => {
            setChosen(null);
            setDeactivated(name);
          }}
        />
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && employers.length === 0 && (
        <EmptyState
          body={t(($) => $.page.employers.empty.body)}
          icon={Building2}
          title={t(($) => $.page.employers.empty.title)}
        />
      )}
      {list.isSuccess && employers.length > 0 && (
        <DataTable
          caption={t(($) => $.page.employers.list.caption)}
          columns={columns}
          data={employers}
          getRowId={(employer) => employer.id}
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
            {t(($) => $.page.employers.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}

/** What the API answered to a deactivation that the panel shows in its place. */
type Failure = { kind: 'changed' } | { kind: 'notFound' } | { kind: 'other'; problem: ApiProblem };

/**
 * The confirmation of a deactivation (07: POST /employers/{employerId}/deactivate) with the ETag of the employer as the list read it (07 §1.6: If-Match),
 * so an employer changed by someone else in between is not deactivated blind. The panel takes the focus when it opens, so a keyboard or a screen reader
 * lands on the question.
 */
function Deactivate({
  employer,
  onCancel,
  onDone,
}: {
  employer: EmployerView;
  onCancel: () => void;
  onDone: (name: string) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
  }, []);

  const readAgain = () => queryClient.invalidateQueries({ queryKey: getEmployersListQueryKey() });
  const deactivate = useMutation<EmployerView, ApiProblem, EmployerView>({
    mutationFn: (chosen) =>
      employersDeactivate(chosen.id, { headers: { 'If-Match': chosen.etag } }),
    onSuccess: async (done) => {
      queryClient.setQueryData(getEmployersGetQueryKey(done.id), done);
      await readAgain();
      onDone(done.legalName);
    },
    onError: async (error) => {
      if (error.status === 412 || error.status === 404) {
        setFailure({ kind: error.status === 412 ? 'changed' : 'notFound' });
        await readAgain();
        return;
      }

      setFailure({ kind: 'other', problem: error });
    },
  });

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {t(($) => $.page.employers.deactivate.title, { name: employer.legalName })}
      </h2>
      <p className="max-w-prose">{t(($) => $.page.employers.deactivate.body)}</p>
      {failure?.kind === 'changed' && (
        <p role="alert">{t(($) => $.page.employers.deactivate.changed)}</p>
      )}
      {failure?.kind === 'notFound' && (
        <p role="alert">{t(($) => $.page.employers.deactivate.notFound)}</p>
      )}
      {failure?.kind === 'other' &&
        (failure.problem.status === 403 ? (
          <ErrorState
            body={t(($) => $.page.employers.deactivate.forbidden.body)}
            supportCode={failure.problem.supportCode}
            title={t(($) => $.page.employers.deactivate.forbidden.title)}
          />
        ) : (
          <ErrorState supportCode={failure.problem.supportCode} />
        ))}
      <div className="flex flex-wrap gap-2">
        {failure?.kind !== 'changed' && failure?.kind !== 'notFound' && (
          <Button
            aria-busy={deactivate.isPending}
            disabled={deactivate.isPending}
            onClick={() => {
              setFailure(null);
              deactivate.mutate(employer);
            }}
            type="button"
          >
            {t(($) => $.page.employers.deactivate.confirm)}
          </Button>
        )}
        <Button onClick={onCancel} type="button" variant="outline">
          {t(($) => $.page.employers.deactivate.cancel)}
        </Button>
      </div>
    </section>
  );
}
