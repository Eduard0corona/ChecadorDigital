import {
  effectivePolicyGet,
  getEffectivePolicyGetQueryKey,
  getVerificationRulesListQueryKey,
  verificationRulesList,
  type ApiProblem,
  type EffectivePolicyItem,
  type EffectivePolicyView,
  type VerificationRuleView,
} from '@jornada/api-client';
import { DataTable, ErrorState, FormField, controlClasses, formatLocalDate } from '@jornada/ui-web';
import { useQuery } from '@tanstack/react-query';
import type { ColumnDef } from '@tanstack/react-table';
import { useId, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import { levelLabel, useTargetNames, type TargetName } from '../schedules/targets';
import { serverToday } from './group';
import { PoliciesTabs } from './PoliciesTabs';
import { WorkerSearch, type WorkerChoice } from './WorkerSearch';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The policies of the catalogue (03 §12.3) in its order, by which the page narrows the keys. */
export const POLICIES = [
  'Attendance',
  'Verification',
  'Overtime',
  'Vacation',
  'Correction',
  'Approval',
  'Travel',
  'PayPeriod',
  'Reports',
] as const;

/** The key of the rule of verification of a level (06 `Verification.rule_id`): its value is the id of a rule, shown by its name. */
const RULE_KEY = 'rule_id';

const ids = { search: 'efectiva-buscar', results: 'efectiva-trabajador', date: 'efectiva-fecha' };

const numbers = new Intl.NumberFormat('es-MX');

type Translate = ReturnType<typeof useTranslation>['t'];

type Policy = (typeof POLICIES)[number];

const isPolicy = (policy: string): policy is Policy =>
  (POLICIES as readonly string[]).includes(policy);

/** A policy in words; one this web does not know yet is shown as the API names it. */
export function policyLabel(t: Translate, policy: string): string {
  return isPolicy(policy) ? t(($) => $.page.policies.effective.policies[policy]) : policy;
}

/**
 * A value of a key in words, whatever its kind (03 §12.3): a number, yes or no, a choice (its code), a list, or the parts of a value with several
 * (the rounding, `{unit, mode}`). The catalogue lives in the API: the web does not repeat the units or the meaning of each key.
 */
export function valueText(t: Translate, value: unknown): string {
  if (value === null || value === undefined) {
    return t(($) => $.page.policies.effective.noValue);
  }

  if (typeof value === 'boolean') {
    return value ? t(($) => $.page.policies.effective.yes) : t(($) => $.page.policies.effective.no);
  }

  if (typeof value === 'number') {
    return numbers.format(value);
  }

  if (typeof value === 'string') {
    return value;
  }

  if (Array.isArray(value)) {
    return value.map((item) => valueText(t, item)).join(', ');
  }

  if (typeof value === 'object') {
    return Object.entries(value as Record<string, unknown>)
      .map(([part, item]) => `${part}: ${valueText(t, item)}`)
      .join(' · ');
  }

  return JSON.stringify(value);
}

/** Where a value comes from in words (RN-220): the platform, the law, the organization, or the level of the tenant with its name when it is read. */
export function originText(t: Translate, item: EffectivePolicyItem, name: TargetName): string {
  switch (item.origin) {
    case 'Default':
      return t(($) => $.page.policies.effective.origins.Default);
    case 'Law':
      return t(($) => $.page.policies.effective.origins.Law);
    case 'Tenant':
      return t(($) => $.page.policies.effective.origins.Tenant);
    case 'Employee':
      return t(($) => $.page.policies.effective.origins.Employee);
    default: {
      const level = levelLabel(t, item.origin);
      return name === undefined
        ? t(($) => $.page.policies.effective.origin, { level, name: t(($) => $.state.loading) })
        : name === null
          ? level
          : t(($) => $.page.policies.effective.origin, { level, name });
    }
  }
}

/**
 * UX-096, partial ("Ver política efectiva de…", RN-220, RF-ADM-012 CA2): the person finds a worker and sees, for a day, the value of every key of the
 * policies of the tenant and where it comes from (07: GET /employees/{employeeId}/effective-policy, with Organization.Manage and the scope of the
 * person). A value that won by a tie, and a value of the tenant that the law replaced, say so.
 */
export function EffectivePolicyPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const [worker, setWorker] = useState<WorkerChoice | null>(null);
  const [date, setDate] = useState(serverToday);
  const [policy, setPolicy] = useState('');
  const validDate = DATE.test(date);

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.policies.title)}
      </h1>
      <PoliciesTabs />
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.policies.effective.intro)}
      </p>
      <div className="grid max-w-3xl gap-4">
        <WorkerSearch ids={ids} onSelect={setWorker} selected={worker?.id ?? ''} />
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={validDate ? undefined : t(($) => $.page.policies.effective.dateError)}
            id={ids.date}
            label={t(($) => $.page.policies.effective.date)}
            required
          >
            {(control) => (
              <input
                className={controlClasses}
                onChange={(event) => {
                  setDate(event.target.value);
                }}
                type="date"
                value={date}
                {...control}
              />
            )}
          </FormField>
          <FormField id="efectiva-politica" label={t(($) => $.page.policies.effective.policy)}>
            {(control) => (
              <select
                className={controlClasses}
                onChange={(event) => {
                  setPolicy(event.target.value);
                }}
                value={policy}
                {...control}
              >
                <option value="">{t(($) => $.page.policies.effective.allPolicies)}</option>
                {POLICIES.map((option) => (
                  <option key={option} value={option}>
                    {policyLabel(t, option)}
                  </option>
                ))}
              </select>
            )}
          </FormField>
        </div>
      </div>
      {worker !== null && validDate && <Effective date={date} policy={policy} worker={worker} />}
    </section>
  );
}

function Effective({
  worker,
  date,
  policy,
}: {
  worker: WorkerChoice;
  date: string;
  policy: string;
}) {
  const { t } = useTranslation();
  const params = policy === '' ? { date } : { date, policy };
  const effective = useQuery<EffectivePolicyView, ApiProblem>({
    queryKey: getEffectivePolicyGetQueryKey(worker.id, params),
    queryFn: ({ signal }) => effectivePolicyGet(worker.id, params, { signal }),
  });
  const items = useMemo(() => effective.data?.items ?? [], [effective.data]);
  const targets = useMemo(
    () =>
      items.flatMap((item) =>
        item.scopeId === null || item.origin === 'Employee'
          ? []
          : [{ targetType: item.origin, targetId: item.scopeId }],
      ),
    [items],
  );
  const nameOf = useTargetNames(targets);
  const ruleIds = items.flatMap((item) =>
    item.key === RULE_KEY && typeof item.value === 'string' ? [item.value] : [],
  );
  const rules = usePages<VerificationRuleView>({
    queryKey: [...getVerificationRulesListQueryKey({ limit: PAGE_SIZE }), 'names'],
    fetchPage: (cursor, signal) => verificationRulesList(pageParams({}, cursor), { signal }),
    enabled: ruleIds.length > 0,
    complete: (read) => ruleIds.every((id) => read.some((rule) => rule.id === id)),
  });
  const ruleText = (value: unknown): string => {
    if (typeof value !== 'string') {
      return t(($) => $.page.policies.effective.defaultRule);
    }

    const rule = rules.items.find((item) => item.id === value);
    return rule === undefined
      ? !rules.query.isError && (rules.query.isPending || rules.query.hasNextPage)
        ? t(($) => $.state.loading)
        : t(($) => $.page.policies.effective.unknownRule)
      : rule.name;
  };
  const columns: ColumnDef<EffectivePolicyItem>[] = [
    {
      header: t(($) => $.page.policies.effective.list.policy),
      id: 'policy',
      cell: ({ row }) => policyLabel(t, row.original.policy),
    },
    {
      header: t(($) => $.page.policies.effective.list.key),
      id: 'key',
      cell: ({ row }) => <code className="text-note">{row.original.key}</code>,
    },
    {
      header: t(($) => $.page.policies.effective.list.value),
      id: 'value',
      cell: ({ row }) =>
        row.original.key === RULE_KEY
          ? ruleText(row.original.value)
          : valueText(t, row.original.value),
    },
    {
      header: t(($) => $.page.policies.effective.list.origin),
      id: 'origin',
      cell: ({ row }) =>
        originText(
          t,
          row.original,
          row.original.scopeId === null
            ? null
            : nameOf({ targetType: row.original.origin, targetId: row.original.scopeId }),
        ),
    },
    {
      header: t(($) => $.page.policies.effective.list.note),
      id: 'note',
      cell: ({ row }) =>
        [
          row.original.ambiguous ? t(($) => $.page.policies.effective.ambiguous) : null,
          row.original.supersededPolicyValueId !== null
            ? t(($) => $.page.policies.effective.superseded)
            : null,
        ]
          .filter((note) => note !== null)
          .join(' '),
    },
  ];

  if (effective.isPending) {
    return <LoadingRows />;
  }

  if (effective.isError) {
    const dateErrors =
      effective.error.status === 400 ? effective.error.problem.errors?.date : undefined;
    return effective.error.status === 404 ? (
      <p className="rounded-card border border-border p-4" role="alert">
        {t(($) => $.page.policies.effective.notFound)}
      </p>
    ) : dateErrors !== undefined && dateErrors.length > 0 ? (
      <p className="rounded-card border border-border p-4" role="alert">
        {t(($) => $.page.policies.effective.noEmployment, { date: formatLocalDate(date) })}
      </p>
    ) : (
      <ErrorState
        onRetry={() => void effective.refetch()}
        supportCode={effective.error.supportCode}
      />
    );
  }

  const ambiguous = items.filter((item) => item.ambiguous).length;
  return (
    <>
      <h2 className="font-semibold">
        {t(($) => $.page.policies.effective.heading, {
          name: worker.label,
          date: formatLocalDate(effective.data.date),
        })}
      </h2>
      {ambiguous > 0 && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.policies.effective.ambiguousSummary, { count: ambiguous })}
        </p>
      )}
      <DataTable
        caption={t(($) => $.page.policies.effective.list.caption, { name: worker.label })}
        columns={columns}
        data={items}
        getRowId={(item) => `${item.policy}.${item.key}`}
        height={560}
      />
    </>
  );
}
