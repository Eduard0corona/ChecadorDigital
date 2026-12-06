import {
  getVerificationRulesListQueryKey,
  verificationRulesList,
  type ApiProblem,
  type RuleWarningView,
  type VerificationRuleView,
} from '@jornada/api-client';
import { Button, DataTable, EmptyState, ErrorState } from '@jornada/ui-web';
import { useInfiniteQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { CircleAlert, Plus, ShieldCheck } from 'lucide-react';
import { useId, useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { useHoldsOverOthers } from '../../app/session';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE } from '../schedules/paging';
import { VIEW_PERMISSION as ZONES_PERMISSION, zonesPath } from '../zones/zone';
import { PoliciesTabs } from './PoliciesTabs';
import { CHANNELS, METHODS, MODES, valuesOf, type Mode, type ModeValues } from './rule';

/** The permission of the writes on the rules (07: POST and PUT /verification-rules, "ADM (reauth)"); reading needs Policy.View, which the menu asks for. */
export const CONFIGURE_PERMISSION = 'Policy.Configure';

/**
 * What the form leaves to the list when it saves a rule: its name, for the message of the list, and the warnings the API answered (RF-ADM-003 CA2: the
 * work sites where the rule asks for the zone and none is active).
 */
export interface SavedState {
  saved: string;
  warnings?: RuleWarningView[];
}

/** The work site the rule reaches without an active zone (`RuleGeofenceWarnings.WorkSiteWithoutGeofence`). */
const WITHOUT_ZONE = 'WorkSiteWithoutGeofence';

const isWarning = (value: unknown): value is RuleWarningView => {
  if (typeof value !== 'object' || value === null) {
    return false;
  }

  const warning = value as Partial<Record<keyof RuleWarningView, unknown>>;
  return (
    typeof warning.code === 'string' &&
    typeof warning.workSiteId === 'string' &&
    typeof warning.workSiteName === 'string' &&
    typeof warning.message === 'string'
  );
};

/** The state of the history, which may come from anywhere (a reload, another page): only what has the form of a saved rule. */
function savedOf(state: unknown): { name: string; warnings: RuleWarningView[] } | null {
  if (typeof state !== 'object' || state === null) {
    return null;
  }

  const { saved, warnings } = state as { saved?: unknown; warnings?: unknown };
  if (typeof saved !== 'string') {
    return null;
  }

  return { name: saved, warnings: Array.isArray(warnings) ? warnings.filter(isWarning) : [] };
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
  const canSeeZones = useHoldsOverOthers(ZONES_PERMISSION);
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
          {t(($) => $.page.policies.saved, { name: saved.name })}
        </p>
      )}
      {saved !== null && saved.warnings.length > 0 && (
        <RuleWarnings canSeeZones={canSeeZones} warnings={saved.warnings} />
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

/**
 * The warnings of a rule just saved (RF-ADM-003 CA2, "se advierte al guardar la regla"; 09 UX-096): it was saved, and each work site where it asks for
 * the zone without an active one leads to its zones, to whoever may see them. A warning of another kind says what the API wrote.
 */
function RuleWarnings({
  warnings,
  canSeeZones,
}: {
  warnings: RuleWarningView[];
  canSeeZones: boolean;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-2 rounded-card border border-border p-4"
      role="status"
    >
      <h2 className="flex items-center gap-2 font-semibold" id={headingId}>
        <CircleAlert aria-hidden="true" className="size-5 shrink-0" />
        {t(($) => $.page.policies.warnings.title)}
      </h2>
      <ul className="flex list-disc flex-col gap-2 pl-6">
        {warnings.map((warning) => (
          <li key={`${warning.code}-${warning.workSiteId}`}>
            {warning.code === WITHOUT_ZONE ? (
              <>
                {t(($) => $.page.policies.warnings.withoutZone, { name: warning.workSiteName })}{' '}
                {canSeeZones && (
                  <Link
                    aria-label={t(($) => $.page.policies.warnings.zonesLabel, {
                      name: warning.workSiteName,
                    })}
                    className="text-primary underline underline-offset-4"
                    to={zonesPath(warning.workSiteId)}
                  >
                    {t(($) => $.page.policies.warnings.zones)}
                  </Link>
                )}
              </>
            ) : (
              warning.message
            )}
          </li>
        ))}
      </ul>
    </section>
  );
}
