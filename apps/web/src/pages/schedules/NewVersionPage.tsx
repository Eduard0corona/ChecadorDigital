import {
  getWorkSchedulesGetQueryKey,
  getWorkSchedulesListQueryKey,
  workScheduleVersionsCreate,
  workSchedulesGet,
  type ApiProblem,
  type WorkScheduleVersionDraft,
  type WorkScheduleVersionView,
  type WorkScheduleView,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  addDays,
  controlClasses,
  formatLocalDate,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { mayHaveArrived, useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { kindOf, type ScheduleValues } from './definition';
import {
  Messages,
  errorSummary,
  placeServerErrors,
  scheduleSchema,
  type VersionRules,
} from './NewSchedulePage';
import { WarningsPanel } from './RotationFormPage';
import { BreaksFields, FlexFields, WeekGrid, ids } from './ScheduleFields';
import { LoadingRows, kindLabel } from './SchedulesPage';
import { describeSchedule, readSchedule } from './summary';
import {
  lastVersionOf,
  modeOfKind,
  numberOf,
  startOfVersion,
  versionDraftOf,
  type VersionSavedState,
} from './version';

/** The section of the templates of Horarios, where the page goes back to. */
const SCHEDULES = '/configuracion/horarios';

/** The last day the API reads in a date (`ScheduleRules.Date`: "entre 1900 y 9998"). */
const LAST_DATE = '9998-12-31';

/** A template with all its versions, read from the API (07: GET /work-schedules/{workScheduleId}). */
function useWorkSchedule(workScheduleId: string) {
  return useQuery<WorkScheduleView, ApiProblem>({
    queryKey: getWorkSchedulesGetQueryKey(workScheduleId),
    queryFn: ({ signal }) => workSchedulesGet(workScheduleId, { signal }),
  });
}

/**
 * UX-095, "editar una plantilla en uso pide fecha efectiva y crea versión" (RF-TUR-001 CA2; BLK-F2-003 part 3m-4): a new version of a template from its
 * first day. The template is read again each time the page opens, and the form starts from its last version as the API gives it; a last version read
 * again (another person added one, or this one with an answer that was lost) is a new form, and the page says so.
 */
export function NewVersionPage() {
  const { workScheduleId = '' } = useParams();
  const schedule = useWorkSchedule(workScheduleId);
  const last = schedule.data === undefined ? null : lastVersionOf(schedule.data);
  // The last version of the first read since the page opened (not one kept from before): a later one is said above the form that starts again from it
  // (review of #429). A version this page saved is its own, and is not said.
  const [opened, setOpened] = useState<string | null>(null);
  if (last !== null && opened === null && schedule.isFetchedAfterMount) {
    setOpened(last.id);
  }

  if (schedule.data === undefined) {
    return <ScheduleLoading schedule={schedule} />;
  }

  return last === null ? (
    <Page>
      <Notice />
    </Page>
  ) : (
    <VersionPage
      key={last.id}
      last={last}
      onSaved={setOpened}
      renewed={opened !== null && last.id !== opened}
      schedule={schedule.data}
    />
  );
}

/** The frame of the page and the way back to the list. */
function Page({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  return (
    <section className="flex max-w-4xl flex-col gap-4">
      {children}
      <div>
        <Link className="text-primary underline underline-offset-4" to={SCHEDULES}>
          {t(($) => $.page.schedules.version.back)}
        </Link>
      </div>
    </section>
  );
}

/** Why the page has no form: a template without a schedule, a kind this web does not write, or a last version it cannot read. */
function Notice({ children }: { children?: string }) {
  const { t } = useTranslation();
  return (
    <p className="rounded-card border border-border p-4" role="alert">
      {children ?? t(($) => $.page.schedules.version.unreadable)}
    </p>
  );
}

/** The page while the template is read, or what stopped it: not found (404) or another error. */
function ScheduleLoading({ schedule }: { schedule: ReturnType<typeof useWorkSchedule> }) {
  const { t } = useTranslation();
  if (schedule.isPending) {
    return (
      <section className="flex max-w-4xl flex-col gap-4">
        <LoadingRows />
      </section>
    );
  }

  return (
    <Page>
      {schedule.error?.status === 404 ? (
        <Notice>{t(($) => $.page.schedules.version.notFound)}</Notice>
      ) : (
        <ErrorState
          onRetry={() => void schedule.refetch()}
          supportCode={schedule.error?.supportCode}
        />
      )}
    </Page>
  );
}

/** The template and its last version: its name, its kind, the number and first day of the last version and its schedule in words. */
function TemplateFacts({
  schedule,
  last,
}: {
  schedule: WorkScheduleView;
  last: WorkScheduleVersionView;
}) {
  const { t } = useTranslation();
  const facts = [
    { term: t(($) => $.page.schedules.version.name), value: schedule.name },
    { term: t(($) => $.page.schedules.version.kind), value: kindLabel(t, schedule.kind) },
    {
      term: t(($) => $.page.schedules.version.last),
      value: t(($) => $.page.schedules.version.lastValue, {
        number: numberOf(last.versionNumber),
        date: formatLocalDate(last.validFrom),
      }),
    },
    {
      term: t(($) => $.page.schedules.version.schedule),
      value: describeSchedule(t, readSchedule(last.definition)),
    },
  ];
  return (
    <dl className="grid gap-x-4 gap-y-1 rounded-card border border-border p-4 sm:grid-cols-[max-content_1fr]">
      {facts.map(({ term, value }) => (
        <div className="contents" key={term}>
          <dt className="font-medium">{term}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  );
}

/**
 * The page of a template read: its facts, and the form of the new version when its kind takes one and its last version can be read. `renewed`: the
 * last version is not the one the page first read, so the form starts again from it; `onSaved` gets the version the form saved.
 */
function VersionPage({
  schedule,
  last,
  renewed,
  onSaved,
}: {
  schedule: WorkScheduleView;
  last: WorkScheduleVersionView;
  renewed: boolean;
  onSaved: (versionId: string) => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const start = useMemo(() => startOfVersion(schedule, last.definition), [schedule, last]);
  const heading = (
    <>
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.schedules.version.title, { code: schedule.code })}
      </h1>
      <TemplateFacts last={last} schedule={schedule} />
      {renewed && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.schedules.version.renewed, {
            number: numberOf(last.versionNumber),
            date: formatLocalDate(last.validFrom),
          })}
        </p>
      )}
    </>
  );
  if (start === null) {
    const reason =
      schedule.kind === 'Unscheduled'
        ? t(($) => $.page.schedules.version.unscheduled)
        : modeOfKind(schedule.kind) === null
          ? t(($) => $.page.schedules.version.unknownKind)
          : undefined;
    return (
      <Page>
        {heading}
        <Notice>{reason}</Notice>
      </Page>
    );
  }

  return (
    <section aria-labelledby={headingId} className="flex max-w-4xl flex-col gap-4">
      {heading}
      <VersionForm last={last} onSaved={onSaved} schedule={schedule} start={start} />
    </section>
  );
}

/** What was sent: the body, the values of the form when it was sent (its warnings are about them, D14), and those values as they were. */
interface Sent {
  draft: WorkScheduleVersionDraft;
  values: string;
  form: ScheduleValues;
}

/** What stopped a save: the template changed (another version came first, 409) or another answer of the API. */
type Failure = { kind: 'changed' } | { kind: 'problem'; problem: ApiProblem };

/**
 * The 409 `Conflict` of `IdempotencyKeyMiddleware` to the same key (07 §1.4): with `Retry-After` the first save of that key is still running, so the
 * same body goes again with the same key in a moment; without it that save was already done and its answer lost, so the template is read again (a retry
 * would get the same 409 forever). As `reports.ts`, `batch.ts` and `CancelExport.tsx` (review of #429).
 */
const sameKeyConflict = (problem: ApiProblem): 'running' | 'applied' | null =>
  problem.status === 409 && problem.code === 'Conflict'
    ? problem.retryAfter !== null
      ? 'running'
      : 'applied'
    : null;

/**
 * The form of the new version (07: POST /work-schedules/{workScheduleId}/versions, with `Idempotency-Key`): the first day, after that of the last
 * version, and what it schedules, written with the controls of a new template of its kind (part 3m-3), which does not change. The API computes its
 * figures and its warnings of RN-047 with the legal parameters in force; the person reads them and may save it with them only while the form still holds
 * what was sent (D14). A version that programs for a minor what art. 177 and 178 forbid is never saved (422, part 3i).
 */
function VersionForm({
  schedule,
  last,
  start,
  onSaved,
}: {
  schedule: WorkScheduleView;
  last: WorkScheduleVersionView;
  start: ScheduleValues;
  /** The version saved, before the template with it goes to the cache: the page does not say it as one read again. */
  onSaved: (versionId: string) => void;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [warned, setWarned] = useState<{ messages: string[]; values: string } | null>(null);
  const [serverWeek, setServerWeek] = useState<string[]>([]);
  const sent = useRef<Sent | null>(null);
  const number = numberOf(last.versionNumber);
  const fixed = schedule.kind === 'Fixed';
  const schema = useMemo(() => {
    const rules: VersionRules = { after: last.validFrom, number, fixed };
    return scheduleSchema(t, rules);
  }, [t, last.validFrom, number, fixed]);
  const form = useForm<ScheduleValues>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: start,
  });

  // A warning is about what was sent: it is shown only while the form still holds what was sent, so "save with these warnings" never saves something
  // the person has not read (D14).
  const current = JSON.stringify(useWatch({ control: form.control }));
  const warnings = warned !== null && warned.values === current ? warned.messages : null;
  const values = form.getValues();

  const keyFor = useIdempotencyKey();
  const save = useMutation<WorkScheduleView, ApiProblem, WorkScheduleVersionDraft>({
    // The template goes in the route and not in the body: the key is of both, so the same body for another template is another operation.
    mutationFn: (draft) =>
      workScheduleVersionsCreate(
        schedule.id,
        draft,
        withIdempotencyKey(keyFor({ workScheduleId: schedule.id, draft })),
      ),
    onSuccess: async (saved) => {
      const version = lastVersionOf(saved);
      const state: VersionSavedState = {
        savedVersion: {
          code: saved.code,
          number: version === null ? number + 1 : numberOf(version.versionNumber),
          validFrom: version?.validFrom ?? sent.current?.draft.validFrom ?? '',
        },
      };
      // The list shows the last version of each template: it is read again with the new one.
      await queryClient.invalidateQueries({ queryKey: getWorkSchedulesListQueryKey() });
      await navigate(SCHEDULES, { state });
      if (version !== null) {
        onSaved(version.id);
      }

      queryClient.setQueryData(getWorkSchedulesGetQueryKey(saved.id), saved);
    },
    onError: (error) => {
      const sameKey = sameKeyConflict(error);
      if (mayHaveArrived(error) || sameKey === 'applied') {
        // The API may have added the version before its answer was lost, or says it did (07 §1.4): the template is read again rather than taken as
        // unchanged. With the version, its last one is another, which is the key of the page, so the form starts again from it and no other body adds a
        // version nobody wanted to the history; without it, the form and the retry with the same key stay as they are (review of #429).
        void queryClient.invalidateQueries({ queryKey: getWorkSchedulesGetQueryKey(schedule.id) });
      }

      // After "guardar con estas advertencias" whose answer may not have arrived, or whose first save is still running, the warnings stay: the person may
      // still be retrying what they accepted, and that retry is the same body with the same key (07 §1.4; as the form of a new template, review of #428).
      const retrying = mayHaveArrived(error) || sameKey === 'running';
      if (!(retrying && sent.current?.draft.acceptWarnings === true)) {
        setWarned(null);
      }

      if (
        error.status === 409 &&
        (error.code === 'EffectiveDateConflict' || error.code === 'WorkScheduleBusy')
      ) {
        // Another version came first: the first day sent no longer comes after the last one, or both were saved at once.
        if (error.code === 'EffectiveDateConflict') {
          form.setError(
            'validFrom',
            { message: t(($) => $.page.schedules.version.conflictError) },
            { shouldFocus: true },
          );
        }

        setFailure({ kind: 'changed' });
        return;
      }

      const sentNow = sent.current;
      if (error.status !== 400 || sentNow === null) {
        setFailure({ kind: 'problem', problem: error });
        return;
      }

      const placed = placeServerErrors(t, error.problem.errors ?? {}, sentNow.form, true);
      if (placed.warnings !== null) {
        setWarned({ messages: placed.warnings, values: sentNow.values });
      }

      setServerWeek(placed.week);
      placed.fields.forEach(({ name, message }, index) => {
        form.setError(name, { message }, { shouldFocus: index === 0 });
      });
      if (
        placed.general ||
        (placed.fields.length === 0 && placed.week.length === 0 && placed.warnings === null)
      ) {
        setFailure({ kind: 'problem', problem: error });
      }
    },
  });

  const send = (draft: WorkScheduleVersionDraft) => {
    setFailure(null);
    setServerWeek([]);
    const snapshot = form.getValues();
    sent.current = { draft, values: JSON.stringify(snapshot), form: structuredClone(snapshot) };
    save.mutate(draft);
  };

  const errors = form.formState.errors;
  // A fixed template keeps the same segments and breaks every day worked: its message stays only while the days still differ.
  const differs = fixed && values.mode === 'days' && kindOf(values) !== 'Fixed';
  const fixedError = differs ? errors.days?.root?.message : undefined;
  const noneError = errors.days?.[0]?.works?.message;
  const week = [...(fixedError === undefined ? [] : [fixedError]), ...serverWeek];
  const weekMessages = [...(noneError ? [noneError] : []), ...week];
  const summary =
    form.formState.submitCount > 0 ? errorSummary(errors, values, week, ['validFrom']) : [];
  const kindHint = fixed
    ? differs
      ? t(($) => $.page.schedules.version.kindFixedDiffers)
      : t(($) => $.page.schedules.version.kindFixed)
    : t(($) => $.page.schedules.version.kindWeekly);
  const lastDate = formatLocalDate(last.validFrom);

  return (
    <>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.schedules.version.intro)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((valid) => {
            // An answer that may not have arrived, or a first save of the same key still running, with the form unchanged since: the same body goes again
            // (its warnings accepted or not), so its key is the same and the API repeats its first answer instead of adding the version twice (07 §1.4; as
            // the form of a new template).
            const last = sent.current;
            const retry =
              failure?.kind === 'problem' &&
              (mayHaveArrived(failure.problem) || sameKeyConflict(failure.problem) === 'running') &&
              last?.values === JSON.stringify(form.getValues());
            send(retry ? last.draft : versionDraftOf(valid));
          })(event)
        }
      >
        <div className="flex flex-col gap-2">
          <div className="grid gap-4 sm:grid-cols-2">
            <FormField
              description={t(($) => $.page.schedules.version.validFromHelp, {
                date: lastDate,
                number,
              })}
              error={errors.validFrom?.message}
              id={ids.validFrom}
              label={t(($) => $.page.schedules.version.validFrom)}
              required
            >
              {(control) => (
                <input
                  className={controlClasses}
                  max={LAST_DATE}
                  min={addDays(last.validFrom, 1)}
                  type="date"
                  {...control}
                  {...form.register('validFrom')}
                />
              )}
            </FormField>
          </div>
          <p className="max-w-prose text-note text-muted-foreground">
            {t(($) => $.page.schedules.version.scope)}
          </p>
        </div>

        {values.mode === 'days' && (
          <WeekGrid
            describedBy={weekMessages.length > 0 ? `${ids.week}-error` : undefined}
            form={form}
            kindHint={kindHint}
          >
            <Messages id={`${ids.week}-error`} messages={weekMessages} />
          </WeekGrid>
        )}
        {values.mode === 'Flexible' && <FlexFields form={form} />}
        <BreaksFields flexible={values.mode === 'Flexible'} form={form}>
          {null}
        </BreaksFields>

        {warnings !== null && (
          <WarningsPanel
            accept={t(($) => $.page.schedules.form.warnings.accept)}
            body={t(($) => $.page.schedules.form.warnings.body)}
            messages={warnings}
            onAccept={() => {
              // The warnings are shown only while the form holds what was sent (D14): the same body goes again, accepting them.
              if (sent.current !== null) {
                send({ ...sent.current.draft, acceptWarnings: true });
              }
            }}
            pending={save.isPending}
            title={t(($) => $.page.schedules.form.warnings.title)}
          />
        )}

        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.schedules.version.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={SCHEDULES}>{t(($) => $.page.schedules.version.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'changed' && (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <p>{t(($) => $.page.schedules.version.changed)}</p>
            <div>
              <Button
                onClick={() => {
                  // The template read again has another last version, which is the key of the form: it starts again from it.
                  void queryClient
                    .invalidateQueries({ queryKey: getWorkSchedulesGetQueryKey(schedule.id) })
                    .then(() => {
                      setFailure(null);
                    });
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.schedules.version.reload)}
              </Button>
            </div>
          </div>
        )}
        {failure?.kind === 'problem' && <ProblemMessage problem={failure.problem} />}
      </form>
    </>
  );
}

/**
 * What the API refused, in words where the page knows the reason (07: only a scope over the whole tenant adds a version, 403; a template that is not
 * there, 404; a version that programs for a minor what art. 177 and 178 forbid, which is not a warning to accept, 422 of part 3i; no answer or a 5xx,
 * which may have saved it, so the same body goes again with the same key, 07 §1.4; the 409 `Conflict` of that key, still running or already done);
 * otherwise the standard error.
 */
function ProblemMessage({ problem }: { problem: ApiProblem }) {
  const { t } = useTranslation();
  const known =
    problem.status === 403
      ? 'forbidden'
      : problem.status === 404
        ? 'removed'
        : problem.status === 422 && problem.code === 'ScheduleViolatesLaw'
          ? 'minors'
          : mayHaveArrived(problem)
            ? 'unknown'
            : sameKeyConflict(problem);
  return known === null ? (
    <ErrorState supportCode={problem.supportCode} />
  ) : (
    <ErrorState
      body={t(($) => $.page.schedules.version[known].body)}
      supportCode={problem.supportCode}
      title={t(($) => $.page.schedules.version[known].title)}
    />
  );
}
