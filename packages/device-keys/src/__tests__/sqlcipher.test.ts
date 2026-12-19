import { describe, expect, it, vi } from 'vitest';

import {
  assertSqlCipherAvailable,
  isPlainSqliteHeader,
  SqlCipherUnavailableError,
  type SqlCipherProbeTarget,
} from '../sqlcipher';

function dbReturning(row: unknown): {
  db: SqlCipherProbeTarget;
  getFirstAsync: ReturnType<typeof vi.fn>;
} {
  const getFirstAsync = vi.fn<(source: string) => Promise<unknown>>().mockResolvedValue(row);
  return { db: { getFirstAsync }, getFirstAsync };
}

describe('assertSqlCipherAvailable (05 §6.3)', () => {
  it('runs PRAGMA cipher_version once and returns the version', async () => {
    const { db, getFirstAsync } = dbReturning({ cipher_version: '4.5.7 community' });
    await expect(assertSqlCipherAvailable(db)).resolves.toBe('4.5.7 community');
    expect(getFirstAsync).toHaveBeenCalledTimes(1);
    expect(getFirstAsync).toHaveBeenCalledWith('PRAGMA cipher_version');
  });

  it('trims the version', async () => {
    const { db } = dbReturning({ cipher_version: '  4.6.1 community\n' });
    await expect(assertSqlCipherAvailable(db)).resolves.toBe('4.6.1 community');
  });

  it.each([
    ['no row (plain SQLite ignores the unknown PRAGMA)', null],
    ['undefined', undefined],
    ['an empty row', {}],
    ['an empty version', { cipher_version: '' }],
    ['a blank version', { cipher_version: '   ' }],
    ['a non-string version', { cipher_version: 4 }],
    ['a row with another column', { version: '4.5.7' }],
    ['a bare string (not a row)', '4.5.7'],
  ])(
    'throws SqlCipherUnavailableError (not-compiled-in) when the probe returns %s',
    async (_name, row) => {
      const { db } = dbReturning(row);
      const failure = await assertSqlCipherAvailable(db).catch((error: unknown) => error);
      expect(failure).toBeInstanceOf(SqlCipherUnavailableError);
      expect((failure as SqlCipherUnavailableError).reason).toBe('not-compiled-in');
    },
  );

  it('fails closed when the probe itself fails, keeping the cause', async () => {
    const cause = new Error('database is locked');
    const db: SqlCipherProbeTarget = { getFirstAsync: () => Promise.reject(cause) };
    const failure = await assertSqlCipherAvailable(db).catch((error: unknown) => error);
    expect(failure).toBeInstanceOf(SqlCipherUnavailableError);
    expect((failure as SqlCipherUnavailableError).reason).toBe('probe-failed');
    expect((failure as SqlCipherUnavailableError).cause).toBe(cause);
  });
});

describe('isPlainSqliteHeader', () => {
  const header = new TextEncoder().encode('SQLite format 3\u0000');

  it('recognizes the 16-byte header of an unencrypted SQLite file', () => {
    expect(header.length).toBe(16);
    expect(isPlainSqliteHeader(header)).toBe(true);
    expect(isPlainSqliteHeader(Uint8Array.from([...header, 0x10, 0x00, 0x01, 0x01]))).toBe(true);
  });

  it('is false for encrypted-looking data, short input and near misses', () => {
    expect(
      isPlainSqliteHeader(
        Uint8Array.from({ length: 4096 }, (_value, index) => (index * 37 + 11) & 0xff),
      ),
    ).toBe(false);
    expect(isPlainSqliteHeader(new Uint8Array(0))).toBe(false);
    expect(isPlainSqliteHeader(header.slice(0, 15))).toBe(false);
    expect(isPlainSqliteHeader(new TextEncoder().encode('SQLite format 4\u0000'))).toBe(false);
    expect(isPlainSqliteHeader(new TextEncoder().encode('sqlite format 3\u0000'))).toBe(false);
    const withoutNul = Uint8Array.from(header);
    withoutNul[15] = 0x20;
    expect(isPlainSqliteHeader(withoutNul)).toBe(false);
  });
});
