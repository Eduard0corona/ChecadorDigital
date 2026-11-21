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

async function writeInputs(
  signDigestSignatureOf: 0 | 1,
): Promise<{ results: string; vectors: string }> {
  const key = createTestKey();
  const vectors = await signedVectors(key, 100);
  const first = vectors[0];
  const signatureSource = vectors[signDigestSignatureOf];
  if (first === undefined || signatureSource === undefined) throw new Error('No vectors');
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
      // A valid ES256 signature over the JCS of `first` is exactly what a working signDigest must produce.
      signDigest: {
        supported: true,
        vectorId: first.id,
        jcsSha256: first.jcsSha256,
        signature: signatureSource.signature,
      },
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
  const resultsPath = join(directory, `results-${String(signDigestSignatureOf)}.json`);
  const vectorsPath = join(
    directory,
    `device-android-test-phone-20261201-${String(signDigestSignatureOf)}.json`,
  );
  writeFileSync(resultsPath, JSON.stringify(results));
  writeFileSync(vectorsPath, serializeVectorFile(file));
  return { results: resultsPath, vectors: vectorsPath };
}

function run(...args: string[]): { status: number | null; stdout: string; stderr: string } {
  const result = spawnSync(process.execPath, [script, ...args], { encoding: 'utf8' });
  return { status: result.status, stdout: result.stdout, stderr: result.stderr };
}

describe('scripts/summarize-results.mjs', () => {
  it('prints the table rows and confirms that a valid signDigest signature verifies', async () => {
    const inputs = await writeInputs(0);
    const output = run(inputs.results, inputs.vectors);
    expect(output.status).toBe(0);
    expect(output.stdout).toContain('signDigest: admitido y la firma VERIFICA');
    expect(output.stdout).toContain(
      '| Test Phone | Android 15 (API 35) | TEE | TEE | 120 | 11 / 20 | created |',
    );
    expect(output.stdout).toContain(
      '| Test Phone | 120 min: 450 ms (pass) | sí | cifra (SQLCipher 4.6.1 community) |',
    );
  });

  it('fails when the phone claimed signDigest works but the signature does not verify', async () => {
    const inputs = await writeInputs(1);
    const output = run(inputs.results, inputs.vectors);
    expect(output.status).toBe(1);
    expect(output.stdout).toContain('NO verifica');
  });

  it('reports a missing vectors file without failing and rejects a file that is not a results file', async () => {
    const inputs = await writeInputs(0);
    expect(run(inputs.results).stdout).toContain('falta el archivo de vectores');
    const bad = run(inputs.vectors);
    expect(bad.status).toBe(1);
    expect(bad.stderr).toContain('no es un archivo de resultados');
    expect(run().status).toBe(1);
  });
});
