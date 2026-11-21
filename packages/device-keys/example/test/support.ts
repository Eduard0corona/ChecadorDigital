import {
  createPublicKey,
  generateKeyPairSync,
  sign as nodeSign,
  verify as nodeVerify,
} from 'node:crypto';
import type { KeyObject } from 'node:crypto';

import { canonicalizeJcsToUtf8, decodeBase64Url, encodeBase64Url } from '@jornada/device-keys';
import type { ClockSnapshot, EcP256PublicJwk } from '@jornada/device-keys';

import { buildFictitiousEnvelope } from '../src/core/envelope';
import type { PunchEnvelope } from '../src/core/envelope';
import type { RandomBytes } from '../src/core/random';
import type { PositiveVector } from '../src/core/vector-file';
import { signEnvelope } from '@jornada/device-keys';

/** Deterministic xorshift32 byte source: the tests must not depend on real randomness. */
export function seededRandom(seed: number): RandomBytes {
  let state = seed >>> 0 || 1;
  return (count) => {
    const out = new Uint8Array(count);
    for (let index = 0; index < count; index += 1) {
      state ^= state << 13;
      state >>>= 0;
      state ^= state >>> 17;
      state ^= state << 5;
      state >>>= 0;
      out[index] = state & 0xff;
    }
    return out;
  };
}

/** A P-256 key pair of node:crypto that plays the role of the phone's non-exportable key. */
export interface TestKey {
  privateKey: KeyObject;
  jwk: EcP256PublicJwk;
  /** What the native `sign` does: ES256 over the bytes of the base64url message, DER signature in base64url. */
  sign: (alias: string, messageBase64Url: string) => Promise<string>;
}

export function createTestKey(): TestKey {
  const { privateKey, publicKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' });
  const exported = publicKey.export({ format: 'jwk' });
  if (exported.x === undefined || exported.y === undefined) {
    throw new Error('Node did not export the public key coordinates');
  }
  return {
    privateKey,
    jwk: { kty: 'EC', crv: 'P-256', x: exported.x, y: exported.y },
    sign: (_alias, messageBase64Url) =>
      Promise.resolve(
        encodeBase64Url(
          new Uint8Array(
            nodeSign('sha256', decodeBase64Url(messageBase64Url), {
              key: privateKey,
              dsaEncoding: 'der',
            }),
          ),
        ),
      ),
  };
}

/** Verifies a vector the way vectors.test.ts does: node:crypto, SHA-256, the JWK, DER. */
export function verifyWith(jwk: EcP256PublicJwk, envelope: unknown, signature: string): boolean {
  const key = createPublicKey({ key: { ...jwk }, format: 'jwk' });
  let der: Uint8Array;
  try {
    der = decodeBase64Url(signature);
  } catch {
    return false;
  }
  try {
    return nodeVerify('sha256', canonicalizeJcsToUtf8(envelope), { key, dsaEncoding: 'der' }, der);
  } catch {
    return false;
  }
}

export function fakeClock(index: number, bootId = '57'): ClockSnapshot {
  return {
    // About 9.4 days of uptime, advancing 1.5 s per reading, as a string above 2^53 would be: the real counter is a string.
    monotonicNs: (813_045_750_901_234n + BigInt(index) * 1_500_000_000n).toString(),
    bootId,
    wallClockEpochMs: Date.UTC(2027, 0, 15, 14, 11, 23, 72) + index * 1_500,
  };
}

export const EMPLOYEE_ID = '0193f1c0-7a10-7c3e-8b21-5d4e9a6f1b02';
export const DEVICE_ID = '0193f1c0-7a11-7d4f-9c32-6e5fab7f2c13';

export function envelopeAt(
  index: number,
  random: RandomBytes,
  clock = fakeClock(index),
): PunchEnvelope {
  return buildFictitiousEnvelope({
    index,
    deviceSeq: 1 + index,
    clock,
    employeeId: EMPLOYEE_ID,
    deviceId: DEVICE_ID,
    appVersion: '0.0.1',
    random,
  });
}

/** `count` positive vectors signed with `key`, produced by the same `signEnvelope` the harness uses. */
export async function signedVectors(
  key: TestKey,
  count: number,
  seed = 7,
): Promise<PositiveVector[]> {
  const random = seededRandom(seed);
  const vectors: PositiveVector[] = [];
  for (let index = 0; index < count; index += 1) {
    const envelope = envelopeAt(index, random);
    const signed = await signEnvelope('test', envelope, { sign: key.sign });
    vectors.push({
      id: `v${String(index + 1).padStart(3, '0')}-${envelope.type.toLowerCase()}`,
      envelope: signed.envelope,
      jcs: signed.jcs,
      jcsSha256: signed.envelopeSha256,
      signature: signed.signature,
    });
  }
  return vectors;
}
