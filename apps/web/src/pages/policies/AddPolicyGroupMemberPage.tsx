import {
  getPolicyGroupMembersListQueryKey,
  policyGroupMembersAdd,
  useEmployeesList,
  type ApiProblem,
  type PolicyGroupMemberDraft,
  type PolicyGroupMemberView,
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
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleAlert } from 'lucide-react';
import { useDeferredValue, useMemo, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { Messages } from '../schedules/NewSchedulePage';
import { membersPath, serverToday } from './group';
import { GroupPage, type MembersState } from './PolicyGroupMembersPage';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The most workers a search shows: the person narrows it by writing more. */
const SEARCH_LIMIT = 20;

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  search: 'miembro-buscar',
  employeeId: 'miembro-trabajador',
  validFrom: 'miembro-desde',
} as const;

/** A worker found by the search: what is sent and what is read. */
interface Choice {
  id: string;
  label: string;
}

/** What the API refused that the page says in words (07: 403 of a smaller scope, 404, 409); any other is the standard error. */
type Refusal = 'forbidden' | 'notFound' | 'member' | 'inactive';

function refusalOf(error: ApiProblem): Refusal | null {
  if (error.status === 403) {
    return 'forbidden';
  }

  if (error.status === 404) {
    return 'notFound';
  }

  if (error.code === 'InvalidStateTransition') {
    return 'member';
  }

  return error.code === 'ReferenceInactive' ? 'inactive' : null;
}

/**
 * UX-096, partial ("miembros manuales"; RF-ADM-012): a worker enters a group from a day. The person finds the worker by name or number (only the
 * summaries of the list of workers, 07: name and number) and picks the first day, today unless they change it. The API checks the rest: the group is
 * active, the worker is in the scope of the person, works without interruption since that day, and is not in the group already (409).
 */
export function AddPolicyGroupMemberPage() {
  const { t } = useTranslation();
  const { groupId = '' } = useParams();
  return (
    <GroupPage groupId={groupId} title={(name) => t('page.policies.members.form.title', { name })}>
      {(group) => <AddForm group={group} />}
    </GroupPage>
  );
}

function AddForm({ group }: { group: PolicyGroupView }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [search, setSearch] = useState('');
  const [chosen, setChosen] = useState<Choice | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const schema = useMemo(
    () =>
      z.object({
        employeeId: z.string().min(1, t('page.policies.members.form.employeeError')),
        validFrom: z.string().regex(DATE, t('page.policies.members.form.validFromError')),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { employeeId: '', validFrom: serverToday() },
  });
  const employeeId = useWatch({ control: form.control, name: 'employeeId' });

  const query = useDeferredValue(search.trim());
  const workers = useEmployeesList(
    { search: query, status: 'Active', limit: SEARCH_LIMIT },
    { query: { enabled: query !== '' } },
  );
  const found: Choice[] =
    workers.data?.items.map((worker) => ({
      id: worker.id,
      label:
        worker.employeeNumber === null
          ? worker.displayName
          : t('page.policies.members.form.employee', {
              name: worker.displayName,
              number: worker.employeeNumber,
            }),
    })) ?? [];
  // The worker chosen stays in the list while the person searches another name, so the choice is never hidden.
  const choices =
    chosen !== null && chosen.id === employeeId && !found.some((worker) => worker.id === chosen.id)
      ? [chosen, ...found]
      : found;

  const keyFor = useIdempotencyKey();
  const add = useMutation<PolicyGroupMemberView, ApiProblem, PolicyGroupMemberDraft>({
    mutationFn: (draft) =>
      policyGroupMembersAdd(group.id, draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (member) => {
      await queryClient.invalidateQueries({
        queryKey: getPolicyGroupMembersListQueryKey(group.id),
      });
      const state: MembersState = {
        added: { name: member.displayName, from: member.validFrom },
      };
      await navigate(membersPath(group.id), { state });
    },
    onError: (error) => {
      if (error.code === 'EffectiveDateConflict') {
        form.setError(
          'validFrom',
          { message: t('page.policies.members.form.dateConflict') },
          { shouldFocus: true },
        );
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      let first = true;
      for (const [path, messages] of Object.entries(errors)) {
        if (path === 'employeeId' || path === 'validFrom') {
          form.setError(path, { message: messages.join(' ') }, { shouldFocus: first });
          first = false;
        } else {
          rest.push(...messages);
        }
      }

      if (Object.keys(errors).length === 0) {
        setFailure(error);
      }

      setGeneral(rest);
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? (['employeeId', 'validFrom'] as const).flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];
  const employeeError = errors.employeeId?.message;
  const refusal = failure === null ? null : refusalOf(failure);

  return (
    <div className="flex max-w-3xl flex-col gap-4">
      <p className="max-w-prose text-muted-foreground">{t('page.policies.members.form.intro')}</p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            add.mutate({ employeeId: values.employeeId, validFrom: values.validFrom });
          })(event)
        }
      >
        <div className="flex flex-col gap-4">
          <FormField
            description={t('page.policies.members.form.searchHelp')}
            id={ids.search}
            label={t('page.policies.members.form.search')}
          >
            {(control) => (
              <input
                autoComplete="off"
                className={controlClasses}
                onChange={(event) => {
                  setSearch(event.target.value);
                }}
                type="search"
                value={search}
                {...control}
              />
            )}
          </FormField>
          <fieldset
            aria-busy={workers.isFetching}
            aria-describedby={employeeError ? `${ids.employeeId}-error` : undefined}
            className="flex flex-col gap-2"
            id={ids.employeeId}
            tabIndex={-1}
          >
            <legend className="mb-2 text-label font-medium">
              {t('page.policies.members.form.results')}
            </legend>
            {choices.map((choice) => {
              const registered = form.register('employeeId');
              return (
                <label className="flex min-h-touch items-center gap-2" key={choice.id}>
                  <input
                    className="size-5"
                    type="radio"
                    value={choice.id}
                    {...registered}
                    onChange={(event) => {
                      setChosen(choice);
                      void registered.onChange(event);
                    }}
                  />
                  {choice.label}
                </label>
              );
            })}
            {workers.isSuccess && choices.length === 0 && (
              <p className="text-muted-foreground">{t('page.policies.members.form.noResults')}</p>
            )}
            {employeeError && (
              <p
                className="flex items-center gap-1 text-label text-status-danger"
                id={`${ids.employeeId}-error`}
              >
                <CircleAlert aria-hidden="true" className="size-4" />
                {employeeError}
              </p>
            )}
          </fieldset>
          {workers.isError && (
            <ErrorState
              onRetry={() => void workers.refetch()}
              supportCode={workers.error.supportCode}
            />
          )}
        </div>
        <FormField
          className="sm:max-w-xs"
          description={t('page.policies.members.form.validFromHelp')}
          error={errors.validFrom?.message}
          id={ids.validFrom}
          label={t('page.policies.members.form.validFrom')}
          required
        >
          {(control) => (
            <input
              className={controlClasses}
              type="date"
              {...control}
              {...form.register('validFrom')}
            />
          )}
        </FormField>
        <Messages messages={general} />

        <div className="flex flex-wrap gap-2">
          <Button aria-busy={add.isPending} disabled={add.isPending} type="submit">
            {t('page.policies.members.form.submit')}
          </Button>
          <Button asChild variant="outline">
            <Link to={membersPath(group.id)}>{t('page.policies.members.form.cancel')}</Link>
          </Button>
        </div>
        {failure !== null &&
          (refusal === null ? (
            <ErrorState supportCode={failure.supportCode} />
          ) : (
            <ErrorState
              body={t(`page.policies.members.form.refused.${refusal}.body`)}
              supportCode={failure.supportCode}
              title={t(`page.policies.members.form.refused.${refusal}.title`)}
            />
          ))}
      </form>
    </div>
  );
}
