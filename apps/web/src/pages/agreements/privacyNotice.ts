import {
  getPrivacyNoticesGetQueryKey,
  privacyNoticesGet,
  type ApiProblem,
  type PrivacyNoticeSummary,
  type PrivacyNoticeVersionSummary,
  type PrivacyNoticeView,
} from '@jornada/api-client';
import { queryOptions, useQuery } from '@tanstack/react-query';
import { AGREEMENTS, variableProblems } from './agreement';

/** Where the privacy notices of the employers are listed (UX-097, "Aviso de privacidad"): a tab of the entry of the agreement. */
export const PRIVACY_NOTICES = `${AGREEMENTS}/aviso-de-privacidad`;

/** Where the privacy notice of an employer is created. */
export const NEW_PRIVACY_NOTICE = `${PRIVACY_NOTICES}/nuevo`;

/** Where the contact of the data and the drafts of a notice are edited and each draft is published. Only its opaque id, never the contact. */
export const privacyNoticePath = (privacyNoticeId: string) =>
  `${PRIVACY_NOTICES}/${encodeURIComponent(privacyNoticeId)}`;

/** Where the exact text of a published version of a notice is read. */
export const privacyNoticeVersionPath = (privacyNoticeId: string, versionId: string) =>
  `${privacyNoticePath(privacyNoticeId)}/versiones/${encodeURIComponent(versionId)}`;

/** The longest contact of the data, once trimmed (`ComplianceDbContext.DataContactMaxLength`). */
export const DATA_CONTACT_MAX = 400;

/** The variable of the contact of the data (`PrivacyNoticeRules.DataContactVariable`): the API fills it when it publishes, and so does the preview. */
export const CONTACT_VARIABLE = 'contacto_de_datos';

/** The two notices of an employer (`PrivacyNoticeKind`): the full one of art. 15 and the simplified one of art. 16 fr. II (PRV-004, PRV-005). */
export const NOTICE_KINDS = ['Full', 'Simplified'] as const;
export type NoticeKind = (typeof NOTICE_KINDS)[number];

export const isNoticeKind = (value: string): value is NoticeKind =>
  (NOTICE_KINDS as readonly string[]).includes(value);

/** The state of the notice of an employer in the list, from what the list of the API says of it; the contact goes first, since it blocks by law. */
export type NoticeState =
  'missing' | 'noContact' | 'noVersion' | 'onlyFull' | 'onlySimplified' | 'inForce';

export function noticeStateOf(notice: PrivacyNoticeSummary | undefined): NoticeState {
  if (notice === undefined) {
    return 'missing';
  }

  if (!notice.hasDataContact) {
    return 'noContact';
  }

  if (notice.fullInForce !== null && notice.simplifiedInForce !== null) {
    return 'inForce';
  }

  if (notice.fullInForce !== null) {
    return 'onlyFull';
  }

  return notice.simplifiedInForce !== null ? 'onlySimplified' : 'noVersion';
}

/** The drafts a notice has to publish, in words of the list. */
export type NoticeDrafts = 'both' | 'full' | 'simplified' | 'none';

export function draftsOf(notice: PrivacyNoticeSummary | undefined): NoticeDrafts {
  if (notice === undefined) {
    return 'none';
  }

  if (notice.hasFullDraft) {
    return notice.hasSimplifiedDraft ? 'both' : 'full';
  }

  return notice.hasSimplifiedDraft ? 'simplified' : 'none';
}

/** The saved draft of a kind; null when there is none to publish. */
export const draftOf = (notice: PrivacyNoticeView, kind: NoticeKind) =>
  kind === 'Full' ? notice.fullDraftMarkdown : notice.simplifiedDraftMarkdown;

/** The versions of a kind, as the API gives them (newest first). */
export const versionsOf = (
  versions: readonly PrivacyNoticeVersionSummary[],
  kind: NoticeKind,
): PrivacyNoticeVersionSummary[] => versions.filter((version) => version.kind === kind);

/** The version in force of a kind, if one is. */
export const inForceOf = (versions: readonly PrivacyNoticeVersionSummary[], kind: NoticeKind) =>
  versionsOf(versions, kind).find((version) => version.status === 'Published');

/** The number the next version of a kind takes: each kind is numbered on its own, from 1 (`PublishPrivacyNoticeHandler`). */
export const nextNumberOf = (versions: readonly PrivacyNoticeVersionSummary[], kind: NoticeKind) =>
  versionsOf(versions, kind).reduce(
    (highest, version) => Math.max(highest, Number(version.versionNumber)),
    0,
  ) + 1;

/** The contact as the API keeps it: trimmed, and null instead of blank (`PUT /privacy-notices/{id}` refuses a blank one). */
export const contactValue = (text: string) => (text.trim().length === 0 ? null : text.trim());

/** A draft as the API takes it: null when it is blank, which leaves no draft of that kind (the API refuses an empty one), and the text otherwise. */
export const draftValue = (text: string) => (text.trim().length === 0 ? null : text);

/**
 * Why a kind cannot be published, in the order the API checks it after the changes are saved (`PublishPrivacyNoticeHandler`: the draft, the contact
 * of PRV-036, the variables, the sections of art. 15 of the full notice); null when it may be published.
 */
export type NoticeBlocked =
  | { reason: 'unsaved' }
  | { reason: 'noDraft' }
  | { reason: 'noContact' }
  | { reason: 'variables'; names: string[] }
  | { reason: 'sections' }
  | null;

export function publicationBlock(
  notice: PrivacyNoticeView,
  kind: NoticeKind,
  dirty: boolean,
): NoticeBlocked {
  if (dirty) {
    return { reason: 'unsaved' };
  }

  const draft = draftOf(notice, kind);
  if (draft === null) {
    return { reason: 'noDraft' };
  }

  if (notice.dataContact === null) {
    return { reason: 'noContact' };
  }

  const { unavailable } = variableProblems(draft, notice.variables);
  if (unavailable.length > 0) {
    return { reason: 'variables', names: unavailable };
  }

  // The simplified notice has no mandatory sections of its own (part 20a): it refers to the full one.
  if (kind === 'Full' && notice.fullDraftSections.some((section) => !section.present)) {
    return { reason: 'sections' };
  }

  return null;
}

/** The read of a privacy notice (GET /privacy-notices/{id}), with its contact, its drafts, its sections, its variables and its versions. */
export const privacyNoticeQuery = (privacyNoticeId: string) =>
  queryOptions<PrivacyNoticeView, ApiProblem>({
    queryKey: getPrivacyNoticesGetQueryKey(privacyNoticeId),
    queryFn: ({ signal }) => privacyNoticesGet(privacyNoticeId, { signal }),
  });

/** A privacy notice read from the API (GET /privacy-notices/{id}), with its contact, its drafts, its sections, its variables and its versions. */
export function usePrivacyNotice(privacyNoticeId: string) {
  return useQuery(privacyNoticeQuery(privacyNoticeId));
}
