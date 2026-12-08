import { useMyPrivacyNoticeGet, type MyPrivacyNoticeView } from '@jornada/api-client';
import { formatDate } from '@jornada/i18n';
import { EmptyState, ErrorState } from '@jornada/ui-web';
import { FileText } from 'lucide-react';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { REFERENCE_ZONE } from '../agreements/agreement';
import { MarkdownView } from '../agreements/Markdown';
import { LoadingRows } from '../schedules/SchedulesPage';
import { FULL_NOTICE_PATH } from './privacyNotice';

/**
 * UX-042 in the portal of the worker (`/mi/documentos`, 09 §3.2 `[WT]`; BLK-F1-020 part 20j-1): for now only its section "Aviso de privacidad" (the
 * version seen and the way to read it), where the person reads again, whenever they want, the simplified notice of their employer (RF-ADM-014,
 * PRV-005), its contact of the data (PRV-036) and the full notice. The agreement of part 20j-2 joins it; the certificates and the downloads of the
 * record arrive with their blocks.
 */
export function MyDocumentsPage() {
  const { t } = useTranslation();
  const notice = useMyPrivacyNoticeGet();
  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t(($) => $.page.myDocuments.title)}</h1>
      {notice.isPending ? (
        <LoadingRows />
      ) : notice.isError ? (
        notice.error.status === 404 ? (
          <EmptyState icon={FileText} title={t(($) => $.page.myDocuments.noRelation)} />
        ) : (
          <ErrorState
            onRetry={() => void notice.refetch()}
            supportCode={notice.error.supportCode}
          />
        )
      ) : (
        <PrivacyNotice view={notice.data} />
      )}
    </>
  );
}

/** The privacy notice of the employer of the person: the version in force, the one they saw, the contact, the simplified text and the full one. */
function PrivacyNotice({ view }: { view: MyPrivacyNoticeView }) {
  const { t } = useTranslation();
  const headingId = useId();
  const { simplified, lastAcknowledged, dataContact, full } = view;
  return (
    <section
      aria-labelledby={headingId}
      className="flex max-w-3xl flex-col gap-4 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.myDocuments.privacy.title)}
      </h2>
      {simplified === null && full === null ? (
        <p>{t(($) => $.page.myDocuments.privacy.none)}</p>
      ) : (
        <>
          <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[auto_minmax(0,1fr)]">
            {simplified !== null && (
              <>
                <dt className="font-medium">{t(($) => $.page.myDocuments.privacy.inForce)}</dt>
                <dd>
                  {t(($) => $.page.myDocuments.privacy.inForceValue, {
                    number: String(simplified.versionNumber),
                    date: formatDate(simplified.publishedAt, REFERENCE_ZONE),
                  })}
                </dd>
              </>
            )}
            <dt className="font-medium">{t(($) => $.page.myDocuments.privacy.seen)}</dt>
            <dd>
              {lastAcknowledged === null
                ? t(($) => $.page.myDocuments.privacy.notSeen)
                : t(($) => $.page.myDocuments.privacy.seenValue, {
                    number: String(lastAcknowledged.versionNumber),
                    date: formatDate(lastAcknowledged.acknowledgedAt, REFERENCE_ZONE),
                  })}
            </dd>
            {dataContact !== null && (
              <>
                <dt className="font-medium">{t(($) => $.page.myDocuments.privacy.contact)}</dt>
                <dd className="break-words">{dataContact}</dd>
              </>
            )}
          </dl>
          {view.mustAcknowledge && <p>{t(($) => $.page.myDocuments.privacy.pending)}</p>}
          {simplified === null ? (
            <p className="text-muted-foreground">
              {t(($) => $.page.myDocuments.privacy.noSimplified)}
            </p>
          ) : (
            <div className="flex flex-col gap-3 rounded-card border border-border p-4">
              <h3 className="font-semibold">{t(($) => $.page.myPrivacyNotice.title)}</h3>
              <MarkdownView headingOffset={3} markdown={simplified.contentMarkdown} />
            </div>
          )}
          {full === null ? (
            <p className="text-muted-foreground">{t(($) => $.page.myPrivacyNotice.noFull)}</p>
          ) : (
            <p>
              <Link className="text-primary underline underline-offset-4" to={FULL_NOTICE_PATH}>
                {t(($) => $.page.myPrivacyNotice.readFull)}
              </Link>
            </p>
          )}
        </>
      )}
    </section>
  );
}
