import { Button, FormField, controlClasses } from '@jornada/ui-web';
import { CircleAlert } from 'lucide-react';
import { useRef, type ReactNode } from 'react';
import { useFieldArray, useWatch, type UseFormReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import {
  BREAK_TYPES,
  DAYS,
  MAX_BREAKS,
  MAX_SEGMENTS,
  type BreakOwner,
  type BreakRow,
  type DayCode,
  type DayRow,
  type ScheduleValues,
  type SegmentRow,
} from './definition';

type Form = UseFormReturn<ScheduleValues>;

/** The ids of the controls and groups of the form, which the summary of errors links to. */
export const ids = {
  code: 'horario-clave',
  name: 'horario-nombre',
  validFrom: 'horario-desde',
  kind: 'horario-tipo',
  week: 'horario-dias',
  breaks: 'horario-pausas',
  sameBreaks: 'horario-mismas-pausas',
  bandStart: 'horario-banda-inicio',
  bandEnd: 'horario-banda-fin',
  core: 'horario-nucleo',
  coreStart: 'horario-nucleo-inicio',
  coreEnd: 'horario-nucleo-fin',
  target: 'horario-objetivo',
  hours: 'horario-objetivo-horas',
  minutes: 'horario-objetivo-minutos',
  flexDays: 'horario-flex-dias',
} as const;

/** The ids of the choices of the kind. */
export const modeIds = {
  days: 'horario-tipo-dias',
  Flexible: 'horario-tipo-flexible',
  Unscheduled: 'horario-tipo-sin-horario',
} as const;

/** The ids of the hours of a segment of a day: those of the first one are those of the grid of BLK-F1-004 (`horario-Mon-inicio`). */
export const segmentIds = (day: DayCode, index: number) =>
  index === 0
    ? { start: `horario-${day}-inicio`, end: `horario-${day}-fin` }
    : {
        start: `horario-${day}-inicio-${String(index + 1)}`,
        end: `horario-${day}-fin-${String(index + 1)}`,
      };

/** The ids of the controls of a break, of every day (`day` null) or of one day. */
export const breakIds = (day: DayCode | null, index: number) => {
  const prefix =
    day === null
      ? `horario-pausa-${String(index + 1)}`
      : `horario-${day}-pausa-${String(index + 1)}`;
  return {
    legend: `${prefix}-titulo`,
    type: `${prefix}-tipo`,
    from: `${prefix}-desde`,
    to: `${prefix}-hasta`,
    minutes: `${prefix}-minutos`,
    computable: `${prefix}-computa`,
    punchRequired: `${prefix}-registro`,
  };
};

/** The id of the choice of a day of a flexible template. */
export const flexDayId = (day: DayCode) => `horario-flex-${day}`;

/** A new break: a meal to write. */
export const newBreak = (): BreakRow => ({
  type: 'Meal',
  from: '',
  to: '',
  minutes: '',
  computable: false,
  punchRequired: false,
});

/**
 * The message of a control of a row of a list once it is due, when the control has lost the focus or the form has been sent (09 §2.5, "validación al
 * salir del campo y al enviar"). Adding or removing a row makes react-hook-form check the whole form, the rows nobody has filled yet among them.
 */
export function dueMessage(
  message: string | undefined,
  touched: boolean,
  submitCount: number,
): string | undefined {
  return submitCount > 0 || touched ? message : undefined;
}

/** The path of a field of a break, of every day (`owner` null) or of the day of that index. */
export function breakPath<F extends keyof BreakRow>(owner: BreakOwner, index: number, field: F) {
  return owner === null
    ? (`breaks.${String(index)}.${field}` as `breaks.${number}.${F}`)
    : (`days.${String(owner)}.breaks.${String(index)}.${field}` as `days.${number}.breaks.${number}.${F}`);
}

/** The path of a field of the day of that index. */
export const dayPath = <F extends keyof DayRow>(day: number, field: F) =>
  `days.${String(day)}.${field}` as `days.${number}.${F}`;

/** The path of the start or the end of a segment of the day of that index. */
export const segmentPath = <F extends keyof SegmentRow>(day: number, segment: number, field: F) =>
  `days.${String(day)}.segments.${String(segment)}.${field}` as `days.${number}.segments.${number}.${F}`;

function useDayWords() {
  const { t } = useTranslation();
  return {
    label: (day: DayCode) => t(($) => $.page.schedules.days[day]),
    name: (day: DayCode) => t(($) => $.page.schedules.dayNames[day]),
  };
}

/**
 * The grid of UX-095 (09: "la cuadrícula de horario es una tabla de campos de hora con etiquetas «Lunes, inicio»"): each day, whether it is worked, its
 * segments in order (a split shift has more than one; RF-TUR-002) and whether it is a continuous workday (art. 63). A shortcut copies the first day
 * worked to the others, so the common week is written once.
 */
export function WeekGrid({
  form,
  kindHint,
  describedBy,
  children,
}: {
  form: Form;
  kindHint: string;
  /** The id of the messages of the whole grid (a day worked at least), which describe whether each day is worked, when it has some. */
  describedBy: string | undefined;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const words = useDayWords();
  const days = useWatch({ control: form.control, name: 'days' });
  const worked = DAYS.filter((_, index) => days[index]?.works === true);
  const [first] = worked;
  const copy = () => {
    const values = form.getValues();
    const from = values.days.findIndex((row) => row.works);
    const source = values.days[from];
    if (source === undefined) {
      return;
    }

    values.days.forEach((row, index) => {
      if (index === from || !row.works) {
        return;
      }

      form.setValue(
        dayPath(index, 'segments'),
        source.segments.map((segment) => ({ ...segment })),
        { shouldDirty: true },
      );
      form.setValue(dayPath(index, 'continuous'), source.continuous, { shouldDirty: true });
      if (!values.sameBreaks) {
        form.setValue(
          dayPath(index, 'breaks'),
          source.breaks.map((row) => ({ ...row })),
          { shouldDirty: true },
        );
      }
    });
    if (form.formState.submitCount > 0) {
      void form.trigger('days');
    }
  };

  return (
    <fieldset aria-describedby={`${ids.week}-help`} className="flex flex-col gap-2">
      <legend className="mb-2 text-label font-medium">
        {t(($) => $.page.schedules.form.week.title)}
      </legend>
      <p className="text-note text-muted-foreground" id={`${ids.week}-help`}>
        {t(($) => $.page.schedules.form.week.help)}
      </p>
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
                {t(($) => $.page.schedules.form.week.segments)}
              </th>
              <th className="py-2 font-medium" scope="col">
                {t(($) => $.page.schedules.form.week.continuous)}
              </th>
            </tr>
          </thead>
          <tbody>
            {DAYS.map((day, index) => (
              <DayRowView day={day} describedBy={describedBy} form={form} index={index} key={day} />
            ))}
          </tbody>
        </table>
      </div>
      <p className="text-note text-muted-foreground">
        {t(($) => $.page.schedules.form.week.continuousHelp)}
      </p>
      <div>
        <Button disabled={worked.length < 2} onClick={copy} type="button" variant="outline">
          {t(($) => $.page.schedules.form.week.copy, { day: words.name(first ?? 'Mon') })}
        </Button>
      </div>
      <p aria-live="polite" className="text-muted-foreground">
        {kindHint}
      </p>
      {children}
    </fieldset>
  );
}

/** A row of the grid: the day, whether it is worked, its segments with the way to add and remove them, and whether it is continuous. */
function DayRowView({
  form,
  day,
  index,
  describedBy,
}: {
  form: Form;
  day: DayCode;
  index: number;
  describedBy: string | undefined;
}) {
  const { t } = useTranslation();
  const words = useDayWords();
  const label = words.label(day);
  const rows = useFieldArray({ control: form.control, name: dayPath(index, 'segments') });
  const add = useRef<HTMLButtonElement>(null);
  const { errors, touchedFields, submitCount } = form.formState;
  return (
    <tr className="border-b border-border align-top">
      <th className="py-2 pr-4 font-normal" scope="row">
        {label}
      </th>
      <td className="py-2 pr-4">
        <input
          aria-describedby={describedBy}
          aria-label={t(($) => $.page.schedules.form.week.worksLabel, { day: label })}
          className="size-5"
          id={`horario-${day}-trabaja`}
          type="checkbox"
          {...form.register(dayPath(index, 'works'))}
        />
      </td>
      <td className="py-2 pr-4">
        <ul className="flex flex-col gap-2">
          {rows.fields.map((field, segment) => {
            const number = segment + 1;
            const segmentId = segmentIds(day, segment);
            const touched = touchedFields.days?.[index]?.segments?.[segment];
            const message = dueMessage(
              errors.days?.[index]?.segments?.[segment]?.start?.message,
              touched?.start === true || touched?.end === true,
              submitCount,
            );
            const errorId = `${segmentId.start}-error`;
            const described = message === undefined ? undefined : errorId;
            return (
              <li className="flex flex-col gap-1" key={field.id}>
                <div className="flex flex-wrap items-center gap-2">
                  <input
                    aria-describedby={described}
                    aria-invalid={message !== undefined}
                    aria-label={
                      segment === 0
                        ? t(($) => $.page.schedules.form.week.startLabel, { day: label })
                        : t(($) => $.page.schedules.form.week.segmentStartLabel, {
                            day: label,
                            number,
                          })
                    }
                    className={controlClasses}
                    id={segmentId.start}
                    type="time"
                    {...form.register(segmentPath(index, segment, 'start'))}
                  />
                  <input
                    aria-describedby={described}
                    aria-invalid={message !== undefined}
                    aria-label={
                      segment === 0
                        ? t(($) => $.page.schedules.form.week.endLabel, { day: label })
                        : t(($) => $.page.schedules.form.week.segmentEndLabel, {
                            day: label,
                            number,
                          })
                    }
                    className={controlClasses}
                    id={segmentId.end}
                    type="time"
                    {...form.register(segmentPath(index, segment, 'end'), {
                      deps: segmentPath(index, segment, 'start'),
                    })}
                  />
                  {segment > 0 && (
                    <Button
                      aria-label={t(($) => $.page.schedules.form.week.removeSegmentLabel, {
                        number,
                        day: words.name(day),
                      })}
                      onClick={() => {
                        rows.remove(segment);
                        add.current?.focus();
                      }}
                      type="button"
                      variant="outline"
                    >
                      {t(($) => $.page.schedules.form.week.removeSegment)}
                    </Button>
                  )}
                </div>
                <FieldError id={errorId} message={message} />
              </li>
            );
          })}
        </ul>
        <Button
          aria-label={t(($) => $.page.schedules.form.week.addSegmentLabel, {
            day: words.name(day),
          })}
          className="mt-2"
          disabled={rows.fields.length >= MAX_SEGMENTS}
          onClick={() => {
            rows.append(
              { start: '', end: '' },
              {
                shouldFocus: true,
                focusName: segmentPath(index, rows.fields.length, 'start'),
              },
            );
          }}
          ref={add}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.schedules.form.week.addSegment)}
        </Button>
      </td>
      <td className="py-2">
        <input
          aria-label={t(($) => $.page.schedules.form.week.continuousLabel, { day: label })}
          className="size-5"
          id={`horario-${day}-continua`}
          type="checkbox"
          {...form.register(dayPath(index, 'continuous'))}
        />
      </td>
    </tr>
  );
}

/**
 * The breaks of the template (RF-TUR-006, RN-026), each with its type, its window, how long it lasts, whether it counts as time worked and whether it is
 * punched. A template of days takes the same breaks every day worked unless the person gives each day its own; a flexible one takes the same every day.
 */
export function BreaksFields({
  form,
  flexible,
  children,
}: {
  form: Form;
  flexible: boolean;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const words = useDayWords();
  const sameBreaks = useWatch({ control: form.control, name: 'sameBreaks' });
  const days = useWatch({ control: form.control, name: 'days' });
  const registered = form.register('sameBreaks');
  return (
    <fieldset aria-describedby={`${ids.breaks}-help`} className="flex flex-col gap-4">
      <legend className="mb-2 text-label font-medium" id={ids.breaks}>
        {t(($) => $.page.schedules.form.breaks.legend)}
      </legend>
      <p className="text-note text-muted-foreground" id={`${ids.breaks}-help`}>
        {t(($) => $.page.schedules.form.breaks.help)}
      </p>
      {flexible ? (
        <p className="text-note text-muted-foreground">
          {t(($) => $.page.schedules.form.breaks.flexHelp)}
        </p>
      ) : (
        <div className="flex flex-col gap-1">
          <label className="flex min-h-touch items-center gap-2" htmlFor={ids.sameBreaks}>
            <input
              aria-describedby={`${ids.sameBreaks}-help`}
              className="size-5"
              id={ids.sameBreaks}
              type="checkbox"
              {...registered}
              onChange={(event) => {
                const values = form.getValues();
                if (event.target.checked) {
                  // Every day takes again the breaks of the first day worked.
                  const first = values.days.find((row) => row.works);
                  form.setValue(
                    'breaks',
                    (first?.breaks ?? values.breaks).map((row) => ({ ...row })),
                  );
                  values.days.forEach((_, index) => {
                    form.clearErrors(dayPath(index, 'breaks'));
                  });
                } else {
                  // Each day starts from the breaks of every day.
                  values.days.forEach((_, index) => {
                    form.setValue(
                      dayPath(index, 'breaks'),
                      values.breaks.map((row) => ({ ...row })),
                    );
                  });
                  form.clearErrors('breaks');
                }

                void registered.onChange(event);
              }}
            />
            {t(($) => $.page.schedules.form.breaks.same)}
          </label>
          <p className="text-note text-muted-foreground" id={`${ids.sameBreaks}-help`}>
            {t(($) => $.page.schedules.form.breaks.sameHelp)}
          </p>
        </div>
      )}
      {flexible || sameBreaks ? (
        <BreakList day={null} form={form} owner={null} />
      ) : (
        DAYS.map((day, index) =>
          days[index]?.works === true ? (
            <fieldset className="flex flex-col gap-3" key={day}>
              <legend className="mb-2 font-medium">
                {t(($) => $.page.schedules.form.breaks.dayLegend, { day: words.name(day) })}
              </legend>
              <BreakList day={day} form={form} owner={index} />
            </fieldset>
          ) : null,
        )
      )}
      {children}
    </fieldset>
  );
}

/** A list of breaks, of every day (`owner` null) or of one day, with the way to add one (up to the most a day takes) and to remove each. */
function BreakList({ form, owner, day }: { form: Form; owner: BreakOwner; day: DayCode | null }) {
  const { t } = useTranslation();
  const words = useDayWords();
  const name = owner === null ? 'breaks' : dayPath(owner, 'breaks');
  const rows = useFieldArray({ control: form.control, name });
  const add = useRef<HTMLButtonElement>(null);
  return (
    <div className="flex flex-col gap-3">
      {rows.fields.length === 0 && (
        <p className="text-muted-foreground">{t(($) => $.page.schedules.form.breaks.none)}</p>
      )}
      {rows.fields.map((field, index) => (
        <BreakEditor
          day={day}
          form={form}
          index={index}
          key={field.id}
          onRemove={() => {
            rows.remove(index);
            add.current?.focus();
          }}
          owner={owner}
        />
      ))}
      <div>
        <Button
          aria-label={
            day === null
              ? undefined
              : t(($) => $.page.schedules.form.breaks.addLabel, { day: words.name(day) })
          }
          disabled={rows.fields.length >= MAX_BREAKS}
          onClick={() => {
            rows.append(newBreak(), {
              shouldFocus: true,
              focusName: breakPath(owner, rows.fields.length, 'type'),
            });
          }}
          ref={add}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.schedules.form.breaks.add)}
        </Button>
      </div>
    </div>
  );
}

/** A break: its type, its window, its minutes, whether it counts as time worked and whether it is punched, each with its message. */
function BreakEditor({
  form,
  owner,
  day,
  index,
  onRemove,
}: {
  form: Form;
  owner: BreakOwner;
  day: DayCode | null;
  index: number;
  onRemove: () => void;
}) {
  const { t } = useTranslation();
  const words = useDayWords();
  const number = index + 1;
  const controlIds = breakIds(day, index);
  const { errors, touchedFields, submitCount } = form.formState;
  const error = owner === null ? errors.breaks?.[index] : errors.days?.[owner]?.breaks?.[index];
  const touched =
    owner === null ? touchedFields.breaks?.[index] : touchedFields.days?.[owner]?.breaks?.[index];
  const windowMessage = dueMessage(
    error?.from?.message,
    touched?.from === true || touched?.to === true,
    submitCount,
  );
  const minutesMessage = dueMessage(
    error?.minutes?.message,
    touched?.minutes === true,
    submitCount,
  );
  const computableMessage = dueMessage(
    error?.computable?.message,
    touched?.computable === true,
    submitCount,
  );
  const typeMessage = dueMessage(error?.type?.message, touched?.type === true, submitCount);
  const type = form.register(breakPath(owner, index, 'type'));
  const computableError = `${controlIds.computable}-error`;
  return (
    <fieldset
      className="flex flex-col gap-3 rounded-card border border-border p-4"
      id={controlIds.legend}
      tabIndex={-1}
    >
      <legend className="px-1 font-medium">
        {t(($) => $.page.schedules.form.breaks.item, { number })}
      </legend>
      <div className="grid gap-4 sm:grid-cols-2">
        <FormField
          error={typeMessage}
          id={controlIds.type}
          label={t(($) => $.page.schedules.form.breaks.type)}
          required
        >
          {(control) => (
            <select
              className={controlClasses}
              {...control}
              {...type}
              onChange={(event) => {
                // A break for nursing always counts as time worked (art. 170 fr. IV).
                if (event.target.value === 'Lactation') {
                  form.setValue(breakPath(owner, index, 'computable'), true);
                }

                void type.onChange(event);
              }}
            >
              {BREAK_TYPES.map((breakType) => (
                <option key={breakType} value={breakType}>
                  {t(($) => $.page.schedules.breakTypes[breakType])}
                </option>
              ))}
            </select>
          )}
        </FormField>
        <FormField
          error={minutesMessage}
          id={controlIds.minutes}
          label={t(($) => $.page.schedules.form.breaks.minutes)}
          required
        >
          {(control) => (
            <input
              autoComplete="off"
              className={controlClasses}
              inputMode="numeric"
              {...control}
              {...form.register(breakPath(owner, index, 'minutes'))}
            />
          )}
        </FormField>
        <FormField
          error={windowMessage}
          id={controlIds.from}
          label={t(($) => $.page.schedules.form.breaks.from)}
          required
        >
          {(control) => (
            <input
              className={controlClasses}
              type="time"
              {...control}
              {...form.register(breakPath(owner, index, 'from'), {
                deps: breakPath(owner, index, 'minutes'),
              })}
            />
          )}
        </FormField>
        <FormField id={controlIds.to} label={t(($) => $.page.schedules.form.breaks.to)} required>
          {(control) => (
            <input
              aria-describedby={
                windowMessage === undefined ? undefined : `${controlIds.from}-error`
              }
              aria-invalid={windowMessage !== undefined}
              className={controlClasses}
              id={control.id}
              type="time"
              {...form.register(breakPath(owner, index, 'to'), {
                deps: [breakPath(owner, index, 'from'), breakPath(owner, index, 'minutes')],
              })}
            />
          )}
        </FormField>
      </div>
      <div className="flex flex-col gap-1">
        <label className="flex min-h-touch items-center gap-2" htmlFor={controlIds.computable}>
          <input
            aria-describedby={computableMessage === undefined ? undefined : computableError}
            aria-invalid={computableMessage !== undefined}
            className="size-5"
            id={controlIds.computable}
            type="checkbox"
            {...form.register(breakPath(owner, index, 'computable'))}
          />
          {t(($) => $.page.schedules.form.breaks.computable)}
        </label>
        <FieldError id={computableError} message={computableMessage} />
      </div>
      <label className="flex min-h-touch items-center gap-2" htmlFor={controlIds.punchRequired}>
        <input
          className="size-5"
          id={controlIds.punchRequired}
          type="checkbox"
          {...form.register(breakPath(owner, index, 'punchRequired'))}
        />
        {t(($) => $.page.schedules.form.breaks.punchRequired)}
      </label>
      <div>
        <Button
          aria-label={
            day === null
              ? t(($) => $.page.schedules.form.breaks.removeLabel, { number })
              : t(($) => $.page.schedules.form.breaks.removeDayLabel, {
                  number,
                  day: words.name(day),
                })
          }
          onClick={onRemove}
          type="button"
          variant="outline"
        >
          {t(($) => $.page.schedules.form.breaks.remove)}
        </Button>
      </div>
    </fieldset>
  );
}

/**
 * A flexible template (RN-043, RF-TUR-004; `flex` of 3g): the band of entry, the core hours when it has them, the target of each day worked or of the
 * week, and the days worked, with the names and limits the API reads (`FlexibleScheduleJson`).
 */
export function FlexFields({ form }: { form: Form }) {
  const { t } = useTranslation();
  const words = useDayWords();
  const core = useWatch({ control: form.control, name: 'flex.core' });
  const errors = form.formState.errors.flex;
  const targetError = errors?.hours?.message;
  const daysError = errors?.days?.message;
  return (
    <>
      <fieldset aria-describedby={`${ids.bandStart}-band`} className="flex flex-col gap-4">
        <legend className="mb-2 text-label font-medium">
          {t(($) => $.page.schedules.form.flex.band)}
        </legend>
        <p className="text-note text-muted-foreground" id={`${ids.bandStart}-band`}>
          {t(($) => $.page.schedules.form.flex.bandHelp)}
        </p>
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors?.bandStart?.message}
            id={ids.bandStart}
            label={t(($) => $.page.schedules.form.flex.bandStart)}
            required
          >
            {(control) => (
              <input
                className={controlClasses}
                type="time"
                {...control}
                {...form.register('flex.bandStart', { deps: ['flex.bandEnd', 'flex.coreStart'] })}
              />
            )}
          </FormField>
          <FormField
            error={errors?.bandEnd?.message}
            id={ids.bandEnd}
            label={t(($) => $.page.schedules.form.flex.bandEnd)}
            required
          >
            {(control) => (
              <input
                className={controlClasses}
                type="time"
                {...control}
                {...form.register('flex.bandEnd', { deps: 'flex.coreStart' })}
              />
            )}
          </FormField>
        </div>
        <div className="flex flex-col gap-1">
          <label className="flex min-h-touch items-center gap-2" htmlFor={ids.core}>
            <input
              aria-describedby={`${ids.core}-help`}
              className="size-5"
              id={ids.core}
              type="checkbox"
              {...form.register('flex.core', {
                onChange: () => {
                  form.clearErrors(['flex.coreStart', 'flex.coreEnd']);
                },
              })}
            />
            {t(($) => $.page.schedules.form.flex.core)}
          </label>
          <p className="text-note text-muted-foreground" id={`${ids.core}-help`}>
            {t(($) => $.page.schedules.form.flex.coreHelp)}
          </p>
        </div>
        {core && (
          <div className="grid gap-4 sm:grid-cols-2">
            <FormField
              error={errors?.coreStart?.message}
              id={ids.coreStart}
              label={t(($) => $.page.schedules.form.flex.coreStart)}
              required
            >
              {(control) => (
                <input
                  className={controlClasses}
                  type="time"
                  {...control}
                  {...form.register('flex.coreStart', { deps: 'flex.coreEnd' })}
                />
              )}
            </FormField>
            <FormField
              error={errors?.coreEnd?.message}
              id={ids.coreEnd}
              label={t(($) => $.page.schedules.form.flex.coreEnd)}
              required
            >
              {(control) => (
                <input
                  className={controlClasses}
                  type="time"
                  {...control}
                  {...form.register('flex.coreEnd')}
                />
              )}
            </FormField>
          </div>
        )}
      </fieldset>

      <fieldset className="flex flex-col gap-4" id={ids.target}>
        <legend className="mb-2 text-label font-medium">
          {t(($) => $.page.schedules.form.flex.target)}
        </legend>
        <div className="flex flex-wrap gap-4">
          {(['daily', 'weekly'] as const).map((target) => (
            <label className="flex min-h-touch items-center gap-2" key={target}>
              <input
                className="size-5"
                type="radio"
                value={target}
                {...form.register('flex.target', { deps: 'flex.hours' })}
              />
              {target === 'daily'
                ? t(($) => $.page.schedules.form.flex.daily)
                : t(($) => $.page.schedules.form.flex.weekly)}
            </label>
          ))}
        </div>
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={targetError}
            id={ids.hours}
            label={t(($) => $.page.schedules.form.flex.hours)}
            required
          >
            {(control) => (
              <input
                autoComplete="off"
                className={controlClasses}
                inputMode="numeric"
                {...control}
                {...form.register('flex.hours')}
              />
            )}
          </FormField>
          <FormField id={ids.minutes} label={t(($) => $.page.schedules.form.flex.minutes)}>
            {(control) => (
              <input
                aria-describedby={targetError === undefined ? undefined : `${ids.hours}-error`}
                aria-invalid={targetError !== undefined}
                autoComplete="off"
                className={controlClasses}
                id={control.id}
                inputMode="numeric"
                {...form.register('flex.minutes', { deps: 'flex.hours' })}
              />
            )}
          </FormField>
        </div>
      </fieldset>

      <fieldset className="flex flex-col gap-2">
        <legend className="mb-2 text-label font-medium">
          {t(($) => $.page.schedules.form.flex.days)}
        </legend>
        <div className="flex flex-wrap gap-4">
          {DAYS.map((day) => (
            <label
              className="flex min-h-touch items-center gap-2"
              htmlFor={flexDayId(day)}
              key={day}
            >
              <input
                aria-describedby={daysError === undefined ? undefined : `${ids.flexDays}-error`}
                aria-invalid={daysError !== undefined}
                className="size-5"
                id={flexDayId(day)}
                type="checkbox"
                value={day}
                {...form.register('flex.days')}
              />
              {words.label(day)}
            </label>
          ))}
        </div>
        <FieldError id={`${ids.flexDays}-error`} message={daysError} />
      </fieldset>
    </>
  );
}

/** The message of a control of a row (a segment, a break), tied to it by its id. */
function FieldError({ id, message }: { id: string; message: string | undefined }) {
  if (message === undefined) {
    return null;
  }

  return (
    <p className="flex items-center gap-1 text-label text-status-danger" id={id}>
      <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
      {message}
    </p>
  );
}
