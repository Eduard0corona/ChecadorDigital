import {
  getMyAgreementGetDocumentUrl,
  getMyAgreementGetQueryKey,
  myAgreementAccept,
  useMyAgreementGet,
  type AgreementActView,
  type AgreementAnswerDraft,
  type AgreementDocument,
  type ApiProblem,
  type MyAgreementView,
} from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import { Button, ErrorState, cn } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useSession } from '../../app/session';
import { REFERENCE_ZONE } from '../agreements/agreement';
import { LegalDocumentViewer } from '../agreements/LegalDocumentViewer';
import { ANSWERS_OWN_AGREEMENT, declined, documentFileName, isStale, isUpdate } from './agreement';
import { DOCUMENTS_PATH } from './privacyNotice';

/**
 * UX-003 in "Mi jornada" (`[WT]`; RF-ADM-013, PRV-034, D15, RN-189; BLK-F1-020 part 20j-2): the punch panel it wraps stays first and usable, and the
 * agreement pending of the person goes next to it (beside it on a wide screen, under it on a narrow one), never instead of it nor before it: not
 * accepting never blocks the punch (D15). It reads `GET /me/agreement` each time "Mi jornada" opens, once the privacy notice let the panel show
 * (`PrivacyNoticeGate`). While it loads, or without a labour relation in force (404, also when it ends while the page is open), or with nothing
 * pending, the panel is alone; when the read fails, a line says so and the panel stays.
 *
 * "Ahora no" records nothing (block note §15, `SUPUESTO`): the agreement stays as it was ("sin convenio aceptado", 09 F-01) and the card gives way, for
 * this visit, to a line that keeps "Revisar y aceptar"; the next time "Mi jornada" opens it shows again. Nothing is stored in the browser.
 */
export function AgreementBesidePanel({ children }: { children: ReactNode }) {
  const { permissions } = useSession();
  return permissions.includes(ANSWERS_OWN_AGREEMENT) ? <Beside>{children}</Beside> : children;
}

function Beside({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  const agreement = useMyAgreementGet();
  // The version the API refused as no longer the one to answer (a 409 or a 404 of "Acepto"): the card says that another version is in force only once
  // the read again brings another one, never over the same version (the read again failed, or the relation ended).
  const [refused, setRefused] = useState<string | null>(null);
  const [act, setAct] = useState<AgreementActView | null>(null);
  // Null until the person answers the card: a version they declined by another channel starts folded, any other unfolded.
  const [later, setLater] = useState<boolean | null>(null);

  // A read that fails says so in a line; when a version was already on the page (the read again after a 409), the card stays with it.
  const failed =
    agreement.isError && agreement.error.status !== 404 ? (
      <p className="text-note text-muted-foreground">{t(($) => $.page.myAgreement.loadFailed)}</p>
    ) : null;
  // Without a labour relation in force (404) there is no agreement to answer, even when a version was on the page (the relation ended while it was open).
  const noRelation = agreement.isError && agreement.error.status === 404;
  let slot: ReactNode = null;
  if (act !== null) {
    slot = <AcceptedNote act={act} toDocuments />;
  } else if (agreement.data?.pending && !noRelation) {
    const view = agreement.data;
    const pending = agreement.data.pending;
    const changed = refused !== null && refused !== pending.versionId;
    // The person folded it with "Ahora no", or unfolded it with "Revisar y aceptar": the focus follows what they did.
    const answered = later !== null;
    slot =
      (later ?? declined(view)) ? (
        <Postponed
          focus={answered}
          onReview={() => {
            setLater(false);
          }}
        />
      ) : (
        <AgreementOffer
          changed={changed}
          focusTitle={answered || changed}
          key={pending.versionId}
          level={2}
          onAccepted={(accepted) => {
            setRefused(null);
            setAct(accepted);
          }}
          onAttempt={() => {
            setRefused(null);
          }}
          onChanged={() => {
            setRefused(pending.versionId);
          }}
          onLater={() => {
            setRefused(null);
            setLater(true);
          }}
          pending={pending}
          refreshing={agreement.isFetching}
          view={view}
        />
      );
    if (failed !== null) {
      slot = (
        <div className="flex flex-col gap-3">
          {failed}
          {slot}
        </div>
      );
    }
  } else if (agreement.isError) {
    slot = failed;
  }

  return (
    <div className={cn('grid gap-6', slot !== null && 'xl:grid-cols-2 xl:items-start')}>
      {children}
      {slot}
    </div>
  );
}

/** What stays in "Mi jornada" while the agreement is pending and the person said "Ahora no" (UX-010: the banner "convenio pendiente"). */
function Postponed({ focus, onReview }: { focus: boolean; onReview: () => void }) {
  const { t } = useTranslation();
  const ref = useRef<HTMLParagraphElement>(null);
  useEffect(() => {
    if (focus) {
      ref.current?.focus();
    }
  }, [focus]);
  return (
    <div className="flex flex-col items-start gap-3 rounded-card border border-border bg-muted p-4">
      <p className="max-w-prose" ref={ref} tabIndex={-1}>
        {t(($) => $.page.myAgreement.postponed)}
      </p>
      <Button onClick={onReview} variant="outline">
        {t(($) => $.page.myAgreement.review)}
      </Button>
    </div>
  );
}

/**
 * The confirmation of 09 UX-003 ("Aceptaste el convenio v3 el 13/11/2026 10:21"), with the time the API recorded in the reference zone, and the focus.
 * In "Mi jornada" it also says where to download what was accepted.
 */
export function AcceptedNote({
  act,
  toDocuments,
}: {
  act: AgreementActView;
  toDocuments: boolean;
}) {
  const { t } = useTranslation();
  const ref = useRef<HTMLParagraphElement>(null);
  useEffect(() => {
    ref.current?.focus();
  }, []);
  return (
    <div className="flex flex-col gap-2 rounded-card border border-border p-4">
      <p className="font-medium" ref={ref} role="status" tabIndex={-1}>
        {t(($) => $.page.myAgreement.accepted, {
          number: String(act.versionNumber),
          date: formatDate(act.recordedAt, REFERENCE_ZONE),
          time: formatTime(act.recordedAt, REFERENCE_ZONE),
        })}
      </p>
      {toDocuments && (
        <>
          <p className="max-w-prose text-muted-foreground">{t(($) => $.page.myAgreement.keep)}</p>
          <p>
            <Link className="text-primary underline underline-offset-4" to={DOCUMENTS_PATH}>
              {t(($) => $.page.myAgreement.toDocuments)}
            </Link>
          </p>
        </>
      )}
    </div>
  );
}

/**
 * UX-003 in the web, without "Paso 3 de 5" nor the summary "En resumen" (block note §15): the title (an `h2` in "Mi jornada"; in "Mis documentos",
 * under the heading of its section, an `h3` with the version), "Tu empresa actualizó el convenio" over a version the person accepted before, with the
 * download of the one they accepted, the exact text of the version pending in the `LegalDocumentViewer` with its version, its date and its download,
 * the microcopy of 09, and "Acepto el convenio" (enabled once the text was read to the end or downloaded) and "Ahora no", of the same size.
 *
 * "Acepto el convenio" sends the `versionId` and the `contentSha256` of the version shown (`POST /me/agreement/accept`, with its `Idempotency-Key`):
 * what is recorded is what was read. When the API answers that it is no longer the version pending (another one, nothing pending, another hash, not
 * of their agreement), nothing was recorded and the agreement is read again: a new version shows unread, with a line that says why.
 */
export function AgreementOffer({
  view,
  pending,
  level,
  changed,
  refreshing,
  focusTitle,
  onAttempt,
  onChanged,
  onAccepted,
  onLater,
}: {
  view: MyAgreementView;
  pending: AgreementDocument;
  level: 2 | 3;
  changed: boolean;
  refreshing: boolean;
  focusTitle: boolean;
  onAttempt: () => void;
  onChanged: () => void;
  onAccepted: (act: AgreementActView) => void;
  onLater: () => void;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const titleId = useId();
  const title = useRef<HTMLHeadingElement>(null);
  const [failure, setFailure] = useState<ApiProblem | null>(null);

  // The focus goes to the title when the person opened the agreement, and when another version replaced the one read; never on its own when "Mi
  // jornada" opens, where the punch comes first.
  useEffect(() => {
    if (focusTitle) {
      title.current?.focus();
    }
  }, [focusTitle]);

  const keyFor = useIdempotencyKey();
  const accept = useMutation<AgreementActView, ApiProblem, AgreementAnswerDraft>({
    mutationFn: (draft) => myAgreementAccept(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: (act) => {
      keyFor.reset();
      // The version accepted is the one pending (the API compared it and its hash): nothing is pending any more, and "Mis documentos" shows it at once.
      queryClient.setQueryData<MyAgreementView>(getMyAgreementGetQueryKey(), {
        ...view,
        status: act.status,
        accepted: {
          versionId: act.versionId,
          versionNumber: act.versionNumber,
          acceptedAt: act.recordedAt,
          channel: act.channel,
          contentSha256: pending.contentSha256,
        },
        pending: null,
      });
      onAccepted(act);
    },
    onError: (error) => {
      // A 4xx is the answer of the API, which recorded nothing and keeps that answer for its key: the next attempt takes a new key. The network or a
      // 5xx may hide a record, so the same body goes again with the same key and the API repeats its first answer.
      if (!error.isNetworkError && error.status < 500) {
        keyFor.reset();
      }

      if (isStale(error)) {
        onChanged();
        void queryClient.invalidateQueries({ queryKey: getMyAgreementGetQueryKey() });
        return;
      }

      setFailure(error);
    },
  });

  const number = String(pending.versionNumber);
  const previous = isUpdate(view) ? view.accepted : null;
  const Heading = level === 2 ? 'h2' : 'h3';
  return (
    <section
      aria-labelledby={titleId}
      className="flex flex-col gap-4 rounded-card border border-border p-4"
    >
      <div className="flex flex-col gap-1">
        <Heading
          className={level === 2 ? 'text-title font-semibold' : 'text-heading font-semibold'}
          id={titleId}
          ref={title}
          tabIndex={-1}
        >
          {level === 2
            ? t(($) => $.page.myAgreement.title)
            : t(($) => $.page.myAgreement.reviewTitle, { number })}
        </Heading>
        {level === 2 && (
          <p className="text-muted-foreground">{t(($) => $.page.myAgreement.subtitle)}</p>
        )}
      </div>
      {previous !== null && (
        <div className="flex flex-col gap-2 rounded-card border border-border bg-muted p-4">
          <p className="font-semibold">{t(($) => $.page.myAgreement.updated)}</p>
          <p className="max-w-prose">
            {t(($) => $.page.myAgreement.updatedBody, {
              accepted: String(previous.versionNumber),
              number,
            })}
          </p>
          <p>
            <a
              className="text-primary underline underline-offset-4"
              download={documentFileName(previous.versionNumber)}
              href={getMyAgreementGetDocumentUrl(previous.versionId)}
            >
              {t(($) => $.page.myAgreement.previous, { number: String(previous.versionNumber) })}
            </a>
          </p>
        </div>
      )}
      {changed && (
        <p className="rounded-card border border-border p-4" role="alert">
          {t(($) => $.page.myAgreement.changed)}
        </p>
      )}
      <LegalDocumentViewer
        accept={{
          label: t(($) => $.page.myAgreement.accept),
          busy: accept.isPending,
          disabled: accept.isPending || refreshing,
          onAccept: () => {
            setFailure(null);
            onAttempt();
            accept.mutate({ versionId: pending.versionId, contentSha256: pending.contentSha256 });
          },
        }}
        decline={{ label: t(($) => $.page.myAgreement.later), onDecline: onLater }}
        download={{
          href: getMyAgreementGetDocumentUrl(pending.versionId),
          fileName: documentFileName(pending.versionNumber),
          label: t(($) => $.page.myAgreement.download, { number }),
        }}
        headingOffset={level}
        label={t(($) => $.page.myAgreement.text, { number })}
        markdown={pending.contentMarkdown}
        readFirst={t(($) => $.page.myAgreement.readFirst)}
        requireScrollToEnd
        version={t(($) => $.page.myAgreement.version, {
          number,
          date: formatDate(pending.publishedAt, REFERENCE_ZONE),
        })}
      >
        <p className="max-w-prose">{t(($) => $.page.myAgreement.noBlock)}</p>
        <p className="max-w-prose text-muted-foreground">{t(($) => $.page.myAgreement.keep)}</p>
      </LegalDocumentViewer>
      {failure !== null && (
        <ErrorState
          body={
            failure.isNetworkError
              ? t(($) => $.page.myAgreement.offline)
              : t(($) => $.page.myAgreement.failed)
          }
          supportCode={failure.supportCode}
          title={t(($) => $.page.myAgreement.failedTitle)}
        />
      )}
    </section>
  );
}
