import {
  employerRegistrationsCreate,
  getEmployerRegistrationsListQueryKey,
  getEmployersGetQueryKey,
  getWorkSitesListQueryKey,
  type ApiProblem,
  type EmployerRegistrationDraft,
  type EmployerRegistrationView,
  type EmployerView,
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
import { useEffect, useId, useMemo, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import { BackToEmployers, useWorkSites } from './EmployerRegistrationsPage';
import {
  isValidRegistrationNumber,
  registrationsPath,
  useEmployer,
  type RegistrationSavedState,
} from './employer';

/** The fields of the form, in the order they are shown (and listed in the summary of errors). */
const FIELDS = ['registrationNumber', 'workSiteId'] as const;
type Field = (typeof FIELDS)[number];

const isField = (value: string): value is Field => (FIELDS as readonly string[]).includes(value);

const idOf = (field: Field) => `registro-patronal-${field}`;

/** What the API answered to a save that the form shows in its place. */
type Failure = { kind: 'inactive' } | { kind: 'notFound' } | { kind: 'other'; problem: ApiProblem };

/** UX-091 (RF-ADM-002): a new registration of an employer with the IMSS. */
export function NewEmployerRegistrationPage() {
  const { t } = useTranslation();
  const { employerId = '' } = useParams();
  const employer = useEmployer(employerId);

  if (employer.isPending) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        <LoadingRows />
      </section>
    );
  }

  if (employer.isError) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        {employer.error.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.employers.registrations.form.notFound)}
          </p>
        ) : (
          <ErrorState
            onRetry={() => void employer.refetch()}
            supportCode={employer.error.supportCode}
          />
        )}
        <BackToEmployers />
      </section>
    );
  }

  return <RegistrationForm employer={employer.data} />;
}

/**
 * The form of a registration (UX-091): its number (11 characters, as the API checks it) and, when it is of one, the work site; the choices are the
 * active work sites where the employer operates, since the API rejects any other (`workSiteId`). It goes with its Idempotency-Key.
 */
function RegistrationForm({ employer }: { employer: EmployerView }) {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const sites = useWorkSites();
  const choices = sites.items
    .filter((site) => site.status === 'Active' && site.employerIds.includes(employer.id))
    .sort((a, b) => a.name.localeCompare(b.name, 'es-MX'));
  const schema = useMemo(
    () =>
      z.object({
        registrationNumber: z
          .string()
          .trim()
          .toUpperCase()
          .refine(
            isValidRegistrationNumber,
            t(($) => $.page.employers.registrations.form.numberError),
          ),
        workSiteId: z.string(),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { registrationNumber: '', workSiteId: '' },
  });
  const list = registrationsPath(employer.id);
  // A work site chosen that is no longer a choice once every site is read again (it became inactive, as a 409 `ReferenceInactive` says) leaves the
  // value as it left the screen, where the select already shows the whole employer: otherwise the form would send it again and get the same 409.
  const chosenSite = useWatch({ control: form.control, name: 'workSiteId' });
  const sitesRead = sites.query.isSuccess && !sites.query.hasNextPage && !sites.query.isFetching;
  const siteGone =
    sitesRead && chosenSite !== '' && !choices.some((site) => site.id === chosenSite);
  useEffect(() => {
    if (siteGone) {
      form.setValue('workSiteId', '');
      form.setError('workSiteId', {
        message: t(($) => $.page.employers.registrations.form.workSiteGone),
      });
    }
  }, [siteGone, form, t]);

  const keyFor = useIdempotencyKey();
  const save = useMutation<EmployerRegistrationView, ApiProblem, EmployerRegistrationDraft>({
    mutationFn: (draft) =>
      employerRegistrationsCreate(employer.id, draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (saved) => {
      await queryClient.invalidateQueries({
        queryKey: getEmployerRegistrationsListQueryKey(employer.id),
      });
      const state: RegistrationSavedState = { registration: { number: saved.registrationNumber } };
      await navigate(list, { state });
    },
    onError: (error) => {
      if (error.code === 'DuplicateRegistrationNumber') {
        form.setError(
          'registrationNumber',
          { message: t(($) => $.page.employers.registrations.form.numberTaken) },
          { shouldFocus: true },
        );
        return;
      }

      if (error.code === 'ReferenceInactive') {
        setFailure({ kind: 'inactive' });
        // The employer or the work site became inactive after they were read: reading them again drops the site from the choices and, for the
        // employer, the way to a new registration from the list.
        void queryClient.invalidateQueries({ queryKey: getEmployersGetQueryKey(employer.id) });
        void queryClient.invalidateQueries({ queryKey: getWorkSitesListQueryKey() });
        return;
      }

      if (error.status === 404) {
        setFailure({ kind: 'notFound' });
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        if (isField(path)) {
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

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? FIELDS.flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: idOf(field), message }] : [];
        })
      : [];

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.employers.registrations.form.title, { name: employer.legalName })}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.employers.registrations.form.intro)}
      </p>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            save.mutate({
              registrationNumber: values.registrationNumber,
              workSiteId: values.workSiteId === '' ? null : values.workSiteId,
            });
          })(event)
        }
      >
        <FormField
          description={t(($) => $.page.employers.registrations.form.numberHelp)}
          error={errors.registrationNumber?.message}
          id={idOf('registrationNumber')}
          label={t(($) => $.page.employers.registrations.form.number)}
          required
        >
          {(control) => (
            <input
              autoComplete="off"
              className={`${controlClasses} font-mono uppercase`}
              maxLength={11}
              {...control}
              {...form.register('registrationNumber')}
            />
          )}
        </FormField>
        <FormField
          description={t(($) => $.page.employers.registrations.form.workSiteHelp)}
          error={errors.workSiteId?.message}
          id={idOf('workSiteId')}
          label={t(($) => $.page.employers.registrations.form.workSite)}
        >
          {(control) => (
            <select
              aria-busy={sites.query.isPending}
              className={controlClasses}
              {...control}
              {...form.register('workSiteId')}
            >
              <option value="">
                {t(($) => $.page.employers.registrations.form.wholeEmployer)}
              </option>
              {choices.map((site) => (
                <option key={site.id} value={site.id}>
                  {site.name}
                </option>
              ))}
            </select>
          )}
        </FormField>
        {sites.query.isError && (
          <ErrorState
            onRetry={() => void sites.query.refetch()}
            supportCode={sites.query.error.supportCode}
          />
        )}
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.employers.registrations.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={list}>{t(($) => $.page.employers.registrations.form.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'inactive' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.employers.registrations.form.inactive)}
          </p>
        )}
        {failure?.kind === 'notFound' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.employers.registrations.form.notFound)}
          </p>
        )}
        {failure?.kind === 'other' &&
          (failure.problem.status === 403 ? (
            <ErrorState
              body={t(($) => $.page.employers.registrations.form.forbidden.body)}
              supportCode={failure.problem.supportCode}
              title={t(($) => $.page.employers.registrations.form.forbidden.title)}
            />
          ) : (
            <ErrorState supportCode={failure.problem.supportCode} />
          ))}
      </form>
    </section>
  );
}
