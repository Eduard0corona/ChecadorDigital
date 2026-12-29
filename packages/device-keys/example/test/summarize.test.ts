import { spawnSync } from 'node:child_process';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

import { afterAll, describe, expect, it } from 'vitest';

import { buildNegatives } from '../src/core/negatives';
import { emptyResults, withTestEntry } from '../src/core/results';
import type { PhoneDescription, TestEntry } from '../src/core/results';
import { buildVectorFile, serializeVectorFile } from '../src/core/vector-file';
import { createTestKey, signedVectors } from './support';

const script = join(import.meta.dirname, '..', 'scripts', 'summarize-results.mjs');
const directory = mkdtempSync(join(tmpdir(), 'jornada-summarize-'));

afterAll(() => {
  rmSync(directory, { recursive: true, force: true });
});

const phone: PhoneDescription = {
  platform: 'android',
  model: 'Test Phone',
  osVersion: 'Android 15 (API 35)',
  appVersion: '0.0.1',
  extra: {},
};

async function writeInputs(): Promise<{ results: string; vectors: string }> {
  const key = createTestKey();
  const vectors = await signedVectors(key, 100);
  const file = buildVectorFile({
    generator: 'test',
    createdAtEpochMs: Date.UTC(2026, 11, 1),
    device: {
      platform: 'android',
      model: 'Test Phone',
      osVersion: 'Android 15',
      keyStorageLevel: 'TEE',
      appVersion: '0.0.1',
    },
    publicKeyJwk: key.jwk,
    vectors,
    negative: buildNegatives(vectors, createTestKey().jwk),
  });
  const entry = (summary: string, data: TestEntry['data']): TestEntry => ({
    status: 'pass',
    finishedAt: '2026-12-01T00:00:00.000Z',
    summary,
    data,
  });
  let results = emptyResults(phone);
  results = withTestEntry(
    results,
    't1',
    entry('ok', {
      default: { keyStorageLevel: 'TEE', generateKeyMs: 120 },
      withoutStrongBox: { keyStorageLevel: 'TEE' },
      requireHardware: { outcome: 'created' },
    }),
  );
  results = withTestEntry(
    results,
    't2',
    entry('ok', {
      signLatencyMs: { p50Ms: 11, p95Ms: 20 },
    }),
  );
  results = withTestEntry(
    results,
    't3',
    entry('ok', {
      comparisons: [{ verdict: 'pass', elapsedWallMinutes: 120, differenceMs: 450 }],
      rebootDetectedEver: true,
    }),
  );
  results = withTestEntry(
    results,
    't4',
    entry('ok', {
      cipherVersion: '4.6.1 community',
      file: { plainSqliteHeader: false, plaintextMarkerFound: false },
      openWithoutKey: { readable: false },
      openWithWrongKey: { readable: false },
      openWithRightKey: { readable: true },
    }),
  );
  const resultsPath = join(directory, 'results.json');
  const vectorsPath = join(directory, 'device-android-test-phone-20261201.json');
  writeFileSync(resultsPath, JSON.stringify(results));
  writeFileSync(vectorsPath, serializeVectorFile(file));
  return { results: resultsPath, vectors: vectorsPath };
}

function run(...args: string[]): { status: number | null; stdout: string; stderr: string } {
  const result = spawnSync(process.execPath, [script, ...args], { encoding: 'utf8' });
  return { status: result.status, stdout: result.stdout, stderr: result.stderr };
}

describe('scripts/summarize-results.mjs', () => {
  it('prints the rows of tables A and B, leaving the signature verification to dotnet test', async () => {
    const inputs = await writeInputs();
    const output = run(inputs.results);
    expect(output.status).toBe(0);
    expect(output.stdout).toContain(
      '| Test Phone | Android 15 (API 35) | TEE | TEE | 120 | 11 / 20 | created | PENDIENTE: dotnet test | |',
    );
    expect(output.stdout).toContain(
      '| Test Phone | 120 min: 450 ms (pass) | sí | cifra (SQLCipher 4.6.1 community) |',
    );
    expect(output.stdout).not.toContain('signDigest');
  });

  it('rejects a file that is not a results file and a missing argument', async () => {
    const inputs = await writeInputs();
    const bad = run(inputs.vectors);
    expect(bad.status).toBe(1);
    expect(bad.stderr).toContain('no es un archivo de resultados');
    expect(run().status).toBe(1);
  });
});
