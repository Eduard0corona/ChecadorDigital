import {
  auditEntriesList,
  getAuditEntriesListQueryKey,
  type ApiProblem,
  type AuditEntriesListParams,
  type AuditEntryPage,
  type AuditEntryView,
} from '@jornada/api-client';
import {
  Button,
  EmptyState,
  ErrorState,
  FormField,
  StatusBadge,
  cn,
  controlClasses,
} from '@jornada/ui-web';
import { useInfiniteQuery, useQueryClient, type InfiniteData } from '@tanstack/react-query';
import { keyFromSelector } from 'i18next';
import { ChevronDown, ChevronRight, Lock, ScrollText, SearchX } from 'lucide-react';
import { Fragment, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { NavLink, useLocation } from 'react-router';
import { browser } from '../../app/browser';
import { useSession } from '../../app/session';
import { dateTime, dayAndTime } from '../downloads/exports';
import { roleLabel } from '../roles/RoleChips';
import { LoadingRows } from '../schedules/SchedulesPage';
import { AuditEntryDetails } from './AuditEntryDetails';
import {
  AUDIT_ACTIONS,
  AUDIT_ENTITIES,
  AUDIT_EXPORTS_PATH,
  AUDIT_PATH,
  EMPTY_FILTERS,
  FIRST_DAY,
  LAST_DAY,
  actionLabel,
  actorKindLabel,
  auditCsv,
  auditParams,
  checkFilters,
  csvName,
  entityLabel,
  isFiltered,
  reasonLabel,
  sameId,
  type AuditFilters,
  type FilterRule,
} from './auditLog';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The look of a tab: the current one is underlined (and `aria-current="page"`, which NavLink sets), as the sections of UX-097. */
const tabClasses = ({ isActive }: { isActive: boolean }) =>
  cn(
    '-mb-px flex min-h-touch items-center border-b-2 px-3 text-body hover:bg-accent',
    isActive ? 'border-primary font-semibold text-primary' : 'border-transparent',
  );

/**
 * UX-076, "Bitácora de auditoría y de exportaciones" (09 §3.5; RF-ADM-017, RF-AUT-005, PRV-032; BLK-F1-029 part 29k): its title, what it is, and its
 * two tabs, "Acciones" (this page) and "Exportaciones" (`AUDIT_EXPORTS_PATH`), as links: each tab is a page of its own, as the sections of UX-097.
 * Read only: nothing on it writes.
 */
export function AuditLogLayout({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.auditLog.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.auditLog.intro)}</p>
      <nav
        aria-label={t(($) => $.page.auditLog.tabs.label)}
        className="flex gap-2 border-b border-border"
      >
        <NavLink className={tabClasses} end to={AUDIT_PATH}>
          {t(($) => $.page.auditLog.tabs.actions)}
        </NavLink>
        <NavLink className={tabClasses} to={AUDIT_EXPORTS_PATH}>
          {t(($) => $.page.auditLog.tabs.exports)}
        </NavLink>
      </nav>
      {children}
    </section>
  );
}

/** The key of the pages of the entries that some filters read. */
const entriesKey = (params: AuditEntriesListParams) =>
  [...getAuditEntriesListQueryKey(params), 'pages'] as const;

/**
 * The entries of the log the person reaches, a page at a time and the newest first (07: `GET /audit-entries` with `cursor`, which belongs to the filters
 * that made it: other filters start again from the first page). The log is append-only and never read again by itself: "Aplicar filtros" reads it,
 * from its first page, even with the filters already applied.
 */
function useAuditEntries(params: AuditEntriesListParams) {
  return useInfiniteQuery<
    AuditEntryPage,
    ApiProblem,
    InfiniteData<AuditEntryPage, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: entriesKey(params),
    queryFn: ({ pageParam, signal }) =>
      auditEntriesList(pageParam === null ? params : { ...params, cursor: pageParam }, { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/** The ids of the controls of the filters, which the focus goes to when one of them is wrong. */
const filterIds = {
  action: 'bitacora-accion',
  entityType: 'bitacora-tipo-de-entidad',
  entityId: 'bitacora-id-de-entidad',
  actor: 'bitacora-persona',
  from: 'bitacora-desde',
  to: 'bitacora-hasta',
  sensitiveOnly: 'bitacora-datos-sensibles',
} satisfies Record<keyof AuditFilters, string>;

/**
 * The kind of entity, and the entity, the tab "Exportaciones" asks this tab to show (`navigate` state, never the address: the id of an entity can be the
 * id of a worker, SEC-047), or none.
 */
function presetOf(state: unknown): Partial<AuditFilters> {
  if (typeof state !== 'object' || state === null) {
    return {};
  }

  const entityType = 'entityType' in state ? state.entityType : undefined;
  const entityId = 'entityId' in state ? state.entityId : undefined;
  return {
    ...(typeof entityType === 'string' ? { entityType } : {}),
    ...(typeof entityId === 'string' ? { entityId } : {}),
  };
}

/**
 * The tab "Acciones" of UX-076: the filters of 07 (actor, kind and id of the entity, action, days, and "solo accesos a datos sensibles" as the action
 * `SensitiveDataAccessed`), the entries with a row that opens their detail (before and after in words, with the JSON at hand), "Cargar más" over the
 * cursor of the API, and "Exportar CSV" of the entries loaded. The filters live in the state of the page, never in its address (SEC-047): an actor is
 * the id of a person.
 */
export function AuditActionsPage() {
  const { t } = useTranslation();
  const location = useLocation();
  const [applied, setApplied] = useState<AuditFilters>(() => ({
    ...EMPTY_FILTERS,
    ...presetOf(location.state),
  }));
  const [draft, setDraft] = useState<AuditFilters>(applied);
  // A button of a detail sets the filters from outside the form: a new form, without the messages of what the person had typed.
  const [formKey, setFormKey] = useState(0);
  const resultsRef = useRef<HTMLHeadingElement>(null);
  const queryClient = useQueryClient();

  const params = useMemo(() => auditParams(applied), [applied]);
  const list = useAuditEntries(params);
  const apply = (filters: AuditFilters, moveFocus: boolean) => {
    // Applying reads the log again from its first page, also when the filters do not change (the same key would not ask again): the entries
    // written meanwhile appear, and the CSV of the filters applied has them.
    void queryClient.resetQueries({ queryKey: entriesKey(auditParams(filters)), exact: true });
    setDraft(filters);
    setApplied(filters);
    if (moveFocus) {
      setFormKey((key) => key + 1);
      // 09 §8.2: after a button of a detail narrows the list, the focus goes to the results it now shows.
      requestAnimationFrame(() => {
        resultsRef.current?.focus();
      });
    }
  };

  return (
    <AuditLogLayout>
      <FiltersForm
        draft={draft}
        key={formKey}
        onApply={(filters) => {
          apply(filters, false);
        }}
        onChange={setDraft}
      />
      <p className="max-w-prose text-note text-muted-foreground">
        {t(($) => $.page.auditLog.assistedNote)}
      </p>
      <h2 className="text-heading font-semibold" ref={resultsRef} tabIndex={-1}>
        {t(($) => $.page.auditLog.list.heading)}
      </h2>
      <Results
        filtered={isFiltered(applied)}
        list={list}
        onFilter={(filters) => {
          apply({ ...EMPTY_FILTERS, ...filters }, true);
        }}
      />
    </AuditLogLayout>
  );
}

/** The message of each rule of the filters. */
function ruleMessage(t: Translate, rule: FilterRule): string {
  switch (rule) {
    case 'actorInvalid':
      return t(($) => $.page.auditLog.filters.actorInvalid);
    case 'entityIdInvalid':
      return t(($) => $.page.auditLog.filters.entityIdInvalid);
    case 'dateOutOfRange':
      return t(($) => $.page.auditLog.filters.dateOutOfRange);
    case 'toBeforeFrom':
      return t(($) => $.page.auditLog.filters.toBeforeFrom);
  }
}

/** The actions and the kinds of entity in words, sorted by their words, for the lists of the filters. */
function sortedOptions<T extends string>(values: readonly T[], label: (value: T) => string) {
  return values
    .map((value) => ({ value, label: label(value) }))
    .sort((left, right) => left.label.localeCompare(right.label, 'es-MX'));
}

/**
 * The filters of 07 `GET /audit-entries`, applied together with "Aplicar filtros" (a text of an id is never sent while it is typed). Each rule of the API
 * is checked first and said under its field, and the focus goes to the first wrong one.
 */
function FiltersForm({
  draft,
  onChange,
  onApply,
}: {
  draft: AuditFilters;
  onChange: (filters: AuditFilters) => void;
  onApply: (filters: AuditFilters) => void;
}) {
  const { t } = useTranslation();
  const [errors, setErrors] = useState<Partial<Record<keyof AuditFilters, string>>>({});
  const actions = useMemo(
    () => sortedOptions(AUDIT_ACTIONS, (action) => actionLabel(t, action)),
    [t],
  );
  const entities = useMemo(
    () => sortedOptions(AUDIT_ENTITIES, (entity) => entityLabel(t, entity)),
    [t],
  );
  const set = <K extends keyof AuditFilters>(key: K, value: AuditFilters[K]) => {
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

        onApply({ ...draft, actor: draft.actor.trim(), entityId: draft.entityId.trim() });
      }}
    >
      <fieldset className="flex flex-col gap-4">
        <legend className="sr-only">{t(($) => $.page.auditLog.filters.legend)}</legend>
        <div className="grid gap-4 md:grid-cols-2">
          <FormField id={filterIds.action} label={t(($) => $.page.auditLog.filters.action)}>
            {(control) => (
              <select
                {...control}
                className={controlClasses}
                disabled={draft.sensitiveOnly}
                onChange={(event) => {
                  set('action', event.target.value);
                }}
                value={draft.action}
              >
                <option value="">{t(($) => $.page.auditLog.filters.allActions)}</option>
                {actions.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.label}
                  </option>
                ))}
              </select>
            )}
          </FormField>
          <FormField id={filterIds.entityType} label={t(($) => $.page.auditLog.filters.entityType)}>
            {(control) => (
              <select
                {...control}
                className={controlClasses}
                onChange={(event) => {
                  set('entityType', event.target.value);
                }}
                value={draft.entityType}
              >
                <option value="">{t(($) => $.page.auditLog.filters.allEntities)}</option>
                {entities.map((option) => (
                  <option key={option.value} value={option.value}>
                    {option.label}
                  </option>
                ))}
              </select>
            )}
          </FormField>
          <FormField
            description={t(($) => $.page.auditLog.filters.entityIdHelp)}
            error={errors.entityId}
            id={filterIds.entityId}
            label={t(($) => $.page.auditLog.filters.entityId)}
          >
            {(control) => (
              <input
                {...control}
                autoComplete="off"
                className={controlClasses}
                onChange={(event) => {
                  set('entityId', event.target.value);
                }}
                spellCheck={false}
                type="text"
                value={draft.entityId}
              />
            )}
          </FormField>
          <FormField
            description={t(($) => $.page.auditLog.filters.actorHelp)}
            error={errors.actor}
            id={filterIds.actor}
            label={t(($) => $.page.auditLog.filters.actor)}
          >
            {(control) => (
              <input
                {...control}
                autoComplete="off"
                className={controlClasses}
                onChange={(event) => {
                  set('actor', event.target.value);
                }}
                spellCheck={false}
                type="text"
                value={draft.actor}
              />
            )}
          </FormField>
          <FormField
            description={t(($) => $.page.auditLog.filters.datesHelp)}
            error={errors.from}
            id={filterIds.from}
            label={t(($) => $.page.auditLog.filters.from)}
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
            label={t(($) => $.page.auditLog.filters.to)}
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
        <div className="flex flex-col gap-1">
          <label className="flex min-h-touch items-center gap-2" htmlFor={filterIds.sensitiveOnly}>
            <input
              aria-describedby={`${filterIds.sensitiveOnly}-description`}
              checked={draft.sensitiveOnly}
              className="size-5"
              id={filterIds.sensitiveOnly}
              onChange={(event) => {
                set('sensitiveOnly', event.target.checked);
              }}
              type="checkbox"
            />
            {t(($) => $.page.auditLog.filters.sensitiveOnly)}
          </label>
          <p
            className="text-note text-muted-foreground"
            id={`${filterIds.sensitiveOnly}-description`}
          >
            {t(($) => $.page.auditLog.filters.sensitiveOnlyHelp)}
          </p>
        </div>
      </fieldset>
      <div className="flex flex-wrap gap-3">
        <Button type="submit">{t(($) => $.page.auditLog.filters.apply)}</Button>
        <Button
          onClick={() => {
            setErrors({});
            onApply(EMPTY_FILTERS);
          }}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.auditLog.filters.clear)}
        </Button>
      </div>
    </form>
  );
}

/** The results of the filters: loading, the answers of the API that are not a page, the empty states, and the table with its CSV and "Cargar más". */
function Results({
  list,
  filtered,
  onFilter,
}: {
  list: ReturnType<typeof useAuditEntries>;
  filtered: boolean;
  onFilter: (filters: Partial<AuditFilters>) => void;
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
    return (
      <EmptyState
        body={
          filtered
            ? t(($) => $.page.auditLog.empty.filteredBody)
            : t(($) => $.page.auditLog.empty.body)
        }
        icon={ScrollText}
        title={
          filtered
            ? t(($) => $.page.auditLog.empty.filteredTitle)
            : t(($) => $.page.auditLog.empty.title)
        }
      />
    );
  }

  return (
    <>
      <div className="flex flex-wrap items-start justify-between gap-4">
        <p aria-live="polite" className="text-body" role="status">
          {t(($) => $.page.auditLog.list.loaded, { count: items.length })}{' '}
          {list.hasNextPage && t(($) => $.page.auditLog.list.moreAvailable)}
        </p>
        <CsvButton
          done={(count) => t(($) => $.page.auditLog.csv.done, { count })}
          help={t(($) => $.page.auditLog.csv.help)}
          helpMore={list.hasNextPage ? t(($) => $.page.auditLog.csv.helpMore) : null}
          make={() => auditCsv(t, items)}
          name={() => csvName('acciones')}
          rows={items.length}
        />
      </div>
      <EntriesTable items={items} onFilter={onFilter} />
      <p className="text-note text-muted-foreground">{t(($) => $.page.auditLog.zone)}</p>
      {list.hasNextPage && (
        <div>
          <Button
            aria-busy={list.isFetchingNextPage}
            disabled={list.isFetchingNextPage}
            onClick={() => void list.fetchNextPage()}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.auditLog.list.more)}
          </Button>
        </div>
      )}
    </>
  );
}

/**
 * What the API answered instead of a page: 403 "Sin acceso" (the route already asks for the permission, but the API decides); 404, a person or an entity
 * without entries in reach; 400, a filter it refuses (never its `detail`); no connection; anything else with its support code.
 */
function ListFailure({ error, onRetry }: { error: ApiProblem; onRetry: () => void }) {
  const { t } = useTranslation();
  if (error.status === 403) {
    return <EmptyState icon={Lock} title={t(($) => $.state.forbidden)} />;
  }

  if (error.status === 404) {
    return (
      <EmptyState
        body={t(($) => $.page.auditLog.empty.notFoundBody)}
        icon={SearchX}
        title={t(($) => $.page.auditLog.empty.notFoundTitle)}
      />
    );
  }

  if (error.status === 400) {
    return (
      <ErrorState
        body={t(($) => $.page.auditLog.failure.invalidBody)}
        title={t(($) => $.page.auditLog.failure.invalidTitle)}
      />
    );
  }

  if (error.isNetworkError) {
    return (
      <ErrorState
        body={t(($) => $.page.auditLog.failure.offlineBody)}
        onRetry={onRetry}
        title={t(($) => $.page.auditLog.failure.offlineTitle)}
      />
    );
  }

  return <ErrorState onRetry={onRetry} supportCode={error.supportCode} />;
}

/**
 * "Exportar CSV" of the rows loaded (SUPUESTO of part 29k: 07 has no CSV of the log, so the browser writes it from what it read, and the page says so):
 * the file is made on the click and saved by the browser; a polite live region says how many rows it holds.
 */
export function CsvButton({
  rows,
  make,
  name,
  help,
  helpMore,
  done,
}: {
  rows: number;
  make: () => string;
  name: () => string;
  help: string;
  helpMore: string | null;
  /** What the live region says once the file is saved, with the rows it holds. */
  done: (count: number) => string;
}) {
  const { t } = useTranslation();
  const helpId = useId();
  const [saved, setSaved] = useState<number | null>(null);
  return (
    <div className="flex max-w-md flex-col items-start gap-1">
      <Button
        aria-describedby={helpId}
        onClick={() => {
          browser.saveFile(name(), new Blob([make()], { type: 'text/csv;charset=utf-8' }));
          setSaved(rows);
        }}
        type="button"
        variant="outline"
      >
        {t(($) => $.page.auditLog.csv.button)}
      </Button>
      <p className="text-note text-muted-foreground" id={helpId}>
        {help} {helpMore}
      </p>
      <p aria-live="polite" className="text-note" role="status">
        {saved !== null && done(saved)}
      </p>
    </div>
  );
}

/** The id of the detail of an entry, which its button controls. */
const detailsId = (seq: number | string) => `bitacora-detalle-${String(seq)}`;

/**
 * The entries in a plain table with headers (09 §8.2), each with a button that opens its detail in a row below it (`aria-expanded`, `aria-controls`);
 * the focus stays on the button. Not the virtualized `DataTable`: a detail row is of any height.
 */
function EntriesTable({
  items,
  onFilter,
}: {
  items: readonly AuditEntryView[];
  onFilter: (filters: Partial<AuditFilters>) => void;
}) {
  const { t } = useTranslation();
  const [open, setOpen] = useState<ReadonlySet<string>>(new Set());
  const toggle = (seq: string) => {
    setOpen((current) => {
      const next = new Set(current);
      if (!next.delete(seq)) {
        next.add(seq);
      }

      return next;
    });
  };

  return (
    <div className="overflow-auto rounded-card border border-border">
      <table className="w-full border-collapse text-body-dense">
        <caption className="sr-only">{t(($) => $.page.auditLog.list.caption)}</caption>
        <thead className="bg-muted">
          <tr>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              <span className="sr-only">{t(($) => $.page.auditLog.list.details)}</span>
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.auditLog.list.when)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.auditLog.list.actor)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.auditLog.list.action)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.auditLog.list.entity)}
            </th>
            <th className="px-3 py-2 text-left font-semibold" scope="col">
              {t(($) => $.page.auditLog.list.reason)}
            </th>
          </tr>
        </thead>
        <tbody>
          {items.map((entry) => {
            const seq = String(entry.seq);
            const expanded = open.has(seq);
            return (
              <Fragment key={seq}>
                <EntryRow
                  entry={entry}
                  expanded={expanded}
                  onToggle={() => {
                    toggle(seq);
                  }}
                />
                {expanded && (
                  <tr className="border-t border-border bg-muted/40" id={detailsId(seq)}>
                    <td className="px-3 py-3" colSpan={6}>
                      <AuditEntryDetails entry={entry} onFilter={onFilter} />
                    </td>
                  </tr>
                )}
              </Fragment>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

/** Who did an entry, in words: their kind, their role and "Tú" for the person of the session, with the mark of an assisted access (RF-ADM-017 CA2). */
export function ActorCell({ actor }: { actor: AuditEntryView['actor'] }) {
  const { t } = useTranslation();
  const { userId } = useSession();
  return (
    <span className="flex flex-col items-start gap-1">
      <span>
        {actor.kind === 'User' && sameId(actor.userId, userId)
          ? t(($) => $.page.auditLog.list.self)
          : actorKindLabel(t, actor.kind)}
      </span>
      {actor.kind !== 'System' && (
        <span className="text-muted-foreground">
          {actor.role === null ? t(($) => $.page.auditLog.list.noRole) : roleLabel(t, actor.role)}
        </span>
      )}
      {actor.assistedAccess && (
        <StatusBadge
          label={keyFromSelector(($) => $.page.auditLog.assisted)}
          size="sm"
          status="review"
        />
      )}
    </span>
  );
}

function EntryRow({
  entry,
  expanded,
  onToggle,
}: {
  entry: AuditEntryView;
  expanded: boolean;
  onToggle: () => void;
}) {
  const { t } = useTranslation();
  const action = actionLabel(t, entry.action);
  const Icon = expanded ? ChevronDown : ChevronRight;
  return (
    <tr className="border-t border-border align-top">
      <td className="px-1 py-1">
        <Button
          aria-controls={expanded ? detailsId(entry.seq) : undefined}
          aria-expanded={expanded}
          aria-label={t(($) => $.page.auditLog.list.expand, {
            action,
            ...dayAndTime(entry.occurredAt),
          })}
          className="min-h-9 px-2"
          onClick={onToggle}
          type="button"
          variant="ghost"
        >
          <Icon aria-hidden="true" />
        </Button>
      </td>
      <th className="px-3 py-2 text-left font-normal tabular-nums" scope="row">
        {dateTime(t, entry.occurredAt)}
      </th>
      <td className="px-3 py-2">
        <ActorCell actor={entry.actor} />
      </td>
      <td className="px-3 py-2">{action}</td>
      <td className="px-3 py-2">
        <span className="flex flex-col gap-1">
          <span>{entityLabel(t, entry.entityType)}</span>
          <span className="font-mono text-note break-all text-muted-foreground">
            {entry.entityId}
          </span>
        </span>
      </td>
      <td className="px-3 py-2">
        {entry.reason === null ? (
          <span className="text-muted-foreground">{t(($) => $.page.auditLog.list.noReason)}</span>
        ) : (
          reasonLabel(t, entry.reason)
        )}
      </td>
    </tr>
  );
}
