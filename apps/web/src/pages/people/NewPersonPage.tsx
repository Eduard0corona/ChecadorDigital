import {
  employeesCreate,
  getDepartmentsListQueryKey,
  getEmployeesListQueryKey,
  getEmployersListQueryKey,
  getWorkSitesListQueryKey,
  type ApiProblem,
  type EmployeeView,
  type NewEmployeeDraft,
} from '@jornada/api-client';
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
import { useId, useMemo, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { z } from 'zod';
import { readWhole, useLeaveGoneChoice } from '../../app/choices';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useWorkSites } from '../employers/EmployerRegistrationsPage';
import { serverToday } from '../policies/group';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { useAllEmployers } from '../sites/WorkSitesPage';
import { buildTree, flatten, useAllDepartments } from '../structure/department';
import {
  NAME_MAX,
  PAY_PERIODS,
  PEOPLE,
  POSITION_MAX,
  isPlausibleEmail,
  isValidCurp,
  isValidEmployeeNumber,
  isValidPhone,
  phoneOf,
  type PersonSavedState,
} from './person';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The fields of the form, in the order they are shown (and listed in the summary of errors). */
const FIELDS = [
  'givenNames',
  'familyName',
  'secondFamilyName',
  'curp',
  'email',
  'phone',
  'usesKioskOnly',
  'age16Date',
  'majorityDate',
  'employerId',
  'employeeNumber',
  'hireDate',
  'seniorityDate',
  'payPeriodFrequency',
  'isTrustedPosition',
  'workSiteId',
  'departmentId',
  'position',
] as const;
type Field = (typeof FIELDS)[number];

const isField = (value: string): value is Field => (FIELDS as readonly string[]).includes(value);

const idOf = (field: Field) => `trabajador-${field}`;

/**
 * The field of the form a path of an error of the API names (07 §1.3): the draft groups the fields under `person.`, `employment.` and `assignment.`;
 * the default short name (`person.displayName`) is made of the given names and the family name, so its error goes with the family name.
 */
function fieldOf(path: string): Field | null {
  if (path === 'person.displayName') {
    return 'familyName';
  }

  const name = /^(?:person|employment|assignment)\.(.+)$/.exec(path)?.[1];
  return name !== undefined && isField(name) ? name : null;
}

/** What the API answered to a registration that the form shows in its place. */
type Failure = { kind: 'inactive' } | { kind: 'notFound' } | { kind: 'other'; problem: ApiProblem };

/** A text the person may leave empty, as the API takes it: null when empty. */
const orNull = (text: string) => (text === '' ? null : text);

/**
 * UX-077, "Nuevo trabajador" (RF-ADM-006): the minimal data of a worker with their labour relation and their adscription (07: POST /employees with its
 * Idempotency-Key). Without email nor phone the worker marks only at a kiosk, and the form asks the person to confirm it (CA1); an employee number
 * already used in the employer is refused by the API (409 `DuplicateEmployeeNumber`, CA2) and said in its field. The RFC, the NSS and the restriction
 * of overtime (a sensitive fact, 06: pregnancy or nursing) are kept for the record of the worker; the form does not ask them.
 */
export function NewPersonPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const employers = useAllEmployers();
  const sites = useWorkSites();
  const departments = useAllDepartments();
  const today = serverToday();
  const activeEmployers = employers.items
    .filter((employer) => employer.status === 'Active')
    .sort((a, b) => a.legalName.localeCompare(b.legalName, 'es-MX'));
  // The tree of the active departments, each named with the departments above it, in the order the tree is read.
  const departmentChoices = flatten(
    buildTree(departments.items.filter((item) => item.status === 'Active')),
  );

  const schema = useMemo(() => {
    const name = (required: boolean, message: string) =>
      z
        .string()
        .trim()
        .max(NAME_MAX, message)
        .refine((value) => !required || value !== '', message);
    const optionalDate = (message: string) =>
      z.string().refine((value) => value === '' || DATE.test(value), message);
    return z
      .object({
        givenNames: name(
          true,
          t(($) => $.page.people.form.givenNamesError),
        ),
        familyName: name(
          true,
          t(($) => $.page.people.form.familyNameError),
        ),
        secondFamilyName: name(
          false,
          t(($) => $.page.people.form.secondFamilyNameError),
        ),
        curp: z
          .string()
          .trim()
          .toUpperCase()
          .refine(
            (value) => value === '' || isValidCurp(value),
            t(($) => $.page.people.form.curpError),
          ),
        email: z
          .string()
          .trim()
          .refine(
            (value) => value === '' || isPlausibleEmail(value),
            t(($) => $.page.people.form.emailError),
          ),
        phone: z
          .string()
          .transform(phoneOf)
          .refine(
            (value) => value === '' || isValidPhone(value),
            t(($) => $.page.people.form.phoneError),
          ),
        usesKioskOnly: z.boolean(),
        age16Date: optionalDate(t(($) => $.page.people.form.age16DateError)).refine(
          (value) => value === '' || value > today,
          t(($) => $.page.people.form.age16DateError),
        ),
        majorityDate: optionalDate(t(($) => $.page.people.form.majorityDateError)).refine(
          (value) => value === '' || value > today,
          t(($) => $.page.people.form.majorityDateError),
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
        hireDate: z.string().regex(
          DATE,
          t(($) => $.page.people.form.hireDateError),
        ),
        seniorityDate: optionalDate(t(($) => $.page.people.form.seniorityDateError)),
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
        // RF-ADM-006 CA1: without email nor phone the worker is registered for the kiosk only, and the person confirms it.
        if (values.email === '' && values.phone === '' && !values.usesKioskOnly) {
          context.addIssue({
            code: 'custom',
            path: ['usesKioskOnly'],
            message: t(($) => $.page.people.form.kioskError),
          });
        }

        if (`${values.givenNames} ${values.familyName}`.length > NAME_MAX) {
          context.addIssue({
            code: 'custom',
            path: ['familyName'],
            message: t(($) => $.page.people.form.displayNameError),
          });
        }

        // D36: who has not turned 16 has not turned 18 either, and turns 18 after 16.
        if (values.age16Date !== '' && values.majorityDate === '') {
          context.addIssue({
            code: 'custom',
            path: ['majorityDate'],
            message: t(($) => $.page.people.form.majorityNeeded),
          });
        } else if (
          values.age16Date !== '' &&
          values.majorityDate !== '' &&
          values.majorityDate <= values.age16Date
        ) {
          context.addIssue({
            code: 'custom',
            path: ['majorityDate'],
            message: t(($) => $.page.people.form.majorityOrder),
          });
        }

        if (
          values.seniorityDate !== '' &&
          DATE.test(values.hireDate) &&
          values.seniorityDate > values.hireDate
        ) {
          context.addIssue({
            code: 'custom',
            path: ['seniorityDate'],
            message: t(($) => $.page.people.form.seniorityDateError),
          });
        }
      });
  }, [t, today]);
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      givenNames: '',
      familyName: '',
      secondFamilyName: '',
      curp: '',
      email: '',
      phone: '',
      usesKioskOnly: false,
      age16Date: '',
      majorityDate: '',
      employerId: '',
      employeeNumber: '',
      hireDate: today,
      seniorityDate: '',
      payPeriodFrequency: 'Weekly',
      isTrustedPosition: false,
      workSiteId: '',
      departmentId: '',
      position: '',
    },
  });
  const [email, phone, employerId] = useWatch({
    control: form.control,
    name: ['email', 'phone', 'employerId'],
  });
  const reachable = email.trim() !== '' || phone.trim() !== '';
  // The active work sites where the employer chosen operates: the API refuses any other (409 EmployerNotAtWorkSite, O-3).
  const siteChoices = sites.items
    .filter((site) => site.status === 'Active' && site.employerIds.includes(employerId))
    .sort((a, b) => a.name.localeCompare(b.name, 'es-MX'));
  // What a 409 `ReferenceInactive` made the options stop offering leaves the form too, and its field says so.
  useLeaveGoneChoice(
    form,
    'employerId',
    readWhole(employers.query) ? activeEmployers.map((employer) => employer.id) : null,
    t(($) => $.page.people.form.employerGone),
  );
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
  const register = useMutation<EmployeeView, ApiProblem, NewEmployeeDraft>({
    mutationFn: (draft) => employeesCreate(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (saved) => {
      await queryClient.invalidateQueries({ queryKey: getEmployeesListQueryKey() });
      const state: PersonSavedState = {
        person: { name: saved.displayName, kioskOnly: saved.usesKioskOnly },
      };
      await navigate(PEOPLE, { state });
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

      if (error.code === 'DuplicateEmployeeCurp') {
        inField(
          'curp',
          t(($) => $.page.people.form.curpTaken),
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
  const text = (field: Field, label: string, options: { help?: string; max?: number } = {}) => (
    <FormField
      description={options.help}
      error={errors[field]?.message}
      id={idOf(field)}
      label={label}
      required={
        field === 'givenNames' ||
        field === 'familyName' ||
        field === 'employeeNumber' ||
        field === 'hireDate'
      }
    >
      {(control) => (
        <input
          autoComplete="off"
          className={controlClasses}
          maxLength={options.max}
          {...control}
          {...form.register(field)}
        />
      )}
    </FormField>
  );
  const date = (field: Field, label: string, options: { help?: string; required?: boolean }) => (
    <FormField
      description={options.help}
      error={errors[field]?.message}
      id={idOf(field)}
      label={label}
      required={options.required}
    >
      {(control) => (
        <input className={controlClasses} type="date" {...control} {...form.register(field)} />
      )}
    </FormField>
  );
  const kioskId = idOf('usesKioskOnly');
  const kioskError = errors.usesKioskOnly?.message;

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.people.form.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.people.form.intro)}</p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-8"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            const contact = values.email !== '' || values.phone !== '';
            register.mutate({
              person: {
                givenNames: values.givenNames,
                familyName: values.familyName,
                secondFamilyName: orNull(values.secondFamilyName),
                displayName: null,
                email: orNull(values.email),
                phone: orNull(values.phone),
                usesKioskOnly: !contact && values.usesKioskOnly,
                curp: orNull(values.curp),
                rfc: null,
                nss: null,
                age16Date: orNull(values.age16Date),
                majorityDate: orNull(values.majorityDate),
                overtimeRestricted: null,
              },
              employment: {
                employerId: values.employerId,
                employeeNumber: values.employeeNumber,
                hireDate: values.hireDate,
                seniorityDate: orNull(values.seniorityDate),
                isTrustedPosition: values.isTrustedPosition,
                payPeriodFrequency: values.payPeriodFrequency,
              },
              assignment: {
                workSiteId: values.workSiteId,
                departmentId: orNull(values.departmentId),
                position: orNull(values.position),
              },
            });
          })(event)
        }
      >
        <fieldset className="flex flex-col gap-4">
          <legend className="mb-2 text-heading font-semibold">
            {t(($) => $.page.people.form.person)}
          </legend>
          <div className="grid gap-4 sm:grid-cols-2">
            {text(
              'givenNames',
              t(($) => $.page.people.form.givenNames),
              { max: NAME_MAX },
            )}
            {text(
              'familyName',
              t(($) => $.page.people.form.familyName),
              { max: NAME_MAX },
            )}
            {text(
              'secondFamilyName',
              t(($) => $.page.people.form.secondFamilyName),
              {
                max: NAME_MAX,
              },
            )}
            <FormField
              description={t(($) => $.page.people.form.curpHelp)}
              error={errors.curp?.message}
              id={idOf('curp')}
              label={t(($) => $.page.people.form.curp)}
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={`${controlClasses} font-mono uppercase`}
                  maxLength={18}
                  {...control}
                  {...form.register('curp')}
                />
              )}
            </FormField>
          </div>
        </fieldset>
        <fieldset aria-describedby="trabajador-contacto-ayuda" className="flex flex-col gap-4">
          <legend className="mb-2 text-heading font-semibold">
            {t(($) => $.page.people.form.contact)}
          </legend>
          <p className="max-w-prose text-muted-foreground" id="trabajador-contacto-ayuda">
            {t(($) => $.page.people.form.contactHelp)}
          </p>
          <div className="grid gap-4 sm:grid-cols-2">
            <FormField
              error={errors.email?.message}
              id={idOf('email')}
              label={t(($) => $.page.people.form.email)}
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={controlClasses}
                  inputMode="email"
                  maxLength={254}
                  type="email"
                  {...control}
                  {...form.register('email')}
                />
              )}
            </FormField>
            <FormField
              description={t(($) => $.page.people.form.phoneHelp)}
              error={errors.phone?.message}
              id={idOf('phone')}
              label={t(($) => $.page.people.form.phone)}
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={controlClasses}
                  inputMode="tel"
                  maxLength={24}
                  type="tel"
                  {...control}
                  {...form.register('phone')}
                />
              )}
            </FormField>
          </div>
          {/* RF-ADM-006 CA1: without email nor phone, the warning and the confirmation that the worker marks only at a kiosk. */}
          {!reachable && (
            <div
              className="flex flex-col gap-2 rounded-card border border-border p-4"
              id={kioskId}
              tabIndex={-1}
            >
              <p className="max-w-prose" id={`${kioskId}-warning`}>
                {t(($) => $.page.people.form.kioskWarning)}
              </p>
              <label className="flex min-h-touch items-center gap-2">
                <input
                  aria-describedby={[`${kioskId}-warning`, kioskError ? `${kioskId}-error` : '']
                    .filter(Boolean)
                    .join(' ')}
                  aria-invalid={kioskError ? true : undefined}
                  className="size-5"
                  type="checkbox"
                  {...form.register('usesKioskOnly')}
                />
                {t(($) => $.page.people.form.kioskOnly)}
              </label>
              {kioskError && (
                <p
                  className="flex items-center gap-1 text-label text-status-danger"
                  id={`${kioskId}-error`}
                >
                  <CircleAlert aria-hidden="true" className="size-4" />
                  {kioskError}
                </p>
              )}
            </div>
          )}
        </fieldset>
        <fieldset aria-describedby="trabajador-menor-ayuda" className="flex flex-col gap-4">
          <legend className="mb-2 text-heading font-semibold">
            {t(($) => $.page.people.form.minor)}
          </legend>
          <p className="max-w-prose text-muted-foreground" id="trabajador-menor-ayuda">
            {t(($) => $.page.people.form.minorHelp)}
          </p>
          <div className="grid gap-4 sm:grid-cols-2">
            {date(
              'age16Date',
              t(($) => $.page.people.form.age16Date),
              {},
            )}
            {date(
              'majorityDate',
              t(($) => $.page.people.form.majorityDate),
              {},
            )}
          </div>
        </fieldset>
        <fieldset className="flex flex-col gap-4">
          <legend className="mb-2 text-heading font-semibold">
            {t(($) => $.page.people.form.employment)}
          </legend>
          {employers.query.isPending && <LoadingRows />}
          {employers.query.isError && (
            <ErrorState
              onRetry={() => void employers.query.refetch()}
              supportCode={employers.query.error.supportCode}
            />
          )}
          {employers.query.isSuccess && activeEmployers.length === 0 && (
            <p role="alert">{t(($) => $.page.people.form.noEmployers)}</p>
          )}
          <div className="grid gap-4 sm:grid-cols-2">
            <FormField
              error={errors.employerId?.message}
              id={idOf('employerId')}
              label={t(($) => $.page.people.form.employer)}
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
                  {activeEmployers.map((employer) => (
                    <option key={employer.id} value={employer.id}>
                      {employer.legalName}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
            <FormField
              description={t(($) => $.page.people.form.employeeNumberHelp)}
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
            {date(
              'hireDate',
              t(($) => $.page.people.form.hireDate),
              { required: true },
            )}
            {date(
              'seniorityDate',
              t(($) => $.page.people.form.seniorityDate),
              {
                help: t(($) => $.page.people.form.seniorityDateHelp),
              },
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
                  : sites.query.isSuccess && siteChoices.length === 0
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
                <select className={controlClasses} {...control} {...form.register('departmentId')}>
                  <option value="">{t(($) => $.page.people.form.noDepartment)}</option>
                  {departmentChoices.map((node) => (
                    <option key={node.department.id} value={node.department.id}>
                      {node.path.join(' › ')}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
            {text(
              'position',
              t(($) => $.page.people.form.position),
              { max: POSITION_MAX },
            )}
          </div>
        </fieldset>
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={register.isPending} disabled={register.isPending} type="submit">
            {t(($) => $.page.people.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={PEOPLE}>{t(($) => $.page.people.form.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'inactive' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.form.inactive)}
          </p>
        )}
        {failure?.kind === 'notFound' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.form.notFound)}
          </p>
        )}
        {failure?.kind === 'other' &&
          (failure.problem.status === 403 ? (
            <ErrorState
              body={t(($) => $.page.people.form.forbidden.body)}
              supportCode={failure.problem.supportCode}
              title={t(($) => $.page.people.form.forbidden.title)}
            />
          ) : (
            <ErrorState supportCode={failure.problem.supportCode} />
          ))}
      </form>
    </section>
  );
}
