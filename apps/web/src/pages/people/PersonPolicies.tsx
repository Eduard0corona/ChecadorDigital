import {
  effectivePolicyGet,
  getEffectivePolicyGetQueryKey,
  getPoliciesListQueryKey,
  getVerificationRulesListQueryKey,
  policiesList,
  policiesSet,
  verificationRulesList,
  type ApiProblem,
  type EffectivePolicyView,
  type EmployeeView,
  type PolicyValuePage,
  type PolicyValueView,
  type VerificationRuleView,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  formatLocalDate,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useId, useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { useLocation } from 'react-router';
import { z } from 'zod';
import { browser, reauthenticateUrl } from '../../app/browser';
import { useHoldsOverOthers, useRecentAuthentication } from '../../app/session';
import { serverToday } from '../policies/group';
import { asksForPhoto } from '../policies/rule';
import { LoadingRows } from '../schedules/SchedulesPage';
import { Messages } from '../schedules/NewSchedulePage';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import { levelLabel } from '../schedules/targets';

/** Who assigns the method alternative to the photo of a worker of their scope (07 §2.3: API-Admin-Policies, HR O, ADM A; D27). */
export const ALTERNATIVE_PERMISSION = 'Policy.Manage';

/** The policy and key of the rule of verification of a level (06 `Verification.rule_id`). */
const POLICY = 'Verification';
const KEY = 'rule_id';

const ids = { rule: 'alternativa-regla', from: 'alternativa-desde' };

/** What the API answered to an assignment that the form shows in its place. */
type Failure =
  | { kind: 'reauth' }
  | { kind: 'changed' }
  | { kind: 'busy' }
  | { kind: 'refused'; detail: string | null }
  | { kind: 'other'; problem: ApiProblem };

/**
 * UX-078, tab "Políticas", partial (BLK-F1-023 part 23f): the rule of verification in force today for the worker and where it comes from (07: GET
 * /employees/{employeeId}/effective-policy, as the record, Organization.Manage) and, for whoever holds Policy.Manage over the worker, the method
 * alternative to the photo of evidence (D27, RF-VER-008 CA1): a rule without the photo, chosen among those the administrator configured, from a day. It
 * is its own operation (`purpose: "PhotoAlternative"`): no reason is asked for and none is sent, the worker does not justify it. The API decides whether
 * the rule is exactly the rule in force for this worker less the photo, and says what the administration must fix when it is not.
 */
export function PersonPolicies({ employee }: { employee: EmployeeView }) {
  const { t } = useTranslation();
  const headingId = useId();
  const canAssign = useHoldsOverOthers(ALTERNATIVE_PERMISSION);
  const effective = useQuery<EffectivePolicyView, ApiProblem>({
    queryKey: getEffectivePolicyGetQueryKey(employee.id, { policy: POLICY }),
    queryFn: ({ signal }) => effectivePolicyGet(employee.id, { policy: POLICY }, { signal }),
  });
  const rules = usePages<VerificationRuleView>({
    queryKey: [...getVerificationRulesListQueryKey({ limit: PAGE_SIZE }), 'alternative'],
    fetchPage: (cursor, signal) => verificationRulesList(pageParams({}, cursor), { signal }),
  });
  const item = effective.data?.items.find((each) => each.policy === POLICY && each.key === KEY);
  const ruleId = typeof item?.value === 'string' ? item.value : null;
  const rule = ruleId === null ? null : rules.items.find((each) => each.id === ruleId);

  const origin =
    item === undefined || item.origin === 'Default'
      ? t(($) => $.page.people.record.policies.origins.Default)
      : item.origin === 'Employee'
        ? t(($) => $.page.people.record.policies.origins.Employee)
        : t(($) => $.page.people.record.policies.origins.inherited, {
            level: levelLabel(t, item.origin),
          });

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.people.record.policies.title)}
      </h2>
      {effective.isPending ? (
        <LoadingRows />
      ) : effective.isError ? (
        <ErrorState
          onRetry={() => void effective.refetch()}
          supportCode={effective.error.supportCode}
        />
      ) : (
        <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2">
          <dt className="text-muted-foreground">{t(($) => $.page.people.record.policies.rule)}</dt>
          <dd>
            {ruleId === null
              ? t(($) => $.page.people.record.policies.defaultRule)
              : (rule?.name ?? t(($) => $.state.loading))}
          </dd>
          <dt className="text-muted-foreground">
            {t(($) => $.page.people.record.policies.origin)}
          </dt>
          <dd>{origin}</dd>
          <dt className="text-muted-foreground">{t(($) => $.page.people.record.policies.photo)}</dt>
          <dd>
            {ruleId === null ||
            (rule !== undefined && rule !== null && !asksForPhoto(rule.expression))
              ? t(($) => $.page.people.record.policies.photoNo)
              : rule === undefined
                ? t(($) => $.state.loading)
                : t(($) => $.page.people.record.policies.photoYes)}
          </dd>
        </dl>
      )}
      {canAssign && (
        <Alternative
          employee={employee}
          rules={rules.items.filter(
            (each) => each.status === 'Active' && !asksForPhoto(each.expression),
          )}
        />
      )}
    </section>
  );
}

/** The values of the rule of the worker's own level, to send the ETag of the last one (07 §1.6). */
function useOwnValues(employeeId: string) {
  const params = {
    policy: POLICY,
    key: KEY,
    scopeType: 'Employee',
    scopeId: employeeId,
    limit: 200,
  };
  return useQuery<PolicyValuePage, ApiProblem>({
    queryKey: getPoliciesListQueryKey(params),
    queryFn: ({ signal }) => policiesList(params, { signal }),
  });
}

/** The last value of a series: the one without an end, or else the one that starts last. */
const lastOf = (values: PolicyValueView[]): PolicyValueView | undefined =>
  values.find((value) => value.validTo === null) ??
  values.reduce<PolicyValueView | undefined>(
    (last, value) => (last === undefined || value.validFrom > last.validFrom ? value : last),
    undefined,
  );

/**
 * The method alternative to the photo: a rule without the photo and its first day. Saving asks for a recent authentication (07 §2.2 `x-reauth`), so
 * without it the form asks to confirm the identity first.
 */
function Alternative({
  employee,
  rules,
}: {
  employee: EmployeeView;
  rules: VerificationRuleView[];
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const location = useLocation();
  const recent = useRecentAuthentication();
  const queryClient = useQueryClient();
  const own = useOwnValues(employee.id);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [server, setServer] = useState<{ rule: string[]; from: string[]; general: string[] }>({
    rule: [],
    from: [],
    general: [],
  });
  const [saved, setSaved] = useState<{ name: string; from: string } | null>(null);
  const schema = useMemo(
    () =>
      z.object({
        rule: z.string().min(
          1,
          t(($) => $.page.people.record.policies.alternative.ruleError),
        ),
        from: z.string().regex(
          /^\d{4}-\d{2}-\d{2}$/,
          t(($) => $.page.people.record.policies.alternative.fromError),
        ),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { rule: '', from: serverToday() },
  });
  const save = useMutation<PolicyValueView, ApiProblem, { rule: string; from: string }>({
    mutationFn: ({ rule, from }) => {
      const last = lastOf(own.data?.items ?? []);
      // The explicit operation of the alternative, without changeReason: it is assigned without a reason (D27).
      return policiesSet(
        POLICY,
        KEY,
        {
          scopeType: 'Employee',
          scopeId: employee.id,
          validFrom: from,
          value: rule,
          purpose: 'PhotoAlternative',
        },
        last === undefined ? undefined : { headers: { 'If-Match': last.etag } },
      );
    },
    onSuccess: async (value) => {
      const id = typeof value.value === 'string' ? value.value : '';
      setSaved({ name: rules.find((each) => each.id === id)?.name ?? id, from: value.validFrom });
      form.reset({ rule: '', from: serverToday() });
      await queryClient.invalidateQueries({ queryKey: getEffectivePolicyGetQueryKey(employee.id) });
      await queryClient.invalidateQueries({ queryKey: getPoliciesListQueryKey() });
    },
    onError: (error) => {
      if (error.status === 401) {
        setFailure({ kind: 'reauth' });
      } else if (error.status === 412 || error.status === 428) {
        setFailure({ kind: 'changed' });
        void own.refetch();
      } else if (error.status === 409 && error.code === 'PolicyValuesBusy') {
        setFailure({ kind: 'busy' });
      } else if (error.status === 403 || error.status === 404 || error.status === 409) {
        setFailure({ kind: 'refused', detail: error.problem.detail ?? null });
      } else if (error.status === 400 && error.problem.errors !== undefined) {
        const errors = error.problem.errors;
        setServer({
          rule: errors.value ?? [],
          from: errors.validFrom ?? [],
          general: Object.entries(errors)
            .filter(([field]) => field !== 'value' && field !== 'validFrom')
            .flatMap(([, messages]) => messages),
        });
      } else {
        setFailure({ kind: 'other', problem: error });
      }
    },
  });

  const errors = form.formState.errors;
  const ruleError =
    errors.rule?.message ?? (server.rule.length > 0 ? server.rule.join(' ') : undefined);
  const fromError =
    errors.from?.message ?? (server.from.length > 0 ? server.from.join(' ') : undefined);
  const summary =
    form.formState.submitCount > 0
      ? [
          ...(ruleError === undefined ? [] : [{ id: ids.rule, message: ruleError }]),
          ...(fromError === undefined ? [] : [{ id: ids.from, message: fromError }]),
        ]
      : [];

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border p-4"
    >
      <h3 className="text-label font-semibold" id={headingId}>
        {t(($) => $.page.people.record.policies.alternative.title)}
      </h3>
      <p className="max-w-prose">{t(($) => $.page.people.record.policies.alternative.intro)}</p>
      {rules.length === 0 && (
        <p className="max-w-prose rounded-card border border-border p-4">
          {t(($) => $.page.people.record.policies.alternative.noRule)}
        </p>
      )}
      {saved !== null && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.people.record.policies.alternative.saved, {
            name: saved.name,
            date: formatLocalDate(saved.from),
          })}
        </p>
      )}
      {!recent || failure?.kind === 'reauth' ? (
        <div
          className="flex flex-col gap-3"
          role={failure?.kind === 'reauth' ? 'alert' : undefined}
        >
          <p className="max-w-prose">
            {failure?.kind === 'reauth'
              ? t(($) => $.page.people.record.policies.alternative.reauthExpired)
              : t(($) => $.page.people.record.policies.alternative.reauth)}
          </p>
          <div>
            <Button
              onClick={() => {
                browser.assign(reauthenticateUrl(location));
              }}
              type="button"
            >
              {t(($) => $.page.policies.reauth.action)}
            </Button>
          </div>
        </div>
      ) : (
        <form
          className="flex flex-col gap-4"
          noValidate
          onSubmit={(event) =>
            void form.handleSubmit((values) => {
              setFailure(null);
              setSaved(null);
              setServer({ rule: [], from: [], general: [] });
              save.mutate(values);
            })(event)
          }
        >
          <FormErrorSummary errors={summary} />
          <FormField
            description={t(($) => $.page.people.record.policies.alternative.ruleHelp)}
            error={ruleError}
            id={ids.rule}
            label={t(($) => $.page.people.record.policies.alternative.rule)}
            required
          >
            {(control) => (
              <select className={controlClasses} {...control} {...form.register('rule')}>
                <option value="">
                  {t(($) => $.page.people.record.policies.alternative.choose)}
                </option>
                {rules.map((each) => (
                  <option key={each.id} value={each.id}>
                    {each.name}
                  </option>
                ))}
              </select>
            )}
          </FormField>
          <FormField
            error={fromError}
            id={ids.from}
            label={t(($) => $.page.people.record.policies.alternative.from)}
            required
          >
            {(control) => (
              <input
                className={controlClasses}
                type="date"
                {...control}
                {...form.register('from')}
              />
            )}
          </FormField>
          <Messages messages={server.general} />
          <div>
            <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
              {t(($) => $.page.people.record.policies.alternative.submit)}
            </Button>
          </div>
          {failure?.kind === 'changed' && (
            <p className="rounded-card border border-border p-4" role="alert">
              {t(($) => $.page.people.record.policies.alternative.changed)}
            </p>
          )}
          {failure?.kind === 'busy' && (
            <p className="rounded-card border border-border p-4" role="alert">
              {t(($) => $.page.people.record.policies.alternative.busy)}
            </p>
          )}
          {failure?.kind === 'refused' && (
            <div className="flex flex-col gap-1 rounded-card border border-border p-4" role="alert">
              <p className="font-semibold">
                {t(($) => $.page.people.record.policies.alternative.refused)}
              </p>
              {failure.detail !== null && <p className="max-w-prose">{failure.detail}</p>}
            </div>
          )}
          {failure?.kind === 'other' && <ErrorState supportCode={failure.problem.supportCode} />}
        </form>
      )}
    </section>
  );
}
