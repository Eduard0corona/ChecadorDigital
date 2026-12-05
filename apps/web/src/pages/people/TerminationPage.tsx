import {
  employeesTerminate,
  getEmployeeAssignmentsListQueryKey,
  getEmployeesGetQueryKey,
  type ApiProblem,
  type EmployeeView,
  type EmploymentChangeView,
  type TerminationDraft,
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
import { useMutation, useQueryClient, type Query } from '@tanstack/react-query';
import { ArrowLeft } from 'lucide-react';
import { useId, useMemo, useState, type ReactNode } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import {
  TERMINATION_REASONS,
  isTerminationReason,
  movesPath,
  useAssignments,
  useEmployee,
  type TerminatedState,
} from './person';
import { DATE } from './personFields';

/** The fields of the form, in the order they are shown (and listed in the summary of errors), with the names of the API. */
const FIELDS = ['terminationDate', 'reasonCode'] as const;
type Field = (typeof FIELDS)[number];

const isField = (value: string): value is Field => (FIELDS as readonly string[]).includes(value);

const idOf = (field: Field) => `baja-${field}`;

/** What the API answered to a termination that the form shows in its place. */
type Failure =
  | { kind: 'already' }
  | { kind: 'busy' }
  | { kind: 'notFound' }
  | { kind: 'other'; problem: ApiProblem };

/**
 * Whether a query reads a worker or something a termination changes: the workers (their record, list, adscriptions and managers) and the teams (their
 * members). The keys of the client are the paths of the API.
 */
const touchedByTermination = (query: Query) => {
  const [path] = query.queryKey;
  return (
    typeof path === 'string' &&
    (path.startsWith('/api/v1/employees') || path.startsWith('/api/v1/teams'))
  );
};

function Page({
  name,
  employeeId,
  children,
}: {
  name?: string;
  employeeId: string;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <div>
        <Link
          className="inline-flex min-h-touch items-center gap-1 text-primary underline underline-offset-4"
          to={movesPath(employeeId)}
        >
          <ArrowLeft aria-hidden="true" className="size-4" />
          {t(($) => $.page.people.termination.back)}
        </Link>
      </div>
      <h1 className="text-title font-semibold" id={headingId}>
        {name === undefined
          ? t(($) => $.page.people.termination.titleNoName)
          : t(($) => $.page.people.termination.title, { name })}
      </h1>
      {children}
    </section>
  );
}

/**
 * UX-078, "Movimientos": the termination of a worker with their last day worked and a reason (RF-ADM-015; 07: POST /employees/{employeeId}/terminate,
 * with its Idempotency-Key). The API closes the relation that day and the adscription, the teams and the direct managers the day after; a termination
 * is neither moved nor repeated, so the page says what follows before it is sent. It asks for Organization.Manage, and the API keeps to the scope.
 */
export function TerminationPage() {
  const { t } = useTranslation();
  const { employeeId = '' } = useParams();
  const employee = useEmployee(employeeId);
  const history = useAssignments(employeeId);

  if (employee.isPending || history.isPending) {
    return (
      <Page employeeId={employeeId}>
        <LoadingRows />
      </Page>
    );
  }

  if (employee.isError || history.isError) {
    const failed = employee.isError ? employee : history;
    return (
      <Page employeeId={employeeId}>
        {failed.error?.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.record.notFound)}
          </p>
        ) : failed.error?.status === 403 ? (
          <ErrorState
            body={t(($) => $.page.people.record.forbidden.body)}
            supportCode={failed.error.supportCode}
            title={t(($) => $.page.people.record.forbidden.title)}
          />
        ) : (
          <ErrorState
            onRetry={() => void failed.refetch()}
            supportCode={failed.error?.supportCode}
          />
        )}
      </Page>
    );
  }

  const worker = employee.data;
  const { employment } = worker;
  if (employment === null) {
    return (
      <Page employeeId={employeeId} name={worker.displayName}>
        <p className="rounded-card border border-border p-4" role="alert">
          {t(($) => $.page.people.termination.noEmployment)}
        </p>
      </Page>
    );
  }

  if (employment.terminationDate !== null) {
    return (
      <Page employeeId={employeeId} name={worker.displayName}>
        <p className="rounded-card border border-border p-4" role="alert">
          {t(($) => $.page.people.termination.already, {
            date: formatLocalDate(employment.terminationDate),
          })}
        </p>
      </Page>
    );
  }

  // The termination goes on the day of the hire or of the start of the adscription without end, or later: the history is never rewritten.
  const open = history.data.items.find((item) => item.validTo === null) ?? null;
  const earliest =
    open !== null && open.validFrom > employment.hireDate ? open.validFrom : employment.hireDate;
  return (
    <Page employeeId={employeeId} name={worker.displayName}>
      <TerminationForm earliest={earliest} employee={worker} key={worker.etag} />
    </Page>
  );
}

function TerminationForm({ employee, earliest }: { employee: EmployeeView; earliest: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);

  const schema = useMemo(
    () =>
      z.object({
        terminationDate: z
          .string()
          .regex(
            DATE,
            t(($) => $.page.people.termination.lastDayError),
          )
          .refine(
            (value) => value >= earliest,
            t(($) => $.page.people.termination.lastDayBefore, {
              date: formatLocalDate(earliest),
            }),
          ),
        reasonCode: z.string().refine(
          isTerminationReason,
          t(($) => $.page.people.termination.reasonError),
        ),
      }),
    [t, earliest],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { terminationDate: '', reasonCode: '' },
  });
  const chosen = useWatch({ control: form.control, name: 'terminationDate' });
  // What follows is said with the days it happens on once the day is a date the API would take.
  const lastDay = DATE.test(chosen) && chosen >= earliest ? chosen : null;

  const keyFor = useIdempotencyKey();
  const terminate = useMutation<EmploymentChangeView, ApiProblem, TerminationDraft>({
    mutationFn: (draft) =>
      employeesTerminate(employee.id, draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (saved, draft) => {
      // The termination ends the adscription, the teams and the managers of the worker and of their reports: whatever read them reads them again.
      await queryClient.invalidateQueries({ predicate: touchedByTermination });
      const state: TerminatedState = {
        terminated: { lastDay: saved.employment.terminationDate ?? draft.terminationDate ?? '' },
      };
      await navigate(movesPath(employee.id), { state });
    },
    onError: async (error) => {
      if (error.code === 'InvalidStateTransition') {
        setFailure({ kind: 'already' });
        await queryClient.invalidateQueries({ queryKey: getEmployeesGetQueryKey(employee.id) });
        return;
      }

      if (error.code === 'EffectiveDateConflict') {
        form.setError(
          'terminationDate',
          { message: t(($) => $.page.people.termination.dateConflict) },
          { shouldFocus: true },
        );
        // The adscription changed meanwhile: reading it again gives the first day a termination may go on.
        await Promise.all([
          queryClient.invalidateQueries({
            queryKey: getEmployeeAssignmentsListQueryKey(employee.id),
          }),
          queryClient.invalidateQueries({ queryKey: getEmployeesGetQueryKey(employee.id) }),
        ]);
        return;
      }

      if (error.code === 'ManagerTreeBusy') {
        setFailure({ kind: 'busy' });
        return;
      }

      if (error.status === 404) {
        setFailure({ kind: 'notFound' });
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      let first = true;
      for (const [path, messages] of Object.entries(errors)) {
        if (isField(path)) {
          form.setError(path, { message: messages.join(' ') }, { shouldFocus: first });
          first = false;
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

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? FIELDS.flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: idOf(field), message }] : [];
        })
      : [];

  return (
    <>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.people.termination.intro)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            terminate.mutate({
              terminationDate: values.terminationDate,
              reasonCode: values.reasonCode,
            });
          })(event)
        }
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            description={t(($) => $.page.people.termination.lastDayHelp, {
              date: formatLocalDate(earliest),
            })}
            error={errors.terminationDate?.message}
            id={idOf('terminationDate')}
            label={t(($) => $.page.people.termination.lastDay)}
            required
          >
            {(control) => (
              <input
                className={controlClasses}
                type="date"
                {...control}
                {...form.register('terminationDate')}
              />
            )}
          </FormField>
          <FormField
            description={t(($) => $.page.people.termination.reasonHelp)}
            error={errors.reasonCode?.message}
            id={idOf('reasonCode')}
            label={t(($) => $.page.people.termination.reason)}
            required
          >
            {(control) => (
              <select className={controlClasses} {...control} {...form.register('reasonCode')}>
                <option value="">{t(($) => $.page.people.termination.reasonPlaceholder)}</option>
                {TERMINATION_REASONS.map((reason) => (
                  <option key={reason} value={reason}>
                    {t(($) => $.page.people.termination.reasons[reason])}
                  </option>
                ))}
              </select>
            )}
          </FormField>
        </div>
        <Consequences lastDay={lastDay} />
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button
            aria-busy={terminate.isPending}
            disabled={terminate.isPending}
            type="submit"
            variant="destructive"
          >
            {t(($) => $.page.people.termination.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={movesPath(employee.id)}>{t(($) => $.page.people.termination.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'already' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.termination.alreadyMeanwhile)}
          </p>
        )}
        {failure?.kind === 'busy' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.termination.busy)}
          </p>
        )}
        {failure?.kind === 'notFound' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.record.notFound)}
          </p>
        )}
        {failure?.kind === 'other' &&
          (failure.problem.status === 403 ? (
            <ErrorState
              body={t(($) => $.page.people.record.forbidden.body)}
              supportCode={failure.problem.supportCode}
              title={t(($) => $.page.people.record.forbidden.title)}
            />
          ) : (
            <ErrorState supportCode={failure.problem.supportCode} />
          ))}
      </form>
    </>
  );
}

/**
 * What a termination does, with its days (UX-078, "Acciones de baja"): only what the system does today. Revoking the access to the app and the kiosk,
 * unlinking the phone, cancelling the future requests, the proportional vacation and the record of the workdays arrive with their blocks (see the note).
 */
function Consequences({ lastDay }: { lastDay: string | null }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section
      aria-labelledby={headingId}
      className="flex flex-col gap-2 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.people.termination.consequences.title)}
      </h2>
      {lastDay === null ? (
        <p>{t(($) => $.page.people.termination.consequences.pickDay)}</p>
      ) : (
        <ul className="flex list-disc flex-col gap-1 pl-5">
          <li>
            {t(($) => $.page.people.termination.consequences.punch, {
              date: formatLocalDate(addDays(lastDay, 1)),
            })}
          </li>
          <li>
            {t(($) => $.page.people.termination.consequences.ends, {
              date: formatLocalDate(lastDay),
            })}
          </li>
          <li>{t(($) => $.page.people.termination.consequences.scheduled)}</li>
          <li>
            {t(($) => $.page.people.termination.consequences.reports, {
              date: formatLocalDate(addDays(lastDay, 1)),
            })}
          </li>
          <li>{t(($) => $.page.people.termination.consequences.kept)}</li>
          <li>{t(($) => $.page.people.termination.consequences.final)}</li>
        </ul>
      )}
    </section>
  );
}
