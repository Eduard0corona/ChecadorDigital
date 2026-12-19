import {
  approvalDelegationsCreate,
  getApprovalDelegationsListQueryKey,
  type ApiProblem,
  type ApprovalDelegationDraft,
  type ApprovalDelegationView,
} from '@jornada/api-client';
import { Button, FormErrorSummary, FormField, controlClasses, zodResolver } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useId, useMemo, useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { z } from 'zod';
import {
  mayHaveArrived,
  sameKeyConflict,
  useIdempotencyKey,
  withIdempotencyKey,
} from '../../app/idempotency';
import { ReauthNotice } from '../network/ReauthNotice';
import { serverToday } from '../policies/group';
import { WorkerSearch } from '../policies/WorkerSearch';
import { Messages } from '../schedules/NewSchedulePage';
import {
  DELEGATIONS,
  SUBJECT_KINDS,
  orderedKinds,
  partyName,
  type DelegationCreated,
} from './delegation';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  whose: 'delegacion-de-quien',
  delegatorSearch: 'delegacion-buscar-jefe',
  delegatorEmployeeId: 'delegacion-jefe',
  delegateSearch: 'delegacion-buscar-delegado',
  delegateEmployeeId: 'delegacion-delegado',
  startDate: 'delegacion-primer-dia',
  endDate: 'delegacion-ultimo-dia',
  subjectKinds: 'delegacion-tipos',
  reassignPending: 'delegacion-pendientes',
} as const;

/** The fields that may carry an error, in the order of the page: the summary lists them so, and the focus goes to the first. */
const FIELDS = [
  'whose',
  'delegatorEmployeeId',
  'delegateEmployeeId',
  'startDate',
  'endDate',
  'subjectKinds',
] as const;

type Field = (typeof FIELDS)[number];

/**
 * The field of an error of the API (07 §1.3: `errors` by the names of the body). Without a delegator the API reads the own record of the person, and
 * its error (no record) is about whose approvals they are.
 */
function fieldOf(path: string, mine: boolean): Field | null {
  if (path === 'delegatorEmployeeId') {
    return mine ? 'whose' : 'delegatorEmployeeId';
  }

  return path === 'delegateEmployeeId' ||
    path === 'startDate' ||
    path === 'endDate' ||
    path === 'subjectKinds'
    ? path
    : null;
}

/**
 * Why the API did not register it, as the page says it (07: 401, 403, 404, 409 `ApprovalDelegationOverlap` and `InvalidStateTransition`; 07 §1.4: the
 * same key still running; no answer or a 5xx, which may have registered it). A 400 with its fields goes to the fields.
 */
type Refusal =
  'session' | 'forbidden' | 'notFound' | 'overlap' | 'inactive' | 'running' | 'unknown' | 'other';

function refusalOf(error: ApiProblem): Refusal {
  if (error.status === 401) {
    return 'session';
  }

  if (sameKeyConflict(error) === 'running') {
    return 'running';
  }

  if (mayHaveArrived(error)) {
    return 'unknown';
  }

  if (error.status === 403 || error.status === 404) {
    return error.status === 403 ? 'forbidden' : 'notFound';
  }

  if (error.code === 'ApprovalDelegationOverlap') {
    return 'overlap';
  }

  return error.code === 'InvalidStateTransition' ? 'inactive' : 'other';
}

/** The same body goes again with the same key (07 §1.4): the first may still be running, or may have gone through with its answer lost. */
const keepsAttempt = (refusal: Refusal) => refusal === 'running' || refusal === 'unknown';

interface Refused {
  refusal: Refusal;
  draft: ApprovalDelegationDraft;
  supportCode: string | null;
}

/**
 * UX-094, "Delegaciones", a new one (RN-202, RF-ADM-010; BLK-F2-004 part 4g-2; 07: POST /approval-delegations): the approvals of the person or of a
 * manager of their scope, found by name or number (07: GET /employees, which asks for Organization.Manage: HR and the administrator, PA-F2-004-32), who
 * decides in their place, the first and the last day (both included, local dates sent as written: the API decides "today" in the zone of the work
 * site of the manager), the kinds (at least one) and whether the pending ones go too. The form only repeats the checks of the API (someone else, the
 * last day not before the first, the fields given); the API checks the rest.
 *
 * The answers, as the end of part 4g-1 (`SUPUESTO` 100 and 101 of the note, 121 and 122 for this form): a 201 goes back to the list, which says it in
 * its live region with the focus; a 400 places each error under its field, with the focus on the first; any other answer is said in an `alert`, with
 * the focus on the result. An answer that was lost or a first request still running keeps the key, and "Intentar de nuevo" sends the same body again;
 * any other answer is final, and the next request takes a new key.
 */
export function NewDelegationPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const keys = useIdempotencyKey();
  const [refused, setRefused] = useState<Refused | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const resultRef = useRef<HTMLParagraphElement>(null);
  const schema = useMemo(
    () =>
      z
        .object({
          whose: z.string().nullable(),
          delegatorEmployeeId: z.string(),
          delegateEmployeeId: z.string(),
          startDate: z.string(),
          endDate: z.string(),
          subjectKinds: z.array(z.string()),
          reassignPending: z.boolean(),
        })
        .superRefine((values, context) => {
          const issue = (path: Field, message: string) => {
            context.addIssue({ code: 'custom', path: [path], message });
          };
          const other = values.whose === 'other';
          if (values.whose !== 'mine' && !other) {
            issue(
              'whose',
              t(($) => $.page.structure.delegations.form.whoseError),
            );
          }

          if (other && values.delegatorEmployeeId === '') {
            issue(
              'delegatorEmployeeId',
              t(($) => $.page.structure.delegations.form.delegatorError),
            );
          }

          if (values.delegateEmployeeId === '') {
            issue(
              'delegateEmployeeId',
              t(($) => $.page.structure.delegations.form.delegateError),
            );
          } else if (other && values.delegateEmployeeId === values.delegatorEmployeeId) {
            issue(
              'delegateEmployeeId',
              t(($) => $.page.structure.delegations.form.self),
            );
          }

          if (!DATE.test(values.startDate)) {
            issue(
              'startDate',
              t(($) => $.page.structure.delegations.form.startDateError),
            );
          }

          if (!DATE.test(values.endDate)) {
            issue(
              'endDate',
              t(($) => $.page.structure.delegations.form.endDateError),
            );
          } else if (DATE.test(values.startDate) && values.endDate < values.startDate) {
            issue(
              'endDate',
              t(($) => $.page.structure.delegations.form.endBeforeStart),
            );
          }

          if (orderedKinds(values.subjectKinds).length === 0) {
            issue(
              'subjectKinds',
              t(($) => $.page.structure.delegations.form.kindsError),
            );
          }
        }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      whose: '',
      delegatorEmployeeId: '',
      delegateEmployeeId: '',
      startDate: serverToday(),
      endDate: '',
      subjectKinds: [],
      reassignPending: false,
    },
  });
  const whose = useWatch({ control: form.control, name: 'whose' });
  const delegatorEmployeeId = useWatch({ control: form.control, name: 'delegatorEmployeeId' });
  const delegateEmployeeId = useWatch({ control: form.control, name: 'delegateEmployeeId' });

  /** Back to the list, which reads it again and says what happened. */
  const leave = async (created: DelegationCreated) => {
    await queryClient.invalidateQueries({ queryKey: getApprovalDelegationsListQueryKey() });
    await navigate(DELEGATIONS, { state: { delegationCreated: created } });
  };

  /** Each error of a 400 under its field, with the focus on the first of the page; false when none names a field of the form. */
  const place = (error: ApiProblem, draft: ApprovalDelegationDraft) => {
    const placed: { field: Field; message: string }[] = [];
    const rest: string[] = [];
    for (const [path, messages] of Object.entries(error.problem.errors ?? {})) {
      const field = fieldOf(path, draft.delegatorEmployeeId === null);
      if (field === null) {
        rest.push(...messages);
      } else {
        placed.push({ field, message: messages.join(' ') });
      }
    }

    placed.sort((a, b) => FIELDS.indexOf(a.field) - FIELDS.indexOf(b.field));
    placed.forEach(({ field, message }, index) => {
      form.setError(field, { message }, { shouldFocus: index === 0 });
    });
    setGeneral(rest);
    return placed.length > 0;
  };

  const create = useMutation<ApprovalDelegationView, ApiProblem, ApprovalDelegationDraft>({
    mutationFn: (draft) => approvalDelegationsCreate(draft, withIdempotencyKey(keys(draft))),
    onMutate: () => {
      setRefused(null);
      setGeneral([]);
    },
    onSuccess: (created) =>
      leave({
        delegator: partyName(t, created.delegator),
        delegate: partyName(t, created.delegate),
      }),
    onError: async (error, draft) => {
      if (sameKeyConflict(error) === 'applied') {
        // Registered already and its answer lost (07 §1.4): not an error; the list read again shows it.
        await leave({ before: true });
        return;
      }

      if (error.status === 400 && place(error, draft)) {
        keys.reset();
        return;
      }

      const refusal = refusalOf(error);
      if (!keepsAttempt(refusal)) {
        keys.reset();
      }

      setRefused({
        refusal,
        draft,
        supportCode: refusal === 'other' || refusal === 'unknown' ? error.supportCode : null,
      });
      // The button that sent it was disabled meanwhile: the focus goes to the result, where the answer is said (WCAG 2.4.3).
      resultRef.current?.focus();
    },
  });

  const errors = form.formState.errors;
  // The search of the manager is on the page only for the approvals of another manager: so is its error.
  const shown = FIELDS.filter((field) => field !== 'delegatorEmployeeId' || whose === 'other');
  const summary =
    form.formState.submitCount > 0
      ? shown.flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];
  const whoseError = errors.whose?.message;
  const kindsError = errors.subjectKinds?.message;
  const required = t(($) => $.form.required);
  const retry = (draft: ApprovalDelegationDraft) => {
    // The button goes with the failure it retries: the focus waits in the result, where the answer is said.
    resultRef.current?.focus();
    create.mutate(draft);
  };

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.structure.delegations.form.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.structure.delegations.form.intro)}
      </p>
      <p className="max-w-prose rounded-card border border-border p-4">
        {t(($) => $.page.structure.delegations.notApplied)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            create.mutate({
              delegatorEmployeeId: values.whose === 'mine' ? null : values.delegatorEmployeeId,
              delegateEmployeeId: values.delegateEmployeeId,
              startDate: values.startDate,
              endDate: values.endDate,
              subjectKinds: orderedKinds(values.subjectKinds),
              reassignPending: values.reassignPending,
            });
          })(event)
        }
      >
        <fieldset className="flex flex-col gap-2" id={ids.whose} tabIndex={-1}>
          <legend className="mb-2 text-label font-medium">
            {t(($) => $.page.structure.delegations.form.whose)}
            <span className="text-muted-foreground"> {required}</span>
          </legend>
          {(['mine', 'other'] as const).map((choice) => (
            <label className="flex min-h-touch items-center gap-2" key={choice}>
              <input
                aria-describedby={whoseError ? `${ids.whose}-error` : undefined}
                className="size-5"
                type="radio"
                value={choice}
                {...form.register('whose', {
                  onChange: (event: { target: { value: string } }) => {
                    // The search of the manager leaves the page with "Las mías" and comes back empty: so does its choice, never sent unseen.
                    if (event.target.value !== 'other') {
                      form.setValue('delegatorEmployeeId', '');
                      form.clearErrors('delegatorEmployeeId');
                    }
                  },
                })}
              />
              {t(($) => $.page.structure.delegations.form[choice])}
            </label>
          ))}
          <Messages id={`${ids.whose}-error`} messages={whoseError ? [whoseError] : []} />
        </fieldset>
        {whose === 'other' && (
          <WorkerSearch
            error={errors.delegatorEmployeeId?.message}
            ids={{ search: ids.delegatorSearch, results: ids.delegatorEmployeeId }}
            labels={{
              search: t(($) => $.page.structure.delegations.form.delegatorSearch),
              results: t(($) => $.page.structure.delegations.form.delegatorResults),
            }}
            onSelect={() => undefined}
            radio={form.register('delegatorEmployeeId')}
            selected={delegatorEmployeeId}
          />
        )}
        <WorkerSearch
          error={errors.delegateEmployeeId?.message}
          ids={{ search: ids.delegateSearch, results: ids.delegateEmployeeId }}
          labels={{
            search: t(($) => $.page.structure.delegations.form.delegateSearch),
            results: t(($) => $.page.structure.delegations.form.delegateResults),
          }}
          onSelect={() => undefined}
          radio={form.register('delegateEmployeeId')}
          selected={delegateEmployeeId}
        />
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            description={t(($) => $.page.structure.delegations.form.startDateHelp)}
            error={errors.startDate?.message}
            id={ids.startDate}
            label={t(($) => $.page.structure.delegations.form.startDate)}
            required
          >
            {(control) => (
              <input
                className={controlClasses}
                type="date"
                {...control}
                {...form.register('startDate')}
              />
            )}
          </FormField>
          <FormField
            description={t(($) => $.page.structure.delegations.form.endDateHelp)}
            error={errors.endDate?.message}
            id={ids.endDate}
            label={t(($) => $.page.structure.delegations.form.endDate)}
            required
          >
            {(control) => (
              <input
                className={controlClasses}
                type="date"
                {...control}
                {...form.register('endDate')}
              />
            )}
          </FormField>
        </div>
        <fieldset className="flex flex-col gap-2" id={ids.subjectKinds} tabIndex={-1}>
          <legend className="mb-2 text-label font-medium">
            {t(($) => $.page.structure.delegations.form.kinds)}
            <span className="text-muted-foreground"> {required}</span>
          </legend>
          <div className="grid gap-x-4 sm:grid-cols-2">
            {SUBJECT_KINDS.map((kind) => (
              <label className="flex min-h-touch items-center gap-2" key={kind}>
                <input
                  aria-describedby={kindsError ? `${ids.subjectKinds}-error` : undefined}
                  aria-invalid={kindsError !== undefined}
                  className="size-5"
                  type="checkbox"
                  value={kind}
                  {...form.register('subjectKinds')}
                />
                {t(($) => $.page.structure.delegations.kinds[kind])}
              </label>
            ))}
          </div>
          <Messages id={`${ids.subjectKinds}-error`} messages={kindsError ? [kindsError] : []} />
        </fieldset>
        <div className="flex flex-col gap-1">
          <label className="flex min-h-touch items-center gap-2" htmlFor={ids.reassignPending}>
            <input
              aria-describedby={`${ids.reassignPending}-description`}
              className="size-5"
              id={ids.reassignPending}
              type="checkbox"
              {...form.register('reassignPending')}
            />
            {t(($) => $.page.structure.delegations.form.pending)}
          </label>
          <p className="text-note text-muted-foreground" id={`${ids.reassignPending}-description`}>
            {t(($) => $.page.structure.delegations.form.pendingHelp)}
          </p>
        </div>
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={create.isPending} disabled={create.isPending} type="submit">
            {t(($) => $.page.structure.delegations.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={DELEGATIONS}>{t(($) => $.page.structure.delegations.form.cancel)}</Link>
          </Button>
        </div>
        <p
          aria-label={t(($) => $.page.structure.delegations.form.resultLabel)}
          className="max-w-prose"
          ref={resultRef}
          role="status"
          tabIndex={-1}
        >
          {create.isPending ? t(($) => $.page.structure.delegations.form.sending) : ''}
        </p>
        {refused !== null && <RefusedNotice onRetry={retry} refused={refused} />}
      </form>
    </section>
  );
}

/** Why the API did not register it, in an `alert`: the way to sign in again, or the reason, with "Intentar de nuevo" when the same body may go again. */
function RefusedNotice({
  refused,
  onRetry,
}: {
  refused: Refused;
  onRetry: (draft: ApprovalDelegationDraft) => void;
}) {
  const { t } = useTranslation();
  const { refusal, draft, supportCode } = refused;
  if (refusal === 'session') {
    return (
      <div className="rounded-card border border-border p-4">
        <ReauthNotice
          expired
          sessionEnded
          texts={{
            title: t(($) => $.page.structure.delegations.session.title),
            body: t(($) => $.page.structure.delegations.session.body),
            expired: t(($) => $.page.structure.delegations.session.body),
            action: t(($) => $.page.structure.delegations.session.action),
          }}
        />
      </div>
    );
  }

  return (
    <div
      className="flex max-w-prose flex-col gap-3 rounded-card border border-destructive p-4"
      role="alert"
    >
      <p>
        {t(($) => $.page.structure.delegations.form.refused[refusal])}
        {supportCode !== null && (
          <span className="block text-note tabular-nums">
            {t(($) => $.state.error.supportCode, { code: supportCode })}
          </span>
        )}
      </p>
      {keepsAttempt(refusal) && (
        <div>
          <Button
            onClick={() => {
              onRetry(draft);
            }}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.structure.delegations.form.retry)}
          </Button>
        </div>
      )}
    </div>
  );
}
