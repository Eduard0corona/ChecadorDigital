import {
  getTeamMembersListQueryKey,
  teamMembersEnd,
  teamMembersList,
  type ApiProblem,
  type TeamMemberEnd,
  type TeamMemberView,
  type TeamView,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormField,
  addDays,
  controlClasses,
  formatLocalDate,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import type { MembersState } from '../policies/PolicyGroupMembersPage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import { teamMembersPath } from './team';
import { TeamPage } from './TeamMembersPage';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

const LAST_DAY_ID = 'miembro-equipo-ultimo-dia';

/**
 * The end of the membership in force of a worker in a team (07: POST /teams/{id}/members/{employeeId}/end): the person picks its last day, and the
 * API stores the first day out of the team. The membership stays in the history of the team (D38).
 */
export function EndTeamMemberPage() {
  const { t } = useTranslation();
  const { teamId = '', employeeId = '' } = useParams();
  return (
    <TeamPage teamId={teamId} title={() => t(($) => $.page.structure.teams.members.end.title)}>
      {(team) => <OpenMembership employeeId={employeeId} team={team} />}
    </TeamPage>
  );
}

/** The membership in force of the worker, read from the members of the team page by page until it appears (the API has no read of one membership). */
function OpenMembership({ team, employeeId }: { team: TeamView; employeeId: string }) {
  const { t } = useTranslation();
  const isOpen = (member: TeamMemberView) =>
    member.employeeId === employeeId && member.validTo === null;
  const { query, items } = usePages<TeamMemberView>({
    queryKey: [...getTeamMembersListQueryKey(team.id, { limit: PAGE_SIZE }), 'every'],
    fetchPage: (cursor, signal) => teamMembersList(team.id, pageParams({}, cursor), { signal }),
    complete: (read) => read.some(isOpen),
  });
  // The members cached by an earlier visit may hold a membership that ended since (the end leaves the lists stale without reading them again, and the
  // worker may have been added again): only the members read since this page opened tell which one is in force. A read that failed counts as fetched
  // too, and keeps the members of the cache: the page then says the error.
  const read = query.isFetchedAfterMount && !query.isRefetching && !query.isError;
  const member = read ? items.find(isOpen) : undefined;
  const back = (
    <div>
      <Button asChild variant="outline">
        <Link to={teamMembersPath(team.id)}>
          {t(($) => $.page.structure.teams.members.end.cancel)}
        </Link>
      </Button>
    </div>
  );

  if (member !== undefined) {
    return <EndForm member={member} team={team} />;
  }

  if (query.isError) {
    return (
      <>
        <ErrorState onRetry={() => void query.refetch()} supportCode={query.error.supportCode} />
        {back}
      </>
    );
  }

  if (!read || query.isPending || query.hasNextPage) {
    return <LoadingRows />;
  }

  return (
    <>
      <p className="rounded-card border border-border p-4" role="alert">
        {t(($) => $.page.structure.teams.members.end.notMember)}
      </p>
      {back}
    </>
  );
}

function EndForm({ team, member }: { team: TeamView; member: TeamMemberView }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const from = formatLocalDate(member.validFrom);
  const schema = useMemo(
    () =>
      z.object({
        lastDay: z
          .string()
          .regex(
            DATE,
            t(($) => $.page.structure.teams.members.end.lastDayError, { from }),
          )
          .refine(
            (day) => day >= member.validFrom,
            t(($) => $.page.structure.teams.members.end.lastDayError, { from }),
          ),
      }),
    [t, from, member.validFrom],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { lastDay: '' },
  });

  const keyFor = useIdempotencyKey();
  const end = useMutation<TeamMemberView, ApiProblem, TeamMemberEnd>({
    mutationFn: (body) =>
      teamMembersEnd(team.id, member.employeeId, body, withIdempotencyKey(keyFor(body))),
    onSuccess: async (ended) => {
      // The lists are read again where they are shown: this page, which reads them to find the membership, keeps it until it leaves.
      await queryClient.invalidateQueries({
        queryKey: getTeamMembersListQueryKey(team.id),
        refetchType: 'none',
      });
      const state: MembersState = {
        ended: {
          name: ended.displayName,
          lastDay: ended.validTo === null ? form.getValues('lastDay') : addDays(ended.validTo, -1),
        },
      };
      await navigate(teamMembersPath(team.id), { state });
    },
    onError: (error) => {
      if (error.code === 'EffectiveDateConflict') {
        form.setError(
          'lastDay',
          { message: t(($) => $.page.structure.teams.members.end.conflict, { from }) },
          { shouldFocus: true },
        );
        return;
      }

      const messages = error.status === 400 ? error.problem.errors?.validTo : undefined;
      if (messages !== undefined && messages.length > 0) {
        form.setError('lastDay', { message: messages.join(' ') }, { shouldFocus: true });
        return;
      }

      setFailure(error);
    },
  });

  const refusal =
    failure === null
      ? null
      : failure.status === 403
        ? 'forbidden'
        : failure.status === 404
          ? 'notFound'
          : failure.code === 'InvalidStateTransition'
            ? 'ended'
            : null;
  return (
    <div className="flex max-w-3xl flex-col gap-4">
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.structure.teams.members.end.intro)}
      </p>
      <p className="rounded-card border border-border p-4">
        {t(($) => $.page.structure.teams.members.end.summary, {
          name: member.displayName,
          team: team.name,
          from,
        })}
      </p>
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            end.mutate({ validTo: addDays(values.lastDay, 1) });
          })(event)
        }
      >
        <FormField
          className="sm:max-w-xs"
          description={t(($) => $.page.structure.teams.members.end.lastDayHelp)}
          error={form.formState.errors.lastDay?.message}
          id={LAST_DAY_ID}
          label={t(($) => $.page.structure.teams.members.end.lastDay)}
          required
        >
          {(control) => (
            <input
              className={controlClasses}
              min={member.validFrom}
              type="date"
              {...control}
              {...form.register('lastDay')}
            />
          )}
        </FormField>
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={end.isPending} disabled={end.isPending} type="submit">
            {t(($) => $.page.structure.teams.members.end.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={teamMembersPath(team.id)}>
              {t(($) => $.page.structure.teams.members.end.cancel)}
            </Link>
          </Button>
        </div>
        {failure !== null &&
          (refusal === null ? (
            <ErrorState supportCode={failure.supportCode} />
          ) : (
            <ErrorState
              body={t(($) => $.page.structure.teams.members.end.refused[refusal].body)}
              supportCode={failure.supportCode}
              title={t(($) => $.page.structure.teams.members.end.refused[refusal].title)}
            />
          ))}
      </form>
    </div>
  );
}
