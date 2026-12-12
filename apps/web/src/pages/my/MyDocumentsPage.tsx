import {
  getMyAgreementGetDocumentUrl,
  useMyAgreementGet,
  useMyPrivacyNoticeGet,
  type AgreementActView,
  type MyAgreementView,
  type MyPrivacyNoticeView,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { Button, EmptyState, ErrorState } from '@jornada/ui-web';
import { keyFromSelector, type SelectorKey } from 'i18next';
import { Download, FileText } from 'lucide-react';
import { useEffect, useId, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { REFERENCE_ZONE } from '../agreements/agreement';
import { MarkdownView } from '../agreements/Markdown';
import { LoadingRows } from '../schedules/SchedulesPage';
import { documentFileName } from './agreement';
import { AcceptedNote, AgreementOffer } from './AgreementOffer';
import { FULL_NOTICE_PATH } from './privacyNotice';

/**
 * UX-042 in the portal of the worker (`/mi/documentos`, 09 §3.2 `[WT]`; BLK-F1-020 parts 20j-1 and 20j-2), in the order of 09: the section "Convenio
 * de registro" (the standing, the version accepted with its date and its download, and "Revisar y aceptar" for a version pending; RF-ADM-013, TST-069)
 * and the section "Aviso de privacidad" (the version seen and the way to read it), where the person reads again, whenever they want, the simplified
 * notice of their employer (RF-ADM-014, PRV-005), its contact of the data (PRV-036) and the full notice. The certificates and the downloads of the
 * record arrive with their blocks. Without a labour relation in force today (404 of the notice, and of the agreement by the same rule), nothing to read.
 */
export function MyDocumentsPage() {
  const { t } = useTranslation();
  const notice = useMyPrivacyNoticeGet();
  return (
    <>
      <h1 className="mb-6 text-title font-semibold">{t(($) => $.page.myDocuments.title)}</h1>
      {notice.isError && notice.error.status === 404 ? (
        <EmptyState icon={FileText} title={t(($) => $.page.myDocuments.noRelation)} />
      ) : (
        <div className="flex flex-col gap-6">
          <Agreement />
          {notice.isPending ? (
            <LoadingRows />
          ) : notice.isError ? (
            <ErrorState
              onRetry={() => void notice.refetch()}
              supportCode={notice.error.supportCode}
            />
          ) : (
            <PrivacyNotice view={notice.data} />
          )}
        </div>
      )}
    </>
  );
}

/** The standing of the person before the agreement, in their words (RN-168; "Sin convenio aceptado" is the word of 09 §2.5). */
const STANDINGS: Partial<Record<string, SelectorKey>> = {
  WithoutAgreement: keyFromSelector(($) => $.agreement.status.missing),
  Accepted: keyFromSelector(($) => $.page.myDocuments.agreement.statuses.Accepted),
  PendingReacceptance: keyFromSelector(
    ($) => $.page.myDocuments.agreement.statuses.PendingReacceptance,
  ),
  Declined: keyFromSelector(($) => $.page.myDocuments.agreement.statuses.Declined),
};

/**
 * The agreement of the employer of the person (UX-042, "Convenio de registro"): reading it here records nothing. Without a labour relation in force
 * (404) the section is left out; when the read fails, the error with a retry.
 */
function Agreement() {
  const { t } = useTranslation();
  const agreement = useMyAgreementGet();
  const headingId = useId();
  if (agreement.isError) {
    return agreement.error.status === 404 ? null : (
      <ErrorState
        onRetry={() => void agreement.refetch()}
        supportCode={agreement.error.supportCode}
        title={t(($) => $.page.myDocuments.agreement.loadFailedTitle)}
      />
    );
  }

  return (
    <section
      aria-labelledby={headingId}
      className="flex max-w-3xl flex-col gap-4 rounded-card border border-border p-4"
    >
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.myDocuments.agreement.title)}
      </h2>
      {agreement.isPending ? (
        <LoadingRows />
      ) : (
        <AgreementStanding refreshing={agreement.isFetching} view={agreement.data} />
      )}
    </section>
  );
}

/**
 * The standing, the version accepted last with its date and the download of its exact text (RF-ADM-013: "el trabajador puede descargar lo que
 * aceptó"), and the version pending with "Revisar y aceptar", which unfolds UX-003 in place; "Ahora no" folds it again, recording nothing.
 */
function AgreementStanding({ view, refreshing }: { view: MyAgreementView; refreshing: boolean }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  // The version the API refused as no longer the one to answer: "another version is in force" only once the read again brings another one.
  const [refused, setRefused] = useState<string | null>(null);
  const [act, setAct] = useState<AgreementActView | null>(null);
  const [closings, setClosings] = useState(0);
  const review = useRef<HTMLButtonElement>(null);

  // "Ahora no" gives the focus back to "Revisar y aceptar".
  useEffect(() => {
    if (closings > 0) {
      review.current?.focus();
    }
  }, [closings]);

  if (view.agreementId === null) {
    return <p>{t(($) => $.page.myDocuments.agreement.none)}</p>;
  }

  const standing = STANDINGS[view.status];
  const { accepted, pending } = view;
  return (
    <>
      <dl className="grid gap-x-6 gap-y-2 sm:grid-cols-[auto_minmax(0,1fr)]">
        <dt className="font-medium">{t(($) => $.page.myDocuments.agreement.status)}</dt>
        <dd>{standing === undefined ? view.status : t(standing)}</dd>
        <dt className="font-medium">{t(($) => $.page.myDocuments.agreement.accepted)}</dt>
        <dd>
          {accepted === null
            ? t(($) => $.page.myDocuments.agreement.notAccepted)
            : t(($) => $.page.myDocuments.agreement.acceptedValue, {
                number: String(accepted.versionNumber),
                date: formatDate(accepted.acceptedAt, REFERENCE_ZONE),
                time: formatTime(accepted.acceptedAt, REFERENCE_ZONE),
              })}
        </dd>
      </dl>
      {act !== null && <AcceptedNote act={act} toDocuments={false} />}
      {accepted !== null && (
        <p>
          <a
            className="inline-flex min-h-touch items-center gap-2 text-primary underline underline-offset-4"
            download={documentFileName(accepted.versionNumber)}
            href={getMyAgreementGetDocumentUrl(accepted.versionId)}
          >
            <Download aria-hidden="true" className="size-5" />
            {t(($) => $.page.myDocuments.agreement.download, {
              number: String(accepted.versionNumber),
            })}
          </a>
        </p>
      )}
      {pending !== null &&
        (open ? (
          <AgreementOffer
            changed={refused !== null && refused !== pending.versionId}
            focusTitle
            key={pending.versionId}
            level={3}
            onAccepted={(answer) => {
              setRefused(null);
              setOpen(false);
              setAct(answer);
            }}
            onAttempt={() => {
              setRefused(null);
            }}
            onChanged={() => {
              setRefused(pending.versionId);
            }}
            onLater={() => {
              setRefused(null);
              setOpen(false);
              setClosings((count) => count + 1);
            }}
            pending={pending}
            refreshing={refreshing}
            view={view}
          />
        ) : (
          <div className="flex flex-col items-start gap-3">
            <p className="max-w-prose">
              {t(($) => $.page.myDocuments.agreement.pending, {
                number: String(pending.versionNumber),
              })}
            </p>
            <Button
              onClick={() => {
                setOpen(true);
              }}
              ref={review}
            >
              {t(($) => $.page.myAgreement.review)}
            </Button>
          </div>
        ))}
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
