import {
  agreementAcceptancesRecord,
  getAgreementsAcceptanceProgressQueryKey,
  type AgreementAcceptanceDraft,
  type AgreementActView,
  type AgreementProgressItem,
  type AgreementVersionSummary,
  type ApiProblem,
} from '@jornada/api-client';
import { formatDate } from '@jornada/i18n';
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
import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { Messages } from '../schedules/NewSchedulePage';
import { REFERENCE_ZONE } from './agreement';
import { HR_CHANNELS, REFERENCE_MAX, isHrChannel, isValidReference } from './progress';

const ids = {
  channel: 'aceptacion-medio',
  reference: 'aceptacion-referencia',
  confirmed: 'aceptacion-confirmacion',
} as const;

type Translate = ReturnType<typeof useTranslation>['t'];

/** A worker of the progress in words: "Ana Ruiz (número 1043)", or by their number when the structure gives no name. */
export function whoOf(
  t: Translate,
  item: Pick<AgreementProgressItem, 'displayName' | 'employeeNumber'>,
) {
  return item.displayName === null
    ? t(($) => $.page.agreements.record.whoUnnamed, { number: item.employeeNumber })
    : t(($) => $.page.agreements.record.who, {
        name: item.displayName,
        number: item.employeeNumber,
      });
}

/**
 * What the API answered to a registration that the panel shows in its place. A worker out of reach or a version that no longer exists (404), a version
 * that is no longer the one pending or a worker without a relation in force with the employer (409 `InvalidStateTransition`) and a hash that is not
 * the one of the version (409 `AgreementContentMismatch`) leave nothing recorded, and the progress is read again.
 */
type Failure =
  | { kind: 'notFound' }
  | { kind: 'notPending' }
  | { kind: 'mismatch' }
  | { kind: 'other'; problem: ApiProblem };

/**
 * UX-097, "Registrar aceptación en papel, contrato o CCT" (RN-189, RN-161; 07: POST /employees/{employeeId}/agreement-acceptances with its
 * Idempotency-Key; BLK-F1-020 part 20i-2): HR says how the worker accepted the version in force (a signed paper, a clause of the collective contract
 * or the internal regulation) and where that evidence is, and confirms that it is of that version. The version and its SHA-256 sent are the ones the
 * progress gave, so the API compares the exact text. The panel takes the focus when it opens, so a keyboard or a screen reader lands on it, and it
 * keeps what the person wrote when the API refuses it.
 *
 * SUPUESTO: the web cannot read the hash printed on a paper, so it sends the hash of the version in force shown (number, date and hash on screen) and HR
 * confirms with a checkbox that the document is of that version. The scanned document waits for the attachments (part 20g): the reference is text.
 */
export function RecordAcceptance({
  agreementId,
  item,
  version,
  onCancel,
  onDone,
}: {
  agreementId: string;
  /** The worker, as the progress lists them. */
  item: AgreementProgressItem;
  /** The version in force, which is the one pending for the worker. */
  version: AgreementVersionSummary;
  onCancel: () => void;
  onDone: (act: AgreementActView) => void;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const headingId = useId();
  const versionId = useId();
  const heading = useRef<HTMLHeadingElement>(null);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const number = String(version.versionNumber);
  const who = whoOf(t, item);

  useEffect(() => {
    heading.current?.focus();
  }, []);

  const schema = useMemo(
    () =>
      z.object({
        channel: z.string().refine(
          isHrChannel,
          t(($) => $.page.agreements.record.channelError),
        ),
        externalReference: z
          .string()
          .refine(
            isValidReference,
            t(($) => $.page.agreements.record.referenceError),
          )
          .transform((value) => value.trim()),
        confirmed: z.boolean().refine(
          (value) => value,
          t(($) => $.page.agreements.record.confirmError, { number }),
        ),
      }),
    [t, number],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { channel: '', externalReference: '', confirmed: false },
  });

  /** Whatever left nothing recorded because the progress the person saw is no longer the one the API holds: it is read again. */
  const readAgain = () =>
    queryClient.invalidateQueries({
      queryKey: getAgreementsAcceptanceProgressQueryKey(agreementId),
    });

  const keyFor = useIdempotencyKey();
  const record = useMutation<AgreementActView, ApiProblem, AgreementAcceptanceDraft>({
    mutationFn: (draft) =>
      agreementAcceptancesRecord(
        item.employeeId,
        draft,
        withIdempotencyKey(keyFor({ employeeId: item.employeeId, ...draft })),
      ),
    onSuccess: (act) => {
      void readAgain();
      onDone(act);
    },
    onError: (error) => {
      if (error.status === 404) {
        setFailure({ kind: 'notFound' });
        void readAgain();
        return;
      }

      if (error.code === 'InvalidStateTransition' || error.code === 'AgreementContentMismatch') {
        setFailure({ kind: error.code === 'InvalidStateTransition' ? 'notPending' : 'mismatch' });
        void readAgain();
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      if (Object.keys(errors).length === 0) {
        setFailure({ kind: 'other', problem: error });
        return;
      }

      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        if (path === 'channel' || path === 'externalReference') {
          form.setError(path, { message: messages.join(' ') }, { shouldFocus: true });
        } else {
          rest.push(...messages);
        }
      }

      setGeneral(rest);
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? (
          [
            ['channel', ids.channel],
            ['externalReference', ids.reference],
            ['confirmed', ids.confirmed],
          ] as const
        ).flatMap(([field, id]) => {
          const message = errors[field]?.message;
          return message ? [{ id, message }] : [];
        })
      : [];
  const channelError = errors.channel?.message;
  const confirmedError = errors.confirmed?.message;
  const settled = failure !== null && failure.kind !== 'other';

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-4 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId} ref={heading} tabIndex={-1}>
        {t(($) => $.page.agreements.record.title, { who })}
      </h2>
      <div className="flex flex-col gap-2" id={versionId}>
        <p>
          {t(($) => $.page.agreements.record.version, {
            number,
            date: formatDate(version.publishedAt, REFERENCE_ZONE),
          })}
        </p>
        <dl className="grid gap-x-6 gap-y-1 sm:grid-cols-[auto_minmax(0,1fr)]">
          <dt className="font-medium">{t(($) => $.page.agreements.record.sha)}</dt>
          <dd>
            <code className="break-all">{version.contentSha256}</code>
          </dd>
        </dl>
      </div>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.agreements.record.intro)}
      </p>
      {settled ? (
        <p className="max-w-prose rounded-card border border-border p-4" role="alert">
          {failure.kind === 'notFound'
            ? t(($) => $.page.agreements.record.failures.notFound)
            : failure.kind === 'notPending'
              ? t(($) => $.page.agreements.record.failures.notPending)
              : t(($) => $.page.agreements.record.failures.mismatch)}
        </p>
      ) : (
        <>
          <FormErrorSummary errors={summary} />
          <form
            aria-describedby={versionId}
            aria-labelledby={headingId}
            className="flex flex-col gap-4"
            noValidate
            onSubmit={(event) =>
              void form.handleSubmit((values) => {
                setFailure(null);
                setGeneral([]);
                record.mutate({
                  versionId: version.id,
                  channel: values.channel,
                  externalReference: values.externalReference,
                  contentSha256: version.contentSha256,
                });
              })(event)
            }
          >
            <fieldset
              aria-describedby={channelError === undefined ? undefined : `${ids.channel}-error`}
              aria-invalid={channelError === undefined ? undefined : true}
              className="flex flex-col gap-1"
            >
              <legend className="text-label font-medium">
                {t(($) => $.page.agreements.record.channel)}{' '}
                <span className="text-muted-foreground">{t(($) => $.form.required)}</span>
              </legend>
              {HR_CHANNELS.map((channel, index) => (
                <label className="flex min-h-touch items-center gap-2" key={channel}>
                  <input
                    className="size-5 shrink-0"
                    id={index === 0 ? ids.channel : undefined}
                    type="radio"
                    value={channel}
                    {...form.register('channel')}
                  />
                  {t(($) => $.page.agreements.record.channels[channel])}
                </label>
              ))}
              {channelError !== undefined && (
                <p
                  className="flex items-center gap-1 text-label text-status-danger"
                  id={`${ids.channel}-error`}
                >
                  <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
                  {channelError}
                </p>
              )}
            </fieldset>
            <FormField
              description={t(($) => $.page.agreements.record.referenceHelp)}
              error={errors.externalReference?.message}
              id={ids.reference}
              label={t(($) => $.page.agreements.record.reference)}
              required
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={controlClasses}
                  maxLength={REFERENCE_MAX}
                  {...control}
                  {...form.register('externalReference')}
                />
              )}
            </FormField>
            <div className="flex flex-col gap-1">
              <label className="flex min-h-touch items-center gap-2" htmlFor={ids.confirmed}>
                <input
                  aria-describedby={
                    confirmedError === undefined ? undefined : `${ids.confirmed}-error`
                  }
                  aria-invalid={confirmedError !== undefined}
                  className="size-5 shrink-0"
                  id={ids.confirmed}
                  type="checkbox"
                  {...form.register('confirmed')}
                />
                {t(($) => $.page.agreements.record.confirm, { number })}
              </label>
              {confirmedError !== undefined && (
                <p
                  className="flex items-center gap-1 text-label text-status-danger"
                  id={`${ids.confirmed}-error`}
                >
                  <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
                  {confirmedError}
                </p>
              )}
            </div>
            <ul className="flex max-w-prose list-disc flex-col gap-1 pl-6 text-muted-foreground">
              <li>{t(($) => $.page.agreements.record.counts)}</li>
              <li>{t(($) => $.page.agreements.record.evidence)}</li>
              <li>{t(($) => $.page.agreements.record.scan)}</li>
            </ul>
            <Messages messages={general} />
            {failure?.kind === 'other' &&
              (failure.problem.status === 403 ? (
                <ErrorState
                  body={t(($) => $.page.agreements.record.failures.forbidden.body)}
                  supportCode={failure.problem.supportCode}
                  title={t(($) => $.page.agreements.record.failures.forbidden.title)}
                />
              ) : (
                <ErrorState supportCode={failure.problem.supportCode} />
              ))}
            <div className="flex flex-wrap gap-2">
              <Button aria-busy={record.isPending} disabled={record.isPending} type="submit">
                {t(($) => $.page.agreements.record.submit)}
              </Button>
              <Button
                disabled={record.isPending}
                onClick={onCancel}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.agreements.record.cancel)}
              </Button>
            </div>
          </form>
        </>
      )}
      {settled && (
        <div>
          <Button onClick={onCancel} type="button" variant="outline">
            {t(($) => $.page.agreements.record.close)}
          </Button>
        </div>
      )}
    </section>
  );
}
