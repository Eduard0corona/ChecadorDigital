import {
  employersList,
  exportsRequestAuthority,
  getEmployersListQueryKey,
  getWorkSitesListQueryKey,
  workSitesList,
  type ApiProblem,
  type AuthorityExportDraft,
  type EmployerView,
  type ExportAccepted,
  type WorkSiteView,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  cn,
  controlClasses,
  formatLocalDate,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Check, CircleAlert } from 'lucide-react';
import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useForm, useWatch, type UseFormReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { z } from 'zod';
import { readWhole } from '../../app/choices';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useHoldsOverOthers, useRecentAuthentication } from '../../app/session';
import { AUDIT_PATH, AUDIT_PERMISSION } from '../audit/auditLog';
import { DOWNLOADS_PATH, exportPath, statusLabel } from '../downloads/exports';
import { ReauthNotice } from '../network/ReauthNotice';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { PAGE_SIZE, pageParams, usePages } from '../schedules/paging';
import {
  FIELDS_OF_STEP,
  JUSTIFICATION_MAX,
  REASONS,
  REFERENCE_MAX,
  STEPS,
  checkValues,
  draftOf,
  emptyValues,
  exportToday,
  isReason,
  placeErrors,
  stepOf,
  type ExportField,
  type ExportValues,
  type Placement,
  type Rule,
  type Step,
  WORK_SITES_MAX,
  EMPLOYEES_MAX,
} from './authorityExport';
import { WorkerPicker } from './WorkerPicker';

/** The ids of the controls and groups, which the summary of errors links to and the wizard moves the focus to. */
const ids = {
  employerId: 'exportacion-razon-social',
  workSiteIds: 'exportacion-centros',
  workers: 'exportacion-trabajadores',
  from: 'exportacion-desde',
  to: 'exportacion-hasta',
  includeCoordinates: 'exportacion-coordenadas',
  includeSelfies: 'exportacion-fotos',
  sensitiveJustification: 'exportacion-justificacion',
  reasonCode: 'exportacion-motivo',
  reference: 'exportacion-referencia',
  template: 'exportacion-plantilla',
} satisfies Record<Placement, string>;

/** The heading of the confirmation, where the focus goes once the export is asked for. */
const DONE_HEADING = 'exportacion-pedida';

type Translate = ReturnType<typeof useTranslation>['t'];

/** What the API answered to the request that the summary shows in its place (the errors of the fields go back to their step). */
type Failure =
  | { kind: 'forbidden' | 'notFound' | 'rateLimited' | 'conflict' | 'applied' | 'offline' }
  | { kind: 'other'; problem: ApiProblem };

/**
 * UX-075, "Exportación para la autoridad" (09 §5.4, F-19; RF-AUT-001, RF-AUT-002 CA2, RF-AUT-005 CA1, RF-AUT-006, PRV-035; BLK-F1-029 part 29j-1): a
 * wizard of four steps (scope, content, reason, summary) over POST /exports/authority, which queues the export and answers 202. Asking for it needs a
 * recent authentication (07: "reauth"), so without one the page asks to confirm the identity first, as every write of 07 §2.2 does; the sign-in comes
 * back here. The API decides everything again: the wizard checks what it can to say it under each field, and puts each error of the API back on the
 * step that owns its field.
 */
export function AuthorityExportPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const recent = useRecentAuthentication();
  const readsAuditLog = useHoldsOverOthers(AUDIT_PERMISSION);
  const [expired, setExpired] = useState(false);
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.authority.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.authority.intro)}</p>
      <p className="max-w-prose">
        {t(($) => $.page.authority.downloads)}{' '}
        <Link className="text-primary underline underline-offset-4" to={DOWNLOADS_PATH}>
          {t(($) => $.page.authority.downloadsLink)}
        </Link>
      </p>
      {readsAuditLog && (
        <p className="max-w-prose">
          {t(($) => $.page.authority.auditLog)}{' '}
          <Link className="text-primary underline underline-offset-4" to={AUDIT_PATH}>
            {t(($) => $.page.authority.auditLogLink)}
          </Link>
        </p>
      )}
      {recent && !expired ? (
        <ExportWizard
          onReauthenticationRequired={() => {
            setExpired(true);
          }}
        />
      ) : (
        <div className="rounded-card border border-border p-4">
          <ReauthNotice
            expired={expired}
            texts={{
              title: t(($) => $.page.authority.reauth.title),
              body: t(($) => $.page.authority.reauth.body),
              expired: t(($) => $.page.authority.reauth.expired),
            }}
          />
        </div>
      )}
    </section>
  );
}

function ExportWizard({ onReauthenticationRequired }: { onReauthenticationRequired: () => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  // The search of workers reads GET /employees (07: Organization.Manage, HR and the administrator); without it the export takes every worker.
  const readsWorkers = useHoldsOverOthers('Organization.Manage');
  const today = exportToday();
  const [step, setStep] = useState(0);
  const [attempted, setAttempted] = useState<ReadonlySet<Step>>(() => new Set());
  const [templateMessages, setTemplateMessages] = useState<string[]>([]);
  const [general, setGeneral] = useState<string[]>([]);
  const [failure, setFailure] = useState<Failure | null>(null);
  const [accepted, setAccepted] = useState<ExportAccepted | null>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  // 09 §8.2: the focus goes to the heading of the step on each change, or to the field the API refused, or to the confirmation.
  const focusTarget = useRef<string | null>(null);
  const [focusRequest, setFocusRequest] = useState(0);
  useEffect(() => {
    if (focusRequest === 0) {
      return;
    }

    const target = focusTarget.current;
    focusTarget.current = null;
    if (target === null) {
      heading.current?.focus();
    } else {
      document.getElementById(target)?.focus();
    }
  }, [focusRequest]);
  const focusOn = (target: string | null) => {
    focusTarget.current = target;
    setFocusRequest((request) => request + 1);
  };

  const schema = useMemo(
    () =>
      z
        .object({
          employerId: z.string(),
          workSiteIds: z.array(z.string()),
          workers: z.array(
            z.object({ id: z.string(), label: z.string(), terminated: z.boolean() }),
          ),
          from: z.string(),
          to: z.string(),
          includeCoordinates: z.boolean(),
          includeSelfies: z.boolean(),
          sensitiveJustification: z.string(),
          reasonCode: z.string(),
          reference: z.string(),
        })
        .superRefine((values, context) => {
          for (const problem of checkValues(values, today)) {
            context.addIssue({
              code: 'custom',
              path: [problem.field],
              message: ruleMessage(t, problem.rule),
            });
          }
        }),
    [t, today],
  );
  const form = useForm<ExportValues>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: emptyValues(),
  });
  const [employerId, workSiteIds, workers, includeCoordinates, includeSelfies] = useWatch({
    control: form.control,
    name: ['employerId', 'workSiteIds', 'workers', 'includeCoordinates', 'includeSelfies'],
  });

  // Every employer, the inactive ones too: the record of an employer that closed is still owed to the authority (the API takes any of the tenant).
  const employers = usePages<EmployerView>({
    queryKey: [...getEmployersListQueryKey({ limit: PAGE_SIZE }), 'authority'],
    fetchPage: (cursor, signal) => employersList(pageParams({}, cursor), { signal }),
  });
  // The work sites where the employer operates today (07: GET /work-sites?employerId=); without one chosen, all of the employer in the period.
  const sites = usePages<WorkSiteView>({
    queryKey: [...getWorkSitesListQueryKey({ employerId, limit: PAGE_SIZE }), 'authority'],
    fetchPage: (cursor, signal) => workSitesList(pageParams({ employerId }, cursor), { signal }),
    enabled: employerId !== '',
  });

  const errorOf = (field: ExportField): string | undefined => {
    const error = form.formState.errors[field] as { message?: unknown } | undefined;
    return typeof error?.message === 'string' ? error.message : undefined;
  };

  const goTo = (index: number, target: string | null = null) => {
    setStep(index);
    setFailure(null);
    focusOn(target);
  };

  /** The errors of the API on the fields, each on the step that owns it; the first one takes the wizard to its step and its field. */
  const showErrors = (placed: { placement: Placement; message: string }[], rest: string[]) => {
    setTemplateMessages(
      placed.filter((item) => item.placement === 'template').map((item) => item.message),
    );
    setGeneral(rest);
    for (const item of placed) {
      if (item.placement !== 'template') {
        form.setError(item.placement, { type: 'server', message: item.message });
      }
    }

    const first = placed[0];
    if (first === undefined) {
      return;
    }

    const target = stepOf(first.placement);
    setAttempted((current) => new Set(current).add(target));
    goTo(STEPS.indexOf(target), ids[first.placement]);
  };

  const keyFor = useIdempotencyKey();
  const request = useMutation<ExportAccepted, ApiProblem, AuthorityExportDraft>({
    mutationFn: (draft) => exportsRequestAuthority(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: (result) => {
      // Another export with the same scope is another request, with its own key.
      keyFor.reset();
      setAccepted(result);
      focusOn(DONE_HEADING);
    },
    onError: async (error) => {
      if (error.status === 401) {
        // 05 §8.3: the authentication went past its window while the person filled the wizard; nothing was asked for.
        onReauthenticationRequired();
        return;
      }

      if (error.isNetworkError) {
        // The same body keeps its key, so asking again cannot queue it twice (07 §1.4).
        setFailure({ kind: 'offline' });
        return;
      }

      const values = form.getValues();
      switch (error.code) {
        case 'ExportReasonRequired':
          showErrors(
            [
              isReason(values.reasonCode)
                ? { placement: 'reference', message: ruleMessage(t, 'referenceRequired') }
                : { placement: 'reasonCode', message: ruleMessage(t, 'reasonRequired') },
            ],
            [],
          );
          return;
        case 'SensitiveExportJustificationRequired':
          showErrors(
            [
              {
                placement: 'sensitiveJustification',
                message: ruleMessage(t, 'justificationRequired'),
              },
            ],
            [],
          );
          return;
        case 'RateLimited':
          setFailure({ kind: 'rateLimited' });
          return;
        default:
          break;
      }

      if (error.status === 400) {
        const { placed, rest } = placeErrors(error.problem.errors ?? {});
        if (placed.length > 0 || rest.length > 0) {
          showErrors(placed, rest);
          return;
        }
      }

      switch (error.status) {
        case 403:
          setFailure({ kind: 'forbidden' });
          return;
        case 404:
          // Something of the scope is gone, or out of the scope of the person: the lists are read again.
          setFailure({ kind: 'notFound' });
          await Promise.all([
            queryClient.invalidateQueries({ queryKey: getEmployersListQueryKey() }),
            queryClient.invalidateQueries({ queryKey: getWorkSitesListQueryKey() }),
          ]);
          return;
        case 409:
          // The same key (07 §1.4). With Retry-After it is still running, and asking again in a moment brings its answer. Without it, the export was
          // already asked for and its answer was lost: asking again with this key answers 409 forever, and another body would queue a second one, so
          // the person looks for it in the downloads center first (finding of the review of #311).
          setFailure({ kind: error.retryAfter === null ? 'applied' : 'conflict' });
          return;
        case 429:
          setFailure({ kind: 'rateLimited' });
          return;
        default:
          setFailure({ kind: 'other', problem: error });
      }
    },
  });

  const next = async () => {
    const current = STEPS[step] ?? 'summary';
    setAttempted((done) => new Set(done).add(current));
    const fields = FIELDS_OF_STEP[current];
    if (await form.trigger([...fields])) {
      goTo(step + 1);
      return;
    }

    const first = fields.find((field) => form.getFieldState(field).invalid);
    focusOn(first === undefined ? null : ids[first]);
  };

  const submit = () =>
    form.handleSubmit(
      (values) => {
        setFailure(null);
        setGeneral([]);
        setTemplateMessages([]);
        request.mutate(draftOf(values));
      },
      (errors) => {
        // A value of an earlier step that no longer passes: back to that step.
        const earliest = STEPS.find((name) =>
          FIELDS_OF_STEP[name].some((field) => errors[field] !== undefined),
        );
        if (earliest !== undefined) {
          setAttempted((done) => new Set(done).add(earliest));
          const field = FIELDS_OF_STEP[earliest].find((item) => errors[item] !== undefined);
          goTo(STEPS.indexOf(earliest), field === undefined ? null : ids[field]);
        }
      },
    )();

  const again = () => {
    form.reset(emptyValues());
    request.reset();
    setAccepted(null);
    setAttempted(new Set());
    setTemplateMessages([]);
    setGeneral([]);
    setStep(0);
    focusOn(null);
  };

  if (accepted !== null) {
    return (
      <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="status">
        <h2 className="text-heading font-semibold" id={DONE_HEADING} tabIndex={-1}>
          {t(($) => $.page.authority.done.title)}
        </h2>
        <p className="max-w-prose">{t(($) => $.page.authority.done.body)}</p>
        <dl className="grid gap-x-4 gap-y-1 sm:grid-cols-[12rem_1fr]">
          <dt className="font-medium">{t(($) => $.page.authority.done.folio)}</dt>
          <dd className="font-mono break-all">{accepted.exportId}</dd>
          <dt className="font-medium">{t(($) => $.page.authority.done.status)}</dt>
          <dd>{statusLabel(t, accepted.status)}</dd>
        </dl>
        <div className="flex flex-wrap items-center gap-3">
          <Link
            className="text-primary underline underline-offset-4"
            to={exportPath(accepted.exportId)}
          >
            {t(($) => $.page.authority.done.downloads)}
          </Link>
          <Button onClick={again} variant="outline">
            {t(($) => $.page.authority.done.again)}
          </Button>
        </div>
      </div>
    );
  }

  const current = STEPS[step] ?? 'summary';
  const summary = attempted.has(current)
    ? [
        ...FIELDS_OF_STEP[current].flatMap((field) => {
          const message = errorOf(field);
          return message === undefined ? [] : [{ id: ids[field], message }];
        }),
        ...(current === 'content'
          ? templateMessages.map((message) => ({ id: ids.template, message }))
          : []),
      ]
    : [];

  return (
    <div className="flex flex-col gap-4">
      <ol aria-label={t(($) => $.page.authority.steps.label)} className="flex flex-wrap gap-2">
        {STEPS.map((name, index) => (
          <li
            aria-current={index === step ? 'step' : undefined}
            className={cn(
              'flex min-h-touch items-center gap-2 rounded-field border px-3',
              index === step
                ? 'border-primary font-semibold text-primary'
                : 'border-border text-muted-foreground',
            )}
            key={name}
          >
            <span aria-hidden="true" className="tabular-nums">
              {index < step ? <Check className="size-4" /> : index + 1}
            </span>
            {stepName(t, name)}
            {index < step && (
              <>
                {' '}
                <span className="sr-only">{t(($) => $.page.authority.steps.done)}</span>
              </>
            )}
          </li>
        ))}
      </ol>
      <h2 className="text-heading font-semibold" ref={heading} tabIndex={-1}>
        {t(($) => $.page.authority.steps.heading, {
          current: step + 1,
          total: STEPS.length,
          name: stepName(t, current),
        })}
      </h2>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          if (current === 'summary') {
            void submit();
          } else {
            void next();
          }
        }}
      >
        {current === 'scope' && (
          <>
            <p className="max-w-prose text-muted-foreground">
              {t(($) => $.page.authority.scope.intro)}
            </p>
            <FormField
              error={errorOf('employerId')}
              id={ids.employerId}
              label={t(($) => $.page.authority.scope.employer)}
              required
            >
              {(control) => {
                const registered = form.register('employerId');
                return (
                  <select
                    aria-busy={employers.query.isFetching}
                    className={controlClasses}
                    {...control}
                    {...registered}
                    onChange={(event) => {
                      // The work sites belong to the employer: another employer starts without any.
                      form.setValue('workSiteIds', []);
                      void registered.onChange(event);
                    }}
                  >
                    <option value="">{t(($) => $.page.authority.scope.employerPlaceholder)}</option>
                    {employers.items.map((employer) => (
                      <option key={employer.id} value={employer.id}>
                        {employerLabel(t, employer)}
                      </option>
                    ))}
                  </select>
                );
              }}
            </FormField>
            {employers.query.isError && (
              <ErrorState
                onRetry={() => void employers.query.refetch()}
                supportCode={employers.query.error.supportCode}
              />
            )}
            {readWhole(employers.query) && employers.items.length === 0 && (
              <p className="text-muted-foreground">
                {t(($) => $.page.authority.scope.noEmployers)}
              </p>
            )}
            <WorkSitesField
              chosen={workSiteIds}
              employerId={employerId}
              error={errorOf('workSiteIds')}
              onChange={(next) => {
                form.setValue('workSiteIds', next, { shouldValidate: attempted.has('scope') });
              }}
              sites={sites}
            />
            {readsWorkers ? (
              <WorkerPicker
                chosen={workers}
                error={errorOf('workers')}
                id={ids.workers}
                onChange={(next) => {
                  form.setValue('workers', next, { shouldValidate: attempted.has('scope') });
                }}
              />
            ) : (
              <p className="text-muted-foreground" id={ids.workers} tabIndex={-1}>
                {t(($) => $.page.authority.workers.everyone)}
              </p>
            )}
            <fieldset className="flex flex-col gap-2">
              <legend className="mb-1 text-label font-medium">
                {t(($) => $.page.authority.scope.period)}
              </legend>
              <div className="grid gap-4 sm:grid-cols-2">
                <FormField
                  error={errorOf('from')}
                  id={ids.from}
                  label={t(($) => $.page.authority.scope.from)}
                  required
                >
                  {(control) => (
                    <input
                      className={controlClasses}
                      max={today}
                      type="date"
                      {...control}
                      {...form.register('from')}
                    />
                  )}
                </FormField>
                <FormField
                  description={t(($) => $.page.authority.scope.toHelp, {
                    today: formatLocalDate(today),
                  })}
                  error={errorOf('to')}
                  id={ids.to}
                  label={t(($) => $.page.authority.scope.to)}
                  required
                >
                  {(control) => (
                    <input
                      className={controlClasses}
                      max={today}
                      type="date"
                      {...control}
                      {...form.register('to')}
                    />
                  )}
                </FormField>
              </div>
            </fieldset>
          </>
        )}
        {current === 'content' && (
          <>
            <p className="max-w-prose text-muted-foreground">
              {t(($) => $.page.authority.content.intro)}
            </p>
            <div className="flex flex-col gap-1" id={ids.template} tabIndex={-1}>
              <h3 className="text-label font-medium">
                {t(($) => $.page.authority.content.template)}
              </h3>
              <p>{t(($) => $.page.authority.content.templateCurrent)}</p>
              <p className="text-note text-muted-foreground">
                {t(($) => $.page.authority.content.templateHelp)}
              </p>
              <Messages messages={templateMessages} />
            </div>
            <fieldset className="flex flex-col gap-1">
              <legend className="mb-1 text-label font-medium">
                {t(($) => $.page.authority.content.sensitive)}
              </legend>
              <p className="text-note text-muted-foreground">
                {t(($) => $.page.authority.content.sensitiveHelp)}
              </p>
              <label className="flex min-h-touch items-center gap-2">
                <input
                  className="size-5 shrink-0"
                  id={ids.includeCoordinates}
                  role="switch"
                  type="checkbox"
                  {...form.register('includeCoordinates')}
                />
                {t(($) => $.page.authority.content.coordinates)}
              </label>
              <label className="flex min-h-touch items-center gap-2">
                <input
                  className="size-5 shrink-0"
                  id={ids.includeSelfies}
                  role="switch"
                  type="checkbox"
                  {...form.register('includeSelfies')}
                />
                {t(($) => $.page.authority.content.selfies)}
              </label>
            </fieldset>
            {(includeCoordinates || includeSelfies) && (
              <FormField
                description={t(($) => $.page.authority.content.justificationHelp, {
                  max: JUSTIFICATION_MAX,
                })}
                error={errorOf('sensitiveJustification')}
                id={ids.sensitiveJustification}
                label={t(($) => $.page.authority.content.justification)}
                required
              >
                {(control) => (
                  <textarea
                    className={cn(controlClasses, 'min-h-24 py-2')}
                    maxLength={JUSTIFICATION_MAX}
                    {...control}
                    {...form.register('sensitiveJustification')}
                  />
                )}
              </FormField>
            )}
          </>
        )}
        {current === 'reason' && (
          <ReasonStep
            form={form}
            reasonError={errorOf('reasonCode')}
            referenceError={errorOf('reference')}
          />
        )}
        {current === 'summary' && (
          <Summary
            employers={employers.items}
            goTo={(index) => {
              goTo(index);
            }}
            sites={sites.items}
            values={form.getValues()}
          />
        )}
        {current === 'summary' && <Messages messages={general} />}
        {current === 'summary' && failure !== null && (
          <FailureNotice
            failure={failure}
            onScope={() => {
              goTo(0);
            }}
          />
        )}
        <div className="flex flex-wrap gap-2">
          {step > 0 && (
            <Button
              onClick={() => {
                goTo(step - 1);
              }}
              variant="outline"
            >
              {t(($) => $.page.authority.back)}
            </Button>
          )}
          <Button aria-busy={request.isPending} disabled={request.isPending} type="submit">
            {current === 'summary'
              ? t(($) => $.page.authority.submit)
              : t(($) => $.page.authority.next)}
          </Button>
        </div>
      </form>
    </div>
  );
}

/** The work sites of the employer to choose from, read whole; none chosen is the whole employer. */
function WorkSitesField({
  employerId,
  sites,
  chosen,
  onChange,
  error,
}: {
  employerId: string;
  sites: ReturnType<typeof usePages<WorkSiteView>>;
  chosen: readonly string[];
  onChange: (next: string[]) => void;
  error?: string;
}) {
  const { t } = useTranslation();
  const errorId = `${ids.workSiteIds}-error`;
  let body: ReactNode;
  if (employerId === '') {
    body = (
      <p className="text-muted-foreground">{t(($) => $.page.authority.scope.workSitesFirst)}</p>
    );
  } else if (sites.query.isError) {
    body = (
      <ErrorState
        onRetry={() => void sites.query.refetch()}
        supportCode={sites.query.error.supportCode}
      />
    );
  } else if (!readWhole(sites.query)) {
    body = <LoadingRows />;
  } else if (sites.items.length === 0) {
    body = (
      <p className="text-muted-foreground">{t(($) => $.page.authority.scope.workSitesNone)}</p>
    );
  } else {
    body = (
      <ul className="flex flex-col gap-1">
        {sites.items.map((site) => (
          <li key={site.id}>
            <label className="flex min-h-touch items-center gap-2">
              <input
                checked={chosen.includes(site.id)}
                className="size-5 shrink-0"
                onChange={(event) => {
                  onChange(
                    event.target.checked
                      ? [...chosen, site.id]
                      : chosen.filter((item) => item !== site.id),
                  );
                }}
                type="checkbox"
              />
              {siteLabel(t, site)}
            </label>
          </li>
        ))}
      </ul>
    );
  }

  return (
    <fieldset
      aria-describedby={error ? errorId : undefined}
      className="flex flex-col gap-2"
      id={ids.workSiteIds}
      tabIndex={-1}
    >
      <legend className="mb-1 text-label font-medium">
        {t(($) => $.page.authority.scope.workSites)}
      </legend>
      <p className="text-note text-muted-foreground">
        {t(($) => $.page.authority.scope.workSitesHelp)}
      </p>
      {body}
      {error && (
        <p className="flex items-center gap-1 text-label text-status-danger" id={errorId}>
          <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
          {error}
        </p>
      )}
    </fieldset>
  );
}

/** The reason of RF-AUT-005 and the reference (the number of the file or of the order), both obligatory (RF-AUT-005 CA1). */
function ReasonStep({
  form,
  reasonError: error,
  referenceError,
}: {
  form: UseFormReturn<ExportValues>;
  reasonError?: string;
  referenceError?: string;
}) {
  const { t } = useTranslation();
  const errorId = `${ids.reasonCode}-error`;
  return (
    <>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.authority.reason.intro)}</p>
      <fieldset
        aria-describedby={error ? errorId : undefined}
        className="flex flex-col gap-1"
        id={ids.reasonCode}
        tabIndex={-1}
      >
        <legend className="mb-1 text-label font-medium">
          {t(($) => $.page.authority.reason.reason)}
          <span className="text-muted-foreground"> {t(($) => $.form.required)}</span>
        </legend>
        {REASONS.map((reason) => (
          <label className="flex min-h-touch items-center gap-2" key={reason}>
            <input
              className="size-5 shrink-0"
              type="radio"
              value={reason}
              {...form.register('reasonCode')}
            />
            {t(($) => $.page.authority.reason.reasons[reason])}
          </label>
        ))}
        {error && (
          <p className="flex items-center gap-1 text-label text-status-danger" id={errorId}>
            <CircleAlert aria-hidden="true" className="size-4 shrink-0" />
            {error}
          </p>
        )}
      </fieldset>
      <FormField
        description={t(($) => $.page.authority.reason.referenceHelp, { max: REFERENCE_MAX })}
        error={referenceError}
        id={ids.reference}
        label={t(($) => $.page.authority.reason.reference)}
        required
      >
        {(control) => (
          <input
            autoComplete="off"
            className={controlClasses}
            maxLength={REFERENCE_MAX}
            {...control}
            {...form.register('reference')}
          />
        )}
      </FormField>
    </>
  );
}

/**
 * The fourth step: what the request covers, as the person chose it, with a way back to each step. SUPUESTO: no counts of workers or days (UX-075 shows
 * "1,240 trabajadores · ~27,000 jornadas …"), because 07 has no endpoint that previews them; the summary shows the scope chosen instead.
 */
function Summary({
  values,
  employers,
  sites,
  goTo,
}: {
  values: ExportValues;
  employers: readonly EmployerView[];
  sites: readonly WorkSiteView[];
  goTo: (index: number) => void;
}) {
  const { t } = useTranslation();
  const unknown = t(($) => $.page.authority.summary.unknownName);
  const employer = employers.find((item) => item.id === values.employerId);
  const reason = values.reasonCode;
  const sensitive = [
    ...(values.includeCoordinates ? [t(($) => $.page.authority.summary.coordinates)] : []),
    ...(values.includeSelfies ? [t(($) => $.page.authority.summary.selfies)] : []),
  ];
  return (
    <>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.authority.summary.intro)}
      </p>
      <SummaryGroup
        change={t(($) => $.page.authority.summary.changeScope)}
        onChange={() => {
          goTo(STEPS.indexOf('scope'));
        }}
        title={t(($) => $.page.authority.steps.scope)}
      >
        <Item term={t(($) => $.page.authority.summary.employer)}>
          {employer === undefined ? unknown : employerLabel(t, employer)}
        </Item>
        <Item term={t(($) => $.page.authority.summary.workSites)}>
          {values.workSiteIds.length === 0 ? (
            t(($) => $.page.authority.summary.allWorkSites)
          ) : (
            <ul>
              {values.workSiteIds.map((id) => {
                const site = sites.find((item) => item.id === id);
                return <li key={id}>{site === undefined ? unknown : siteLabel(t, site)}</li>;
              })}
            </ul>
          )}
        </Item>
        <Item term={t(($) => $.page.authority.summary.workers)}>
          {values.workers.length === 0 ? (
            t(($) => $.page.authority.summary.allWorkers)
          ) : (
            <ul>
              {values.workers.map((worker) => (
                <li key={worker.id}>
                  {worker.terminated
                    ? `${worker.label} · ${t(($) => $.page.authority.workers.terminated)}`
                    : worker.label}
                </li>
              ))}
            </ul>
          )}
        </Item>
        <Item term={t(($) => $.page.authority.summary.period)}>
          {t(($) => $.page.authority.summary.periodValue, {
            from: formatLocalDate(values.from),
            to: formatLocalDate(values.to),
          })}
        </Item>
      </SummaryGroup>
      <SummaryGroup
        change={t(($) => $.page.authority.summary.changeContent)}
        onChange={() => {
          goTo(STEPS.indexOf('content'));
        }}
        title={t(($) => $.page.authority.steps.content)}
      >
        <Item term={t(($) => $.page.authority.summary.template)}>
          {t(($) => $.page.authority.content.templateCurrent)}
        </Item>
        <Item term={t(($) => $.page.authority.summary.sensitive)}>
          {sensitive.length === 0
            ? t(($) => $.page.authority.summary.noSensitive)
            : new Intl.ListFormat('es-MX', { type: 'conjunction' }).format(sensitive)}
        </Item>
        {sensitive.length > 0 && (
          <Item term={t(($) => $.page.authority.summary.justification)}>
            <span className="break-words whitespace-pre-wrap">
              {values.sensitiveJustification.trim()}
            </span>
          </Item>
        )}
      </SummaryGroup>
      <SummaryGroup
        change={t(($) => $.page.authority.summary.changeReason)}
        onChange={() => {
          goTo(STEPS.indexOf('reason'));
        }}
        title={t(($) => $.page.authority.steps.reason)}
      >
        <Item term={t(($) => $.page.authority.summary.reason)}>
          {isReason(reason) ? t(($) => $.page.authority.reason.reasons[reason]) : unknown}
        </Item>
        <Item term={t(($) => $.page.authority.summary.reference)}>
          <span className="break-words">{values.reference.trim()}</span>
        </Item>
      </SummaryGroup>
    </>
  );
}

function SummaryGroup({
  title,
  change,
  onChange,
  children,
}: {
  title: string;
  change: string;
  onChange: () => void;
  children: ReactNode;
}) {
  const headingId = useId();
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-2 rounded-card border border-border p-4"
    >
      <h3 className="font-semibold" id={headingId}>
        {title}
      </h3>
      <dl className="grid gap-x-4 gap-y-2 sm:grid-cols-[12rem_1fr]">{children}</dl>
      <div>
        <Button onClick={onChange} variant="outline">
          {change}
        </Button>
      </div>
    </section>
  );
}

function Item({ term, children }: { term: string; children: ReactNode }) {
  return (
    <>
      <dt className="font-medium">{term}</dt>
      <dd>{children}</dd>
    </>
  );
}

/** A refusal of the API that is not about one field: what happened, in words, and what to do. */
function FailureNotice({ failure, onScope }: { failure: Failure; onScope: () => void }) {
  const { t } = useTranslation();
  if (failure.kind === 'other') {
    return <ErrorState supportCode={failure.problem.supportCode} />;
  }

  const words = {
    forbidden: {
      title: t(($) => $.page.authority.failure.forbidden.title),
      body: t(($) => $.page.authority.failure.forbidden.body),
    },
    notFound: {
      title: t(($) => $.page.authority.failure.notFound.title),
      body: t(($) => $.page.authority.failure.notFound.body),
    },
    rateLimited: {
      title: t(($) => $.page.authority.failure.rateLimited.title),
      body: t(($) => $.page.authority.failure.rateLimited.body),
    },
    conflict: {
      title: t(($) => $.page.authority.failure.conflict.title),
      body: t(($) => $.page.authority.failure.conflict.body),
    },
    applied: {
      title: t(($) => $.page.authority.failure.applied.title),
      body: t(($) => $.page.authority.failure.applied.body),
    },
    offline: {
      title: t(($) => $.page.authority.failure.offline.title),
      body: t(($) => $.page.authority.failure.offline.body),
    },
  }[failure.kind];
  return (
    <div
      className="flex flex-col gap-2 rounded-card border border-status-danger bg-status-danger-background p-4 text-status-danger"
      role="alert"
    >
      <h3 className="flex items-center gap-2 font-semibold">
        <CircleAlert aria-hidden="true" className="size-5 shrink-0" />
        {words.title}
      </h3>
      <p className="max-w-prose">{words.body}</p>
      {(failure.kind === 'forbidden' || failure.kind === 'notFound') && (
        <div>
          <Button onClick={onScope} variant="outline">
            {t(($) => $.page.authority.failure.backToScope)}
          </Button>
        </div>
      )}
      {failure.kind === 'applied' && (
        <p>
          <Link className="underline underline-offset-4" to={DOWNLOADS_PATH}>
            {t(($) => $.page.authority.failure.applied.link)}
          </Link>
        </p>
      )}
    </div>
  );
}

function stepName(t: Translate, step: Step): string {
  switch (step) {
    case 'scope':
      return t(($) => $.page.authority.steps.scope);
    case 'content':
      return t(($) => $.page.authority.steps.content);
    case 'reason':
      return t(($) => $.page.authority.steps.reason);
    case 'summary':
      return t(($) => $.page.authority.steps.summary);
  }
}

function employerLabel(t: Translate, employer: EmployerView): string {
  return employer.status === 'Active'
    ? employer.legalName
    : t(($) => $.page.authority.scope.employerInactive, { name: employer.legalName });
}

function siteLabel(t: Translate, site: WorkSiteView): string {
  return site.status === 'Active'
    ? site.name
    : t(($) => $.page.authority.scope.workSiteInactive, { name: site.name });
}

/** The message of each rule of the wizard, the same words the API answers with (AuthorityExportRequests, 29b). */
function ruleMessage(t: Translate, rule: Rule): string {
  switch (rule) {
    case 'employerRequired':
      return t(($) => $.page.authority.scope.employerError);
    case 'workSitesTooMany':
      return t(($) => $.page.authority.scope.workSitesTooMany, { max: WORK_SITES_MAX });
    case 'workersTooMany':
      return t(($) => $.page.authority.workers.tooMany, { max: EMPLOYEES_MAX });
    case 'fromRequired':
      return t(($) => $.page.authority.scope.fromError);
    case 'toRequired':
      return t(($) => $.page.authority.scope.toError);
    case 'toBeforeFrom':
      return t(($) => $.page.authority.scope.toBeforeFrom);
    case 'toAfterToday':
      return t(($) => $.page.authority.scope.toAfterToday);
    case 'justificationRequired':
      return t(($) => $.page.authority.content.justificationError);
    case 'justificationTooLong':
      return t(($) => $.page.authority.content.justificationTooLong, { max: JUSTIFICATION_MAX });
    case 'reasonRequired':
      return t(($) => $.page.authority.reason.reasonError);
    case 'referenceRequired':
      return t(($) => $.page.authority.reason.referenceError);
    case 'referenceTooLong':
      return t(($) => $.page.authority.reason.referenceTooLong, { max: REFERENCE_MAX });
  }
}
