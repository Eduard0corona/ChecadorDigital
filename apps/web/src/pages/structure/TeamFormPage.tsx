import {
  getTeamsGetQueryKey,
  getTeamsListQueryKey,
  teamsCreate,
  teamsUpdate,
  type ApiProblem,
  type TeamDraft,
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
import { useId, useMemo, useState, type ReactNode } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { WorkerSearch } from '../policies/WorkerSearch';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { useTargetNames } from '../schedules/targets';
import { TEAMS, useTeam, type TeamSavedState } from './team';

/** The fields of the form, in the order they are shown (and listed in the summary of errors). */
const FIELDS = ['name', 'leaderEmployeeId'] as const;
type Field = (typeof FIELDS)[number];

const isField = (value: string): value is Field => (FIELDS as readonly string[]).includes(value);

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  name: 'equipo-nombre',
  search: 'equipo-buscar',
  leaderEmployeeId: 'equipo-responsable',
} as const;

/** What the API answered to a save that the form shows in its place. */
type Failure =
  | { kind: 'changed' }
  | { kind: 'notFound' }
  | { kind: 'forbidden'; problem: ApiProblem }
  | { kind: 'other'; problem: ApiProblem };

/** UX-094 (RF-ADM-005): a new team, or a change to the name and the leader of one. */
export function TeamFormPage() {
  const { teamId } = useParams();
  return teamId === undefined ? <NewTeam /> : <EditTeam teamId={teamId} />;
}

function Page({ name, children }: { name?: string; children: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {name === undefined
          ? t(($) => $.page.structure.teams.form.newTitle)
          : t(($) => $.page.structure.teams.form.editTitle, { name })}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.structure.teams.form.intro)}
      </p>
      {children}
    </section>
  );
}

function NewTeam() {
  return (
    <Page>
      <TeamForm />
    </Page>
  );
}

/** A team read from the API (07: GET /teams/{teamId}) and its form. */
function EditTeam({ teamId }: { teamId: string }) {
  const { t } = useTranslation();
  const team = useTeam(teamId);

  if (team.isPending) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        <LoadingRows />
      </section>
    );
  }

  if (team.isError) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        {team.error.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.structure.teams.form.notFound)}
          </p>
        ) : (
          <ErrorState onRetry={() => void team.refetch()} supportCode={team.error.supportCode} />
        )}
        <div>
          <Link className="text-primary underline underline-offset-4" to={TEAMS}>
            {t(($) => $.page.structure.teams.form.cancel)}
          </Link>
        </div>
      </section>
    );
  }

  // A new version of the team is a new form: what the person had written was about the version before.
  return (
    <Page name={team.data.name}>
      <TeamForm key={team.data.etag} team={team.data} />
    </Page>
  );
}

/**
 * The form of a team (UX-094): its name and its leader, who need not be one of its members (07 TeamDraft). The leader is none, the one it has, or an
 * active worker found by name or number (only the summaries of the list of workers, never the CURP, RFC or NSS). A team read from the API is saved with
 * its ETag (07 §1.6); a new one with its Idempotency-Key. The API checks the rest: a new team asks for the scope of the whole tenant, a change for the
 * scope of the team, and a new leader is in the scope of the person and not terminated (the leader it already has stays even after a termination).
 */
function TeamForm({ team }: { team?: TeamView }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const current = team?.leaderEmployeeId ?? null;
  const currentName = useTargetNames(
    current === null ? [] : [{ targetType: 'Employee', targetId: current }],
  )({ targetType: 'Employee', targetId: current });
  const schema = useMemo(
    () =>
      z.object({
        name: z
          .string()
          .trim()
          .min(
            1,
            t(($) => $.page.structure.teams.form.nameError),
          )
          .max(
            200,
            t(($) => $.page.structure.teams.form.nameError),
          ),
        leaderEmployeeId: z.string(),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { name: team?.name ?? '', leaderEmployeeId: current ?? '' },
  });
  const leader = useWatch({ control: form.control, name: 'leaderEmployeeId' });

  const keyFor = useIdempotencyKey();
  const save = useMutation<TeamView, ApiProblem, TeamDraft>({
    mutationFn: (draft) =>
      team === undefined
        ? teamsCreate(draft, withIdempotencyKey(keyFor(draft)))
        : teamsUpdate(team.id, draft, { headers: { 'If-Match': team.etag } }),
    onSuccess: async (saved) => {
      queryClient.setQueryData(getTeamsGetQueryKey(saved.id), saved);
      await queryClient.invalidateQueries({ queryKey: getTeamsListQueryKey() });
      const state: TeamSavedState = { team: { name: saved.name, created: team === undefined } };
      await navigate(TEAMS, { state });
    },
    onError: (error, draft) => {
      // A new leader is the only reference the API reads besides the team, and a team is never deleted: a 404 of a new leader is that person.
      const chosen = draft.leaderEmployeeId ?? null;
      const newLeader = chosen !== null && chosen !== current;
      if (error.status === 412) {
        setFailure({ kind: 'changed' });
        return;
      }

      if (error.status === 404) {
        if (newLeader) {
          form.setError(
            'leaderEmployeeId',
            { message: t(($) => $.page.structure.teams.form.leaderNotFound) },
            { shouldFocus: true },
          );
        } else {
          setFailure({ kind: 'notFound' });
        }

        return;
      }

      if (error.status === 403) {
        setFailure({ kind: 'forbidden', problem: error });
        return;
      }

      if (error.code === 'InvalidStateTransition') {
        form.setError(
          'leaderEmployeeId',
          { message: t(($) => $.page.structure.teams.form.leaderTerminated) },
          { shouldFocus: true },
        );
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        if (isField(path)) {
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

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? FIELDS.flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];
  const leaderField = form.register('leaderEmployeeId');
  const currentLabel =
    currentName === undefined
      ? t(($) => $.page.structure.teams.list.leaderLoading)
      : currentName === null
        ? t(($) => $.page.structure.teams.form.currentLeaderHidden)
        : t(($) => $.page.structure.teams.form.currentLeader, { name: currentName });

  return (
    <>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            save.mutate({
              name: values.name,
              leaderEmployeeId: values.leaderEmployeeId === '' ? null : values.leaderEmployeeId,
            });
          })(event)
        }
      >
        <FormField
          error={errors.name?.message}
          id={ids.name}
          label={t(($) => $.page.structure.teams.form.name)}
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
        <fieldset className="flex flex-col gap-4">
          <legend className="mb-1 text-label font-medium">
            {t(($) => $.page.structure.teams.form.leader)}
          </legend>
          <p className="text-label text-muted-foreground">
            {t(($) => $.page.structure.teams.form.leaderHelp)}
          </p>
          <label className="flex min-h-touch items-center gap-2">
            <input className="size-5" type="radio" value="" {...leaderField} />
            {t(($) => $.page.structure.teams.form.noLeader)}
          </label>
          {current !== null && (
            <label className="flex min-h-touch items-center gap-2">
              <input className="size-5" type="radio" value={current} {...leaderField} />
              {currentLabel}
            </label>
          )}
          <WorkerSearch
            error={errors.leaderEmployeeId?.message}
            ids={{ search: ids.search, results: ids.leaderEmployeeId }}
            onSelect={() => undefined}
            radio={leaderField}
            selected={leader}
          />
        </fieldset>
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.structure.teams.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={TEAMS}>{t(($) => $.page.structure.teams.form.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'changed' && team !== undefined && (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <p>{t(($) => $.page.structure.teams.form.changed)}</p>
            <div>
              <Button
                onClick={() => {
                  // The version read again has another ETag, which is the key of the form: it starts again from what is saved now.
                  void queryClient.invalidateQueries({ queryKey: getTeamsGetQueryKey(team.id) });
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.structure.teams.form.reload)}
              </Button>
            </div>
          </div>
        )}
        {failure?.kind === 'notFound' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.structure.teams.form.notFound)}
          </p>
        )}
        {failure?.kind === 'forbidden' && (
          <ErrorState
            body={t(($) => $.page.structure.teams.form.forbidden.body)}
            supportCode={failure.problem.supportCode}
            title={t(($) => $.page.structure.teams.form.forbidden.title)}
          />
        )}
        {failure?.kind === 'other' && <ErrorState supportCode={failure.problem.supportCode} />}
      </form>
    </>
  );
}
