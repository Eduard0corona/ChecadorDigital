import { createHash, generateKeyPairSync } from 'node:crypto';

import { describe, expect, it } from 'vitest';

import {
  decodeStandardBase64,
  inspectLeafCertificate,
  uncompressedPublicPoint,
} from '../src/core/key-attestation';
import { seededRandom } from './support';

function p256() {
  const { publicKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' });
  const jwk = publicKey.export({ format: 'jwk' });
  if (jwk.x === undefined || jwk.y === undefined) {
    throw new Error('Node did not export the public key coordinates');
  }
  return {
    jwk: { kty: 'EC', crv: 'P-256', x: jwk.x, y: jwk.y } as const,
    // The SubjectPublicKeyInfo of a certificate is exactly this DER structure (ends with 0x04 || x || y).
    spki: new Uint8Array(publicKey.export({ format: 'der', type: 'spki' })),
  };
}

/** A stand-in for a leaf certificate: some bytes, the challenge, the SPKI and some more bytes (NOT a real X.509). */
function fakeLeaf(challenge: Uint8Array, spki: Uint8Array): string {
  const random = seededRandom(5);
  return Buffer.concat([random(40), challenge, random(17), spki, random(23)]).toString('base64');
}

describe('decodeStandardBase64', () => {
  it('decodes standard base64 with padding, + and /, the same as Node', () => {
    for (const length of [0, 1, 2, 3, 4, 31, 32, 33, 200]) {
      const bytes = seededRandom(length + 1)(length);
      const text = Buffer.from(bytes).toString('base64');
      expect(Buffer.from(decodeStandardBase64(text)).equals(Buffer.from(bytes))).toBe(true);
    }
    // 0xfb 0xff 0xbf encodes to "+/+/" in the standard alphabet.
    expect(Array.from(decodeStandardBase64('+/+/'))).toEqual([0xfb, 0xff, 0xbf]);
  });
});

describe('uncompressedPublicPoint', () => {
  it('is 0x04 || x || y (65 bytes) and is the tail of the SPKI that Node exports', () => {
    const { jwk, spki } = p256();
    const point = uncompressedPublicPoint(jwk);
    expect(point).toHaveLength(65);
    expect(point[0]).toBe(0x04);
    expect(Buffer.from(spki.subarray(spki.length - 65)).equals(Buffer.from(point))).toBe(true);
  });

  it('rejects a coordinate that is not exactly 32 bytes (a 31- or 33-byte JWK is a bug to report)', () => {
    const { jwk } = p256();
    const short = Buffer.from(jwk.x, 'base64url').subarray(1).toString('base64url');
    const long = Buffer.concat([Buffer.from([0]), Buffer.from(jwk.y, 'base64url')]).toString(
      'base64url',
    );
    expect(() => uncompressedPublicPoint({ ...jwk, x: short })).toThrow(RangeError);
    expect(() => uncompressedPublicPoint({ ...jwk, y: long })).toThrow(RangeError);
  });
});

describe('inspectLeafCertificate (byte search, NOT X.509 parsing)', () => {
  const challenge = seededRandom(9)(32);

  it('finds both the challenge and the public key of the JWK inside the leaf', () => {
    const { jwk, spki } = p256();
    expect(inspectLeafCertificate(fakeLeaf(challenge, spki), challenge, jwk)).toEqual({
      containsChallenge: true,
      containsPublicKey: true,
    });
  });

  it('does not find a challenge that is not there', () => {
    const { jwk, spki } = p256();
    const other = seededRandom(10)(32);
    expect(inspectLeafCertificate(fakeLeaf(challenge, spki), other, jwk)).toEqual({
      containsChallenge: false,
      containsPublicKey: true,
    });
  });

  it('does not find the public key of ANOTHER key (the leaf attests a different key than getPublicKeyJwk)', () => {
    const attested = p256();
    const reported = p256();
    expect(
      inspectLeafCertificate(fakeLeaf(challenge, attested.spki), challenge, reported.jwk),
    ).toEqual({ containsChallenge: true, containsPublicKey: false });
  });

  it('detects a single flipped bit in the point', () => {
    const { jwk, spki } = p256();
    const damaged = Uint8Array.from(spki);
    damaged[damaged.length - 1] = (damaged[damaged.length - 1] ?? 0) ^ 0x01;
    expect(
      inspectLeafCertificate(fakeLeaf(challenge, damaged), challenge, jwk).containsPublicKey,
    ).toBe(false);
  });

  it('is only a sanity check: it says nothing about a hash of the challenge or a different encoding', () => {
    const { jwk, spki } = p256();
    const hashed = new Uint8Array(createHash('sha256').update(challenge).digest());
    expect(inspectLeafCertificate(fakeLeaf(hashed, spki), challenge, jwk).containsChallenge).toBe(
      false,
    );
  });
});
