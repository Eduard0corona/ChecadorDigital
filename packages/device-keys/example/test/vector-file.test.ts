import { describe, expect, it } from 'vitest';

import { buildNegatives } from '../src/core/negatives';
import {
  VECTOR_FILE_FORMAT,
  buildVectorFile,
  checkVectorFile,
  deviceVectorFileName,
  serializeVectorFile,
  slugifyModel,
} from '../src/core/vector-file';
import type { VectorFile } from '../src/core/vector-file';
import { createTestKey, signedVectors, verifyWith } from './support';

async function sampleFile(
  overrides: Partial<Pick<VectorFile, 'device'>> = {},
): Promise<{ file: VectorFile; key: ReturnType<typeof createTestKey> }> {
  const key = createTestKey();
  const vectors = await signedVectors(key, 100);
  const file = buildVectorFile({
    generator: '@jornada/device-keys-example 0.0.1 (BLK-F0-002 harness)',
    createdAtEpochMs: Date.UTC(2026, 11, 1, 15, 30, 5, 123),
    device: {
      platform: 'android',
      model: 'Google Pixel 8',
      osVersion: 'Android 15 (API 35)',
      keyStorageLevel: 'StrongBox',
      appVersion: '0.0.1',
      ...overrides.device,
    },
    publicKeyJwk: key.jwk,
    vectors,
    negative: buildNegatives(vectors, createTestKey().jwk),
  });
  return { file, key };
}

describe('device vector file', () => {
  it('is the exact format of tests/vectors/envelope-v1 and passes the pre-flight check', async () => {
    const { file } = await sampleFile();
    expect(file.format).toBe(VECTOR_FILE_FORMAT);
    expect(file.source).toBe('device');
    expect(file.signatureFormat).toBe('DER');
    expect(file.createdAt).toBe('2026-12-01T15:30:05Z');
    expect(checkVectorFile(file, 'device-android-google-pixel-8-20261201.json')).toEqual([]);
  });

  it('serializes to JSON that parses back to the same object, with one vector per block', async () => {
    const { file } = await sampleFile();
    const text = serializeVectorFile(file);
    expect(JSON.parse(text)).toEqual(file);
    expect(text.endsWith('}\n')).toBe(true);
  });

  it('the exported signatures verify with node:crypto and the exported negatives do not', async () => {
    const { file, key } = await sampleFile();
    const parsed = JSON.parse(serializeVectorFile(file)) as VectorFile;
    for (const vector of parsed.vectors) {
      expect(verifyWith(parsed.publicKeyJwk, vector.envelope, vector.signature)).toBe(true);
    }
    for (const negative of parsed.negative) {
      expect(
        verifyWith(
          negative.publicKeyJwk ?? parsed.publicKeyJwk,
          negative.envelope,
          negative.signature,
        ),
      ).toBe(false);
    }
    expect(parsed.publicKeyJwk).toEqual(key.jwk);
  });

  it('only exports the public members of the key', async () => {
    const { file } = await sampleFile();
    const polluted = {
      ...file,
      publicKeyJwk: { ...file.publicKeyJwk, d: 'secret' },
    } as unknown as VectorFile;
    expect(
      checkVectorFile(polluted, 'device-android-google-pixel-8-20261201.json').join(' '),
    ).toContain('private key member');
    const rebuilt = buildVectorFile({
      ...file,
      createdAtEpochMs: 0,
      publicKeyJwk: { ...file.publicKeyJwk, d: 'secret' } as never,
    });
    expect(Object.keys(rebuilt.publicKeyJwk)).toEqual(['kty', 'crv', 'x', 'y']);
  });

  it('refuses an export that the .NET schema would refuse', async () => {
    const { file } = await sampleFile();
    const goodName = 'device-android-google-pixel-8-20261201.json';
    expect(checkVectorFile(file, 'device-ios-google-pixel-8-20261201.json').join(' ')).toContain(
      'platform in the file name',
    );
    expect(checkVectorFile(file, 'Pixel 8.json').join(' ')).toContain('does not match');
    expect(
      checkVectorFile({ ...file, vectors: file.vectors.slice(0, 99) }, goodName).join(' '),
    ).toContain('only 99 vectors');
    expect(
      checkVectorFile({ ...file, negative: file.negative.slice(0, 4) }, goodName).join(' '),
    ).toContain('negative');
    const secureEnclave = {
      ...file,
      device: { ...file.device, keyStorageLevel: 'SecureEnclave' as const },
    };
    expect(checkVectorFile(secureEnclave, goodName).join(' ')).toContain(
      'cannot report SecureEnclave',
    );
    const strongBoxIos = {
      ...file,
      device: { ...file.device, platform: 'ios' as const, keyStorageLevel: 'StrongBox' as const },
    };
    expect(checkVectorFile(strongBoxIos, 'device-ios-iphone-15-20261201.json').join(' ')).toContain(
      'cannot report StrongBox or TEE',
    );
    const emptyModel = { ...file, device: { ...file.device, model: ' ' } };
    expect(checkVectorFile(emptyModel, goodName).join(' ')).toContain('device.model is empty');
    const [firstVector] = file.vectors;
    if (firstVector === undefined) {
      throw new Error('The sample file has no vectors');
    }
    const duplicate = {
      ...file,
      vectors: [...file.vectors.slice(0, 99), { ...firstVector, signature: 'x' }],
    };
    expect(checkVectorFile(duplicate, goodName).join(' ')).toContain('duplicated id');
  });
});

describe('file names', () => {
  it('slugifies the model into the pattern the tests discover', () => {
    expect(slugifyModel('Google Pixel 8')).toBe('google-pixel-8');
    expect(slugifyModel('  iPhone 15 Pro (A3101)  ')).toBe('iphone-15-pro-a3101');
    expect(slugifyModel('---')).toBe('');
  });

  it('builds device-<platform>-<slug>-<yyyymmdd>.json from the UTC date', () => {
    expect(deviceVectorFileName('android', 'Xiaomi Redmi 12', Date.UTC(2026, 11, 3, 23, 59))).toBe(
      'device-android-xiaomi-redmi-12-20261203.json',
    );
    expect(deviceVectorFileName('ios', 'iPhone SE', Date.UTC(2026, 11, 4, 0, 0))).toBe(
      'device-ios-iphone-se-20261204.json',
    );
    expect(() => deviceVectorFileName('ios', '***', 0)).toThrow();
  });
});
