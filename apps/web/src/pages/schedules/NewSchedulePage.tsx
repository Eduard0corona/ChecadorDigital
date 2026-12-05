import {
  getWorkSchedulesListQueryKey,
  workSchedulesCreate,
  type ApiProblem,
  type WorkScheduleDraft,
  type WorkScheduleView,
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
import { CircleAlert, TriangleAlert } from 'lucide-react';
import { useId, useMemo, useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { DAYS, definitionOf, kindOf, placeErrors, type DayCode } from './definition';
import type { CreatedState } from './SchedulesPage';

/** The code of a template, as the API checks it (`WorkSchedules.Code`): 1 to 32 upper-case letters, digits, - or _, from a letter or a digit. */
const CODE = /^[A-Z0-9][A-Z0-9_-]{0,31}$/;

/** A time of the day as an `<input type="time">` gives it. */
const TIME = /^\d{2}:\d{2}$/;

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  code: 'horario-clave',
  name: 'horario-nombre',
  validFrom: 'horario-desde',
  week: 'horario-dias',
  mealEnabled: 'horario-comida',
  mealFrom: 'horario-comida-desde',
  mealTo: 'horario-comida-hasta',
  mealMinutes: 'horario-comida-minutos',
  mealComputable: 'horario-comida-computa',
  mealPunch: 'horario-comida-registro',
} as const;

const dayIds = (day: DayCode) => ({
  works: `horario-${day}-trabaja`,
  start: `horario-${day}-inicio`,
  end: `horario-${day}-fin`,
});

/** The path of a field of a row of the grid, as react-hook-form names it (`days.0.start`). */
const dayField = <F extends 'works' | 'start' | 'end'>(index: number, field: F) =>
  `days.${String(index)}.${field}` as `days.${number}.${F}`;

/** The grid starts as an office week: Monday to Friday from 09:00 to 18:00, with a meal from 14:00 to 15:00 that does not count as time worked. */
const defaultValues = {
  code: '',
  name: '',
  validFrom: '',
  days: DAYS.map((day) => ({
    works: day !== 'Sat' && day !== 'Sun',
    start: '09:00',
    end: '18:00',
  })),
  meal: {
    enabled: true,
    from: '14:00',
    to: '15:00',
    minutes: '60',
    computable: false,
    punchRequired: false,
  },
};

/**
 * UX-095, minimal (10 BLK-F1-004): a new template from the grid of days × entry and exit (09: "la cuadrícula de horario es una tabla de campos de hora
 * con etiquetas «Lunes, inicio»"), with one meal for every day worked. Its kind follows from the grid (the same hours every day: fixed), and the API
 * computes the type of workday and the hours with the legal parameters in force. When the template goes over what the LFT allows (RN-047), the API
 * answers its warnings; the person reads them and may save it with them, which the version keeps with who accepted them.
 */
export function NewSchedulePage() {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const dayLabel = (day: DayCode) => t(($) => $.page.schedules.days[day]);
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const [warned, setWarned] = useState<{ messages: string[]; values: string } | null>(null);
  const [server, setServer] = useState<{ week: string[]; meal: string[] }>({ week: [], meal: [] });
  const sent = useRef<{ draft: WorkScheduleDraft; values: string } | null>(null);
  const schema = useMemo(
    () =>
      z
        .object({
          code: z
            .string()
            .trim()
            .regex(
              CODE,
              t(($) => $.page.schedules.form.codeError),
            ),
          name: z
            .string()
            .trim()
            .min(
              1,
              t(($) => $.page.schedules.form.nameError),
            )
            .max(
              200,
              t(($) => $.page.schedules.form.nameError),
            ),
          validFrom: z.string().regex(
            DATE,
            t(($) => $.page.schedules.form.validFromError),
          ),
          days: z.array(z.object({ works: z.boolean(), start: z.string(), end: z.string() })),
          meal: z.object({
            enabled: z.boolean(),
            from: z.string(),
            to: z.string(),
            minutes: z.string(),
            computable: z.boolean(),
            punchRequired: z.boolean(),
          }),
        })
        .superRefine((values, context) => {
          if (!values.days.some((day) => day.works)) {
            context.addIssue({
              code: 'custom',
              path: ['days', 0, 'works'],
              message: t(($) => $.page.schedules.form.week.noneError),
            });
          }

          values.days.forEach((day, index) => {
            const code = DAYS[index];
            if (code !== undefined && day.works && !(TIME.test(day.start) && TIME.test(day.end))) {
              context.addIssue({
                code: 'custom',
                path: ['days', index, 'start'],
                message: t(($) => $.page.schedules.form.week.timeError, { day: dayLabel(code) }),
              });
            }
          });
          if (!values.meal.enabled) {
            return;
          }

          if (!(TIME.test(values.meal.from) && TIME.test(values.meal.to))) {
            context.addIssue({
              code: 'custom',
              path: ['meal', 'from'],
              message: t(($) => $.page.schedules.form.meal.windowError),
            });
          }

          const minutes = Number(values.meal.minutes);
          if (!/^\d+$/.test(values.meal.minutes.trim()) || minutes < 1 || minutes > 480) {
            context.addIssue({
              code: 'custom',
              path: ['meal', 'minutes'],
              message: t(($) => $.page.schedules.form.meal.minutesError),
            });
          }
        }),
    // dayLabel only reads t.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues,
  });
  const days = useWatch({ control: form.control, name: 'days' });
  const mealEnabled = useWatch({ control: form.control, name: 'meal.enabled' });

  // A warning is about what was sent: it is shown only while the form still holds what was sent, so "save with these warnings" never saves something
  // the person has not read.
  const current = JSON.stringify(useWatch({ control: form.control }));
  const warnings = warned !== null && warned.values === current ? warned.messages : null;

  const keyFor = useIdempotencyKey();
  const create = useMutation<WorkScheduleView, ApiProblem, WorkScheduleDraft>({
    mutationFn: (draft) => workSchedulesCreate(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (schedule) => {
      await queryClient.invalidateQueries({ queryKey: getWorkSchedulesListQueryKey() });
      const state: CreatedState = { created: { id: schedule.id, code: schedule.code } };
      await navigate('/configuracion/horarios', { state });
    },
    onError: (error) => {
      if (error.code === 'DuplicateWorkScheduleCode') {
        form.setError(
          'code',
          { message: t(($) => $.page.schedules.form.codeTaken) },
          { shouldFocus: true },
        );
        return;
      }

      const placed = placeErrors(
        error.status === 400 ? (error.problem.errors ?? {}) : {},
        dayLabel,
      );
      if (placed.size === 0) {
        setFailure(error);
        return;
      }

      const messages = placed.get('warnings');
      setWarned(
        messages !== undefined && sent.current !== null
          ? { messages, values: sent.current.values }
          : null,
      );
      setServer({ week: placed.get('week') ?? [], meal: placed.get('meal') ?? [] });
      (['code', 'name', 'validFrom'] as const).forEach((field, index) => {
        const messages = placed.get(field);
        if (messages !== undefined) {
          form.setError(field, { message: messages.join(' ') }, { shouldFocus: index === 0 });
        }
      });
    },
  });

  const send = (draft: WorkScheduleDraft) => {
    setFailure(null);
    setServer({ week: [], meal: [] });
    sent.current = { draft, values: JSON.stringify(form.getValues()) };
    create.mutate(draft);
  };

  const errors = form.formState.errors;
  const dayErrors = DAYS.flatMap((day, index) => {
    const message = errors.days?.[index]?.start?.message;
    return message ? [{ id: dayIds(day).start, message }] : [];
  });
  const noneError = errors.days?.[0]?.works?.message;
  const weekMessages = [
    ...(noneError ? [noneError] : []),
    ...dayErrors.map((error) => error.message),
    ...server.week,
  ];
  const summary =
    form.formState.submitCount > 0
      ? [
          ...(['code', 'name', 'validFrom'] as const).flatMap((field) => {
            const message = errors[field]?.message;
            return message ? [{ id: ids[field], message }] : [];
          }),
          ...(noneError ? [{ id: dayIds('Mon').works, message: noneError }] : []),
          ...dayErrors,
          // The summary keys its entries by the control they point to: the messages of the API on the grid or the meal go as one entry each.
          ...(server.week.length > 0 ? [{ id: ids.week, message: server.week.join(' ') }] : []),
          ...(errors.meal?.from?.message
            ? [{ id: ids.mealFrom, message: errors.meal.from.message }]
            : []),
          ...(errors.meal?.minutes?.message
            ? [{ id: ids.mealMinutes, message: errors.meal.minutes.message }]
            : []),
          ...(server.meal.length > 0
            ? [{ id: ids.mealEnabled, message: server.meal.join(' ') }]
            : []),
        ]
      : [];

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.schedules.form.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.schedules.form.intro)}</p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            send({
              code: values.code,
              name: values.name,
              kind: kindOf(values.days),
              validFrom: values.validFrom,
              definition: definitionOf(values.days, {
                ...values.meal,
                minutes: Number(values.meal.minutes),
              }),
            });
          })(event)
        }
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            description={t(($) => $.page.schedules.form.codeHelp)}
            error={errors.code?.message}
            id={ids.code}
            label={t(($) => $.page.schedules.form.code)}
            required
          >
            {(control) => (
              <input
                autoComplete="off"
                className={controlClasses}
                spellCheck={false}
                {...control}
                {...form.register('code')}
              />
            )}
          </FormField>
          <FormField
            error={errors.name?.message}
            id={ids.name}
            label={t(($) => $.page.schedules.form.name)}
            required
          >
            {(control) => (
              <input className={controlClasses} {...control} {...form.register('name')} />
            )}
          </FormField>
          <FormField
            description={t(($) => $.page.schedules.form.validFromHelp)}
            error={errors.validFrom?.message}
            id={ids.validFrom}
            label={t(($) => $.page.schedules.form.validFrom)}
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
        </div>

        <fieldset className="flex flex-col gap-2">
          <legend className="mb-2 text-label font-medium">
            {t(($) => $.page.schedules.form.week.title)}
          </legend>
          <div className="overflow-x-auto" id={ids.week} tabIndex={-1}>
            <table className="w-full border-collapse text-left">
              <caption className="sr-only">{t(($) => $.page.schedules.form.week.caption)}</caption>
              <thead>
                <tr className="border-b border-border">
                  <th className="py-2 pr-4 font-medium" scope="col">
                    {t(($) => $.page.schedules.form.week.day)}
                  </th>
                  <th className="py-2 pr-4 font-medium" scope="col">
                    {t(($) => $.page.schedules.form.week.works)}
                  </th>
                  <th className="py-2 pr-4 font-medium" scope="col">
                    {t(($) => $.page.schedules.form.week.start)}
                  </th>
                  <th className="py-2 font-medium" scope="col">
                    {t(($) => $.page.schedules.form.week.end)}
                  </th>
                </tr>
              </thead>
              <tbody>
                {DAYS.map((day, index) => {
                  const label = dayLabel(day);
                  const invalid = errors.days?.[index]?.start !== undefined;
                  return (
                    <tr className="border-b border-border" key={day}>
                      <th className="py-2 pr-4 font-normal" scope="row">
                        {label}
                      </th>
                      <td className="py-2 pr-4">
                        <input
                          aria-describedby={
                            weekMessages.length > 0 ? `${ids.week}-error` : undefined
                          }
                          aria-label={t(($) => $.page.schedules.form.week.worksLabel, {
                            day: label,
                          })}
                          className="size-5"
                          id={dayIds(day).works}
                          type="checkbox"
                          {...form.register(dayField(index, 'works'))}
                        />
                      </td>
                      <td className="py-2 pr-4">
                        <input
                          aria-describedby={invalid ? `${ids.week}-error` : undefined}
                          aria-invalid={invalid}
                          aria-label={t(($) => $.page.schedules.form.week.startLabel, {
                            day: label,
                          })}
                          className={controlClasses}
                          id={dayIds(day).start}
                          type="time"
                          {...form.register(dayField(index, 'start'))}
                        />
                      </td>
                      <td className="py-2">
                        <input
                          aria-describedby={invalid ? `${ids.week}-error` : undefined}
                          aria-invalid={invalid}
                          aria-label={t(($) => $.page.schedules.form.week.endLabel, { day: label })}
                          className={controlClasses}
                          id={dayIds(day).end}
                          type="time"
                          {...form.register(dayField(index, 'end'))}
                        />
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          <p aria-live="polite" className="text-muted-foreground">
            {kindOf(days) === 'Fixed'
              ? t(($) => $.page.schedules.form.week.kindFixed)
              : t(($) => $.page.schedules.form.week.kindWeekly)}
          </p>
          <Messages id={`${ids.week}-error`} messages={weekMessages} />
        </fieldset>

        <fieldset className="flex flex-col gap-4">
          <legend className="mb-2 text-label font-medium">
            {t(($) => $.page.schedules.form.meal.legend)}
          </legend>
          <label className="flex items-center gap-2" htmlFor={ids.mealEnabled}>
            <input
              aria-describedby={server.meal.length > 0 ? `${ids.mealEnabled}-error` : undefined}
              className="size-5"
              id={ids.mealEnabled}
              type="checkbox"
              {...form.register('meal.enabled')}
            />
            {t(($) => $.page.schedules.form.meal.enabled)}
          </label>
          {mealEnabled && (
            <>
              <p className="text-note text-muted-foreground">
                {t(($) => $.page.schedules.form.meal.help)}
              </p>
              <div className="grid gap-4 sm:grid-cols-3">
                <FormField
                  error={errors.meal?.from?.message}
                  id={ids.mealFrom}
                  label={t(($) => $.page.schedules.form.meal.from)}
                  required
                >
                  {(control) => (
                    <input
                      className={controlClasses}
                      type="time"
                      {...control}
                      {...form.register('meal.from')}
                    />
                  )}
                </FormField>
                <FormField id={ids.mealTo} label={t(($) => $.page.schedules.form.meal.to)} required>
                  {(control) => (
                    <input
                      aria-invalid={errors.meal?.from !== undefined}
                      className={controlClasses}
                      id={control.id}
                      type="time"
                      {...form.register('meal.to')}
                    />
                  )}
                </FormField>
                <FormField
                  error={errors.meal?.minutes?.message}
                  id={ids.mealMinutes}
                  label={t(($) => $.page.schedules.form.meal.minutes)}
                  required
                >
                  {(control) => (
                    <input
                      className={controlClasses}
                      inputMode="numeric"
                      {...control}
                      {...form.register('meal.minutes')}
                    />
                  )}
                </FormField>
              </div>
              <label className="flex items-center gap-2" htmlFor={ids.mealComputable}>
                <input
                  className="size-5"
                  id={ids.mealComputable}
                  type="checkbox"
                  {...form.register('meal.computable')}
                />
                {t(($) => $.page.schedules.form.meal.computable)}
              </label>
              <label className="flex items-center gap-2" htmlFor={ids.mealPunch}>
                <input
                  className="size-5"
                  id={ids.mealPunch}
                  type="checkbox"
                  {...form.register('meal.punchRequired')}
                />
                {t(($) => $.page.schedules.form.meal.punchRequired)}
              </label>
            </>
          )}
          <Messages id={`${ids.mealEnabled}-error`} messages={server.meal} />
        </fieldset>

        {warnings !== null && (
          <div
            className="flex flex-col gap-3 rounded-card border border-status-review bg-status-review-background p-4"
            role="alert"
          >
            <p className="flex items-center gap-2 font-semibold">
              <TriangleAlert aria-hidden="true" className="size-5" />
              {t(($) => $.page.schedules.form.warnings.title)}
            </p>
            <ul className="list-disc pl-6">
              {warnings.map((warning) => (
                <li key={warning}>{warning}</li>
              ))}
            </ul>
            <p>{t(($) => $.page.schedules.form.warnings.body)}</p>
            <div>
              <Button
                aria-busy={create.isPending}
                disabled={create.isPending}
                onClick={() => {
                  if (sent.current !== null) {
                    send({ ...sent.current.draft, acceptWarnings: true });
                  }
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.schedules.form.warnings.accept)}
              </Button>
            </div>
          </div>
        )}

        <div className="flex flex-wrap gap-2">
          <Button aria-busy={create.isPending} disabled={create.isPending} type="submit">
            {t(($) => $.page.schedules.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to="/configuracion/horarios">{t(($) => $.page.schedules.form.cancel)}</Link>
          </Button>
        </div>
        {failure &&
          (failure.status === 403 ? (
            // 07: only a scope over the whole tenant creates a template, and the session does not say the scope of a permission (07 §3).
            <ErrorState
              body={t(($) => $.page.schedules.form.forbidden.body)}
              supportCode={failure.supportCode}
              title={t(($) => $.page.schedules.form.forbidden.title)}
            />
          ) : (
            <ErrorState supportCode={failure.supportCode} />
          ))}
      </form>
    </section>
  );
}

/** A list of errors of a group of fields (the grid, the meal), with the id the controls point to. */
export function Messages({ id, messages }: { id?: string; messages: string[] }) {
  if (messages.length === 0) {
    return null;
  }

  return (
    <ul className="flex flex-col gap-1 text-label text-status-danger" id={id}>
      {messages.map((message) => (
        <li className="flex items-center gap-1" key={message}>
          <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
          {message}
        </li>
      ))}
    </ul>
  );
}
