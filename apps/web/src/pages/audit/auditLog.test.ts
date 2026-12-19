import type { AuditEntryView, ExportSummary } from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  EMPTY_FILTERS,
  actionLabel,
  auditCsv,
  auditParams,
  checkFilters,
  csvCell,
  csvName,
  entityLabel,
  exportsCsv,
  fieldLabel,
  isFiltered,
  readChanges,
  startOfDay,
  toCsv,
  valueText,
} from './auditLog';

const t = createI18n().t;
const ME = '0190a000-0000-7000-8000-000000000001';

/** An entry of the log as the API sends it, by the person of the session on 9-dic at 10:05 in Mexico City (16:05 UTC). */
const entry = (overrides: Partial<AuditEntryView> = {}): AuditEntryView => ({
  seq: 41,
  occurredAt: '2026-12-09T16:05:00Z',
  actor: {
    kind: 'User',
    userId: ME,
    role: 'TenantAdmin',
    supportGrantId: null,
    assistedAccess: false,
  },
  action: 'ExportRequested',
  entityType: 'ExportJob',
  entityId: '0190a000-0000-7000-8000-0000000000f1',
  scope: null,
  changes: null,
  reason: 'Inspection',
  ipCommitment: null,
  prevHash: '0'.repeat(64),
  entryHash: 'e'.repeat(64),
  ...overrides,
});

describe('a CSV made in the browser (SUPUESTO of part 29k: 07 has no CSV of the log)', () => {
  it('puts an apostrophe in front of every cell a spreadsheet would read as a formula (OWASP, CSV injection), as the CSV of the API does', () => {
    expect(csvCell('=SUM(A1:A9)')).toBe("'=SUM(A1:A9)");
    expect(csvCell('+52 55 1234 5678')).toBe("'+52 55 1234 5678");
    expect(csvCell('-1')).toBe("'-1");
    expect(csvCell('@SUM(A1)')).toBe("'@SUM(A1)");
    expect(csvCell('\t=1')).toBe("'\t=1");
    // A carriage return is also a line break: the cell goes between quotes as well.
    expect(csvCell('\r=1')).toBe('"\'\r=1"');
    // A formula with quotes and commas: the apostrophe first, then the quotes of RFC 4180, so the spreadsheet reads it as text.
    expect(csvCell('=HYPERLINK("https://x.test","clic")')).toBe(
      '"\'=HYPERLINK(""https://x.test"",""clic"")"',
    );
    // Only at the start: a sign inside a text is plain text.
    expect(csvCell('a=b')).toBe('a=b');
    expect(csvCell('2026-12-09T16:05:00Z')).toBe('2026-12-09T16:05:00Z');
  });

  it('quotes a cell with a comma, a quote or a line break as RFC 4180 says, and leaves any other as it is', () => {
    expect(csvCell('Ana, López')).toBe('"Ana, López"');
    expect(csvCell('dijo "sí"')).toBe('"dijo ""sí"""');
    expect(csvCell('dos\nlíneas')).toBe('"dos\nlíneas"');
    expect(csvCell('Exportación pedida')).toBe('Exportación pedida');
    expect(csvCell('')).toBe('');
  });

  it('writes UTF-8 with BOM, a comma between cells and CR LF after each row, every cell through the same rule', () => {
    expect(
      toCsv([
        ['Folio', 'Acción'],
        ['=1+1', 'a,b'],
      ]),
    ).toBe('\uFEFFFolio,Acción\r\n\'=1+1,"a,b"\r\n');
  });

  it('names the file by what it holds and the day of Mexico City by the clock of the server, nothing of a person', () => {
    // 05:30 UTC of the 10th is still the 9th in Mexico City.
    expect(csvName('acciones', Date.parse('2026-12-10T05:30:00Z'))).toBe(
      'bitacora-acciones-2026-12-09.csv',
    );
    expect(csvName('exportaciones', Date.parse('2026-12-10T06:00:00Z'))).toBe(
      'bitacora-exportaciones-2026-12-10.csv',
    );
  });

  it('writes each entry with its action, entity and actor in words and in code, and a value of the API that looks like a formula is never one', () => {
    const csv = auditCsv(t, [
      entry({
        entityId: '=cmd|"/c calc"!A1',
        reason: '@SUM(1+1)',
        changes: [{ field: 'status', before: 'Queued', after: 'Cancelled' }],
        scope: { fileId: '-registros.csv' },
        ipCommitment: 'c'.repeat(64),
        actor: {
          kind: 'Support',
          userId: null,
          role: null,
          supportGrantId: '0190a000-0000-7000-8000-0000000000aa',
          assistedAccess: true,
        },
      }),
    ]);

    expect(csv.startsWith('\uFEFF')).toBe(true);
    expect(csv.endsWith('\r\n')).toBe(true);
    const [header, row, rest] = csv.slice(1).split('\r\n');
    expect(header).toBe(
      'Folio,Fecha y hora (Ciudad de México),Instante (UTC),Tipo de actor,Id de la persona,Rol,Acceso asistido,Id del acceso asistido,Acción,' +
        'Código de la acción,Tipo de entidad,Código del tipo de entidad,Id de la entidad,Motivo,Cambios (JSON),Alcance (JSON),' +
        'IP protegida (compromiso),Hash anterior,Hash de la entrada',
    );
    expect(row).toBe(
      [
        '41',
        '09/12/2026 a las 10:05',
        '2026-12-09T16:05:00Z',
        'Soporte',
        '',
        '',
        'Sí',
        '0190a000-0000-7000-8000-0000000000aa',
        'Exportación pedida',
        'ExportRequested',
        'Exportación',
        'ExportJob',
        '"\'=cmd|""/c calc""!A1"',
        "'@SUM(1+1)",
        '"[{""field"":""status"",""before"":""Queued"",""after"":""Cancelled""}]"',
        '"{""fileId"":""-registros.csv""}"',
        'c'.repeat(64),
        '0'.repeat(64),
        'e'.repeat(64),
      ].join(','),
    );
    expect(rest).toBe('');
  });

  it('writes who asked for each export by their id, never by their name', () => {
    const exportSummary: ExportSummary = {
      exportId: '0190a000-0000-7000-8000-0000000000f3',
      kind: 'Authority',
      reportCode: null,
      status: 'Completed',
      reasonCode: 'Lawsuit',
      from: '2026-11-01',
      to: '2026-11-30',
      requestedAt: '2026-12-09T16:05:00Z',
      requestedBy: { userId: ME, displayName: 'Ana López' },
      expiresAt: '2026-12-10T16:05:00Z',
      filesAvailable: true,
      verificationCode: 'JRN-7Q4K-2M9X',
      manifestSha256: 'a'.repeat(64),
      rowCount: 1200,
      errorCode: null,
    };

    const csv = exportsCsv(t, [exportSummary]);

    expect(csv).not.toContain('Ana');
    const [header, row] = csv.slice(1).split('\r\n');
    expect(header).toBe(
      'Folio,Tipo,Reporte,Motivo,Desde,Hasta,Id de quien la pidió,Pedida el (Ciudad de México),Estado,' +
        'Archivos disponibles hasta (Ciudad de México),Código de verificación,Hash del paquete',
    );
    expect(row).toBe(
      [
        '0190a000-0000-7000-8000-0000000000f3',
        'Exportación para la autoridad',
        '',
        'Juicio',
        '2026-11-01',
        '2026-11-30',
        ME,
        '09/12/2026 a las 10:05',
        'Lista',
        '10/12/2026 a las 10:05',
        'JRN-7Q4K-2M9X',
        'a'.repeat(64),
      ].join(','),
    );
  });
});

describe('the filters of the log (07 GET /audit-entries)', () => {
  it('starts a day at its midnight in the IANA zone, read from Intl and never a fixed offset', () => {
    expect(startOfDay('2026-12-09')).toBe('2026-12-09T06:00:00.000Z');
    // Mexico City kept summer time until October 2022.
    expect(startOfDay('2022-07-01')).toBe('2022-07-01T05:00:00.000Z');
    expect(startOfDay('2026-07-01', 'Europe/Madrid')).toBe('2026-06-30T22:00:00.000Z');
    // The day summer time starts in New York, after its midnight.
    expect(startOfDay('2026-03-08', 'America/New_York')).toBe('2026-03-08T05:00:00.000Z');
    expect(startOfDay('2026-03-09', 'America/New_York')).toBe('2026-03-09T04:00:00.000Z');
    expect(() => startOfDay('09/12/2026')).toThrow(RangeError);
  });

  it('asks only for the filters given, trimmed, with the days as the instants that bound them in Mexico City (the last one exclusive)', () => {
    expect(auditParams(EMPTY_FILTERS)).toEqual({ limit: 50 });
    expect(
      auditParams({
        action: 'RoleGranted',
        entityType: 'Employee',
        entityId: '  0190a000-0000-7000-8000-0000000000e1 ',
        actor: ' 0190A000-0000-7000-8000-00000000000A ',
        from: '2026-12-01',
        to: '2026-12-09',
        sensitiveOnly: false,
      }),
    ).toEqual({
      actor: '0190a000-0000-7000-8000-00000000000a',
      entityType: 'Employee',
      entityId: '0190a000-0000-7000-8000-0000000000e1',
      action: 'RoleGranted',
      fromInstant: '2026-12-01T06:00:00.000Z',
      toInstant: '2026-12-10T06:00:00.000Z',
      limit: 50,
    });
    // Only one end of the days, and the same day as both ends.
    expect(auditParams({ ...EMPTY_FILTERS, to: '2026-12-31' })).toEqual({
      toInstant: '2027-01-01T06:00:00.000Z',
      limit: 50,
    });
    expect(auditParams({ ...EMPTY_FILTERS, from: '2026-12-09', to: '2026-12-09' })).toEqual({
      fromInstant: '2026-12-09T06:00:00.000Z',
      toInstant: '2026-12-10T06:00:00.000Z',
      limit: 50,
    });
  });

  it('PRV_032_asks_only_for_the_accesses_to_sensitive_data_by_the_action_of_the_api_whatever_action_was_chosen', () => {
    expect(auditParams({ ...EMPTY_FILTERS, action: 'RoleGranted', sensitiveOnly: true })).toEqual({
      action: 'SensitiveDataAccessed',
      limit: 50,
    });
    expect(isFiltered({ ...EMPTY_FILTERS, sensitiveOnly: true })).toBe(true);
    expect(isFiltered(EMPTY_FILTERS)).toBe(false);
  });

  it('checks the rules of the API before it asks: the id of a person, an id of an entity in ASCII without spaces, and the last day not before the first', () => {
    expect(checkFilters(EMPTY_FILTERS)).toEqual([]);
    expect(
      checkFilters({
        ...EMPTY_FILTERS,
        actor: ` ${ME.toUpperCase()} `,
        entityId: 'E2E-0190',
        from: '2026-12-09',
        to: '2026-12-09',
      }),
    ).toEqual([]);
    expect(
      checkFilters({
        ...EMPTY_FILTERS,
        actor: 'Ana López',
        entityId: 'con espacio',
        from: '2026-12-09',
        to: '2026-12-08',
      }),
    ).toEqual([
      { field: 'actor', rule: 'actorInvalid' },
      { field: 'entityId', rule: 'entityIdInvalid' },
      { field: 'to', rule: 'toBeforeFrom' },
    ]);
    expect(checkFilters({ ...EMPTY_FILTERS, entityId: 'acción' })).toEqual([
      { field: 'entityId', rule: 'entityIdInvalid' },
    ]);
    expect(checkFilters({ ...EMPTY_FILTERS, entityId: 'x'.repeat(65) })).toEqual([
      { field: 'entityId', rule: 'entityIdInvalid' },
    ]);
    expect(checkFilters({ ...EMPTY_FILTERS, entityId: 'x'.repeat(64) })).toEqual([]);
  });

  it('says a day out of what the API and the zone of reference read instead of leaving it out, and the last day 9998-12-30 at most', () => {
    // A date field takes years of 5 and 6 digits; the API takes instants of the years 0001 to 9998, and the last day asks for the start of the next.
    expect(checkFilters({ ...EMPTY_FILTERS, from: '20261-12-01' })).toEqual([
      { field: 'from', rule: 'dateOutOfRange' },
    ]);
    expect(checkFilters({ ...EMPTY_FILTERS, from: '2026-12-01', to: '9999-12-31' })).toEqual([
      { field: 'to', rule: 'dateOutOfRange' },
    ]);
    expect(checkFilters({ ...EMPTY_FILTERS, to: '9998-12-31' })).toEqual([
      { field: 'to', rule: 'dateOutOfRange' },
    ]);
    expect(checkFilters({ ...EMPTY_FILTERS, from: '1899-12-31', to: '0099-01-01' })).toEqual([
      { field: 'from', rule: 'dateOutOfRange' },
      { field: 'to', rule: 'dateOutOfRange' },
    ]);
    expect(checkFilters({ ...EMPTY_FILTERS, from: '1900-01-01', to: '9998-12-30' })).toEqual([]);
    expect(auditParams({ ...EMPTY_FILTERS, from: '1900-01-01', to: '9998-12-30' })).toEqual({
      fromInstant: startOfDay('1900-01-01'),
      toInstant: '9998-12-31T06:00:00.000Z',
      limit: 50,
    });
  });
});

describe('an entry in words', () => {
  it('reads the plain changes with their values and the protected ones only as whether they changed, and never guesses another shape', () => {
    expect(readChanges(null)).toBeNull();
    expect(readChanges([])).toEqual([]);
    expect(
      readChanges([
        { field: 'name', before: 'Matriz', after: 'Matriz Norte' },
        { field: 'email', changed: true, digest: 'f'.repeat(64) },
        { field: 'latitude', before: null, after: 19.4326 },
      ]),
    ).toEqual([
      { kind: 'plain', field: 'name', before: 'Matriz', after: 'Matriz Norte' },
      { kind: 'protected', field: 'email', changed: true },
      { kind: 'plain', field: 'latitude', before: null, after: 19.4326 },
    ]);
    expect(readChanges({ field: 'name' })).toBe('unreadable');
    expect(readChanges([{ field: 3, before: 1, after: 2 }])).toBe('unreadable');
    expect(readChanges([{ field: 'name' }])).toBe('unreadable');
    expect(readChanges(['name'])).toBe('unreadable');
  });

  it('names a field by its label, a row of history by the label of its kind and its key, and any other as the API names it', () => {
    expect(fieldLabel(t, 'status')).toBe('Estado');
    expect(fieldLabel(t, 'assignment.0190a000-0000-7000-8000-0000000000e1')).toBe(
      'Adscripción (0190a000-0000-7000-8000-0000000000e1)',
    );
    expect(fieldLabel(t, 'shoeSize')).toBe('shoeSize');
    expect(fieldLabel(t, 'shoe.size')).toBe('shoe.size');
    expect(fieldLabel(t, '.status')).toBe('.status');
  });

  it('names an action and a kind of entity in words, and one this web does not know yet as the API names it', () => {
    expect(actionLabel(t, 'ExportRequested')).toBe('Exportación pedida');
    expect(actionLabel(t, 'SensitiveDataAccessed')).toBe('Acceso a datos sensibles');
    // BLK-F1-009 part 9e-2: an invitation by e-mail asked for (also when sent again), before the worker host sends it (`InvitationSent`).
    expect(actionLabel(t, 'InvitationRequested')).toBe('Invitación por correo pedida');
    expect(actionLabel(t, 'SomethingNew')).toBe('SomethingNew');
    expect(entityLabel(t, 'ExportJob')).toBe('Exportación');
    expect(entityLabel(t, 'SomethingNew')).toBe('SomethingNew');
  });

  it('says a value in words: none, yes or no, an empty text, a list joined by commas', () => {
    expect(valueText(t, null)).toBe('Sin valor');
    expect(valueText(t, undefined)).toBe('Sin valor');
    expect(valueText(t, true)).toBe('Sí');
    expect(valueText(t, false)).toBe('No');
    expect(valueText(t, '')).toBe('Texto vacío');
    expect(valueText(t, 'Matriz')).toBe('Matriz');
    expect(valueText(t, 480)).toBe('480');
    expect(valueText(t, [])).toBe('Ninguno');
    expect(valueText(t, ['a', 2, true, { b: 1 }])).toBe('a, 2, Sí, {"b":1}');
  });
});
