import {
  agreementVersionsGet,
  getAgreementVersionsGetQueryKey,
  type AgreementVersionView,
  type ApiProblem,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { ErrorState } from '@jornada/ui-web';
import { useQuery } from '@tanstack/react-query';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { LoadingRows } from '../schedules/SchedulesPage';
import { REFERENCE_ZONE, agreementPath, useAgreement } from './agreement';
import { versionStatusLabel } from './AgreementEditorPage';
import { MarkdownView, PhoneFrame } from './Markdown';

/**
 * A published version of an agreement, read only (07: GET /agreements/{id}/versions/{versionId}; RN-189): its number, state, when it was published,
 * whether it was a substantial change and its full SHA-256, which is the evidence of what each person accepted, with its exact text as a phone shows
 * it. A superseded or retired version keeps its text.
 */
export function AgreementVersionPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const { agreementId = '', versionId = '' } = useParams();
  const agreement = useAgreement(agreementId);
  const version = useQuery<AgreementVersionView, ApiProblem>({
    queryKey: getAgreementVersionsGetQueryKey(agreementId, versionId),
    queryFn: ({ signal }) => agreementVersionsGet(agreementId, versionId, { signal }),
  });
  const back = (
    <div>
      <Link className="text-primary underline underline-offset-4" to={agreementPath(agreementId)}>
        {t(($) => $.page.agreements.version.back)}
      </Link>
    </div>
  );

  if (version.isPending) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        <LoadingRows />
        {back}
      </section>
    );
  }

  if (version.isError) {
    return (
      <section className="flex max-w-3xl flex-col gap-4">
        {version.error.status === 404 ? (
          <p className="rounded-card border border-border p-4" role="alert">
            {t(($) => $.page.agreements.version.notFound)}
          </p>
        ) : (
          <ErrorState
            onRetry={() => void version.refetch()}
            supportCode={version.error.supportCode}
          />
        )}
        {back}
      </section>
    );
  }

  const view = version.data;
  const number = String(view.versionNumber);
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.agreements.version.title, { number })}
      </h1>
      {agreement.isSuccess && <p className="text-muted-foreground">{agreement.data.title}</p>}
      <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[auto_minmax(0,1fr)]">
        <dt className="font-medium">{t(($) => $.page.agreements.versions.status)}</dt>
        <dd>{versionStatusLabel(t, view.status)}</dd>
        <dt className="font-medium">{t(($) => $.page.agreements.versions.publishedAt)}</dt>
        <dd className="tabular-nums">
          {formatDate(view.publishedAt, REFERENCE_ZONE)}{' '}
          {formatTime(view.publishedAt, REFERENCE_ZONE)}
        </dd>
        <dt className="font-medium">{t(($) => $.page.agreements.versions.substantial)}</dt>
        <dd>
          {view.isSubstantial
            ? t(($) => $.page.agreements.versions.yes)
            : t(($) => $.page.agreements.versions.no)}
        </dd>
        <dt className="font-medium">{t(($) => $.page.agreements.version.sha)}</dt>
        <dd>
          <code className="break-all">{view.contentSha256}</code>
        </dd>
      </dl>
      <h2 className="text-heading font-semibold">{t(($) => $.page.agreements.version.text)}</h2>
      <PhoneFrame label={t(($) => $.page.agreements.version.frame, { number })}>
        <MarkdownView headingOffset={2} markdown={view.contentMarkdown} />
      </PhoneFrame>
      {back}
    </section>
  );
}
