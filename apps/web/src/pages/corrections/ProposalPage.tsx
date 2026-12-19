import {
  correctionsCreate,
  correctionsSimulate,
  getEmployeesGetWorkdayQueryKey,
  serverNow,
  type ApiProblem,
  type CorrectionProposalRequest,
  type CorrectionProposalResult,
  type CorrectionSimulation,
  type WorkdayDetail,
  type WorkdayDetailPunchView,
  type WorkdayPunchValueView,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import {
  Button,
  EmptyState,
  FormErrorSummary,
  FormField,
  controlClasses,
  formatLocalDate,
  localDateOf,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, SearchX } from 'lucide-react';
import { useId, useMemo, useRef, useState } from 'react';
import { useForm, useWatch, type UseFormRegisterReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useParams, useSearchParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useHoldsOverOthers } from '../../app/session';
import { validDate } from '../reports/reports';
import { CORRECTION_REASONS, REASON_MAX, REASON_MIN } from '../reviews/invalidation';
import { isOneOf, typeText as punchTypeText } from '../reviews/punchReviews';
import { LoadingRows } from '../schedules/SchedulesPage';
import { WorkdaysFailure } from '../workdays/MyWorkdayPages';
import {
  changeOf,
  dayText,
  employeeDayPath,
  failureOf,
  typeText,
  useEmployeeWorkday,
  zoneOf,
} from '../workdays/workdays';
import {
  CORRECTIONS_ROOT,
  RESOLVE_PERMISSION,
  VIEW_PERMISSION,
  correctionPath,
  kindText,
  reasonText,
} from './corrections';
import {
  KINDS,
  PUNCH_TYPES,
  correctablePunches,
  datesAround,
  hasOpenCorrection,
  isKind,
  needsOf,
  prefillOf,
  proposalBody,
  simulationOf,
  proposalFailure,
  retriesSame,
  showsCode,
  wallInstant,
  type ProposalFailure,
  type ProposalValues,
} from './proposal';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  kind: 'propuesta-que-cambia',
  punchId: 'propuesta-registro',
  punchType: 'propuesta-tipo',
  date: 'propuesta-dia',
  time: 'propuesta-hora',
  workdayDate: 'propuesta-jornada',
  reasonCode: 'propuesta-motivo',
  reasonText: 'propuesta-texto',
} as const;

type Field = keyof typeof ids;

const FIELDS = Object.keys(ids) as Field[];

/** Where the errors of 07 go (§1.3, by the names of its body). */
const fieldOf: Partial<Record<string, Field>> = {
  kind: 'kind',
  targetPunchId: 'punchId',
  'proposed.punchType': 'punchType',
  'proposed.occurredAt': 'time',
  'proposed.workdayDate': 'workdayDate',
  reasonCode: 'reasonCode',
  reasonText: 'reasonText',
};

const CLOCK = /^([01]\d|2[0-3]):[0-5]\d$/;

/**
 * "Proponer corrección" (09 UX-055, F-10; RF-COR-002, RN-160, RN-161) at `/personas/{employeeId}/jornada/{date}/proponer`, and "Nueva propuesta" of
 * UX-072 with `?reemplaza={correctionId}`: the sheet over the day of the worker as 07 reads it (`GET /employees/{employeeId}/workdays/{date}`). The route
 * asks for the permissions of the proposal over others; the API decides anyway (the scope, the policy that lets a manager propose, a conflict of
 * interest). A day without a calculated workday answers 404, so nothing is proposed on it from here (SUPUESTO, as the day of UX-055).
 */
export function ProposalPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const { employeeId = '', workdayDate = '' } = useParams();
  const replaces = useSearchParams()[0].get('reemplaza');
  const date = validDate(workdayDate);
  const day = useEmployeeWorkday(employeeId, date);
  const notFound = (
    <EmptyState
      body={t(($) => $.page.workdays.employee.notFound.body)}
      icon={SearchX}
      title={t(($) => $.page.workdays.employee.notFound.title)}
    />
  );
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      {date !== null && (
        <div>
          <Link
            className="inline-flex min-h-touch items-center gap-1 text-primary underline underline-offset-4"
            to={employeeDayPath(employeeId, date)}
          >
            <ArrowLeft aria-hidden="true" className="size-4" />
            {t(($) => $.page.corrections.propose.back)}
          </Link>
        </div>
      )}
      <h1 className="text-title font-semibold" id={headingId}>
        {date === null
          ? t(($) => $.page.corrections.propose.title)
          : t(($) => $.page.corrections.propose.titleDay, { day: dayText(t, date) })}
      </h1>
      {date === null ? (
        notFound
      ) : day.isPending ? (
        <LoadingRows />
      ) : day.isError ? (
        failureOf(day.error) === 'notFound' ? (
          notFound
        ) : (
          <WorkdaysFailure error={day.error} onRetry={() => void day.refetch()} />
        )
      ) : (
        <ProposalForm
          day={day.data}
          employeeId={employeeId}
          replaces={replaces}
          workdayDate={date}
        />
      )}
    </section>
  );
}

function ProposalForm({
  day,
  employeeId,
  workdayDate,
  replaces,
}: {
  day: WorkdayDetail;
  employeeId: string;
  workdayDate: string;
  replaces: string | null;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const readsCorrections = useHoldsOverOthers(VIEW_PERMISSION);
  const asHr = useHoldsOverOthers(RESOLVE_PERMISSION);
  const zone = zoneOf(day);
  const punches = correctablePunches(day);
  const prefill = replaces === null ? null : prefillOf(day, replaces, zone);
  const schema = useMemo(
    () =>
      z
        .object({
          kind: z.string(),
          punchId: z.string(),
          punchType: z.string(),
          date: z.string(),
          time: z.string(),
          workdayDate: z.string(),
          reasonCode: z.string(),
          reasonText: z.string(),
        })
        .superRefine((values, context) => {
          const add = (path: Field, message: string) => {
            context.addIssue({ code: 'custom', path: [path], message });
          };
          const message = proposalErrors(t, values, { punches, zone, workdayDate });
          for (const field of FIELDS) {
            const text = message[field];
            if (text !== undefined) {
              add(field, text);
            }
          }
        }),
    [t, punches, zone, workdayDate],
  );
  const form = useForm<ProposalValues>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      kind: '',
      punchId: '',
      punchType: '',
      date: workdayDate,
      time: '',
      workdayDate: '',
      reasonCode: '',
      reasonText: '',
      ...prefill?.values,
    },
  });
  const values = useWatch({ control: form.control }) as ProposalValues;
  const needs = needsOf(values.kind);
  const target = { employeeId, workdayDate, zone };
  const [failure, setFailure] = useState<{
    failure: ProposalFailure;
    supportCode: string | null;
  } | null>(null);
  // What was sent: its result, or `applied` when the API says the proposal was already made and its answer was lost (a 409 `Conflict` without
  // `Retry-After`, 07 §1.4). Either way the form goes: a second press would send the same body with a new key and make a second proposal (review of #457).
  const [sent, setSent] = useState<CorrectionProposalResult | 'applied' | null>(null);
  const sending = useRef(false);
  const keyFor = useIdempotencyKey();
  const readAgain = () => {
    void queryClient.invalidateQueries({ queryKey: [CORRECTIONS_ROOT] });
    void queryClient.invalidateQueries({
      queryKey: getEmployeesGetWorkdayQueryKey(employeeId, workdayDate),
    });
  };

  const create = useMutation<CorrectionProposalResult, ApiProblem, CorrectionProposalRequest>({
    mutationFn: (body) => correctionsCreate(body, withIdempotencyKey(keyFor(body))),
    onMutate: () => {
      setFailure(null);
    },
    onSuccess: (result) => {
      keyFor.reset();
      setSent(result);
      readAgain();
    },
    onError: (error) => {
      const kind = proposalFailure(error);
      if (!retriesSame(kind)) {
        keyFor.reset();
      }

      if (kind === 'applied') {
        setSent('applied');
        readAgain();
        return;
      }

      if (kind === 'invalid') {
        placeErrors(error, form.setError);
      }

      setFailure({ failure: kind, supportCode: showsCode(kind) ? error.supportCode : null });
    },
    onSettled: () => {
      sending.current = false;
    },
  });

  // The simulation of the values as they are now; a result is shown only while the values are still the ones it was asked for.
  const simulate = useMutation<
    { body: string; result: CorrectionSimulation },
    ApiProblem,
    CorrectionProposalRequest
  >({
    mutationFn: async (body) => {
      const change = simulationOf(body);
      return { body: JSON.stringify(change), result: await correctionsSimulate(change) };
    },
  });
  const simulation =
    simulate.data?.body === JSON.stringify(simulationOf(proposalBody(values, target)))
      ? simulate.data.result
      : null;

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? FIELDS.flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];
  const punch = punches.find((each) => each.punchId === values.punchId) ?? null;

  return (
    <div className="flex flex-col gap-6">
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.corrections.propose.intro)}
      </p>
      <p
        aria-label={t(($) => $.page.corrections.propose.resultLabel)}
        className="max-w-prose font-medium"
        role="status"
      >
        {sent === null
          ? ''
          : sent === 'applied'
            ? t(($) => $.page.corrections.propose.failure.applied)
            : sent.responseDueAt === null
              ? t(($) => $.page.corrections.propose.sent)
              : t(($) => $.page.corrections.propose.sentDue, {
                  date: formatDate(sent.responseDueAt, zone),
                  time: formatTime(sent.responseDueAt, zone),
                  zone,
                })}
      </p>
      {sent !== null ? (
        <div className="flex flex-wrap gap-3">
          {readsCorrections && sent !== 'applied' && (
            <Link
              className="inline-flex min-h-touch items-center text-primary underline underline-offset-4"
              to={correctionPath(sent.correctionId)}
            >
              {t(($) => $.page.corrections.propose.open)}
            </Link>
          )}
          <Link
            className="inline-flex min-h-touch items-center text-primary underline underline-offset-4"
            to={employeeDayPath(employeeId, workdayDate)}
          >
            {t(($) => $.page.corrections.propose.back)}
          </Link>
        </div>
      ) : (
        <>
          {replaces !== null && (
            <p className="max-w-prose rounded-card border border-border p-3">
              {prefill === null
                ? t(($) => $.page.corrections.propose.replacingMissing)
                : prefill.values.kind === 'AddPunch'
                  ? t(($) => $.page.corrections.propose.replacingAdd)
                  : prefill.fromWorker
                    ? t(($) => $.page.corrections.propose.replacingWorker)
                    : t(($) => $.page.corrections.propose.replacing)}
            </p>
          )}
          <FormErrorSummary errors={summary} />
          <form
            className="flex flex-col gap-6"
            noValidate
            onSubmit={(event) =>
              void form.handleSubmit((checked) => {
                // One request per press: a second press while the first one runs sends nothing (07 §1.4 would answer it anyway).
                if (sending.current) {
                  return;
                }

                sending.current = true;
                create.mutate(proposalBody(checked, target));
              })(event)
            }
          >
            <KindChoice error={errors.kind?.message} register={form.register('kind')} />
            {needs.punch && (
              <FormField
                description={t(($) => $.page.corrections.propose.punchHelp)}
                error={errors.punchId?.message}
                id={ids.punchId}
                label={t(($) => $.page.corrections.propose.punch)}
                required
              >
                {(control) => (
                  <select className={controlClasses} {...control} {...form.register('punchId')}>
                    <option value="">
                      {t(($) => $.page.corrections.propose.punchPlaceholder)}
                    </option>
                    {punches.map((each) => (
                      <option key={each.punchId} value={each.punchId}>
                        {punchOption(t, each, day, workdayDate)}
                      </option>
                    ))}
                  </select>
                )}
              </FormField>
            )}
            {needs.punch && punches.length === 0 && (
              <p className="max-w-prose">{t(($) => $.page.corrections.propose.noPunches)}</p>
            )}
            {needs.type && (
              <FormField
                error={errors.punchType?.message}
                id={ids.punchType}
                label={t(($) => $.page.corrections.propose.type)}
                required
              >
                {(control) => (
                  <select className={controlClasses} {...control} {...form.register('punchType')}>
                    <option value="">{t(($) => $.page.corrections.propose.typePlaceholder)}</option>
                    {PUNCH_TYPES.map((type) => (
                      <option key={type} value={type}>
                        {punchTypeText(t, type)}
                      </option>
                    ))}
                  </select>
                )}
              </FormField>
            )}
            {needs.time && (
              <div className="grid gap-4 sm:grid-cols-2">
                <FormField
                  description={t(($) => $.page.corrections.propose.dateHelp)}
                  error={errors.date?.message}
                  id={ids.date}
                  label={t(($) => $.page.corrections.propose.date)}
                  required
                >
                  {(control) => (
                    <select className={controlClasses} {...control} {...form.register('date')}>
                      {datesAround(workdayDate).map((each) => (
                        <option key={each} value={each}>
                          {dayText(t, each)}
                        </option>
                      ))}
                    </select>
                  )}
                </FormField>
                <FormField
                  description={t(($) => $.page.corrections.propose.timeHelp)}
                  error={errors.time?.message}
                  id={ids.time}
                  label={t(($) => $.page.corrections.propose.time, { zone })}
                  required
                >
                  {(control) => (
                    <input
                      className={`${controlClasses} tabular-nums`}
                      inputMode="numeric"
                      {...control}
                      {...form.register('time')}
                    />
                  )}
                </FormField>
              </div>
            )}
            {needs.date && (
              <FormField
                error={errors.workdayDate?.message}
                id={ids.workdayDate}
                label={t(($) => $.page.corrections.propose.workdayDate)}
                required
              >
                {(control) => (
                  <select className={controlClasses} {...control} {...form.register('workdayDate')}>
                    <option value="">
                      {t(($) => $.page.corrections.propose.workdayDatePlaceholder)}
                    </option>
                    {datesAround(workdayDate)
                      .filter((each) => each !== workdayDate)
                      .map((each) => (
                        <option key={each} value={each}>
                          {dayText(t, each)}
                        </option>
                      ))}
                  </select>
                )}
              </FormField>
            )}
            <FormField
              error={errors.reasonCode?.message}
              id={ids.reasonCode}
              label={t(($) => $.page.corrections.propose.reasonCode)}
              required
            >
              {(control) => (
                <select className={controlClasses} {...control} {...form.register('reasonCode')}>
                  <option value="">{t(($) => $.page.corrections.propose.reasonPlaceholder)}</option>
                  {CORRECTION_REASONS.map((code) => (
                    <option key={code} value={code}>
                      {reasonText(t, code)}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
            <FormField
              description={t(($) => $.page.corrections.propose.reasonTextHelp)}
              error={errors.reasonText?.message}
              id={ids.reasonText}
              label={t(($) => $.page.corrections.propose.reasonText)}
              required
            >
              {(control) => (
                <textarea
                  className={`${controlClasses} min-h-24`}
                  maxLength={REASON_MAX}
                  {...control}
                  {...form.register('reasonText')}
                />
              )}
            </FormField>
            <p className="max-w-prose text-note text-muted-foreground">
              {t(($) => $.page.corrections.propose.evidence)}
            </p>
            <Preview asHr={asHr} punch={punch} values={values} workdayDate={workdayDate} />
            <div className="flex flex-col gap-3">
              <div>
                <Button
                  aria-busy={simulate.isPending}
                  disabled={simulate.isPending}
                  onClick={() => {
                    void form
                      .trigger(['kind', 'punchId', 'punchType', 'date', 'time', 'workdayDate'])
                      .then((valid) => {
                        if (valid) {
                          simulate.mutate(proposalBody(form.getValues(), target));
                        }
                      });
                  }}
                  type="button"
                  variant="outline"
                >
                  {t(($) => $.page.corrections.propose.simulate)}
                </Button>
              </div>
              <div aria-live="polite">
                {simulation !== null && (
                  <Simulation
                    day={day}
                    simulation={simulation}
                    workdayDate={workdayDate}
                    zone={zone}
                  />
                )}
                {simulate.isError && (
                  <p className="text-status-danger">
                    {t(($) => $.page.corrections.propose.simulation.failed)}
                  </p>
                )}
              </div>
            </div>
            <div className="flex flex-wrap gap-2">
              <Button aria-busy={create.isPending} disabled={create.isPending} type="submit">
                {t(($) => $.page.corrections.propose.submit)}
              </Button>
              <Button asChild variant="outline">
                <Link to={employeeDayPath(employeeId, workdayDate)}>
                  {t(($) => $.page.corrections.propose.cancel)}
                </Link>
              </Button>
            </div>
            {failure !== null && (
              <p className="max-w-prose text-status-danger" role="alert">
                {t(($) => $.page.corrections.propose.failure[failure.failure])}
                {failure.supportCode !== null && (
                  <span className="block text-note tabular-nums">
                    {t(($) => $.state.error.supportCode, { code: failure.supportCode })}
                  </span>
                )}
              </p>
            )}
          </form>
        </>
      )}
    </div>
  );
}

/** The errors of the sheet by field (RN-160): what each kind asks for, a time that exists in the zone and is not ahead, a reason of 10 to 1,000. */
function proposalErrors(
  t: Translate,
  values: ProposalValues,
  day: { punches: readonly WorkdayDetailPunchView[]; zone: string; workdayDate: string },
  now: number = serverNow(),
): Partial<Record<Field, string>> {
  const errors: Partial<Record<Field, string>> = {};
  const needs = needsOf(values.kind);
  const punch = day.punches.find((each) => each.punchId === values.punchId);
  if (!isKind(values.kind)) {
    errors.kind = t(($) => $.page.corrections.propose.kindError);
  }

  if (needs.punch && punch === undefined) {
    errors.punchId = t(($) => $.page.corrections.propose.punchError);
  }

  if (needs.type && !isOneOf(PUNCH_TYPES, values.punchType)) {
    errors.punchType = t(($) => $.page.corrections.propose.typeError);
  } else if (values.kind === 'ChangeType' && punch?.inForce.type === values.punchType) {
    errors.punchType = t(($) => $.page.corrections.propose.sameType);
  }

  if (needs.time) {
    const at = wallInstant(values.date, values.time, day.zone);
    if (!CLOCK.test(values.time)) {
      errors.time = t(($) => $.page.corrections.propose.timeError);
    } else if (at === null) {
      errors.time = t(($) => $.page.corrections.propose.timeSkipped);
    } else if (Date.parse(at) > now) {
      errors.time = t(($) => $.page.corrections.propose.timeFuture);
    } else if (
      values.kind === 'ChangeTime' &&
      punch !== undefined &&
      Date.parse(punch.inForce.occurredAt) === Date.parse(at)
    ) {
      errors.time = t(($) => $.page.corrections.propose.sameTime);
    }
  }

  if (
    needs.date &&
    (values.workdayDate === day.workdayDate ||
      !datesAround(day.workdayDate).includes(values.workdayDate))
  ) {
    errors.workdayDate = t(($) => $.page.corrections.propose.workdayDateError);
  }

  if (!isOneOf(CORRECTION_REASONS, values.reasonCode)) {
    errors.reasonCode = t(($) => $.page.corrections.propose.reasonCodeError);
  }

  const text = values.reasonText.trim();
  if (text.length < REASON_MIN || text.length > REASON_MAX) {
    errors.reasonText = t(($) => $.page.corrections.propose.reasonTextError);
  }

  return errors;
}

/** The errors of a 400 of 07 on their fields (§1.3); the others are said by the failure of the sheet. */
function placeErrors(
  error: ApiProblem,
  setError: (field: Field, error: { message: string }, options: { shouldFocus: boolean }) => void,
): void {
  const placed = Object.entries(error.problem.errors ?? {}).flatMap(([key, messages]) => {
    const field = fieldOf[key];
    return field === undefined ? [] : [{ field, message: messages.join(' ') }];
  });
  placed.forEach(({ field, message }, index) => {
    setError(field, { message }, { shouldFocus: index === 0 });
  });
}

/** What changes, as a group of radios: each kind with what it is for (09 UX-055, "tipo"). */
function KindChoice({
  register,
  error,
}: {
  register: UseFormRegisterReturn;
  error: string | undefined;
}) {
  const { t } = useTranslation();
  const errorId = `${ids.kind}-error`;
  return (
    <fieldset
      aria-describedby={error ? errorId : undefined}
      className="flex flex-col gap-2"
      id={ids.kind}
      tabIndex={-1}
    >
      <legend className="mb-2 text-label font-medium">
        {t(($) => $.page.corrections.propose.kind)}{' '}
        <span className="text-muted-foreground">{t(($) => $.form.required)}</span>
      </legend>
      {KINDS.map((kind) => {
        const id = `${ids.kind}-${kind}`;
        return (
          <div className="flex flex-col gap-1" key={kind}>
            <label className="flex min-h-touch items-center gap-2" htmlFor={id}>
              <input
                aria-describedby={`${id}-help`}
                className="size-5"
                id={id}
                type="radio"
                value={kind}
                {...register}
              />
              {kindText(t, kind)}
            </label>
            <p className="pl-7 text-note text-muted-foreground" id={`${id}-help`}>
              {t(($) => $.page.corrections.propose.kindHelp[kind])}
            </p>
          </div>
        );
      })}
      {error && (
        <p className="text-label text-status-danger" id={errorId}>
          {error}
        </p>
      )}
    </fieldset>
  );
}

/** A time of the day in its zone, with its date when it is not the workday's, and "(estimada)" when the server did not observe it (RN-007, D50). */
function dayTimeText(
  t: Translate,
  value: { occurredAt: string; isEstimated: boolean },
  zone: string,
  workdayDate: string,
): string {
  const date = localDateOf(value.occurredAt, zone);
  const clock = formatTime(value.occurredAt, zone);
  const time =
    date === workdayDate
      ? clock
      : t(($) => $.page.corrections.values.timeOnDate, {
          time: clock,
          date: formatLocalDate(date),
        });
  return value.isEstimated ? t(($) => $.time.estimated, { time }) : time;
}

/** A value of a punch of the day: "Salida 18:00 (estimada)". */
function dayValueText(
  t: Translate,
  value: WorkdayPunchValueView,
  zone: string,
  workdayDate: string,
): string {
  return t(($) => $.page.corrections.values.punch, {
    type: typeText(t, value),
    time: dayTimeText(t, value, zone, workdayDate),
  });
}

/** An option of the punches: its value in force, its folio, and whether a correction of it still waits. */
function punchOption(
  t: Translate,
  punch: WorkdayDetailPunchView,
  day: WorkdayDetail,
  workdayDate: string,
): string {
  const value = dayValueText(t, punch.inForce, punch.referenceTimeZone, workdayDate);
  return hasOpenCorrection(day, punch.punchId)
    ? t(($) => $.page.corrections.propose.punchOpen, { value, folio: punch.folio })
    : t(($) => $.page.corrections.propose.punchOption, { value, folio: punch.folio });
}

/** What the sheet proposes in words; a proposed time is always "(estimada)" (RN-007; D50: the server never observed it). */
function proposedValueText(
  t: Translate,
  values: ProposalValues,
  punch: WorkdayDetailPunchView | null,
  workdayDate: string,
): string {
  const unknown = t(($) => $.page.corrections.values.unknown);
  switch (values.kind) {
    case 'InvalidatePunch':
      return t(($) => $.page.corrections.values.invalidate);
    case 'ReassignWorkdayDate':
      return values.workdayDate === ''
        ? unknown
        : t(($) => $.page.corrections.values.reassign, {
            date: formatLocalDate(values.workdayDate),
          });
    case 'ChangeType':
      return isOneOf(PUNCH_TYPES, values.punchType)
        ? t(($) => $.page.corrections.values.type, { type: punchTypeText(t, values.punchType) })
        : unknown;
    case 'AddPunch':
    case 'ChangeTime': {
      const type = values.kind === 'AddPunch' ? values.punchType : (punch?.inForce.type ?? '');
      if (!CLOCK.test(values.time) || type === '') {
        return unknown;
      }

      const time =
        values.date === workdayDate
          ? values.time
          : t(($) => $.page.corrections.values.timeOnDate, {
              time: values.time,
              date: formatLocalDate(values.date),
            });
      return t(($) => $.page.corrections.values.punch, {
        type: punchTypeText(t, type),
        time: t(($) => $.time.estimated, { time }),
      });
    }
    default:
      return unknown;
  }
}

/**
 * "Así lo verá…" (09 UX-055): the proposal as UX-023 shows it to the worker, with its fixed explanation. SUPUESTO: the title follows the permissions of
 * the session (HR resolves, a manager does not), as 07 records the origin.
 */
function Preview({
  values,
  punch,
  workdayDate,
  asHr,
}: {
  values: ProposalValues;
  punch: WorkdayDetailPunchView | null;
  workdayDate: string;
  asHr: boolean;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const needs = needsOf(values.kind);
  const rows: [string, string][] = [];
  if (values.kind === 'AddPunch') {
    rows.push([
      t(($) => $.page.corrections.values.recordedLabel),
      t(($) => $.page.corrections.propose.preview.none),
    ]);
  } else if (needs.punch && punch !== null) {
    const zone = punch.referenceTimeZone;
    const change = changeOf(punch);
    rows.push([
      t(($) => $.page.corrections.values.recordedLabel),
      dayValueText(t, punch.original, zone, workdayDate),
    ]);
    if (change.time || change.type) {
      rows.push([
        t(($) => $.page.corrections.values.inForceLabel),
        dayValueText(t, punch.inForce, zone, workdayDate),
      ]);
    }
  }

  rows.push([
    t(($) => $.page.corrections.values.proposedLabel),
    proposedValueText(t, values, punch, workdayDate),
  ]);
  const reason = values.reasonText.trim();
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-3 rounded-card border border-border bg-muted/40 p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.corrections.propose.preview.heading)}
      </h2>
      <p className="font-medium">
        {asHr
          ? t(($) => $.page.corrections.propose.preview.titleHr)
          : t(($) => $.page.corrections.propose.preview.titleManager)}
      </p>
      <p>{t(($) => $.page.corrections.propose.preview.day, { day: dayText(t, workdayDate) })}</p>
      <dl className="grid max-w-prose grid-cols-[auto_1fr] gap-x-4 gap-y-2 tabular-nums">
        {rows.map(([term, value]) => (
          <div className="contents" key={term}>
            <dt className="font-medium">{term}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      {isOneOf(CORRECTION_REASONS, values.reasonCode) && reason !== '' && (
        <p className="max-w-prose">
          {t(($) => $.page.corrections.propose.preview.reason, {
            reason: reasonText(t, values.reasonCode),
            text: reason,
          })}
        </p>
      )}
      <p className="max-w-prose">{t(($) => $.page.corrections.propose.preview.due)}</p>
      <p className="max-w-prose">{t(($) => $.page.corrections.propose.preview.explanation)}</p>
      <p className="max-w-prose text-note text-muted-foreground">
        {t(($) => $.page.corrections.values.estimatedNote)}
      </p>
    </section>
  );
}

const VERDICTS = ['InSequence', 'MissingClockIn', 'OutOfSequence'] as const;

/**
 * The sequence of the day with the proposal (07 `POST /corrections/simulate`, RN-022): each punch with its verdict, the proposed one marked and the ones
 * left out of sequence marked in words. A proposed time is "(estimada)"; one of another day this page did not read says it has no data of its evidence.
 */
function Simulation({
  simulation,
  day,
  zone,
  workdayDate,
}: {
  simulation: CorrectionSimulation;
  day: WorkdayDetail;
  zone: string;
  workdayDate: string;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.corrections.propose.simulation.heading)}
      </h2>
      <p className={simulation.valid ? undefined : 'font-medium text-status-danger'}>
        {simulation.valid
          ? t(($) => $.page.corrections.propose.simulation.valid)
          : t(($) => $.page.corrections.propose.simulation.invalid)}
      </p>
      <ol className="list-decimal pl-5 tabular-nums">
        {simulation.sequence.map((item, index) => {
          const known = day.punches.find((punch) => punch.punchId === item.punchId);
          const verdict = item.verdict;
          const estimated = item.proposed || known?.inForce.isEstimated === true;
          const parts = [
            t(($) => $.page.corrections.propose.simulation.item, {
              type: punchTypeText(t, item.punchType),
              time: dayTimeText(
                t,
                { occurredAt: item.occurredAt, isEstimated: estimated },
                zone,
                workdayDate,
              ),
            }),
            isOneOf(VERDICTS, verdict)
              ? t(($) => $.page.corrections.propose.simulation.verdict[verdict])
              : t(($) => $.page.corrections.propose.simulation.verdict.other),
            ...(item.proposed ? [t(($) => $.page.corrections.propose.simulation.proposed)] : []),
            ...(item.offending ? [t(($) => $.page.corrections.propose.simulation.offending)] : []),
            ...(!item.proposed && known === undefined
              ? [t(($) => $.page.corrections.propose.simulation.unknownEvidence)]
              : []),
          ];
          return (
            <li
              className={item.offending ? 'font-medium text-status-danger' : undefined}
              key={String(index)}
            >
              {parts.join(' · ')}
            </li>
          );
        })}
      </ol>
    </section>
  );
}
