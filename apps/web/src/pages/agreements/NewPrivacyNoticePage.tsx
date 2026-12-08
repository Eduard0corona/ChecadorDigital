import {
  employersList,
  getEmployersListQueryKey,
  getPrivacyNoticesGetQueryKey,
  getPrivacyNoticesListQueryKey,
  privacyNoticesCreate,
  type ApiProblem,
  type CreatePrivacyNoticeDraft,
  type PrivacyNoticeView,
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
import type { CreatedState } from './agreement';
import { usePrivacyNoticePages } from './PrivacyNoticesPage';
import {
  DATA_CONTACT_MAX,
  PRIVACY_NOTICES,
  contactValue,
  privacyNoticePath,
} from './privacyNotice';

const ids = { employerId: 'aviso-razon-social', dataContact: 'aviso-contacto' } as const;

/**
 * UX-097, a new privacy notice (07: POST /privacy-notices; RF-ADM-014, PRV-004): the employer, one of the active ones that has none yet (an employer has
 * one notice, 409 `DuplicatePrivacyNotice`), and the contact of the data, optional here. No draft is sent, so the API generates both (PRV-004): the full
 * one with the six sections of art. 15 and the simplified one, with variables where the text of the tenant goes. The contact travels only in the body.
 */
export function NewPrivacyNoticePage() {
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
  const notices = usePrivacyNoticePages();
  const choices = useMemo(() => {
    const taken = new Set(notices.items.map((notice) => notice.employerId));
    return employers.items.filter(
      (employer) => employer.status === 'Active' && !taken.has(employer.id),
    );
  }, [employers.items, notices.items]);
  const loading =
    employers.query.isPending ||
    notices.query.isPending ||
    employers.query.hasNextPage ||
    notices.query.hasNextPage;
  const readFailure = employers.query.isError ? employers.query.error : notices.query.error;

  const schema = useMemo(
    () =>
      z.object({
        employerId: z.string().min(
          1,
          t(($) => $.page.privacyNotices.new.employerError),
        ),
        dataContact: z.string().refine(
          (text) => text.trim().length <= DATA_CONTACT_MAX,
          t(($) => $.page.privacyNotices.contact.error),
        ),
      }),
    [t],
  );
  const form = useForm<z.input<typeof schema>, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
    defaultValues: { employerId: searchParams.get('razonSocial') ?? '', dataContact: '' },
  });

  const keyFor = useIdempotencyKey();
  const create = useMutation<PrivacyNoticeView, ApiProblem, CreatePrivacyNoticeDraft>({
    mutationFn: (draft) => privacyNoticesCreate(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: async (created) => {
      queryClient.setQueryData(getPrivacyNoticesGetQueryKey(created.id), created);
      await queryClient.invalidateQueries({ queryKey: getPrivacyNoticesListQueryKey() });
      const state: CreatedState = { created: true };
      await navigate(privacyNoticePath(created.id), { state });
    },
    onError: async (error) => {
      if (error.code === 'DuplicatePrivacyNotice') {
        form.setError(
          'employerId',
          { message: t(($) => $.page.privacyNotices.new.duplicate) },
          { shouldFocus: true },
        );
        await queryClient.invalidateQueries({ queryKey: getPrivacyNoticesListQueryKey() });
        return;
      }

      if (error.status === 404) {
        form.setError(
          'employerId',
          { message: t(($) => $.page.privacyNotices.new.notFound) },
          { shouldFocus: true },
        );
        await queryClient.invalidateQueries({ queryKey: getEmployersListQueryKey() });
        return;
      }

      const errors = error.status === 400 ? (error.problem.errors ?? {}) : {};
      const rest: string[] = [];
      for (const [path, messages] of Object.entries(errors)) {
        if (path === 'employerId' || path === 'dataContact') {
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
      ? (['employerId', 'dataContact'] as const).flatMap((field) => {
          const message = errors[field]?.message;
          return message ? [{ id: ids[field], message }] : [];
        })
      : [];

  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.privacyNotices.new.title)}
      </h1>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.privacyNotices.new.intro)}
      </p>
      {readFailure !== null ? (
        <ErrorState
          onRetry={() => {
            void employers.query.refetch();
            void notices.query.refetch();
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
                  dataContact: contactValue(values.dataContact),
                  fullDraftMarkdown: null,
                  simplifiedDraftMarkdown: null,
                });
              })(event)
            }
          >
            <FormField
              description={
                choices.length === 0
                  ? t(($) => $.page.privacyNotices.new.noEmployers)
                  : t(($) => $.page.privacyNotices.new.employerHelp)
              }
              error={errors.employerId?.message}
              id={ids.employerId}
              label={t(($) => $.page.privacyNotices.new.employer)}
              required
            >
              {(control) => (
                <select className={controlClasses} {...control} {...form.register('employerId')}>
                  <option value="">{t(($) => $.page.privacyNotices.new.choose)}</option>
                  {choices.map((employer) => (
                    <option key={employer.id} value={employer.id}>
                      {employer.legalName}
                    </option>
                  ))}
                </select>
              )}
            </FormField>
            <FormField
              description={`${t(($) => $.page.privacyNotices.contact.help)} ${t(($) => $.page.privacyNotices.new.contactOptional)}`}
              error={errors.dataContact?.message}
              id={ids.dataContact}
              label={t(($) => $.page.privacyNotices.contact.label)}
            >
              {(control) => (
                <input
                  autoComplete="off"
                  className={controlClasses}
                  maxLength={DATA_CONTACT_MAX}
                  {...control}
                  {...form.register('dataContact')}
                />
              )}
            </FormField>
            <Messages messages={general} />
            <div className="flex flex-wrap gap-2">
              <Button aria-busy={create.isPending} disabled={create.isPending} type="submit">
                {t(($) => $.page.privacyNotices.new.submit)}
              </Button>
              <Button asChild variant="outline">
                <Link to={PRIVACY_NOTICES}>{t(($) => $.page.privacyNotices.new.cancel)}</Link>
              </Button>
            </div>
            {failure !== null && <ErrorState supportCode={failure.supportCode} />}
          </form>
        </>
      )}
    </section>
  );
}
