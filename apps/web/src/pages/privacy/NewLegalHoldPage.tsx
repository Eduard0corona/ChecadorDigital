import {
  employersList,
  getEmployersListQueryKey,
  getLegalHoldsListQueryKey,
  getWorkSitesListQueryKey,
  legalHoldsCreate,
  useEmployeesList,
  workSitesList,
  type ApiProblem,
  type EmployeePage,
  type LegalHoldView,
  type PlaceLegalHoldDraft,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient, type UseQueryResult } from '@tanstack/react-query';
import { CircleAlert } from 'lucide-react';
import { useDeferredValue, useId, useMemo, useState, type ReactNode } from 'react';
import { useForm, useWatch, type UseFormRegisterReturn } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useRecentAuthentication } from '../../app/session';
import { ReauthNotice } from '../network/ReauthNotice';
import { pageParams, PAGE_SIZE, usePages } from '../schedules/paging';
import type { Choice } from '../schedules/targets';
import {
  CASE_REFERENCE_MAX,
  CATEGORIES,
  LEGAL_HOLDS,
  REASON_MAX,
  SCOPE_TYPES,
  fieldErrors,
  holdFailureOf,
  subjectLink,
  type DraftField,
  type HoldFailure,
} from './legalHolds';
import type { PlacedState } from './LegalHoldsPage';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The most workers a search shows: the person narrows it by writing more. */
const SEARCH_LIMIT = 20;

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  scopeType: 'congelamiento-alcance',
  scopeId: 'congelamiento-sujeto',
  categories: 'congelamiento-categorias',
  periodFrom: 'congelamiento-desde',
  periodTo: 'congelamiento-hasta',
  caseReference: 'congelamiento-expediente',
  reason: 'congelamiento-motivo',
} as const;

type Field = keyof typeof ids;

const FIELDS = Object.keys(ids) as Field[];

/** Where the errors of the API go (07 §1.3): the fields of the body are the fields of the form. */
const fieldOf: Record<DraftField, Field> = {
  scopeType: 'scopeType',
  scopeId: 'scopeId',
  categories: 'categories',
  periodFrom: 'periodFrom',
  periodTo: 'periodTo',
  caseReference: 'caseReference',
  reason: 'reason',
};

/**
 * UX-099, "Nuevo congelamiento" (D28, D56, RF-AUT-008; 07: POST /legal-holds): a hold of a worker, a work site, an employer or the whole organization,
 * with the categories of data it freezes (at least one, none chosen beforehand, D56), optionally only for the data of some days, and its case reference
 * and reason. Placing it asks for a recent authentication (07 §2.2), so without it the page asks to confirm the identity first; the sign-in comes back
 * here.
 */
export function NewLegalHoldPage() {
  const recent = useRecentAuthentication();
  return <Page>{recent ? <HoldForm /> : <ReauthPanel />}</Page>;
}

function Page({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.legalHolds.form.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.legalHolds.form.intro)}</p>
      {children}
    </section>
  );
}

function ReauthPanel({ expired = false }: { expired?: boolean }) {
  const { t } = useTranslation();
  return (
    <div className="rounded-card border border-border p-4">
      <ReauthNotice
        expired={expired}
        texts={{
          title: t(($) => $.page.legalHolds.reauth.title),
          body: t(($) => $.page.legalHolds.reauth.body),
          expired: t(($) => $.page.legalHolds.reauth.expired),
        }}
      />
    </div>
  );
}

/**
 * Every work site or employer of the tenant, active or not (07: GET /work-sites and GET /employers, Organization.View), read page by page; only the list
 * of the kind chosen. A hold may name one that closed: the case is often about the past.
 */
function useSubjectChoices(scopeType: string) {
  const { t } = useTranslation();
  const workSites = usePages({
    queryKey: [...getWorkSitesListQueryKey({ limit: PAGE_SIZE }), 'legal-hold-subjects'],
    fetchPage: (cursor, signal) => workSitesList(pageParams({}, cursor), { signal }),
    enabled: scopeType === 'WorkSite',
  });
  const employers = usePages({
    queryKey: [...getEmployersListQueryKey({ limit: PAGE_SIZE }), 'legal-hold-subjects'],
    fetchPage: (cursor, signal) => employersList(pageParams({}, cursor), { signal }),
    enabled: scopeType === 'Employer',
  });
  switch (scopeType) {
    case 'WorkSite':
      return {
        query: workSites.query,
        choices: workSites.items.map((site) => ({
          id: site.id,
          label:
            site.status === 'Active'
              ? site.name
              : t(($) => $.page.legalHolds.form.inactiveSite, { name: site.name }),
        })),
      };
    case 'Employer':
      return {
        query: employers.query,
        choices: employers.items.map((employer) => ({
          id: employer.id,
          label:
            employer.status === 'Active'
              ? employer.legalName
              : t(($) => $.page.legalHolds.form.inactiveEmployer, { name: employer.legalName }),
        })),
      };
    default:
      return null;
  }
}

/** What the API answered that the form shows outside its fields. */
interface FormFailure {
  kind: HoldFailure;
  problem: ApiProblem;
  /** The subject of the draft, for the link of a placement whose answer was lost. */
  link: string;
}

function HoldForm() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<FormFailure | null>(null);
  const [search, setSearch] = useState('');
  const [chosenWorker, setChosenWorker] = useState<Choice | null>(null);
  const schema = useMemo(
    () =>
      z
        .object({
          scopeType: z.enum(SCOPE_TYPES),
          scopeId: z.string(),
          categories: z.array(z.enum(CATEGORIES)).min(
            1,
            t(($) => $.page.legalHolds.form.categoriesError),
          ),
          periodFrom: z.string(),
          periodTo: z.string(),
          caseReference: z
            .string()
            .trim()
            .min(
              1,
              t(($) => $.page.legalHolds.form.caseReferenceError),
            )
            .max(
              CASE_REFERENCE_MAX,
              t(($) => $.page.legalHolds.form.caseReferenceError),
            ),
          reason: z
            .string()
            .trim()
            .min(
              1,
              t(($) => $.page.legalHolds.form.reasonError),
            )
            .max(
              REASON_MAX,
              t(($) => $.page.legalHolds.form.reasonError),
            ),
        })
        .superRefine((values, context) => {
          if (values.scopeType !== 'Tenant' && values.scopeId === '') {
            context.addIssue({
              code: 'custom',
              path: ['scopeId'],
              message: t(($) => $.page.legalHolds.form.subjectError),
            });
          }

          if (values.periodFrom !== '' && !DATE.test(values.periodFrom)) {
            context.addIssue({
              code: 'custom',
              path: ['periodFrom'],
              message: t(($) => $.page.legalHolds.form.periodFromError),
            });
          }

          if (
            values.periodTo !== '' &&
            (!DATE.test(values.periodTo) ||
              (DATE.test(values.periodFrom) && values.periodTo < values.periodFrom))
          ) {
            context.addIssue({
              code: 'custom',
              path: ['periodTo'],
              message: t(($) => $.page.legalHolds.form.periodToError),
            });
          }
        }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      scopeType: 'Employee',
      scopeId: '',
      categories: [],
      periodFrom: '',
      periodTo: '',
      caseReference: '',
      reason: '',
    },
  });
  const scopeType = useWatch({ control: form.control, name: 'scopeType' });
  const scopeId = useWatch({ control: form.control, name: 'scopeId' });
  const subjects = useSubjectChoices(scopeType);
  const query = useDeferredValue(search.trim());
  // Every worker, with a termination or not: a claim is often about someone who no longer works there (07: GET /employees without `status`).
  const workers = useEmployeesList(
    { search: query, limit: SEARCH_LIMIT },
    { query: { enabled: scopeType === 'Employee' && query !== '' } },
  );
  const found: Choice[] =
    workers.data?.items.map((worker) => {
      const label =
        worker.employeeNumber === null
          ? worker.displayName
          : t(($) => $.page.legalHolds.form.employee, {
              name: worker.displayName,
              number: worker.employeeNumber,
            });
      return {
        id: worker.id,
        label:
          worker.status === 'Terminated'
            ? t(($) => $.page.legalHolds.form.terminated, { label })
            : label,
      };
    }) ?? [];
  // The worker chosen stays in the list while the person searches another name, so the choice is never hidden.
  const workerChoices =
    chosenWorker !== null &&
    chosenWorker.id === scopeId &&
    !found.some((worker) => worker.id === chosenWorker.id)
      ? [chosenWorker, ...found]
      : found;

  const keyFor = useIdempotencyKey();
  const place = useMutation<LegalHoldView, ApiProblem, PlaceLegalHoldDraft>({
    mutationFn: (draft) => legalHoldsCreate(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (saved) => {
      await queryClient.invalidateQueries({ queryKey: getLegalHoldsListQueryKey() });
      const state: PlacedState = { placed: saved.caseReference };
      await navigate(LEGAL_HOLDS, { state });
    },
    onError: (error, draft) => {
      const kind = holdFailureOf(error);
      const link = subjectLink(draft.scopeType ?? '', draft.scopeId);
      if (kind === 'notFound' && draft.scopeType !== 'Tenant') {
        // 07 §1.3: the subject is not of the organization or out of reach, the same answer for both.
        form.setError(
          'scopeId',
          { message: t(($) => $.page.legalHolds.form.subjectNotFound) },
          { shouldFocus: true },
        );
        return;
      }

      const placed = fieldErrors(error);
      if (placed.length === 0) {
        setFailure({ kind, problem: error, link });
        return;
      }

      placed.forEach(({ field, message }, index) => {
        form.setError(fieldOf[field], { message }, { shouldFocus: index === 0 });
      });
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? FIELDS.flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];

  if (failure?.kind === 'reauth') {
    return <ReauthPanel expired />;
  }

  return (
    <>
      <FormErrorSummary errors={summary} />
      <form
        className="flex flex-col gap-6"
        noValidate
        onSubmit={(event) =>
          void form.handleSubmit((values) => {
            setFailure(null);
            place.mutate({
              scopeType: values.scopeType,
              scopeId: values.scopeType === 'Tenant' ? null : values.scopeId,
              categories: [...values.categories],
              periodFrom: values.periodFrom === '' ? null : values.periodFrom,
              periodTo: values.periodTo === '' ? null : values.periodTo,
              caseReference: values.caseReference,
              reason: values.reason,
            });
          })(event)
        }
      >
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.scopeType?.message}
            id={ids.scopeType}
            label={t(($) => $.page.legalHolds.form.scope)}
            required
          >
            {(control) => {
              const registered = form.register('scopeType');
              return (
                <select
                  className={controlClasses}
                  {...control}
                  {...registered}
                  onChange={(event) => {
                    form.setValue('scopeId', '');
                    form.clearErrors('scopeId');
                    setChosenWorker(null);
                    void registered.onChange(event);
                  }}
                >
                  {SCOPE_TYPES.map((type) => (
                    <option key={type} value={type}>
                      {t(($) => $.page.legalHolds.form.scopes[type])}
                    </option>
                  ))}
                </select>
              );
            }}
          </FormField>
          {subjects !== null && (
            <FormField
              error={errors.scopeId?.message}
              id={ids.scopeId}
              label={t(($) =>
                scopeType === 'WorkSite'
                  ? $.page.legalHolds.form.workSite
                  : $.page.legalHolds.form.employer,
              )}
              required
            >
              {(control) => (
                <select
                  aria-busy={subjects.query.isFetching}
                  className={controlClasses}
                  {...control}
                  {...form.register('scopeId')}
                >
                  <option value="">
                    {t(($) =>
                      scopeType === 'WorkSite'
                        ? $.page.legalHolds.form.workSitePlaceholder
                        : $.page.legalHolds.form.employerPlaceholder,
                    )}
                  </option>
                  {subjects.choices.map((choice) => (
                    <option key={choice.id} value={choice.id}>
                      {choice.label}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
          )}
        </div>
        {subjects?.query.isError && (
          <ErrorState
            onRetry={() => void subjects.query.refetch()}
            supportCode={subjects.query.error.supportCode}
          />
        )}

        {scopeType === 'Employee' && (
          <WorkerSearch
            choices={workerChoices}
            error={errors.scopeId?.message}
            onChoose={setChosenWorker}
            onSearch={setSearch}
            register={form.register('scopeId')}
            search={search}
            workers={workers}
          />
        )}

        <fieldset
          aria-describedby={`${ids.categories}-help${errors.categories ? ` ${ids.categories}-error` : ''}`}
          className="flex flex-col gap-2"
          id={ids.categories}
          tabIndex={-1}
        >
          <legend className="mb-1 text-label font-medium">
            {t(($) => $.page.legalHolds.form.categories)}
          </legend>
          <p className="text-note text-muted-foreground" id={`${ids.categories}-help`}>
            {t(($) => $.page.legalHolds.form.categoriesHelp)}
          </p>
          <div className="grid gap-2 sm:grid-cols-2">
            {CATEGORIES.map((category) => (
              <label className="flex min-h-touch items-start gap-2" key={category}>
                <input
                  className="mt-1 size-5 shrink-0"
                  type="checkbox"
                  value={category}
                  {...form.register('categories')}
                />
                <span className="flex flex-col">
                  <span>{t(($) => $.page.legalHolds.categories[category])}</span>
                  <span className="text-note text-muted-foreground">
                    {t(($) => $.page.legalHolds.categoryHelp[category])}
                  </span>
                </span>
              </label>
            ))}
          </div>
          {errors.categories?.message !== undefined && (
            <FieldError id={`${ids.categories}-error`} message={errors.categories.message} />
          )}
        </fieldset>

        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            description={t(($) => $.page.legalHolds.form.periodHelp)}
            error={errors.periodFrom?.message}
            id={ids.periodFrom}
            label={t(($) => $.page.legalHolds.form.periodFrom)}
          >
            {(control) => (
              <input
                className={controlClasses}
                type="date"
                {...control}
                {...form.register('periodFrom')}
              />
            )}
          </FormField>
          <FormField
            error={errors.periodTo?.message}
            id={ids.periodTo}
            label={t(($) => $.page.legalHolds.form.periodTo)}
          >
            {(control) => (
              <input
                className={controlClasses}
                type="date"
                {...control}
                {...form.register('periodTo')}
              />
            )}
          </FormField>
        </div>
        <FormField
          description={t(($) => $.page.legalHolds.form.caseReferenceHelp)}
          error={errors.caseReference?.message}
          id={ids.caseReference}
          label={t(($) => $.page.legalHolds.form.caseReference)}
          required
        >
          {(control) => (
            <input
              autoComplete="off"
              className={controlClasses}
              maxLength={CASE_REFERENCE_MAX}
              {...control}
              {...form.register('caseReference')}
            />
          )}
        </FormField>
        <FormField
          description={t(($) => $.page.legalHolds.form.reasonHelp)}
          error={errors.reason?.message}
          id={ids.reason}
          label={t(($) => $.page.legalHolds.form.reason)}
          required
        >
          {(control) => (
            <textarea
              className={controlClasses}
              maxLength={REASON_MAX}
              rows={3}
              {...control}
              {...form.register('reason')}
            />
          )}
        </FormField>
        {failure !== null && <PlaceFailureText failure={failure} />}
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={place.isPending} disabled={place.isPending} type="submit">
            {t(($) => $.page.legalHolds.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={LEGAL_HOLDS}>{t(($) => $.page.legalHolds.form.cancel)}</Link>
          </Button>
        </div>
      </form>
    </>
  );
}

/** The search of a worker by name or number, with the workers found as choices (only the summaries of the list: name, number and status). */
function WorkerSearch({
  search,
  onSearch,
  choices,
  workers,
  register,
  onChoose,
  error,
}: {
  search: string;
  onSearch: (search: string) => void;
  choices: Choice[];
  workers: UseQueryResult<EmployeePage, ApiProblem>;
  register: UseFormRegisterReturn;
  onChoose: (choice: Choice) => void;
  error: string | undefined;
}) {
  const { t } = useTranslation();
  const searchId = useId();
  return (
    <div className="flex flex-col gap-4">
      <FormField
        description={t(($) => $.page.legalHolds.form.searchHelp)}
        id={searchId}
        label={t(($) => $.page.legalHolds.form.search)}
      >
        {(control) => (
          <input
            autoComplete="off"
            className={controlClasses}
            onChange={(event) => {
              onSearch(event.target.value);
            }}
            type="search"
            value={search}
            {...control}
          />
        )}
      </FormField>
      <fieldset
        aria-busy={workers.isFetching}
        aria-describedby={error ? `${ids.scopeId}-error` : undefined}
        className="flex flex-col gap-2"
        id={ids.scopeId}
        tabIndex={-1}
      >
        <legend className="mb-2 text-label font-medium">
          {t(($) => $.page.legalHolds.form.results)}
        </legend>
        {choices.map((choice) => (
          <label className="flex min-h-touch items-center gap-2" key={choice.id}>
            <input
              className="size-5"
              type="radio"
              value={choice.id}
              {...register}
              onChange={(event) => {
                onChoose(choice);
                void register.onChange(event);
              }}
            />
            {choice.label}
          </label>
        ))}
        {workers.isSuccess && choices.length === 0 && (
          <p className="text-muted-foreground">{t(($) => $.page.legalHolds.form.noResults)}</p>
        )}
        {error !== undefined && <FieldError id={`${ids.scopeId}-error`} message={error} />}
      </fieldset>
      {workers.isError && (
        <ErrorState
          onRetry={() => void workers.refetch()}
          supportCode={workers.error.supportCode}
        />
      )}
    </div>
  );
}

function FieldError({ id, message }: { id: string; message: string }) {
  return (
    <p className="flex items-center gap-1 text-label text-status-danger" id={id}>
      <CircleAlert aria-hidden="true" className="size-4" />
      {message}
    </p>
  );
}

/** What a failed placement says outside its fields, in its own words or as the error state with its support code. */
function PlaceFailureText({ failure }: { failure: FormFailure }) {
  const { t } = useTranslation();
  const { kind, problem } = failure;
  switch (kind) {
    case 'forbidden':
      return (
        <ErrorState
          body={t(($) => $.page.legalHolds.form.forbidden.body)}
          supportCode={problem.supportCode}
          title={t(($) => $.page.legalHolds.form.forbidden.title)}
        />
      );
    case 'unreachable':
      return (
        <ErrorState
          body={t(($) => $.page.legalHolds.form.unreachable)}
          supportCode={problem.supportCode}
        />
      );
    case 'applied':
      return (
        <div className="flex flex-col gap-2" role="alert">
          <p>{t(($) => $.page.legalHolds.form.applied)}</p>
          <Link className="text-primary underline underline-offset-4" to={failure.link}>
            {t(($) => $.page.legalHolds.form.appliedLink)}
          </Link>
        </div>
      );
    case 'notFound':
      return <p role="alert">{t(($) => $.page.legalHolds.form.subjectNotFound)}</p>;
    case 'busy':
    case 'running':
    case 'precondition':
      return <p role="alert">{t(($) => $.page.legalHolds.form[kind])}</p>;
    default:
      return <ErrorState supportCode={problem.supportCode} />;
  }
}
