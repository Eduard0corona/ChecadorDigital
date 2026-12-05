import { keyFromSelector } from 'i18next';
import {
  getRegulatoryParameterSetsGetQueryKey,
  getRegulatoryParameterSetsListQueryKey,
  useRegulatoryParameterSetsApprove,
  useRegulatoryParameterSetsGet,
  useRegulatoryParameterSetsList,
  useRegulatoryParameterSetsPublish,
  type ApiProblem,
  type RegulatoryParameterSetDetail,
  type RegulatoryParameterSetSummary,
  type RegulatoryParameterView,
  type StatutoryHolidayView,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import {
  Button,
  DataTable,
  EmptyState,
  ErrorState,
  StatusBadge,
  addDays,
  formatLocalDate,
  type StatusBadgeProps,
  type StatusLabelKey,
} from '@jornada/ui-web';
import { useQueryClient } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { BookMarked, Plus } from 'lucide-react';
import { useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { useSession } from '../../app/session';

/** The permission of the actions on a version (07: create, approve and publish are of PLA); reading needs Platform.View, which the route asks for. */
export const MANAGE_PERMISSION = 'Platform.Manage';

/** The state of a version as the badge of 09 §2.2 says it: a version approved twice and not yet published is not the same as one waiting for its second approval. */
export function versionState(set: RegulatoryParameterSetSummary): {
  status: StatusBadgeProps['status'];
  label: StatusLabelKey;
} {
  switch (set.status) {
    case 'Draft':
      return { status: 'corrected', label: keyFromSelector(($) => $.regulatory.status.draft) };
    case 'PendingSecondApproval':
      return set.secondApprovedByUserId === null
        ? {
            status: 'review',
            label: keyFromSelector(($) => $.regulatory.status.awaitingSecondApproval),
          }
        : { status: 'pending', label: keyFromSelector(($) => $.regulatory.status.approved) };
    case 'Published':
      return { status: 'valid', label: keyFromSelector(($) => $.regulatory.status.published) };
    default:
      return { status: 'invalid', label: keyFromSelector(($) => $.regulatory.status.withdrawn) };
  }
}

/**
 * What the person may do with a version, as the API decides it (RF-PLT-008 CA2, UX-121): approve a draft or the second approval of a version that has
 * one, never their own version (its author) nor twice; publish a version approved twice. The page only hides what the API would refuse anyway: the API
 * and the triggers of the database are the barrier (05 §8.5).
 */
export function versionActions(
  set: RegulatoryParameterSetSummary,
  userId: string,
  canManage: boolean,
): { approve: boolean; publish: boolean; isAuthor: boolean; alreadyApproved: boolean } {
  const isAuthor = set.createdByUserId === userId;
  const alreadyApproved =
    set.firstApprovedByUserId === userId || set.secondApprovedByUserId === userId;
  const open =
    set.status === 'Draft' ||
    (set.status === 'PendingSecondApproval' && set.secondApprovedByUserId === null);
  return {
    approve: canManage && open && !isAuthor && !alreadyApproved,
    publish:
      canManage &&
      set.status === 'PendingSecondApproval' &&
      set.firstApprovedByUserId !== null &&
      set.secondApprovedByUserId !== null,
    isAuthor: open && isAuthor,
    alreadyApproved: open && alreadyApproved,
  };
}

/**
 * UX-121, minimal (10 BLK-F1-001: "lista, nueva versión, aprobar"): the versions of the regulatory catalogue with their state, the rows and days of the
 * one chosen (`?version=`), and its two approvals and its publication. The timeline of validities and the view of differences are outside the minimal
 * version, and the templates of export arrive with BLK-F1-029. A version is never edited here: a correction is a new version (RN-222).
 */
export function RegulatoryCatalogPage() {
  const { t } = useTranslation();
  const session = useSession();
  const [search, setSearch] = useSearchParams();
  const selectedId = search.get('version');
  const canManage = session.permissions.includes(MANAGE_PERMISSION);

  return (
    <>
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold">{t(($) => $.page.regulatory.title)}</h1>
        {canManage && (
          <Button asChild>
            <Link to="/plataforma/catalogo-normativo/nueva">
              <Plus aria-hidden="true" />
              {t(($) => $.page.regulatory.newVersion)}
            </Link>
          </Button>
        )}
      </div>
      <p className="mt-2 mb-8 max-w-prose text-muted-foreground">
        {t(($) => $.page.regulatory.intro)}
      </p>
      <div className="grid gap-8 xl:grid-cols-[1fr_1fr]">
        <VersionList
          onSelect={(id) => {
            setSearch({ version: id });
          }}
          selectedId={selectedId}
        />
        <VersionDetail canManage={canManage} setId={selectedId} userId={session.userId} />
      </div>
    </>
  );
}

function VersionList({
  selectedId,
  onSelect,
}: {
  selectedId: string | null;
  onSelect: (id: string) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const list = useRegulatoryParameterSetsList();
  const columns = useMemo<ColumnDef<RegulatoryParameterSetSummary>[]>(
    () => [
      {
        header: t(($) => $.page.regulatory.list.code),
        accessorKey: 'code',
        cell: ({ row }) => <span className="whitespace-nowrap">{row.original.code}</span>,
      },
      { header: t(($) => $.page.regulatory.list.description), accessorKey: 'description' },
      {
        header: t(($) => $.page.regulatory.list.status),
        id: 'status',
        cell: ({ row }) => {
          const state = versionState(row.original);
          return <StatusBadge label={state.label} size="sm" status={state.status} />;
        },
      },
      {
        header: t(($) => $.page.regulatory.list.parameters),
        id: 'parameters',
        cell: ({ row }) => (
          <span className="tabular-nums">{String(row.original.parameterCount)}</span>
        ),
      },
      {
        header: t(($) => $.page.regulatory.list.holidays),
        id: 'holidays',
        cell: ({ row }) => (
          <span className="tabular-nums">{String(row.original.holidayCount)}</span>
        ),
      },
    ],
    [t],
  );

  return (
    <section aria-labelledby={headingId} className="flex min-w-0 flex-col gap-4">
      <h2 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.regulatory.list.title)}
      </h2>
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && list.data.items.length === 0 && (
        <EmptyState
          body={t(($) => $.page.regulatory.empty.body)}
          icon={BookMarked}
          title={t(($) => $.page.regulatory.empty.title)}
        />
      )}
      {list.isSuccess && list.data.items.length > 0 && (
        <DataTable
          caption={t(($) => $.page.regulatory.list.caption)}
          columns={columns}
          data={list.data.items}
          getRowId={(set) => set.id}
          height={480}
          onSelect={(set) => {
            onSelect(set.id);
          }}
          selectedId={selectedId}
        />
      )}
    </section>
  );
}

/** What the last action on a version left behind: always shown next to its own version, never next to another one. */
type Outcome =
  | { setId: string; kind: 'done'; message: string }
  | { setId: string; kind: 'refused'; message: string }
  | { setId: string; kind: 'failed'; supportCode: string | null };

function VersionDetail({
  setId,
  userId,
  canManage,
}: {
  setId: string | null;
  userId: string;
  canManage: boolean;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const detail = useRegulatoryParameterSetsGet(setId ?? '', { query: { enabled: setId !== null } });

  return (
    <section
      aria-labelledby={headingId}
      className="flex min-w-0 flex-col gap-4 rounded-card border border-border p-4"
    >
      {setId === null && (
        <>
          <h2 className="text-title font-semibold" id={headingId}>
            {t(($) => $.page.regulatory.detail.heading)}
          </h2>
          <p className="text-muted-foreground">{t(($) => $.page.regulatory.detail.none)}</p>
        </>
      )}
      {setId !== null && detail.isPending && (
        <>
          <h2 className="sr-only" id={headingId}>
            {t(($) => $.state.loading)}
          </h2>
          <LoadingRows />
        </>
      )}
      {setId !== null && detail.isError && (
        <>
          <h2 className="sr-only" id={headingId}>
            {t(($) => $.state.error.title)}
          </h2>
          {detail.error.status === 404 ? (
            <p className="text-muted-foreground">{t(($) => $.page.regulatory.detail.notFound)}</p>
          ) : (
            <ErrorState
              onRetry={() => void detail.refetch()}
              supportCode={detail.error.supportCode}
            />
          )}
        </>
      )}
      {setId !== null && detail.isSuccess && (
        <VersionContent
          canManage={canManage}
          detail={detail.data}
          headingId={headingId}
          // A new version chosen starts with no outcome: the result of an action never appears next to another version.
          key={detail.data.set.id}
          userId={userId}
        />
      )}
    </section>
  );
}

function VersionContent({
  detail,
  headingId,
  userId,
  canManage,
}: {
  detail: RegulatoryParameterSetDetail;
  headingId: string;
  userId: string;
  canManage: boolean;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const { set } = detail;
  const state = versionState(set);
  const actions = versionActions(set, userId, canManage);
  const approvals = (set.firstApprovedByUserId ? 1 : 0) + (set.secondApprovedByUserId ? 1 : 0);
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;

  const refresh = () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: getRegulatoryParameterSetsListQueryKey() }),
      queryClient.invalidateQueries({ queryKey: getRegulatoryParameterSetsGetQueryKey(set.id) }),
    ]);
  const onError = (error: ApiProblem) => {
    if (error.code === 'ConflictOfInterest') {
      setOutcome({
        setId: set.id,
        kind: 'refused',
        message: t(($) => $.page.regulatory.detail.conflict),
      });
    } else if (error.code === 'InvalidStateTransition') {
      // Someone else approved or published it meanwhile: read it again, never assume what the other person did.
      setOutcome({
        setId: set.id,
        kind: 'refused',
        message: t(($) => $.page.regulatory.detail.stale),
      });
    } else {
      setOutcome({ setId: set.id, kind: 'failed', supportCode: error.supportCode });
    }

    void refresh();
  };
  const approve = useRegulatoryParameterSetsApprove({
    mutation: {
      onSuccess: (summary) => {
        setOutcome({
          setId: set.id,
          kind: 'done',
          message: t(($) => $.page.regulatory.detail.approved, { code: summary.code }),
        });
        void refresh();
      },
      onError,
    },
  });
  const publish = useRegulatoryParameterSetsPublish({
    mutation: {
      onSuccess: (summary) => {
        setOutcome({
          setId: set.id,
          kind: 'done',
          message: t(($) => $.page.regulatory.detail.published, { code: summary.code }),
        });
        void refresh();
      },
      onError,
    },
  });
  const busy = approve.isPending || publish.isPending;

  return (
    <>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.regulatory.detail.title, { code: set.code })}
        </h2>
        <StatusBadge label={state.label} status={state.status} />
      </div>
      <p>{set.description}</p>
      <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1">
        <dt className="text-muted-foreground">{t(($) => $.page.regulatory.detail.sourceRef)}</dt>
        <dd>{set.sourceRef}</dd>
        <dt className="text-muted-foreground">{t(($) => $.page.regulatory.detail.author)}</dt>
        <dd>
          {set.createdByUserId === null
            ? t(($) => $.page.regulatory.detail.authorSeed)
            : set.createdByUserId === userId
              ? t(($) => $.page.regulatory.detail.authorSelf)
              : t(($) => $.page.regulatory.detail.authorOther)}
        </dd>
        <dt className="text-muted-foreground">{t(($) => $.page.regulatory.detail.approvals)}</dt>
        <dd className="tabular-nums">
          {t(($) => $.page.regulatory.detail.approvalsCount, { approved: approvals })}
        </dd>
        {set.publishedAt !== null && (
          <>
            <dt className="text-muted-foreground">
              {t(($) => $.page.regulatory.detail.publishedAt)}
            </dt>
            <dd className="tabular-nums">
              {formatDate(set.publishedAt, zone)} {formatTime(set.publishedAt, zone)}
            </dd>
          </>
        )}
      </dl>
      {actions.isAuthor && <p>{t(($) => $.page.regulatory.detail.youAreAuthor)}</p>}
      {actions.alreadyApproved && <p>{t(($) => $.page.regulatory.detail.youApproved)}</p>}
      {(actions.approve || actions.publish) && (
        <div className="flex flex-wrap gap-2">
          {actions.approve && (
            <Button
              aria-busy={approve.isPending}
              disabled={busy}
              onClick={() => {
                setOutcome(null);
                approve.mutate({ setId: set.id });
              }}
            >
              {t(($) => $.page.regulatory.detail.approve)}
            </Button>
          )}
          {actions.publish && (
            <Button
              aria-busy={publish.isPending}
              disabled={busy}
              onClick={() => {
                setOutcome(null);
                publish.mutate({ setId: set.id });
              }}
            >
              {t(($) => $.page.regulatory.detail.publish)}
            </Button>
          )}
        </div>
      )}
      {outcome?.setId === set.id && outcome.kind === 'done' && (
        <p role="status">{outcome.message}</p>
      )}
      {outcome?.setId === set.id && outcome.kind === 'refused' && (
        <p className="text-status-danger" role="alert">
          {outcome.message}
        </p>
      )}
      {outcome?.setId === set.id && outcome.kind === 'failed' && (
        <ErrorState supportCode={outcome.supportCode} />
      )}
      <ParameterRows code={set.code} parameters={detail.parameters} />
      <HolidayRows code={set.code} holidays={detail.holidays} />
    </>
  );
}

/**
 * The rows of the version, in a plain table: few rows (a version of 01 §5 has about sixty) whose values differ in length, which the fixed rows of the
 * virtualized `DataTable` would cut. The validity is half-open in the API (`validTo` is the first day without it), so the page shows its last day.
 */
function ParameterRows({
  code,
  parameters,
}: {
  code: string;
  parameters: RegulatoryParameterView[];
}) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h3 className="text-label font-semibold" id={headingId}>
        {t(($) => $.page.regulatory.detail.parametersTitle)}
      </h3>
      {parameters.length === 0 ? (
        <p className="text-muted-foreground">
          {t(($) => $.page.regulatory.detail.parametersEmpty)}
        </p>
      ) : (
        <div className="max-h-[480px] overflow-auto rounded-card border border-border">
          <table className="w-full border-collapse text-body-dense">
            <caption className="sr-only">
              {t(($) => $.page.regulatory.detail.parametersCaption, { code })}
            </caption>
            <thead className="sticky top-0 bg-muted">
              <tr>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.regulatory.detail.key)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.regulatory.detail.value)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.regulatory.detail.validity)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.regulatory.detail.level)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.regulatory.detail.legalBasis)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.regulatory.detail.rowSource)}
                </th>
              </tr>
            </thead>
            <tbody>
              {parameters.map((parameter) => (
                <tr className="border-t border-border align-top" key={parameter.id}>
                  <td className="px-3 py-2 break-all">
                    <code>{parameter.key}</code>
                  </td>
                  <td className="px-3 py-2 break-all">
                    <code>{JSON.stringify(parameter.value)}</code>
                  </td>
                  <td className="px-3 py-2 whitespace-nowrap tabular-nums">
                    {parameter.validTo === null
                      ? t(($) => $.page.regulatory.detail.validFrom, {
                          from: formatLocalDate(parameter.validFrom),
                        })
                      : t(($) => $.page.regulatory.detail.validRange, {
                          from: formatLocalDate(parameter.validFrom),
                          last: formatLocalDate(addDays(parameter.validTo, -1)),
                        })}
                  </td>
                  <td className="px-3 py-2">{levelLabel(t, parameter.level)}</td>
                  <td className="px-3 py-2">{parameter.legalBasis}</td>
                  <td className="px-3 py-2">{parameter.sourceRef}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

function HolidayRows({ code, holidays }: { code: string; holidays: StatutoryHolidayView[] }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h3 className="text-label font-semibold" id={headingId}>
        {t(($) => $.page.regulatory.detail.holidaysTitle)}
      </h3>
      {holidays.length === 0 ? (
        <p className="text-muted-foreground">{t(($) => $.page.regulatory.detail.holidaysEmpty)}</p>
      ) : (
        <div className="max-h-[480px] overflow-auto rounded-card border border-border">
          <table className="w-full border-collapse text-body-dense">
            <caption className="sr-only">
              {t(($) => $.page.regulatory.detail.holidaysCaption, { code })}
            </caption>
            <thead className="sticky top-0 bg-muted">
              <tr>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.regulatory.detail.date)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.regulatory.detail.holidayKey)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.regulatory.detail.scope)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.regulatory.detail.legalBasis)}
                </th>
              </tr>
            </thead>
            <tbody>
              {holidays.map((holiday) => (
                <tr
                  className="border-t border-border align-top"
                  key={`${holiday.date}|${holiday.key}|${holiday.stateCode ?? ''}`}
                >
                  <td className="px-3 py-2 whitespace-nowrap tabular-nums">
                    {formatLocalDate(holiday.date)}
                  </td>
                  <td className="px-3 py-2 break-all">
                    <code>{holiday.key}</code>
                  </td>
                  <td className="px-3 py-2">
                    {holiday.stateCode === null
                      ? t(($) => $.page.regulatory.detail.national)
                      : t(($) => $.page.regulatory.detail.stateElection, {
                          state: holiday.stateCode,
                        })}
                  </td>
                  <td className="px-3 py-2">{holiday.legalBasis}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

const levels = ['F', 'M', 'S', 'I'] as const;

/** The level of 01 §5 in words (F fixed, M minimum, S pending of the STPS, I informative); an unknown one as it came. */
function levelLabel(t: ReturnType<typeof useTranslation>['t'], level: string): string {
  const known = levels.find((candidate) => candidate === level);
  return known === undefined ? level : t(($) => $.page.regulatory.detail.levels[known]);
}

/** The skeleton of 09 §2.5, announced as "Actualizando…". */
function LoadingRows() {
  const { t } = useTranslation();
  return (
    <div aria-busy="true" className="flex flex-col gap-2 rounded-card border border-border p-4">
      <p className="sr-only" role="status">
        {t(($) => $.state.loading)}
      </p>
      {Array.from({ length: 4 }, (_, index) => (
        <div className="h-8 animate-pulse rounded-field bg-muted" key={index} />
      ))}
    </div>
  );
}
