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
import {
  mayHaveArrived,
  sameKeyConflict,
  useIdempotencyKey,
  withIdempotencyKey,
} from '../../app/idempotency';
import type { AssignmentsState } from './AssignmentsPage';
import { AppliedNotice } from './NewSchedulePage';
import { WarningsPanel } from './RotationFormPage';
import type { RotationAssignedState } from './RotationsPage';
import {
  ASSIGNABLE_LEVELS,
  levelLabel,
  useEveryShiftRotation,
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
  kind: 'asignacion-tipo',
  workScheduleId: 'asignacion-plantilla',
  shiftRotationId: 'asignacion-rotacion',
  crewCode: 'asignacion-cuadrilla',
  validFrom: 'asignacion-desde',
  lastDay: 'asignacion-ultimo-dia',
} as const;

type Field = keyof typeof ids;

/** What an assignment names (06 ENT-ScheduleAssignment): a template, or a crew of a rotation (BLK-F2-003 part 3e). */
const KINDS = ['template', 'rotation'] as const;

/** Where the errors of the API go (07 §1.3): `validTo`, the first day the assignment no longer covers, is the field of its last day. */
const fieldOf: Partial<Record<string, Exclude<Field, 'search'>>> = {
  targetType: 'targetType',
  targetId: 'targetId',
  workScheduleId: 'workScheduleId',
  shiftRotationId: 'shiftRotationId',
  crewCode: 'crewCode',
  validFrom: 'validFrom',
  validTo: 'lastDay',
};

/**
 * UX-095, minimal (10 BLK-F1-004: "asignarlo"): a template assigned to the whole tenant, an employer, a work site, a team, a group of policies
 * (BLK-F1-005) or a worker from a day (RF-TUR-010), with or without a last day. The person picks the level and its target by name: the employers,
 * work sites, teams and groups from their active lists, a worker by searching their name or number (only the summaries of the list: name and number). The API checks that the level has no other
 * assignment on those days (409 `ScheduleAssignmentOverlap`) and that the template is in force from the first day.
 *
 * UX-095, rotations (RF-TUR-003; BLK-F2-003 part 3m-1): instead of a template, a crew of an active rotation (`SUPUESTO` 53 and 55 of the block), whose
 * offset says on which day of the cycle its people are. The API checks the LFT from the first day (RN-047, `SUPUESTO` 49); with warnings the person
 * reads them and may assign it with them (D14). `?rotacion=` and `?cuadrilla=` (the link "Asignar" of a rotation) choose them once they are read.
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
  const [warned, setWarned] = useState<{ messages: string[]; values: string } | null>(null);
  const sentTarget = useRef('');
  const sent = useRef<{ draft: ScheduleAssignmentDraft; values: string; rotation: string } | null>(
    null,
  );
  const schema = useMemo(
    () =>
      z
        .object({
          targetType: z.enum(ASSIGNABLE_LEVELS),
          targetId: z.string(),
          kind: z.enum(KINDS),
          workScheduleId: z.string(),
          shiftRotationId: z.string(),
          crewCode: z.string(),
          validFrom: z.string().regex(
            DATE,
            t(($) => $.page.schedules.assignments.form.validFromError),
          ),
          lastDay: z.string(),
        })
        .superRefine((values, context) => {
          if (values.kind === 'template' && values.workScheduleId === '') {
            context.addIssue({
              code: 'custom',
              path: ['workScheduleId'],
              message: t(($) => $.page.schedules.assignments.form.scheduleError),
            });
          }

          if (values.kind === 'rotation' && values.shiftRotationId === '') {
            context.addIssue({
              code: 'custom',
              path: ['shiftRotationId'],
              message: t(($) => $.page.schedules.rotations.assignment.rotationError),
            });
          } else if (values.kind === 'rotation' && values.crewCode === '') {
            context.addIssue({
              code: 'custom',
              path: ['crewCode'],
              message: t(($) => $.page.schedules.rotations.assignment.crewError),
            });
          }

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
      kind: params.get('rotacion') === null ? 'template' : 'rotation',
      workScheduleId: '',
      shiftRotationId: '',
      crewCode: '',
      validFrom: '',
      lastDay: '',
    },
  });
  const level = useWatch({ control: form.control, name: 'targetType' });
  const targetId = useWatch({ control: form.control, name: 'targetId' });
  const kind = useWatch({ control: form.control, name: 'kind' });
  const shiftRotationId = useWatch({ control: form.control, name: 'shiftRotationId' });
  const crewCode = useWatch({ control: form.control, name: 'crewCode' });

  // A warning is about what was sent: it is shown only while the form still holds what was sent, so "assign with these warnings" never assigns
  // something the person has not read.
  const current = JSON.stringify(useWatch({ control: form.control }));
  const warnings = warned !== null && warned.values === current ? warned.messages : null;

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
  const rotations = useEveryShiftRotation({ status: 'Active', enabled: kind === 'rotation' });
  const rotation = rotations.items.find((item) => item.id === shiftRotationId);
  /** The crew to choose with a rotation: the one asked for when it is one of its crews, or its only crew. */
  const crewOf = (id: string, asked: string | null) => {
    const crews = rotations.items.find((item) => item.id === id)?.crews ?? [];
    const named = crews.find((crew) => crew.crewCode === asked);
    return named?.crewCode ?? (crews.length === 1 ? (crews[0]?.crewCode ?? '') : '');
  };
  // The rotation of `?rotacion=` and the crew of `?cuadrilla=` are chosen once their options exist; one that is not active is not.
  const presetRotation = params.get('rotacion');
  const presetRotationFound =
    presetRotation !== null && rotations.items.some((item) => item.id === presetRotation);
  const presetCrew = presetRotationFound ? crewOf(presetRotation, params.get('cuadrilla')) : '';
  useEffect(() => {
    if (presetRotationFound && form.getValues('shiftRotationId') === '') {
      form.setValue('shiftRotationId', presetRotation);
      form.setValue('crewCode', presetCrew);
    }
  }, [form, presetRotation, presetRotationFound, presetCrew]);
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
      if (assignment.shiftRotationId !== null) {
        const state: RotationAssignedState = {
          assignedRotation: {
            name: sent.current?.rotation ?? '',
            crew: assignment.crewCode ?? '',
            target: sentTarget.current,
          },
        };
        await navigate('/configuracion/horarios/asignaciones', { state });
        return;
      }

      const schedule = schedules.items.find((item) => item.id === assignment.workScheduleId);
      const state: AssignmentsState = {
        assigned: { code: schedule?.code ?? '', target: sentTarget.current },
      };
      await navigate('/configuracion/horarios/asignaciones', { state });
    },
    onError: (error) => {
      const sameKey = sameKeyConflict(error);
      const lost = mayHaveArrived(error);
      if (lost || sameKey === 'applied') {
        // The API may have saved the assignment before its answer was lost, or says it did (07 §1.4): the list is read again, where the person finds it
        // (parts 3m-6 and 3m-7).
        void queryClient.invalidateQueries({ queryKey: getScheduleAssignmentsListQueryKey() });
      }

      // After "asignar con estas advertencias" whose answer may not have arrived, or whose first save is still running, the warnings stay: the person may
      // still be retrying what they accepted, and that retry is the same body with the same key, never a second assignment that the API refuses (409
      // `ScheduleAssignmentOverlap`; 07 §1.4; as a new template, part 3m-7).
      if (!((lost || sameKey === 'running') && sent.current?.draft.acceptWarnings === true)) {
        setWarned(null);
      }

      const problems = error.status === 400 ? (error.problem.errors ?? {}) : {};
      // The warnings of RN-047 of a rotation (400 `ScheduleWarningsNotAccepted`), to be read and accepted.
      const accept = problems.acceptWarnings;
      if (accept !== undefined && sent.current !== null) {
        setWarned({ messages: accept, values: sent.current.values });
      }

      const placed = Object.entries(problems).flatMap(([key, messages]) => {
        const field = fieldOf[key];
        return field === undefined ? [] : [{ field, message: messages.join(' ') }];
      });
      if (placed.length === 0) {
        if (accept === undefined) {
          setFailure(error);
        }

        return;
      }

      placed.forEach(({ field, message }, index) => {
        form.setError(field, { message }, { shouldFocus: index === 0 });
      });
    },
  });

  const errors = form.formState.errors;
  // Only the fields whose control is on the page: those of the mode chosen (MINOR 4913225266 of #412).
  const fields =
    kind === 'template'
      ? (['targetType', 'targetId', 'workScheduleId', 'validFrom', 'lastDay'] as const)
      : ([
          'targetType',
          'targetId',
          'shiftRotationId',
          'crewCode',
          'validFrom',
          'lastDay',
        ] as const);
  const summary =
    form.formState.submitCount > 0
      ? fields.flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];

  const send = (draft: ScheduleAssignmentDraft, rotationName: string) => {
    setFailure(null);
    sent.current = { draft, values: JSON.stringify(form.getValues()), rotation: rotationName };
    create.mutate(draft);
  };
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
            sentTarget.current = targetName(values);
            // An answer that may not have arrived, or a first save of the same key still running, with the form unchanged since: the same body goes again
            // (its warnings accepted or not), so its key is the same and the API repeats its first answer (07 §1.4; as a new template, part 3m-7).
            const last = sent.current;
            const retry =
              failure !== null &&
              (mayHaveArrived(failure) || sameKeyConflict(failure) === 'running') &&
              last?.values === JSON.stringify(form.getValues());
            if (retry) {
              send(last.draft, last.rotation);
              return;
            }

            const target = {
              targetType: values.targetType,
              targetId: values.targetType === 'Tenant' ? null : values.targetId,
            };
            const days = {
              validFrom: values.validFrom,
              validTo: values.lastDay === '' ? null : addDays(values.lastDay, 1),
            };
            if (values.kind === 'rotation') {
              send(
                {
                  ...target,
                  workScheduleId: null,
                  shiftRotationId: values.shiftRotationId,
                  crewCode: values.crewCode,
                  ...days,
                },
                rotation?.name ?? '',
              );
              return;
            }

            send({ ...target, workScheduleId: values.workScheduleId, ...days }, '');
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

        <fieldset className="flex flex-col gap-2" id={ids.kind}>
          <legend className="mb-2 text-label font-medium">
            {t(($) => $.page.schedules.rotations.assignment.what)}
          </legend>
          <div className="flex flex-wrap gap-4">
            {KINDS.map((option) => {
              const registered = form.register('kind');
              return (
                <label className="flex min-h-touch items-center gap-2" key={option}>
                  <input
                    className="size-5"
                    type="radio"
                    value={option}
                    {...registered}
                    onChange={(event) => {
                      // The controls of the other mode leave the page: so do their errors (09 §2.5; MINOR 4913225266 of #412).
                      form.clearErrors(
                        option === 'template'
                          ? ['shiftRotationId', 'crewCode']
                          : ['workScheduleId'],
                      );
                      void registered.onChange(event);
                    }}
                  />
                  {t(($) => $.page.schedules.rotations.assignment[option])}
                </label>
              );
            })}
          </div>
        </fieldset>

        <div className="grid gap-4 sm:grid-cols-2">
          {kind === 'template' ? (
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
          ) : (
            <>
              <FormField
                error={errors.shiftRotationId?.message}
                id={ids.shiftRotationId}
                label={t(($) => $.page.schedules.rotations.assignment.rotationField)}
                required
              >
                {(control) => {
                  const registered = form.register('shiftRotationId');
                  return (
                    <select
                      aria-busy={rotations.query.isFetching}
                      className={controlClasses}
                      {...control}
                      {...registered}
                      onChange={(event) => {
                        form.setValue('crewCode', crewOf(event.target.value, null));
                        form.clearErrors('crewCode');
                        void registered.onChange(event);
                      }}
                    >
                      <option value="">
                        {t(($) => $.page.schedules.assignments.form.targetPlaceholder)}
                      </option>
                      {rotations.items.map((item) => (
                        <option key={item.id} value={item.id}>
                          {item.name}
                        </option>
                      ))}
                    </select>
                  );
                }}
              </FormField>
              <FormField
                description={t(($) => $.page.schedules.rotations.assignment.crewHelp)}
                error={errors.crewCode?.message}
                id={ids.crewCode}
                label={t(($) => $.page.schedules.rotations.assignment.crew)}
                required
              >
                {(control) => (
                  <select
                    className={controlClasses}
                    {...control}
                    {...form.register('crewCode')}
                    value={crewCode}
                  >
                    <option value="">
                      {t(($) => $.page.schedules.assignments.form.targetPlaceholder)}
                    </option>
                    {(rotation?.crews ?? []).map((crew) => (
                      <option key={crew.crewCode} value={crew.crewCode}>
                        {t(($) => $.page.schedules.rotations.assignment.crewOption, {
                          code: crew.crewCode,
                          offset: String(crew.offsetDays),
                        })}
                      </option>
                    ))}
                  </select>
                )}
              </FormField>
            </>
          )}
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
        {kind === 'template' && schedules.query.isError && (
          <ErrorState
            onRetry={() => void schedules.query.refetch()}
            supportCode={schedules.query.error.supportCode}
          />
        )}
        {kind === 'rotation' && rotations.query.isError && (
          <ErrorState
            onRetry={() => void rotations.query.refetch()}
            supportCode={rotations.query.error.supportCode}
          />
        )}

        {warnings !== null && (
          <WarningsPanel
            accept={t(($) => $.page.schedules.rotations.assignment.warnings.accept)}
            body={t(($) => $.page.schedules.rotations.assignment.warnings.body)}
            messages={warnings}
            onAccept={() => {
              if (sent.current !== null) {
                send({ ...sent.current.draft, acceptWarnings: true }, sent.current.rotation);
              }
            }}
            pending={create.isPending}
            title={t(($) => $.page.schedules.rotations.assignment.warnings.title)}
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
        {failure &&
          (kind === 'rotation' && failure.status === 404 ? (
            // 07: the rotation, its crew or the target no longer exist (or the rotation is not active any more).
            <ErrorState
              body={t(($) => $.page.schedules.rotations.assignment.notFound.body)}
              supportCode={failure.supportCode}
              title={t(($) => $.page.schedules.rotations.assignment.notFound.title)}
            />
          ) : (
            <Failure failure={failure} />
          ))}
      </form>
    </section>
  );
}

/**
 * What the API refused, in words where the page knows the reason (07: 403 of a smaller scope, 404, 409, and the 422 of a schedule that programs for a
 * minor what art. 177 and 178 forbid, BLK-F2-003 part 3i; no answer or a 5xx, which may have saved it, so the same body goes again with the same key,
 * 07 §1.4, part 3m-7; the 409 `Conflict` of the key, still running or already saved, part 3m-6); otherwise the standard error. An assignment already
 * saved is not an error: the page says where it is.
 */
function Failure({ failure }: { failure: ApiProblem }) {
  const { t } = useTranslation();
  const sameKey = sameKeyConflict(failure);
  if (sameKey === 'applied') {
    return (
      <AppliedNotice
        link={t(($) => $.page.schedules.assignments.form.applied.link)}
        text={t(($) => $.page.schedules.assignments.form.applied.body)}
        to="/configuracion/horarios/asignaciones"
      />
    );
  }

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
              : mayHaveArrived(failure)
                ? 'unknown'
                : sameKey;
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
