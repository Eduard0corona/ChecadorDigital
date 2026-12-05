import {
  employerRegistrationsDeactivate,
  employerRegistrationsList,
  getEmployerRegistrationsListQueryKey,
  getWorkSitesListQueryKey,
  workSitesList,
  type ApiProblem,
  type EmployerRegistrationView,
  type EmployerView,
  type WorkSiteView,
} from '@jornada/api-client';
import { Button, DataTable, EmptyState, ErrorState } from '@jornada/ui-web';
import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { FileBadge, Plus } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useParams } from 'react-router';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useHoldsOverOthers } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import {
  EMPLOYERS,
  MANAGE_PERMISSION,
  registrationSavedOf,
  registrationsPath,
  useEmployer,
} from './employer';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The state of a registration in words; one this web does not know yet is shown as the API names it. */
function statusLabel(t: Translate, status: string): string {
  return status === 'Active' || status === 'Inactive'
    ? t(($) => $.page.employers.registrations.statuses[status])
    : status;
}

/**
 * The registrations of an employer by number, a page at a time (07: GET /employers/{employerId}/registrations with `cursor`), active and inactive. Its
 * key starts with the key of the list, so adding or deactivating one, which invalidate that key, read them again.
 */
function useRegistrations(employerId: string) {
  return useInfiniteQuery<
    Awaited<ReturnType<typeof employerRegistrationsList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof employerRegistrationsList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getEmployerRegistrationsListQueryKey(employerId, { limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      employerRegistrationsList(employerId, pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * Every work site of the tenant (07: GET /work-sites, all its pages), active and inactive: the list names the site of each registration, and the form
 * offers the active ones where the employer operates.
 */
export function useWorkSites() {
  return usePages<WorkSiteView>({
    queryKey: [...getWorkSitesListQueryKey({ limit: PAGE_SIZE }), 'all'],
    fetchPage: (cursor, signal) => workSitesList(pageParams({}, cursor), { signal }),
  });
}

/**
 * UX-091, the registrations of an employer with the IMSS (RF-ADM-002): each with its number, the work site it is of (or the whole employer) and its
 * state, and, for the administrator, the way to a new one and to deactivate one. A registration is never deleted: the API has no DELETE, and the
 * screen offers only the deactivation. An inactive employer takes no new registration (the API answers 409), so the screen does not offer it.
 */
export function EmployerRegistrationsPage() {
  const { t } = useTranslation();
  const { employerId = '' } = useParams();
  const employer = useEmployer(employerId);

  if (employer.isPending) {
    return (
      <section className="flex flex-col gap-4">
        <LoadingRows />
      </section>
    );
  }

  if (employer.isError) {
    return (
      <section className="flex flex-col gap-4">
        {employer.error.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.employers.registrations.form.notFound)}
          </p>
        ) : (
          <ErrorState
            onRetry={() => void employer.refetch()}
            supportCode={employer.error.supportCode}
          />
        )}
        <BackToEmployers />
      </section>
    );
  }

  return <Registrations employer={employer.data} />;
}

export function BackToEmployers() {
  const { t } = useTranslation();
  return (
    <div>
      <Link className="text-primary underline underline-offset-4" to={EMPLOYERS}>
        {t(($) => $.page.employers.registrations.back)}
      </Link>
    </div>
  );
}

function Registrations({ employer }: { employer: EmployerView }) {
  const { t } = useTranslation();
  const headingId = useId();
  const canManage = useHoldsOverOthers(MANAGE_PERMISSION);
  const added = registrationSavedOf(useLocation().state);
  const [deactivated, setDeactivated] = useState<string | null>(null);
  const [chosen, setChosen] = useState<EmployerRegistrationView | null>(null);
  const list = useRegistrations(employer.id);
  const sites = useWorkSites();
  const siteNames = useMemo(
    () => new Map(sites.items.map((site) => [site.id, site.name])),
    [sites.items],
  );
  const registrations = list.data?.pages.flatMap((page) => page.items) ?? [];
  const active = employer.status === 'Active';
  const message =
    deactivated !== null
      ? t(($) => $.page.employers.registrations.deactivated, { number: deactivated })
      : added !== null
        ? t(($) => $.page.employers.registrations.added, { number: added })
        : null;

  const siteOf = (workSiteId: string | null) => {
    if (workSiteId === null) {
      return t(($) => $.page.employers.registrations.list.wholeEmployer);
    }

    // A name not known yet says why instead of showing an identifier: the sites are still being read, their reading failed (the error above offers to
    // read them again), or the site is no longer listed.
    const name = siteNames.get(workSiteId);
    if (name !== undefined) {
      return name;
    }

    if (sites.query.isError) {
      return t(($) => $.page.employers.registrations.list.unreadSite);
    }

    return sites.query.isPending || sites.query.hasNextPage
      ? t(($) => $.page.employers.registrations.list.loadingSite)
      : t(($) => $.page.employers.registrations.list.unknownSite);
  };

  const columns: ColumnDef<EmployerRegistrationView>[] = [
    {
      header: t(($) => $.page.employers.registrations.list.number),
      id: 'number',
      cell: ({ row }) => <span className="font-mono">{row.original.registrationNumber}</span>,
    },
    {
      header: t(($) => $.page.employers.registrations.list.workSite),
      id: 'workSite',
      cell: ({ row }) => siteOf(row.original.workSiteId),
    },
    {
      header: t(($) => $.page.employers.registrations.list.status),
      id: 'status',
      cell: ({ row }) => statusLabel(t, row.original.status),
    },
    ...(canManage
      ? [
          {
            header: t(($) => $.page.employers.registrations.list.actions),
            id: 'actions',
            cell: ({ row }: { row: { original: EmployerRegistrationView } }) =>
              row.original.status === 'Active' ? (
                <Button
                  aria-label={t(($) => $.page.employers.registrations.list.deactivateLabel, {
                    number: row.original.registrationNumber,
                  })}
                  onClick={() => {
                    setDeactivated(null);
                    setChosen(row.original);
                  }}
                  type="button"
                  variant="link"
                >
                  {t(($) => $.page.employers.registrations.list.deactivate)}
                </Button>
              ) : null,
          } satisfies ColumnDef<EmployerRegistrationView>,
        ]
      : []),
  ];

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <BackToEmployers />
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.employers.registrations.title, { name: employer.legalName })}
        </h1>
        {canManage && active && (
          <Button asChild>
            <Link to={`${registrationsPath(employer.id)}/nuevo`}>
              <Plus aria-hidden="true" />
              {t(($) => $.page.employers.registrations.add)}
            </Link>
          </Button>
        )}
      </div>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.employers.registrations.intro)}
      </p>
      {!active && (
        <p className="rounded-card border border-border p-4">
          {t(($) => $.page.employers.registrations.inactiveEmployer)}
        </p>
      )}
      {message !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {message}
        </p>
      )}
      {chosen !== null && (
        <Deactivate
          key={chosen.id}
          onCancel={() => {
            setChosen(null);
          }}
          onDone={(number) => {
            setChosen(null);
            setDeactivated(number);
          }}
          registration={chosen}
        />
      )}
      {sites.query.isError && (
        <ErrorState
          body={t(($) => $.page.employers.registrations.sitesError.body)}
          onRetry={() => void sites.query.refetch()}
          supportCode={sites.query.error.supportCode}
          title={t(($) => $.page.employers.registrations.sitesError.title)}
        />
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && registrations.length === 0 && (
        <EmptyState
          body={t(($) => $.page.employers.registrations.empty.body)}
          icon={FileBadge}
          title={t(($) => $.page.employers.registrations.empty.title)}
        />
      )}
      {list.isSuccess && registrations.length > 0 && (
        <DataTable
          caption={t(($) => $.page.employers.registrations.list.caption)}
          columns={columns}
          data={registrations}
          getRowId={(registration) => registration.id}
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
            {t(($) => $.page.employers.registrations.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}

/** What the API answered to a deactivation that the panel shows in its place. */
type Failure = { kind: 'notFound' } | { kind: 'other'; problem: ApiProblem };

/**
 * The confirmation of a deactivation (07: POST /employers/{employerId}/registrations/{registrationId}/deactivate). A registration has nothing to edit,
 * so the API asks for no `If-Match` (07: `K`): the deactivation goes with its Idempotency-Key, the same for a retry. The panel takes the focus when it
 * opens, so a keyboard or a screen reader lands on the question.
 */
function Deactivate({
  registration,
  onCancel,
  onDone,
}: {
  registration: EmployerRegistrationView;
  onCancel: () => void;
  onDone: (number: string) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
  }, []);

  const keyFor = useIdempotencyKey();
  const readAgain = () =>
    queryClient.invalidateQueries({
      queryKey: getEmployerRegistrationsListQueryKey(registration.employerId),
    });
  const deactivate = useMutation<EmployerRegistrationView, ApiProblem, EmployerRegistrationView>({
    mutationFn: (chosen) =>
      employerRegistrationsDeactivate(
        chosen.employerId,
        chosen.id,
        withIdempotencyKey(keyFor({ deactivate: chosen.id })),
      ),
    onSuccess: async (done) => {
      await readAgain();
      onDone(done.registrationNumber);
    },
    onError: async (error) => {
      if (error.status === 404) {
        setFailure({ kind: 'notFound' });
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
        {t(($) => $.page.employers.registrations.deactivate.title, {
          number: registration.registrationNumber,
        })}
      </h2>
      <p className="max-w-prose">{t(($) => $.page.employers.registrations.deactivate.body)}</p>
      {failure?.kind === 'notFound' && (
        <p role="alert">{t(($) => $.page.employers.registrations.deactivate.notFound)}</p>
      )}
      {failure?.kind === 'other' &&
        (failure.problem.status === 403 ? (
          <ErrorState
            body={t(($) => $.page.employers.registrations.deactivate.forbidden.body)}
            supportCode={failure.problem.supportCode}
            title={t(($) => $.page.employers.registrations.deactivate.forbidden.title)}
          />
        ) : (
          <ErrorState supportCode={failure.problem.supportCode} />
        ))}
      <div className="flex flex-wrap gap-2">
        {failure?.kind !== 'notFound' && (
          <Button
            aria-busy={deactivate.isPending}
            disabled={deactivate.isPending}
            onClick={() => {
              setFailure(null);
              deactivate.mutate(registration);
            }}
            type="button"
          >
            {t(($) => $.page.employers.registrations.deactivate.confirm)}
          </Button>
        )}
        <Button onClick={onCancel} type="button" variant="outline">
          {t(($) => $.page.employers.registrations.deactivate.cancel)}
        </Button>
      </div>
    </section>
  );
}
