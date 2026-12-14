import { createI18n } from '@jornada/i18n';
import { describe, expect, it } from 'vitest';
import {
  LINK_MARGIN_MS,
  canCancel,
  exportPath,
  fileSize,
  isReport,
  isReportFailureCode,
  linkExpired,
  shownStatus,
  statusBadge,
  statusLabel,
} from './exports';

const t = createI18n().t;
const ME = '0190A000-0000-7000-8000-00000000000A';

describe('the helpers of the downloads center', () => {
  it('tells a report asked for in the background, and the codes of its generation that have words (BLK-F1-032 part 32i-2)', () => {
    expect(isReport({ kind: 'Report' })).toBe(true);
    expect(isReport({ kind: 'Authority' })).toBe(false);
    expect(isReport({ kind: 'report' })).toBe(false);
    for (const code of [
      'ExportAccessRevoked',
      'ExportScopeEmpty',
      'ExportReportRefused',
      'ExportReportTooLarge',
    ]) {
      expect(isReportFailureCode(code)).toBe(true);
    }

    expect(isReportFailureCode('ExportGenerationFailed')).toBe(false);
    expect(isReportFailureCode(null)).toBe(false);
  });

  it('names the status of the API in words, and shows a complete export whose files expired as "Caducada"', () => {
    expect(statusLabel(t, 'Queued')).toBe('En cola');
    expect(statusLabel(t, 'Running')).toBe('Generando');
    expect(statusLabel(t, 'Completed')).toBe('Lista');
    expect(statusLabel(t, 'Failed')).toBe('Falló');
    expect(statusLabel(t, 'Cancelled')).toBe('Cancelada');
    expect(statusLabel(t, 'Expired')).toBe('Caducada');
    // One this web does not know yet is shown as the API names it.
    expect(statusLabel(t, 'Archived')).toBe('Archived');
    expect(statusBadge('Archived')).toBeNull();

    expect(shownStatus({ status: 'Completed', filesAvailable: true })).toBe('Completed');
    expect(shownStatus({ status: 'Completed', filesAvailable: false })).toBe('Expired');
    expect(shownStatus({ status: 'Queued', filesAvailable: false })).toBe('Queued');
  });

  it('offers the cancellation only to the requester while the export waits in the queue, whatever the case of the ids', () => {
    const own = { requestedBy: { userId: ME.toLowerCase(), displayName: null } };
    expect(canCancel({ ...own, status: 'Queued' }, ME)).toBe(true);
    expect(canCancel({ ...own, status: 'Running' }, ME)).toBe(false);
    expect(
      canCancel(
        {
          requestedBy: { userId: '0190a000-0000-7000-8000-00000000000b', displayName: 'Laura' },
          status: 'Queued',
        },
        ME,
      ),
    ).toBe(false);
  });

  it('takes a link as expired a minute before its expiresAt', () => {
    const expiresAt = '2026-12-10T18:00:00Z';
    const at = Date.parse(expiresAt);
    expect(linkExpired(expiresAt, at - LINK_MARGIN_MS - 1)).toBe(false);
    expect(linkExpired(expiresAt, at - LINK_MARGIN_MS)).toBe(true);
    expect(linkExpired(expiresAt, at + 1)).toBe(true);
  });

  it('writes the size of a file in units of 1,024, and accepts it as text (an int64 of the contract)', () => {
    expect(fileSize(t, 812)).toBe('812 B');
    expect(fileSize(t, '2048')).toBe('2 KB');
    expect(fileSize(t, 1_572_864)).toBe('1.5 MB');
    expect(fileSize(t, 3 * 1024 ** 3)).toBe('3 GB');
  });

  it('puts only the id of the export in the address', () => {
    expect(exportPath('0190a000-0000-7000-8000-0000000000f1')).toBe(
      '/reportes/descargas/0190a000-0000-7000-8000-0000000000f1',
    );
    expect(exportPath('a/b')).toBe('/reportes/descargas/a%2Fb');
  });
});
