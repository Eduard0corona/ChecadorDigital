import {
  agreementsList,
  dpaGet,
  employersList,
  getAgreementsListQueryKey,
  getDpaGetQueryKey,
  getEmployersListQueryKey,
  type AgreementSummary,
  type ApiProblem,
  type DpaView,
} from '@jornada/api-client';
import { formatDate } from '@jornada/i18n';
import { Button, DataTable, EmptyState, ErrorState, StatusBadge } from '@jornada/ui-web';
import { queryOptions, useQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import type { StatusName } from '@jornada/tokens';
import { keyFromSelector, type SelectorKey } from 'i18next';
import { FilePen, Plus } from 'lucide-react';
import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { EMPLOYERS, MANAGE_PERMISSION as EMPLOYER_MANAGE } from '../employers/employer';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, usePages } from '../schedules/paging';
import {
  NEW_AGREEMENT,
  REFERENCE_ZONE,
  agreementPath,
  stateOf,
  type AgreementState,
} from './agreement';
import { AgreementsTabs } from './AgreementsTabs';
import { DpaNotAcceptedNotice } from './DpaNotice';
import { VIEW_PERMISSION, progressPath } from './progress';

/** A row of the list: an employer and its agreement, if it has one. */
interface Row {
  employerId: string;
  name: string;
  active: boolean;
  agreement?: AgreementSummary;
}

/** The badge of each state: icon and text, never color alone (09 §2.4). */
const STATE_BADGES: Record<AgreementState, { status: StatusName; label: SelectorKey }> = {
  missing: {
    status: 'incomplete',
    label: keyFromSelector(($) => $.page.agreements.statuses.missing),
  },
  noVersion: {
    status: 'incomplete',
    label: keyFromSelector(($) => $.page.agreements.statuses.noVersion),
  },
  draft: { status: 'incomplete', label: keyFromSelector(($) => $.page.agreements.statuses.draft) },
  inForce: { status: 'valid', label: keyFromSelector(($) => $.page.agreements.statuses.inForce) },
  inForceWithDraft: {
    status: 'valid',
    label: keyFromSelector(($) => $.page.agreements.statuses.inForceWithDraft),
  },
};

/** The read of the data processing agreement of the tenant (07: GET /dpa). */
export const dpaQuery = queryOptions<DpaView, ApiProblem>({
  queryKey: getDpaGetQueryKey(),
  queryFn: ({ signal }) => dpaGet({ signal }),
});

/** The data processing agreement of the tenant (07: GET /dpa): whether someone accepted the version in force. */
export function useDpa() {
  return useQuery(dpaQuery);
}

/**
 * The employers (07: GET /employers, every page) and the agreements (07: GET /agreements, every page) of the tenant, as one row per employer: the
 * active ones, and an inactive one only while it has an agreement. An employer has at most one agreement (409 `DuplicateAgreement`).
 */
function useRows() {
  const employers = usePages({
    queryKey: [...getEmployersListQueryKey(pageParams({}, null)), 'agreements'],
    fetchPage: (cursor, signal) => employersList(pageParams({}, cursor), { signal }),
  });
  const agreements = usePages({
    queryKey: [...getAgreementsListQueryKey(pageParams({}, null)), 'pages'],
    fetchPage: (cursor, signal) => agreementsList(pageParams({}, cursor), { signal }),
  });
  const rows = useMemo<Row[]>(() => {
    const byEmployer = new Map(agreements.items.map((item) => [item.employerId, item]));
    return employers.items
      .filter((employer) => employer.status === 'Active' || byEmployer.has(employer.id))
      .map((employer) => ({
        employerId: employer.id,
        name: employer.legalName,
        active: employer.status === 'Active',
        agreement: byEmployer.get(employer.id),
      }));
  }, [employers.items, agreements.items]);
  const failed = employers.query.isError ? employers.query : agreements.query;
  return {
    rows,
    isPending:
      employers.query.isPending ||
      agreements.query.isPending ||
      employers.query.hasNextPage ||
      agreements.query.hasNextPage,
    isError: employers.query.isError || agreements.query.isError,
    error: failed.error,
    retry: () => {
      void employers.query.refetch();
      void agreements.query.refetch();
    },
  };
}

/**
 * UX-097, "Convenio" (RF-ADM-013, NRM-014; BLK-F1-020 part 20i-1): the agreement of each employer with its state and its version in force, the way to
 * create the one an employer lacks and to edit and publish each, and the way to the progress of its acceptance (part 20i-2). Above them, while the
 * tenant has not accepted the data processing agreement, why no worker can be registered yet (PRV-001).
 */
export function AgreementsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canAddEmployer = useHoldsOverOthers(EMPLOYER_MANAGE);
  const canSeeProgress = useHoldsOverOthers(VIEW_PERMISSION);
  const dpa = useDpa();
  const list = useRows();
  const columns = useMemo<ColumnDef<Row>[]>(
    () => [
      {
        header: t(($) => $.page.agreements.list.employer),
        id: 'employer',
        cell: ({ row }) =>
          row.original.active
            ? row.original.name
            : t(($) => $.page.agreements.list.inactive, { name: row.original.name }),
      },
      {
        header: t(($) => $.page.agreements.list.agreement),
        id: 'agreement',
        cell: ({ row }) =>
          row.original.agreement?.title ?? (
            <span className="text-muted-foreground">{t(($) => $.page.agreements.list.none)}</span>
          ),
      },
      {
        header: t(($) => $.page.agreements.list.status),
        id: 'status',
        cell: ({ row }) => {
          const badge = STATE_BADGES[stateOf(row.original.agreement)];
          return <StatusBadge label={badge.label} size="sm" status={badge.status} />;
        },
      },
      {
        header: t(($) => $.page.agreements.list.version),
        id: 'version',
        cell: ({ row }) => {
          const version = row.original.agreement?.versionInForce;
          return version ? (
            <span className="tabular-nums">
              {t(($) => $.page.agreements.list.versionValue, {
                number: String(version.versionNumber),
                date: formatDate(version.publishedAt, REFERENCE_ZONE),
              })}
            </span>
          ) : (
            <span className="text-muted-foreground">
              {t(($) => $.page.agreements.list.noVersion)}
            </span>
          );
        },
      },
      {
        header: () => <span className="sr-only">{t(($) => $.page.agreements.list.actions)}</span>,
        id: 'actions',
        cell: ({ row }) => {
          const { agreement, name, employerId, active } = row.original;
          if (agreement !== undefined) {
            return (
              <span className="flex flex-wrap gap-x-4 gap-y-1">
                <Link
                  aria-label={t(($) => $.page.agreements.list.openFor, { name })}
                  className="text-primary underline underline-offset-4"
                  to={agreementPath(agreement.id)}
                >
                  {t(($) => $.page.agreements.list.open)}
                </Link>
                {canSeeProgress && (
                  <Link
                    aria-label={t(($) => $.page.agreements.progress.openFor, { name })}
                    className="text-primary underline underline-offset-4"
                    to={progressPath(agreement.id)}
                  >
                    {t(($) => $.page.agreements.progress.listLink)}
                  </Link>
                )}
              </span>
            );
          }

          return active ? (
            <Link
              aria-label={t(($) => $.page.agreements.list.createFor, { name })}
              className="text-primary underline underline-offset-4"
              to={`${NEW_AGREEMENT}?razonSocial=${encodeURIComponent(employerId)}`}
            >
              {t(($) => $.page.agreements.list.create)}
            </Link>
          ) : null;
        },
      },
    ],
    [t, canSeeProgress],
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.agreements.title)}
        </h1>
        <Button asChild>
          <Link to={NEW_AGREEMENT}>
            <Plus aria-hidden="true" />
            {t(($) => $.page.agreements.newAgreement)}
          </Link>
        </Button>
      </div>
      <AgreementsTabs />
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.agreements.intro)}</p>
      {dpa.isSuccess && dpa.data.acceptance === null && <DpaNotAcceptedNotice variant="pending" />}
      {list.isError ? (
        <ErrorState onRetry={list.retry} supportCode={list.error?.supportCode} />
      ) : list.isPending ? (
        <LoadingRows />
      ) : list.rows.length === 0 ? (
        <EmptyState
          action={
            canAddEmployer ? (
              <Button asChild variant="outline">
                <Link to={`${EMPLOYERS}/nueva`}>{t(($) => $.page.agreements.empty.action)}</Link>
              </Button>
            ) : undefined
          }
          body={t(($) => $.page.agreements.empty.body)}
          icon={FilePen}
          title={t(($) => $.page.agreements.empty.title)}
        />
      ) : (
        <DataTable
          caption={t(($) => $.page.agreements.list.caption)}
          columns={columns}
          data={list.rows}
          getRowId={(row) => row.employerId}
          height={480}
          rowHeight={64}
        />
      )}
    </section>
  );
}
