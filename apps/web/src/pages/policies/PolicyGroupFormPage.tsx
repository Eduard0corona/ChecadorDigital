import {
  getPolicyGroupsGetQueryKey,
  getPolicyGroupsListQueryKey,
  policyGroupsCreate,
  policyGroupsGet,
  policyGroupsImpact,
  policyGroupsUpdate,
  serverNow,
  type ApiProblem,
  type PolicyGroupDraft,
  type PolicyGroupView,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useId, useMemo, useState, type ReactNode } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { LoadingRows } from '../schedules/SchedulesPage';
import { Messages } from '../schedules/NewSchedulePage';
import type { GroupSavedState } from './PolicyGroupsPage';

const LIST = '/configuracion/politicas/grupos';

/** The highest priority of a group (`OrganizationDbContext.PolicyGroupMaxPriority`). */
const MAX_PRIORITY = 1000;

const ids = { name: 'grupo-nombre', priority: 'grupo-prioridad' } as const;

const count = new Intl.NumberFormat('es-MX');

/** Today in the zone of the browser, as an ISO date (`yyyy-mm-dd`): the day whose members a change of priority reaches. */
export function todayOf(now: Date): string {
  const part = (type: Intl.DateTimeFormatPartTypes) =>
    new Intl.DateTimeFormat('en-US', { year: 'numeric', month: '2-digit', day: '2-digit' })
      .formatToParts(now)
      .find((item) => item.type === type)?.value ?? '';
  return `${part('year')}-${part('month')}-${part('day')}`;
}

/** What the API answered to a save that the form shows in its place. */
type Failure = { kind: 'changed' } | { kind: 'notFound' } | { kind: 'other'; problem: ApiProblem };

/** UX-096, partial ("Grupos: nombre, prioridad"; RF-ADM-012): a new group of policies or a change to its name or its priority. */
export function PolicyGroupFormPage() {
  const { groupId } = useParams();
  return groupId === undefined ? <GroupForm /> : <EditGroup groupId={groupId} />;
}

function Page({ name, children }: { name?: string; children: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {name === undefined
          ? t('page.policies.groups.form.newTitle')
          : t('page.policies.groups.form.editTitle', { name })}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t('page.policies.groups.form.intro')}</p>
      {children}
    </section>
  );
}

/** A group read from the API (07: GET /policy-groups/{policyGroupId}) and its form. */
function EditGroup({ groupId }: { groupId: string }) {
  const { t } = useTranslation();
  const group = useQuery<PolicyGroupView, ApiProblem>({
    queryKey: getPolicyGroupsGetQueryKey(groupId),
    queryFn: ({ signal }) => policyGroupsGet(groupId, { signal }),
  });

  if (group.isPending) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        <LoadingRows />
      </section>
    );
  }

  if (group.isError) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        {group.error.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t('page.policies.groups.form.notFound')}
          </p>
        ) : (
          <ErrorState onRetry={() => void group.refetch()} supportCode={group.error.supportCode} />
        )}
        <div>
          <Link className="text-primary underline underline-offset-4" to={LIST}>
            {t('page.policies.groups.form.cancel')}
          </Link>
        </div>
      </section>
    );
  }

  // A new version of the group is a new form: what the person had written was about the version before.
  return <GroupForm group={group.data} key={group.data.etag} />;
}

/**
 * The form of a group: its name and its priority. A change of priority changes which group wins for every member (RN-220), so before saving it the
 * form asks the API how many workers it reaches today and asks to confirm (RF-ADM-012 CA1); a change of name alone is saved at once. A group read from
 * the API is saved with its ETag (07 §1.6); a new one with its Idempotency-Key.
 */
function GroupForm({ group }: { group?: PolicyGroupView }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const [confirming, setConfirming] = useState<{
    draft: PolicyGroupDraft;
    values: string;
    employees: number;
  } | null>(null);
  const schema = useMemo(
    () =>
      z.object({
        name: z
          .string()
          .trim()
          .min(1, t('page.policies.groups.form.nameError'))
          .max(200, t('page.policies.groups.form.nameError')),
        priority: z
          .string()
          .trim()
          .regex(/^\d{1,4}$/, t('page.policies.groups.form.priorityError'))
          .refine(
            (value) => Number(value) <= MAX_PRIORITY,
            t('page.policies.groups.form.priorityError'),
          ),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      name: group?.name ?? '',
      priority: group === undefined ? '' : String(group.priority),
    },
  });
  // The confirmation is about what was asked: it is shown only while the form still holds it.
  const current = JSON.stringify(useWatch({ control: form.control }));
  const confirmation = confirming !== null && confirming.values === current ? confirming : null;

  const keyFor = useIdempotencyKey();
  const save = useMutation<PolicyGroupView, ApiProblem, PolicyGroupDraft>({
    mutationFn: (draft) =>
      group === undefined
        ? policyGroupsCreate(draft, withIdempotencyKey(keyFor(draft)))
        : policyGroupsUpdate(group.id, draft, { headers: { 'If-Match': group.etag } }),
    onSuccess: async (saved) => {
      queryClient.setQueryData(getPolicyGroupsGetQueryKey(saved.id), saved);
      await queryClient.invalidateQueries({ queryKey: getPolicyGroupsListQueryKey() });
      const state: GroupSavedState = { group: { name: saved.name, created: group === undefined } };
      await navigate(LIST, { state });
    },
    onError: (error) => {
      setConfirming(null);
      if (error.status === 412) {
        setFailure({ kind: 'changed' });
        return;
      }

      if (error.status === 404) {
        setFailure({ kind: 'notFound' });
        return;
      }

      if (error.code === 'DuplicatePolicyGroupName') {
        form.setError(
          'name',
          { message: t('page.policies.groups.form.nameTaken') },
          { shouldFocus: true },
        );
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        if (path === 'name' || path === 'priority') {
          form.setError(path, { message: messages.join(' ') }, { shouldFocus: true });
        } else {
          rest.push(...messages);
        }
      }

      if (Object.keys(errors).length === 0) {
        setFailure({ kind: 'other', problem: error });
      }

      setGeneral(rest);
    },
  });
  const impact = useMutation<number, ApiProblem, { draft: PolicyGroupDraft; values: string }>({
    mutationFn: async () => {
      const answer = await policyGroupsImpact(group?.id ?? '', {
        date: todayOf(new Date(serverNow())),
      });
      return Number(answer.employees);
    },
    onSuccess: (employees, asked) => {
      setConfirming({ ...asked, employees });
    },
    onError: (error) => {
      setFailure(error.status === 404 ? { kind: 'notFound' } : { kind: 'other', problem: error });
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? (['name', 'priority'] as const).flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];

  return (
    <Page name={group?.name}>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            const draft: PolicyGroupDraft = {
              name: values.name,
              priority: Number(values.priority),
            };
            if (group !== undefined && Number(group.priority) !== draft.priority) {
              impact.mutate({ draft, values: current });
              return;
            }

            save.mutate(draft);
          })(event)
        }
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.name?.message}
            id={ids.name}
            label={t('page.policies.groups.form.name')}
            required
          >
            {(control) => (
              <input
                autoComplete="off"
                className={controlClasses}
                maxLength={200}
                {...control}
                {...form.register('name')}
              />
            )}
          </FormField>
          <FormField
            description={t('page.policies.groups.form.priorityHelp')}
            error={errors.priority?.message}
            id={ids.priority}
            label={t('page.policies.groups.form.priority')}
            required
          >
            {(control) => (
              <input
                className={controlClasses}
                inputMode="numeric"
                {...control}
                {...form.register('priority')}
              />
            )}
          </FormField>
        </div>
        <Messages messages={general} />

        {confirmation !== null ? (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <h2 className="font-semibold">{t('page.policies.groups.form.impact.title')}</h2>
            <p>
              {confirmation.employees === 0
                ? t('page.policies.groups.form.impact.none')
                : t('page.policies.groups.form.impact.body', {
                    count: confirmation.employees,
                    employees: count.format(confirmation.employees),
                  })}
            </p>
            <div className="flex flex-wrap gap-2">
              <Button
                aria-busy={save.isPending}
                disabled={save.isPending}
                onClick={() => {
                  save.mutate(confirmation.draft);
                }}
                type="button"
              >
                {t('page.policies.groups.form.impact.confirm')}
              </Button>
              <Button
                onClick={() => {
                  setConfirming(null);
                }}
                type="button"
                variant="outline"
              >
                {t('page.policies.groups.form.impact.back')}
              </Button>
            </div>
          </div>
        ) : (
          <div className="flex flex-wrap gap-2">
            <Button
              aria-busy={save.isPending || impact.isPending}
              disabled={save.isPending || impact.isPending}
              type="submit"
            >
              {t('page.policies.groups.form.submit')}
            </Button>
            <Button asChild variant="outline">
              <Link to={LIST}>{t('page.policies.groups.form.cancel')}</Link>
            </Button>
          </div>
        )}
        {failure?.kind === 'changed' && group !== undefined && (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <p>{t('page.policies.groups.form.changed')}</p>
            <div>
              <Button
                onClick={() => {
                  // The version read again has another ETag, which is the key of the form: it starts again from what is saved now.
                  void queryClient.invalidateQueries({
                    queryKey: getPolicyGroupsGetQueryKey(group.id),
                  });
                }}
                type="button"
                variant="outline"
              >
                {t('page.policies.groups.form.reload')}
              </Button>
            </div>
          </div>
        )}
        {failure?.kind === 'notFound' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t('page.policies.groups.form.notFound')}
          </p>
        )}
        {failure?.kind === 'other' && <ErrorState supportCode={failure.problem.supportCode} />}
      </form>
    </Page>
  );
}
