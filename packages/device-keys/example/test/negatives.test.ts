import { decodeBase64Url } from '@jornada/device-keys';
import { describe, expect, it } from 'vitest';

import { buildNegatives } from '../src/core/negatives';
import { createTestKey, signedVectors, verifyWith } from './support';

describe('buildNegatives', () => {
  it('every positive verifies and every negative does NOT verify with node:crypto', async () => {
    const key = createTestKey();
    const other = createTestKey();
    const positives = await signedVectors(key, 4);
    for (const vector of positives) {
      expect(verifyWith(key.jwk, vector.envelope, vector.signature)).toBe(true);
    }
    const negatives = buildNegatives(positives, other.jwk);
    expect(negatives.length).toBeGreaterThanOrEqual(5);
    for (const negative of negatives) {
      expect(negative.expect).toBe('invalid');
      expect(
        verifyWith(negative.publicKeyJwk ?? key.jwk, negative.envelope, negative.signature),
      ).toBe(false);
    }
  });

  it('uses kinds that the .NET tests classify, with unique ids', async () => {
    const key = createTestKey();
    const negatives = buildNegatives(await signedVectors(key, 2), createTestKey().jwk);
    expect(negatives.map((negative) => negative.kind)).toEqual([
      'envelope-byte-altered',
      'envelope-field-added',
      'envelope-field-removed',
      'envelope-timestamp-shifted',
      'signature-bit-flipped',
      'signature-swapped-from-other-envelope',
      'signature-other-key',
      'signature-p1363',
      'signature-der-trailing-bytes',
      'signature-truncated',
      'signature-empty',
      'signature-whitespace',
    ]);
    expect(new Set(negatives.map((negative) => negative.id)).size).toBe(negatives.length);
  });

  it('the signature negatives have the shape their kind promises', async () => {
    const key = createTestKey();
    const positives = await signedVectors(key, 2);
    const first = positives[0];
    expect(first).toBeDefined();
    const negatives = buildNegatives(positives, createTestKey().jwk);
    const byKind = new Map(negatives.map((negative) => [negative.kind, negative]));
    const original = decodeBase64Url(first?.signature ?? '');
    expect(decodeBase64Url(byKind.get('signature-p1363')?.signature ?? '')).toHaveLength(64);
    expect(
      decodeBase64Url(byKind.get('signature-der-trailing-bytes')?.signature ?? ''),
    ).toHaveLength(original.length + 1);
    expect(decodeBase64Url(byKind.get('signature-truncated')?.signature ?? '')).toHaveLength(
      original.length - 3,
    );
    expect(byKind.get('signature-empty')?.signature).toBe('');
    // One bit differs, and the lengths are equal: it is still well-formed DER.
    const flipped = decodeBase64Url(byKind.get('signature-bit-flipped')?.signature ?? '');
    expect(flipped).toHaveLength(original.length);
    const differing = flipped.filter((byte, index) => byte !== original[index]);
    expect(differing).toHaveLength(1);
    expect(byKind.get('signature-other-key')?.publicKeyJwk).toBeDefined();
  });

  it('needs two positives', () => {
    expect(() => buildNegatives([], createTestKey().jwk)).toThrow();
  });
});
