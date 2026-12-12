import {
  employersList,
  getEmployersListQueryKey,
  getPrivacyNoticesListQueryKey,
  privacyNoticesList,
  type PrivacyNoticeSummary,
  type PrivacyNoticeVersionSummary,
} from '@jornada/api-client';
import { formatDate } from '@jornada/i18n';
import { Button, DataTable, EmptyState, ErrorState, StatusBadge } from '@jornada/ui-web';
import type { ColumnDef } from '@tanstack/react-table';
import type { StatusName } from '@jornada/tokens';
import { keyFromSelector, type SelectorKey } from 'i18next';
import { FileLock2, Plus } from 'lucide-react';
import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { EMPLOYERS, MANAGE_PERMISSION as EMPLOYER_MANAGE } from '../employers/employer';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, usePages } from '../schedules/paging';
import { REFERENCE_ZONE } from './agreement';
import { AgreementsTabs } from './AgreementsTabs';
import {
  NEW_PRIVACY_NOTICE,
  draftsOf,
  noticeStateOf,
  privacyNoticePath,
  type NoticeState,
} from './privacyNotice';

/** A row of the list: an employer and its privacy notice, if it has one. */
interface Row {
  employerId: string;
  name: string;
  active: boolean;
  notice?: PrivacyNoticeSummary;
}

/** The badge of each state: icon and text, never color alone (09 §2.4). */
const STATE_BADGES: Record<NoticeState, { status: StatusName; label: SelectorKey }> = {
  missing: {
    status: 'incomplete',
    label: keyFromSelector(($) => $.page.privacyNotices.statuses.missing),
  },
  noContact: {
    status: 'incomplete',
    label: keyFromSelector(($) => $.page.privacyNotices.statuses.noContact),
  },
  noVersion: {
    status: 'incomplete',
    label: keyFromSelector(($) => $.page.privacyNotices.statuses.noVersion),
  },
  onlyFull: {
    status: 'incomplete',
    label: keyFromSelector(($) => $.page.privacyNotices.statuses.onlyFull),
  },
  onlySimplified: {
    status: 'incomplete',
    label: keyFromSelector(($) => $.page.privacyNotices.statuses.onlySimplified),
  },
  inForce: {
    status: 'valid',
    label: keyFromSelector(($) => $.page.privacyNotices.statuses.inForce),
  },
};

/** The query of every page of the privacy notices of the tenant (07: GET /privacy-notices), which the list and the new notice share. */
export function usePrivacyNoticePages() {
  return usePages({
    queryKey: [...getPrivacyNoticesListQueryKey(pageParams({}, null)), 'pages'],
    fetchPage: (cursor, signal) => privacyNoticesList(pageParams({}, cursor), { signal }),
  });
}

/**
 * The employers (07: GET /employers, every page) and the privacy notices (07: GET /privacy-notices, every page) of the tenant, as one row per employer:
 * the active ones, and an inactive one only while it has a notice. An employer has at most one notice (409 `DuplicatePrivacyNotice`).
 */
function useRows() {
  const employers = usePages({
    queryKey: [...getEmployersListQueryKey(pageParams({}, null)), 'agreements'],
    fetchPage: (cursor, signal) => employersList(pageParams({}, cursor), { signal }),
  });
  const notices = usePrivacyNoticePages();
  const rows = useMemo<Row[]>(() => {
    const byEmployer = new Map(notices.items.map((item) => [item.employerId, item]));
    return employers.items
      .filter((employer) => employer.status === 'Active' || byEmployer.has(employer.id))
      .map((employer) => ({
        employerId: employer.id,
        name: employer.legalName,
        active: employer.status === 'Active',
        notice: byEmployer.get(employer.id),
      }));
  }, [employers.items, notices.items]);
  const failed = employers.query.isError ? employers.query : notices.query;
  return {
    rows,
    isPending:
      employers.query.isPending ||
      notices.query.isPending ||
      employers.query.hasNextPage ||
      notices.query.hasNextPage,
    isError: employers.query.isError || notices.query.isError,
    error: failed.error,
    retry: () => {
      void employers.query.refetch();
      void notices.query.refetch();
    },
  };
}

/** The version in force of a kind in a cell: its number and the date it was published, in the time of Mexico City; "Ninguna" without one. */
function VersionCell({ version }: { version: PrivacyNoticeVersionSummary | null | undefined }) {
  const { t } = useTranslation();
  return version ? (
    <span className="tabular-nums">
      {t(($) => $.page.privacyNotices.list.versionValue, {
        number: String(version.versionNumber),
        date: formatDate(version.publishedAt, REFERENCE_ZONE),
      })}
    </span>
  ) : (
    <span className="text-muted-foreground">{t(($) => $.page.privacyNotices.list.noVersion)}</span>
  );
}

/**
 * UX-097, "Aviso de privacidad" (RF-ADM-014, PRV-004, PRV-036; BLK-F1-020 part 20i-3): the notice of each employer with its state, whether it lacks the
 * contact of the data without which nothing is published, the drafts it has to publish and the version in force of the full and of the simplified
 * notice, with the way to create the one an employer lacks and to edit and publish each.
 */
export function PrivacyNoticesPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canAddEmployer = useHoldsOverOthers(EMPLOYER_MANAGE);
  const list = useRows();
  const columns = useMemo<ColumnDef<Row>[]>(
    () => [
      {
        header: t(($) => $.page.privacyNotices.list.employer),
        id: 'employer',
        cell: ({ row }) =>
          row.original.active
            ? row.original.name
            : t(($) => $.page.privacyNotices.list.inactive, { name: row.original.name }),
      },
      {
        header: t(($) => $.page.privacyNotices.list.status),
        id: 'status',
        cell: ({ row }) => {
          const badge = STATE_BADGES[noticeStateOf(row.original.notice)];
          return <StatusBadge label={badge.label} size="sm" status={badge.status} />;
        },
      },
      {
        header: t(($) => $.page.privacyNotices.list.drafts),
        id: 'drafts',
        cell: ({ row }) => {
          const drafts = draftsOf(row.original.notice);
          const text = t(($) => $.page.privacyNotices.list.draftValues[drafts]);
          return drafts === 'none' ? <span className="text-muted-foreground">{text}</span> : text;
        },
      },
      {
        header: t(($) => $.page.privacyNotices.list.full),
        id: 'full',
        cell: ({ row }) => <VersionCell version={row.original.notice?.fullInForce} />,
      },
      {
        header: t(($) => $.page.privacyNotices.list.simplified),
        id: 'simplified',
        cell: ({ row }) => <VersionCell version={row.original.notice?.simplifiedInForce} />,
      },
      {
        header: () => (
          <span className="sr-only">{t(($) => $.page.privacyNotices.list.actions)}</span>
        ),
        id: 'actions',
        cell: ({ row }) => {
          const { notice, name, employerId, active } = row.original;
          if (notice !== undefined) {
            return (
              <Link
                aria-label={t(($) => $.page.privacyNotices.list.openFor, { name })}
                className="text-primary underline underline-offset-4"
                to={privacyNoticePath(notice.id)}
              >
                {t(($) => $.page.privacyNotices.list.open)}
              </Link>
            );
          }

          return active ? (
            <Link
              aria-label={t(($) => $.page.privacyNotices.list.createFor, { name })}
              className="text-primary underline underline-offset-4"
              to={`${NEW_PRIVACY_NOTICE}?razonSocial=${encodeURIComponent(employerId)}`}
            >
              {t(($) => $.page.privacyNotices.list.create)}
            </Link>
          ) : null;
        },
      },
    ],
    [t],
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.privacyNotices.title)}
        </h1>
        <Button asChild>
          <Link to={NEW_PRIVACY_NOTICE}>
            <Plus aria-hidden="true" />
            {t(($) => $.page.privacyNotices.newNotice)}
          </Link>
        </Button>
      </div>
      <AgreementsTabs />
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.privacyNotices.intro)}</p>
      {list.isError ? (
        <ErrorState onRetry={list.retry} supportCode={list.error?.supportCode} />
      ) : list.isPending ? (
        <LoadingRows />
      ) : list.rows.length === 0 ? (
        <EmptyState
          action={
            canAddEmployer ? (
              <Button asChild variant="outline">
                <Link to={`${EMPLOYERS}/nueva`}>
                  {t(($) => $.page.privacyNotices.empty.action)}
                </Link>
              </Button>
            ) : undefined
          }
          body={t(($) => $.page.privacyNotices.empty.body)}
          icon={FileLock2}
          title={t(($) => $.page.privacyNotices.empty.title)}
        />
      ) : (
        <DataTable
          caption={t(($) => $.page.privacyNotices.list.caption)}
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
