import {
  getVerificationRulesListQueryKey,
  verificationRulesList,
  type ApiProblem,
  type VerificationRuleView,
} from '@jornada/api-client';
import { Button, DataTable, EmptyState, ErrorState } from '@jornada/ui-web';
import { useInfiniteQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { Plus, ShieldCheck } from 'lucide-react';
import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE } from '../schedules/paging';
import { PoliciesTabs } from './PoliciesTabs';
import { CHANNELS, METHODS, MODES, valuesOf, type Mode, type ModeValues } from './rule';

/** The permission of the writes on the rules (07: POST and PUT /verification-rules, "ADM (reauth)"); reading needs Policy.View, which the menu asks for. */
export const CONFIGURE_PERMISSION = 'Policy.Configure';

/** What the form leaves to the list when it saves a rule: its name, for the message of the list. */
export interface SavedState {
  saved: string;
}

function savedOf(state: unknown): string | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const saved = (state as { saved?: unknown }).saved;
  return typeof saved === 'string' ? saved : null;
}

type Translate = ReturnType<typeof useTranslation>['t'];

const either = new Intl.ListFormat('es-MX', { type: 'disjunction' });
const both = new Intl.ListFormat('es-MX', { type: 'conjunction' });

/** The channels of a mode in words ("App, Web"). */
export function channelsText(t: Translate, mode: ModeValues): string {
  return CHANNELS.filter((channel) => mode.channels[channel])
    .map((channel) => t(($) => $.page.policies.channels[channel]))
    .join(', ');
}

/** The rows of a mode in words: one method of each row ("o") and every row ("y"); a mode without rows asks for none. */
export function methodsText(t: Translate, mode: ModeValues): string {
  if (mode.rows.length === 0) {
    return t(($) => $.page.policies.list.noMethod);
  }

  return both.format(
    mode.rows.map((row) =>
      either.format(
        METHODS.filter((method) => row[method]).map((method) =>
          t(($) => $.page.policies.methods[method]),
        ),
      ),
    ),
  );
}

/** The state of a rule in words; one this web does not know yet is shown as the API names it. */
function statusLabel(t: Translate, status: string): string {
  return status === 'Active' || status === 'Inactive'
    ? t(($) => $.page.policies.statuses[status])
    : status;
}

/**
 * The rules of the tenant by name, a page at a time (07: GET /verification-rules with `cursor`). Its key starts with the key of the list, so saving a
 * rule, which invalidates that key, reads them again.
 */
function useVerificationRules() {
  return useInfiniteQuery<
    Awaited<ReturnType<typeof verificationRulesList>>,
    ApiProblem,
    { pages: Awaited<ReturnType<typeof verificationRulesList>>[] },
    readonly unknown[],
    string | null
  >({
    queryKey: [...getVerificationRulesListQueryKey({ limit: PAGE_SIZE }), 'pages'],
    queryFn: ({ pageParam, signal }) =>
      verificationRulesList(pageParams({}, pageParam), { signal }),
    initialPageParam: null,
    getNextPageParam: (page) => page.nextCursor,
  });
}

/**
 * UX-096, partial (10 BLK-F1-005: "UX-096 ... con confirmación «afecta a N»"): the rules of verification of the tenant, with what each asks in each mode
 * of the day (RN-141: its channels, and one method of each row), and the way to a new one or to change one. The values that assign them to a level come
 * with the next part.
 */
export function VerificationRulesPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const canConfigure = useHoldsOverOthers(CONFIGURE_PERMISSION);
  const saved = savedOf(useLocation().state);
  const list = useVerificationRules();
  const rules = list.data?.pages.flatMap((page) => page.items) ?? [];
  const columns = useMemo<ColumnDef<VerificationRuleView>[]>(
    () => [
      { header: t(($) => $.page.policies.list.name), accessorKey: 'name' },
      {
        header: t(($) => $.page.policies.list.version),
        id: 'version',
        cell: ({ row }) => <span className="tabular-nums">{String(row.original.version)}</span>,
      },
      ...MODES.map((mode: Mode): ColumnDef<VerificationRuleView> => ({
        header: t(($) => $.page.policies.modes[mode]),
        id: mode,
        cell: ({ row }) => {
          const values = valuesOf(row.original.name, row.original.expression).values.modes[mode];
          return (
            <span className="flex flex-col">
              <span>{channelsText(t, values)}</span>
              <span className="text-muted-foreground">{methodsText(t, values)}</span>
            </span>
          );
        },
      })),
      {
        header: t(($) => $.page.policies.list.status),
        id: 'status',
        cell: ({ row }) => statusLabel(t, row.original.status),
      },
      ...(canConfigure
        ? [
            {
              header: () => <span className="sr-only">{t(($) => $.page.policies.list.edit)}</span>,
              id: 'edit',
              cell: ({ row }) => (
                <Link
                  aria-label={t(($) => $.page.policies.list.editRule, { name: row.original.name })}
                  className="text-primary underline underline-offset-4"
                  to={`/configuracion/politicas/reglas/${encodeURIComponent(row.original.id)}`}
                >
                  {t(($) => $.page.policies.list.edit)}
                </Link>
              ),
            } satisfies ColumnDef<VerificationRuleView>,
          ]
        : []),
    ],
    [t, canConfigure],
  );

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <h1 className="text-title font-semibold" id={headingId}>
          {t(($) => $.page.policies.title)}
        </h1>
        {canConfigure && (
          <Button asChild>
            <Link to="/configuracion/politicas/reglas/nueva">
              <Plus aria-hidden="true" />
              {t(($) => $.page.policies.newRule)}
            </Link>
          </Button>
        )}
      </div>
      <PoliciesTabs />
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.policies.intro)}</p>
      {saved !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.policies.saved, { name: saved })}
        </p>
      )}
      {list.isPending && <LoadingRows />}
      {list.isError && (
        <ErrorState onRetry={() => void list.refetch()} supportCode={list.error.supportCode} />
      )}
      {list.isSuccess && rules.length === 0 && (
        <EmptyState
          body={t(($) => $.page.policies.empty.body)}
          icon={ShieldCheck}
          title={t(($) => $.page.policies.empty.title)}
        />
      )}
      {list.isSuccess && rules.length > 0 && (
        <DataTable
          caption={t(($) => $.page.policies.list.caption)}
          columns={columns}
          data={rules}
          getRowId={(rule) => rule.id}
          height={480}
          rowHeight={72}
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
            {t(($) => $.page.policies.list.more)}
          </Button>
        </div>
      )}
    </section>
  );
}
