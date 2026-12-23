import type { AuditEntriesListParams, AuditEntryView, ExportSummary } from '@jornada/api-client';
import { addDays } from '@jornada/ui-web';
import type { useTranslation } from 'react-i18next';
import { REFERENCE_ZONE, exportToday, isReason } from '../authority/authorityExport';
import { dateTime, kindLabel, shownStatus, statusLabel } from '../downloads/exports';

type Translate = ReturnType<typeof useTranslation>['t'];

/** The permission of the audit log (07: `GET /audit-entries`, `x-permission` Audit.View: HR, ADM, AUD (R) and DEV over its devices). */
export const AUDIT_PERMISSION = 'Audit.View';

/** UX-076 under "Autoridad" (09 §3.5): the tab "Acciones" is the page itself, the tab "Exportaciones" a page below it. */
export const AUDIT_PATH = '/autoridad/bitacora';
export const AUDIT_EXPORTS_PATH = '/autoridad/bitacora/exportaciones';

/** The entries a page of the log holds (07 §1.5: 1 to 200, 50 by default): the default of the API, the rest with "Cargar más". */
export const AUDIT_PAGE_SIZE = 50;

/**
 * The action of an access to sensitive data (06 ENT-AuditEntry names `SensitiveDataAccessed`; PRV-028, PRV-032): the filter "Solo accesos a datos
 * sensibles" is the filter of the API by that action, never a filter of the page over what it loaded.
 */
export const SENSITIVE_ACCESS_ACTION = 'SensitiveDataAccessed';

/** The kind of entity of an export in the log (`AuthorityExports.ExportJobEntity`): the tab "Exportaciones" reads the actions on each export with it. */
export const EXPORT_ENTITY = 'ExportJob';

/**
 * The actions the web names in words (the `Action` of each audited command of the API, and the ones 06 ENT-AuditEntry names that no command records
 * yet: `SensitiveDataAccessed`, `LegalHoldPlaced`). One this web does not know yet is shown as the API names it.
 */
export const AUDIT_ACTIONS = [
  'EmployerCreated',
  'EmployerUpdated',
  'EmployerDeactivated',
  'EmployerRegistrationCreated',
  'EmployerRegistrationDeactivated',
  'WorkSiteCreated',
  'WorkSiteUpdated',
  'WorkSiteDeactivated',
  'DepartmentCreated',
  'DepartmentUpdated',
  'DepartmentMoved',
  'DepartmentDeactivated',
  'TeamCreated',
  'TeamUpdated',
  'RoleGranted',
  'RoleRevoked',
  'EmployeeCreated',
  'EmployeeUpdated',
  'EmployeeReassigned',
  'EmployeeTerminated',
  'EmployeeRehired',
  'EmployeeTransferred',
  'ManagerAssigned',
  'ManagerAssignmentEnded',
  'TeamMemberAdded',
  'TeamMemberEnded',
  'VerificationRuleCreated',
  'VerificationRuleUpdated',
  'PolicyGroupCreated',
  'PolicyGroupUpdated',
  'PolicyGroupMemberAdded',
  'PolicyGroupMemberEnded',
  'PolicyChanged',
  'PolicyValueEnded',
  'AllowedIpRangeCreated',
  'AllowedIpRangeDeactivated',
  'InvitationSent',
  'InvitationRequested',
  'InvitationActivated',
  'GeofenceCreated',
  'GeofenceChanged',
  'GeofenceDeactivated',
  'WorkScheduleCreated',
  'WorkScheduleVersionAdded',
  'HolidayCalendarCreated',
  'HolidayCalendarUpdated',
  'HolidayCalendarEntriesReplaced',
  'ScheduleAssignmentCreated',
  'ScheduleAssignmentEnded',
  'WorkModeAssigned',
  'HybridPatternCreated',
  'HybridPatternUpdated',
  'PrivacyNoticeCreated',
  'PrivacyNoticeSaved',
  'PrivacyNoticeVersionPublished',
  'PrivacyNoticeAcknowledged',
  'ConsentGranted',
  'ConsentRevoked',
  'AgreementCreated',
  'AgreementDraftSaved',
  'AgreementVersionPublished',
  'AgreementVersionRetired',
  'AgreementAccepted',
  'AgreementDeclined',
  'AgreementAcceptanceRecorded',
  'DpaAccepted',
  'ExportRequested',
  'ExportDownloadLinkIssued',
  'ExportDownloaded',
  'ExportCancelled',
  'CorrectionProposed',
  'CorrectionWithdrawn',
  'CorrectionRequested',
  'CorrectionAccepted',
  'CorrectionRejected',
  'CorrectionResolved',
  'CorrectionApprovedAsIs',
  'CorrectionApprovedWithChanges',
  'CorrectionNoResponse',
  'PunchReviewReopened',
  'PunchEditAttempted',
  'ApprovalApproved',
  'ApprovalRejected',
  'SensitiveDataAccessed',
  'LegalHoldPlaced',
] as const;
export type AuditAction = (typeof AUDIT_ACTIONS)[number];

/** The kinds of entity the web names in words (the `EntityType` of each audited command of the API). */
export const AUDIT_ENTITIES = [
  'Employer',
  'EmployerRegistration',
  'WorkSite',
  'Department',
  'Team',
  'RoleAssignment',
  'VerificationRule',
  'PolicyGroup',
  'PolicyValue',
  'AllowedIpRange',
  'Invitation',
  'Geofence',
  'Employee',
  'WorkSchedule',
  'HolidayCalendar',
  'ScheduleAssignment',
  'WorkModeAssignment',
  'HybridPattern',
  'PrivacyNotice',
  'PrivacyNoticeVersion',
  'ConsentEvent',
  'TimeRecordingAgreement',
  'TimeRecordingAgreementVersion',
  'AgreementAcceptance',
  'DpaAcceptance',
  'ExportJob',
  'Punch',
  'PunchCorrection',
  'ApprovalStep',
] as const;
export type AuditEntity = (typeof AUDIT_ENTITIES)[number];

/**
 * The fields of the changes the web names in words (the name of the API, 07, in camel case: `AuditValues.FieldName`). A row of history is one field
 * named after its kind and its key (`assignment.0190…`), named by its kind. Any other is shown as the API names it.
 */
export const AUDIT_FIELDS = [
  'status',
  'name',
  'code',
  'kind',
  'label',
  'title',
  'legalName',
  'displayName',
  'givenNames',
  'familyName',
  'secondFamilyName',
  'email',
  'phone',
  'rfc',
  'employeeNumber',
  'registrationNumber',
  'employerId',
  'workSiteId',
  'departmentId',
  'parentId',
  'teamId',
  'employeeId',
  'userId',
  'managerEmployeeId',
  'position',
  'hireDate',
  'terminationDate',
  'terminationReasonCode',
  'role',
  'scopeType',
  'scopeId',
  'validFrom',
  'validTo',
  'timeZone',
  'address',
  'fiscalAddress',
  'latitude',
  'longitude',
  'cidr',
  'reasonCode',
  'reference',
  'templateId',
  'templateCode',
  'templateVersion',
  'includeCoordinates',
  'includeSelfies',
  'includeSensitive',
  'coordinates',
  'selfies',
  'sensitiveJustification',
  'versionNumber',
  'version',
  'id',
  'shape',
  'center',
  'radiusM',
  'vertices',
  'contentSha256',
  'channel',
  'purpose',
  'granted',
  'workMode',
  'overtimeRestricted',
  'weeklyScheduledMinutes',
  'fileId',
  'expiresAt',
  'changeId',
  'from',
  'to',
  'workSiteIds',
  'employeeIds',
  'assignment',
  'employment',
  'manager',
  'member',
  'entry',
  'previous',
] as const;
export type AuditField = (typeof AUDIT_FIELDS)[number];

/** The kinds of actor of the log (`CK_AuditEntry_ActorKind`). */
export const ACTOR_KINDS = ['User', 'System', 'Kiosk', 'Support'] as const;
export type ActorKind = (typeof ACTOR_KINDS)[number];

const isOneOf =
  <T extends string>(values: readonly T[]) =>
  (value: string): value is T =>
    (values as readonly string[]).includes(value);

export const isAuditAction = isOneOf(AUDIT_ACTIONS);
export const isAuditEntity = isOneOf(AUDIT_ENTITIES);
export const isAuditField = isOneOf(AUDIT_FIELDS);
export const isActorKind = isOneOf(ACTOR_KINDS);

/** The action in words; one this web does not know yet is shown as the API names it. */
export function actionLabel(t: Translate, action: string): string {
  return isAuditAction(action) ? t(($) => $.page.auditLog.actionNames[action]) : action;
}

/** The kind of entity in words; one this web does not know yet is shown as the API names it. */
export function entityLabel(t: Translate, entityType: string): string {
  return isAuditEntity(entityType) ? t(($) => $.page.auditLog.entityNames[entityType]) : entityType;
}

/** The kind of actor in words; one this web does not know yet is shown as the API names it. */
export function actorKindLabel(t: Translate, kind: string): string {
  return isActorKind(kind) ? t(($) => $.page.auditLog.actorKinds[kind]) : kind;
}

/**
 * The name of a field in words: its label when the web knows it; for a row of history (`assignment.0190…`), the label of its kind and its key; any
 * other as the API names it.
 */
export function fieldLabel(t: Translate, field: string): string {
  if (isAuditField(field)) {
    return t(($) => $.page.auditLog.fields[field]);
  }

  const dot = field.indexOf('.');
  const kind = dot > 0 ? field.slice(0, dot) : '';
  return isAuditField(kind)
    ? t(($) => $.page.auditLog.fieldWithKey, {
        field: t(($) => $.page.auditLog.fields[kind]),
        key: field.slice(dot + 1),
      })
    : field;
}

/** The reason of an entry (a code of a catalog, 06 ENT-AuditEntry): the reasons of RF-AUT-005 in words, any other as the API names it. */
export function reasonLabel(t: Translate, reason: string): string {
  return isReason(reason) ? t(($) => $.page.authority.reason.reasons[reason]) : reason;
}

/** What the page filters by (07 `GET /audit-entries`): the exact values the API reads, or empty for none. Kept in the state of the page, never in its address. */
export interface AuditFilters {
  action: string;
  entityType: string;
  entityId: string;
  actor: string;
  /** The first day, `YYYY-MM-DD` in the zone of reference. */
  from: string;
  /** The last day, included, `YYYY-MM-DD` in the zone of reference. */
  to: string;
  /** Only the accesses to sensitive data: the action `SensitiveDataAccessed`, whatever `action` says. */
  sensitiveOnly: boolean;
}

export const EMPTY_FILTERS: AuditFilters = {
  action: '',
  entityType: '',
  entityId: '',
  actor: '',
  from: '',
  to: '',
  sensitiveOnly: false,
};

export const isFiltered = (filters: AuditFilters): boolean =>
  (Object.keys(EMPTY_FILTERS) as (keyof AuditFilters)[]).some(
    (key) => filters[key] !== EMPTY_FILTERS[key],
  );

/** A rule of the filters the page checks before it asks; each one has its message under its field. */
export type FilterRule = 'actorInvalid' | 'entityIdInvalid' | 'dateOutOfRange' | 'toBeforeFrom';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** The form of `entityId` in `jornada-audit/v1` (`ListAuditEntriesValidator`: printable ASCII without spaces, 1 to 64). */
const ENTITY_ID = /^[!-~]{1,64}$/;

const DATE = /^\d{4}-\d{2}-\d{2}$/;

/**
 * The days a filter can name. A date field takes years of 5 and 6 digits, which `DATE` does not read; the API takes instants of the years 0001 to 9998,
 * and the last day asks for the start of the day after it; and `Date.UTC` reads the years 0 to 99 as 1900 to 1999. The log has nothing before 2026.
 */
export const FIRST_DAY = '1900-01-01';
export const LAST_DAY = '9998-12-30';

const outOfRange = (date: string) =>
  date !== '' && (!DATE.test(date) || date < FIRST_DAY || date > LAST_DAY);

/**
 * The rules of the filters (`ListAuditEntriesValidator` of the API), checked in the browser to say them under each field: the actor is the id of a
 * person (a UUID), the id of an entity is ASCII without spaces of 64 at most, each day is between `FIRST_DAY` and `LAST_DAY` (never left out without
 * saying it), and the last day is not before the first. The API checks them again.
 */
export function checkFilters(
  filters: AuditFilters,
): { field: keyof AuditFilters; rule: FilterRule }[] {
  const found: { field: keyof AuditFilters; rule: FilterRule }[] = [];
  const actor = filters.actor.trim();
  if (actor !== '' && !UUID.test(actor)) {
    found.push({ field: 'actor', rule: 'actorInvalid' });
  }

  const entityId = filters.entityId.trim();
  if (entityId !== '' && !ENTITY_ID.test(entityId)) {
    found.push({ field: 'entityId', rule: 'entityIdInvalid' });
  }

  if (outOfRange(filters.from)) {
    found.push({ field: 'from', rule: 'dateOutOfRange' });
  }

  if (outOfRange(filters.to)) {
    found.push({ field: 'to', rule: 'dateOutOfRange' });
  } else if (DATE.test(filters.from) && DATE.test(filters.to) && filters.to < filters.from) {
    found.push({ field: 'to', rule: 'toBeforeFrom' });
  }

  return found;
}

/**
 * The instant a day starts in an IANA zone, as RFC 3339 UTC with milliseconds: the wall clock of the day at 00:00 minus the offset of the zone then
 * (read from `Intl`, never a fixed offset), checked once more at that instant for a day whose offset changes.
 */
export function startOfDay(date: string, zone: string = REFERENCE_ZONE): string {
  if (!DATE.test(date)) {
    throw new RangeError(`"${date}" is not a date YYYY-MM-DD.`);
  }

  const [year, month, day] = date.split('-').map(Number) as [number, number, number];
  const wall = Date.UTC(year, month - 1, day);
  const first = wall - offsetAt(wall, zone);
  const second = wall - offsetAt(first, zone);
  return new Date(second).toISOString();
}

/** How far the wall clock of `zone` is ahead of UTC at an instant, in milliseconds. */
export function offsetAt(instant: number, zone: string): number {
  const parts = new Intl.DateTimeFormat('en-US', {
    timeZone: zone,
    hourCycle: 'h23',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
  }).formatToParts(new Date(instant));
  const part = (type: Intl.DateTimeFormatPartTypes) =>
    Number(parts.find((item) => item.type === type)?.value);
  const wall = Date.UTC(
    part('year'),
    part('month') - 1,
    part('day'),
    part('hour'),
    part('minute'),
    part('second'),
  );
  return wall - Math.floor(instant / 1000) * 1000;
}

/**
 * The query of 07 for the filters: only the ones given, trimmed; the days as the instants that bound them in the zone of reference (`fromInstant` the
 * start of the first day, inclusive; `toInstant` the start of the day after the last one, exclusive, as the API reads it); "solo accesos a datos
 * sensibles" as the action `SensitiveDataAccessed`.
 */
export function auditParams(filters: AuditFilters): AuditEntriesListParams {
  const action = filters.sensitiveOnly ? SENSITIVE_ACCESS_ACTION : filters.action;
  const actor = filters.actor.trim();
  const entityId = filters.entityId.trim();
  return {
    ...(actor === '' ? {} : { actor: actor.toLowerCase() }),
    ...(filters.entityType === '' ? {} : { entityType: filters.entityType }),
    ...(entityId === '' ? {} : { entityId }),
    ...(action === '' ? {} : { action }),
    ...(DATE.test(filters.from) ? { fromInstant: startOfDay(filters.from) } : {}),
    ...(DATE.test(filters.to) ? { toInstant: startOfDay(addDays(filters.to, 1)) } : {}),
    limit: AUDIT_PAGE_SIZE,
  };
}

/** A change of an entry as the page shows it: a plain field with its values, or a protected one (personal or sensitive) with whether it changed. */
export type AuditChange =
  | { kind: 'plain'; field: string; before: unknown; after: unknown }
  | { kind: 'protected'; field: string; changed: boolean };

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

/**
 * The changes of an entry (`AuditTrail.MaskAsync`): `{"field","before","after"}` for a plain field, `{"field","changed","digest"}` for a personal or
 * sensitive one, whose value never reaches the page. Null when there are none; `'unreadable'` when they do not have that shape, so the page shows them
 * only as JSON instead of guessing.
 */
export function readChanges(changes: unknown): AuditChange[] | null | 'unreadable' {
  if (changes === null || changes === undefined) {
    return null;
  }

  if (!Array.isArray(changes)) {
    return 'unreadable';
  }

  const read: AuditChange[] = [];
  for (const change of changes as unknown[]) {
    if (!isRecord(change) || typeof change.field !== 'string') {
      return 'unreadable';
    }

    if ('changed' in change && typeof change.changed === 'boolean' && !('before' in change)) {
      read.push({ kind: 'protected', field: change.field, changed: change.changed });
    } else if ('before' in change || 'after' in change) {
      read.push({ kind: 'plain', field: change.field, before: change.before, after: change.after });
    } else {
      return 'unreadable';
    }
  }

  return read;
}

/** A value of a change or of the scope that is not an object, in words: none, yes or no, a number or a text as it is, a list joined by commas. */
export function valueText(t: Translate, value: unknown): string {
  if (value === null || value === undefined) {
    return t(($) => $.page.auditLog.details.noValue);
  }

  if (typeof value === 'boolean') {
    return value ? t(($) => $.page.auditLog.details.yes) : t(($) => $.page.auditLog.details.no);
  }

  if (typeof value === 'string') {
    return value === '' ? t(($) => $.page.auditLog.details.emptyText) : value;
  }

  if (typeof value === 'number' || typeof value === 'bigint') {
    return String(value);
  }

  if (Array.isArray(value)) {
    return value.length === 0
      ? t(($) => $.page.auditLog.details.emptyList)
      : value
          .map((item) => (isRecord(item) ? JSON.stringify(item) : valueText(t, item)))
          .join(', ');
  }

  return JSON.stringify(value);
}

/** The members of a value that is an object, each with the label of its field, to show it as a list instead of as JSON; null for any other value. */
export function valueMembers(
  t: Translate,
  value: unknown,
): { key: string; label: string; text: string }[] | null {
  return isRecord(value)
    ? Object.entries(value).map(([key, member]) => ({
        key,
        label: fieldLabel(t, key),
        text: valueText(t, member),
      }))
    : null;
}

/** Two ids of the API (UUIDs) are the same person whatever the case of their letters. */
export const sameId = (left: string | null, right: string): boolean =>
  left !== null && left.toLowerCase() === right.toLowerCase();

/** The file of a scope of an export action (`{"fileId": …}` of a link or a download), or null. */
export function scopeFile(scope: unknown): string | null {
  return isRecord(scope) && typeof scope.fileId === 'string' ? scope.fileId : null;
}

/**
 * One cell of a CSV made in the browser: a text that a spreadsheet would read as a formula (it starts with `=`, `+`, `-`, `@`, a tab or a carriage
 * return) goes with an apostrophe in front (OWASP, CSV injection), as the CSV of the exports of the API does (part 29a); then the quotes of RFC 4180
 * only when it has a comma, a quote or a line break.
 */
export function csvCell(value: string): string {
  const safe = /^[=+\-@\t\r]/.test(value) ? `'${value}` : value;
  return /[",\r\n]/.test(safe) ? `"${safe.replaceAll('"', '""')}"` : safe;
}

/** A CSV as the exports of 05 §11.4 write it: UTF-8 with BOM, comma, CR LF, and every cell through `csvCell`. */
export function toCsv(rows: readonly (readonly string[])[]): string {
  return `\uFEFF${rows.map((row) => row.map(csvCell).join(',')).join('\r\n')}\r\n`;
}

/** The name of a CSV of the log: what it holds and today in the zone of reference by the clock of the server, nothing of a person. */
export function csvName(kind: 'acciones' | 'exportaciones', now?: number): string {
  return `bitacora-${kind}-${exportToday(now)}.csv`;
}

const json = (value: unknown) =>
  value === null || value === undefined ? '' : JSON.stringify(value);

/**
 * The CSV of the entries loaded with the filters of the page (SUPUESTO of part 29k: 07 has no CSV of the log, so the browser writes the rows it read):
 * every member of the entry, so its hash can be checked again, and the action, the entity and the actor also in words. No personal value in clear: the
 * API never sends one (only the id of each person and the digest of each personal field).
 */
export function auditCsv(t: Translate, entries: readonly AuditEntryView[]): string {
  const header = [
    t(($) => $.page.auditLog.csv.seq),
    t(($) => $.page.auditLog.csv.occurredAtLocal),
    t(($) => $.page.auditLog.csv.occurredAt),
    t(($) => $.page.auditLog.csv.actorKind),
    t(($) => $.page.auditLog.csv.actorId),
    t(($) => $.page.auditLog.csv.actorRole),
    t(($) => $.page.auditLog.csv.assisted),
    t(($) => $.page.auditLog.csv.supportGrantId),
    t(($) => $.page.auditLog.csv.action),
    t(($) => $.page.auditLog.csv.actionCode),
    t(($) => $.page.auditLog.csv.entity),
    t(($) => $.page.auditLog.csv.entityCode),
    t(($) => $.page.auditLog.csv.entityId),
    t(($) => $.page.auditLog.csv.reason),
    t(($) => $.page.auditLog.csv.changes),
    t(($) => $.page.auditLog.csv.scope),
    t(($) => $.page.auditLog.csv.ipCommitment),
    t(($) => $.page.auditLog.csv.prevHash),
    t(($) => $.page.auditLog.csv.entryHash),
  ];
  const rows = entries.map((entry) => [
    String(entry.seq),
    dateTime(t, entry.occurredAt),
    entry.occurredAt,
    actorKindLabel(t, entry.actor.kind),
    entry.actor.userId ?? '',
    entry.actor.role ?? '',
    entry.actor.assistedAccess
      ? t(($) => $.page.auditLog.details.yes)
      : t(($) => $.page.auditLog.details.no),
    entry.actor.supportGrantId ?? '',
    actionLabel(t, entry.action),
    entry.action,
    entityLabel(t, entry.entityType),
    entry.entityType,
    entry.entityId,
    entry.reason === null ? '' : reasonLabel(t, entry.reason),
    json(entry.changes),
    json(entry.scope),
    entry.ipCommitment ?? '',
    entry.prevHash,
    entry.entryHash,
  ]);
  return toCsv([header, ...rows]);
}

/**
 * The CSV of the exports loaded (the same SUPUESTO): who asked for each one by their id, never by their name, which the page shows but a file that leaves
 * the browser does not need (the most conservative choice, AGENTS.md rule 7).
 */
export function exportsCsv(t: Translate, exports: readonly ExportSummary[]): string {
  const header = [
    t(($) => $.page.auditLog.exportsCsv.folio),
    t(($) => $.page.auditLog.exportsCsv.kind),
    t(($) => $.page.auditLog.exportsCsv.report),
    t(($) => $.page.auditLog.exportsCsv.reason),
    t(($) => $.page.auditLog.exportsCsv.from),
    t(($) => $.page.auditLog.exportsCsv.to),
    t(($) => $.page.auditLog.exportsCsv.requestedBy),
    t(($) => $.page.auditLog.exportsCsv.requestedAt),
    t(($) => $.page.auditLog.exportsCsv.status),
    t(($) => $.page.auditLog.exportsCsv.availableUntil),
    t(($) => $.page.auditLog.exportsCsv.verificationCode),
    t(($) => $.page.auditLog.exportsCsv.packageHash),
  ];
  const rows = exports.map((item) => [
    item.exportId,
    kindLabel(t, item.kind),
    item.reportCode ?? '',
    item.reasonCode === null ? '' : reasonLabel(t, item.reasonCode),
    item.from ?? '',
    item.to ?? '',
    item.requestedBy.userId,
    dateTime(t, item.requestedAt),
    statusLabel(t, shownStatus(item)),
    item.filesAvailable ? dateTime(t, item.expiresAt) : '',
    item.verificationCode ?? '',
    item.manifestSha256 ?? '',
  ]);
  return toCsv([header, ...rows]);
}
