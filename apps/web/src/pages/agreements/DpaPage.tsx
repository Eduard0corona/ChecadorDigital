import {
  dpaAccept,
  getDpaGetQueryKey,
  type AcceptDpaDraft,
  type ApiProblem,
  type DpaAcceptanceView,
  type DpaView,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  StatusBadge,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { keyFromSelector } from 'i18next';
import { CircleAlert } from 'lucide-react';
import { useEffect, useId, useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { LoadingRows } from '../schedules/SchedulesPage';
import { Messages } from '../schedules/NewSchedulePage';
import { REFERENCE_ZONE } from './agreement';
import { AgreementsTabs } from './AgreementsTabs';
import { dpaQuery, useDpa } from './AgreementsPage';
import { MarkdownView } from './Markdown';

/** The longest name and role of whoever signs (`ComplianceDbContext.SignatoryNameMaxLength`, `SignatoryRoleMaxLength`). */
const NAME_MAX = 200;
const ROLE_MAX = 100;

const ids = { name: 'dpa-nombre', role: 'dpa-cargo', read: 'dpa-leido' } as const;

/**
 * What the API answered to an acceptance that the page shows in its place. After a text that changed (`mismatch`) or an acceptance by someone else
 * (`concurrent`), `reload` is the failure of the read of the contract again, when the person asked for it and it failed.
 */
type Failure =
  { kind: 'mismatch' | 'concurrent'; reload?: ApiProblem } | { kind: 'other'; problem: ApiProblem };

/**
 * The data processing agreement of the tenant (PRV-001; 07: GET /dpa and POST /dpa/accept; BLK-F1-020 part 20i-1): the exact text of the version in
 * force with its SHA-256, and either who accepted it and when, or the acceptance in the name of the organization with the name and role of whoever signs.
 * The version and the hash sent are the ones read, so a text that changed in between is refused (409 `DpaContentMismatch`) instead of accepted unread.
 * While nobody accepts it, the API refuses to register or invite workers (409 `DpaNotAccepted`).
 */
export function DpaPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const dpa = useDpa();
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.dpa.title)}
      </h1>
      <AgreementsTabs />
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.dpa.intro)}</p>
      {/* A read that fails once the contract is on the page keeps it, and the name and the role of whoever signs: only a page that has read nothing
          shows the error. */}
      {dpa.data !== undefined ? (
        <Contract dpa={dpa.data} />
      ) : dpa.isPending ? (
        <LoadingRows />
      ) : (
        <ErrorState onRetry={() => void dpa.refetch()} supportCode={dpa.error.supportCode} />
      )}
    </section>
  );
}

/** The contract read: its version, its hash, its text, and its acceptance or the form to accept it. */
function Contract({ dpa }: { dpa: DpaView }) {
  const { t } = useTranslation();
  const textId = useId();
  const [justAccepted, setJustAccepted] = useState(false);
  return (
    <div className="flex max-w-3xl flex-col gap-4">
      <div className="flex flex-wrap items-center gap-2">
        {dpa.acceptance === null ? (
          <StatusBadge label={keyFromSelector(($) => $.page.dpa.pending)} status="incomplete" />
        ) : (
          <StatusBadge label={keyFromSelector(($) => $.page.dpa.acceptedBadge)} status="valid" />
        )}
      </div>
      <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[auto_minmax(0,1fr)]">
        <dt className="font-medium">{t(($) => $.page.dpa.version)}</dt>
        <dd>{dpa.version}</dd>
        <dt className="font-medium">{t(($) => $.page.dpa.sha)}</dt>
        <dd>
          <code className="break-all">{dpa.contentSha256}</code>
        </dd>
      </dl>
      <section
        aria-labelledby={textId}
        className="flex flex-col gap-3 rounded-card border border-border p-4"
      >
        <h2 className="text-heading font-semibold" id={textId}>
          {t(($) => $.page.dpa.text)}
        </h2>
        <MarkdownView headingOffset={2} markdown={dpa.contentMarkdown} />
      </section>
      {justAccepted && (
        <p className="rounded-card border border-border p-4" role="status">
          {t(($) => $.page.dpa.done)}
        </p>
      )}
      {dpa.acceptance === null ? (
        <AcceptForm
          dpa={dpa}
          onAccepted={() => {
            setJustAccepted(true);
          }}
        />
      ) : (
        <Accepted acceptance={dpa.acceptance} />
      )}
    </div>
  );
}

/** Who accepted the version in force, and when (in the time of Mexico City). */
function Accepted({ acceptance }: { acceptance: DpaAcceptanceView }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-2 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId}>
        {t(($) => $.page.dpa.accepted.title)}
      </h2>
      <p className="max-w-prose">
        {t(($) => $.page.dpa.accepted.body, {
          date: formatDate(acceptance.acceptedAt, REFERENCE_ZONE),
          time: formatTime(acceptance.acceptedAt, REFERENCE_ZONE),
          name: acceptance.signatoryName,
          role: acceptance.signatoryRole,
        })}
      </p>
    </section>
  );
}

/** The acceptance in the name of the organization (07: POST /dpa/accept with its Idempotency-Key). */
function AcceptForm({ dpa, onAccepted }: { dpa: DpaView; onAccepted: () => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const headingId = useId();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const [reloading, setReloading] = useState(false);
  const schema = useMemo(
    () =>
      z.object({
        signatoryName: z
          .string()
          .trim()
          .min(
            1,
            t(($) => $.page.dpa.form.nameError),
          )
          .max(
            NAME_MAX,
            t(($) => $.page.dpa.form.nameError),
          ),
        signatoryRole: z
          .string()
          .trim()
          .min(
            1,
            t(($) => $.page.dpa.form.roleError),
          )
          .max(
            ROLE_MAX,
            t(($) => $.page.dpa.form.roleError),
          ),
        read: z.boolean().refine(
          (value) => value,
          t(($) => $.page.dpa.form.readError),
        ),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { signatoryName: '', signatoryRole: '', read: false },
  });
  // The reading is confirmed of one text: when the contract read again is another version or hash (after `DpaContentMismatch`), the box goes back to
  // unchecked and the person confirms they read the new one; the name and the role of whoever signs stay.
  const { resetField } = form;
  useEffect(() => {
    resetField('read');
  }, [dpa.version, dpa.contentSha256, resetField]);

  const keyFor = useIdempotencyKey();
  const accept = useMutation<DpaAcceptanceView, ApiProblem, AcceptDpaDraft>({
    mutationFn: (draft) => dpaAccept(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: (acceptance) => {
      // The acceptance answered is of the version read (the API compared the hash): the page shows it at once.
      queryClient.setQueryData<DpaView>(getDpaGetQueryKey(), { ...dpa, acceptance });
      onAccepted();
    },
    onError: (error) => {
      if (error.code === 'DpaContentMismatch' || error.code === 'InvalidStateTransition') {
        setFailure({ kind: error.code === 'DpaContentMismatch' ? 'mismatch' : 'concurrent' });
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        if (path === 'signatoryName' || path === 'signatoryRole') {
          form.setError(path, { message: messages.join(' ') }, { shouldFocus: true });
        } else {
          rest.push(...messages);
        }
      }

      if (Object.keys(errors).length === 0) {
        setFailure({ kind: 'other', problem: error });
      }

      setGeneral(rest);
    },
  });

  // The contract is read again where the person asked for it; accepting waits for that read, or it would send the version it knows is old. A read that
  // fails keeps the contract and the form, and says so next to the button.
  const reload = (kind: 'mismatch' | 'concurrent') => {
    setReloading(true);
    void queryClient
      .query({ ...dpaQuery, staleTime: 0 })
      .then(
        () => {
          setFailure(null);
        },
        (error: unknown) => {
          setFailure({ kind, reload: error as ApiProblem });
        },
      )
      .finally(() => {
        setReloading(false);
      });
  };

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? (
          [
            ['signatoryName', ids.name],
            ['signatoryRole', ids.role],
            ['read', ids.read],
          ] as const
        ).flatMap(([field, id]) => {
          const message = errors[field]?.message;
          return message ? [{ id, message }] : [];
        })
      : [];
  const readError = errors.read?.message;

  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-4 rounded-card border border-border p-4"
    >
      <h2 className="font-semibold" id={headingId}>
        {t(($) => $.page.dpa.form.heading)}
      </h2>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-4"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            accept.mutate({
              version: dpa.version,
              contentSha256: dpa.contentSha256,
              signatoryName: values.signatoryName,
              signatoryRole: values.signatoryRole,
            });
          })(event)
        }
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.signatoryName?.message}
            id={ids.name}
            label={t(($) => $.page.dpa.form.name)}
            required
          >
            {(control) => (
              <input
                autoComplete="name"
                className={controlClasses}
                maxLength={NAME_MAX}
                {...control}
                {...form.register('signatoryName')}
              />
            )}
          </FormField>
          <FormField
            description={t(($) => $.page.dpa.form.roleHelp)}
            error={errors.signatoryRole?.message}
            id={ids.role}
            label={t(($) => $.page.dpa.form.role)}
            required
          >
            {(control) => (
              <input
                autoComplete="organization-title"
                className={controlClasses}
                maxLength={ROLE_MAX}
                {...control}
                {...form.register('signatoryRole')}
              />
            )}
          </FormField>
        </div>
        <div className="flex flex-col gap-1">
          <label className="flex min-h-touch items-center gap-2" htmlFor={ids.read}>
            <input
              aria-describedby={readError ? `${ids.read}-error` : undefined}
              aria-invalid={readError !== undefined}
              className="size-5 shrink-0"
              id={ids.read}
              type="checkbox"
              {...form.register('read')}
            />
            {t(($) => $.page.dpa.form.read)}
          </label>
          {readError !== undefined && (
            <p
              className="flex items-center gap-1 text-label text-status-danger"
              id={`${ids.read}-error`}
            >
              <CircleAlert aria-hidden="true" className="size-4" />
              {readError}
            </p>
          )}
        </div>
        <p className="max-w-prose text-muted-foreground">{t(($) => $.page.dpa.form.evidence)}</p>
        <Messages messages={general} />
        <div>
          <Button
            aria-busy={accept.isPending || reloading}
            disabled={accept.isPending || reloading}
            type="submit"
          >
            {t(($) => $.page.dpa.form.submit)}
          </Button>
        </div>
        {failure !== null && failure.kind !== 'other' && (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <p className="max-w-prose">
              {failure.kind === 'mismatch'
                ? t(($) => $.page.dpa.mismatch)
                : t(($) => $.page.dpa.concurrent)}
            </p>
            {failure.reload !== undefined && (
              <p className="max-w-prose">
                {t(($) => $.page.dpa.reloadFailed)}
                {failure.reload.supportCode &&
                  ` ${t(($) => $.state.error.supportCode, { code: failure.reload.supportCode })}`}
              </p>
            )}
            <div>
              <Button
                aria-busy={reloading}
                disabled={reloading}
                onClick={() => {
                  reload(failure.kind);
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.dpa.reload)}
              </Button>
            </div>
          </div>
        )}
        {failure?.kind === 'other' && <ErrorState supportCode={failure.problem.supportCode} />}
      </form>
    </section>
  );
}
