import {
  employersGet,
  getEmployersGetQueryKey,
  getPrivacyNoticeVersionsGetQueryKey,
  privacyNoticeVersionsGet,
  type ApiProblem,
  type EmployerView,
  type PrivacyNoticeVersionView,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { ErrorState } from '@jornada/ui-web';
import { useQuery } from '@tanstack/react-query';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { LoadingRows } from '../schedules/SchedulesPage';
import { REFERENCE_ZONE } from './agreement';
import { versionStatusLabel } from './AgreementEditorPage';
import { MarkdownView, PhoneFrame } from './Markdown';
import { kindInline, kindLabel } from './PrivacyNoticeEditorPage';
import { privacyNoticePath, usePrivacyNotice } from './privacyNotice';

const both = new Intl.ListFormat('es-MX', { type: 'conjunction' });

/** The legal name of the employer of a notice, read once the notice says which; undefined until then or when one of them cannot be read. */
function useEmployerName(employerId: string | undefined) {
  const employer = useQuery<EmployerView, ApiProblem>({
    queryKey: getEmployersGetQueryKey(employerId ?? ''),
    queryFn: ({ signal }) => employersGet(employerId ?? '', { signal }),
    enabled: employerId !== undefined,
  });
  return employer.data?.legalName;
}

/**
 * A published version of a privacy notice, read only (07: GET /privacy-notices/{id}/versions/{versionId}; PRV-005, PRV-007): its kind and number, state,
 * when it was published, whether it was a substantial change, the sections of art. 15 it has (full notice) and its full SHA-256, which is the evidence
 * of what each person saw, with its exact text as a phone shows it. A superseded version keeps its text.
 */
export function PrivacyNoticeVersionPage() {
  const { t } = useTranslation();
  const headingId = useId();
  const { privacyNoticeId = '', versionId = '' } = useParams();
  const notice = usePrivacyNotice(privacyNoticeId);
  const employerName = useEmployerName(notice.data?.employerId);
  const version = useQuery<PrivacyNoticeVersionView, ApiProblem>({
    queryKey: getPrivacyNoticeVersionsGetQueryKey(privacyNoticeId, versionId),
    queryFn: ({ signal }) => privacyNoticeVersionsGet(privacyNoticeId, versionId, { signal }),
  });
  const back = (
    <div>
      <Link
        className="text-primary underline underline-offset-4"
        to={privacyNoticePath(privacyNoticeId)}
      >
        {t(($) => $.page.privacyNotices.version.back)}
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
            {t(($) => $.page.privacyNotices.version.notFound)}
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
  const kind = kindInline(t, view.kind);
  // The sections are given by their keys; their names are the ones the notice lists for its full draft, the catalog of art. 15.
  const catalog = new Map(
    (notice.data?.fullDraftSections ?? []).map((section) => [section.key, section.name]),
  );
  return (
    <section aria-labelledby={headingId} className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold" id={headingId}>
        {t(($) => $.page.privacyNotices.version.title, { number, kind })}
      </h1>
      {employerName !== undefined && (
        <p className="text-muted-foreground">
          {t(($) => $.page.privacyNotices.editor.title, { name: employerName })}
        </p>
      )}
      <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[auto_minmax(0,1fr)]">
        <dt className="font-medium">{t(($) => $.page.privacyNotices.versions.kind)}</dt>
        <dd>{kindLabel(t, view.kind)}</dd>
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
        {view.sections.length > 0 && (
          <>
            <dt className="font-medium">{t(($) => $.page.privacyNotices.version.sections)}</dt>
            <dd>{both.format(view.sections.map((key) => catalog.get(key) ?? key))}</dd>
          </>
        )}
        <dt className="font-medium">{t(($) => $.page.privacyNotices.version.sha)}</dt>
        <dd>
          <code className="break-all">{view.contentSha256}</code>
        </dd>
      </dl>
      <h2 className="text-heading font-semibold">{t(($) => $.page.privacyNotices.version.text)}</h2>
      <PhoneFrame label={t(($) => $.page.privacyNotices.version.frame, { number, kind })}>
        <MarkdownView headingOffset={2} markdown={view.contentMarkdown} />
      </PhoneFrame>
      {back}
    </section>
  );
}
