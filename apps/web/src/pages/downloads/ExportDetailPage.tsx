import {
  exportsIssueDownloadLink,
  useExportsGet,
  type ApiProblem,
  type ExportDownloadLink,
  type ExportFileView,
  type ExportView,
} from '@jornada/api-client';
import { Button, EmptyState, ErrorState, StatusBadge, formatLocalDate } from '@jornada/ui-web';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ArrowLeft, Download, FileX } from 'lucide-react';
import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { browser } from '../../app/browser';
import { useSession } from '../../app/session';
import { isReason } from '../authority/authorityExport';
import { ReauthNotice } from '../network/ReauthNotice';
import { LoadingRows } from '../schedules/SchedulesPage';
import { CancelExport, readExportsAgain } from './CancelExport';
import { CopyButton } from './CopyButton';
import { cancelledText, exportName, requesterName } from './DownloadsPage';
import {
  DOWNLOADS_PATH,
  REFRESH_MS,
  canCancel,
  dateTime,
  dayAndTime,
  fileSize,
  inProgress,
  isReport,
  isReportFailureCode,
  linkExpired,
  shownStatus,
  statusBadge,
} from './exports';

/**
 * The page of an export in the downloads center (UX-113; 07 `GET /exports/{exportId}`): what it is and how it is going, what it covers, its folio and,
 * once complete, its files with their size and SHA-256, each downloaded with a link of 24 hours at most (D39). Its id is the only thing in the address.
 * While it waits or is generated, the page reads it again every REFRESH_MS while it is in view. An export the person does not see is the 404 of one that
 * does not exist (§7). A report asked for in the background (BLK-F1-032 part 32i-2) has no folio, signed manifest nor verification code: its page shows
 * its id and says so, and its link is refused with 404 once the scope of the person no longer reaches every worker in the file (D54, D63).
 */
export function ExportDetailPage() {
  const { t } = useTranslation();
  const { exportId = '' } = useParams();
  const headingId = useId();
  const view = useExportsGet(encodeURIComponent(exportId), {
    query: {
      refetchInterval: (query) =>
        inProgress(query.state.data?.summary.status) ? REFRESH_MS : false,
    },
  });
  const back = (
    <Link
      className="inline-flex items-center gap-1 text-primary underline underline-offset-4"
      to={DOWNLOADS_PATH}
    >
      <ArrowLeft aria-hidden="true" className="size-4" />
      {t(($) => $.page.downloads.detail.back)}
    </Link>
  );

  if (view.isPending) {
    return (
      <section className="flex flex-col gap-4">
        {back}
        <LoadingRows />
      </section>
    );
  }

  if (view.isError) {
    return (
      <section className="flex flex-col gap-4">
        {back}
        {view.error.status === 404 ? (
          <EmptyState
            body={t(($) => $.page.downloads.detail.notFound.body)}
            icon={FileX}
            title={t(($) => $.page.downloads.detail.notFound.title)}
          />
        ) : (
          <ErrorState onRetry={() => void view.refetch()} supportCode={view.error.supportCode} />
        )}
      </section>
    );
  }

  return (
    <section aria-labelledby={headingId} className="flex max-w-4xl flex-col gap-4">
      {back}
      <ExportDetail headingId={headingId} view={view.data} />
    </section>
  );
}

function ExportDetail({ view, headingId }: { view: ExportView; headingId: string }) {
  const { t } = useTranslation();
  const { userId } = useSession();
  const { summary, authority } = view;
  const reason = summary.reasonCode;
  const report = isReport(summary);
  const status = shownStatus(summary);
  const badge = statusBadge(status);
  const [cancelling, setCancelling] = useState(false);
  const [cancelled, setCancelled] = useState(false);
  const cancelButton = useRef<HTMLButtonElement>(null);
  const cancelledRef = useRef<HTMLParagraphElement>(null);
  useEffect(() => {
    if (cancelled) {
      cancelledRef.current?.focus();
    }
  }, [cancelled]);
  const sensitive =
    authority === null
      ? []
      : [
          ...(authority.includeSensitive.coordinates
            ? [t(($) => $.page.downloads.detail.coordinates)]
            : []),
          ...(authority.includeSensitive.selfies
            ? [t(($) => $.page.downloads.detail.selfies)]
            : []),
        ];

  return (
    <>
      <div className="flex flex-wrap items-center gap-3">
        <h1 className="text-title font-semibold" id={headingId}>
          {exportName(t, summary)}
        </h1>
        {badge === null ? (
          <span>{status}</span>
        ) : (
          <StatusBadge label={badge.label} status={badge.status} />
        )}
      </div>
      {cancelled && (
        <p
          className="rounded-card border border-border p-4"
          ref={cancelledRef}
          role="status"
          tabIndex={-1}
        >
          {cancelledText(t, summary)}
        </p>
      )}
      <dl className="grid gap-x-4 gap-y-2 sm:grid-cols-[14rem_1fr]">
        <Item
          term={
            report
              ? t(($) => $.page.downloads.detail.identifier)
              : t(($) => $.page.downloads.detail.folio)
          }
        >
          <span className="flex flex-wrap items-center gap-2">
            <span className="font-mono break-all">{summary.exportId}</span>
            <CopyButton
              label={
                report
                  ? t(($) => $.page.downloads.detail.copyIdentifier)
                  : t(($) => $.page.downloads.detail.copyFolio)
              }
              value={summary.exportId}
            />
          </span>
        </Item>
        <Item term={t(($) => $.page.downloads.detail.requestedBy)}>
          {requesterName(t, summary, userId)}
        </Item>
        <Item term={t(($) => $.page.downloads.detail.requestedAt)}>
          <span className="tabular-nums">{dateTime(t, summary.requestedAt)}</span>
        </Item>
        {summary.from !== null && summary.to !== null && (
          <Item term={t(($) => $.page.downloads.detail.period)}>
            {t(($) => $.page.downloads.list.period, {
              from: formatLocalDate(summary.from),
              to: formatLocalDate(summary.to),
            })}
          </Item>
        )}
        {reason !== null && (
          <Item term={t(($) => $.page.downloads.detail.reason)}>
            {isReason(reason) ? t(($) => $.page.authority.reason.reasons[reason]) : reason}
          </Item>
        )}
        {authority?.reference != null && (
          <Item term={t(($) => $.page.downloads.detail.reference)}>
            <span className="break-words">{authority.reference}</span>
          </Item>
        )}
        {authority !== null && (
          <Item term={t(($) => $.page.downloads.detail.sensitive)}>
            {sensitive.length === 0
              ? t(($) => $.page.downloads.detail.noSensitive)
              : new Intl.ListFormat('es-MX', { type: 'conjunction' }).format(sensitive)}
          </Item>
        )}
        {view.completedAt !== null && (
          <Item term={t(($) => $.page.downloads.detail.completedAt)}>
            <span className="tabular-nums">{dateTime(t, view.completedAt)}</span>
          </Item>
        )}
        {view.cutoff !== null && (
          <Item term={t(($) => $.page.downloads.detail.cutoff)}>
            <span className="tabular-nums">{dateTime(t, view.cutoff.takenAt)}</span>
          </Item>
        )}
        {summary.filesAvailable && (
          <Item term={t(($) => $.page.downloads.detail.availableUntil)}>
            <span className="tabular-nums">{dateTime(t, summary.expiresAt)}</span>
          </Item>
        )}
        {summary.verificationCode !== null && (
          <Item term={t(($) => $.page.downloads.detail.verificationCode)}>
            <span className="flex flex-wrap items-center gap-2">
              <span className="font-mono">{summary.verificationCode}</span>
              <CopyButton
                label={t(($) => $.page.downloads.detail.copyVerificationCode)}
                value={summary.verificationCode}
              />
            </span>
          </Item>
        )}
        {summary.manifestSha256 !== null && (
          <Item term={t(($) => $.page.downloads.detail.packageHash)}>
            <span className="flex flex-wrap items-center gap-2">
              <span className="font-mono break-all">{summary.manifestSha256}</span>
              <CopyButton
                label={t(($) => $.page.downloads.detail.copyPackageHash)}
                value={summary.manifestSha256}
              />
            </span>
          </Item>
        )}
        {view.manifestKid !== null && (
          <Item term={t(($) => $.page.downloads.detail.signingKey)}>
            <span className="font-mono">{view.manifestKid}</span>
          </Item>
        )}
      </dl>
      <p className="text-note text-muted-foreground">{t(($) => $.page.downloads.zone)}</p>
      {report && <p className="max-w-prose">{t(($) => $.page.downloads.detail.reportNote)}</p>}
      {inProgress(summary.status) && (
        <p className="max-w-prose">
          {report
            ? t(($) => $.page.downloads.detail.waitingReport)
            : t(($) => $.page.downloads.detail.waiting)}
        </p>
      )}
      {summary.status === 'Failed' && <FailedNotice code={summary.errorCode} />}
      {summary.status === 'Cancelled' && !cancelled && (
        <p className="max-w-prose">{t(($) => $.page.downloads.detail.cancelled)}</p>
      )}
      {status === 'Expired' && (
        <p className="max-w-prose">{t(($) => $.page.downloads.detail.expired)}</p>
      )}
      {canCancel(summary, userId) && !cancelling && (
        <div>
          <Button
            onClick={() => {
              setCancelled(false);
              setCancelling(true);
            }}
            ref={cancelButton}
            type="button"
            variant="outline"
          >
            {t(($) => $.page.downloads.detail.cancel)}
          </Button>
        </div>
      )}
      {cancelling && (
        <CancelExport
          onCancelled={() => {
            setCancelling(false);
            setCancelled(true);
          }}
          onKeep={() => {
            setCancelling(false);
            requestAnimationFrame(() => {
              cancelButton.current?.focus();
            });
          }}
          summary={summary}
        />
      )}
      {(view.files.length > 0 || summary.status === 'Completed') && <ExportFiles view={view} />}
    </>
  );
}

/**
 * Why an export failed: in words for the codes of a report (part 32i-1: the access, the scope, the report or its size at the time of generation), with
 * the code for support; the code alone for anything else.
 */
function FailedNotice({ code }: { code: string | null }) {
  const { t } = useTranslation();
  if (!isReportFailureCode(code)) {
    return (
      <p className="max-w-prose" role="alert">
        {t(($) => $.page.downloads.detail.failed, { code: code ?? '—' })}
      </p>
    );
  }

  return (
    <div className="flex max-w-prose flex-col gap-1" role="alert">
      <p>{t(($) => $.page.downloads.detail.failedReasons[code])}</p>
      <p className="text-note tabular-nums text-muted-foreground">
        {t(($) => $.page.downloads.detail.failedCode, { code })}
      </p>
    </div>
  );
}

function Item({ term, children }: { term: string; children: ReactNode }) {
  return (
    <>
      <dt className="font-medium">{term}</dt>
      <dd>{children}</dd>
    </>
  );
}

/** What became of the last attempt to download a file, which its row shows. */
type FileState =
  | { kind: 'link'; link: ExportDownloadLink }
  | {
      kind: 'linkExpired' | 'fileExpired' | 'notReady' | 'notFound' | 'notFoundReport' | 'offline';
    }
  | { kind: 'other'; problem: ApiProblem };

/**
 * The files of an export, each with its size and its SHA-256 to copy and compare (RF-AUT-003), and while they live (D39: 7 days) the download: the
 * first one asks the API for a link (`POST …/download-links`, 24 hours at most) and the browser saves the file from it, on this same origin with the
 * session (`browser.download`; the token in the link is a credential: it is never logged, kept or shown). The same link serves while it lives; once it
 * expired, "Generar enlace nuevo" asks for another. The link of an authority export needs a recent authentication, which only the API decides (§15):
 * its 401 asks to confirm the identity, and the sign-in comes back to this page.
 */
function ExportFiles({ view }: { view: ExportView }) {
  const { t } = useTranslation();
  const headingId = useId();
  const queryClient = useQueryClient();
  const exportId = view.summary.exportId;
  const [states, setStates] = useState<Readonly<Record<string, FileState>>>({});
  const [reauth, setReauth] = useState(false);
  const setState = (fileId: string, state: FileState) => {
    setStates((current) => ({ ...current, [fileId]: state }));
  };

  const issue = useMutation<ExportDownloadLink, ApiProblem, ExportFileView>({
    mutationFn: (file) => exportsIssueDownloadLink(exportId, encodeURIComponent(file.fileId)),
    onSuccess: (link, file) => {
      setReauth(false);
      setState(file.fileId, { kind: 'link', link });
      browser.download(link.downloadUrl);
    },
    onError: async (error, file) => {
      if (error.status === 401) {
        // 05 §8.3: the link of an authority export needs a recent authentication; nothing was issued.
        setReauth(true);
        return;
      }

      if (error.isNetworkError) {
        setState(file.fileId, { kind: 'offline' });
        return;
      }

      switch (error.code) {
        case 'ExportFileExpired':
          setState(file.fileId, { kind: 'fileExpired' });
          await readExportsAgain(queryClient, exportId);
          return;
        case 'InvalidStateTransition':
          setState(file.fileId, { kind: 'notReady' });
          await readExportsAgain(queryClient, exportId);
          return;
        default:
          break;
      }

      if (error.status === 404) {
        // A report also answers 404 once the scope of the person no longer reaches every worker in its file (D54, D63, part 32i-1), and says so.
        setState(file.fileId, { kind: isReport(view.summary) ? 'notFoundReport' : 'notFound' });
        await readExportsAgain(queryClient, exportId);
        return;
      }

      setState(file.fileId, { kind: 'other', problem: error });
    },
  });

  const download = (file: ExportFileView) => {
    const state = states[file.fileId];
    if (state?.kind === 'link') {
      if (linkExpired(state.link.expiresAt)) {
        // The API would answer 410 `DownloadLinkExpired`: the person generates another link instead (07, D39).
        setState(file.fileId, { kind: 'linkExpired' });
        return;
      }

      browser.download(state.link.downloadUrl);
      return;
    }

    issue.mutate(file);
  };

  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2">
      <h2 className="text-heading font-semibold" id={headingId}>
        {t(($) => $.page.downloads.files.title)}
      </h2>
      {reauth && (
        <div className="rounded-card border border-border p-4">
          <ReauthNotice
            expired
            texts={{
              title: t(($) => $.page.downloads.reauth.title),
              body: t(($) => $.page.downloads.reauth.body),
              expired: t(($) => $.page.downloads.reauth.expired),
            }}
          />
        </div>
      )}
      {view.files.length === 0 ? (
        <p className="max-w-prose">{t(($) => $.page.downloads.files.none)}</p>
      ) : (
        <div className="overflow-auto rounded-card border border-border">
          <table className="w-full border-collapse text-body-dense">
            <caption className="sr-only">{t(($) => $.page.downloads.files.caption)}</caption>
            <thead className="bg-muted">
              <tr>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.downloads.files.name)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.downloads.files.size)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  {t(($) => $.page.downloads.files.sha256)}
                </th>
                <th className="px-3 py-2 text-left font-semibold" scope="col">
                  <span className="sr-only">{t(($) => $.page.downloads.files.actions)}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {view.files.map((file) => (
                <FileRow
                  available={view.summary.filesAvailable}
                  busy={issue.isPending && issue.variables.fileId === file.fileId}
                  disabled={issue.isPending}
                  file={file}
                  key={file.fileId}
                  onDownload={() => {
                    download(file);
                  }}
                  state={states[file.fileId]}
                />
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="text-note text-muted-foreground">
        {t(($) => $.page.downloads.files.verifyHelp)}
      </p>
    </section>
  );
}

function FileRow({
  file,
  state,
  available,
  busy,
  disabled,
  onDownload,
}: {
  file: ExportFileView;
  state: FileState | undefined;
  available: boolean;
  busy: boolean;
  disabled: boolean;
  onDownload: () => void;
}) {
  const { t } = useTranslation();
  const expired = state?.kind === 'linkExpired';
  return (
    <tr className="border-t border-border align-top">
      <th className="px-3 py-2 text-left font-medium" scope="row">
        <span className="break-all">{file.name}</span>
      </th>
      <td className="px-3 py-2 tabular-nums whitespace-nowrap">{fileSize(t, file.sizeBytes)}</td>
      <td className="px-3 py-2">
        <span className="flex flex-col items-start gap-1">
          <span className="font-mono text-note break-all">{file.sha256}</span>
          <CopyButton
            label={t(($) => $.page.downloads.files.copySha, { name: file.name })}
            value={file.sha256}
          />
        </span>
      </td>
      <td className="px-3 py-2">
        <span className="flex flex-col items-start gap-2">
          {available && state?.kind !== 'fileExpired' ? (
            <Button
              aria-busy={busy}
              aria-label={
                expired
                  ? t(($) => $.page.downloads.files.regenerateLabel, { name: file.name })
                  : t(($) => $.page.downloads.files.downloadLabel, { name: file.name })
              }
              className="min-h-9 px-3"
              disabled={disabled}
              onClick={onDownload}
              type="button"
              variant={expired ? 'default' : 'outline'}
            >
              <Download aria-hidden="true" />
              {expired
                ? t(($) => $.page.downloads.files.regenerate)
                : t(($) => $.page.downloads.files.download)}
            </Button>
          ) : (
            <span className="text-muted-foreground">
              {t(($) => $.page.downloads.files.unavailable)}
            </span>
          )}
          <FileMessage name={file.name} state={state} />
        </span>
      </td>
    </tr>
  );
}

/** What the last attempt to download a file said: the link and until when it serves, or why there is none. */
function FileMessage({ name, state }: { name: string; state: FileState | undefined }) {
  const { t } = useTranslation();
  switch (state?.kind) {
    case undefined:
      return null;
    case 'link':
      return (
        <p className="max-w-prose text-note" role="status">
          {t(($) => $.page.downloads.files.started, {
            name,
            ...dayAndTime(state.link.expiresAt),
          })}
        </p>
      );
    case 'linkExpired':
      return (
        <p className="max-w-prose text-note" role="alert">
          {t(($) => $.page.downloads.files.linkExpired, { name })}
        </p>
      );
    case 'fileExpired':
      return (
        <p className="max-w-prose text-note" role="alert">
          {t(($) => $.page.downloads.files.fileExpired)}
        </p>
      );
    case 'notReady':
      return (
        <p className="max-w-prose text-note" role="alert">
          {t(($) => $.page.downloads.files.notReady)}
        </p>
      );
    case 'notFound':
      return (
        <p className="max-w-prose text-note" role="alert">
          {t(($) => $.page.downloads.files.notFound)}
        </p>
      );
    case 'notFoundReport':
      return (
        <p className="max-w-prose text-note" role="alert">
          {t(($) => $.page.downloads.files.notFoundReport)}
        </p>
      );
    case 'offline':
      return (
        <p className="max-w-prose text-note" role="alert">
          {t(($) => $.page.downloads.files.offline)}
        </p>
      );
    case 'other':
      return <ErrorState className="p-4" supportCode={state.problem.supportCode} />;
  }
}
