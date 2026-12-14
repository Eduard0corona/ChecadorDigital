import {
  getLegalHoldsListQueryKey,
  getUsersListQueryKey,
  legalHoldsList,
  legalHoldsRelease,
  usersList,
  type ApiProblem,
  type LegalHoldView,
  type UserView,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import {
  Button,
  DataTable,
  EmptyState,
  ErrorState,
  FormField,
  controlClasses,
  formatLocalDate,
} from '@jornada/ui-web';
import {
  useInfiniteQuery,
  useMutation,
  useQueryClient,
  type InfiniteData,
  type QueryClient,
} from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { FileLock, Plus } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useSearchParams } from 'react-router';
import { useIdempotencyKey } from '../../app/idempotency';
import { useHoldsOverOthers, useRecentAuthentication, useSession } from '../../app/session';
import { REFERENCE_ZONE } from '../authority/authorityExport';
import { ReauthNotice } from '../network/ReauthNotice';
import { pageParams, PAGE_SIZE, usePages, type Page } from '../schedules/paging';
import { LoadingRows } from '../schedules/SchedulesPage';
import { useTargetNames, type TargetName } from '../schedules/targets';
import {
  CATEGORIES,
  LEGAL_HOLDS,
  PLACE_PERMISSION,
  REASON_MAX,
  RELEASE_PERMISSION,
  SCOPE_TYPES,
  STATUSES,
  filtersFromSearch,
  holdFailureOf,
  listParams,
  periodOf,
  readsAgainAfter,
  sameId,
  searchOf,
  type HoldFailure,
  type HoldFilters,
} from './legalHolds';
import { PrivacyTabs } from './PrivacyTabs';

type Translate = ReturnType<typeof useTranslation>['t'];

/** What the form leaves to the list when it places a hold: its case reference, for the message of the list. */
export interface PlacedState {
  placed: string;
}

function placedOf(state: unknown): string | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const placed = (state as { placed?: unknown }).placed;
  return typeof placed === 'string' ? placed : null;
}

/** A kind of scope in words; one this web does not know yet is shown as the API names it. */
export function scopeLabel(t: Translate, scopeType: string): string {
  const known = SCOPE_TYPES.find((type) => type === scopeType);
  return known === undefined ? scopeType : t(($) => $.page.legalHolds.scopes[known]);
}

/** A category of data in words; one this web does not know yet is shown as the API names it. */
export function categoryLabel(t: Translate, category: string): string {
  const known = CATEGORIES.find((name) => name === category);
  return known === undefined ? category : t(($) => $.page.legalHolds.categories[known]);
}

/** The state of a hold in words; one this web does not know yet is shown as the API names it. */
function statusLabel(t: Translate, status: string): string {
  const known = STATUSES.find((name) => name === status);
  return known === undefined ? status : t(($) => $.page.legalHolds.statuses[known]);
}

/** The period of the data of a hold in words (inclusive, 06 ENT-LegalHold). */
function periodLabel(t: Translate, hold: LegalHoldView): string {
  const period = periodOf(hold);
  switch (period.kind) {
    case 'all':
      return t(($) => $.page.legalHolds.list.allDays);
    case 'since':
      return t(($) => $.page.legalHolds.list.since, { from: formatLocalDate(period.from) });
    case 'until':
      return t(($) => $.page.legalHolds.list.until, { to: formatLocalDate(period.to) });
    case 'between':
      return t(($) => $.page.legalHolds.list.between, {
        from: formatLocalDate(period.from),
        to: formatLocalDate(period.to),
      });
  }
}

/** A day and a time of an instant of the API, in the time of Mexico City (the session carries no zone; the page says so). */
function dateTime(t: Translate, instant: string): string {
  return t(($) => $.page.legalHolds.dateTime, {
    date: formatDate(instant, REFERENCE_ZONE),
    time: formatTime(instant, REFERENCE_ZONE),
  });
}

/** The subject a hold names, for the names of the lists of Organization: the whole tenant has none, its kind says it. */
const targetOf = (scopeType: string, scopeId: string | null) => ({
  targetType: scopeType,
  targetId: scopeType === 'Tenant' ? null : scopeId,
});

/**
 * The holds of the tenant that the person reads, a page at a time (07: GET /legal-holds with `status`, `scopeType`, `scopeId` and `cursor`), the most
 * recent first. Its key starts with the key of the list, so placing or releasing a hold, which invalidate that key, read them again.
 */
function useHoldPages(filters: HoldFilters) {
  const params = listParams(filters);
  return useInfiniteQuery<
    Page<LegalHoldView>,
    ApiProblem,
    InfiniteData<Page<LegalHoldView>, string | null>,
    readonly unknown[],
    string | null
  >({
    queryKey: [...getLegalHoldsListQueryKey({ ...params, limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) => legalHoldsList(pageParams(params, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * The names of the people who placed or released the holds, read from the list of users only by whoever reads it (07: GET /users, `Role.Manage`, the
 * administrator), page by page while a name is missing. The person of the session is "Tú"; anybody else is named only when the list was read.
 */
function usePersonNames(ids: readonly string[]): (id: string) => string | undefined {
  const { t } = useTranslation();
  const { userId } = useSession();
  const allowed = useHoldsOverOthers('Role.Manage');
  const others = ids.filter((id) => !sameId(id, userId));
  const complete = (read: readonly UserView[]) =>
    others.every((id) => read.some((user) => sameId(user.id, id)));
  const { query, items } = usePages<UserView>({
    queryKey: [...getUsersListQueryKey({ limit: PAGE_SIZE }), 'names'],
    fetchPage: (cursor, signal) => usersList(pageParams({}, cursor), { signal }),
    enabled: allowed && others.length > 0,
    complete,
  });
  const reading =
    allowed &&
    others.length > 0 &&
    !query.isError &&
    (query.isPending || (query.hasNextPage && !complete(items)));
  return (id) => {
    if (sameId(id, userId)) {
      return t(($) => $.page.legalHolds.self);
    }

    const found = items.find((user) => sameId(user.id, id));
    if (found !== undefined) {
      return found.displayName;
    }

    return reading ? undefined : t(($) => $.page.legalHolds.someone);
  };
}

/**
 * After a release, or after one that found the hold changed, released or gone: the list is read again, every page and filter of it, so the detail and
 * the `ETag` a new release would send are the current ones.
 */
async function readHoldsAgain(queryClient: QueryClient) {
  await queryClient.invalidateQueries({ queryKey: getLegalHoldsListQueryKey() });
}

/**
 * UX-099, the tab "Retención por litigio" (D28, RF-AUT-008, PRV-025; BLK-F1-033 part 33j-3): the holds that suspend the suppression of the categories
 * they name, active and released, with their scope, case reference, reason, and who placed and released them and when. "Nuevo congelamiento" places
 * one and "Levantar" releases it with a reason; both ask for a recent authentication (07 §2.2). The list shows only what the API answers to the person
 * (a scope narrower than the tenant reads the holds of what it reaches, 33d), and a hold is never edited or deleted: a released one stays in the list.
 */
export function LegalHoldsPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const location = useLocation();
  const [search, setSearch] = useSearchParams();
  const filters = useMemo(() => filtersFromSearch(search), [search]);
  const canPlace = useHoldsOverOthers(PLACE_PERMISSION);
  const placed = placedOf(location.state);
  const [released, setReleased] = useState<string | null>(null);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [releasing, setReleasing] = useState(false);
  const list = useHoldPages(filters);
  const holds = useMemo(() => list.data?.pages.flatMap((page) => page.items) ?? [], [list.data]);
  const selected = holds.find((hold) => hold.id === selectedId) ?? null;
  const targets = useMemo(
    () => [
      ...holds.map((hold) => targetOf(hold.scopeType, hold.scopeId)),
      ...(filters.scopeType === null ? [] : [targetOf(filters.scopeType, filters.scopeId)]),
    ],
    [holds, filters],
  );
  const nameOf = useTargetNames(targets);
  const people = useMemo(
    () =>
      holds.flatMap((hold) =>
        hold.releasedByUserId === null
          ? [hold.placedByUserId]
          : [hold.placedByUserId, hold.releasedByUserId],
      ),
    [holds],
  );
  const personOf = usePersonNames(people);
  const subjectOf = (scopeType: string, scopeId: string | null): TargetName =>
    scopeType === 'Tenant'
      ? t(($) => $.page.legalHolds.wholeTenant)
      : nameOf(targetOf(scopeType, scopeId));
  const message =
    released !== null
      ? t(($) => $.page.legalHolds.released, { caseReference: released })
      : placed !== null
        ? t(($) => $.page.legalHolds.placed, { caseReference: placed })
        : null;
  const change = (next: HoldFilters) => {
    // Replaced, not pushed: each select would otherwise leave a step in the history of the browser. The detail of another list closes.
    setSearch(searchOf(next), { replace: true });
    setSelectedId(null);
    setReleasing(false);
  };
  const filtered =
    filters.status !== null || filters.scopeType !== null || filters.scopeId !== null;
  const subjectMissing = list.isError && list.error.status === 404 && filters.scopeId !== null;

  const columns: ColumnDef<LegalHoldView>[] = [
    {
      header: t(($) => $.page.legalHolds.list.scope),
      id: 'scope',
      cell: ({ row }) => (
        <span className="flex flex-col">
          <span className="text-muted-foreground">{scopeLabel(t, row.original.scopeType)}</span>
          <Name name={subjectOf(row.original.scopeType, row.original.scopeId)} />
        </span>
      ),
    },
    {
      header: t(($) => $.page.legalHolds.list.caseReference),
      id: 'caseReference',
      // UX-099 lists the reason with the case; the list keeps its first line and the detail shows it whole.
      cell: ({ row }) => (
        <span className="flex flex-col">
          <span className="break-words">{row.original.caseReference}</span>
          <span className="line-clamp-1 break-words text-muted-foreground">
            {row.original.reason}
          </span>
        </span>
      ),
    },
    {
      header: t(($) => $.page.legalHolds.list.period),
      id: 'period',
      cell: ({ row }) => <span className="tabular-nums">{periodLabel(t, row.original)}</span>,
    },
    {
      header: t(($) => $.page.legalHolds.list.status),
      id: 'status',
      cell: ({ row }) => statusLabel(t, row.original.status),
    },
    {
      header: t(($) => $.page.legalHolds.list.placed),
      id: 'placed',
      cell: ({ row }) => (
        <span className="flex flex-col">
          <span className="whitespace-nowrap tabular-nums">
            {dateTime(t, row.original.placedAt)}
          </span>
          <span className="text-muted-foreground">
            <Name name={personOf(row.original.placedByUserId)} />
          </span>
        </span>
      ),
    },
  ];

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.privacy.title)}
      </h1>
      <PrivacyTabs />
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h2 className="font-semibold">{t(($) => $.page.legalHolds.title)}</h2>
        {canPlace && (
          <Button asChild>
            <Link to={`${LEGAL_HOLDS}/nuevo`}>
              <Plus aria-hidden="true" />
              {t(($) => $.page.legalHolds.add)}
            </Link>
          </Button>
        )}
      </div>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.legalHolds.intro)}</p>
      <p className="text-note text-muted-foreground">{t(($) => $.page.legalHolds.zone)}</p>
      {message !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {message}
        </p>
      )}
      <Filters
        filters={filters}
        onChange={change}
        subjectName={
          filters.scopeType === null ? undefined : subjectOf(filters.scopeType, filters.scopeId)
        }
      />
      {list.isPending && <LoadingRows />}
      {subjectMissing && (
        // The filter above leads back to every hold ("Ver los de todos").
        <EmptyState
          body={t(($) => $.page.legalHolds.subjectNotFound.body)}
          icon={FileLock}
          title={t(($) => $.page.legalHolds.subjectNotFound.title)}
        />
      )}
      {list.isError && !subjectMissing && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && holds.length === 0 && (
        <EmptyState
          body={t(($) =>
            filtered ? $.page.legalHolds.emptyFiltered.body : $.page.legalHolds.empty.body,
          )}
          icon={FileLock}
          title={t(($) =>
            filtered ? $.page.legalHolds.emptyFiltered.title : $.page.legalHolds.empty.title,
          )}
        />
      )}
      {list.isSuccess && holds.length > 0 && (
        <>
          <DataTable
            caption={t(($) => $.page.legalHolds.list.caption)}
            columns={columns}
            data={holds}
            getRowId={(hold) => hold.id}
            height={480}
            onSelect={(hold) => {
              setSelectedId(hold.id);
              setReleasing(false);
            }}
            rowHeight={64}
            selectedId={selectedId}
          />
          {selected === null && (
            <p className="text-muted-foreground">{t(($) => $.page.legalHolds.list.choose)}</p>
          )}
        </>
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
            {t(($) => $.page.legalHolds.list.more)}
          </Button>
        </div>
      )}
      {selected !== null && (
        <Detail
          filters={filters}
          hold={selected}
          onClose={() => {
            setSelectedId(null);
            setReleasing(false);
          }}
          onOnlySubject={() => {
            change({
              status: null,
              scopeType: SCOPE_TYPES.find((type) => type === selected.scopeType) ?? null,
              scopeId: selected.scopeId,
            });
          }}
          onRelease={() => {
            setReleased(null);
            setReleasing(true);
          }}
          personOf={personOf}
          subject={subjectOf(selected.scopeType, selected.scopeId)}
        />
      )}
      {selected !== null && releasing && (
        <Release
          hold={selected}
          key={selected.id}
          onCancel={() => {
            setReleasing(false);
          }}
          onDone={(caseReference) => {
            setReleasing(false);
            setReleased(caseReference);
          }}
        />
      )}
    </section>
  );
}

/** The filters of the list that the API offers: the state and the kind of scope, and the subject a detail chose ("Ver solo …"). */
function Filters({
  filters,
  onChange,
  subjectName,
}: {
  filters: HoldFilters;
  onChange: (filters: HoldFilters) => void;
  /** The name of the subject of the filter, if it has one. */
  subjectName: TargetName | undefined;
}) {
  const { t } = useTranslation();
  const statusId = useId();
  const scopeId = useId();
  return (
    <fieldset className="flex flex-col gap-3">
      <legend className="sr-only">{t(($) => $.page.legalHolds.filters.label)}</legend>
      <div className="grid gap-4 sm:grid-cols-2 lg:max-w-2xl">
        <FormField id={statusId} label={t(($) => $.page.legalHolds.filters.status)}>
          {(control) => (
            <select
              className={controlClasses}
              onChange={(event) => {
                onChange({
                  ...filters,
                  status: STATUSES.find((status) => status === event.target.value) ?? null,
                });
              }}
              value={filters.status ?? ''}
              {...control}
            >
              <option value="">{t(($) => $.page.legalHolds.filters.any)}</option>
              {STATUSES.map((status) => (
                <option key={status} value={status}>
                  {statusLabel(t, status)}
                </option>
              ))}
            </select>
          )}
        </FormField>
        <FormField id={scopeId} label={t(($) => $.page.legalHolds.filters.scope)}>
          {(control) => (
            <select
              className={controlClasses}
              onChange={(event) => {
                onChange({
                  ...filters,
                  scopeType: SCOPE_TYPES.find((type) => type === event.target.value) ?? null,
                  scopeId: null,
                });
              }}
              value={filters.scopeType ?? ''}
              {...control}
            >
              <option value="">{t(($) => $.page.legalHolds.filters.any)}</option>
              {SCOPE_TYPES.map((type) => (
                <option key={type} value={type}>
                  {scopeLabel(t, type)}
                </option>
              ))}
            </select>
          )}
        </FormField>
      </div>
      {filters.scopeType !== null && filters.scopeId !== null && (
        <div className="flex flex-wrap items-center gap-2 rounded-card border border-border p-3">
          <span>{t(($) => $.page.legalHolds.filters.subject)}</span>
          <span className="flex flex-col font-semibold">
            <span>{scopeLabel(t, filters.scopeType)}</span>
            <Name name={subjectName} />
          </span>
          <Button
            onClick={() => {
              onChange({ ...filters, scopeType: null, scopeId: null });
            }}
            type="button"
            variant="link"
          >
            {t(($) => $.page.legalHolds.filters.clearSubject)}
          </Button>
        </div>
      )}
    </fieldset>
  );
}

/** The detail of a hold: everything the list answers of it, and what the person can do with it. */
function Detail({
  hold,
  filters,
  subject,
  personOf,
  onRelease,
  onOnlySubject,
  onClose,
}: {
  hold: LegalHoldView;
  filters: HoldFilters;
  subject: TargetName;
  personOf: (id: string) => string | undefined;
  onRelease: () => void;
  onOnlySubject: () => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const canRelease = useHoldsOverOthers(RELEASE_PERMISSION);
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
  }, [hold.id]);
  const onlySubject =
    hold.scopeType !== 'Tenant' &&
    !(filters.scopeId !== null && sameId(filters.scopeId, hold.scopeId));
  const item = (label: string, value: ReactNode) => (
    <div className="flex flex-col gap-1 sm:flex-row sm:gap-4">
      <dt className="font-medium sm:w-56 sm:shrink-0">{label}</dt>
      <dd className="break-words">{value}</dd>
    </div>
  );

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-4 rounded-card border border-border p-4"
    >
      <h3 className="font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {t(($) => $.page.legalHolds.detail.title, { caseReference: hold.caseReference })}
      </h3>
      <dl className="flex flex-col gap-3">
        {item(
          t(($) => $.page.legalHolds.detail.scope),
          <span className="flex flex-col">
            <span>{scopeLabel(t, hold.scopeType)}</span>
            <Name name={subject} />
            {hold.scopeType !== 'Tenant' && subject === null && (
              <span className="font-mono text-muted-foreground">{hold.scopeId}</span>
            )}
          </span>,
        )}
        {item(
          t(($) => $.page.legalHolds.detail.categories),
          <ul className="list-disc pl-5">
            {hold.categories.map((category) => (
              <li key={category}>{categoryLabel(t, category)}</li>
            ))}
          </ul>,
        )}
        {item(
          t(($) => $.page.legalHolds.detail.period),
          periodLabel(t, hold),
        )}
        {item(
          t(($) => $.page.legalHolds.detail.caseReference),
          hold.caseReference,
        )}
        {item(
          t(($) => $.page.legalHolds.detail.reason),
          <span className="whitespace-pre-line">{hold.reason}</span>,
        )}
        {item(
          t(($) => $.page.legalHolds.detail.status),
          statusLabel(t, hold.status),
        )}
        {item(
          t(($) => $.page.legalHolds.detail.placedAt),
          dateTime(t, hold.placedAt),
        )}
        {item(
          t(($) => $.page.legalHolds.detail.placedBy),
          <Name name={personOf(hold.placedByUserId)} />,
        )}
        {hold.releasedAt !== null &&
          item(
            t(($) => $.page.legalHolds.detail.releasedAt),
            dateTime(t, hold.releasedAt),
          )}
        {hold.releasedByUserId !== null &&
          item(
            t(($) => $.page.legalHolds.detail.releasedBy),
            <Name name={personOf(hold.releasedByUserId)} />,
          )}
        {hold.releaseReason !== null &&
          item(
            t(($) => $.page.legalHolds.detail.releaseReason),
            <span className="whitespace-pre-line">{hold.releaseReason}</span>,
          )}
        {item(
          t(($) => $.page.legalHolds.detail.id),
          <span className="font-mono">{hold.id}</span>,
        )}
      </dl>
      <div className="flex flex-wrap gap-2">
        {canRelease && hold.status === 'Active' && (
          <Button onClick={onRelease} type="button">
            {t(($) => $.page.legalHolds.detail.release)}
          </Button>
        )}
        {onlySubject && (
          <Button onClick={onOnlySubject} type="button" variant="outline">
            {t(($) => $.page.legalHolds.detail.onlySubject)}
          </Button>
        )}
        <Button onClick={onClose} type="button" variant="outline">
          {t(($) => $.page.legalHolds.detail.close)}
        </Button>
      </div>
    </section>
  );
}

/** The words of the notice of a recent authentication on this page. */
function useReauthTexts() {
  const { t } = useTranslation();
  return {
    title: t(($) => $.page.legalHolds.reauth.title),
    body: t(($) => $.page.legalHolds.reauth.body),
    expired: t(($) => $.page.legalHolds.reauth.expired),
  };
}

/** What a release answered that the panel shows in its place. */
interface ReleaseFailure {
  kind: HoldFailure;
  problem: ApiProblem;
}

/**
 * "Levantar" (07: POST /legal-holds/{id}/release) with its reason, its `Idempotency-Key` and the `ETag` of the hold as the list read it (07 §1.6:
 * If-Match), so a hold changed by someone else in between is not released blind. Without a recent authentication it asks to confirm the identity
 * first. The panel takes the focus when it opens, so a keyboard or a screen reader lands on the question.
 */
function Release({
  hold,
  onCancel,
  onDone,
}: {
  hold: LegalHoldView;
  onCancel: () => void;
  onDone: (caseReference: string) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const reasonId = useId();
  const queryClient = useQueryClient();
  const recent = useRecentAuthentication();
  const reauthTexts = useReauthTexts();
  const [reason, setReason] = useState('');
  const [reasonError, setReasonError] = useState<string | null>(null);
  const [failure, setFailure] = useState<ReleaseFailure | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  useEffect(() => {
    heading.current?.focus();
  }, []);

  const keyFor = useIdempotencyKey();
  const release = useMutation<
    LegalHoldView,
    ApiProblem,
    { id: string; etag: string; reason: string }
  >({
    mutationFn: (sent) =>
      legalHoldsRelease(
        sent.id,
        { reason: sent.reason },
        {
          headers: {
            'Idempotency-Key': keyFor({ release: sent.id, reason: sent.reason }),
            'If-Match': sent.etag,
          },
        },
      ),
    onSuccess: async (done) => {
      await readHoldsAgain(queryClient);
      onDone(done.caseReference);
    },
    onError: async (error) => {
      const kind = holdFailureOf(error);
      const onReason = kind === 'invalid' ? error.problem.errors?.reason : undefined;
      if (onReason !== undefined) {
        setReasonError(onReason.join(' '));
        return;
      }

      setFailure({ kind, problem: error });
      if (readsAgainAfter(kind)) {
        await readHoldsAgain(queryClient);
      }
    },
  });

  // A failure that ends the attempt: the hold is no longer what the panel read, or the API refused the person. Another one keeps the button, with the
  // same key for the same reason.
  const ended =
    failure !== null &&
    (failure.kind === 'changed' ||
      failure.kind === 'released' ||
      failure.kind === 'notFound' ||
      failure.kind === 'applied' ||
      failure.kind === 'forbidden');

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h3 className="font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {t(($) => $.page.legalHolds.release.title, { caseReference: hold.caseReference })}
      </h3>
      {!recent || failure?.kind === 'reauth' ? (
        <ReauthNotice expired={failure?.kind === 'reauth'} texts={reauthTexts} />
      ) : (
        <form
          className="flex flex-col gap-3"
          noValidate
          onSubmit={(event) => {
            event.preventDefault();
            const text = reason.trim();
            if (text.length === 0 || text.length > REASON_MAX) {
              setReasonError(t(($) => $.page.legalHolds.release.reasonError));
              document.getElementById(reasonId)?.focus();
              return;
            }

            setReasonError(null);
            setFailure(null);
            release.mutate({ id: hold.id, etag: hold.etag, reason: text });
          }}
        >
          <p className="max-w-prose">{t(($) => $.page.legalHolds.release.body)}</p>
          <FormField
            description={t(($) => $.page.legalHolds.release.reasonHelp)}
            error={reasonError ?? undefined}
            id={reasonId}
            label={t(($) => $.page.legalHolds.release.reason)}
            required
          >
            {(control) => (
              <textarea
                className={controlClasses}
                maxLength={REASON_MAX}
                onChange={(event) => {
                  setReason(event.target.value);
                }}
                rows={3}
                value={reason}
                {...control}
              />
            )}
          </FormField>
          {failure !== null && <ReleaseFailureText failure={failure} />}
          <div className="flex flex-wrap gap-2">
            {!ended && (
              <Button aria-busy={release.isPending} disabled={release.isPending} type="submit">
                {t(($) => $.page.legalHolds.release.confirm)}
              </Button>
            )}
            <Button onClick={onCancel} type="button" variant="outline">
              {t(($) => $.page.legalHolds.release.cancel)}
            </Button>
          </div>
        </form>
      )}
      {(!recent || failure?.kind === 'reauth') && (
        <div>
          <Button onClick={onCancel} type="button" variant="outline">
            {t(($) => $.page.legalHolds.release.cancel)}
          </Button>
        </div>
      )}
    </section>
  );
}

/** What a failed release says, in its own words or as the error state with its support code. */
function ReleaseFailureText({ failure }: { failure: ReleaseFailure }) {
  const { t } = useTranslation();
  const { kind, problem } = failure;
  switch (kind) {
    case 'forbidden':
      return (
        <ErrorState
          body={t(($) => $.page.legalHolds.release.forbidden.body)}
          supportCode={problem.supportCode}
          title={t(($) => $.page.legalHolds.release.forbidden.title)}
        />
      );
    case 'unreachable':
      return (
        <ErrorState
          body={t(($) => $.page.legalHolds.release.unreachable)}
          supportCode={problem.supportCode}
        />
      );
    case 'changed':
    case 'released':
    case 'notFound':
    case 'busy':
    case 'running':
    case 'applied':
    case 'precondition':
      return <p role="alert">{t(($) => $.page.legalHolds.release[kind])}</p>;
    default:
      return <ErrorState supportCode={problem.supportCode} />;
  }
}

/** A name that may still be on its way (a short placeholder) or that cannot be read (the reason, muted). */
function Name({ name }: { name: TargetName }) {
  const { t } = useTranslation();
  if (name === undefined) {
    return <span className="text-muted-foreground">{t(($) => $.state.loading)}</span>;
  }

  return name === null ? (
    <span className="text-muted-foreground">{t(($) => $.page.legalHolds.list.unknownName)}</span>
  ) : (
    <>{name}</>
  );
}
