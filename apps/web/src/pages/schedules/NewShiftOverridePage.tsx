import {
  getShiftOverridesListQueryKey,
  shiftOverridesCreate,
  type ApiProblem,
  type ShiftOverrideDraft,
  type ShiftOverrideView,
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
import { useId, useMemo, useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useNavigate } from 'react-router';
import { z } from 'zod';
import {
  mayHaveArrived,
  sameKeyConflict,
  useIdempotencyKey,
  withIdempotencyKey,
} from '../../app/idempotency';
import { WorkerSearch } from '../policies/WorkerSearch';
import { AppliedNotice } from './NewSchedulePage';
import {
  isReason,
  isWorkdayDate,
  OVERRIDES,
  overrideState,
  overrideStateOf,
  placeOfOverrideError,
  type OverrideWorker,
} from './override';
import { positionOfChoice, REST } from './rotation';
import { WarningsPanel } from './RotationFormPage';
import { shiftGroups, useShiftCatalogue } from './shifts';

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  search: 'cambio-buscar',
  employeeId: 'cambio-trabajador',
  workdayDate: 'cambio-dia',
  shift: 'cambio-turno',
  designation: 'cambio-festivo',
  reason: 'cambio-motivo',
} as const;

type Field = Exclude<keyof typeof ids, 'search'>;

/** What was sent: the body, the worker of its path and the values of the form when it was sent, which its warnings are about (D14). */
interface Sent {
  draft: ShiftOverrideDraft;
  worker: OverrideWorker;
  values: string;
}

/**
 * UX-095, changes of shift by date (RF-TUR-003 CA2, RN-040 step 1, RN-041; BLK-F2-003 part 3m-2): the person chooses a worker, a day and what it
 * schedules that day, a shift of a day of the last version of an active `Fixed` or `WeeklyVariable` template (`SUPUESTO` 50 and 61 of the block) or
 * rest, designates a holiday to be worked (art. 75) when the shift falls on one, and may write a reason. The API checks the LFT with the parameters of
 * that day (RN-047): with warnings the person reads them and may save it with them, only while the form still holds what was sent (D14); what the rules
 * of minors forbid (art. 177 and 178, 422 `ScheduleViolatesLaw`) is never accepted. A change is neither edited nor undone (PA-F2-003-5): a second one of
 * the same day is refused (409 `DuplicateShiftOverride`).
 */
export function NewShiftOverridePage() {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const passed = overrideStateOf(useLocation().state);
  const [worker, setWorker] = useState<OverrideWorker | null>(passed?.worker ?? null);
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const [warned, setWarned] = useState<{ messages: string[]; values: string } | null>(null);
  const sent = useRef<Sent | null>(null);
  const schema = useMemo(
    () =>
      z.object({
        employeeId: z.string().min(
          1,
          t(($) => $.page.schedules.overrides.form.workerError),
        ),
        workdayDate: z.string().refine(
          isWorkdayDate,
          t(($) => $.page.schedules.overrides.form.dateError),
        ),
        shift: z.string().refine(
          (choice) => positionOfChoice(choice) !== null,
          t(($) => $.page.schedules.overrides.form.shiftError),
        ),
        designation: z.boolean(),
        reason: z.string().refine(
          isReason,
          t(($) => $.page.schedules.overrides.form.reasonError),
        ),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      employeeId: passed?.worker.id ?? '',
      workdayDate: '',
      shift: '',
      designation: false,
      reason: '',
    },
  });
  const employeeId = useWatch({ control: form.control, name: 'employeeId' });
  const shift = useWatch({ control: form.control, name: 'shift' });
  // The designation goes with a shift only (RN-041): with rest or no shift yet, its control is not on the page.
  const designates = shift !== '' && shift !== REST;

  // A warning is about what was sent: it is shown only while the form still holds what was sent, so "save with these warnings" never saves something
  // the person has not read (D14).
  const current = JSON.stringify(useWatch({ control: form.control }));
  const warnings = warned !== null && warned.values === current ? warned.messages : null;

  const catalogue = useShiftCatalogue();
  const groups = shiftGroups(t, catalogue);

  /** The message of an error of the API on a field, in the words of the page (07 §1.3: `errors` by path). */
  const serverError = (
    place: Exclude<ReturnType<typeof placeOfOverrideError>, { group: string }>,
    draft: ShiftOverrideDraft,
  ): { field: Field; message: string } => {
    switch (place.field) {
      case 'workdayDate':
        return {
          field: 'workdayDate',
          message: t(($) => $.page.schedules.overrides.form.server.workdayDate),
        };
      case 'reason':
        return { field: 'reason', message: t(($) => $.page.schedules.overrides.form.reasonError) };
      case 'shift':
        return {
          field: 'shift',
          message: place.dayOfVersion
            ? t(($) => $.page.schedules.overrides.form.server.shiftDay)
            : t(($) => $.page.schedules.overrides.form.server.shift),
        };
      case 'designation':
        // The API says why by what was sent: a designation on a day that is not a holiday of the worker, or a shift on one without it (RN-041).
        return {
          field: 'designation',
          message:
            draft.isHolidayWorkDesignation === true
              ? t(($) => $.page.schedules.overrides.form.server.notHoliday)
              : t(($) => $.page.schedules.overrides.form.server.holiday),
        };
    }
  };

  const keyFor = useIdempotencyKey();
  const create = useMutation<ShiftOverrideView, ApiProblem, Sent>({
    // The worker goes in the path, not in the body: the key is of both, so the same day for another worker is another operation.
    mutationFn: ({ draft, worker: { id } }) =>
      shiftOverridesCreate(id, draft, withIdempotencyKey(keyFor({ employeeId: id, draft }))),
    onSuccess: async (override, { worker: saved }) => {
      await queryClient.invalidateQueries({
        queryKey: getShiftOverridesListQueryKey(saved.id),
      });
      await navigate(OVERRIDES, { state: overrideState(saved, override.workdayDate) });
    },
    onError: (error, { draft, worker: sentTo }) => {
      const sameKey = sameKeyConflict(error);
      const lost = mayHaveArrived(error);
      if (lost || sameKey === 'applied') {
        // The API may have saved the change before its answer was lost, or says it did (07 §1.4): the list of the changes of that worker is read again,
        // where the person finds it (parts 3m-6 and 3m-7).
        void queryClient.invalidateQueries({ queryKey: getShiftOverridesListQueryKey(sentTo.id) });
      }

      // After "guardar con estas advertencias" whose answer may not have arrived, or whose first save is still running, the warnings stay: the person may
      // still be retrying what they accepted, and that retry is the same body with the same key, never a second change of the day that the API refuses
      // (409 `DuplicateShiftOverride`; 07 §1.4; as a new template, part 3m-7).
      if (!((lost || sameKey === 'running') && draft.acceptWarnings === true)) {
        setWarned(null);
      }

      if (error.status === 409 && error.code === 'DuplicateShiftOverride') {
        form.setError(
          'workdayDate',
          { message: t(($) => $.page.schedules.overrides.form.server.duplicate) },
          { shouldFocus: true },
        );
        return;
      }

      if (error.status !== 400) {
        setFailure(error);
        return;
      }

      const placed: { field: Field; message: string }[] = [];
      let general = false;
      for (const [path, messages] of Object.entries(error.problem.errors ?? {})) {
        const place = placeOfOverrideError(path);
        if ('group' in place) {
          if (place.group === 'warnings' && sent.current !== null) {
            // The warnings of RN-047 (400 `ScheduleWarningsNotAccepted`), to be read and accepted.
            setWarned({ messages, values: sent.current.values });
          } else {
            general = true;
          }

          continue;
        }

        placed.push(serverError(place, draft));
      }

      placed.forEach(({ field, message }, index) => {
        form.setError(field, { message }, { shouldFocus: index === 0 });
      });
      if (general || (placed.length === 0 && !hasWarnings(error))) {
        setFailure(error);
      }
    },
  });

  const errors = form.formState.errors;
  // Only the fields whose control is on the page (MINOR 4913225266 of #412): the designation goes with a shift.
  const fields: readonly Field[] = designates
    ? ['employeeId', 'workdayDate', 'shift', 'designation', 'reason']
    : ['employeeId', 'workdayDate', 'shift', 'reason'];
  const summary =
    form.formState.submitCount > 0
      ? fields.flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];

  const send = (draft: ShiftOverrideDraft, chosen: OverrideWorker, values: string) => {
    setFailure(null);
    sent.current = { draft, worker: chosen, values };
    create.mutate(sent.current);
  };
  const shiftError = errors.shift?.message;
  const designationError = errors.designation?.message;

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.schedules.overrides.form.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.schedules.overrides.form.intro)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            // The worker named is the one chosen in the search (its name goes to the list); the shift is a choice of the select.
            const chosen = worker;
            const position = positionOfChoice(values.shift);
            if (chosen?.id !== values.employeeId || position === null) {
              return;
            }

            // An answer that may not have arrived, or a first save of the same key still running, with the form unchanged since: the same body goes again
            // for the same worker (its warnings accepted or not), so its key is the same and the API repeats its first answer (07 §1.4; as a new template,
            // part 3m-7).
            const last = sent.current;
            const retry =
              failure !== null &&
              (mayHaveArrived(failure) || sameKeyConflict(failure) === 'running') &&
              last?.values === JSON.stringify(form.getValues());
            if (retry) {
              send(last.draft, last.worker, last.values);
              return;
            }

            const reason = values.reason.trim();
            send(
              {
                workdayDate: values.workdayDate,
                definition: position,
                ...(position !== REST && values.designation
                  ? { isHolidayWorkDesignation: true }
                  : {}),
                ...(reason === '' ? {} : { reason }),
              },
              chosen,
              JSON.stringify(form.getValues()),
            );
          })(event)
        }
      >
        <WorkerSearch
          error={errors.employeeId?.message}
          ids={{ search: ids.search, results: ids.employeeId }}
          initial={passed?.worker}
          labels={{
            search: t(($) => $.page.policies.workerSearch.search),
            results: t(($) => $.page.schedules.overrides.form.worker),
          }}
          onSelect={setWorker}
          radio={form.register('employeeId')}
          selected={employeeId}
        />

        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.workdayDate?.message}
            id={ids.workdayDate}
            label={t(($) => $.page.schedules.overrides.form.date)}
            required
          >
            {(control) => (
              <input
                className={controlClasses}
                type="date"
                {...control}
                {...form.register('workdayDate')}
              />
            )}
          </FormField>
          <FormField
            className="sm:col-span-2"
            description={t(($) => $.page.schedules.overrides.form.shiftHelp)}
            error={shiftError}
            id={ids.shift}
            label={t(($) => $.page.schedules.overrides.form.shift)}
            required
          >
            {(control) => {
              const registered = form.register('shift');
              return (
                <select
                  aria-busy={catalogue.query.isFetching}
                  className={controlClasses}
                  {...control}
                  {...registered}
                  onChange={(event) => {
                    if (event.target.value === '' || event.target.value === REST) {
                      // The designation leaves the page with the shift: so do its value and its error (09 §2.5).
                      form.setValue('designation', false);
                      form.clearErrors('designation');
                    }

                    void registered.onChange(event);
                  }}
                >
                  <option value="">
                    {t(($) => $.page.schedules.overrides.form.shiftPlaceholder)}
                  </option>
                  <option value={REST}>{t(($) => $.page.schedules.rotations.shift.rest)}</option>
                  {groups.map((group) => (
                    <optgroup key={group.id} label={group.label}>
                      {group.choices.map((choice) => (
                        <option key={choice.value} value={choice.value}>
                          {choice.label}
                        </option>
                      ))}
                    </optgroup>
                  ))}
                </select>
              );
            }}
          </FormField>
        </div>
        {catalogue.query.isSuccess && !catalogue.query.hasNextPage && groups.length === 0 && (
          <p className="text-muted-foreground">
            {t(($) => $.page.schedules.overrides.form.noShifts)}
          </p>
        )}
        {catalogue.query.isError && (
          <ErrorState
            onRetry={() => void catalogue.query.refetch()}
            supportCode={catalogue.query.error.supportCode}
          />
        )}

        {designates && (
          <div className="flex flex-col gap-1">
            <label className="flex min-h-touch items-center gap-2" htmlFor={ids.designation}>
              <input
                aria-describedby={
                  designationError === undefined
                    ? `${ids.designation}-description`
                    : `${ids.designation}-description ${ids.designation}-error`
                }
                aria-invalid={designationError !== undefined}
                className="size-5"
                id={ids.designation}
                type="checkbox"
                {...form.register('designation')}
              />
              {t(($) => $.page.schedules.overrides.form.designation)}
            </label>
            <p className="text-note text-muted-foreground" id={`${ids.designation}-description`}>
              {t(($) => $.page.schedules.overrides.form.designationHelp)}
            </p>
            {designationError && (
              <p
                className="flex items-center gap-1 text-label text-status-danger"
                id={`${ids.designation}-error`}
              >
                <CircleAlert aria-hidden="true" className="size-4" />
                {designationError}
              </p>
            )}
          </div>
        )}

        <FormField
          description={t(($) => $.page.schedules.overrides.form.reasonHelp)}
          error={errors.reason?.message}
          id={ids.reason}
          label={t(($) => $.page.schedules.overrides.form.reason)}
        >
          {(control) => (
            <input
              autoComplete="off"
              className={controlClasses}
              type="text"
              {...control}
              {...form.register('reason')}
            />
          )}
        </FormField>

        {warnings !== null && (
          <WarningsPanel
            accept={t(($) => $.page.schedules.overrides.form.warnings.accept)}
            body={t(($) => $.page.schedules.overrides.form.warnings.body)}
            messages={warnings}
            onAccept={() => {
              const last = sent.current;
              if (last !== null) {
                send({ ...last.draft, acceptWarnings: true }, last.worker, last.values);
              }
            }}
            pending={create.isPending}
            title={t(($) => $.page.schedules.overrides.form.warnings.title)}
          />
        )}

        <div className="flex flex-wrap gap-2">
          <Button aria-busy={create.isPending} disabled={create.isPending} type="submit">
            {t(($) => $.page.schedules.overrides.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link state={worker === null ? undefined : overrideState(worker)} to={OVERRIDES}>
              {t(($) => $.page.schedules.overrides.form.cancel)}
            </Link>
          </Button>
        </div>
        {failure && <Failure failure={failure} worker={create.variables?.worker ?? null} />}
      </form>
    </section>
  );
}

/** Whether a 400 carries the warnings of RN-047 to accept. */
function hasWarnings(error: ApiProblem): boolean {
  return error.problem.errors?.acceptWarnings !== undefined;
}

/**
 * What the API refused, in words where the page knows the reason (07: 403 without `ShiftOverride.Manage`; 404 of a worker that does not exist or is
 * outside the scope of the person, which look the same, or of a version of a template that does not exist; the 422 of a change that programs for a minor
 * what art. 177 and 178 forbid, which is not a warning to accept, part 3i; no answer or a 5xx, which may have saved it, so the same body goes again with
 * the same key, 07 §1.4; the 409 `Conflict` of that key, still running or already saved, part 3m-6); otherwise the standard error. A change already
 * saved is not an error: the page says where it is, the list of the changes of the worker it was sent for.
 */
function Failure({ failure, worker }: { failure: ApiProblem; worker: OverrideWorker | null }) {
  const { t } = useTranslation();
  const sameKey = sameKeyConflict(failure);
  if (sameKey === 'applied') {
    return (
      <AppliedNotice
        link={t(($) => $.page.schedules.overrides.form.applied.link)}
        state={worker === null ? undefined : overrideState(worker)}
        text={t(($) => $.page.schedules.overrides.form.applied.body)}
        to={OVERRIDES}
      />
    );
  }

  const known =
    failure.status === 403
      ? 'forbidden'
      : failure.status === 404
        ? 'notFound'
        : failure.status === 422 && failure.code === 'ScheduleViolatesLaw'
          ? 'minors'
          : mayHaveArrived(failure)
            ? 'unknown'
            : sameKey;
  return known === null ? (
    <ErrorState supportCode={failure.supportCode} />
  ) : (
    <ErrorState
      body={t(($) => $.page.schedules.overrides.form[known].body)}
      supportCode={failure.supportCode}
      title={t(($) => $.page.schedules.overrides.form[known].title)}
    />
  );
}
