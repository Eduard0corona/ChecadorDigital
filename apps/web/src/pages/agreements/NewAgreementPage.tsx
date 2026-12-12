import {
  agreementsCreate,
  agreementsList,
  employersList,
  getAgreementsGetQueryKey,
  getAgreementsListQueryKey,
  getEmployersListQueryKey,
  type AgreementView,
  type ApiProblem,
  type CreateAgreementDraft,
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
import { useId, useMemo, useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { z } from 'zod';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { LoadingRows } from '../schedules/SchedulesPage';
import { Messages } from '../schedules/NewSchedulePage';
import { pageParams, usePages } from '../schedules/paging';
import { AGREEMENTS, TITLE_MAX, agreementPath, type CreatedState } from './agreement';
import { DpaNotAcceptedNotice, isDpaNotAccepted } from './DpaNotice';

const ids = { employerId: 'convenio-razon-social', title: 'convenio-titulo' } as const;

/**
 * UX-097, a new agreement (07: POST /agreements, RF-ADM-013): the employer, one of the active ones that has none yet (an employer has one agreement,
 * 409 `DuplicateAgreement`), and its title. The draft is written in the editor, which knows the mandatory sections from the API.
 */
export function NewAgreementPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [searchParams] = useSearchParams();
  const [failure, setFailure] = useState<ApiProblem | null>(null);
  const [general, setGeneral] = useState<string[]>([]);
  const employers = usePages({
    queryKey: [...getEmployersListQueryKey(pageParams({}, null)), 'agreements'],
    fetchPage: (cursor, signal) => employersList(pageParams({}, cursor), { signal }),
  });
  const agreements = usePages({
    queryKey: [...getAgreementsListQueryKey(pageParams({}, null)), 'pages'],
    fetchPage: (cursor, signal) => agreementsList(pageParams({}, cursor), { signal }),
  });
  const choices = useMemo(() => {
    const taken = new Set(agreements.items.map((agreement) => agreement.employerId));
    return employers.items.filter(
      (employer) => employer.status === 'Active' && !taken.has(employer.id),
    );
  }, [employers.items, agreements.items]);
  const loading =
    employers.query.isPending ||
    agreements.query.isPending ||
    employers.query.hasNextPage ||
    agreements.query.hasNextPage;
  const readFailure = employers.query.isError ? employers.query.error : agreements.query.error;

  const schema = useMemo(
    () =>
      z.object({
        employerId: z.string().min(
          1,
          t(($) => $.page.agreements.new.employerError),
        ),
        title: z
          .string()
          .trim()
          .min(
            1,
            t(($) => $.page.agreements.new.nameError),
          )
          .max(
            TITLE_MAX,
            t(($) => $.page.agreements.new.nameError),
          ),
      }),
    [t],
  );
  const preselected = searchParams.get('razonSocial') ?? '';
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: {
      employerId: preselected,
      title: t(($) => $.page.agreements.new.nameDefault),
    },
  });

  const keyFor = useIdempotencyKey();
  const create = useMutation<AgreementView, ApiProblem, CreateAgreementDraft>({
    mutationFn: (draft) => agreementsCreate(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (created) => {
      queryClient.setQueryData(getAgreementsGetQueryKey(created.id), created);
      await queryClient.invalidateQueries({ queryKey: getAgreementsListQueryKey() });
      const state: CreatedState = { created: true };
      await navigate(agreementPath(created.id), { state });
    },
    onError: async (error) => {
      if (error.code === 'DuplicateAgreement') {
        form.setError(
          'employerId',
          { message: t(($) => $.page.agreements.new.duplicate) },
          { shouldFocus: true },
        );
        await queryClient.invalidateQueries({ queryKey: getAgreementsListQueryKey() });
        return;
      }

      if (error.status === 404) {
        form.setError(
          'employerId',
          { message: t(($) => $.page.agreements.new.notFound) },
          { shouldFocus: true },
        );
        await queryClient.invalidateQueries({ queryKey: getEmployersListQueryKey() });
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        if (path === 'employerId' || path === 'title') {
          form.setError(path, { message: messages.join(' ') }, { shouldFocus: true });
        } else {
          rest.push(...messages);
        }
      }

      if (Object.keys(errors).length === 0) {
        setFailure(error);
      }

      setGeneral(rest);
    },
  });

  const errors = form.formState.errors;
  const summary =
    form.formState.submitCount > 0
      ? (['employerId', 'title'] as const).flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.agreements.new.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">{t(($) => $.page.agreements.new.intro)}</p>
      {readFailure !== null ? (
        <ErrorState
          onRetry={() => {
            void employers.query.refetch();
            void agreements.query.refetch();
          }}
          supportCode={readFailure.supportCode}
        />
      ) : loading ? (
        <LoadingRows />
      ) : (
        <>
          <FormErrorSummary errors={summary} />
          <form
            className="flex flex-col gap-6"
            noValidate
            onSubmit={(event) =>
              void form.handleSubmit((values) => {
                setFailure(null);
                setGeneral([]);
                create.mutate({
                  employerId: values.employerId,
                  title: values.title,
                  draftMarkdown: null,
                });
              })(event)
            }
          >
            <FormField
              description={
                choices.length === 0
                  ? t(($) => $.page.agreements.new.noEmployers)
                  : t(($) => $.page.agreements.new.employerHelp)
              }
              error={errors.employerId?.message}
              id={ids.employerId}
              label={t(($) => $.page.agreements.new.employer)}
              required
            >
              {(control) => (
                <select className={controlClasses} {...control} {...form.register('employerId')}>
                  <option value="">{t(($) => $.page.agreements.new.choose)}</option>
                  {choices.map((employer) => (
                    <option key={employer.id} value={employer.id}>
                      {employer.legalName}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
            <FormField
              error={errors.title?.message}
              id={ids.title}
              label={t(($) => $.page.agreements.new.name)}
              required
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={controlClasses}
                  maxLength={TITLE_MAX}
                  {...control}
                  {...form.register('title')}
                />
              )}
            </FormField>
            <Messages messages={general} />
            <div className="flex flex-wrap gap-2">
              <Button aria-busy={create.isPending} disabled={create.isPending} type="submit">
                {t(($) => $.page.agreements.new.submit)}
              </Button>
              <Button asChild variant="outline">
                <Link to={AGREEMENTS}>{t(($) => $.page.agreements.new.cancel)}</Link>
              </Button>
            </div>
            {failure !== null &&
              (isDpaNotAccepted(failure) ? (
                <DpaNotAcceptedNotice variant="refused" />
              ) : (
                <ErrorState supportCode={failure.supportCode} />
              ))}
          </form>
        </>
      )}
    </section>
  );
}
