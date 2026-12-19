/**
 * `deriveAttestationBinding`: `requestHash` (Play Integrity) and `clientDataHash` (App Attest) come from the SAME
 * `envelopeSha256`, with ONE encoding (base64url without padding of the 32 bytes, 43 characters).
 *
 * The expected values are computed independently of the package: `node:crypto` hashes the UTF-8 bytes of the `jcs` text
 * of every positive vector of tests/vectors/envelope-v1 and encodes the digest with Node's own `base64url`.
 */
import { createHash } from 'node:crypto';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

import { afterEach, describe, expect, it } from 'vitest';

import { appAttestGenerateAssertion, generateKey, requestIntegrityToken } from '../api';
import { ENVELOPE_SHA256_HEX_LENGTH, deriveAttestationBinding } from '../attestation-binding';
import { decodeBase64Url, toHex } from '../base64url';
import { DeviceKeysError } from '../errors';
import { signEnvelope } from '../envelope';
import { setNativeModuleForTesting } from '../native';
import { utf8ByteLength } from '../utf8';
import { MAX_REQUEST_HASH_BYTES } from '../validation';
import { createFakeNative } from './fake-native';

const VECTORS_DIRECTORY = join(
  import.meta.dirname,
  '..',
  '..',
  '..',
  '..',
  'tests',
  'vectors',
  'envelope-v1',
);

interface VectorLine {
  id: string;
  jcs: string;
  jcsSha256: string;
}

function readPositiveVectors(fileName: string): VectorLine[] {
  const parsed = JSON.parse(readFileSync(join(VECTORS_DIRECTORY, fileName), 'utf8')) as {
    vectors: VectorLine[];
  };
  return parsed.vectors;
}

/** Independent derivation: SHA-256 of the UTF-8 bytes of the JCS text, base64url (no padding) by Node itself. */
function independentBinding(jcs: string): string {
  return createHash('sha256').update(Buffer.from(jcs, 'utf8')).digest('base64url');
}

const KNOWN_ABC_HEX = 'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad';
const KNOWN_ABC_BINDING = 'ungWv48Bz-pBQUDeXa4iI7ADYaOWF3qctBD_YfIAFa0';

describe('deriveAttestationBinding, golden vectors of tests/vectors/envelope-v1', () => {
  const fileNames = readdirSync(VECTORS_DIRECTORY)
    .filter((name) => name.endsWith('.json'))
    .sort();

  it('reads the synthetic golden file with its 100 positive vectors', () => {
    expect(fileNames).toContain('synthetic.json');
    expect(readPositiveVectors('synthetic.json')).toHaveLength(100);
  });

  describe.each(fileNames)('%s', (fileName) => {
    it('derives requestHash and clientDataHash from the digest of EVERY positive vector, identical to node:crypto', () => {
      const vectors = readPositiveVectors(fileName);
      expect(vectors.length).toBeGreaterThan(0);
      for (const vector of vectors) {
        const expected = independentBinding(vector.jcs);
        const binding = deriveAttestationBinding(vector.jcsSha256);
        expect(binding.requestHash, vector.id).toBe(expected);
        expect(binding.clientDataHash, vector.id).toBe(expected);
      }
    });
  });
});

describe('deriveAttestationBinding, known vector', () => {
  it('maps SHA-256("abc") to its base64url without padding', () => {
    // The input is the digest itself (as hexadecimal), exactly what `signEnvelope` returns as `envelopeSha256`.
    expect(createHash('sha256').update('abc').digest('hex')).toBe(KNOWN_ABC_HEX);
    expect(deriveAttestationBinding(KNOWN_ABC_HEX)).toEqual({
      requestHash: KNOWN_ABC_BINDING,
      clientDataHash: KNOWN_ABC_BINDING,
    });
  });

  it('is the all-zero and all-ones edge: 32 bytes either way, no padding', () => {
    expect(deriveAttestationBinding('00'.repeat(32)).requestHash).toBe('A'.repeat(43));
    // 32 bytes = 256 bits = 42 full characters plus 4 bits: the last character is "8" (0b111100), never padding.
    expect(deriveAttestationBinding('ff'.repeat(32)).requestHash).toBe(`${'_'.repeat(42)}8`);
  });
});

describe('deriveAttestationBinding, shape of the output', () => {
  const binding = deriveAttestationBinding(KNOWN_ABC_HEX);

  it('uses one encoding for both values: 43 ASCII base64url characters, no padding, no hexadecimal', () => {
    expect(binding.requestHash).toBe(binding.clientDataHash);
    expect(binding.requestHash).toMatch(/^[A-Za-z0-9_-]{43}$/);
    expect(binding.requestHash).not.toBe(KNOWN_ABC_HEX);
    expect(binding.requestHash).not.toContain('=');
  });

  it('decodes back to exactly the 32 bytes of the digest', () => {
    const bytes = decodeBase64Url(binding.requestHash);
    expect(bytes).toHaveLength(ENVELOPE_SHA256_HEX_LENGTH / 2);
    expect(toHex(bytes)).toBe(KNOWN_ABC_HEX);
  });

  it('fits the 500-byte limit of the Play Integrity requestHash', () => {
    expect(utf8ByteLength(binding.requestHash)).toBe(43);
    expect(utf8ByteLength(binding.requestHash)).toBeLessThanOrEqual(MAX_REQUEST_HASH_BYTES);
  });
});

describe('deriveAttestationBinding, invalid input', () => {
  it.each([
    ['uppercase hexadecimal', KNOWN_ABC_HEX.toUpperCase()],
    ['mixed case', `${KNOWN_ABC_HEX.slice(0, 63)}F`],
    ['63 characters', KNOWN_ABC_HEX.slice(0, 63)],
    ['65 characters', `${KNOWN_ABC_HEX}0`],
    ['128 characters', KNOWN_ABC_HEX.repeat(2)],
    ['non-hexadecimal characters', `${KNOWN_ABC_HEX.slice(0, 62)}zz`],
    ['a "0x" prefix', `0x${KNOWN_ABC_HEX.slice(0, 62)}`],
    ['surrounding whitespace', ` ${KNOWN_ABC_HEX.slice(0, 63)}`],
    ['a trailing newline', `${KNOWN_ABC_HEX}\n`],
    ['base64url instead of hexadecimal', KNOWN_ABC_BINDING],
    ['the empty string', ''],
  ])(
    'rejects %s with E_INVALID_ARGUMENT and a message that does not repeat the input',
    (_n, text) => {
      let caught: unknown;
      try {
        deriveAttestationBinding(text);
      } catch (error) {
        caught = error;
      }
      expect(caught).toBeInstanceOf(DeviceKeysError);
      const failure = caught as DeviceKeysError;
      expect(failure.code).toBe('E_INVALID_ARGUMENT');
      expect(failure.message).toContain('64 lowercase hexadecimal');
      if (text.length > 0) {
        expect(failure.message).not.toContain(text.trim());
      }
    },
  );

  it.each([
    ['undefined', undefined],
    ['null', null],
    ['a number', 12345],
    ['a byte array', new Uint8Array(32)],
  ])('rejects %s', (_n, value) => {
    expect(() => deriveAttestationBinding(value as never)).toThrow(DeviceKeysError);
  });
});

describe('deriveAttestationBinding, from a signed envelope to the native calls', () => {
  afterEach(() => {
    setNativeModuleForTesting(undefined);
  });

  it('what signEnvelope returns feeds the binding, and the platform wrappers accept the result', async () => {
    const calls: { method: string; args: readonly unknown[] }[] = [];
    const fake = createFakeNative({
      requestIntegrityToken: (options) => {
        calls.push({ method: 'requestIntegrityToken', args: [options] });
        return Promise.resolve({ token: 'opaque' });
      },
      appAttestGenerateAssertion: (keyId, hash) => {
        calls.push({ method: 'appAttestGenerateAssertion', args: [keyId, hash] });
        return Promise.resolve({ assertion: 'AAAA' });
      },
    });
    setNativeModuleForTesting(fake.module);
    await generateKey('primary');

    const signed = await signEnvelope('primary', { v: 1, comment: null });
    expect(signed.envelopeSha256).toBe(createHash('sha256').update(signed.jcs).digest('hex'));

    const binding = deriveAttestationBinding(signed.envelopeSha256);
    expect(binding.requestHash).toBe(independentBinding(signed.jcs));

    await requestIntegrityToken({
      requestHash: binding.requestHash,
      cloudProjectNumber: '123456789012',
    });
    await appAttestGenerateAssertion('keyid', binding.clientDataHash);
    expect(calls).toEqual([
      {
        method: 'requestIntegrityToken',
        args: [{ requestHash: binding.requestHash, cloudProjectNumber: '123456789012' }],
      },
      { method: 'appAttestGenerateAssertion', args: ['keyid', binding.clientDataHash] },
    ]);
  });
});
