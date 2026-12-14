import {
  getScheduleAssignmentsListQueryKey,
  scheduleAssignmentsCreate,
  useEmployeesList,
  type ApiProblem,
  type ScheduleAssignmentDraft,
  type ScheduleAssignmentView,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  addDays,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleAlert } from 'lucide-react';
import { useDeferredValue, useEffect, useId, useMemo, useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import type { AssignmentsState } from './AssignmentsPage';
import {
  ASSIGNABLE_LEVELS,
  levelLabel,
  useEveryWorkSchedule,
  useStructureChoices,
  type AssignableLevel,
  type Choice,
} from './targets';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The most workers a search shows: the person narrows it by writing more. */
const SEARCH_LIMIT = 20;

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  targetType: 'asignacion-nivel',
  targetId: 'asignacion-destino',
  search: 'asignacion-buscar',
  workScheduleId: 'asignacion-plantilla',
  validFrom: 'asignacion-desde',
  lastDay: 'asignacion-ultimo-dia',
} as const;

type Field = keyof typeof ids;

/** Where the errors of the API go (07 §1.3): `validTo`, the first day the assignment no longer covers, is the field of its last day. */
const fieldOf: Partial<Record<string, Exclude<Field, 'search'>>> = {
  targetType: 'targetType',
  targetId: 'targetId',
  workScheduleId: 'workScheduleId',
  validFrom: 'validFrom',
  validTo: 'lastDay',
};

/**
 * UX-095, minimal (10 BLK-F1-004: "asignarlo"): a template assigned to the whole tenant, an employer, a work site, a team, a group of policies
 * (BLK-F1-005) or a worker from a day (RF-TUR-010), with or without a last day. The person picks the level and its target by name: the employers,
 * work sites, teams and groups from their active lists, a worker by searching their name or number (only the summaries of the list: name and number). The API checks that the level has no other
 * assignment on those days (409 `ScheduleAssignmentOverlap`) and that the template is in force from the first day.
 */
export function NewAssignmentPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [params] = useSearchParams();
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const [search, setSearch] = useState('');
  const [chosenWorker, setChosenWorker] = useState<Choice | null>(null);
  const sentTarget = useRef('');
  const schema = useMemo(
    () =>
      z
        .object({
          targetType: z.enum(ASSIGNABLE_LEVELS),
          targetId: z.string(),
          workScheduleId: z.string().min(
            1,
            t(($) => $.page.schedules.assignments.form.scheduleError),
          ),
          validFrom: z.string().regex(
            DATE,
            t(($) => $.page.schedules.assignments.form.validFromError),
          ),
          lastDay: z.string(),
        })
        .superRefine((values, context) => {
          if (values.targetType !== 'Tenant' && values.targetId === '') {
            context.addIssue({
              code: 'custom',
              path: ['targetId'],
              message: t(($) => $.page.schedules.assignments.form.targetError),
            });
          }

          if (
            values.lastDay !== '' &&
            (!DATE.test(values.lastDay) ||
              (DATE.test(values.validFrom) && values.lastDay < values.validFrom))
          ) {
            context.addIssue({
              code: 'custom',
              path: ['lastDay'],
              message: t(($) => $.page.schedules.assignments.form.lastDayError),
            });
          }
        }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      targetType: 'Tenant',
      targetId: '',
      workScheduleId: '',
      validFrom: '',
      lastDay: '',
    },
  });
  const level = useWatch({ control: form.control, name: 'targetType' });
  const targetId = useWatch({ control: form.control, name: 'targetId' });

  const schedules = useEveryWorkSchedule();
  const active = schedules.items.filter((schedule) => schedule.status === 'Active');
  // The template of `?plantilla=` (the link "Asignar este horario" of a new template) is chosen once its option exists; one that is not active is not.
  const preset = params.get('plantilla');
  const presetFound = preset !== null && active.some((schedule) => schedule.id === preset);
  useEffect(() => {
    if (presetFound && form.getValues('workScheduleId') === '') {
      form.setValue('workScheduleId', preset);
    }
  }, [form, preset, presetFound]);
  const structure = useStructureChoices(level);
  const query = useDeferredValue(search.trim());
  const workers = useEmployeesList(
    { search: query, status: 'Active', limit: SEARCH_LIMIT },
    { query: { enabled: level === 'Employee' && query !== '' } },
  );
  const found: Choice[] =
    workers.data?.items.map((worker) => ({
      id: worker.id,
      label:
        worker.employeeNumber === null
          ? worker.displayName
          : t(($) => $.page.schedules.assignments.form.employee, {
              name: worker.displayName,
              number: worker.employeeNumber,
            }),
    })) ?? [];
  // The worker chosen stays in the list while the person searches another name, so the choice is never hidden.
  const workerChoices =
    chosenWorker !== null &&
    chosenWorker.id === targetId &&
    !found.some((worker) => worker.id === chosenWorker.id)
      ? [chosenWorker, ...found]
      : found;

  const targetName = (values: z.output<typeof schema>): string => {
    if (values.targetType === 'Tenant') {
      return t(($) => $.page.schedules.assignments.wholeTenant);
    }

    const choices = values.targetType === 'Employee' ? workerChoices : (structure?.choices ?? []);
    return choices.find((choice) => choice.id === values.targetId)?.label ?? '';
  };

  const keyFor = useIdempotencyKey();
  const create = useMutation<ScheduleAssignmentView, ApiProblem, ScheduleAssignmentDraft>({
    mutationFn: (draft) => scheduleAssignmentsCreate(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (assignment) => {
      await queryClient.invalidateQueries({ queryKey: getScheduleAssignmentsListQueryKey() });
      const schedule = schedules.items.find((item) => item.id === assignment.workScheduleId);
      const state: AssignmentsState = {
        assigned: { code: schedule?.code ?? '', target: sentTarget.current },
      };
      await navigate('/configuracion/horarios/asignaciones', { state });
    },
    onError: (error) => {
      const placed =
        error.status === 400
          ? Object.entries(error.problem.errors ?? {}).flatMap(([key, messages]) => {
              const field = fieldOf[key];
              return field === undefined ? [] : [{ field, message: messages.join(' ') }];
            })
          : [];
      if (placed.length === 0) {
        setFailure(error);
        return;
      }

      placed.forEach(({ field, message }, index) => {
        form.setError(field, { message }, { shouldFocus: index === 0 });
      });
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? (['targetType', 'targetId', 'workScheduleId', 'validFrom', 'lastDay'] as const).flatMap(
          (field) => {
            const message = errors[field]?.message;
            return message ? [{ id: ids[field], message }] : [];
          },
        )
      : [];
  const targetError = errors.targetId?.message;

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.schedules.assignments.form.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.schedules.assignments.form.intro)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            sentTarget.current = targetName(values);
            create.mutate({
              targetType: values.targetType,
              targetId: values.targetType === 'Tenant' ? null : values.targetId,
              workScheduleId: values.workScheduleId,
              validFrom: values.validFrom,
              validTo: values.lastDay === '' ? null : addDays(values.lastDay, 1),
            });
          })(event)
        }
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.targetType?.message}
            id={ids.targetType}
            label={t(($) => $.page.schedules.assignments.form.level)}
            required
          >
            {(control) => {
              const registered = form.register('targetType');
              return (
                <select
                  className={controlClasses}
                  {...control}
                  {...registered}
                  onChange={(event) => {
                    form.setValue('targetId', '');
                    form.clearErrors('targetId');
                    setSearch('');
                    setChosenWorker(null);
                    void registered.onChange(event);
                  }}
                >
                  {ASSIGNABLE_LEVELS.map((option: AssignableLevel) => (
                    <option key={option} value={option}>
                      {levelLabel(t, option)}
                    </option>
                  ))}
                </select>
              );
            }}
          </FormField>

          {structure !== null && (
            <FormField
              error={targetError}
              id={ids.targetId}
              label={t(($) => $.page.schedules.assignments.form.target)}
              required
            >
              {(control) => (
                <select
                  aria-busy={structure.query.isFetching}
                  className={controlClasses}
                  {...control}
                  {...form.register('targetId')}
                >
                  <option value="">
                    {t(($) => $.page.schedules.assignments.form.targetPlaceholder)}
                  </option>
                  {structure.choices.map((choice) => (
                    <option key={choice.id} value={choice.id}>
                      {choice.label}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
          )}
        </div>
        {structure?.query.isError && (
          <ErrorState
            onRetry={() => void structure.query.refetch()}
            supportCode={structure.query.error.supportCode}
          />
        )}

        {level === 'Employee' && (
          <div className="flex flex-col gap-4">
            <FormField
              description={t(($) => $.page.schedules.assignments.form.searchHelp)}
              id={ids.search}
              label={t(($) => $.page.schedules.assignments.form.search)}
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
              aria-describedby={targetError ? `${ids.targetId}-error` : undefined}
              className="flex flex-col gap-2"
              id={ids.targetId}
              tabIndex={-1}
            >
              <legend className="mb-2 text-label font-medium">
                {t(($) => $.page.schedules.assignments.form.results)}
              </legend>
              {workerChoices.map((choice) => {
                const registered = form.register('targetId');
                return (
                  <label className="flex min-h-touch items-center gap-2" key={choice.id}>
                    <input
                      className="size-5"
                      type="radio"
                      value={choice.id}
                      {...registered}
                      onChange={(event) => {
                        setChosenWorker(choice);
                        void registered.onChange(event);
                      }}
                    />
                    {choice.label}
                  </label>
                );
              })}
              {workers.isSuccess && workerChoices.length === 0 && (
                <p className="text-muted-foreground">
                  {t(($) => $.page.schedules.assignments.form.noResults)}
                </p>
              )}
              {targetError && (
                <p
                  className="flex items-center gap-1 text-label text-status-danger"
                  id={`${ids.targetId}-error`}
                >
                  <CircleAlert aria-hidden="true" className="size-4" />
                  {targetError}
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
        )}

        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            className="sm:col-span-2"
            error={errors.workScheduleId?.message}
            id={ids.workScheduleId}
            label={t(($) => $.page.schedules.assignments.form.schedule)}
            required
          >
            {(control) => (
              <select
                aria-busy={schedules.query.isFetching}
                className={controlClasses}
                {...control}
                {...form.register('workScheduleId')}
              >
                <option value="">
                  {t(($) => $.page.schedules.assignments.form.targetPlaceholder)}
                </option>
                {active.map((schedule) => (
                  <option key={schedule.id} value={schedule.id}>
                    {`${schedule.code} · ${schedule.name}`}
                  </option>
                ))}
              </select>
            )}
          </FormField>
          <FormField
            error={errors.validFrom?.message}
            id={ids.validFrom}
            label={t(($) => $.page.schedules.assignments.form.validFrom)}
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
          <FormField
            description={t(($) => $.page.schedules.assignments.form.lastDayHelp)}
            error={errors.lastDay?.message}
            id={ids.lastDay}
            label={t(($) => $.page.schedules.assignments.form.lastDay)}
          >
            {(control) => (
              <input
                className={controlClasses}
                type="date"
                {...control}
                {...form.register('lastDay')}
              />
            )}
          </FormField>
        </div>
        {schedules.query.isError && (
          <ErrorState
            onRetry={() => void schedules.query.refetch()}
            supportCode={schedules.query.error.supportCode}
          />
        )}

        <div className="flex flex-wrap gap-2">
          <Button aria-busy={create.isPending} disabled={create.isPending} type="submit">
            {t(($) => $.page.schedules.assignments.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to="/configuracion/horarios/asignaciones">
              {t(($) => $.page.schedules.assignments.form.cancel)}
            </Link>
          </Button>
        </div>
        {failure && <Failure failure={failure} />}
      </form>
    </section>
  );
}

/**
 * What the API refused, in words where the page knows the reason (07: 403 of a smaller scope, 404, 409, and the 422 of a schedule that programs for a
 * minor what art. 177 and 178 forbid, BLK-F2-003 part 3i); otherwise the standard error.
 */
function Failure({ failure }: { failure: ApiProblem }) {
  const { t } = useTranslation();
  const known =
    failure.status === 403
      ? 'forbidden'
      : failure.status === 404
        ? 'notFound'
        : failure.code === 'ScheduleAssignmentOverlap'
          ? 'overlap'
          : failure.code === 'ScheduleAssignmentsBusy'
            ? 'busy'
            : failure.code === 'ScheduleViolatesLaw'
              ? 'minors'
              : null;
  return known === null ? (
    <ErrorState supportCode={failure.supportCode} />
  ) : (
    <ErrorState
      body={t(($) => $.page.schedules.assignments.form[known].body)}
      supportCode={failure.supportCode}
      title={t(($) => $.page.schedules.assignments.form[known].title)}
    />
  );
}
