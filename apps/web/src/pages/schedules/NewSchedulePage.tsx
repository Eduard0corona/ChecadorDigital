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
  formatLocalDate,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleAlert, TriangleAlert } from 'lucide-react';
import { useId, useMemo, useRef, useState } from 'react';
import { useForm, useWatch, type FieldErrors, type FieldPath } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { z } from 'zod';
import {
  mayHaveArrived,
  sameKeyConflict,
  useIdempotencyKey,
  withIdempotencyKey,
} from '../../app/idempotency';
import {
  BREAK_TYPES,
  DAYS,
  MAX_BREAKS,
  draftOf,
  issuesOf,
  kindOf,
  placeOfScheduleError,
  windowMinutes,
  type BreakErrorField,
  type BreakOwner,
  type BreakRow,
  type DayCode,
  type FlexErrorField,
  type Issue,
  type Mode,
  type ScheduleValues,
  type Target,
} from './definition';
import { isWorkdayDate } from './override';
import { isDate } from './rotation';
import {
  BreaksFields,
  FlexFields,
  WeekGrid,
  breakIds,
  breakPath,
  flexDayId,
  ids,
  modeIds,
  segmentIds,
  segmentPath,
} from './ScheduleFields';
import type { CreatedState } from './SchedulesPage';
import { dayList } from './summary';
import { startsAfter } from './version';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The code of a template, as the API checks it (`WorkSchedules.Code`): 1 to 32 upper-case letters, digits, - or _, from a letter or a digit. */
const CODE = /^[A-Z0-9][A-Z0-9_-]{0,31}$/;

const MODES = ['days', 'Flexible', 'Unscheduled'] as const satisfies readonly Mode[];

/**
 * The form starts as an office week: Monday to Friday from 09:00 to 18:00, with a meal from 14:00 to 15:00 that does not count as time worked, the same
 * every day. A flexible template starts with its days only: its band and its target are the person's to write.
 */
const defaultValues: ScheduleValues = {
  code: '',
  name: '',
  validFrom: '',
  mode: 'days',
  days: DAYS.map((day) => ({
    works: day !== 'Sat' && day !== 'Sun',
    segments: [{ start: '09:00', end: '18:00' }],
    continuous: false,
    breaks: [],
  })),
  sameBreaks: true,
  breaks: [
    {
      type: 'Meal',
      from: '14:00',
      to: '15:00',
      minutes: '60',
      computable: false,
      punchRequired: false,
    },
  ],
  flex: {
    bandStart: '',
    bandEnd: '',
    core: false,
    coreStart: '',
    coreEnd: '',
    target: 'daily',
    hours: '',
    minutes: '',
    days: ['Mon', 'Tue', 'Wed', 'Thu', 'Fri'],
  },
};

const dayLabel = (t: Translate, day: DayCode) => t(($) => $.page.schedules.days[day]);

const dayAt = (index: number): DayCode => DAYS[index] ?? 'Mon';

/** The break a message is about, in the values of the form. */
const breakAt = (values: ScheduleValues, owner: BreakOwner, index: number): BreakRow | undefined =>
  owner === null ? values.breaks[index] : values.days[owner]?.breaks[index];

/** How long a break lasts, from 1 minute to what its window lasts, with that length when the window can be read. */
function minutesMessage(t: Translate, row: BreakRow | undefined): string {
  const max = row === undefined ? null : windowMinutes(row);
  return max === null
    ? t(($) => $.page.schedules.form.breaks.minutesAnyError)
    : t(($) => $.page.schedules.form.breaks.minutesError, { max });
}

function flexMessage(t: Translate, field: FlexErrorField, target: Target): string {
  switch (field) {
    case 'bandStart':
      return t(($) => $.page.schedules.form.flex.bandStartError);
    case 'bandEnd':
      return t(($) => $.page.schedules.form.flex.bandEndError);
    case 'coreStart':
      return t(($) => $.page.schedules.form.flex.coreStartError);
    case 'coreEnd':
      return t(($) => $.page.schedules.form.flex.coreEndError);
    case 'target':
      return target === 'daily'
        ? t(($) => $.page.schedules.form.flex.dailyError)
        : t(($) => $.page.schedules.form.flex.weeklyError);
    case 'days':
      return t(($) => $.page.schedules.form.flex.daysError);
  }
}

/** The field of a flexible template a message goes on: the target on its hours. */
const flexPath = (field: FlexErrorField) =>
  field === 'target' ? ('flex.hours' as const) : (`flex.${field}` as const);

/** The message of a problem of a break. */
function breakMessage(
  t: Translate,
  issue: Extract<Issue, { kind: 'break' }>,
  values: ScheduleValues,
): string {
  switch (issue.problem) {
    case 'time':
      return t(($) => $.page.schedules.form.breaks.timeError);
    case 'outside':
      return issue.owner === null
        ? t(($) => $.page.schedules.form.breaks.outsideDaysError, {
            days: dayList(t, issue.days ?? []),
          })
        : t(($) => $.page.schedules.form.breaks.outsideError);
    case 'minutes':
      return minutesMessage(t, breakAt(values, issue.owner, issue.index));
    case 'lactation':
      return t(($) => $.page.schedules.form.breaks.lactationError);
  }
}

/** Where a problem the form finds goes (the path of its control) and what it says. */
function issueOf(
  t: Translate,
  issue: Issue,
  values: ScheduleValues,
): { path: (string | number)[]; message: string } {
  switch (issue.kind) {
    case 'noDay':
      return {
        path: ['days', 0, 'works'],
        message: t(($) => $.page.schedules.form.week.noneError),
      };
    case 'segment': {
      const day = dayLabel(t, dayAt(issue.day));
      return {
        path: ['days', issue.day, 'segments', issue.index, 'start'],
        message:
          issue.problem === 'time'
            ? t(($) => $.page.schedules.form.week.timeError, { day })
            : issue.problem === 'same'
              ? t(($) => $.page.schedules.form.week.sameError, { day })
              : t(($) => $.page.schedules.form.week.spanError, { day }),
      };
    }
    case 'break': {
      const path =
        issue.owner === null
          ? ['breaks', issue.index, issue.field]
          : ['days', issue.owner, 'breaks', issue.index, issue.field];
      return { path, message: breakMessage(t, issue, values) };
    }
    case 'flex':
      return {
        path: flexPath(issue.field).split('.'),
        message: flexMessage(t, issue.field, values.flex.target),
      };
    case 'flexBreaks':
      return {
        path: ['breaks', issue.index, 'minutes'],
        message: t(($) => $.page.schedules.form.breaks.flexError),
      };
  }
}

/** A field of a break and the message of an error of the API on it. */
function breakError(
  t: Translate,
  field: BreakErrorField,
  row: BreakRow | undefined,
): { field: 'type' | 'from' | 'minutes' | 'computable'; message: string } {
  switch (field) {
    case 'type':
      return { field: 'type', message: t(($) => $.page.schedules.form.breaks.typeError) };
    case 'other':
      return { field: 'type', message: t(($) => $.page.schedules.form.breaks.otherError) };
    case 'window':
      return { field: 'from', message: t(($) => $.page.schedules.form.breaks.outsideError) };
    case 'windowHour':
      return { field: 'from', message: t(($) => $.page.schedules.form.breaks.timeError) };
    case 'minutes':
      return { field: 'minutes', message: minutesMessage(t, row) };
    case 'computable':
      return {
        field: 'computable',
        message: t(($) => $.page.schedules.form.breaks.lactationError),
      };
  }
}

/** The errors of validation of the API on what was sent, each one where the form shows it, in the words of the form (never the text of the API). */
export interface PlacedErrors {
  fields: { name: FieldPath<ScheduleValues>; message: string }[];
  kind: string[];
  week: string[];
  warnings: string[] | null;
  general: boolean;
}

/**
 * Places the errors of a 400 of the API on the form. The form of a new version (`version`, BLK-F2-003 part 3m-4) sends neither the code, the name nor
 * the kind, which do not change: `kind` is a fixed template whose days differ (`ScheduleRules.DefinitionErrors`), said on the grid, and an error of the
 * code, the name or the whole definition has no control there, so it gives the standard error.
 */
export function placeServerErrors(
  t: Translate,
  errors: Record<string, string[]>,
  sentValues: ScheduleValues,
  version = false,
): PlacedErrors {
  const fields = new Map<FieldPath<ScheduleValues>, Set<string>>();
  const placed: PlacedErrors = { fields: [], kind: [], week: [], warnings: null, general: false };
  const put = (name: FieldPath<ScheduleValues>, message: string) => {
    fields.set(name, (fields.get(name) ?? new Set()).add(message));
  };
  // The windows of the breaks of every day that miss the segments of some days, by break: one message with those days.
  const outside = new Map<number, DayCode[]>();
  const days = sentValues.mode === 'days';
  const flexible = sentValues.mode === 'Flexible';
  for (const [path, messages] of Object.entries(errors)) {
    const place = placeOfScheduleError(path);
    switch (place.place) {
      case 'field':
        if (version && place.field !== 'validFrom') {
          placed.general = true;
          break;
        }

        put(
          place.field,
          place.field === 'code'
            ? t(($) => $.page.schedules.form.codeError)
            : place.field === 'name'
              ? t(($) => $.page.schedules.form.nameError)
              : t(($) => $.page.schedules.form.validFromServer),
        );
        break;
      case 'warnings':
        // The warnings of RN-047 (400 `ScheduleWarningsNotAccepted`) say what the template exceeds: they are read as the API says them.
        placed.warnings = [...(placed.warnings ?? []), ...messages];
        break;
      case 'kind':
        if (!version) {
          placed.kind.push(t(($) => $.page.schedules.form.kind.serverError));
        } else if (path === 'kind' && days) {
          placed.week.push(t(($) => $.page.schedules.version.notFixedError));
        } else {
          placed.general = true;
        }
        break;
      case 'week':
        if (days) {
          placed.week.push(t(($) => $.page.schedules.form.week.noneError));
        } else {
          placed.general = true;
        }
        break;
      case 'day': {
        const index = DAYS.indexOf(place.day);
        const day = dayLabel(t, place.day);
        if (!days) {
          placed.general = true;
        } else if (place.problem === 'breaks') {
          placed.week.push(
            t(($) => $.page.schedules.form.week.breaksError, { day, max: MAX_BREAKS }),
          );
        } else if (place.problem === 'overlap') {
          put(
            segmentPath(index, 0, 'start'),
            t(($) => $.page.schedules.form.week.overlapError, { day }),
          );
        } else {
          const last = Math.max((sentValues.days[index]?.segments.length ?? 1) - 1, 0);
          put(
            segmentPath(index, last, 'start'),
            t(($) => $.page.schedules.form.week.spanError, { day }),
          );
        }
        break;
      }
      case 'segment': {
        const day = dayLabel(t, place.day);
        if (days) {
          put(
            segmentPath(DAYS.indexOf(place.day), place.index, 'start'),
            place.part === 'hour'
              ? t(($) => $.page.schedules.form.week.timeError, { day })
              : t(($) => $.page.schedules.form.week.sameError, { day }),
          );
        } else {
          placed.general = true;
        }
        break;
      }
      case 'break': {
        if (place.day === null ? !flexible : !days) {
          placed.general = true;
          break;
        }

        // The breaks of every day are one list in the form: an error of a day goes on that break.
        const owner: BreakOwner =
          place.day === null || sentValues.sameBreaks ? null : DAYS.indexOf(place.day);
        if (place.field === 'window' && place.day !== null && owner === null) {
          outside.set(place.index, [...(outside.get(place.index) ?? []), place.day]);
          break;
        }

        const error = breakError(t, place.field, breakAt(sentValues, owner, place.index));
        put(breakPath(owner, place.index, error.field), error.message);
        break;
      }
      case 'flex':
        if (flexible) {
          put(flexPath(place.field), flexMessage(t, place.field, sentValues.flex.target));
        } else {
          placed.general = true;
        }
        break;
      case 'flexBreaks': {
        if (!flexible) {
          placed.general = true;
          break;
        }

        const first = sentValues.breaks.findIndex((row) => !row.computable);
        put(
          first >= 0 ? breakPath(null, first, 'minutes') : 'flex.hours',
          t(($) => $.page.schedules.form.breaks.flexError),
        );
        break;
      }
      case 'general':
        placed.general = true;
        break;
    }
  }

  for (const [index, missed] of outside) {
    put(
      breakPath(null, index, 'from'),
      t(($) => $.page.schedules.form.breaks.outsideDaysError, { days: dayList(t, missed) }),
    );
  }

  placed.fields = [...fields].map(([name, messages]) => ({
    name,
    message: [...messages].join(' '),
  }));
  return placed;
}

/**
 * What a new version checks besides its definition (BLK-F2-003 part 3m-4): its first day comes after the first day of the last version, as the API
 * requires (409 `EffectiveDateConflict` otherwise), and a fixed template keeps the same segments and breaks every day worked, because a version never
 * changes the kind of its template (`ScheduleRules.DefinitionErrors`).
 */
export interface VersionRules {
  /** The first day of the last version (`YYYY-MM-DD`). */
  after: string;
  /** The number of the last version. */
  number: number;
  /** Whether the template is `Fixed`. */
  fixed: boolean;
}

/**
 * The schema of the form of a template (BLK-F2-003 part 3m-3) or of a new version of one (`version`, part 3m-4): what the API refuses, checked before
 * sending (09 §2.5), each problem on its control. A new version sends neither the code nor the name, so they are not checked.
 */
export function scheduleSchema(t: Translate, version?: VersionRules) {
  const segment = z.object({ start: z.string(), end: z.string() });
  const breakRow = z.object({
    type: z.enum(BREAK_TYPES),
    from: z.string(),
    to: z.string(),
    minutes: z.string(),
    computable: z.boolean(),
    punchRequired: z.boolean(),
  });
  const header =
    version === undefined
      ? {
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
          validFrom: z.string().refine(
            isDate,
            t(($) => $.page.schedules.form.validFromError),
          ),
        }
      : {
          code: z.string(),
          name: z.string(),
          validFrom: z.string().superRefine((value, context) => {
            if (!isWorkdayDate(value)) {
              context.addIssue({
                code: 'custom',
                message: t(($) => $.page.schedules.version.validFromError),
              });
            } else if (!startsAfter(value, version.after)) {
              context.addIssue({
                code: 'custom',
                message: t(($) => $.page.schedules.version.afterError, {
                  date: formatLocalDate(version.after),
                  number: version.number,
                }),
              });
            }
          }),
        };
  return z
    .object({
      ...header,
      mode: z.enum(MODES),
      days: z.array(
        z.object({
          works: z.boolean(),
          segments: z.array(segment),
          continuous: z.boolean(),
          breaks: z.array(breakRow),
        }),
      ),
      sameBreaks: z.boolean(),
      breaks: z.array(breakRow),
      flex: z.object({
        bandStart: z.string(),
        bandEnd: z.string(),
        core: z.boolean(),
        coreStart: z.string(),
        coreEnd: z.string(),
        target: z.enum(['daily', 'weekly']),
        hours: z.string(),
        minutes: z.string(),
        days: z.array(z.enum(DAYS)),
      }),
    })
    .superRefine((values, context) => {
      for (const issue of issuesOf(values)) {
        const { path, message } = issueOf(t, issue, values);
        context.addIssue({ code: 'custom', path, message });
      }

      if (version?.fixed === true && values.mode === 'days' && kindOf(values) !== 'Fixed') {
        context.addIssue({
          code: 'custom',
          path: ['days', 'root'],
          message: t(($) => $.page.schedules.version.notFixedError),
        });
      }
    });
}

/** A message of the summary of errors, with the id of the control it links to. */
export interface SummaryEntry {
  id: string;
  message: string;
}

/**
 * The errors of the controls on the page (09 §2.5, MINOR 4913225266 of #412): those of the kind written only, each one linked to its control. `header`
 * says which fields of the top of the form are on the page, `kind` the messages of the API on the choice of the kind when the page has it, and `week` the
 * messages of the whole grid besides "a day worked at least" (those of the API, and that a fixed template keeps the same days, part 3m-4).
 */
export function errorSummary(
  errors: FieldErrors<ScheduleValues>,
  values: ScheduleValues,
  week: readonly string[],
  header: readonly ('code' | 'name' | 'validFrom')[],
  kind?: SummaryEntry,
): SummaryEntry[] {
  const entries: SummaryEntry[] = [];
  const add = (id: string, message: string | undefined) => {
    if (message !== undefined && message !== '') {
      entries.push({ id, message });
    }
  };
  for (const field of header) {
    add(ids[field], errors[field]?.message);
  }

  if (kind !== undefined) {
    add(kind.id, kind.message);
  }

  const breaksOf = (owner: BreakOwner, day: DayCode | null, count: number) => {
    for (let index = 0; index < count; index += 1) {
      const error = owner === null ? errors.breaks?.[index] : errors.days?.[owner]?.breaks?.[index];
      const controls = breakIds(day, index);
      add(controls.type, error?.type?.message);
      add(controls.from, error?.from?.message);
      add(controls.minutes, error?.minutes?.message);
      add(controls.computable, error?.computable?.message);
    }
  };
  if (values.mode === 'days') {
    add(`horario-Mon-trabaja`, errors.days?.[0]?.works?.message);
    add(ids.week, week.join(' '));
    DAYS.forEach((day, index) => {
      const row = values.days[index];
      if (row?.works !== true) {
        return;
      }

      row.segments.forEach((_, segment) => {
        add(
          segmentIds(day, segment).start,
          errors.days?.[index]?.segments?.[segment]?.start?.message,
        );
      });
    });
    if (values.sameBreaks) {
      breaksOf(null, null, values.breaks.length);
    } else {
      DAYS.forEach((day, index) => {
        const row = values.days[index];
        if (row?.works === true) {
          breaksOf(index, day, row.breaks.length);
        }
      });
    }
  }

  if (values.mode === 'Flexible') {
    add(ids.bandStart, errors.flex?.bandStart?.message);
    add(ids.bandEnd, errors.flex?.bandEnd?.message);
    if (values.flex.core) {
      add(ids.coreStart, errors.flex?.coreStart?.message);
      add(ids.coreEnd, errors.flex?.coreEnd?.message);
    }

    add(ids.hours, errors.flex?.hours?.message);
    add(flexDayId('Mon'), errors.flex?.days?.message);
    breaksOf(null, null, values.breaks.length);
  }

  return entries;
}

/** What was sent: the body, the values of the form when it was sent (its warnings are about them, D14), and those values as they were. */
interface Sent {
  draft: WorkScheduleDraft;
  values: string;
  form: ScheduleValues;
}

/**
 * UX-095 (10 BLK-F1-004, BLK-F2-003 part 3m-3): a new template of any kind the API writes. One of days (09: "la cuadrícula de horario es una tabla de
 * campos de hora con etiquetas «Lunes, inicio»") has the segments of each day worked, more than one for a split shift (RF-TUR-002), and its breaks, the
 * same every day or each day its own (RF-TUR-006); it is fixed when every day is the same and weekly variable when they differ. A flexible one has its
 * band of entry, its core hours and a target of each day or of the week (RF-TUR-004, RN-043). One without a schedule has no days (RF-TUR-013, RN-044).
 * The API computes the type of workday and the hours with the legal parameters in force; when the template goes over what the LFT allows (RN-047) the
 * person reads its warnings and may save it with them, only while the form still holds what was sent (D14).
 */
export function NewSchedulePage() {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const [warned, setWarned] = useState<{ messages: string[]; values: string } | null>(null);
  const [server, setServer] = useState<{ kind: string[]; week: string[] }>({ kind: [], week: [] });
  const sent = useRef<Sent | null>(null);
  const schema = useMemo(() => scheduleSchema(t), [t]);
  const form = useForm<ScheduleValues>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues,
  });

  // A warning is about what was sent: it is shown only while the form still holds what was sent, so "save with these warnings" never saves something
  // the person has not read (D14).
  const current = JSON.stringify(useWatch({ control: form.control }));
  const warnings = warned !== null && warned.values === current ? warned.messages : null;
  const values = form.getValues();
  const mode = values.mode;

  const keyFor = useIdempotencyKey();
  const create = useMutation<WorkScheduleView, ApiProblem, WorkScheduleDraft>({
    mutationFn: (draft) => workSchedulesCreate(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (schedule) => {
      await queryClient.invalidateQueries({ queryKey: getWorkSchedulesListQueryKey() });
      const state: CreatedState = { created: { id: schedule.id, code: schedule.code } };
      await navigate('/configuracion/horarios', { state });
    },
    onError: (error) => {
      const sameKey = sameKeyConflict(error);
      if (sameKey === 'applied') {
        // The API says the template was saved and its answer lost (07 §1.4): the list is read again, where the page sends the person, since it does
        // not know the template to open (part 3m-6).
        void queryClient.invalidateQueries({ queryKey: getWorkSchedulesListQueryKey() });
      }

      // After "guardar con estas advertencias" whose answer may not have arrived, or whose first save is still running, the warnings stay: the person may
      // still be retrying what they accepted, and that retry is the same body with the same key (07 §1.4; review of #428; part 3m-6).
      const retrying = mayHaveArrived(error) || sameKey === 'running';
      if (!(retrying && sent.current?.draft.acceptWarnings === true)) {
        setWarned(null);
      }

      if (error.status === 409 && error.code === 'DuplicateWorkScheduleCode') {
        form.setError(
          'code',
          { message: t(($) => $.page.schedules.form.codeTaken) },
          { shouldFocus: true },
        );
        return;
      }

      const last = sent.current;
      if (error.status !== 400 || last === null) {
        setFailure(error);
        return;
      }

      const placed = placeServerErrors(t, error.problem.errors ?? {}, last.form);
      if (placed.warnings !== null) {
        setWarned({ messages: placed.warnings, values: last.values });
      }

      setServer({ kind: placed.kind, week: placed.week });
      placed.fields.forEach(({ name, message }, index) => {
        form.setError(name, { message }, { shouldFocus: index === 0 });
      });
      if (
        placed.general ||
        (placed.fields.length === 0 &&
          placed.kind.length === 0 &&
          placed.week.length === 0 &&
          placed.warnings === null)
      ) {
        setFailure(error);
      }
    },
  });

  const send = (draft: WorkScheduleDraft) => {
    setFailure(null);
    setServer({ kind: [], week: [] });
    const snapshot = form.getValues();
    sent.current = { draft, values: JSON.stringify(snapshot), form: structuredClone(snapshot) };
    create.mutate(draft);
  };

  const errors = form.formState.errors;
  const noneError = errors.days?.[0]?.works?.message;
  const weekMessages = [...(noneError ? [noneError] : []), ...server.week];
  const summary =
    form.formState.submitCount > 0
      ? errorSummary(errors, values, server.week, ['code', 'name', 'validFrom'], {
          id: modeIds[mode],
          message: server.kind.join(' '),
        })
      : [];

  const modeField = form.register('mode');
  const kindHint =
    kindOf(values) === 'Fixed'
      ? t(($) => $.page.schedules.form.week.kindFixed)
      : t(($) => $.page.schedules.form.week.kindWeekly);
  const kindError = server.kind.length > 0 ? `${ids.kind}-error` : undefined;

  return (
    <section aria-labelledby={headingId} className="flex max-w-4xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.schedules.form.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.schedules.form.intro)}</p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((valid) => {
            // An answer that may not have arrived, or a first save of the same key still running, with the form unchanged since: the same body goes again
            // (its warnings accepted or not), so its key is the same and the API repeats its first answer instead of creating the template twice (07 §1.4;
            // review of #428; part 3m-6).
            const last = sent.current;
            const retry =
              failure !== null &&
              (mayHaveArrived(failure) || sameKeyConflict(failure) === 'running') &&
              last?.values === JSON.stringify(form.getValues());
            send(retry ? last.draft : draftOf(valid));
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

        <fieldset className="flex flex-col gap-2" id={ids.kind}>
          <legend className="mb-2 text-label font-medium">
            {t(($) => $.page.schedules.form.kind.legend)}
          </legend>
          {MODES.map((choice) => {
            const helpId = `${modeIds[choice]}-help`;
            return (
              <div className="flex flex-col gap-1" key={choice}>
                <label className="flex min-h-touch items-center gap-2" htmlFor={modeIds[choice]}>
                  <input
                    aria-describedby={[helpId, kindError].filter(Boolean).join(' ')}
                    className="size-5"
                    id={modeIds[choice]}
                    type="radio"
                    value={choice}
                    {...modeField}
                    onChange={(event) => {
                      // The controls of the other kinds leave the page: so do their errors (09 §2.5).
                      form.clearErrors(['days', 'breaks', 'flex']);
                      setServer({ kind: [], week: [] });
                      void modeField.onChange(event);
                    }}
                  />
                  {choice === 'days'
                    ? t(($) => $.page.schedules.form.kind.days)
                    : choice === 'Flexible'
                      ? t(($) => $.page.schedules.form.kind.flexible)
                      : t(($) => $.page.schedules.form.kind.unscheduled)}
                </label>
                <p className="pl-7 text-note text-muted-foreground" id={helpId}>
                  {choice === 'days'
                    ? t(($) => $.page.schedules.form.kind.daysHelp)
                    : choice === 'Flexible'
                      ? t(($) => $.page.schedules.form.kind.flexibleHelp)
                      : t(($) => $.page.schedules.form.kind.unscheduledHelp)}
                </p>
              </div>
            );
          })}
          <Messages id={kindError} messages={server.kind} />
        </fieldset>

        {mode === 'days' && (
          <WeekGrid
            describedBy={weekMessages.length > 0 ? `${ids.week}-error` : undefined}
            form={form}
            kindHint={kindHint}
          >
            <Messages id={`${ids.week}-error`} messages={weekMessages} />
          </WeekGrid>
        )}
        {mode === 'Flexible' && <FlexFields form={form} />}
        {mode !== 'Unscheduled' && (
          <BreaksFields flexible={mode === 'Flexible'} form={form}>
            {null}
          </BreaksFields>
        )}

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
                  // The warnings are shown only while the form holds what was sent (D14): the same body goes again, accepting them.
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
        {failure && <Failure failure={failure} />}
      </form>
    </section>
  );
}

/**
 * What the API refused, in words where the page knows the reason (07: only a scope over the whole tenant creates a template, and the session does not
 * say the scope of a permission, 07 §3; no answer or a 5xx, which may have saved it, so the same body goes again with the same key, 07 §1.4; the 409
 * `Conflict` of that key, still running or already saved, part 3m-6); otherwise the standard error.
 */
function Failure({ failure }: { failure: ApiProblem }) {
  const { t } = useTranslation();
  if (failure.status === 403) {
    return (
      <ErrorState
        body={t(($) => $.page.schedules.form.forbidden.body)}
        supportCode={failure.supportCode}
        title={t(($) => $.page.schedules.form.forbidden.title)}
      />
    );
  }

  const sameKey = sameKeyConflict(failure);
  if (sameKey === 'applied') {
    return (
      <AppliedNotice
        link={t(($) => $.page.schedules.form.applied.link)}
        text={t(($) => $.page.schedules.form.applied.body)}
        to="/configuracion/horarios"
      />
    );
  }

  const known = mayHaveArrived(failure) ? 'unknown' : sameKey;
  return known === null ? (
    <ErrorState supportCode={failure.supportCode} />
  ) : (
    <ErrorState
      body={t(($) => $.page.schedules.form[known].body)}
      supportCode={failure.supportCode}
      title={t(($) => $.page.schedules.form[known].title)}
    />
  );
}

/**
 * A save that the API says was already done and whose answer was lost (07 §1.4: the 409 `Conflict` of its key without `Retry-After`; part 3m-6): the
 * page does not know what was saved, so it opens nothing and says where to find it, with a link there. It is not an error: it is said in `role="status"`,
 * and the focus stays where it is.
 */
export function AppliedNotice({
  text,
  link,
  to,
  state,
}: {
  text: string;
  link: string;
  to: string;
  /** The state of the navigation of the link (the worker of a list of changes of shift). */
  state?: unknown;
}) {
  return (
    <div
      className="flex flex-wrap items-center justify-between gap-2 rounded-card border border-border p-4"
      role="status"
    >
      <p>{text}</p>
      <Link className="text-primary underline underline-offset-4" state={state} to={to}>
        {link}
      </Link>
    </div>
  );
}

/** A list of errors of a group of fields (the grid, the kind), with the id the controls point to. */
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
