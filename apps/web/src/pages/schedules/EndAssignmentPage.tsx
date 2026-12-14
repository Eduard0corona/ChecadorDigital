import {
  getScheduleAssignmentsGetQueryKey,
  getScheduleAssignmentsListQueryKey,
  scheduleAssignmentsEnd,
  useScheduleAssignmentsGet,
  type ApiProblem,
  type ScheduleAssignmentEnd,
  type ScheduleAssignmentView,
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
import { useId, useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import {
  mayHaveArrived,
  sameKeyConflict,
  useIdempotencyKey,
  withIdempotencyKey,
} from '../../app/idempotency';
import { lastDayOf, type AssignmentsState } from './AssignmentsPage';
import { AppliedNotice } from './NewSchedulePage';
import { LoadingRows } from './SchedulesPage';
import { useEveryWorkSchedule, useTargetNames } from './targets';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

const LAST_DAY_ID = 'asignacion-fin';

/**
 * The end of an assignment (07: POST /schedule-assignments/{id}/end): the person picks its last day, and the API stores the first day it no longer covers.
 * An end only comes earlier (06 §5.1: the end is the only column of an assignment that changes, and the history is not rewritten): from its first day and
 * before its current last day, or the API answers 409 `EffectiveDateConflict`.
 */
export function EndAssignmentPage() {
  const { t } = useTranslation();
  const { assignmentId = '' } = useParams();
  const headingId = useId();
  const assignment = useScheduleAssignmentsGet(assignmentId);

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.schedules.assignments.end.title)}
      </h1>
      {assignment.isPending && <LoadingRows />}
      {assignment.isError &&
        assignment.data === undefined &&
        (assignment.error.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.schedules.assignments.end.notFound)}
          </p>
        ) : (
          <ErrorState
            onRetry={() => void assignment.refetch()}
            supportCode={assignment.error.supportCode}
          />
        ))}
      {/* Read once, the form stays while reading it again fails (after a lost answer, part 3m-7). */}
      {assignment.data !== undefined && <EndForm assignment={assignment.data} />}
      {assignment.data === undefined && (
        <div>
          <Button asChild variant="outline">
            <Link to="/configuracion/horarios/asignaciones">
              {t(($) => $.page.schedules.assignments.end.cancel)}
            </Link>
          </Button>
        </div>
      )}
    </section>
  );
}

function EndForm({ assignment }: { assignment: ScheduleAssignmentView }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const targets = useMemo(() => [assignment], [assignment]);
  const nameOf = useTargetNames(targets);
  const schedules = useEveryWorkSchedule();
  const schedule = schedules.items.find((item) => item.id === assignment.workScheduleId);
  const scheduleName =
    // An assignment of a rotation (BLK-F2-003 part 3e) has no template: it names its crew, as the list of assignments does.
    assignment.workScheduleId === null
      ? t(($) => $.page.schedules.assignments.list.rotation, {
          crew: assignment.crewCode ?? '',
        })
      : schedule !== undefined
        ? `${schedule.code} · ${schedule.name}`
        : !schedules.query.isError && (schedules.query.isPending || schedules.query.hasNextPage)
          ? t(($) => $.state.loading)
          : t(($) => $.page.schedules.assignments.list.unknownSchedule);
  const name = assignment.targetType === 'Tenant' ? null : nameOf(assignment);
  const target =
    assignment.targetType === 'Tenant'
      ? t(($) => $.page.schedules.assignments.wholeTenant)
      : name === undefined
        ? t(($) => $.state.loading)
        : (name ?? t(($) => $.page.schedules.assignments.list.unknownTarget));
  const from = formatLocalDate(assignment.validFrom);
  const currentLastDay = assignment.validTo === null ? null : lastDayOf(assignment.validTo);
  const schema = useMemo(
    () =>
      z.object({
        lastDay: z
          .string()
          .regex(
            DATE,
            t(($) => $.page.schedules.assignments.end.lastDayError, { from }),
          )
          .refine(
            (day) => day >= assignment.validFrom,
            t(($) => $.page.schedules.assignments.end.lastDayError, { from }),
          ),
      }),
    [t, from, assignment.validFrom],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { lastDay: '' },
  });

  const keyFor = useIdempotencyKey();
  const end = useMutation<ScheduleAssignmentView, ApiProblem, ScheduleAssignmentEnd>({
    mutationFn: (body) =>
      scheduleAssignmentsEnd(assignment.id, body, withIdempotencyKey(keyFor(body))),
    onSuccess: async (ended) => {
      // The assignment as the server answered it, so "Terminar" opened again shows its new end and not the one kept from before.
      queryClient.setQueryData(getScheduleAssignmentsGetQueryKey(assignment.id), ended);
      await queryClient.invalidateQueries({ queryKey: getScheduleAssignmentsListQueryKey() });
      const lastDay = ended.validTo === null ? form.getValues('lastDay') : lastDayOf(ended.validTo);
      // An assignment of a rotation has no template: the list names its crew, as the confirmation does (MINOR of #408).
      const state: AssignmentsState =
        assignment.workScheduleId === null
          ? { ended: { crew: assignment.crewCode ?? '', lastDay } }
          : { ended: { code: schedule?.code ?? '', lastDay } };
      await navigate('/configuracion/horarios/asignaciones', { state });
    },
    onError: (error) => {
      if (mayHaveArrived(error) || sameKeyConflict(error) === 'applied') {
        // The API may have ended it before its answer was lost, or says it did (07 §1.4): the assignment is read again, so the page shows the end it has
        // now, and so is the list (parts 3m-6 and 3m-7). The same last day goes again with the same body, so with the same key, and the API repeats its
        // first answer instead of ending it twice.
        void queryClient.invalidateQueries({
          queryKey: getScheduleAssignmentsGetQueryKey(assignment.id),
        });
        void queryClient.invalidateQueries({ queryKey: getScheduleAssignmentsListQueryKey() });
      }

      if (error.code === 'EffectiveDateConflict') {
        form.setError(
          'lastDay',
          { message: t(($) => $.page.schedules.assignments.end.conflict) },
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

  const error = form.formState.errors.lastDay?.message;
  return (
    <>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.schedules.assignments.end.intro)}
      </p>
      <div className="flex flex-col gap-1 rounded-card border border-border p-4">
        <p>
          {t(($) => $.page.schedules.assignments.end.summary, {
            schedule: scheduleName,
            target,
            from,
          })}
        </p>
        {currentLastDay !== null && (
          <p>
            {t(($) => $.page.schedules.assignments.end.currentEnd, {
              date: formatLocalDate(currentLastDay),
            })}
          </p>
        )}
      </div>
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
          error={error}
          id={LAST_DAY_ID}
          label={t(($) => $.page.schedules.assignments.end.lastDay)}
          required
        >
          {(control) => (
            <input
              className={controlClasses}
              min={assignment.validFrom}
              type="date"
              {...control}
              {...form.register('lastDay')}
            />
          )}
        </FormField>
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={end.isPending} disabled={end.isPending} type="submit">
            {t(($) => $.page.schedules.assignments.end.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to="/configuracion/horarios/asignaciones">
              {t(($) => $.page.schedules.assignments.end.cancel)}
            </Link>
          </Button>
        </div>
        {failure &&
          (failure.status === 403 ? (
            <ErrorState
              body={t(($) => $.page.schedules.assignments.end.forbidden.body)}
              supportCode={failure.supportCode}
              title={t(($) => $.page.schedules.assignments.end.forbidden.title)}
            />
          ) : sameKeyConflict(failure) === 'applied' ? (
            // Already ended, its answer lost (07 §1.4; part 3m-6): not an error. The assignment read again shows its new end above.
            <AppliedNotice
              link={t(($) => $.page.schedules.assignments.end.applied.link)}
              text={t(($) => $.page.schedules.assignments.end.applied.body)}
              to="/configuracion/horarios/asignaciones"
            />
          ) : sameKeyConflict(failure) === 'running' ? (
            // The first end of the same day is still running: ending it again in a moment sends the same body with the same key (part 3m-6).
            <ErrorState
              body={t(($) => $.page.schedules.assignments.end.running.body)}
              supportCode={failure.supportCode}
              title={t(($) => $.page.schedules.assignments.end.running.title)}
            />
          ) : mayHaveArrived(failure) ? (
            // No answer or a 5xx, which may have ended it (07 §1.4; part 3m-7): the same last day goes again with the same key.
            <ErrorState
              body={t(($) => $.page.schedules.assignments.end.unknown.body)}
              supportCode={failure.supportCode}
              title={t(($) => $.page.schedules.assignments.end.unknown.title)}
            />
          ) : failure.code === 'ScheduleAssignmentsBusy' ? (
            <ErrorState
              body={t(($) => $.page.schedules.assignments.form.busy.body)}
              supportCode={failure.supportCode}
              title={t(($) => $.page.schedules.assignments.form.busy.title)}
            />
          ) : (
            <ErrorState supportCode={failure.supportCode} />
          ))}
      </form>
    </>
  );
}
