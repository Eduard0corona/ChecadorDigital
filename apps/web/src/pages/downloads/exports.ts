import { serverNow, type ExportSummary } from '@jornada/api-client';
import { formatDate, formatTime } from '@jornada/i18n';
import type { StatusBadgeProps, StatusLabelKey } from '@jornada/ui-web';
import { keyFromSelector } from 'i18next';
import type { useTranslation } from 'react-i18next';
import { REFERENCE_ZONE } from '../authority/authorityExport';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The downloads center (UX-113), under "Reportes" as 09 §3.5 places it. */
export const DOWNLOADS_PATH = '/reportes/descargas';

/** The page of an export in the downloads center: its id only, never a name or a reference (SEC-047: the address reaches the logs). */
export function exportPath(exportId: string): string {
  return `${DOWNLOADS_PATH}/${encodeURIComponent(exportId)}`;
}

/** The kinds of an export, by the exact name the API reads and writes (`ExportKind`, 07 `GET /exports?kind=`). */
export const EXPORT_KINDS = [
  'Authority',
  'Payroll',
  'Report',
  'EmployeeCertificate',
  'ArcoAccess',
  'TenantOffboarding',
] as const;
export type ExportKind = (typeof EXPORT_KINDS)[number];

/** The statuses of an export (`ExportJobStatus`, 03 §10), by the exact name the API reads and writes (07 `GET /exports?status=`). */
export const EXPORT_STATUSES = [
  'Queued',
  'Running',
  'Completed',
  'Failed',
  'Cancelled',
  'Expired',
] as const;
export type ExportStatus = (typeof EXPORT_STATUSES)[number];

export const isExportKind = (value: string): value is ExportKind =>
  (EXPORT_KINDS as readonly string[]).includes(value);

/**
 * Whether an export is a report asked for in the background (`Report`, BLK-F1-032 part 32i-1): its file has no folio, signed manifest nor verification
 * code, only its SHA-256, and its link is refused with 404 once the scope of the person no longer reaches every worker in it (D54, D63).
 */
export const isReport = (summary: Pick<ExportSummary, 'kind'>): boolean =>
  summary.kind === 'Report';

/** The codes of a report that failed to generate (part 32i-1, `ExportGenerationErrors`), each with what it means in words. */
export const REPORT_FAILURE_CODES = [
  'ExportAccessRevoked',
  'ExportScopeEmpty',
  'ExportReportRefused',
  'ExportReportTooLarge',
] as const;
export type ReportFailureCode = (typeof REPORT_FAILURE_CODES)[number];

export const isReportFailureCode = (value: string | null): value is ReportFailureCode =>
  (REPORT_FAILURE_CODES as readonly (string | null)[]).includes(value);

export const isExportStatus = (value: string): value is ExportStatus =>
  (EXPORT_STATUSES as readonly string[]).includes(value);

/** The exports a page of the list holds (07: 1 to 200, 50 by default): the default of the API, the rest with "Cargar más". */
export const EXPORTS_PAGE_SIZE = 50;

/**
 * How often the list and the page of an export are read again while one of them waits or is generated, and only while the page is in view (React Query
 * stops in the background). SUPUESTO: 30 seconds; the API says no progress (UX-113's "Generando 45 %"), and a generation takes minutes (UX-075: "más de
 * 15 min"), so reading more often would only add requests. Nothing in progress, nothing is read again by itself: "Actualizar" reads it at once.
 */
export const REFRESH_MS = 30_000;

/** Whether an export is on its way (in the queue or being generated): while one is, the page reads it again every REFRESH_MS. */
export function inProgress(status: string | undefined): boolean {
  return status === 'Queued' || status === 'Running';
}

/**
 * The status the page shows. A `Completed` export whose files expired (`filesAvailable` false: the API reads `expiresAt` to the millisecond) is shown as
 * `Expired`: the daily cleanup turns it `Expired` within a day (§17), and until then a "Lista" that downloads nothing would mislead.
 */
export function shownStatus(summary: Pick<ExportSummary, 'status' | 'filesAvailable'>): string {
  return summary.status === 'Completed' && !summary.filesAvailable ? 'Expired' : summary.status;
}

/** The badge of a status (icon and word, never color alone, 09 §2.4); null for a status this web does not know yet, which is shown as the API names it. */
export function statusBadge(
  status: string,
): { status: StatusBadgeProps['status']; label: StatusLabelKey } | null {
  switch (status) {
    case 'Queued':
      return { status: 'pending', label: keyFromSelector(($) => $.exportJob.status.Queued) };
    case 'Running':
      return { status: 'pending', label: keyFromSelector(($) => $.exportJob.status.Running) };
    case 'Completed':
      return { status: 'valid', label: keyFromSelector(($) => $.exportJob.status.Completed) };
    case 'Failed':
      return { status: 'danger', label: keyFromSelector(($) => $.exportJob.status.Failed) };
    case 'Cancelled':
      return { status: 'invalid', label: keyFromSelector(($) => $.exportJob.status.Cancelled) };
    case 'Expired':
      return { status: 'incomplete', label: keyFromSelector(($) => $.exportJob.status.Expired) };
    default:
      return null;
  }
}

/** The status of an export in words; one this web does not know yet is shown as the API names it. */
export function statusLabel(t: Translate, status: string): string {
  return isExportStatus(status) ? t(($) => $.exportJob.status[status]) : status;
}

/** The kind of an export in words; one this web does not know yet is shown as the API names it. */
export function kindLabel(t: Translate, kind: string): string {
  return isExportKind(kind) ? t(($) => $.exportJob.kind[kind]) : kind;
}

/** Two ids of the API (UUIDs) are the same person whatever the case of their letters. */
const sameId = (left: string, right: string) => left.toLowerCase() === right.toLowerCase();

/** Whether the person of the session asked for the export. */
export function isOwn(summary: Pick<ExportSummary, 'requestedBy'>, userId: string): boolean {
  return sameId(summary.requestedBy.userId, userId);
}

/**
 * Whether the person may cancel the export (07: `POST /exports/{exportId}/cancel`, "Cancela si está en cola", Solicitante): their own, while it waits in
 * the queue. The administrator who sees it never does (the API answers 404). The API decides anyway: a worker may take it meanwhile (409).
 */
export function canCancel(
  summary: Pick<ExportSummary, 'requestedBy' | 'status'>,
  userId: string,
): boolean {
  return summary.status === 'Queued' && isOwn(summary, userId);
}

/**
 * Whether a download link no longer opens its file: the API answers 410 `DownloadLinkExpired` from its `expiresAt` on, and a link never outlives its
 * file (D39: the API caps it at the expiry of the file, so this also covers the 409 `ExportFileExpired` of the download). By the clock of the server
 * (`serverNow`), never the one of the device. SUPUESTO: a link is taken as expired a minute early, so a click at the edge never lands on the answer of the
 * API instead of the file; generating another link costs nothing.
 */
export function linkExpired(expiresAt: string, now: number = serverNow()): boolean {
  return Date.parse(expiresAt) <= now + LINK_MARGIN_MS;
}

/** How early a link is taken as expired. */
export const LINK_MARGIN_MS = 60_000;

/** A day and a time of an instant of the API, in the time of Mexico City (the session carries no zone; the page says so). */
export function dateTime(t: Translate, instant: string): string {
  return t(($) => $.page.downloads.dateTime, {
    date: formatDate(instant, REFERENCE_ZONE),
    time: formatTime(instant, REFERENCE_ZONE),
  });
}

/** The day and the time of an instant, apart, for the texts that say both ("pedida el 09/12/2026 a las 10:05"). */
export function dayAndTime(instant: string): { date: string; time: string } {
  return { date: formatDate(instant, REFERENCE_ZONE), time: formatTime(instant, REFERENCE_ZONE) };
}

const SIZE_FORMAT = new Intl.NumberFormat('es-MX', { maximumFractionDigits: 1 });

/** The size of a file in units of 1,024 ("18.3 MB"); `sizeBytes` may arrive as text (an int64 of the contract). */
export function fileSize(t: Translate, sizeBytes: number | string): string {
  const bytes = Number(sizeBytes);
  if (!Number.isFinite(bytes) || bytes < 1024) {
    return t(($) => $.page.downloads.files.bytes, { value: SIZE_FORMAT.format(bytes) });
  }

  const kilobytes = bytes / 1024;
  if (kilobytes < 1024) {
    return t(($) => $.page.downloads.files.kilobytes, { value: SIZE_FORMAT.format(kilobytes) });
  }

  const megabytes = kilobytes / 1024;
  if (megabytes < 1024) {
    return t(($) => $.page.downloads.files.megabytes, { value: SIZE_FORMAT.format(megabytes) });
  }

  return t(($) => $.page.downloads.files.gigabytes, {
    value: SIZE_FORMAT.format(megabytes / 1024),
  });
}
