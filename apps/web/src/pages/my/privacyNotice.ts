import type { MyPrivacyNoticeView, PrivacyNoticeDocument } from '@jornada/api-client';

/**
 * The permission the person holds over themselves with which the API answers their own privacy notice (07 §2.3, the row of API-Agreement and
 * API-Privacy: `Agreement.AcceptOwn`, EMP and MGR over themselves). A session without it never reads the notice: the API would refuse it (403).
 */
export const READS_OWN_NOTICE = 'Agreement.AcceptOwn';

/** UX-042 in the portal of the worker (09 §3.2): where the person reads their documents again. */
export const DOCUMENTS_PATH = '/mi/documentos';

/** The full notice in force of the employer of the person ("Leer aviso de privacidad completo", 09 UX-002): only a fixed path, never an id. */
export const FULL_NOTICE_PATH = '/mi/documentos/aviso-de-privacidad';

/**
 * The simplified notice the person must see before any capture (PRV-005): the version in force when the API says it is pending (never seen, or a
 * substantial version after the last one seen, PRV-007), and null otherwise. Without a notice published, `mustAcknowledge` is false and nothing is
 * pending; a pending notice without its text (which the API never answers) has nothing to show nor to record, so it does not hold the punch either.
 */
export function noticeToSee(view: MyPrivacyNoticeView): PrivacyNoticeDocument | null {
  return view.mustAcknowledge ? view.simplified : null;
}

/** Whether the notice to see updates one the person already saw (PRV-007; 09 F-01 step 5, UX-002 "Versión nueva"). */
export function isNewVersion(view: MyPrivacyNoticeView): boolean {
  return view.lastAcknowledged !== null;
}

/** Where the page of the full notice goes back to: the portal when it was opened from the notice before a punch, else the documents. */
export interface FullNoticeState {
  back: 'myDay';
}

export function isFromMyDay(state: unknown): boolean {
  return typeof state === 'object' && state !== null && 'back' in state && state.back === 'myDay';
}
