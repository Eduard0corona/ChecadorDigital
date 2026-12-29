/**
 * Interoperability test TypeScript <-> .NET <-> Python over the SAME bytes (BLK-F0-002, 07-api.md §4.3).
 *
 * It reads every `tests/vectors/envelope-v1/*.json` (the golden file signed by an ephemeral .NET key and, when they
 * exist, the files exported from real phones by the harness in `example/`) and checks, with `node:crypto` and the
 * production canonicalizer of this package:
 *
 * 1. `canonicalizeJcs(envelope) === jcs` and `SHA-256(UTF-8(jcs)) === jcsSha256`;
 * 2. the DER signature of every positive vector VERIFIES (ECDSA P-256, SHA-256, the file's public JWK);
 * 3. every negative vector does NOT verify (altered envelope, damaged signature, other key, malformed key, an
 *    envelope outside the restricted JCS domain).
 *
 * `.NET` does the same in `tests/Jornada.DeviceKeys.Interop.Tests`, and `check_jcs_with_python.py` repeats step 1 with
 * Python's standard library: three independent implementations over the same files.
 */
import { createHash, createPublicKey, verify } from 'node:crypto';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

import { describe, expect, it } from 'vitest';

import { decodeBase64Url } from '../base64url';
import { canonicalizeJcsToUtf8 } from '../jcs';

/** Minimum number of valid signatures per real device (BLK-F0-002: ".NET verifies the 100 signatures"). */
const MINIMUM_DEVICE_VECTORS = 100;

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

interface PublicJwk {
  kty: string;
  crv: string;
  x: string;
  y: string;
}

interface PositiveVector {
  id: string;
  envelope: unknown;
  jcs: string;
  jcsSha256: string;
  signature: string;
}

interface NegativeVector {
  id: string;
  kind: string;
  envelope: unknown;
  signature: string;
  publicKeyJwk?: PublicJwk;
  expect: string;
}

interface VectorFile {
  format: string;
  source: string;
  generator: string;
  device: { platform: string; model: string; keyStorageLevel: string };
  publicKeyJwk: PublicJwk;
  signatureFormat: string;
  vectors: PositiveVector[];
  negative: NegativeVector[];
}

interface LoadedFile {
  name: string;
  file: VectorFile;
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** Loads and structurally checks a vector file; the message lists what is wrong so a bad export is easy to fix. */
function loadVectorFile(name: string): LoadedFile {
  const parsed: unknown = JSON.parse(readFileSync(join(VECTORS_DIRECTORY, name), 'utf8'));
  if (!isRecord(parsed)) {
    throw new TypeError(`${name}: the root must be a JSON object`);
  }
  const problems: string[] = [];
  const text = (record: Record<string, unknown>, key: string): string => {
    const value = record[key];
    if (typeof value !== 'string') {
      problems.push(`${key} must be a string`);
      return '';
    }
    return value;
  };
  const device = isRecord(parsed.device) ? parsed.device : {};
  const jwk = isRecord(parsed.publicKeyJwk) ? parsed.publicKeyJwk : {};
  const vectors = Array.isArray(parsed.vectors) ? (parsed.vectors as unknown[]) : [];
  const negatives = Array.isArray(parsed.negative) ? (parsed.negative as unknown[]) : [];
  if (!Array.isArray(parsed.vectors)) problems.push('vectors must be an array');
  if (!Array.isArray(parsed.negative)) problems.push('negative must be an array');

  const file: VectorFile = {
    format: text(parsed, 'format'),
    source: text(parsed, 'source'),
    generator: text(parsed, 'generator'),
    device: {
      platform: text(device, 'platform'),
      model: text(device, 'model'),
      keyStorageLevel: text(device, 'keyStorageLevel'),
    },
    publicKeyJwk: {
      kty: text(jwk, 'kty'),
      crv: text(jwk, 'crv'),
      x: text(jwk, 'x'),
      y: text(jwk, 'y'),
    },
    signatureFormat: text(parsed, 'signatureFormat'),
    vectors: vectors.map((item, index) => {
      const record = isRecord(item) ? item : {};
      if (!isRecord(item)) problems.push(`vectors[${String(index)}] must be an object`);
      return {
        id: text(record, 'id'),
        envelope: record.envelope,
        jcs: text(record, 'jcs'),
        jcsSha256: text(record, 'jcsSha256'),
        signature: text(record, 'signature'),
      };
    }),
    negative: negatives.map((item, index) => {
      const record = isRecord(item) ? item : {};
      if (!isRecord(item)) problems.push(`negative[${String(index)}] must be an object`);
      const override = record.publicKeyJwk;
      return {
        id: text(record, 'id'),
        kind: text(record, 'kind'),
        envelope: record.envelope,
        // An empty signature is a legitimate negative ("signature-empty"), so it is read without the string check.
        signature: typeof record.signature === 'string' ? record.signature : '',
        ...(isRecord(override)
          ? {
              publicKeyJwk: {
                kty: String(override.kty),
                crv: String(override.crv),
                x: String(override.x),
                y: String(override.y),
              },
            }
          : {}),
        expect: text(record, 'expect'),
      };
    }),
  };
  if (problems.length > 0) {
    throw new TypeError(`${name} does not follow the vector schema: ${problems.join('; ')}`);
  }
  return { name, file };
}

/** True only if `signature` (DER, base64url) is a valid ES256 signature of JCS(envelope) under `jwk`. Never throws. */
function verifiesEnvelope(jwk: PublicJwk, envelope: unknown, signature: string): boolean {
  try {
    const message = canonicalizeJcsToUtf8(envelope);
    const der = decodeBase64Url(signature);
    const key = createPublicKey({ key: { ...jwk }, format: 'jwk' });
    return verify('sha256', message, { key, dsaEncoding: 'der' }, der);
  } catch {
    // Outside the JCS domain, malformed base64url or DER, a key that is not on the curve: nothing verifies.
    return false;
  }
}

const fileNames = readdirSync(VECTORS_DIRECTORY)
  .filter((name) => name.endsWith('.json'))
  .sort();
const loaded = fileNames.map((name) => loadVectorFile(name));
const deviceFiles = loaded.filter(({ file }) => file.source === 'device');

describe('golden vectors of tests/vectors/envelope-v1', () => {
  it('finds at least the synthetic golden file', () => {
    expect(fileNames).toContain('synthetic.json');
  });

  describe.each(loaded)('$name', ({ name, file }) => {
    it('declares the contract of the format: DER signatures, a public-only P-256 key, known source', () => {
      expect(file.format).toBe('jornada-envelope-signature-vectors/v1');
      expect(file.signatureFormat).toBe('DER');
      expect(['synthetic', 'device']).toContain(file.source);
      expect(Object.keys(file.publicKeyJwk).sort()).toEqual(['crv', 'kty', 'x', 'y']);
      expect(file.publicKeyJwk.kty).toBe('EC');
      expect(file.publicKeyJwk.crv).toBe('P-256');
      expect(decodeBase64Url(file.publicKeyJwk.x)).toHaveLength(32);
      expect(decodeBase64Url(file.publicKeyJwk.y)).toHaveLength(32);
      // A private key member must never be committed (the .NET suite checks it too).
      expect(readFileSync(join(VECTORS_DIRECTORY, name), 'utf8')).not.toMatch(/"d"\s*:|-----BEGIN/);
    });

    it('recomputes the JCS and its SHA-256 of every vector exactly as the file says', () => {
      expect(file.vectors.length).toBeGreaterThan(0);
      for (const vector of file.vectors) {
        const bytes = canonicalizeJcsToUtf8(vector.envelope);
        expect(new TextDecoder().decode(bytes), vector.id).toBe(vector.jcs);
        expect(createHash('sha256').update(bytes).digest('hex'), vector.id).toBe(vector.jcsSha256);
      }
    });

    it('verifies the DER signature of every positive vector with node:crypto', () => {
      for (const vector of file.vectors) {
        expect(
          verifiesEnvelope(file.publicKeyJwk, vector.envelope, vector.signature),
          vector.id,
        ).toBe(true);
      }
    });

    it('does NOT verify any negative vector', () => {
      for (const negative of file.negative) {
        expect(negative.expect, negative.id).toBe('invalid');
        const key = negative.publicKeyJwk ?? file.publicKeyJwk;
        expect(
          verifiesEnvelope(key, negative.envelope, negative.signature),
          `${negative.id} (${negative.kind})`,
        ).toBe(false);
      }
    });
  });

  // Mirrors the visible skip of the .NET suite: until a phone exports vectors, the 100-signature criterion is NOT met.
  it.skipIf(deviceFiles.length === 0)(
    'every real-device file carries at least 100 valid signatures that verify and at least 5 negatives',
    () => {
      for (const { name, file } of deviceFiles) {
        expect(file.vectors.length, name).toBeGreaterThanOrEqual(MINIMUM_DEVICE_VECTORS);
        expect(
          new Set(file.vectors.map((vector) => vector.signature)).size,
          `${name}: distinct signatures`,
        ).toBe(file.vectors.length);
        expect(
          new Set(file.vectors.map((vector) => vector.jcsSha256)).size,
          `${name}: distinct envelopes`,
        ).toBe(file.vectors.length);
        expect(file.negative.length, name).toBeGreaterThanOrEqual(5);
        expect(['android', 'ios']).toContain(file.device.platform);
        expect(name).toMatch(/^device-(android|ios)-[a-z0-9]+(?:-[a-z0-9]+)*-\d{8}\.json$/);
        expect(name.startsWith(`device-${file.device.platform}-`), name).toBe(true);
      }
    },
  );
});
