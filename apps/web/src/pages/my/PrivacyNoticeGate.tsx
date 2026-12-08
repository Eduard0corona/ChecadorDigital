import {
  getMyPrivacyNoticeGetQueryKey,
  myPrivacyNoticeAcknowledge,
  useMyPrivacyNoticeGet,
  type ApiProblem,
  type MyPrivacyNoticeView,
  type NoticeAcknowledgementView,
  type NoticeReadingDraft,
  type PrivacyNoticeDocument,
} from '@jornada/api-client';
import { formatDate } from '@jornada/i18n';
import { Button, ErrorState, StatusBadge } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { keyFromSelector } from 'i18next';
import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useIdempotencyKey, withIdempotencyKey } from '../../app/idempotency';
import { useSession } from '../../app/session';
import { REFERENCE_ZONE } from '../agreements/agreement';
import { MarkdownView } from '../agreements/Markdown';
import { LoadingRows } from '../schedules/SchedulesPage';
import {
  FULL_NOTICE_PATH,
  READS_OWN_NOTICE,
  isNewVersion,
  noticeToSee,
  type FullNoticeState,
} from './privacyNotice';

/**
 * UX-002 before any capture in the portal of the worker (`[WT]`; RF-ADM-014, PRV-005, PRV-007, PRV-036; BLK-F1-020 part 20j-1): what it wraps (the
 * punch panel) shows only once the person has nothing pending of the privacy notice of their employer. While `GET /me/privacy-notice` loads, a
 * skeleton, also when the cache holds an earlier read (the gate decides with the read made when it opens); when it fails, "Necesitas conexión para
 * continuar" with a retry, never the panel (a punch of the web needs the network anyway); when the API says a simplified notice is pending (never seen,
 * or a substantial version after the last one seen), the notice with "Entendido" in place of the panel.
 *
 * The rule is the client's (block note, `SUPUESTO` "Aviso antes de cualquier captura"): the server never refuses a punch for a notice not seen, because a
 * real punch is never discarded (D18) and the record of the working day does not rest on consent (08 S-04). So nothing holds the panel when nothing
 * can be shown: a session without `Agreement.AcceptOwn` (whose read the API refuses), a person without a labour relation in force today (404: no
 * employer, so no notice; the panel keeps the attempt and the server decides, RF-MAR-001 CA3), or an employer without a simplified notice published.
 */
export function PrivacyNoticeGate({ children }: { children: ReactNode }) {
  const { permissions } = useSession();
  return permissions.includes(READS_OWN_NOTICE) ? <Gate>{children}</Gate> : children;
}

function Gate({ children }: { children: ReactNode }) {
  const { t } = useTranslation();
  // Read again each time the portal opens: a version published since the last visit shows before the next punch (PRV-007). Always, even with a read
  // in the cache ("Mis documentos", the full notice or an earlier visit share its key), and the gate waits for that read: what the cache holds is not
  // what the API says now, so it never lets the panel show (nor a punch start) and then take it away when the read arrives. Not again when the
  // network comes back: the read of the opening decides until the page opens again.
  const notice = useMyPrivacyNoticeGet({
    query: { refetchOnMount: 'always', refetchOnReconnect: false },
  });
  const [changed, setChanged] = useState(false);
  const [acknowledged, setAcknowledged] = useState(false);
  // Once a read made since the page opened lets the panel show, the panel stays until the page opens again, whatever a later read of the key says (a
  // failure, a version published meanwhile): taking it away would unmount a punch whose answer was lost, with its key and its time (RN-023).
  const [released, setReleased] = useState(false);
  const read = notice.isPending || !notice.isFetchedAfterMount ? null : notice;
  const clear =
    read !== null && (read.isError ? read.error.status === 404 : noticeToSee(read.data) === null);
  if (clear && !released) {
    setReleased(true);
  }

  if (released || clear) {
    return (
      <>
        {acknowledged && <Done />}
        {children}
      </>
    );
  }

  if (read === null) {
    return <LoadingRows />;
  }

  if (read.isError) {
    return (
      <ErrorState
        body={t(($) => $.page.myPrivacyNotice.loadFailed)}
        onRetry={() => void read.refetch()}
        supportCode={read.error.supportCode}
        title={t(($) => $.page.myPrivacyNotice.loadFailedTitle)}
      />
    );
  }

  const simplified = noticeToSee(read.data);
  if (simplified === null) {
    return children;
  }

  return (
    <Notice
      changed={changed}
      key={simplified.id}
      onAcknowledged={() => {
        setChanged(false);
        setAcknowledged(true);
      }}
      onAttempt={() => {
        setChanged(false);
      }}
      onChanged={() => {
        setChanged(true);
      }}
      refreshing={read.isFetching}
      simplified={simplified}
      view={read.data}
    />
  );
}

/** What the person reads once "Entendido" went through, with the focus, before the panel. */
function Done() {
  const { t } = useTranslation();
  const ref = useRef<HTMLParagraphElement>(null);
  useEffect(() => {
    ref.current?.focus();
  }, []);
  return (
    <p className="mb-4 rounded-card border border-border p-4" ref={ref} role="status" tabIndex={-1}>
      {t(($) => $.page.myPrivacyNotice.done)}
    </p>
  );
}

/** Whether the API refused "Entendido" because the version read is no longer the one to see: another version, another hash, another employer. */
const isStale = (error: ApiProblem) =>
  error.code === 'InvalidStateTransition' ||
  error.code === 'PrivacyNoticeContentMismatch' ||
  error.status === 404;

/**
 * The simplified notice in force (09 UX-002 in the web, without "Paso n de 5"): "Versión nueva" when the person saw an earlier one, the title (with the
 * focus), the text the employer published, the contact of the data (PRV-036), the way to the full notice, the version and its date, and "Entendido",
 * enabled from the start (no checkbox, no scrolling to the end: it is not an acceptance).
 */
function Notice({
  view,
  simplified,
  changed,
  refreshing,
  onAttempt,
  onChanged,
  onAcknowledged,
}: {
  view: MyPrivacyNoticeView;
  simplified: PrivacyNoticeDocument;
  changed: boolean;
  refreshing: boolean;
  onAttempt: () => void;
  onChanged: () => void;
  onAcknowledged: () => void;
}) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const titleId = useId();
  const textId = useId();
  const title = useRef<HTMLHeadingElement>(null);
  const [failure, setFailure] = useState<ApiProblem | null>(null);

  // The focus goes to the title when the notice takes the place of the panel, and again when another version replaces the one read.
  useEffect(() => {
    title.current?.focus();
  }, []);

  const keyFor = useIdempotencyKey();
  const acknowledge = useMutation<NoticeAcknowledgementView, ApiProblem, NoticeReadingDraft>({
    mutationFn: (draft) => myPrivacyNoticeAcknowledge(draft, withIdempotencyKey(keyFor(draft))),
    onSuccess: (acknowledgement) => {
      keyFor.reset();
      // The version seen is the one in force (the API compared it and its hash): nothing is pending any more, and the panel shows at once.
      queryClient.setQueryData<MyPrivacyNoticeView>(getMyPrivacyNoticeGetQueryKey(), {
        ...view,
        mustAcknowledge: false,
        lastAcknowledged: acknowledgement,
      });
      onAcknowledged();
    },
    onError: (error) => {
      // A 4xx is the answer of the API, which recorded nothing and keeps that answer for its key: the next attempt takes a new key. The network or a
      // 5xx may hide a record, so the same body goes again with the same key and the API repeats its first answer.
      if (!error.isNetworkError && error.status < 500) {
        keyFor.reset();
      }

      if (isStale(error)) {
        // What the person read is not what the API holds now: the notice is read again and shows the version in force.
        onChanged();
        void queryClient.invalidateQueries({ queryKey: getMyPrivacyNoticeGetQueryKey() });
        return;
      }

      setFailure(error);
    },
  });

  const number = String(simplified.versionNumber);
  return (
    <section
      aria-labelledby={titleId}
      className="flex max-w-3xl flex-col gap-4 rounded-card border border-border p-4"
    >
      <h2 className="text-title font-semibold" id={titleId} ref={title} tabIndex={-1}>
        {t(($) => $.page.myPrivacyNotice.title)}
      </h2>
      {isNewVersion(view) && (
        <p className="flex flex-wrap items-center gap-2">
          <StatusBadge
            label={keyFromSelector(($) => $.page.myPrivacyNotice.newVersion)}
            status="incomplete"
          />
          <span>{t(($) => $.page.myPrivacyNotice.newVersionBody)}</span>
        </p>
      )}
      {changed && (
        <p className="rounded-card border border-border p-4" role="alert">
          {t(($) => $.page.myPrivacyNotice.changed)}
        </p>
      )}
      <p className="max-w-prose">{t(($) => $.page.myPrivacyNotice.intro)}</p>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.myPrivacyNotice.responsible)}
      </p>
      <section
        aria-labelledby={textId}
        className="flex flex-col gap-3 rounded-card border border-border p-4"
      >
        <h3 className="sr-only" id={textId}>
          {t(($) => $.page.myPrivacyNotice.notice)}
        </h3>
        <MarkdownView headingOffset={3} markdown={simplified.contentMarkdown} />
      </section>
      {view.dataContact !== null && (
        <p className="max-w-prose">
          {t(($) => $.page.myPrivacyNotice.contact, { contact: view.dataContact })}
        </p>
      )}
      {view.full !== null ? (
        <p>
          <Link
            className="text-primary underline underline-offset-4"
            state={{ back: 'myDay' } satisfies FullNoticeState}
            to={FULL_NOTICE_PATH}
          >
            {t(($) => $.page.myPrivacyNotice.readFull)}
          </Link>
        </p>
      ) : (
        <p className="text-muted-foreground">{t(($) => $.page.myPrivacyNotice.noFull)}</p>
      )}
      <p className="text-note text-muted-foreground">
        {t(($) => $.page.myPrivacyNotice.version, {
          number,
          date: formatDate(simplified.publishedAt, REFERENCE_ZONE),
        })}
      </p>
      <p className="max-w-prose text-muted-foreground">
        {t(($) => $.page.myPrivacyNotice.notConsent)}
      </p>
      <div>
        <Button
          aria-busy={acknowledge.isPending}
          disabled={acknowledge.isPending || refreshing}
          onClick={() => {
            setFailure(null);
            onAttempt();
            acknowledge.mutate({
              versionId: simplified.id,
              contentSha256: simplified.contentSha256,
            });
          }}
          type="button"
        >
          {t(($) => $.page.myPrivacyNotice.submit)}
        </Button>
      </div>
      {failure !== null && (
        <ErrorState
          body={t(($) => $.page.myPrivacyNotice.failed)}
          supportCode={failure.supportCode}
          title={t(($) => $.page.myPrivacyNotice.failedTitle)}
        />
      )}
    </section>
  );
}
