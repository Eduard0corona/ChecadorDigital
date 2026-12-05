import {
  employersCreate,
  employersUpdate,
  getEmployersGetQueryKey,
  getEmployersListQueryKey,
  type ApiProblem,
  type EmployerDraft,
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
import { CircleAlert } from 'lucide-react';
import { useId, useMemo, useState, type ReactNode } from 'react';
import { useForm, useWatch, type UseFormRegisterReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { Messages } from '../schedules/NewSchedulePage';
import { LoadingRows } from '../schedules/SchedulesPage';
import {
  EMPLOYERS,
  JURISDICTIONS,
  PERSON_TYPES,
  STATE_CODES,
  isPersonType,
  isStateCode,
  isValidRfc,
  useEmployer,
  type EmployerSavedState,
} from './employer';

/** The fields of the form, in the order they are shown (and listed in the summary of errors). */
const FIELDS = [
  'legalName',
  'personType',
  'rfc',
  'taxRegime',
  'street',
  'exteriorNumber',
  'interiorNumber',
  'neighborhood',
  'postalCode',
  'municipality',
  'locality',
  'stateCode',
  'legalRepresentativeName',
  'jurisdiction',
] as const;
type Field = (typeof FIELDS)[number];

const isField = (value: string): value is Field => (FIELDS as readonly string[]).includes(value);

const idOf = (field: Field) => `razon-social-${field}`;

/** The address fields of the draft, under `fiscalAddress` (07 §1.3: the errors name their path). */
const ADDRESS_FIELDS = new Set<Field>([
  'street',
  'exteriorNumber',
  'interiorNumber',
  'neighborhood',
  'postalCode',
  'municipality',
  'locality',
  'stateCode',
]);

/** The field of the form a path of an error of the API names (`fiscalAddress.street` is `street`); none for the others. */
function fieldOf(path: string): Field | null {
  const [head, tail] = path.split('.', 2);
  if (head === 'fiscalAddress' && tail !== undefined) {
    return isField(tail) && ADDRESS_FIELDS.has(tail) ? tail : null;
  }

  return head !== undefined && isField(head) && !ADDRESS_FIELDS.has(head) ? head : null;
}

/** What the API answered to a save that the form shows in its place. */
type Failure = { kind: 'changed' } | { kind: 'notFound' } | { kind: 'other'; problem: ApiProblem };

/** UX-091 (RF-ADM-002): a new employer or a change to one. */
export function EmployerFormPage() {
  const { employerId } = useParams();
  return employerId === undefined ? <EmployerForm /> : <EditEmployer employerId={employerId} />;
}

function Page({ name, children }: { name?: string; children: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {name === undefined
          ? t(($) => $.page.employers.form.newTitle)
          : t(($) => $.page.employers.form.editTitle, { name })}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.employers.form.intro)}</p>
      {children}
    </section>
  );
}

/** An employer read from the API (07: GET /employers/{employerId}) and its form. */
function EditEmployer({ employerId }: { employerId: string }) {
  const { t } = useTranslation();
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
            {t(($) => $.page.employers.form.notFound)}
          </p>
        ) : (
          <ErrorState
            onRetry={() => void employer.refetch()}
            supportCode={employer.error.supportCode}
          />
        )}
        <div>
          <Link className="text-primary underline underline-offset-4" to={EMPLOYERS}>
            {t(($) => $.page.employers.form.cancel)}
          </Link>
        </div>
      </section>
    );
  }

  // A new version of the employer is a new form: what the person had written was about the version before.
  return <EmployerForm employer={employer.data} key={employer.data.etag} />;
}

/**
 * The form of an employer (UX-091): its name, its type of person and RFC (RF-ADM-002 CA1: an RFC with an invalid format is not saved, here nor in the
 * API), its tax regime, its fiscal address, its legal representative and its labour jurisdiction. The size band and the SCIAN code are not on the
 * screen (UX-091 does not list them): a change keeps what the API holds, since a PUT carries the whole draft (07 §1.1). An employer read from the API is
 * saved with its ETag (07 §1.6); a new one with its Idempotency-Key.
 */
function EmployerForm({ employer }: { employer?: EmployerView }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<Failure | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const schema = useMemo(() => {
    const required = (max: number, message: string) =>
      z.string().trim().min(1, message).max(max, message);
    const optional = (max: number, message: string) => z.string().trim().max(max, message);
    return z
      .object({
        legalName: required(
          254,
          t(($) => $.page.employers.form.legalNameError),
        ),
        personType: z.string(),
        rfc: z.string().trim().toUpperCase(),
        taxRegime: z
          .string()
          .trim()
          .regex(
            /^(\d{3})?$/,
            t(($) => $.page.employers.form.taxRegimeError),
          ),
        street: required(
          150,
          t(($) => $.page.employers.form.streetError),
        ),
        exteriorNumber: required(
          30,
          t(($) => $.page.employers.form.exteriorNumberError),
        ),
        interiorNumber: optional(
          30,
          t(($) => $.page.employers.form.interiorNumberError),
        ),
        neighborhood: required(
          120,
          t(($) => $.page.employers.form.neighborhoodError),
        ),
        postalCode: z
          .string()
          .trim()
          .regex(
            /^\d{5}$/,
            t(($) => $.page.employers.form.postalCodeError),
          ),
        municipality: required(
          120,
          t(($) => $.page.employers.form.municipalityError),
        ),
        locality: optional(
          120,
          t(($) => $.page.employers.form.localityError),
        ),
        stateCode: z.string().refine(
          isStateCode,
          t(($) => $.page.employers.form.stateError),
        ),
        legalRepresentativeName: optional(
          200,
          t(($) => $.page.employers.form.legalRepresentativeError),
        ),
        jurisdiction: z.string(),
      })
      .superRefine((values, context) => {
        // The RFC depends on the type of person, which is always chosen (it starts as Moral).
        if (!isPersonType(values.personType) || !isValidRfc(values.rfc, values.personType)) {
          context.addIssue({
            code: 'custom',
            path: ['rfc'],
            message: t(($) => $.page.employers.form.rfcError),
          });
        }
      });
  }, [t]);
  const address = employer?.fiscalAddress;
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      legalName: employer?.legalName ?? '',
      personType: employer?.personType ?? 'Moral',
      rfc: employer?.rfc ?? '',
      taxRegime: employer?.taxRegime ?? '',
      street: address?.street ?? '',
      exteriorNumber: address?.exteriorNumber ?? '',
      interiorNumber: address?.interiorNumber ?? '',
      neighborhood: address?.neighborhood ?? '',
      postalCode: address?.postalCode ?? '',
      municipality: address?.municipality ?? '',
      locality: address?.locality ?? '',
      stateCode: address?.stateCode ?? '',
      legalRepresentativeName: employer?.legalRepresentativeName ?? '',
      jurisdiction: employer?.jurisdiction ?? 'Federal',
    },
  });
  const personType = useWatch({ control: form.control, name: 'personType' });

  const keyFor = useIdempotencyKey();
  const save = useMutation<EmployerView, ApiProblem, EmployerDraft>({
    mutationFn: (draft) =>
      employer === undefined
        ? employersCreate(draft, withIdempotencyKey(keyFor(draft)))
        : employersUpdate(employer.id, draft, { headers: { 'If-Match': employer.etag } }),
    onSuccess: async (saved) => {
      queryClient.setQueryData(getEmployersGetQueryKey(saved.id), saved);
      await queryClient.invalidateQueries({ queryKey: getEmployersListQueryKey() });
      const state: EmployerSavedState = {
        employer: { name: saved.legalName, created: employer === undefined },
      };
      await navigate(EMPLOYERS, { state });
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

      if (error.code === 'DuplicateEmployerRfc') {
        form.setError(
          'rfc',
          { message: t(($) => $.page.employers.form.rfcTaken) },
          { shouldFocus: true },
        );
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        const field = fieldOf(path);
        if (field !== null) {
          form.setError(field, { message: messages.join(' ') }, { shouldFocus: true });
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
    field: Exclude<Field, 'personType' | 'stateCode' | 'jurisdiction'>,
    label: string,
    options: {
      required?: boolean;
      description?: string;
      maxLength: number;
      inputMode?: 'numeric';
      autoComplete?: string;
      className?: string;
      mono?: boolean;
    },
  ) => (
    <FormField
      className={options.className}
      description={options.description}
      error={errors[field]?.message}
      id={idOf(field)}
      label={label}
      required={options.required ?? false}
    >
      {(control) => (
        <input
          autoComplete={options.autoComplete ?? 'off'}
          className={
            options.mono === true ? `${controlClasses} font-mono uppercase` : controlClasses
          }
          inputMode={options.inputMode}
          maxLength={options.maxLength}
          {...control}
          {...form.register(field)}
        />
      )}
    </FormField>
  );

  return (
    <Page name={employer?.legalName}>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            setGeneral([]);
            const draft: EmployerDraft = {
              legalName: values.legalName,
              rfc: values.rfc,
              personType: values.personType,
              taxRegime: values.taxRegime === '' ? null : values.taxRegime,
              fiscalAddress: {
                street: values.street,
                exteriorNumber: values.exteriorNumber,
                interiorNumber: values.interiorNumber === '' ? null : values.interiorNumber,
                neighborhood: values.neighborhood,
                postalCode: values.postalCode,
                municipality: values.municipality,
                locality: values.locality === '' ? null : values.locality,
                stateCode: values.stateCode,
              },
              legalRepresentativeName:
                values.legalRepresentativeName === '' ? null : values.legalRepresentativeName,
              companySizeBand: employer?.companySizeBand ?? null,
              scianCode: employer?.scianCode ?? null,
              jurisdiction: values.jurisdiction,
            };
            save.mutate(draft);
          })(event)
        }
      >
        {text(
          'legalName',
          t(($) => $.page.employers.form.legalName),
          {
            required: true,
            maxLength: 254,
            autoComplete: 'organization',
          },
        )}
        <Choice
          error={errors.personType?.message}
          field="personType"
          label={t(($) => $.page.employers.form.personType)}
          options={PERSON_TYPES.map((value) => ({
            value,
            label: t(($) => $.page.employers.personTypes[value]),
          }))}
          register={form.register('personType')}
        />
        <div className="grid gap-4 sm:grid-cols-2">
          {text(
            'rfc',
            t(($) => $.page.employers.form.rfc),
            {
              required: true,
              maxLength: 13,
              mono: true,
              description:
                personType === 'Physical'
                  ? t(($) => $.page.employers.form.rfcHelpPhysical)
                  : t(($) => $.page.employers.form.rfcHelpMoral),
            },
          )}
          {text(
            'taxRegime',
            t(($) => $.page.employers.form.taxRegime),
            {
              maxLength: 3,
              inputMode: 'numeric',
              description: t(($) => $.page.employers.form.taxRegimeHelp),
            },
          )}
        </div>
        <fieldset className="flex flex-col gap-4 rounded-card border border-border p-4">
          <legend className="px-1 font-semibold">{t(($) => $.page.employers.form.address)}</legend>
          {text(
            'street',
            t(($) => $.page.employers.form.street),
            {
              required: true,
              maxLength: 150,
            },
          )}
          <div className="grid gap-4 sm:grid-cols-2">
            {text(
              'exteriorNumber',
              t(($) => $.page.employers.form.exteriorNumber),
              {
                required: true,
                maxLength: 30,
              },
            )}
            {text(
              'interiorNumber',
              t(($) => $.page.employers.form.interiorNumber),
              {
                maxLength: 30,
              },
            )}
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            {text(
              'neighborhood',
              t(($) => $.page.employers.form.neighborhood),
              {
                required: true,
                maxLength: 120,
              },
            )}
            {text(
              'postalCode',
              t(($) => $.page.employers.form.postalCode),
              {
                required: true,
                maxLength: 5,
                inputMode: 'numeric',
                autoComplete: 'postal-code',
              },
            )}
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            {text(
              'municipality',
              t(($) => $.page.employers.form.municipality),
              {
                required: true,
                maxLength: 120,
              },
            )}
            {text(
              'locality',
              t(($) => $.page.employers.form.locality),
              { maxLength: 120 },
            )}
          </div>
          <FormField
            error={errors.stateCode?.message}
            id={idOf('stateCode')}
            label={t(($) => $.page.employers.form.state)}
            required
          >
            {(control) => (
              <select className={controlClasses} {...control} {...form.register('stateCode')}>
                <option value="">{t(($) => $.page.employers.form.statePlaceholder)}</option>
                {STATE_CODES.map((code) => (
                  <option key={code} value={code}>
                    {t(($) => $.geo.states[code])}
                  </option>
                ))}
              </select>
            )}
          </FormField>
        </fieldset>
        {text(
          'legalRepresentativeName',
          t(($) => $.page.employers.form.legalRepresentative),
          {
            maxLength: 200,
            description: t(($) => $.page.employers.form.legalRepresentativeHelp),
          },
        )}
        <Choice
          description={t(($) => $.page.employers.form.jurisdictionHelp)}
          error={errors.jurisdiction?.message}
          field="jurisdiction"
          label={t(($) => $.page.employers.form.jurisdiction)}
          options={JURISDICTIONS.map((value) => ({
            value,
            label: t(($) => $.page.employers.jurisdictions[value]),
          }))}
          register={form.register('jurisdiction')}
        />
        <Messages messages={general} />
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={save.isPending} disabled={save.isPending} type="submit">
            {t(($) => $.page.employers.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={EMPLOYERS}>{t(($) => $.page.employers.form.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'changed' && employer !== undefined && (
          <div className="flex flex-col gap-3 rounded-card border border-border p-4" role="alert">
            <p>{t(($) => $.page.employers.form.changed)}</p>
            <div>
              <Button
                onClick={() => {
                  // The version read again has another ETag, which is the key of the form: it starts again from what is saved now.
                  void queryClient.invalidateQueries({
                    queryKey: getEmployersGetQueryKey(employer.id),
                  });
                }}
                type="button"
                variant="outline"
              >
                {t(($) => $.page.employers.form.reload)}
              </Button>
            </div>
          </div>
        )}
        {failure?.kind === 'notFound' && (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.employers.form.notFound)}
          </p>
        )}
        {failure?.kind === 'other' &&
          (failure.problem.status === 403 ? (
            <ErrorState
              body={t(($) => $.page.employers.form.forbidden.body)}
              supportCode={failure.problem.supportCode}
              title={t(($) => $.page.employers.form.forbidden.title)}
            />
          ) : (
            <ErrorState supportCode={failure.problem.supportCode} />
          ))}
      </form>
    </Page>
  );
}

/** A choice between a few values (radio buttons in a fieldset), with its error tied to the group. */
function Choice({
  field,
  label,
  description,
  options,
  error,
  register,
}: {
  field: 'personType' | 'jurisdiction';
  label: string;
  description?: string;
  options: { value: string; label: string }[];
  error?: string;
  register: UseFormRegisterReturn;
}) {
  const id = idOf(field);
  const described = [description ? `${id}-description` : null, error ? `${id}-error` : null]
    .filter(Boolean)
    .join(' ');
  return (
    <fieldset
      aria-describedby={described === '' ? undefined : described}
      className="flex flex-col gap-2"
      id={id}
      tabIndex={-1}
    >
      <legend className="mb-1 text-label font-medium">{label}</legend>
      {description && (
        <p className="text-note text-muted-foreground" id={`${id}-description`}>
          {description}
        </p>
      )}
      <div className="flex flex-wrap gap-4">
        {options.map((option) => (
          <label className="flex min-h-touch items-center gap-2" key={option.value}>
            <input className="size-5" type="radio" value={option.value} {...register} />
            {option.label}
          </label>
        ))}
      </div>
      {error && (
        <p className="flex items-center gap-1 text-label text-status-danger" id={`${id}-error`}>
          <CircleAlert aria-hidden="true" className="size-4" />
          {error}
        </p>
      )}
    </fieldset>
  );
}
