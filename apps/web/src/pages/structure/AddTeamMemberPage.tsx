import {
  getTeamMembersListQueryKey,
  teamMembersAdd,
  type ApiProblem,
  type TeamMemberDraft,
  type TeamMemberView,
  type TeamView,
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
import { useMemo, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { serverToday } from '../policies/group';
import type { MembersState } from '../policies/PolicyGroupMembersPage';
import { WorkerSearch } from '../policies/WorkerSearch';
import { Messages } from '../schedules/NewSchedulePage';
import { teamMembersPath } from './team';
import { TeamPage } from './TeamMembersPage';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  search: 'miembro-equipo-buscar',
  employeeId: 'miembro-equipo-trabajador',
  validFrom: 'miembro-equipo-desde',
} as const;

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
 * UX-094 (RF-ADM-005, D38): a worker enters a team from a day. The person finds the worker by name or number (only the summaries of the list of
 * workers, 07: name and number) and picks the first day, today unless they change it. The API checks the rest: the team is active and in the scope of
 * the person, so is the worker, who works without interruption since that day and is not in the team already (409).
 */
export function AddTeamMemberPage() {
  const { t } = useTranslation();
  const { teamId = '' } = useParams();
  return (
    <TeamPage
      teamId={teamId}
      title={(name) => t(($) => $.page.structure.teams.members.form.title, { name })}
    >
      {(team) => <AddForm team={team} />}
    </TeamPage>
  );
}

function AddForm({ team }: { team: TeamView }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [general, setGeneral] = useState<string[]>([]);
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const schema = useMemo(
    () =>
      z.object({
        employeeId: z.string().min(
          1,
          t(($) => $.page.structure.teams.members.form.employeeError),
        ),
        validFrom: z.string().regex(
          DATE,
          t(($) => $.page.structure.teams.members.form.validFromError),
        ),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { employeeId: '', validFrom: serverToday() },
  });
  const employeeId = useWatch({ control: form.control, name: 'employeeId' });

  const keyFor = useIdempotencyKey();
  const add = useMutation<TeamMemberView, ApiProblem, TeamMemberDraft>({
    mutationFn: (draft) => teamMembersAdd(team.id, draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (member) => {
      await queryClient.invalidateQueries({ queryKey: getTeamMembersListQueryKey(team.id) });
      const state: MembersState = {
        added: { name: member.displayName, from: member.validFrom },
      };
      await navigate(teamMembersPath(team.id), { state });
    },
    onError: (error) => {
      if (error.code === 'EffectiveDateConflict') {
        form.setError(
          'validFrom',
          { message: t(($) => $.page.structure.teams.members.form.dateConflict) },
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
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.structure.teams.members.form.intro)}
      </p>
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
        <WorkerSearch
          error={employeeError}
          ids={{ search: ids.search, results: ids.employeeId }}
          onSelect={() => undefined}
          radio={form.register('employeeId')}
          selected={employeeId}
        />
        <FormField
          className="sm:max-w-xs"
          description={t(($) => $.page.structure.teams.members.form.validFromHelp)}
          error={errors.validFrom?.message}
          id={ids.validFrom}
          label={t(($) => $.page.structure.teams.members.form.validFrom)}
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
            {t(($) => $.page.structure.teams.members.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={teamMembersPath(team.id)}>
              {t(($) => $.page.structure.teams.members.form.cancel)}
            </Link>
          </Button>
        </div>
        {failure !== null &&
          (refusal === null ? (
            <ErrorState supportCode={failure.supportCode} />
          ) : (
            <ErrorState
              body={t(($) => $.page.structure.teams.members.form.refused[refusal].body)}
              supportCode={failure.supportCode}
              title={t(($) => $.page.structure.teams.members.form.refused[refusal].title)}
            />
          ))}
      </form>
    </div>
  );
}
