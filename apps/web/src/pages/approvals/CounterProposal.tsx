import { serverNow, type ApprovalStepDetail } from '@jornada/api-client';
import { Button, FormErrorSummary, FormField, controlClasses, zodResolver } from '@jornada/ui-web';
import { useEffect, useId, useMemo, useRef } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';
import { PUNCH_TYPES, datesAround, needsOf } from '../corrections/proposal';
import { ReauthNotice } from '../network/ReauthNotice';
import { typeText as punchTypeText } from '../reviews/punchReviews';
import { dayText, knownZoneOf, useEmployeeWorkday } from '../workdays/workdays';
import { sessionTexts, type CorrectionCard } from './approvals';
import {
  counterChanges,
  counterErrors,
  counterFields,
  counterStart,
  type CorrectionChanges,
  type CounterKind,
} from './counterProposal';

/**
 * "Aprobar con otro valor" of a correction the worker requested (09 UX-052, F-11; RN-187; 07 `POST /approvals/{stepId}/approve` with `changes`;
 * BLK-F2-004 part 4f-3b-1): the value the approver proposes instead, which reaches the worker as a correction they accept or reject (D14: nothing is
 * applied until then). It starts with what the person asked for (SUPUESTO 135). A time is typed as the wall clock of the zone of the workday, which the
 * card does not carry: the day of the worker is read for it (07 `GET /employees/{employeeId}/workdays/{workdayDate}`, as the sheet of UX-055), and
 * until it is read no time is shown or sent; if it cannot be read, or it carries no zone (no workday and no punches), no time can be proposed from
 * here (SUPUESTO 136). The heading takes the focus when it
 * opens (09 §8.2).
 */
export function CounterProposal({
  detail,
  card,
  kind,
  busy,
  onSubmit,
  onCancel,
}: {
  detail: ApprovalStepDetail;
  card: CorrectionCard;
  kind: CounterKind;
  busy: boolean;
  onSubmit: (changes: CorrectionChanges) => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  const titleRef = useRef<HTMLHeadingElement>(null);
  const needs = needsOf(kind);
  const day = useEmployeeWorkday(
    encodeURIComponent(detail.employee.id),
    needs.time ? card.workdayDate : null,
  );
  // A day with no workday and no punches carries no zone: no time is proposed in one assumed (SUPUESTO 136, D50; review of #498).
  const zone = needs.time && day.isSuccess ? knownZoneOf(day.data) : null;

  useEffect(() => {
    titleRef.current?.focus();
  }, []);

  return (
    <section
      aria-labelledby={headingId}
      className="flex max-w-3xl flex-col gap-4 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId} ref={titleRef} tabIndex={-1}>
        {t(($) => $.page.approvals.detail.counter.title)}
      </h2>
      <p className="max-w-prose">{t(($) => $.page.approvals.detail.counter.intro)}</p>
      {needs.time && day.isPending && (
        <p className="text-muted-foreground">
          {t(($) => $.page.approvals.detail.counter.zoneLoading)}
        </p>
      )}
      {needs.time &&
        day.isError &&
        (day.error.status === 401 ? (
          <ReauthNotice expired sessionEnded texts={sessionTexts(t)} />
        ) : (
          <div className="flex max-w-prose flex-col gap-3" role="alert">
            <p>
              {t(($) => $.page.approvals.detail.counter.zoneFailed)}
              {day.error.supportCode !== null && (
                <span className="block text-note tabular-nums">
                  {t(($) => $.state.error.supportCode, { code: day.error.supportCode })}
                </span>
              )}
            </p>
            <div className="flex flex-wrap gap-2">
              <Button
                onClick={() => {
                  // The alert goes away with its button while the day is read again: the focus waits on the heading.
                  titleRef.current?.focus();
                  void day.refetch();
                }}
                variant="outline"
              >
                {t(($) => $.page.approvals.detail.counter.zoneRetry)}
              </Button>
              <Button onClick={onCancel} variant="outline">
                {t(($) => $.page.approvals.detail.counter.cancel)}
              </Button>
            </div>
          </div>
        ))}
      {needs.time && day.isSuccess && zone === null && (
        <div className="flex max-w-prose flex-col gap-3">
          <p>{t(($) => $.page.approvals.detail.counter.zoneUnknown)}</p>
          <div className="flex flex-wrap gap-2">
            <Button onClick={onCancel} variant="outline">
              {t(($) => $.page.approvals.detail.counter.cancel)}
            </Button>
          </div>
        </div>
      )}
      {(!needs.time || zone !== null) && (
        <CounterForm
          busy={busy}
          card={card}
          kind={kind}
          onCancel={onCancel}
          onSubmit={onSubmit}
          zone={zone}
        />
      )}
    </section>
  );
}

/** The fields of the kind, checked as the API checks them (`counterErrors`), with the summary of errors and each error tied to its field (09 §2.5). */
function CounterForm({
  card,
  kind,
  zone,
  busy,
  onSubmit,
  onCancel,
}: {
  card: CorrectionCard;
  kind: CounterKind;
  zone: string | null;
  busy: boolean;
  onSubmit: (changes: CorrectionChanges) => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const prefix = useId();
  const ids = {
    punchType: `${prefix}-tipo`,
    date: `${prefix}-dia`,
    time: `${prefix}-hora`,
    workdayDate: `${prefix}-jornada`,
  };
  const needs = needsOf(kind);
  const around = datesAround(card.workdayDate);
  const schema = useMemo(
    () =>
      z
        .object({
          punchType: z.string(),
          date: z.string(),
          time: z.string(),
          workdayDate: z.string(),
        })
        .superRefine((values, context) => {
          const errors = counterErrors(t, card, kind, values, zone, serverNow());
          for (const field of counterFields(kind)) {
            const message = errors[field];
            if (message !== undefined) {
              context.addIssue({ code: 'custom', path: [field], message });
            }
          }
        }),
    [t, card, kind, zone],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: counterStart(card, zone),
  });
  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? counterFields(kind).flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];

  return (
    <>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-4"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            onSubmit(counterChanges(kind, values, zone, card.proposed.occurredAt));
          })(event)
        }
      >
        <fieldset className="flex flex-col gap-3">
          <legend className="mb-1 text-label font-medium">
            {t(($) => $.page.approvals.detail.counter.legend)}
          </legend>
          <p className="text-note text-muted-foreground">
            {t(($) => $.page.approvals.detail.counter.help)}
          </p>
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
          {needs.time && zone !== null && (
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
                    {around.map((each) => (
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
                  {around
                    .filter((each) => each !== card.workdayDate)
                    .map((each) => (
                      <option key={each} value={each}>
                        {dayText(t, each)}
                      </option>
                    ))}
                </select>
              )}
            </FormField>
          )}
        </fieldset>
        <div className="flex flex-wrap gap-2">
          <Button aria-disabled={busy} type="submit">
            {t(($) => $.page.approvals.detail.counter.submit)}
          </Button>
          <Button onClick={onCancel} type="button" variant="outline">
            {t(($) => $.page.approvals.detail.counter.cancel)}
          </Button>
        </div>
      </form>
    </>
  );
}
