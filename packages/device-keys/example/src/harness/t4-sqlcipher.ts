import { assertSqlCipherAvailable, isPlainSqliteHeader, toHex } from '@jornada/device-keys';
import { encodeUtf8 } from '@jornada/device-keys';
import * as SecureStore from 'expo-secure-store';
import * as SQLite from 'expo-sqlite';

import { containsBytes, pragmaKeyStatement } from '../core/sqlcipher-helpers';
import { describeError } from '../core/results';
import type { Json, TestEntry } from '../core/results';
import { finishedAt } from './context';
import type { HarnessContext } from './context';
import { readFileBytes } from './files';

const DB_NAME = 'spike-queue.db';
const CONTROL_DB_NAME = 'spike-plain-control.db';
const KEY_NAME = 'spike.t4.sqlcipher-key';
/** Text written into the encrypted database; it must NOT be readable in the file. */
const MARKER = 'SPIKE-ROW-MARKER-0123456789';
const ROWS = 25;

function dbPath(name: string): string {
  // The typings of expo-sqlite declare this constant as `any`; it is the absolute path of the databases directory.
  const directory: unknown = SQLite.defaultDatabaseDirectory;
  if (typeof directory !== 'string') {
    throw new TypeError('expo-sqlite did not report its database directory');
  }
  return `${directory}/${name}`;
}

async function openFresh(name: string): Promise<SQLite.SQLiteDatabase> {
  return SQLite.openDatabaseAsync(name, { useNewConnection: true });
}

async function deleteQuietly(name: string): Promise<void> {
  try {
    await SQLite.deleteDatabaseAsync(name);
  } catch {
    // expo-sqlite rejects when the file does not exist: that is the state we want.
  }
}

async function closeQuietly(db: SQLite.SQLiteDatabase | undefined): Promise<void> {
  try {
    await db?.closeAsync();
  } catch {
    // Already closed or never opened: nothing to do.
  }
}

/** Tries to read the database; returns the SQLite error (a wrong or missing key gives "file is not a database"). */
async function tryRead(name: string, keyStatement: string | null): Promise<Record<string, Json>> {
  let db: SQLite.SQLiteDatabase | undefined;
  try {
    db = await openFresh(name);
    if (keyStatement !== null) {
      await db.execAsync(keyStatement);
    }
    const row = await db.getFirstAsync<{ n: number }>('SELECT count(*) AS n FROM pending_punch');
    return { opened: true, readable: true, rows: row?.n ?? -1 };
  } catch (error) {
    return { opened: db !== undefined, readable: false, error: { ...describeError(error) } };
  } finally {
    await closeQuietly(db);
  }
}

/**
 * T4, the encrypted queue (BLK-F0-002: "the SQLCipher file does not open without the key"; 05 §6.3, SEC-039).
 *
 * 1. A random 256-bit key goes into SecureStore (Keychain WHEN_UNLOCKED_THIS_DEVICE_ONLY on iOS) and is read back.
 * 2. The database is opened, `PRAGMA key` is applied and `assertSqlCipherAvailable` runs `PRAGMA cipher_version`.
 *    Without SQLCipher compiled in, `PRAGMA key` does not fail and the database would be PLAIN: that is a FAIL.
 * 3. 25 rows are written with `withTransactionAsync` (never `withExclusiveTransactionAsync`: it opens a second
 *    connection that does not have the key).
 * 4. The connection is closed and the FILE is inspected: the first 16 bytes must not be the SQLite header and the
 *    marker text must not appear anywhere in it.
 * 5. Negative opens: without a key and with a wrong key must fail; with the right key the rows are back (this proves the
 *    failures were about the key, not a corrupt file).
 * 6. Control: a second database WITHOUT `PRAGMA key` must show the plain SQLite header, so the header check itself is
 *    shown to distinguish the two cases.
 */
export async function runT4(context: HarnessContext): Promise<TestEntry> {
  const problems: string[] = [];
  const data: Record<string, Json> = {};

  // 1. Random key in SecureStore.
  const key = context.random(32);
  await SecureStore.setItemAsync(KEY_NAME, toHex(key), {
    keychainAccessible: SecureStore.WHEN_UNLOCKED_THIS_DEVICE_ONLY,
  });
  const storedBack = await SecureStore.getItemAsync(KEY_NAME);
  const keyRoundTrip = storedBack === toHex(key);
  data.secureStoreKeyRoundTrip = keyRoundTrip;
  if (!keyRoundTrip) problems.push('SecureStore did not return the stored key');
  const keyStatement = pragmaKeyStatement(key);

  await deleteQuietly(DB_NAME);
  await deleteQuietly(CONTROL_DB_NAME);

  // 2 and 3. Open, key, probe, write.
  let db: SQLite.SQLiteDatabase | undefined;
  try {
    db = await openFresh(DB_NAME);
    await db.execAsync(keyStatement);
    let cipherVersion: string | null = null;
    try {
      cipherVersion = await assertSqlCipherAvailable(db);
    } catch (error) {
      problems.push(`SQLCipher is NOT available: ${describeError(error).message}`);
    }
    data.cipherVersion = cipherVersion;
    const database = db;
    await database.execAsync(
      'CREATE TABLE IF NOT EXISTS pending_punch (client_punch_id TEXT PRIMARY KEY, envelope TEXT NOT NULL, state TEXT NOT NULL)',
    );
    await database.withTransactionAsync(async () => {
      for (let index = 0; index < ROWS; index += 1) {
        await database.runAsync(
          'INSERT INTO pending_punch (client_punch_id, envelope, state) VALUES (?, ?, ?)',
          `row-${String(index)}`,
          `${MARKER}-${String(index)}`,
          'pending',
        );
      }
    });
    const count = await database.getFirstAsync<{ n: number }>(
      'SELECT count(*) AS n FROM pending_punch',
    );
    data.rowsWritten = count?.n ?? -1;
    if (count?.n !== ROWS)
      problems.push(`expected ${String(ROWS)} rows, found ${String(count?.n)}`);
  } catch (error) {
    problems.push(
      `opening or writing the encrypted database failed: ${describeError(error).message}`,
    );
  } finally {
    await closeQuietly(db);
  }

  // 4. Inspect the file on disk.
  const file = await readFileBytes(dbPath(DB_NAME));
  // A write-ahead log or a journal, if SQLite left one, could hold the rows instead of the main file: scan them too.
  const sideFiles = [
    await readFileBytes(`${dbPath(DB_NAME)}-wal`),
    await readFileBytes(`${dbPath(DB_NAME)}-journal`),
  ];
  const marker = encodeUtf8(MARKER);
  const plainHeader = isPlainSqliteHeader(file.bytes.slice(0, 16));
  const markerVisible = [file, ...sideFiles].some((candidate) =>
    containsBytes(candidate.bytes, marker),
  );
  data.file = {
    exists: file.exists,
    sizeBytes: file.size,
    walBytes: sideFiles[0]?.size ?? 0,
    journalBytes: sideFiles[1]?.size ?? 0,
    firstBytesHex: toHex(file.bytes.slice(0, 16)),
    plainSqliteHeader: plainHeader,
    plaintextMarkerFound: markerVisible,
  };
  if (!file.exists) problems.push('the database file was not found where expo-sqlite says it is');
  // An empty main file proves nothing about the header: the rows would be elsewhere (a log).
  if (file.exists && file.size === 0)
    problems.push('the main database file is empty, so its header cannot be judged');
  if (plainHeader)
    problems.push('the file starts with the plain "SQLite format 3" header: it is NOT encrypted');
  if (markerVisible)
    problems.push('the plaintext marker is readable in the file: it is NOT encrypted');

  // 5. Negative and positive opens.
  const withoutKey = await tryRead(DB_NAME, null);
  const wrongKeyBytes = context.random(32);
  const wrongKey = await tryRead(DB_NAME, pragmaKeyStatement(wrongKeyBytes));
  const rightKey = await tryRead(DB_NAME, keyStatement);
  data.openWithoutKey = withoutKey;
  data.openWithWrongKey = wrongKey;
  data.openWithRightKey = rightKey;
  if (withoutKey.readable === true) problems.push('the database could be read WITHOUT a key');
  if (wrongKey.readable === true) problems.push('the database could be read with a WRONG key');
  if (rightKey.readable !== true || rightKey.rows !== ROWS) {
    problems.push('the database could not be read back with the right key');
  }

  // 6. Control: a database that was never keyed must look like plain SQLite.
  let control: SQLite.SQLiteDatabase | undefined;
  try {
    control = await openFresh(CONTROL_DB_NAME);
    await control.execAsync(
      "CREATE TABLE control (v TEXT); INSERT INTO control (v) VALUES ('control')",
    );
  } finally {
    await closeQuietly(control);
  }
  const controlFile = await readFileBytes(dbPath(CONTROL_DB_NAME));
  const controlPlain = isPlainSqliteHeader(controlFile.bytes.slice(0, 16));
  data.controlUnkeyedDatabaseHasPlainHeader = controlPlain;
  if (!controlPlain)
    problems.push(
      'control: an unkeyed database did not show the plain header (the check proves nothing)',
    );

  await deleteQuietly(CONTROL_DB_NAME);
  data.problems = problems;

  const version = typeof data.cipherVersion === 'string' ? data.cipherVersion : 'none';
  return {
    status: problems.length === 0 ? 'pass' : 'fail',
    finishedAt: await finishedAt(context),
    summary:
      problems.length === 0
        ? `SQLCipher ${version}; file not readable (no SQLite header, no plaintext); without key and wrong key rejected; right key reads ${String(ROWS)} rows`
        : `PROBLEMS: ${problems.join(' | ')}`,
    data,
  };
}
