import type { ImportView } from '@jornada/api-client';
import { PEOPLE } from './person';

/** The page of the import of workers (UX-079; BLK-F1-009 part 9h-1). */
export const IMPORT_PEOPLE = `${PEOPLE}/importar`;

/** The only kind of import this cut uploads (07 POST /imports: `kind` Employees; the balances and the assignments arrive with their blocks). */
export const EMPLOYEES_KIND = 'Employees';

/**
 * The columns of the template of the workers, in its order, and whether every file must have them: the same list as the reader of the API
 * (`EmployeeImportColumns.All` in the module Organization). The reader takes the header in any order and ignores case and accents, but the template
 * gives the names as the API writes them.
 */
export const EMPLOYEE_COLUMNS = [
  { name: 'numero_empleado', required: true },
  { name: 'rfc_razon_social', required: true },
  { name: 'nombre', required: true },
  { name: 'primer_apellido', required: true },
  { name: 'segundo_apellido', required: false },
  { name: 'nombre_corto', required: false },
  { name: 'correo', required: false },
  { name: 'celular', required: false },
  { name: 'curp', required: false },
  { name: 'rfc', required: false },
  { name: 'nss', required: false },
  { name: 'fecha_nacimiento', required: false },
  { name: 'sin_horas_extra', required: false },
  { name: 'fecha_ingreso', required: true },
  { name: 'fecha_antiguedad', required: false },
  { name: 'periodicidad_pago', required: true },
  { name: 'puesto_de_confianza', required: false },
  { name: 'centro', required: true },
  { name: 'area', required: false },
  { name: 'puesto', required: false },
  { name: 'jefe_numero_empleado', required: false },
] as const;

export type EmployeeColumn = (typeof EMPLOYEE_COLUMNS)[number]['name'];

/**
 * The template of the workers: the header alone, with the byte order mark of UTF-8 so a spreadsheet opens its accents right (the reader of the API takes
 * UTF-8 with or without it). Made in the browser: no request, no data of anybody.
 */
export function templateCsv(): string {
  return `\uFEFF${EMPLOYEE_COLUMNS.map((column) => column.name).join(',')}\r\n`;
}

/** The largest CSV file the API takes (07 §1.1: 20 MB, 20,971,520 bytes); a larger one is refused here, before anything is sent. */
export const MAX_FILE_BYTES = 20_971_520;

/** Why a file cannot be uploaded, checked in the browser before sending it, or null when it can be. */
export type FileRefusal = 'notCsv' | 'empty' | 'tooLarge' | 'oneFile';

export function refusalOf(files: readonly File[]): FileRefusal | null {
  if (files.length !== 1) {
    return 'oneFile';
  }

  const [file] = files as [File];
  if (!file.name.toLowerCase().endsWith('.csv')) {
    return 'notCsv';
  }

  if (file.size === 0) {
    return 'empty';
  }

  return file.size > MAX_FILE_BYTES ? 'tooLarge' : null;
}

/** The states of an import (06 ENT-ImportJob; 07 GET /imports/{id}). */
export const IMPORT_STATUSES = [
  'Uploaded',
  'Validating',
  'Validated',
  'Committing',
  'Committed',
  'Failed',
  'Expired',
] as const;

export type ImportStatus = (typeof IMPORT_STATUSES)[number];

export const isImportStatus = (value: string): value is ImportStatus =>
  (IMPORT_STATUSES as readonly string[]).includes(value);

/** How often the page reads an import again while the API works on it. */
export const IMPORT_REFRESH_MS = 2_000;

/** Whether a confirmation stopped in Committing with its reason (07: `haltReason`), which waits for somebody instead of going on by itself. */
export const isHalted = (view: ImportView) =>
  view.status === 'Committing' && view.haltReason !== null;

/** Whether the API is still working on the import, so the page reads it again: the validation, or a confirmation that did not stop. */
export const inProgress = (view: ImportView | undefined) =>
  view !== undefined &&
  (view.status === 'Uploaded' ||
    view.status === 'Validating' ||
    (view.status === 'Committing' && view.haltReason === null));

/** The counts of an import as numbers (the API may write an int64 as text). They mean something only from Validated on. */
export function countsOf(view: ImportView) {
  return {
    total: Number(view.totalRows),
    valid: Number(view.validRows),
    errors: Number(view.errorRows),
    applied: Number(view.appliedRows),
  };
}

/** The modes of a confirmation (07 POST /imports/{id}/commit). */
export type CommitMode = 'ValidOnly' | 'AllOrNothing';

/**
 * The modes the page offers for the counts of a validated import: "solo las válidas" when at least one row is valid, and "todo o nada" only when no row
 * has errors. SUPUESTO: with rows in error, "todo o nada" could only apply nothing, so the page does not offer it; the API would decide the same.
 */
export function modesFor(view: ImportView): CommitMode[] {
  const { valid, errors } = countsOf(view);
  if (view.status !== 'Validated' || valid === 0) {
    return [];
  }

  return errors === 0 ? ['ValidOnly', 'AllOrNothing'] : ['ValidOnly'];
}

/** Whether the import has rows with errors or a problem of the file worth reading (07 GET /imports/{id}/errors): from the end of the validation on. */
export const hasErrorsToRead = (view: ImportView) =>
  view.status === 'Failed' ||
  ((view.status === 'Validated' || view.status === 'Committing' || view.status === 'Committed') &&
    Number(view.errorRows) > 0);
