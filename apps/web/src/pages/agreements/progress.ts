import type {
  AgreementProgressItem,
  AgreementProgressTotals,
  AgreementVersionSummary,
} from '@jornada/api-client';
import { agreementPath } from './agreement';

/** Where the progress of the acceptance of an agreement is read, and where HR registers an acceptance on paper, CCT or regulation. */
export const progressPath = (agreementId: string) => `${agreementPath(agreementId)}/avance`;

/**
 * The permission of the progress (07: GET /agreements/{id}/acceptance-progress, "HR, ADM, AUD"; `Agreement.View` in `AgreementEndpoints`): HR and the
 * auditor in their scope, the administrator in the whole tenant.
 */
export const VIEW_PERMISSION = 'Agreement.View';

/**
 * The permission of the acceptance that HR registers (07: POST /employees/{employeeId}/agreement-acceptances, "HR"; `Agreement.RecordAcceptance`, part
 * 20g): HR in its scope and the administrator. The auditor reads the progress but registers nothing.
 */
export const RECORD_PERMISSION = 'Agreement.RecordAcceptance';

/** The standings of a worker before the agreement (06 ENT-EmployeeAgreementStatus `Status`, RN-168), as the filter `status` of the progress takes them. */
export const PROGRESS_STATUSES = [
  'WithoutAgreement',
  'Accepted',
  'PendingReacceptance',
  'Declined',
] as const;
export type ProgressStatus = (typeof PROGRESS_STATUSES)[number];

export const isProgressStatus = (value: string): value is ProgressStatus =>
  (PROGRESS_STATUSES as readonly string[]).includes(value);

/** The channels HR registers (`AgreementAcceptances.ChannelOf`): the app and the web are of the person. */
export const HR_CHANNELS = ['Paper', 'Cct', 'InternalRegulation'] as const;
export type HrChannel = (typeof HR_CHANNELS)[number];

export const isHrChannel = (value: string): value is HrChannel =>
  (HR_CHANNELS as readonly string[]).includes(value);

/** The longest reference of the evidence (`AgreementAcceptances.ReferenceLength`, 06 ENT-AgreementAcceptance `ExternalReference nvc(200)`). */
export const REFERENCE_MAX = 200;

/** A control character (`char.IsControl` of the API): the reference goes in one line. */
const CONTROL = /\p{Cc}/u;

/**
 * Whether a reference is kept as the API keeps it (`AgreementAcceptances.Reference`): not blank, up to 200 characters once trimmed and in NFC, and in one
 * line. The API checks it anyway (400 `externalReference`).
 */
export function isValidReference(reference: string): boolean {
  const canonical = reference.trim().normalize('NFC');
  return canonical.length > 0 && canonical.length <= REFERENCE_MAX && !CONTROL.test(canonical);
}

/**
 * The share of the workers within reach who accepted (UX-097, "% aceptado"): those with nothing pending, over all of them. It is rounded down, so the
 * page never says 100 % while someone is missing; whoever must accept a substantial version again does not count. Null when nobody is within reach.
 */
export function acceptedShare(totals: AgreementProgressTotals): number | null {
  const workers = Number(totals.workers);
  if (!Number.isFinite(workers) || workers <= 0) {
    return null;
  }

  return Math.floor((Number(totals.accepted) * 100) / workers) / 100;
}

/** What a row of the progress offers to whoever may register an acceptance. */
export type Registrable = 'record' | 'updating' | 'nothing';

/**
 * Whether HR may register an acceptance for a worker of the progress: only of the version they have pending (`AgreementStandings.Decide`), which is
 * always the version in force (`DocumentVersions.Pending`). The rows follow a publication a moment later (the projection goes through the outbox), so a
 * row whose pending version is not the one in force says that it is being updated instead of offering a registration the API would refuse.
 */
export function registrableOf(
  item: Pick<AgreementProgressItem, 'pendingVersionNumber'>,
  inForce: Pick<AgreementVersionSummary, 'versionNumber'> | null,
): Registrable {
  if (item.pendingVersionNumber === null || inForce === null) {
    return 'nothing';
  }

  return Number(item.pendingVersionNumber) === Number(inForce.versionNumber)
    ? 'record'
    : 'updating';
}
