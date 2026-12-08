import {
  getMyPrivacyNoticeGetDocumentUrl,
  useMyPrivacyNoticeGet,
  useMyPrivacyNoticeGetDocument,
  type PrivacyNoticeVersionSummary,
} from '@jornada/api-client';
import { formatDate } from '@jornada/i18n';
import { EmptyState, ErrorState } from '@jornada/ui-web';
import { Download, FileText } from 'lucide-react';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { REFERENCE_ZONE } from '../agreements/agreement';
import { MarkdownView } from '../agreements/Markdown';
import { LoadingRows } from '../schedules/SchedulesPage';
import { DOCUMENTS_PATH, isFromMyDay } from './privacyNotice';

/**
 * The full privacy notice in force of the employer of the person ("Leer aviso de privacidad completo" of 09 UX-002; art. 15 LFPDPPP, PRV-004;
 * BLK-F1-020 part 20j-1), at a fixed path (`/mi/documentos/aviso-de-privacidad`) with no id in it: its version and date, its exact text
 * (`GET /me/privacy-notice/versions/{versionId}/document`, the text whose SHA-256 is the evidence) and its download as that same text, which the API
 * serves with its name and its `Repr-Digest`. The PDF of 09 arrives later (block note, `SUPUESTO` "Descarga de lo aceptado"). It goes back to the
 * portal when it was opened from the notice before a punch, and to the documents otherwise.
 */
export function MyFullPrivacyNoticePage() {
  const { t } = useTranslation();
  const location = useLocation();
  const fromMyDay = isFromMyDay(location.state);
  const notice = useMyPrivacyNoticeGet();
  return (
    <div className="flex max-w-3xl flex-col gap-4">
      <h1 className="text-title font-semibold">{t(($) => $.page.myFullPrivacyNotice.title)}</h1>
      <p>
        <Link
          className="text-primary underline underline-offset-4"
          to={fromMyDay ? '/mi' : DOCUMENTS_PATH}
        >
          {fromMyDay
            ? t(($) => $.page.myFullPrivacyNotice.backToDay)
            : t(($) => $.page.myFullPrivacyNotice.backToDocuments)}
        </Link>
      </p>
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
      ) : notice.data.full === null ? (
        <p>{t(($) => $.page.myFullPrivacyNotice.none)}</p>
      ) : (
        <FullNotice version={notice.data.full} />
      )}
    </div>
  );
}

/** The version in force of the full notice: its number and date, its download and its text. */
function FullNotice({ version }: { version: PrivacyNoticeVersionSummary }) {
  const { t } = useTranslation();
  const textId = useId();
  const text = useMyPrivacyNoticeGetDocument(version.id);
  const number = String(version.versionNumber);
  return (
    <>
      <p className="text-muted-foreground">
        {t(($) => $.page.myFullPrivacyNotice.version, {
          number,
          date: formatDate(version.publishedAt, REFERENCE_ZONE),
        })}
      </p>
      <p>
        <a
          className="inline-flex min-h-touch items-center gap-2 text-primary underline underline-offset-4"
          download={`aviso-de-privacidad-integral-v${number}.md`}
          href={getMyPrivacyNoticeGetDocumentUrl(version.id)}
        >
          <Download aria-hidden="true" className="size-5" />
          {t(($) => $.page.myFullPrivacyNotice.download)}
        </a>
      </p>
      <section
        aria-labelledby={textId}
        className="flex flex-col gap-3 rounded-card border border-border p-4"
      >
        <h2 className="text-heading font-semibold" id={textId}>
          {t(($) => $.page.myFullPrivacyNotice.text)}
        </h2>
        {text.isPending ? (
          <LoadingRows />
        ) : text.isError ? (
          <ErrorState onRetry={() => void text.refetch()} supportCode={text.error.supportCode} />
        ) : (
          <MarkdownView headingOffset={2} markdown={text.data} />
        )}
      </section>
    </>
  );
}
