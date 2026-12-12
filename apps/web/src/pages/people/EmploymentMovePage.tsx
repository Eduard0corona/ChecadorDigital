import {
  employeesRehire,
  employeesTransfer,
  getDepartmentsListQueryKey,
  getEmployeeAssignmentsListQueryKey,
  getEmployeesGetQueryKey,
  getEmployersListQueryKey,
  getWorkSitesListQueryKey,
  type ApiProblem,
  type AssignmentView,
  type EmployeeView,
  type EmploymentChangeView,
  type EmploymentView,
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
import { readWhole, useLeaveGoneChoice } from '../../app/choices';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { DpaNotAcceptedNotice, isDpaNotAccepted } from '../agreements/DpaNotice';
import { useWorkSites } from '../employers/EmployerRegistrationsPage';
import { serverToday } from '../policies/group';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { useAllEmployers } from '../sites/WorkSitesPage';
import { buildTree, flatten, useAllDepartments } from '../structure/department';
import {
  PAY_PERIODS,
  POSITION_MAX,
  isValidEmployeeNumber,
  movesPath,
  useAssignments,
  useEmployee,
  type MovedState,
  type PayPeriod,
} from './person';
import { DATE } from './personFields';

/** A rehire (a new relation after a termination) or a transfer to another employer (07: POST …/rehire and …/transfer, RF-ADM-015). */
export type Move = 'rehire' | 'transfer';

/** The fields of the form, in the order they are shown (and listed in the summary of errors). */
const FIELDS = [
  'date',
  'employerId',
  'employeeNumber',
  'keepSeniority',
  'seniorityDate',
  'payPeriodFrequency',
  'isTrustedPosition',
  'workSiteId',
  'departmentId',
  'position',
] as const;
type Field = (typeof FIELDS)[number];

const isField = (value: string): value is Field => (FIELDS as readonly string[]).includes(value);

const idOf = (field: Field) => `movimiento-${field}`;

const isPayPeriod = (value: string): value is PayPeriod =>
  (PAY_PERIODS as readonly string[]).includes(value);

/**
 * The field of the form a path of an error of the API names (07 §1.3): a rehire groups its fields under `employment.` and `assignment.`, a transfer
 * names the relation's fields at the top and the place under `assignment.`; the first day is `hireDate` in one and `effectiveDate` in the other.
 */
function fieldOf(path: string): Field | null {
  const name = /^(?:employment\.|assignment\.)?(.+)$/.exec(path)?.[1] ?? path;
  if (name === 'hireDate' || name === 'effectiveDate') {
    return 'date';
  }

  return isField(name) ? name : null;
}

/** What the API answered to a move that the form shows in its place. */
type Failure =
  | { kind: 'inactive' }
  | { kind: 'state' }
  | { kind: 'notFound' }
  | { kind: 'other'; problem: ApiProblem };

/** Whether a query reads a worker: their record, the list, their adscriptions and their managers. The keys of the client are the paths of the API. */
const readsWorkers = (query: Query) => {
  const [path] = query.queryKey;
  return typeof path === 'string' && path.startsWith('/api/v1/employees');
};

function Page({
  move,
  name,
  employeeId,
  children,
}: {
  move: Move;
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
          {t(($) => $.page.people.move.back)}
        </Link>
      </div>
      <h1 className="text-title font-semibold" id={headingId}>
        {name === undefined
          ? t(($) => $.page.people.move[move].titleNoName)
          : t(($) => $.page.people.move[move].title, { name })}
      </h1>
      {children}
    </section>
  );
}

/** UX-078, "Movimientos": the rehire of a worker whose relation ended (RF-ADM-015: HR decides the seniority). */
export function RehirePage() {
  return <MovePage move="rehire" />;
}

/** UX-078, "Movimientos": the transfer of a worker to another employer from a day (RF-ADM-015, O-1). */
export function TransferPage() {
  return <MovePage move="transfer" />;
}

/**
 * The worker, their adscriptions and the employers, work sites and departments a move chooses from, read whole before the form starts: its defaults
 * (the employer, the number, the place a worker had) are offered only if they still are, and a select never shows a value before its options exist.
 */
function MovePage({ move }: { move: Move }) {
  const { t } = useTranslation();
  const { employeeId = '' } = useParams();
  const employee = useEmployee(employeeId);
  const history = useAssignments(employeeId);
  const employers = useAllEmployers();
  const sites = useWorkSites();
  const departments = useAllDepartments();
  const page = (children: ReactNode, name?: string) => (
    <Page employeeId={employeeId} move={move} name={name}>
      {children}
    </Page>
  );

  if (employee.isError || history.isError) {
    const failed = employee.isError ? employee : history;
    return page(
      failed.error?.status === 404 ? (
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
        <ErrorState onRetry={() => void failed.refetch()} supportCode={failed.error?.supportCode} />
      ),
    );
  }

  const lists = [employers.query, sites.query, departments.query];
  const failedList = lists.find((query) => query.isError);
  if (failedList !== undefined) {
    return page(
      <ErrorState
        onRetry={() => {
          for (const query of lists) {
            if (query.isError) {
              void query.refetch();
            }
          }
        }}
        supportCode={failedList.error.supportCode}
      />,
    );
  }

  // Read whole once: a later reading (after a 409 `ReferenceInactive`) keeps the form, and what it stops offering leaves the form with its message.
  const listsRead = lists.every((query) => query.isSuccess && !query.hasNextPage);
  if (employee.isPending || history.isPending || !listsRead) {
    return page(<LoadingRows />);
  }

  const worker = employee.data;
  const { employment } = worker;
  // A rehire follows a termination; a transfer moves a relation in force without a last day (BLK-F1-002 §5).
  const refusal =
    employment === null
      ? t(($) => $.page.people.move.noEmployment)
      : move === 'rehire' && employment.terminationDate === null
        ? t(($) => $.page.people.move.rehire.inForce)
        : move === 'transfer' && employment.terminationDate !== null
          ? t(($) => $.page.people.move.transfer.ended)
          : null;
  const open = history.data.items.find((item) => item.validTo === null) ?? null;
  if (employment === null || refusal !== null || (move === 'transfer' && open === null)) {
    return page(
      <p className="rounded-card border border-border p-4" role="alert">
        {refusal ?? t(($) => $.page.people.move.transfer.noAdscription)}
      </p>,
      worker.displayName,
    );
  }

  // The last adscription gives the place a rehire starts from; the one without end is the one a transfer closes.
  const last =
    history.data.items.reduce<AssignmentView | null>(
      (latest, item) => (latest === null || item.validFrom > latest.validFrom ? item : latest),
      null,
    ) ?? null;
  return page(
    <MoveForm
      employee={worker}
      employment={employment}
      key={worker.etag}
      move={move}
      place={move === 'transfer' ? open : last}
    />,
    worker.displayName,
  );
}

function MoveForm({
  move,
  employee,
  employment,
  place,
}: {
  move: Move;
  employee: EmployeeView;
  employment: EmploymentView;
  place: AssignmentView | null;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  // The page read them whole before the form started: their defaults are known, and a later reading changes what is offered.
  const employersRead = useAllEmployers();
  const sitesRead = useWorkSites();
  const departmentsRead = useAllDepartments();
  const employers = employersRead.items;
  const sites = sitesRead.items;
  const departments = departmentsRead.items;
  const today = serverToday();
  const currentEmployer = employers.find((employer) => employer.id === employment.employerId);
  // A rehire may go back to any active employer; a transfer goes to another one (to the same one it is a change of adscription, in "Laboral").
  const employerChoices = employers
    .filter(
      (employer) =>
        employer.status === 'Active' &&
        (move === 'rehire' || employer.id !== employment.employerId),
    )
    .sort((a, b) => a.legalName.localeCompare(b.legalName, 'es-MX'));
  const departmentChoices = flatten(
    buildTree(departments.filter((item) => item.status === 'Active')),
  );
  const sitesOf = (employerId: string) =>
    sites
      .filter((site) => site.status === 'Active' && site.employerIds.includes(employerId))
      .sort((a, b) => a.name.localeCompare(b.name, 'es-MX'));
  // The first day: after the last day worked for a rehire, after the first day of the adscription in force for a transfer (the history is never
  // rewritten, and the day before stays under the employer of before).
  const after =
    move === 'rehire' ? (employment.terminationDate ?? today) : (place?.validFrom ?? today);
  const firstDay = addDays(after, 1);

  const schema = useMemo(
    () =>
      z
        .object({
          date: z
            .string()
            .regex(
              DATE,
              t(($) => $.page.people.move[move].dateError),
            )
            .refine(
              (value) => value > after,
              t(($) => $.page.people.move[move].dateAfter, { date: formatLocalDate(after) }),
            ),
          employerId: z.string().min(
            1,
            t(($) => $.page.people.form.employerError),
          ),
          employeeNumber: z
            .string()
            .trim()
            .toUpperCase()
            .refine(
              isValidEmployeeNumber,
              t(($) => $.page.people.form.employeeNumberError),
            ),
          // A decision of HR (06: "with the same SeniorityDate if HR says so"): the API does not assume it, and neither does the form.
          keepSeniority: z.string().refine(
            (value) => move !== 'transfer' || value === 'yes' || value === 'no',
            t(($) => $.page.people.move.transfer.keepSeniorityError),
          ),
          seniorityDate: z.string().refine(
            (value) => value === '' || DATE.test(value),
            t(($) => $.page.people.form.seniorityDateError),
          ),
          payPeriodFrequency: z.enum(PAY_PERIODS),
          isTrustedPosition: z.boolean(),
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
          // The recognized seniority of a rehire does not start after the rehire.
          if (
            move === 'rehire' &&
            values.seniorityDate !== '' &&
            values.seniorityDate > values.date
          ) {
            context.addIssue({
              code: 'custom',
              path: ['seniorityDate'],
              message: t(($) => $.page.people.form.seniorityDateError),
            });
          }
        }),
    [t, move, after],
  );
  const startEmployer =
    move === 'rehire' && employerChoices.some((employer) => employer.id === employment.employerId)
      ? employment.employerId
      : '';
  const startSite =
    place !== null && sitesOf(startEmployer).some((site) => site.id === place.workSiteId)
      ? place.workSiteId
      : '';
  const startDepartment =
    place?.departmentId != null &&
    departmentChoices.some((node) => node.department.id === place.departmentId)
      ? place.departmentId
      : '';
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      date: today > firstDay ? today : firstDay,
      employerId: startEmployer,
      employeeNumber: employment.employeeNumber,
      keepSeniority: '',
      seniorityDate: '',
      payPeriodFrequency: isPayPeriod(employment.payPeriodFrequency)
        ? employment.payPeriodFrequency
        : 'Weekly',
      isTrustedPosition: employment.isTrustedPosition,
      workSiteId: startSite,
      departmentId: startDepartment,
      position: place?.position ?? '',
    },
  });
  const [employerId, chosenSite, chosenDepartment] = useWatch({
    control: form.control,
    name: ['employerId', 'workSiteId', 'departmentId'],
  });
  const siteChoices = sitesOf(employerId);
  // What a 409 `ReferenceInactive` made the options stop offering leaves the form too, and its field says so.
  useLeaveGoneChoice(
    form,
    'employerId',
    readWhole(employersRead.query) ? employerChoices.map((employer) => employer.id) : null,
    t(($) => $.page.people.form.employerGone),
  );
  useLeaveGoneChoice(
    form,
    'workSiteId',
    readWhole(sitesRead.query) ? siteChoices.map((site) => site.id) : null,
    t(($) => $.page.people.form.workSiteGone),
  );
  useLeaveGoneChoice(
    form,
    'departmentId',
    readWhole(departmentsRead.query) ? departmentChoices.map((node) => node.department.id) : null,
    t(($) => $.page.people.form.departmentGone),
  );

  const keyFor = useIdempotencyKey();
  const save = useMutation<EmploymentChangeView, ApiProblem, z.output<typeof schema>>({
    mutationFn: (values) => {
      const assignment = {
        workSiteId: values.workSiteId,
        departmentId: values.departmentId === '' ? null : values.departmentId,
        position: values.position === '' ? null : values.position,
      };
      if (move === 'rehire') {
        const draft = {
          employment: {
            employerId: values.employerId,
            employeeNumber: values.employeeNumber,
            hireDate: values.date,
            seniorityDate: values.seniorityDate === '' ? null : values.seniorityDate,
            isTrustedPosition: values.isTrustedPosition,
            payPeriodFrequency: values.payPeriodFrequency,
          },
          assignment,
        };
        return employeesRehire(employee.id, draft, withIdempotencyKey(keyFor(draft)));
      }

      const draft = {
        effectiveDate: values.date,
        employerId: values.employerId,
        employeeNumber: values.employeeNumber,
        keepSeniority: values.keepSeniority === 'yes',
        payPeriodFrequency: values.payPeriodFrequency,
        isTrustedPosition: values.isTrustedPosition,
        assignment,
      };
      return employeesTransfer(employee.id, draft, withIdempotencyKey(keyFor(draft)));
    },
    onSuccess: async (saved) => {
      await queryClient.invalidateQueries({ predicate: readsWorkers });
      const state: MovedState = { moved: { move, from: saved.employment.hireDate } };
      await navigate(movesPath(employee.id), { state });
    },
    onError: async (error) => {
      const inField = (field: Field, message: string) => {
        form.setError(field, { message }, { shouldFocus: true });
      };

      if (error.code === 'DuplicateEmployeeNumber') {
        inField(
          'employeeNumber',
          t(($) => $.page.people.form.employeeNumberTaken),
        );
        return;
      }

      if (error.code === 'EmployerNotAtWorkSite') {
        inField(
          'workSiteId',
          t(($) => $.page.people.form.notAtSite),
        );
        return;
      }

      if (error.code === 'EffectiveDateConflict' || error.code === 'InvalidStateTransition') {
        if (error.code === 'EffectiveDateConflict') {
          inField(
            'date',
            t(($) => $.page.people.move[move].dateConflict),
          );
        } else {
          setFailure({ kind: 'state' });
        }

        // The worker changed meanwhile: reading them again gives the day the move goes after, or says it no longer applies.
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: getEmployeesGetQueryKey(employee.id) }),
          queryClient.invalidateQueries({
            queryKey: getEmployeeAssignmentsListQueryKey(employee.id),
          }),
        ]);
        return;
      }

      if (error.code === 'ReferenceInactive' || error.status === 404) {
        setFailure({ kind: error.status === 404 ? 'notFound' : 'inactive' });
        // The choices are read again, so the employer, work site or department that changed is no longer offered as it was.
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: getEmployersListQueryKey() }),
          queryClient.invalidateQueries({ queryKey: getWorkSitesListQueryKey() }),
          queryClient.invalidateQueries({ queryKey: getDepartmentsListQueryKey() }),
        ]);
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      let first = true;
      for (const [path, messages] of Object.entries(errors)) {
        const field = fieldOf(path);
        if (field !== null) {
          form.setError(field, { message: messages.join(' ') }, { shouldFocus: first });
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
        {move === 'transfer'
          ? t(($) => $.page.people.move.transfer.intro, {
              employer: currentEmployer?.legalName ?? t(($) => $.page.people.move.transfer.current),
            })
          : t(($) => $.page.people.move.rehire.intro, {
              date: formatLocalDate(employment.terminationDate ?? today),
            })}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-8"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            save.mutate(values);
          })(event)
        }
      >
        <fieldset className="flex flex-col gap-4">
          <legend className="mb-2 text-heading font-semibold">
            {t(($) => $.page.people.form.employment)}
          </legend>
          {employerChoices.length === 0 && (
            <p role="alert">{t(($) => $.page.people.move[move].noEmployers)}</p>
          )}
          <div className="grid gap-4 sm:grid-cols-2">
            <FormField
              description={t(($) => $.page.people.move[move].dateHelp, {
                date: formatLocalDate(after),
              })}
              error={errors.date?.message}
              id={idOf('date')}
              label={t(($) => $.page.people.move[move].date)}
              required
            >
              {(control) => (
                <input
                  className={controlClasses}
                  type="date"
                  {...control}
                  {...form.register('date')}
                />
              )}
            </FormField>
            <FormField
              error={errors.employerId?.message}
              id={idOf('employerId')}
              label={t(($) => $.page.people.move[move].employer)}
              required
            >
              {(control) => (
                <select
                  className={controlClasses}
                  {...control}
                  {...form.register('employerId', {
                    onChange: () => {
                      // The work sites are those of the employer: another employer starts the choice again.
                      form.setValue('workSiteId', '');
                    },
                  })}
                >
                  <option value="">{t(($) => $.page.people.form.employerPlaceholder)}</option>
                  {employerChoices.map((employer) => (
                    <option key={employer.id} value={employer.id}>
                      {employer.legalName}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
            <FormField
              description={t(($) => $.page.people.move[move].employeeNumberHelp)}
              error={errors.employeeNumber?.message}
              id={idOf('employeeNumber')}
              label={t(($) => $.page.people.form.employeeNumber)}
              required
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={`${controlClasses} font-mono uppercase`}
                  maxLength={32}
                  {...control}
                  {...form.register('employeeNumber')}
                />
              )}
            </FormField>
            {move === 'rehire' && (
              <FormField
                description={t(($) => $.page.people.move.rehire.seniorityHelp)}
                error={errors.seniorityDate?.message}
                id={idOf('seniorityDate')}
                label={t(($) => $.page.people.form.seniorityDate)}
              >
                {(control) => (
                  <input
                    className={controlClasses}
                    type="date"
                    {...control}
                    {...form.register('seniorityDate')}
                  />
                )}
              </FormField>
            )}
            <FormField
              error={errors.payPeriodFrequency?.message}
              id={idOf('payPeriodFrequency')}
              label={t(($) => $.page.people.form.payPeriod)}
              required
            >
              {(control) => (
                <select
                  className={controlClasses}
                  {...control}
                  {...form.register('payPeriodFrequency')}
                >
                  {PAY_PERIODS.map((period) => (
                    <option key={period} value={period}>
                      {t(($) => $.page.people.form.payPeriods[period])}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
          </div>
          {move === 'transfer' && (
            <fieldset
              aria-describedby={`${idOf('keepSeniority')}-ayuda${errors.keepSeniority ? ` ${idOf('keepSeniority')}-error` : ''}`}
              aria-invalid={errors.keepSeniority ? true : undefined}
              className="flex flex-col gap-2"
              id={idOf('keepSeniority')}
            >
              <legend className="font-medium">
                {t(($) => $.page.people.move.transfer.keepSeniority)}
              </legend>
              <p className="text-muted-foreground" id={`${idOf('keepSeniority')}-ayuda`}>
                {t(($) => $.page.people.move.transfer.keepSeniorityHelp)}
              </p>
              <label className="flex min-h-touch items-center gap-2">
                <input
                  className="size-5"
                  type="radio"
                  value="yes"
                  {...form.register('keepSeniority')}
                />
                {t(($) => $.page.people.move.transfer.keep)}
              </label>
              <label className="flex min-h-touch items-center gap-2">
                <input
                  className="size-5"
                  type="radio"
                  value="no"
                  {...form.register('keepSeniority')}
                />
                {t(($) => $.page.people.move.transfer.restart)}
              </label>
              {errors.keepSeniority?.message !== undefined && (
                <p className="text-label text-status-danger" id={`${idOf('keepSeniority')}-error`}>
                  {errors.keepSeniority.message}
                </p>
              )}
            </fieldset>
          )}
          <label className="flex min-h-touch items-center gap-2" id={idOf('isTrustedPosition')}>
            <input className="size-5" type="checkbox" {...form.register('isTrustedPosition')} />
            {t(($) => $.page.people.form.trusted)}
          </label>
        </fieldset>
        <fieldset className="flex flex-col gap-4">
          <legend className="mb-2 text-heading font-semibold">
            {t(($) => $.page.people.form.assignment)}
          </legend>
          <div className="grid gap-4 sm:grid-cols-2">
            <FormField
              description={
                employerId === ''
                  ? t(($) => $.page.people.form.employerFirst)
                  : siteChoices.length === 0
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
                  className={controlClasses}
                  disabled={employerId === ''}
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
        </fieldset>
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.people.move[move].submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={movesPath(employee.id)}>{t(($) => $.page.people.move.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'inactive' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.form.inactive)}
          </p>
        )}
        {failure?.kind === 'state' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.move[move].stateChanged)}
          </p>
        )}
        {failure?.kind === 'notFound' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.move.notFound)}
          </p>
        )}
        {failure?.kind === 'other' &&
          (isDpaNotAccepted(failure.problem) ? (
            // PRV-001: the API registers or rehires no one until the data processing agreement in force is accepted.
            <DpaNotAcceptedNotice variant="refused" />
          ) : failure.problem.status === 403 ? (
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
