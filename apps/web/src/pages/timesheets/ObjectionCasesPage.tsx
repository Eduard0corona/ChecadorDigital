import type { ObjectionCaseSummary } from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { Button, EmptyState, cn, formatLocalDate } from '@jornada/ui-web';
import { Inbox } from 'lucide-react';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { offsetText } from '../my/timesheets';
import { LoadingRows } from '../schedules/SchedulesPage';
import { WorkdaysFailure } from '../workdays/MyWorkdayPages';
import {
  CASE_PAGE_SIZE,
  CASE_TABS,
  caseStatusOf,
  caseTabOf,
  caseTabParams,
  isDenial,
  objectionCasePath,
  useObjectionCases,
  type CaseTab,
} from './cases';
import { useForgetCasesOnDenial } from './caseActivity';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The status of a case in the words of HR (RN-188); any other says so. */
export function caseStatusText(t: Translate, status: string): string {
  const known = caseStatusOf(status);
  return known === null
    ? t(($) => $.page.objectionCases.status.other)
    : t(($) => $.page.objectionCases.status[known]);
}

/** An instant in the zone of reference with its offset, never read as the zone of the worker (`PA-028-57`). */
export function caseStamp(t: Translate, instant: string): string {
  return t(($) => $.page.objectionCases.stamp, {
    date: formatDate(instant, REFERENCE_ZONE),
    time: formatTime(instant, REFERENCE_ZONE),
    offset: offsetText(instant, REFERENCE_ZONE),
  });
}

/**
 * Who of HR took a case: their name; "Sin asignar" when nobody did; "Identidad no disponible" when the person no longer belongs to the tenant (the API
 * gives no name, part 28g-2b-1). The id of their account is never shown.
 */
export function assigneeText(t: Translate, assignedTo: ObjectionCaseSummary['assignedTo']): string {
  if (assignedTo === null) {
    return t(($) => $.page.objectionCases.unassigned);
  }

  return assignedTo.displayName ?? t(($) => $.page.objectionCases.identityUnavailable);
}

/**
 * The inbox of the cases of objection for HR (BLK-F1-028 part 28g-2b-2; no UX id yet, `PA-028-52`, recommendation 8178846877): the cases of the workers
 * the person reaches with Timesheet.Manage (07 `GET /timesheet-objection-cases`, D63), the most recently opened first, by tab ("Pendientes" are the ones
 * still open or taken), with "Ver más casos" over the cursor of the API. Each row opens the detail of the case, with its transitions. The web only reads
 * here; taking and closing a case arrive with the next part.
 */
export function ObjectionCasesPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const [search] = useSearchParams();
  const tab = caseTabOf(search.get('pestana'));
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.objectionCases.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.objectionCases.intro)}</p>
      <nav
        aria-label={t(($) => $.page.objectionCases.tabs.label)}
        className="flex flex-wrap gap-2 border-b border-border"
      >
        {CASE_TABS.map((each) => (
          <Link
            aria-current={each.id === tab.id ? 'page' : undefined}
            className={cn(
              '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
              each.id === tab.id
                ? 'border-primary font-semibold text-primary'
                : 'border-transparent',
            )}
            key={each.id}
            to={`?pestana=${each.slug}`}
          >
            {t(($) => $.page.objectionCases.tabs[each.id])}
          </Link>
        ))}
      </nav>
      <CasesPanel key={tab.id} tab={tab} />
    </section>
  );
}

/** The list of a tab: loading, what the API answered instead of a page, its empty state, and the table with "Ver más casos". */
function CasesPanel({ tab }: { tab: CaseTab }) {
  const { t } = useTranslation();
  const headingId = useId();
  const list = useObjectionCases(caseTabParams(tab));
  useForgetCasesOnDenial(list.error, null);
  // A refusal of the API (401, 403, 404) hides what was read before, even if a refetch or a next page brought it (8185955527); only an error of the
  // network or of the server keeps the pages already allowed.
  const denied = isDenial(list.error);
  const items = denied ? [] : (list.data?.pages.flatMap((page) => page.items) ?? []);
  return (
    <section aria-labelledby={headingId} className="flex min-w-0 flex-col gap-4">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.objectionCases.tabs[tab.id])}
      </h2>
      {list.isPending ? (
        <LoadingRows />
      ) : list.isError && (list.data === undefined || denied) ? (
        <WorkdaysFailure error={list.error} onRetry={() => void list.refetch()} />
      ) : items.length === 0 ? (
        <EmptyState icon={Inbox} title={t(($) => $.page.objectionCases.empty[tab.id])} />
      ) : (
        <>
          <p aria-live="polite" className="text-body" role="status">
            {t(($) => $.page.objectionCases.list.loaded, { count: items.length })}
          </p>
          <CasesTable caption={t(($) => $.page.objectionCases.tabs[tab.id])} items={items} />
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.objectionCases.zone, { zone: REFERENCE_ZONE })}
          </p>
          {list.isRefetchError && (
            <div className="flex flex-col items-start gap-2" role="alert">
              <p className="text-body text-destructive">
                {t(($) => $.page.objectionCases.list.refreshFailed)}
              </p>
              <Button onClick={() => void list.refetch()} type="button" variant="outline">
                {t(($) => $.state.error.retry)}
              </Button>
            </div>
          )}
          {list.isFetchNextPageError && (
            <p className="text-body text-destructive" role="alert">
              {t(($) => $.page.objectionCases.list.moreFailed)}
            </p>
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
                {t(($) => $.page.objectionCases.list.more, { count: CASE_PAGE_SIZE })}
              </Button>
            </div>
          )}
        </>
      )}
    </section>
  );
}

/** The cases in a plain table with headers (09 §8.2): the worker heads each row and opens the detail of the case. */
function CasesTable({
  items,
  caption,
}: {
  items: readonly ObjectionCaseSummary[];
  caption: string;
}) {
  const { t } = useTranslation();
  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[48rem] text-left text-body">
        <caption className="sr-only">{caption}</caption>
        <thead>
          <tr className="border-b border-border">
            <th className="p-2" scope="col">
              {t(($) => $.page.objectionCases.list.employee)}
            </th>
            <th className="p-2" scope="col">
              {t(($) => $.page.objectionCases.list.week)}
            </th>
            <th className="p-2" scope="col">
              {t(($) => $.page.objectionCases.list.dates)}
            </th>
            <th className="p-2" scope="col">
              {t(($) => $.page.objectionCases.list.status)}
            </th>
            <th className="p-2" scope="col">
              {t(($) => $.page.objectionCases.list.assignedTo)}
            </th>
            <th className="p-2" scope="col">
              {t(($) => $.page.objectionCases.list.openedAt)}
            </th>
          </tr>
        </thead>
        <tbody>
          {items.map((item) => (
            <tr className="border-b border-border" key={item.objectionCaseId}>
              <th className="p-2 font-normal" scope="row">
                <Link
                  className="text-primary underline underline-offset-4"
                  to={objectionCasePath(item.objectionCaseId)}
                >
                  {item.employee.displayName}
                </Link>
              </th>
              <td className="p-2 tabular-nums">{formatLocalDate(item.weekStart)}</td>
              <td className="p-2 tabular-nums">
                {item.objectedDates.map((date) => formatLocalDate(date)).join(', ')}
              </td>
              <td className="p-2">{caseStatusText(t, item.status)}</td>
              <td className="p-2">{assigneeText(t, item.assignedTo)}</td>
              <td className="p-2 tabular-nums">{caseStamp(t, item.openedAt)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
