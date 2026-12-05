import {
  employeeAssignmentsCreate,
  getDepartmentsListQueryKey,
  getEmployeeAssignmentsListQueryKey,
  getEmployeesGetQueryKey,
  getEmployeesListQueryKey,
  getWorkSitesListQueryKey,
  type ApiProblem,
  type AssignmentChangeDraft,
  type AssignmentView,
  type EmployeeView,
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
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft } from 'lucide-react';
import { useEffect, useId, useMemo, useState, type ReactNode } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { readWhole, useLeaveGoneChoice } from '../../app/choices';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useWorkSites } from '../employers/EmployerRegistrationsPage';
import { serverToday } from '../policies/group';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { buildTree, flatten, useAllDepartments } from '../structure/department';
import {
  POSITION_MAX,
  useAssignments,
  useEmployee,
  workPath,
  type AssignmentSavedState,
} from './person';
import { DATE } from './personFields';

/** The fields of the form, in the order they are shown (and listed in the summary of errors). */
const FIELDS = ['validFrom', 'workSiteId', 'departmentId', 'position'] as const;
type Field = (typeof FIELDS)[number];

const isField = (value: string): value is Field => (FIELDS as readonly string[]).includes(value);

const idOf = (field: Field) => `adscripcion-${field}`;

/** What the API answered to a save that the form shows in its place. */
type Failure = { kind: 'inactive' } | { kind: 'notFound' } | { kind: 'other'; problem: ApiProblem };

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
          to={workPath(employeeId)}
        >
          <ArrowLeft aria-hidden="true" className="size-4" />
          {t(($) => $.page.people.assignment.back)}
        </Link>
      </div>
      <h1 className="text-title font-semibold" id={headingId}>
        {name === undefined
          ? t(($) => $.page.people.assignment.titleNoName)
          : t(($) => $.page.people.assignment.title, { name })}
      </h1>
      {children}
    </section>
  );
}

/**
 * UX-078, "Laboral": the change of the work site, the department or the position of a worker from a day (07: POST /employees/{employeeId}/assignments,
 * with its Idempotency-Key). The API closes the adscription in force the day before and opens the new one: the history is never rewritten, so the day
 * goes after the first day of the one in force. It asks for Organization.Manage, and the API keeps to the scope of the person.
 */
export function AssignmentChangePage() {
  const { t } = useTranslation();
  const { employeeId = '' } = useParams();
  const employee = useEmployee(employeeId);
  const history = useAssignments(employeeId);
  // A 409 `EffectiveDateConflict` reads the history again; if someone changed it, the adscription open is another and the form mounts again for it.
  // What the person sent stays here, outside the form, so the new form keeps it and says on its day why it was refused.
  const [conflict, setConflict] = useState<ChangeValues | null>(null);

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

  // The adscription without end is the one a change closes: the one in force, or one that starts later.
  const open = history.data.items.find((item) => item.validTo === null) ?? null;
  const worker = employee.data;
  if (worker.status !== 'Active' || worker.employment === null || open === null) {
    return (
      <Page employeeId={employeeId} name={worker.displayName}>
        <p className="rounded-card border border-border p-4" role="alert">
          {t(($) => $.page.people.assignment.nothingOpen)}
        </p>
      </Page>
    );
  }

  return (
    <Page employeeId={employeeId} name={worker.displayName}>
      <ChangeForm
        conflict={conflict}
        employee={worker}
        key={open.id}
        onConflict={setConflict}
        open={open}
      />
    </Page>
  );
}

/** The values of the form of a change, as the person writes them. */
interface ChangeValues {
  validFrom: string;
  workSiteId: string;
  departmentId: string;
  position: string;
}

function ChangeForm({
  employee,
  open,
  conflict,
  onConflict,
}: {
  employee: EmployeeView;
  open: AssignmentView;
  /** What the person sent when the API answered 409 `EffectiveDateConflict`, kept by the page across a new reading of the history. */
  conflict: ChangeValues | null;
  onConflict: (values: ChangeValues) => void;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const employment = employee.employment;
  const employerId = employment?.employerId ?? '';
  const lastDay = employment?.terminationDate ?? null;
  const sites = useWorkSites();
  const departments = useAllDepartments();
  const today = serverToday();
  const firstDay = addDays(open.validFrom, 1);
  // The active work sites where the employer of the worker operates: the API refuses any other (409 EmployerNotAtWorkSite, O-3).
  const siteChoices = sites.items
    .filter((site) => site.status === 'Active' && site.employerIds.includes(employerId))
    .sort((a, b) => a.name.localeCompare(b.name, 'es-MX'));
  const departmentChoices = flatten(
    buildTree(departments.items.filter((item) => item.status === 'Active')),
  );

  const schema = useMemo(
    () =>
      z
        .object({
          validFrom: z
            .string()
            .regex(
              DATE,
              t(($) => $.page.people.assignment.validFromError),
            )
            .refine(
              (value) => value >= firstDay,
              t(($) => $.page.people.assignment.validFromAfter, {
                date: formatLocalDate(open.validFrom),
              }),
            )
            .refine(
              (value) => lastDay === null || value <= lastDay,
              t(($) => $.page.people.assignment.validFromTermination, {
                date: lastDay === null ? '' : formatLocalDate(lastDay),
              }),
            ),
          workSiteId: z.string().min(
            1,
            t(($) => $.page.people.form.workSiteError),
          ),
          departmentId: z.string(),
          position: z
            .string()
            .trim()
            .max(
              POSITION_MAX,
              t(($) => $.page.people.form.positionError),
            ),
        })
        .superRefine((values, context) => {
          // A new adscription equal to the one in force would only cut its history in two.
          if (
            values.workSiteId === open.workSiteId &&
            (values.departmentId === '' ? null : values.departmentId) === open.departmentId &&
            (values.position === '' ? null : values.position) === open.position
          ) {
            context.addIssue({
              code: 'custom',
              path: ['workSiteId'],
              message: t(($) => $.page.people.assignment.unchanged),
            });
          }
        }),
    [t, firstDay, lastDay, open],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: conflict ?? {
      validFrom: today > firstDay ? today : firstDay,
      workSiteId: open.workSiteId,
      departmentId: open.departmentId ?? '',
      position: open.position ?? '',
    },
  });
  // The day the API refused, on its field: when the answer arrives, and again when a new reading of the history mounts this form for another adscription.
  useEffect(() => {
    if (conflict !== null) {
      form.setError(
        'validFrom',
        { message: t(($) => $.page.people.assignment.dateConflict) },
        { shouldFocus: true },
      );
    }
  }, [conflict, form, t]);
  // The selects show the value of the form: one registered before its options arrive would otherwise show the placeholder while the form keeps the
  // adscription in force, and the screen and what is sent would differ.
  const chosenSite = useWatch({ control: form.control, name: 'workSiteId' });
  const chosenDepartment = useWatch({ control: form.control, name: 'departmentId' });
  // A work site or department that is not offered once the choices are read whole (the one in force became inactive, or a 409 `ReferenceInactive`
  // said so) leaves the form, and its field says so.
  useLeaveGoneChoice(
    form,
    'workSiteId',
    readWhole(sites.query) ? siteChoices.map((site) => site.id) : null,
    t(($) => $.page.people.form.workSiteGone),
  );
  useLeaveGoneChoice(
    form,
    'departmentId',
    readWhole(departments.query) ? departmentChoices.map((node) => node.department.id) : null,
    t(($) => $.page.people.form.departmentGone),
  );

  const keyFor = useIdempotencyKey();
  const change = useMutation<AssignmentView, ApiProblem, AssignmentChangeDraft>({
    mutationFn: (draft) =>
      employeeAssignmentsCreate(employee.id, draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (saved) => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: getEmployeesGetQueryKey(employee.id) }),
        queryClient.invalidateQueries({
          queryKey: getEmployeeAssignmentsListQueryKey(employee.id),
        }),
        queryClient.invalidateQueries({ queryKey: getEmployeesListQueryKey() }),
      ]);
      const state: AssignmentSavedState = { assignment: { from: saved.validFrom } };
      await navigate(workPath(employee.id), { state });
    },
    onError: async (error) => {
      if (error.code === 'EffectiveDateConflict') {
        onConflict({ ...form.getValues() });
        // Someone changed the adscription meanwhile: reading it again gives the first day the next change goes after.
        await Promise.all([
          queryClient.invalidateQueries({
            queryKey: getEmployeeAssignmentsListQueryKey(employee.id),
          }),
          queryClient.invalidateQueries({ queryKey: getEmployeesGetQueryKey(employee.id) }),
        ]);
        return;
      }

      if (error.code === 'EmployerNotAtWorkSite') {
        form.setError(
          'workSiteId',
          { message: t(($) => $.page.people.form.notAtSite) },
          { shouldFocus: true },
        );
        return;
      }

      if (error.code === 'ReferenceInactive') {
        setFailure({ kind: 'inactive' });
        // The work site or the department became inactive after they were read: reading them again stops offering it.
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: getWorkSitesListQueryKey() }),
          queryClient.invalidateQueries({ queryKey: getDepartmentsListQueryKey() }),
        ]);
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
        {t(($) => $.page.people.assignment.intro)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            change.mutate({
              validFrom: values.validFrom,
              workSiteId: values.workSiteId,
              departmentId: values.departmentId === '' ? null : values.departmentId,
              position: values.position === '' ? null : values.position,
            });
          })(event)
        }
      >
        <FormField
          description={t(($) => $.page.people.assignment.validFromHelp, {
            date: formatLocalDate(open.validFrom),
          })}
          error={errors.validFrom?.message}
          id={idOf('validFrom')}
          label={t(($) => $.page.people.assignment.validFrom)}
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
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            description={
              sites.query.isSuccess && siteChoices.length === 0
                ? t(($) => $.page.people.form.noSites)
                : t(($) => $.page.people.form.workSiteHelp)
            }
            error={errors.workSiteId?.message}
            id={idOf('workSiteId')}
            label={t(($) => $.page.people.form.workSite)}
            required
          >
            {(control) => (
              <select
                aria-busy={sites.query.isPending}
                className={controlClasses}
                {...control}
                {...form.register('workSiteId')}
                value={chosenSite}
              >
                <option value="">{t(($) => $.page.people.form.workSitePlaceholder)}</option>
                {siteChoices.map((site) => (
                  <option key={site.id} value={site.id}>
                    {site.name}
                  </option>
                ))}
              </select>
            )}
          </FormField>
          <FormField
            error={errors.departmentId?.message}
            id={idOf('departmentId')}
            label={t(($) => $.page.people.form.department)}
          >
            {(control) => (
              <select
                aria-busy={departments.query.isPending}
                className={controlClasses}
                {...control}
                {...form.register('departmentId')}
                value={chosenDepartment}
              >
                <option value="">{t(($) => $.page.people.form.noDepartment)}</option>
                {departmentChoices.map((node) => (
                  <option key={node.department.id} value={node.department.id}>
                    {node.path.join(' › ')}
                  </option>
                ))}
              </select>
            )}
          </FormField>
          <FormField
            error={errors.position?.message}
            id={idOf('position')}
            label={t(($) => $.page.people.form.position)}
          >
            {(control) => (
              <input
                autoComplete="off"
                className={controlClasses}
                maxLength={POSITION_MAX}
                {...control}
                {...form.register('position')}
              />
            )}
          </FormField>
        </div>
        {(sites.query.isError || departments.query.isError) && (
          <ErrorState
            onRetry={() => {
              if (sites.query.isError) {
                void sites.query.refetch();
              }

              if (departments.query.isError) {
                void departments.query.refetch();
              }
            }}
            supportCode={(sites.query.error ?? departments.query.error)?.supportCode}
          />
        )}
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={change.isPending} disabled={change.isPending} type="submit">
            {t(($) => $.page.people.assignment.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={workPath(employee.id)}>{t(($) => $.page.people.assignment.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'inactive' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.assignment.inactive)}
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
