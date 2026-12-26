/**
 * SQLCipher guards for the offline queue (05 §6.3, SEC-039, BLK-F0-002).
 *
 * `expo-sqlite` only encrypts when SQLCipher is compiled in (`useSQLCipher: true` in the config plugin, and not in
 * Expo Go). When it is NOT, `PRAGMA key = ...` does not fail: the database silently stays PLAIN. The only reliable
 * probe is `PRAGMA cipher_version`, which returns a row on SQLCipher builds and nothing on plain SQLite. The app must
 * refuse to operate offline when the probe fails.
 *
 * Nothing here imports `expo-sqlite`: the database is any object with the one method used, so the guard is testable
 * in Node and the package does not depend on a specific SQLite binding.
 */

/** The minimum a database handle must offer. `expo-sqlite`'s `SQLiteDatabase.getFirstAsync` satisfies it. */
export interface SqlCipherProbeTarget {
  getFirstAsync(source: string): Promise<unknown>;
}

export type SqlCipherUnavailableReason = 'not-compiled-in' | 'probe-failed';

export class SqlCipherUnavailableError extends Error {
  readonly reason: SqlCipherUnavailableReason;

  constructor(reason: SqlCipherUnavailableReason, message: string, options?: { cause?: unknown }) {
    super(message, options);
    this.name = 'SqlCipherUnavailableError';
    this.reason = reason;
  }
}

function readCipherVersion(row: unknown): string | undefined {
  if (typeof row !== 'object' || row === null) {
    return undefined;
  }
  const version = (row as Record<string, unknown>).cipher_version;
  return typeof version === 'string' && version.trim().length > 0 ? version.trim() : undefined;
}

/**
 * Runs `PRAGMA cipher_version` and returns the SQLCipher version, for example "4.5.7 community".
 * Throws {@link SqlCipherUnavailableError} when there is no version (plain SQLite: the database would NOT be
 * encrypted) or when the probe itself fails (fail closed: availability is unknown).
 *
 * Call it right after opening the database and BEFORE writing anything; do it before or after `PRAGMA key`, the
 * result does not depend on the key.
 */
export async function assertSqlCipherAvailable(db: SqlCipherProbeTarget): Promise<string> {
  let row: unknown;
  try {
    row = await db.getFirstAsync('PRAGMA cipher_version');
  } catch (cause) {
    throw new SqlCipherUnavailableError(
      'probe-failed',
      'Could not verify SQLCipher (PRAGMA cipher_version failed); the offline queue must not be used',
      { cause },
    );
  }
  const version = readCipherVersion(row);
  if (version === undefined) {
    throw new SqlCipherUnavailableError(
      'not-compiled-in',
      'SQLCipher is not available (PRAGMA cipher_version returned no version); the database would be unencrypted',
    );
  }
  return version;
}

/** The first 16 bytes of every plain SQLite file: "SQLite format 3" followed by a NUL byte. */
const SQLITE_MAGIC = [
  0x53, 0x51, 0x4c, 0x69, 0x74, 0x65, 0x20, 0x66, 0x6f, 0x72, 0x6d, 0x61, 0x74, 0x20, 0x33, 0x00,
] as const;

/**
 * True when `bytes` (at least the first 16 bytes of a database file) start with the plain SQLite header. An
 * encrypted SQLCipher file looks like random data and must NOT: this is the check of the spike "the SQLCipher file
 * does not open without the key / has no readable header". Fewer than 16 bytes cannot be a SQLite header.
 */
export function isPlainSqliteHeader(bytes: Uint8Array): boolean {
  if (bytes.length < SQLITE_MAGIC.length) {
    return false;
  }
  return SQLITE_MAGIC.every((expected, index) => bytes[index] === expected);
}
