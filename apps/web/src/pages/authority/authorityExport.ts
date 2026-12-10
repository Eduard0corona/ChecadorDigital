import { serverNow, type AuthorityExportDraft } from '@jornada/api-client';
import { localDateOf } from '@jornada/ui-web';

/** The permission of the request (07: POST /exports/authority, "HR, ADM, AUD (si se otorga)"), the one of the entry of the menu `/autoridad`. */
export const EXPORT_PERMISSION = 'Export.Authority';

/** The reasons of RF-AUT-005, by the exact name the API reads (`ExportReasonCode`, BLK-F1-029 part 29b): any other text is a 400. */
export const REASONS = [
  'Inspection',
  'Lawsuit',
  'InternalAudit',
  'EmployeeRequest',
  'Other',
] as const;

export type Reason = (typeof REASONS)[number];

export const isReason = (value: string): value is Reason =>
  (REASONS as readonly string[]).includes(value);

/** The longest reference (`AuthorityExportRequests.MaxReferenceLength`, 06 `Reference` nvc(120)). */
export const REFERENCE_MAX = 120;

/** The longest justification of the sensitive data (`AuthorityExportRequests.MaxJustificationLength`, 06 nvc(400)). */
export const JUSTIFICATION_MAX = 400;

/** The most work sites a request names one by one (`AuthorityExportRequests.MaxWorkSites`); a wider scope is the whole employer. */
export const WORK_SITES_MAX = 500;

/** The most workers a request names one by one (`AuthorityExportRequests.MaxEmployees`). */
export const EMPLOYEES_MAX = 1000;

/**
 * The zone where "today" ends the period (`AuthorityExports.ReferenceZone` of the API): the API decides the last day by its own clock in this zone, so the
 * web shows the same day, by the clock of the server (`serverNow`) and never by the one of the device.
 */
export const REFERENCE_ZONE = 'America/Mexico_City';

/** Today in the zone of reference, as an ISO date: the latest last day of the period. */
export function exportToday(now: number = serverNow()): string {
  return localDateOf(new Date(now).toISOString(), REFERENCE_ZONE);
}

/** The four steps of UX-075, in order. */
export const STEPS = ['scope', 'content', 'reason', 'summary'] as const;

export type Step = (typeof STEPS)[number];

/** A worker chosen in the scope: their id, how the page names them (name and number, never the CURP, RFC or NSS) and whether they left. */
export interface ChosenWorker {
  id: string;
  label: string;
  terminated: boolean;
}

/** What the wizard holds while the person fills it. */
export interface ExportValues {
  employerId: string;
  workSiteIds: string[];
  workers: ChosenWorker[];
  from: string;
  to: string;
  includeCoordinates: boolean;
  includeSelfies: boolean;
  sensitiveJustification: string;
  reasonCode: string;
  reference: string;
}

export type ExportField = keyof ExportValues;

export const emptyValues = (): ExportValues => ({
  employerId: '',
  workSiteIds: [],
  workers: [],
  from: '',
  to: '',
  includeCoordinates: false,
  includeSelfies: false,
  sensitiveJustification: '',
  reasonCode: '',
  reference: '',
});

/** A rule of the request the wizard checks before it sends it; each one has its message in the page. */
export type Rule =
  | 'employerRequired'
  | 'workSitesTooMany'
  | 'workersTooMany'
  | 'fromRequired'
  | 'toRequired'
  | 'toBeforeFrom'
  | 'toAfterToday'
  | 'justificationRequired'
  | 'justificationTooLong'
  | 'reasonRequired'
  | 'referenceRequired'
  | 'referenceTooLong';

/** A date as an `<input type="date">` gives it. */
const DATE = /^\d{4}-\d{2}-\d{2}$/;

/**
 * The rules of the request (AuthorityExportRequests of the API, 29b), checked in the browser to say them under each field before sending: the
 * employer; at most 500 work sites and 1000 workers; both dates, in order, and the period ending `today` at the latest (in the zone of reference);
 * the justification when something sensitive goes in (RF-AUT-002 CA2, PRV-035); the reason and the reference (RF-AUT-005 CA1). The API checks them
 * all again, and its answer wins.
 */
export function checkValues(
  values: ExportValues,
  today: string,
): { field: ExportField; rule: Rule }[] {
  const found: { field: ExportField; rule: Rule }[] = [];
  if (values.employerId === '') {
    found.push({ field: 'employerId', rule: 'employerRequired' });
  }

  if (values.workSiteIds.length > WORK_SITES_MAX) {
    found.push({ field: 'workSiteIds', rule: 'workSitesTooMany' });
  }

  if (values.workers.length > EMPLOYEES_MAX) {
    found.push({ field: 'workers', rule: 'workersTooMany' });
  }

  const hasFrom = DATE.test(values.from);
  if (!hasFrom) {
    found.push({ field: 'from', rule: 'fromRequired' });
  }

  if (!DATE.test(values.to)) {
    found.push({ field: 'to', rule: 'toRequired' });
  } else if (hasFrom && values.to < values.from) {
    found.push({ field: 'to', rule: 'toBeforeFrom' });
  } else if (values.to > today) {
    found.push({ field: 'to', rule: 'toAfterToday' });
  }

  if (values.includeCoordinates || values.includeSelfies) {
    const justification = values.sensitiveJustification.trim();
    if (justification === '') {
      found.push({ field: 'sensitiveJustification', rule: 'justificationRequired' });
    } else if (justification.length > JUSTIFICATION_MAX) {
      found.push({ field: 'sensitiveJustification', rule: 'justificationTooLong' });
    }
  }

  if (!isReason(values.reasonCode)) {
    found.push({ field: 'reasonCode', rule: 'reasonRequired' });
  }

  const reference = values.reference.trim();
  if (reference === '') {
    found.push({ field: 'reference', rule: 'referenceRequired' });
  } else if (reference.length > REFERENCE_MAX) {
    found.push({ field: 'reference', rule: 'referenceTooLong' });
  }

  return found;
}

/** The fields each step owns, which "Siguiente" checks before it moves on; the summary owns none. */
export const FIELDS_OF_STEP: Record<Step, readonly ExportField[]> = {
  scope: ['employerId', 'workSiteIds', 'workers', 'from', 'to'],
  content: ['includeCoordinates', 'includeSelfies', 'sensitiveJustification'],
  reason: ['reasonCode', 'reference'],
  summary: [],
};

/** A field of the wizard, or the template, which is no field: the step "Contenido" shows what the API says of it. */
export type Placement = ExportField | 'template';

/** Where each field of the body (07 §1.3 `errors`, the names of `AuthorityExportRequests` and of the validator of the request) goes back. */
const PLACEMENT_OF_KEY: Partial<Record<string, Placement>> = {
  employerId: 'employerId',
  workSiteIds: 'workSiteIds',
  employeeIds: 'workers',
  from: 'from',
  to: 'to',
  template: 'template',
  'template.code': 'template',
  'template.version': 'template',
  includeSensitive: 'sensitiveJustification',
  sensitiveJustification: 'sensitiveJustification',
  reasonCode: 'reasonCode',
  reference: 'reference',
};

/** The step that owns a field, or the template. */
export function stepOf(placement: Placement): Step {
  if (placement === 'template') {
    return 'content';
  }

  return STEPS.find((step) => FIELDS_OF_STEP[step].includes(placement)) ?? 'summary';
}

/**
 * The errors of a 400 of the API on the fields of the wizard (each with all its messages), and the messages of any other key, which the summary shows.
 * They come in the order of the steps, so the first one is on the earliest step.
 */
export function placeErrors(errors: Record<string, string[]>): {
  placed: { placement: Placement; message: string }[];
  rest: string[];
} {
  const placed: { placement: Placement; message: string }[] = [];
  const rest: string[] = [];
  for (const [key, messages] of Object.entries(errors)) {
    const placement = PLACEMENT_OF_KEY[key];
    if (placement === undefined) {
      rest.push(...messages);
    } else {
      placed.push({ placement, message: messages.join(' ') });
    }
  }

  placed.sort((a, b) => STEPS.indexOf(stepOf(a.placement)) - STEPS.indexOf(stepOf(b.placement)));
  return { placed, rest };
}

/**
 * The body of POST /exports/authority (07): without work sites or workers, the whole employer; no template, so the API takes the one in force today
 * (RN-242); the switches always, and the justification only when something sensitive goes in (a text typed and then switched off is not sent).
 */
export function draftOf(values: ExportValues): AuthorityExportDraft {
  const sensitive = values.includeCoordinates || values.includeSelfies;
  return {
    employerId: values.employerId,
    workSiteIds: values.workSiteIds.length > 0 ? values.workSiteIds : null,
    employeeIds: values.workers.length > 0 ? values.workers.map((worker) => worker.id) : null,
    from: values.from,
    to: values.to,
    template: null,
    reasonCode: values.reasonCode,
    reference: values.reference.trim(),
    includeSensitive: { coordinates: values.includeCoordinates, selfies: values.includeSelfies },
    sensitiveJustification: sensitive ? values.sensitiveJustification.trim() : null,
  };
}
