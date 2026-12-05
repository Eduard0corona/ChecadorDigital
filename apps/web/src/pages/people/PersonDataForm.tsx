import {
  employeesUpdate,
  getEmployeesGetQueryKey,
  getEmployeesListQueryKey,
  type ApiProblem,
  type EmployeeView,
  type PersonDraft,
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
import { useMemo, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { z } from 'zod';
import { isValidRfc } from '../employers/employer';
import { serverToday } from '../policies/group';
import { Messages } from '../schedules/NewSchedulePage';
import { KioskConfirmation } from './KioskConfirmation';
import { NAME_MAX, isValidNss, phoneOf } from './person';
import { checkPerson, orNull, personShape } from './personFields';

/** The fields of the form, in the order they are shown (and listed in the summary of errors). */
const FIELDS = [
  'givenNames',
  'familyName',
  'secondFamilyName',
  'displayName',
  'email',
  'phone',
  'usesKioskOnly',
  'curp',
  'rfc',
  'nss',
  'age16Date',
  'majorityDate',
  'overtimeRestricted',
] as const;
type Field = (typeof FIELDS)[number];

const isField = (value: string): value is Field => (FIELDS as readonly string[]).includes(value);

const idOf = (field: Field) => `ficha-${field}`;

/** What the API answered to a save that the form shows in its place. */
type Failure = { kind: 'changed' } | { kind: 'notFound' } | { kind: 'other'; problem: ApiProblem };

/** The short name the API makes when none is written (`EmployeeRules.DefaultDisplayName`): the given names and the family name. */
const defaultDisplayName = (employee: Pick<EmployeeView, 'givenNames' | 'familyName'>) =>
  `${employee.givenNames} ${employee.familyName}`;

/**
 * UX-078, "Datos": the personal data of a worker, which a PUT replaces whole with the ETag of the record as it was read (07 §1.6: If-Match), so a change
 * made by someone else in between is not overwritten (412). The short name the API made shows empty, so a change of the name changes it too. A day of
 * a minor the worker already has may stay as it is; a new one goes after today (D36). The RFC, the NSS and the restriction of overtime, which the new
 * worker does not ask for, are here; the restriction is a sensitive fact (06: pregnancy or nursing).
 */
export function PersonDataForm({
  employee,
  onEdit,
  onSaved,
}: {
  employee: EmployeeView;
  onEdit: () => void;
  onSaved: (name: string) => void;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const today = serverToday();
  const schema = useMemo(
    () =>
      z
        .object({
          ...personShape(t, today, {
            age16Date: employee.age16Date,
            majorityDate: employee.majorityDate,
          }),
          displayName: z
            .string()
            .trim()
            .max(
              NAME_MAX,
              t(($) => $.page.people.record.data.displayNameError),
            ),
          rfc: z
            .string()
            .trim()
            .toUpperCase()
            .refine(
              (value) => value === '' || isValidRfc(value, 'Physical'),
              t(($) => $.page.people.record.data.rfcError),
            ),
          nss: z
            .string()
            .trim()
            .refine(
              (value) => value === '' || isValidNss(value),
              t(($) => $.page.people.record.data.nssError),
            ),
          overtimeRestricted: z.boolean(),
        })
        .superRefine((values, context) => {
          checkPerson(values, context, t);
        }),
    [t, today, employee.age16Date, employee.majorityDate],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      givenNames: employee.givenNames,
      familyName: employee.familyName,
      secondFamilyName: employee.secondFamilyName ?? '',
      displayName:
        employee.displayName === defaultDisplayName(employee) ? '' : employee.displayName,
      email: employee.email ?? '',
      phone: employee.phone ?? '',
      usesKioskOnly: employee.usesKioskOnly,
      curp: employee.curp ?? '',
      rfc: employee.rfc ?? '',
      nss: employee.nss ?? '',
      age16Date: employee.age16Date ?? '',
      majorityDate: employee.majorityDate ?? '',
      overtimeRestricted: employee.overtimeRestricted,
    },
  });
  const [email, phone] = useWatch({ control: form.control, name: ['email', 'phone'] });
  // The same values the schema checks, as in the registration: a phone of signs alone is no phone, and the kiosk confirmation stays (RF-ADM-006 CA1).
  const reachable = email.trim() !== '' || phoneOf(phone) !== '';

  const save = useMutation<EmployeeView, ApiProblem, PersonDraft>({
    mutationFn: (draft) =>
      employeesUpdate(employee.id, draft, { headers: { 'If-Match': employee.etag } }),
    onSuccess: async (saved) => {
      // The record read again is the one saved: its new ETag makes a new form, and the message stays above it.
      queryClient.setQueryData(getEmployeesGetQueryKey(saved.id), saved);
      onSaved(saved.displayName);
      await queryClient.invalidateQueries({ queryKey: getEmployeesListQueryKey() });
    },
    onError: (error) => {
      if (error.status === 412) {
        setFailure({ kind: 'changed' });
        return;
      }

      if (error.status === 404) {
        setFailure({ kind: 'notFound' });
        return;
      }

      if (error.code === 'DuplicateEmployeeCurp') {
        form.setError(
          'curp',
          { message: t(($) => $.page.people.form.curpTaken) },
          { shouldFocus: true },
        );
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
  const text = (
    field: 'givenNames' | 'familyName' | 'secondFamilyName' | 'displayName',
    label: string,
    help?: string,
  ) => (
    <FormField
      description={help}
      error={errors[field]?.message}
      id={idOf(field)}
      label={label}
      required={field === 'givenNames' || field === 'familyName'}
    >
      {(control) => (
        <input
          autoComplete="off"
          className={controlClasses}
          maxLength={NAME_MAX}
          {...control}
          {...form.register(field)}
        />
      )}
    </FormField>
  );
  const code = (field: 'curp' | 'rfc' | 'nss', label: string, max: number) => (
    <FormField error={errors[field]?.message} id={idOf(field)} label={label}>
      {(control) => (
        <input
          autoComplete="off"
          className={`${controlClasses} font-mono uppercase`}
          inputMode={field === 'nss' ? 'numeric' : undefined}
          maxLength={max}
          {...control}
          {...form.register(field)}
        />
      )}
    </FormField>
  );
  const date = (field: 'age16Date' | 'majorityDate', label: string) => (
    <FormField error={errors[field]?.message} id={idOf(field)} label={label}>
      {(control) => (
        <input className={controlClasses} type="date" {...control} {...form.register(field)} />
      )}
    </FormField>
  );

  return (
    <section className="flex flex-col gap-4">
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.people.record.data.intro)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-8"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            onEdit();
            setFailure(null);
            setGeneral([]);
            const contact = values.email !== '' || values.phone !== '';
            save.mutate({
              givenNames: values.givenNames,
              familyName: values.familyName,
              secondFamilyName: orNull(values.secondFamilyName),
              displayName: orNull(values.displayName),
              email: orNull(values.email),
              phone: orNull(values.phone),
              usesKioskOnly: !contact && values.usesKioskOnly,
              curp: orNull(values.curp),
              rfc: orNull(values.rfc),
              nss: orNull(values.nss),
              age16Date: orNull(values.age16Date),
              majorityDate: orNull(values.majorityDate),
              overtimeRestricted: values.overtimeRestricted,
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
            )}
            {text(
              'familyName',
              t(($) => $.page.people.form.familyName),
            )}
            {text(
              'secondFamilyName',
              t(($) => $.page.people.form.secondFamilyName),
            )}
            {text(
              'displayName',
              t(($) => $.page.people.record.data.displayName),
              t(($) => $.page.people.record.data.displayNameHelp),
            )}
          </div>
        </fieldset>
        <fieldset aria-describedby="ficha-contacto-ayuda" className="flex flex-col gap-4">
          <legend className="mb-2 text-heading font-semibold">
            {t(($) => $.page.people.form.contact)}
          </legend>
          <p className="max-w-prose text-muted-foreground" id="ficha-contacto-ayuda">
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
          {!reachable && (
            <KioskConfirmation
              error={errors.usesKioskOnly?.message}
              id={idOf('usesKioskOnly')}
              registration={form.register('usesKioskOnly')}
            />
          )}
        </fieldset>
        <fieldset aria-describedby="ficha-identificadores-ayuda" className="flex flex-col gap-4">
          <legend className="mb-2 text-heading font-semibold">
            {t(($) => $.page.people.record.data.identifiers)}
          </legend>
          <p className="max-w-prose text-muted-foreground" id="ficha-identificadores-ayuda">
            {t(($) => $.page.people.record.data.identifiersHelp)}
          </p>
          <div className="grid gap-4 sm:grid-cols-2">
            {code(
              'curp',
              t(($) => $.page.people.form.curp),
              18,
            )}
            {code(
              'rfc',
              t(($) => $.page.people.record.data.rfc),
              13,
            )}
            {code(
              'nss',
              t(($) => $.page.people.record.data.nss),
              11,
            )}
          </div>
        </fieldset>
        <fieldset aria-describedby="ficha-menor-ayuda" className="flex flex-col gap-4">
          <legend className="mb-2 text-heading font-semibold">
            {t(($) => $.page.people.form.minor)}
          </legend>
          <p className="max-w-prose text-muted-foreground" id="ficha-menor-ayuda">
            {t(($) => $.page.people.form.minorHelp)}
          </p>
          <div className="grid gap-4 sm:grid-cols-2">
            {date(
              'age16Date',
              t(($) => $.page.people.form.age16Date),
            )}
            {date(
              'majorityDate',
              t(($) => $.page.people.form.majorityDate),
            )}
          </div>
        </fieldset>
        <fieldset aria-describedby="ficha-sensible-ayuda" className="flex flex-col gap-4">
          <legend className="mb-2 text-heading font-semibold">
            {t(($) => $.page.people.record.data.sensitive)}
          </legend>
          <label className="flex min-h-touch items-center gap-2" id={idOf('overtimeRestricted')}>
            <input
              aria-describedby="ficha-sensible-ayuda"
              className="size-5"
              type="checkbox"
              {...form.register('overtimeRestricted')}
            />
            {t(($) => $.page.people.record.data.overtimeRestricted)}
          </label>
          <p className="max-w-prose text-muted-foreground" id="ficha-sensible-ayuda">
            {t(($) => $.page.people.record.data.overtimeHelp)}
          </p>
        </fieldset>
        <Messages messages={general} />
        <div>
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.people.record.data.submit)}
          </Button>
        </div>
        {failure?.kind === 'changed' && (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <p>{t(($) => $.page.people.record.data.changed)}</p>
            <div>
              <Button
                onClick={() => {
                  // The version read again has another ETag, which is the key of the form: it starts again from what is saved now.
                  void queryClient.invalidateQueries({
                    queryKey: getEmployeesGetQueryKey(employee.id),
                  });
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.people.record.data.reload)}
              </Button>
            </div>
          </div>
        )}
        {failure?.kind === 'notFound' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.people.record.data.notFound)}
          </p>
        )}
        {failure?.kind === 'other' &&
          (failure.problem.status === 403 ? (
            <ErrorState
              body={t(($) => $.page.people.record.data.forbidden.body)}
              supportCode={failure.problem.supportCode}
              title={t(($) => $.page.people.record.data.forbidden.title)}
            />
          ) : (
            <ErrorState supportCode={failure.problem.supportCode} />
          ))}
      </form>
    </section>
  );
}
