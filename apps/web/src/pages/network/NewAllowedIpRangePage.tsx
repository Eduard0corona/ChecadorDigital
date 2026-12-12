import { keyFromSelector, type SelectorKey } from 'i18next';
import {
  allowedIpRangesCreate,
  getAllowedIpRangesListQueryKey,
  type AllowedIpRangeDraft,
  type AllowedIpRangeView,
  type ApiProblem,
} from '@jornada/api-client';
import {
  Button,
  ErrorState,
  FormErrorSummary,
  FormField,
  addDays,
  controlClasses,
  zodResolver,
} from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useRecentAuthentication } from '../../app/session';
import { useStructureChoices } from '../schedules/targets';
import { LIST, type AddedState } from './OfficeNetworkPage';
import { ReauthNotice } from './ReauthNotice';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/** The longest text of a network (06 `Cidr` vc(43)); the API reads the rest of its shape and answers its reason. */
const CIDR_MAX = 43;

const LABEL_MAX = 100;

const SCOPES = ['Tenant', 'WorkSite'] as const;

/** The ids of the controls, which the summary of errors links to. */
const ids = {
  cidr: 'red-cidr',
  label: 'red-descripcion',
  scopeType: 'red-nivel',
  workSiteId: 'red-centro',
  validFrom: 'red-desde',
  lastDay: 'red-ultimo-dia',
} as const;

type Field = keyof typeof ids;

const FIELDS = Object.keys(ids) as Field[];

/** Where the errors of the API go (07 §1.3): `validTo`, the first day the network no longer counts, is the field of its last day. */
const fieldOf: Partial<Record<string, Field>> = {
  cidr: 'cidr',
  label: 'label',
  scopeType: 'scopeType',
  scopeId: 'workSiteId',
  validFrom: 'validFrom',
  validTo: 'lastDay',
};

/**
 * UX-092, "Red de la oficina": a new network of the whole organization or of an active work site (07: POST /allowed-ip-ranges, RF-VER-009), from a
 * day and with or without a last day. The API reads the CIDR exactly and answers the reason of what it refuses (bits after the prefix, a prefix too
 * wide), so the form only asks for something with a prefix. Saving asks for a recent authentication (07 §2.2), so without it the page asks to confirm
 * the identity first; the sign-in comes back here.
 */
export function NewAllowedIpRangePage() {
  const recent = useRecentAuthentication();
  return <Page>{recent ? <RangeForm /> : <ReauthPanel />}</Page>;
}

function Page({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  const headingId = useId();
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.network.form.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.network.form.intro)}</p>
      {children}
    </section>
  );
}

function ReauthPanel({ expired = false }: { expired?: boolean }) {
  return (
    <div className="rounded-card border border-border p-4">
      <ReauthNotice expired={expired} />
    </div>
  );
}

function RangeForm() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  // The work site whose row led here (UX-092: "Agregar red de la oficina" in the list of work sites), if any.
  const site = useSearchParams()[0].get('centro');
  const queryClient = useQueryClient();
  const [failure, setFailure] = useState<
    { kind: 'reauth' } | { kind: 'other'; problem: ApiProblem } | null
  >(null);
  const schema = useMemo(
    () =>
      z
        .object({
          cidr: z
            .string()
            .trim()
            .min(
              1,
              t(($) => $.page.network.form.cidrError),
            )
            .max(
              CIDR_MAX,
              t(($) => $.page.network.form.cidrError),
            )
            .refine(
              (cidr) => cidr.includes('/'),
              t(($) => $.page.network.form.cidrError),
            ),
          label: z
            .string()
            .trim()
            .min(
              1,
              t(($) => $.page.network.form.labelError),
            )
            .max(
              LABEL_MAX,
              t(($) => $.page.network.form.labelError),
            ),
          scopeType: z.enum(SCOPES),
          workSiteId: z.string(),
          validFrom: z.string().regex(
            DATE,
            t(($) => $.page.network.form.validFromError),
          ),
          lastDay: z.string(),
        })
        .superRefine((values, context) => {
          if (values.scopeType === 'WorkSite' && values.workSiteId === '') {
            context.addIssue({
              code: 'custom',
              path: ['workSiteId'],
              message: t(($) => $.page.network.form.workSiteError),
            });
          }

          if (
            values.lastDay !== '' &&
            (!DATE.test(values.lastDay) ||
              (DATE.test(values.validFrom) && values.lastDay < values.validFrom))
          ) {
            context.addIssue({
              code: 'custom',
              path: ['lastDay'],
              message: t(($) => $.page.network.form.lastDayError),
            });
          }
        }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      cidr: '',
      label: '',
      scopeType: site === null ? 'Tenant' : 'WorkSite',
      workSiteId: '',
      validFrom: '',
      lastDay: '',
    },
  });
  const scopeType = useWatch({ control: form.control, name: 'scopeType' });
  const workSites = useStructureChoices(scopeType === 'WorkSite' ? 'WorkSite' : '');
  // A work site given by its list (`?centro=`) is chosen once its option exists: a select shows a value only among its options, and one never offered
  // (inactive meanwhile, or an old link) stays out of the form, so the validation asks for one instead of sending an id the screen does not show.
  const siteChosen = useRef(false);
  const siteListed =
    site !== null && (workSites?.choices.some((choice) => choice.id === site) ?? false);
  useEffect(() => {
    if (site !== null && siteListed && !siteChosen.current) {
      siteChosen.current = true;
      form.setValue('workSiteId', site);
    }
  }, [form, site, siteListed]);

  const keyFor = useIdempotencyKey();
  const create = useMutation<AllowedIpRangeView, ApiProblem, AllowedIpRangeDraft>({
    mutationFn: (draft) => allowedIpRangesCreate(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (saved) => {
      await queryClient.invalidateQueries({ queryKey: getAllowedIpRangesListQueryKey() });
      const state: AddedState = { added: saved.cidr };
      await navigate(LIST, { state });
    },
    onError: (error) => {
      if (error.status === 401) {
        // 05 §8.3: the authentication went past its window while the person wrote; the API refused the save, and nothing was written.
        setFailure({ kind: 'reauth' });
        return;
      }

      const own = ownMessage(error);
      if (own !== null) {
        form.setError(own.field, { message: t(own.message) }, { shouldFocus: true });
        return;
      }

      const placed =
        error.status === 400
          ? Object.entries(error.problem.errors ?? {}).flatMap(([key, messages]) => {
              const field = fieldOf[key];
              return field === undefined ? [] : [{ field, message: messages.join(' ') }];
            })
          : [];
      if (placed.length === 0) {
        setFailure({ kind: 'other', problem: error });
        return;
      }

      placed.forEach(({ field, message }, index) => {
        form.setError(field, { message }, { shouldFocus: index === 0 });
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
            create.mutate({
              cidr: values.cidr,
              label: values.label,
              scopeType: values.scopeType,
              scopeId: values.scopeType === 'WorkSite' ? values.workSiteId : null,
              validFrom: values.validFrom,
              validTo: values.lastDay === '' ? null : addDays(values.lastDay, 1),
            });
          })(event)
        }
      >
        <FormField
          description={t(($) => $.page.network.form.cidrHelp)}
          error={errors.cidr?.message}
          id={ids.cidr}
          label={t(($) => $.page.network.form.cidr)}
          required
        >
          {(control) => (
            <input
              autoCapitalize="off"
              autoComplete="off"
              className={`${controlClasses} font-mono`}
              maxLength={CIDR_MAX}
              spellCheck={false}
              {...control}
              {...form.register('cidr')}
            />
          )}
        </FormField>
        <FormField
          description={t(($) => $.page.network.form.labelHelp)}
          error={errors.label?.message}
          id={ids.label}
          label={t(($) => $.page.network.form.label)}
          required
        >
          {(control) => (
            <input
              autoComplete="off"
              className={controlClasses}
              maxLength={LABEL_MAX}
              {...control}
              {...form.register('label')}
            />
          )}
        </FormField>
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.scopeType?.message}
            id={ids.scopeType}
            label={t(($) => $.page.network.form.scope)}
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
                    form.setValue('workSiteId', '');
                    form.clearErrors('workSiteId');
                    void registered.onChange(event);
                  }}
                >
                  {SCOPES.map((scope) => (
                    <option key={scope} value={scope}>
                      {t(($) => $.page.network.form.scopes[scope])}
                    </option>
                  ))}
                </select>
              );
            }}
          </FormField>
          {scopeType === 'WorkSite' && workSites !== null && (
            <FormField
              error={errors.workSiteId?.message}
              id={ids.workSiteId}
              label={t(($) => $.page.network.form.workSite)}
              required
            >
              {(control) => (
                <select
                  aria-busy={workSites.query.isFetching}
                  className={controlClasses}
                  {...control}
                  {...form.register('workSiteId')}
                >
                  <option value="">{t(($) => $.page.network.form.workSitePlaceholder)}</option>
                  {workSites.choices.map((choice) => (
                    <option key={choice.id} value={choice.id}>
                      {choice.label}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
          )}
        </div>
        {scopeType === 'WorkSite' && workSites?.query.isError && (
          <ErrorState
            onRetry={() => void workSites.query.refetch()}
            supportCode={workSites.query.error.supportCode}
          />
        )}
        <div className="grid gap-4 sm:grid-cols-2">
          <FormField
            error={errors.validFrom?.message}
            id={ids.validFrom}
            label={t(($) => $.page.network.form.validFrom)}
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
          <FormField
            description={t(($) => $.page.network.form.lastDayHelp)}
            error={errors.lastDay?.message}
            id={ids.lastDay}
            label={t(($) => $.page.network.form.lastDay)}
          >
            {(control) => (
              <input
                className={controlClasses}
                type="date"
                {...control}
                {...form.register('lastDay')}
              />
            )}
          </FormField>
        </div>
        <div className="flex flex-wrap gap-2">
          <Button aria-busy={create.isPending} disabled={create.isPending} type="submit">
            {t(($) => $.page.network.form.submit)}
          </Button>
          <Button asChild variant="outline">
            <Link to={LIST}>{t(($) => $.page.network.form.cancel)}</Link>
          </Button>
        </div>
        {failure?.kind === 'other' &&
          (failure.problem.status === 403 ? (
            <ErrorState
              body={t(($) => $.page.network.form.forbidden.body)}
              supportCode={failure.problem.supportCode}
              title={t(($) => $.page.network.form.forbidden.title)}
            />
          ) : (
            <ErrorState supportCode={failure.problem.supportCode} />
          ))}
      </form>
    </>
  );
}

/**
 * The refusals of the API that the form explains in its own words, on the field they are about: the same network already active there
 * (409 `DuplicateAllowedIpRange`), and a work site that is inactive (409 `ReferenceInactive`) or no longer exists (404).
 */
function ownMessage(error: ApiProblem): {
  field: Field;
  message: SelectorKey;
} | null {
  switch (error.code) {
    case 'DuplicateAllowedIpRange':
      return { field: 'cidr', message: keyFromSelector(($) => $.page.network.form.cidrTaken) };
    case 'ReferenceInactive':
      return {
        field: 'workSiteId',
        message: keyFromSelector(($) => $.page.network.form.workSiteInactive),
      };
    default:
      return error.status === 404
        ? {
            field: 'workSiteId',
            message: keyFromSelector(($) => $.page.network.form.workSiteNotFound),
          }
        : null;
  }
}
