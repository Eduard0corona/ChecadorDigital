import { serverNow, type ApiProblem, type PunchReviewItem } from '@jornada/api-client';
import { Button, EmptyState, ErrorState, FormField, controlClasses } from '@jornada/ui-web';
import { useQueryClient } from '@tanstack/react-query';
import {
  Lock,
  Minus,
  OctagonAlert,
  SearchCheck,
  SearchX,
  TriangleAlert,
  CircleAlert,
  type LucideIcon,
} from 'lucide-react';
import { useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useHoldsOverOthers } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import {
  EMPTY_FILTERS,
  FILTER_SEVERITIES,
  FIRST_DAY,
  LAST_DAY,
  SIGNAL_CODES,
  ageText,
  checkFilters,
  isFiltered,
  methodText,
  reasonTexts,
  reviewParams,
  reviewsKey,
  severityText,
  signalText,
  typeText,
  usePunchReviews,
  useWorkSiteOptions,
  whenText,
  type FilterRule,
  type ReviewFilters,
} from './punchReviews';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The ids of the controls of the filters, which the focus goes to when one of them is wrong. */
const filterIds = {
  severity: 'revision-riesgo',
  signal: 'revision-motivo',
  workSiteId: 'revision-centro',
  from: 'revision-desde',
  to: 'revision-hasta',
} satisfies Record<keyof ReviewFilters, string>;

/**
 * UX-071 "Revisión de marcajes" (09 §3.5; RF-VER-014; BLK-F1-026 part 26a), its list: the punches under review the person reaches (07
 * `GET /punch-reviews`, PunchReview.View, within their scope: 05 §4.6), the highest risk first and, in each level, the oldest first, with the filters of
 * RF-VER-014 (centro, motivo, fecha y riesgo) and "Cargar más" over the cursor of the API. Read only: validating, proposing an invalidation and the
 * evidence of a punch arrive with the next parts of the block. No coordinates and no selfie reach this page (D31): the API does not answer them here.
 */
export function PunchReviewsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const [applied, setApplied] = useState<ReviewFilters>(EMPTY_FILTERS);
  const [draft, setDraft] = useState<ReviewFilters>(EMPTY_FILTERS);
  const queryClient = useQueryClient();
  const params = useMemo(() => reviewParams(applied), [applied]);
  const list = usePunchReviews(params);
  const apply = (filters: ReviewFilters) => {
    // Applying reads the inbox again from its first page, also when the filters do not change (the same key would not ask again): the punches that
    // entered or left the review meanwhile appear or go.
    void queryClient.resetQueries({ queryKey: reviewsKey(reviewParams(filters)), exact: true });
    setDraft(filters);
    setApplied(filters);
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.punchReviews.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.punchReviews.intro)}</p>
      <FiltersForm draft={draft} onApply={apply} onChange={setDraft} />
      <h2 className="text-heading font-semibold">{t(($) => $.page.punchReviews.list.heading)}</h2>
      <Results filtered={isFiltered(applied)} list={list} />
    </section>
  );
}

/** The message of each rule of the filters. */
function ruleMessage(t: Translate, rule: FilterRule): string {
  switch (rule) {
    case 'dateOutOfRange':
      return t(($) => $.page.punchReviews.filters.dateOutOfRange);
    case 'toBeforeFrom':
      return t(($) => $.page.punchReviews.filters.toBeforeFrom);
  }
}

/**
 * The filters of 07 `GET /punch-reviews`, applied together with "Aplicar filtros". Each rule of the API is checked first and said under its field, and
 * the focus goes to the first wrong one. The work sites are offered to whoever reads them (Organization.View); the API bounds the inbox to the scope of
 * the person anyway, so the filter only narrows it.
 */
function FiltersForm({
  draft,
  onChange,
  onApply,
}: {
  draft: ReviewFilters;
  onChange: (filters: ReviewFilters) => void;
  onApply: (filters: ReviewFilters) => void;
}) {
  const { t } = useTranslation();
  const [errors, setErrors] = useState<Partial<Record<keyof ReviewFilters, string>>>({});
  const readsSites = useHoldsOverOthers('Organization.View');
  const sites = useWorkSiteOptions(readsSites);
  const signals = useMemo(
    () =>
      SIGNAL_CODES.map((code) => ({ value: code, label: signalText(t, code) })).sort(
        (left, right) => left.label.localeCompare(right.label, 'es-MX'),
      ),
    [t],
  );
  const set = <K extends keyof ReviewFilters>(key: K, value: ReviewFilters[K]) => {
    onChange({ ...draft, [key]: value });
  };

  return (
    <form
      className="flex flex-col gap-4 rounded-card border border-border p-4"
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        const found = checkFilters(draft);
        setErrors(
          Object.fromEntries(found.map(({ field, rule }) => [field, ruleMessage(t, rule)])),
        );
        const first = found[0];
        if (first !== undefined) {
          document.getElementById(filterIds[first.field])?.focus();
          return;
        }

        onApply(draft);
      }}
    >
      <fieldset className="flex flex-col gap-4">
        <legend className="sr-only">{t(($) => $.page.punchReviews.filters.legend)}</legend>
        <div className="grid gap-4 md:grid-cols-2">
          <FormField id={filterIds.severity} label={t(($) => $.page.punchReviews.filters.severity)}>
            {(control) => (
              <select
                {...control}
                className={controlClasses}
                onChange={(event) => {
                  const value = event.target.value;
                  set('severity', FILTER_SEVERITIES.find((severity) => severity === value) ?? '');
                }}
                value={draft.severity}
              >
                <option value="">{t(($) => $.page.punchReviews.filters.allSeverities)}</option>
                {FILTER_SEVERITIES.map((severity) => (
                  <option key={severity} value={severity}>
                    {severityText(t, severity)}
                  </option>
                ))}
              </select>
            )}
          </FormField>
          <FormField id={filterIds.signal} label={t(($) => $.page.punchReviews.filters.signal)}>
            {(control) => (
              <select
                {...control}
                className={controlClasses}
                onChange={(event) => {
                  const value = event.target.value;
                  set('signal', SIGNAL_CODES.find((code) => code === value) ?? '');
                }}
                value={draft.signal}
              >
                <option value="">{t(($) => $.page.punchReviews.filters.allSignals)}</option>
                {signals.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.label}
                  </option>
                ))}
              </select>
            )}
          </FormField>
          {readsSites && (
            <FormField
              description={
                sites.failed ? t(($) => $.page.punchReviews.filters.workSitesFailed) : undefined
              }
              id={filterIds.workSiteId}
              label={t(($) => $.page.punchReviews.filters.workSite)}
            >
              {(control) => (
                <select
                  {...control}
                  aria-busy={sites.loading}
                  className={controlClasses}
                  onChange={(event) => {
                    set('workSiteId', event.target.value);
                  }}
                  value={draft.workSiteId}
                >
                  <option value="">{t(($) => $.page.punchReviews.filters.allWorkSites)}</option>
                  {sites.options.map((option) => (
                    <option key={option.value} value={option.value}>
                      {option.label}
                    </option>
                  ))}
                  {sites.loading && (
                    <option disabled value="cargando">
                      {t(($) => $.page.punchReviews.filters.loadingWorkSites)}
                    </option>
                  )}
                </select>
              )}
            </FormField>
          )}
          <FormField
            description={t(($) => $.page.punchReviews.filters.datesHelp)}
            error={errors.from}
            id={filterIds.from}
            label={t(($) => $.page.punchReviews.filters.from)}
          >
            {(control) => (
              <input
                {...control}
                className={controlClasses}
                max={LAST_DAY}
                min={FIRST_DAY}
                onChange={(event) => {
                  set('from', event.target.value);
                }}
                type="date"
                value={draft.from}
              />
            )}
          </FormField>
          <FormField
            error={errors.to}
            id={filterIds.to}
            label={t(($) => $.page.punchReviews.filters.to)}
          >
            {(control) => (
              <input
                {...control}
                className={controlClasses}
                max={LAST_DAY}
                min={draft.from === '' ? FIRST_DAY : draft.from}
                onChange={(event) => {
                  set('to', event.target.value);
                }}
                type="date"
                value={draft.to}
              />
            )}
          </FormField>
        </div>
      </fieldset>
      <div className="flex flex-wrap gap-3">
        <Button type="submit">{t(($) => $.page.punchReviews.filters.apply)}</Button>
        <Button
          onClick={() => {
            setErrors({});
            onApply(EMPTY_FILTERS);
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.punchReviews.filters.clear)}
        </Button>
      </div>
    </form>
  );
}

/** The results of the filters: loading, the answers of the API that are not a page, the empty states, and the table with "Cargar más". */
function Results({
  list,
  filtered,
}: {
  list: ReturnType<typeof usePunchReviews>;
  filtered: boolean;
}) {
  const { t } = useTranslation();
  const items = list.data?.pages.flatMap((page) => page.items) ?? [];
  if (list.isPending) {
    return <LoadingRows />;
  }

  if (list.isError) {
    return <ListFailure error={list.error} onRetry={() => void list.refetch()} />;
  }

  if (items.length === 0) {
    return filtered ? (
      <EmptyState
        body={t(($) => $.page.punchReviews.empty.filteredBody)}
        icon={SearchX}
        title={t(($) => $.page.punchReviews.empty.filteredTitle)}
      />
    ) : (
      <EmptyState
        body={t(($) => $.page.punchReviews.empty.body)}
        icon={SearchCheck}
        title={t(($) => $.page.punchReviews.empty.title)}
      />
    );
  }

  return (
    <>
      <p aria-live="polite" className="text-body" role="status">
        {t(($) => $.page.punchReviews.list.loaded, { count: items.length })}{' '}
        {list.hasNextPage && t(($) => $.page.punchReviews.list.moreAvailable)}
      </p>
      <ReviewsTable items={items} now={serverNow()} />
      <p className="text-note text-muted-foreground">{t(($) => $.page.punchReviews.list.zone)}</p>
      {list.hasNextPage && (
        <div>
          <Button
            aria-busy={list.isFetchingNextPage}
            disabled={list.isFetchingNextPage}
            onClick={() => void list.fetchNextPage()}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.punchReviews.list.more)}
          </Button>
        </div>
      )}
    </>
  );
}

/**
 * What the API answered instead of a page: 403 "Sin acceso" (the route already asks for the permission, but the API decides); 404, a work site of the
 * filters that no longer exists; 400, a filter it refuses (never its `detail`); no connection; anything else with its support code.
 */
function ListFailure({ error, onRetry }: { error: ApiProblem; onRetry: () => void }) {
  const { t } = useTranslation();
  if (error.status === 403) {
    return <EmptyState icon={Lock} title={t(($) => $.state.forbidden)} />;
  }

  if (error.status === 404) {
    return (
      <EmptyState
        body={t(($) => $.page.punchReviews.failure.workSiteGoneBody)}
        icon={SearchX}
        title={t(($) => $.page.punchReviews.failure.workSiteGoneTitle)}
      />
    );
  }

  if (error.status === 400) {
    return (
      <ErrorState
        body={t(($) => $.page.punchReviews.failure.invalidBody)}
        title={t(($) => $.page.punchReviews.failure.invalidTitle)}
      />
    );
  }

  if (error.isNetworkError) {
    return (
      <ErrorState
        body={t(($) => $.page.punchReviews.failure.offlineBody)}
        onRetry={onRetry}
        title={t(($) => $.page.punchReviews.failure.offlineTitle)}
      />
    );
  }

  return <ErrorState onRetry={onRetry} supportCode={error.supportCode} />;
}

/** The icon of each risk; the word always goes with it (09 §2.4, principle 8: never an icon or a color alone). */
const riskIcons: Record<string, LucideIcon> = {
  High: OctagonAlert,
  Medium: TriangleAlert,
  Low: CircleAlert,
};

/** The risk of a punch as icon + word (09 UX-071, "riesgo (icono + palabra)"): its highest severity. */
function RiskLabel({ severity }: { severity: string | null }) {
  const { t } = useTranslation();
  const Icon = (severity === null ? undefined : riskIcons[severity]) ?? Minus;
  return (
    <span className="inline-flex items-center gap-1" data-severity={severity ?? 'none'}>
      <Icon aria-hidden="true" className="size-4 shrink-0" />
      <span className={severity === 'High' ? 'font-semibold' : undefined}>
        {severityText(t, severity)}
      </span>
    </span>
  );
}

/**
 * The punches in a plain table with headers (09 §8.2): the worker and the folio head each row, then the day and the time in the zone of reference of
 * the worker (an estimate says so, RN-007), the type, the methods of the rule, why it is under review in plain words, the risk and the age.
 */
function ReviewsTable({ items, now }: { items: readonly PunchReviewItem[]; now: number }) {
  const { t } = useTranslation();
  return (
    <div className="overflow-auto rounded-card border border-border">
      <table className="w-full border-collapse text-body-dense">
        <caption className="sr-only">{t(($) => $.page.punchReviews.list.caption)}</caption>
        <thead className="bg-muted">
          <tr>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.punchReviews.list.worker)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.punchReviews.list.when)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.punchReviews.list.type)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.punchReviews.list.method)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.punchReviews.list.reason)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.punchReviews.list.risk)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.punchReviews.list.age)}
            </th>
          </tr>
        </thead>
        <tbody>
          {items.map((item) => (
            <tr className="border-t border-border align-top" key={item.punch.punchId}>
              <th className="px-3 py-2 text-left font-normal" scope="row">
                <span className="flex flex-col gap-1">
                  <span className="font-medium">{item.employee.displayName}</span>
                  <span className="font-mono text-note text-muted-foreground">
                    {t(($) => $.page.punchReviews.list.folio, { folio: item.punch.folio })}
                  </span>
                </span>
              </th>
              <td className="px-3 py-2 tabular-nums">{whenText(t, item.punch)}</td>
              <td className="px-3 py-2">{typeText(t, item.punch.type)}</td>
              <td className="px-3 py-2">{methodText(t, item.punch)}</td>
              <td className="px-3 py-2">
                <ul className="flex flex-col gap-1">
                  {reasonTexts(t, item).map((reason, index) => (
                    <li key={index}>{reason}</li>
                  ))}
                </ul>
              </td>
              <td className="px-3 py-2">
                <RiskLabel severity={item.maxSeverity} />
              </td>
              <td className="px-3 py-2 tabular-nums">{ageText(t, item.punch.occurredAt, now)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
