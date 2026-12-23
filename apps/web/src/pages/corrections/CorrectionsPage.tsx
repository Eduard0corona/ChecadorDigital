import type { ApiProblem, CorrectionSummary } from '@jornada/api-client';
import { Button, EmptyState, ErrorState, StatusBadge, cn, formatLocalDate } from '@jornada/ui-web';
import { Inbox, Lock } from 'lucide-react';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { useSession } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import {
  CORRECTION_PAGE_SIZE,
  NEW_CORRECTION_PATH,
  NEW_CORRECTION_PERMISSIONS,
  TABS,
  correctionPath,
  instantText,
  kindText,
  originText,
  proposedText,
  punchValueText,
  statusLook,
  tabOf,
  tabParams,
  useCorrections,
  type Tab,
} from './corrections';

type Translate = ReturnType<typeof useTranslation>['t'];

/**
 * UX-072 "Correcciones y disputas" (09 §3.5; BLK-F1-022 part 22c): the corrections of the workers the person reaches (07 `GET /corrections`,
 * Correction.View, within their scope), by tab with its counter, the newest proposal first, and "Cargar más" over the cursor of the API. Each row says
 * the worker, the workday, what was recorded against what is proposed (a proposed time always "(estimada)", RN-007), who proposed it, its state and its
 * dates; the worker opens its detail, where HR acts on it one at a time. No box selects rows: there is no batch action of acceptance nor of resolution
 * without agreement (09 UX-072).
 */
export function CorrectionsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const [search] = useSearchParams();
  const tab = tabOf(search.get('pestana'));
  const overOthers = new Set(useSession().permissionsOverOthers);
  // "Nueva corrección" (09 UX-072; BLK-F1-022 part 22d): only for whoever may search the worker and propose to them; the API decides anyway.
  const creates = NEW_CORRECTION_PERMISSIONS.every((permission) => overOthers.has(permission));
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.corrections.title)}
        </h1>
        {creates && (
          <Button asChild>
            <Link to={NEW_CORRECTION_PATH}>
              {t(($) => $.page.corrections.newCorrection.action)}
            </Link>
          </Button>
        )}
      </div>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.corrections.intro)}</p>
      <nav
        aria-label={t(($) => $.page.corrections.tabs.label)}
        className="flex flex-wrap gap-2 border-b border-border"
      >
        {TABS.map((each) => (
          <TabLink current={each.id === tab.id} key={each.id} tab={each} />
        ))}
      </nav>
      <TabPanel tab={tab} />
    </section>
  );
}

function tabName(t: Translate, tab: Tab): string {
  return t(($) => $.page.corrections.tabs[tab.id]);
}

/**
 * A tab with its counter. The API gives no totals (07 `CorrectionPage`): the counter is what its first page brought, "50+" when there is more, and the
 * same request feeds the list of the tab when it opens (one key).
 */
function TabLink({ tab, current }: { tab: Tab; current: boolean }) {
  const { t } = useTranslation();
  const list = useCorrections(tabParams(tab));
  const loaded = list.data?.pages.reduce((sum, page) => sum + page.items.length, 0) ?? 0;
  // The number and its unit are said with the name of the tab ("No aceptadas 1 corrección"); the unit only to a screen reader.
  const counter = list.isSuccess
    ? list.hasNextPage
      ? {
          shown: t(($) => $.page.corrections.tabs.more, { count: loaded }),
          unit: t(($) => $.page.corrections.tabs.unitMore),
        }
      : { shown: String(loaded), unit: t(($) => $.page.corrections.tabs.unit, { count: loaded }) }
    : { shown: '—', unit: t(($) => $.page.corrections.tabs.unknown) };
  return (
    <Link
      aria-current={current ? 'page' : undefined}
      className={cn(
        '-mb-px flex min-h-touch items-center gap-2 border-b-2 px-3 text-body hover:bg-accent',
        current ? 'border-primary font-semibold text-primary' : 'border-transparent',
      )}
      to={`?pestana=${tab.slug}`}
    >
      {tabName(t, tab)}{' '}
      <span className="rounded-full bg-muted px-2 text-note tabular-nums text-foreground">
        {counter.shown}
      </span>{' '}
      <span className="sr-only">{counter.unit}</span>
    </Link>
  );
}

/** The list of a tab: loading, what the API answered instead of a page, its own empty state, and the table with "Cargar más". */
function TabPanel({ tab }: { tab: Tab }) {
  const { t } = useTranslation();
  const headingId = useId();
  const list = useCorrections(tabParams(tab));
  const items = list.data?.pages.flatMap((page) => page.items) ?? [];
  return (
    <section aria-labelledby={headingId} className="flex min-w-0 flex-col gap-4">
      <h2 className="text-heading font-semibold" id={headingId}>
        {tabName(t, tab)}
      </h2>
      {tab.id === 'requested' && (
        <p className="max-w-prose text-note text-muted-foreground">
          {t(($) => $.page.corrections.requestedHelp)}
        </p>
      )}
      {list.isPending ? (
        <LoadingRows />
      ) : list.isError ? (
        <ListFailure error={list.error} onRetry={() => void list.refetch()} />
      ) : items.length === 0 ? (
        <EmptyState
          body={t(($) => $.page.corrections.empty.body)}
          icon={Inbox}
          title={t(($) => $.page.corrections.empty[tab.id])}
        />
      ) : (
        <>
          <p aria-live="polite" className="text-body" role="status">
            {t(($) => $.page.corrections.list.loaded, { count: items.length })}{' '}
            {list.hasNextPage && t(($) => $.page.corrections.list.moreAvailable)}
          </p>
          <CorrectionsTable caption={tabName(t, tab)} items={items} />
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.corrections.list.estimated)}
          </p>
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.corrections.list.zone)}
          </p>
          {list.hasNextPage && (
            <div>
              <Button
                aria-busy={list.isFetchingNextPage}
                disabled={list.isFetchingNextPage}
                onClick={() => void list.fetchNextPage()}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.corrections.list.more, { count: CORRECTION_PAGE_SIZE })}
              </Button>
            </div>
          )}
        </>
      )}
    </section>
  );
}

/** What the API answered instead of a page: 403 "Sin acceso" (the API decides), no connection, anything else with its support code. */
function ListFailure({ error, onRetry }: { error: ApiProblem; onRetry: () => void }) {
  const { t } = useTranslation();
  if (error.status === 403) {
    return <EmptyState icon={Lock} title={t(($) => $.state.forbidden)} />;
  }

  if (error.isNetworkError) {
    return (
      <ErrorState
        body={t(($) => $.page.corrections.failure.offlineBody)}
        onRetry={onRetry}
        title={t(($) => $.page.corrections.failure.offlineTitle)}
      />
    );
  }

  return <ErrorState onRetry={onRetry} supportCode={error.supportCode} />;
}

/**
 * The corrections in a plain table with headers (09 §8.2): the worker heads each row and opens its detail; then the workday and what changes, what was
 * recorded against what is proposed (an arrow for the eye, "Registrado:" and "Propuesto:" for a screen reader), who proposed it and from where, its state
 * in icon and word, and its dates.
 */
function CorrectionsTable({
  items,
  caption,
}: {
  items: readonly CorrectionSummary[];
  caption: string;
}) {
  const { t } = useTranslation();
  return (
    <div className="overflow-auto rounded-card border border-border">
      <table className="w-full border-collapse text-body-dense">
        <caption className="sr-only">
          {t(($) => $.page.corrections.list.caption, { tab: caption })}
        </caption>
        <thead className="bg-muted">
          <tr>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.corrections.list.worker)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.corrections.list.workday)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.corrections.list.change)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.corrections.list.author)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.corrections.list.status)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.corrections.list.dates)}
            </th>
          </tr>
        </thead>
        <tbody>
          {items.map((item) => (
            <CorrectionRow item={item} key={item.correctionId} />
          ))}
        </tbody>
      </table>
    </div>
  );
}

function CorrectionRow({ item }: { item: CorrectionSummary }) {
  const { t } = useTranslation();
  const look = statusLook(item.status, item.origin);
  const workday = formatLocalDate(item.workdayDate);
  return (
    <tr className="border-t border-border align-top">
      <th className="px-3 py-2 text-left font-normal" scope="row">
        <Link
          aria-label={t(($) => $.page.corrections.list.open, {
            name: item.employee.displayName,
            date: workday,
          })}
          className="inline-flex min-h-9 items-center font-medium text-primary underline underline-offset-4"
          to={correctionPath(item.correctionId)}
        >
          {item.employee.displayName}
        </Link>
      </th>
      <td className="px-3 py-2">
        <span className="block tabular-nums">{workday}</span>
        <span className="block text-note text-muted-foreground">{kindText(t, item.kind)}</span>
      </td>
      <td className="px-3 py-2 tabular-nums">
        <span className="sr-only">{t(($) => $.page.corrections.values.recordedLabel)} </span>
        {item.original === null
          ? t(($) => $.page.corrections.values.none)
          : punchValueText(t, item.original, item.workdayDate, false)}
        <span aria-hidden="true"> → </span>
        <span className="sr-only">, {t(($) => $.page.corrections.values.proposedLabel)} </span>
        {proposedText(t, item)}
      </td>
      <td className="px-3 py-2">
        <span className="block">
          {item.proposedBy ?? t(($) => $.page.corrections.list.unknownAuthor)}
        </span>
        <span className="block text-note text-muted-foreground">{originText(t, item.origin)}</span>
      </td>
      <td className="px-3 py-2">
        <StatusBadge label={look.label} size="sm" status={look.status} />
      </td>
      <td className="px-3 py-2">
        <ul className="flex flex-col gap-1 text-note tabular-nums">
          <li>
            {t(($) => $.page.corrections.dates.proposed, {
              when: instantText(t, item.proposedAt),
            })}
          </li>
          {item.status === 'PendingEmployee' && item.responseDueAt !== null && (
            <li>
              {t(($) => $.page.corrections.dates.due, {
                when: instantText(t, item.responseDueAt),
              })}
            </li>
          )}
          {item.appliedAt !== null ? (
            <li>
              {t(($) => $.page.corrections.dates.applied, {
                when: instantText(t, item.appliedAt),
              })}
            </li>
          ) : (
            item.statusChangedAt !== item.proposedAt && (
              <li>
                {t(($) => $.page.corrections.dates.changed, {
                  when: instantText(t, item.statusChangedAt),
                })}
              </li>
            )
          )}
        </ul>
      </td>
    </tr>
  );
}
