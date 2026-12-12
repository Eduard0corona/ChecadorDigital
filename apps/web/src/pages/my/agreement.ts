import type { ApiProblem, MyAgreementView } from '@jornada/api-client';

/**
 * The permission the person holds over themselves with which the API answers and records their own agreement (07 §2.3, the row of API-Agreement:
 * `Agreement.AcceptOwn`, EMP and MGR over themselves). A session without it never reads the agreement: the API would refuse it (403).
 */
export const ANSWERS_OWN_AGREEMENT = 'Agreement.AcceptOwn';

/** Whether the version pending updates one the person accepted (09 UX-003, "Versión nueva": "Tu empresa actualizó el convenio"). */
export function isUpdate(view: MyAgreementView): boolean {
  return view.accepted !== null && view.pending !== null;
}

/**
 * Whether the person already declined the version pending, by a channel of their own (RN-189; the app of BLK-F1-012, since the portal never declines):
 * "Mi jornada" does not ask again at once, and keeps the way to accept it.
 */
export function declined(view: MyAgreementView): boolean {
  return view.status === 'Declined';
}

/**
 * Whether the API refused the acceptance because the version read is no longer the one pending (409 `InvalidStateTransition`: another version, or
 * nothing pending), its hash is not that of the text (409 `AgreementContentMismatch`), or it is not of the agreement of the person (404). Nothing was
 * recorded: the agreement is read again.
 */
export function isStale(error: ApiProblem): boolean {
  return (
    error.code === 'InvalidStateTransition' ||
    error.code === 'AgreementContentMismatch' ||
    error.status === 404
  );
}

/** The name of the download of a version, the one the API also gives it (`Content-Disposition`). */
export function documentFileName(versionNumber: number | string): string {
  return `convenio-v${String(versionNumber)}.md`;
}
