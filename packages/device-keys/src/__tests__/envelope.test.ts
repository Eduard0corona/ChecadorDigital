import { verify, createPublicKey } from 'node:crypto';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { generateKey, getPublicKeyJwk } from '../api';
import { decodeBase64Url, encodeBase64Url } from '../base64url';
import { parseDerEcdsaSignature } from '../der';
import { signEnvelope } from '../envelope';
import { DeviceKeysError } from '../errors';
import { JcsError } from '../jcs';
import { setNativeModuleForTesting } from '../native';
import { createFakeNative, type FakeNative } from './fake-native';

const ALIAS = 'primary';

/** Fictitious envelope of 05 §6.2 (no personal data). Its JCS and SHA-256 were computed with Python. */
const ENVELOPE = {
  v: 1,
  clientPunchId: '0193f2a9-7c1e-7b3a-8f55-3d2b1c0a9e11',
  employeeId: '00000000-0000-4000-8000-000000000001',
  deviceId: '00000000-0000-4000-8000-0000000000d1',
  deviceSeq: 311,
  type: 'ClockIn',
  time: {
    deviceWallClock: '2027-01-15T09:02:30.000-06:00',
    monotonicNs: '812345678901234',
    bootId: '57',
    lastSync: {
      serverInstant: '2027-01-15T13:00:04.210Z',
      monotonicNs: '805145600000000',
      bootId: '57',
      timeToken: 'q0Zr',
    },
  },
  captureTz: 'America/Mexico_City',
  evidence: {
    location: {
      lat: '19.432608',
      lon: '-99.133209',
      accuracyM: 12,
      fixAt: '2027-01-15T15:02:25.000Z',
      mocked: false,
      approximate: false,
    },
    qr: 'JQR1.K7Q3.56912340.AB3D',
    selfieSha256: '0f'.repeat(32),
  },
  comment: null,
  appVersion: '1.6.0',
};

const ENVELOPE_JCS =
  '{"appVersion":"1.6.0","captureTz":"America/Mexico_City","clientPunchId":"0193f2a9-7c1e-7b3a-8f55-3d2b1c0a9e11","comment":null,"deviceId":"00000000-0000-4000-8000-0000000000d1","deviceSeq":311,"employeeId":"00000000-0000-4000-8000-000000000001","evidence":{"location":{"accuracyM":12,"approximate":false,"fixAt":"2027-01-15T15:02:25.000Z","lat":"19.432608","lon":"-99.133209","mocked":false},"qr":"JQR1.K7Q3.56912340.AB3D","selfieSha256":"0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f"},"time":{"bootId":"57","deviceWallClock":"2027-01-15T09:02:30.000-06:00","lastSync":{"bootId":"57","monotonicNs":"805145600000000","serverInstant":"2027-01-15T13:00:04.210Z","timeToken":"q0Zr"},"monotonicNs":"812345678901234"},"type":"ClockIn","v":1}';
const ENVELOPE_SHA256 = 'acc6588d3162dae167616355bca28c882507def86633c1d66e3c103d7d2071cf';

/** Order n of the P-256 group (SEC 2). */
const P256_ORDER = 0xffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551n;

function toBigInt(bytes: Uint8Array): bigint {
  let value = 0n;
  for (const byte of bytes) value = (value << 8n) | BigInt(byte);
  return value;
}

/**
 * DER INTEGER of a positive value: minimal big-endian bytes plus a 0x00 sign byte when the high bit is set.
 * `extraLeadingZero` adds one more 0x00 that DER forbids (the same number, a non-minimal encoding).
 */
function derInteger(value: bigint, extraLeadingZero = false): number[] {
  const bytes: number[] = [];
  for (let rest = value; rest > 0n; rest >>= 8n) bytes.unshift(Number(rest & 0xffn));
  if ((bytes[0] ?? 0) >= 0x80) bytes.unshift(0);
  if (extraLeadingZero) bytes.unshift(0);
  return [0x02, bytes.length, ...bytes];
}

function derSignature(r: bigint, s: bigint, nonMinimalR = false): string {
  const body = [...derInteger(r, nonMinimalR), ...derInteger(s)];
  return encodeBase64Url(Uint8Array.from([0x30, body.length, ...body]));
}

function scalarsOf(signature: string): { r: bigint; s: bigint } {
  const { r, s } = parseDerEcdsaSignature(decodeBase64Url(signature));
  return { r: toBigInt(r), s: toBigInt(s) };
}

let fake: FakeNative;

beforeEach(async () => {
  fake = createFakeNative();
  setNativeModuleForTesting(fake.module);
  await generateKey(ALIAS);
  fake.calls.length = 0;
});

afterEach(() => {
  setNativeModuleForTesting(undefined);
});

function verifies(
  jcs: string,
  signature: string,
  publicKey = fake.publicKeyObject(ALIAS),
): boolean {
  return verify(
    'sha256',
    new TextEncoder().encode(jcs),
    { key: publicKey, dsaEncoding: 'der' },
    decodeBase64Url(signature),
  );
}

describe('signEnvelope', () => {
  it('signs UTF-8(JCS(envelope)) and returns { envelope, signature, jcs, envelopeSha256 }', async () => {
    const signed = await signEnvelope(ALIAS, ENVELOPE);
    expect(signed.jcs).toBe(ENVELOPE_JCS);
    expect(signed.envelopeSha256).toBe(ENVELOPE_SHA256);
    expect(signed.envelope).toEqual(ENVELOPE);
    expect(verifies(signed.jcs, signed.signature)).toBe(true);
  });

  it('hands the native signer the base64url of the UTF-8 bytes of the JCS (it hashes with SHA-256 itself)', async () => {
    await signEnvelope(ALIAS, ENVELOPE);
    expect(fake.calls).toHaveLength(1);
    const [alias, message] = fake.calls[0]?.args ?? [];
    expect(alias).toBe(ALIAS);
    expect(message).toBe(encodeBase64Url(new TextEncoder().encode(ENVELOPE_JCS)));
    expect(decodeBase64Url(message as string)).toEqual(new TextEncoder().encode(ENVELOPE_JCS));
  });

  it('produces a DER signature (not 64-byte P1363) in unpadded base64url', async () => {
    const { signature } = await signEnvelope(ALIAS, ENVELOPE);
    expect(signature).toMatch(/^[A-Za-z0-9_-]+$/);
    const bytes = decodeBase64Url(signature);
    expect(bytes[0]).toBe(0x30);
    expect(bytes.length).toBeGreaterThanOrEqual(8);
    expect(bytes.length).toBeLessThanOrEqual(72);
  });

  it('a signature does not verify for an altered envelope, nor with another key', async () => {
    const signed = await signEnvelope(ALIAS, ENVELOPE);
    const tampered = { ...ENVELOPE, deviceSeq: 312 };
    const tamperedJcs = (await signEnvelope(ALIAS, tampered)).jcs;
    expect(verifies(tamperedJcs, signed.signature)).toBe(false);

    const other = createFakeNative();
    await other.module.generateKey('other', { preferStrongBox: true, requireHardware: false });
    expect(verifies(signed.jcs, signed.signature, other.publicKeyObject('other'))).toBe(false);
  });

  it('the public key that generateKey returned verifies the signature (JWK to key, as the server will do)', async () => {
    const jwk = await getPublicKeyJwk(ALIAS);
    const signed = await signEnvelope(ALIAS, ENVELOPE);
    const key = createPublicKey({ key: { ...jwk }, format: 'jwk' });
    expect(verifies(signed.jcs, signed.signature, key)).toBe(true);
  });

  it('signs non-ASCII content as literal UTF-8, not as \\u escapes', async () => {
    const signed = await signEnvelope(ALIAS, { ...ENVELOPE, comment: 'Llegué tarde 😀' });
    expect(signed.jcs).toContain('"comment":"Llegué tarde 😀"');
    expect(signed.jcs).not.toContain('\\u');
    const bytes = decodeBase64Url(String(fake.calls[0]?.args[1]));
    expect(bytes).toEqual(new TextEncoder().encode(signed.jcs));
    expect(verifies(signed.jcs, signed.signature)).toBe(true);
  });

  it('returns a copy of exactly what was signed: later mutation of the original cannot change it', async () => {
    const original = structuredClone(ENVELOPE);
    const signed = await signEnvelope(ALIAS, original);
    original.deviceSeq = 999;
    expect(signed.envelope.deviceSeq).toBe(311);
    expect(signed.envelope).not.toBe(original);
  });

  it('does not depend on key insertion order', async () => {
    const reversed = Object.fromEntries(Object.entries(ENVELOPE).reverse()) as typeof ENVELOPE;
    const signed = await signEnvelope(ALIAS, reversed);
    expect(signed.jcs).toBe(ENVELOPE_JCS);
    expect(signed.envelopeSha256).toBe(ENVELOPE_SHA256);
  });

  it('rejects an envelope with a float BEFORE any native call', async () => {
    const withFloat = {
      ...ENVELOPE,
      evidence: { ...ENVELOPE.evidence, location: { accuracyM: 12.5 } },
    };
    await expect(signEnvelope(ALIAS, withFloat)).rejects.toBeInstanceOf(JcsError);
    expect(fake.calls).toHaveLength(0);
  });

  it('rejects numbers outside the safe range and non-JSON values before signing', async () => {
    await expect(signEnvelope(ALIAS, { ...ENVELOPE, deviceSeq: 2 ** 53 })).rejects.toBeInstanceOf(
      JcsError,
    );
    await expect(signEnvelope(ALIAS, { ...ENVELOPE, comment: undefined })).rejects.toBeInstanceOf(
      JcsError,
    );
    await expect(signEnvelope(ALIAS, { ...ENVELOPE, deviceSeq: 5n })).rejects.toBeInstanceOf(
      JcsError,
    );
    expect(fake.calls).toHaveLength(0);
  });

  it('rejects an unsafe alias before canonicalizing', async () => {
    await expect(signEnvelope('bad alias', ENVELOPE)).rejects.toMatchObject({
      code: 'E_INVALID_ARGUMENT',
    });
    expect(fake.calls).toHaveLength(0);
  });

  it('propagates native failures as DeviceKeysError', async () => {
    await expect(signEnvelope('missing', ENVELOPE)).rejects.toMatchObject({
      code: 'E_KEY_NOT_FOUND',
    });
  });

  it('accepts the high-s twin (r, n - s) of a genuine signature: it verifies and the envelopeSha256 is the same', async () => {
    // ADR-021 §1 (owner resolution of 12-dic-2026, point 2): high-s is accepted when the cryptographic check and the strict
    // DER are valid, because Android Keystore and the Secure Enclave do not normalize s. The punch identity comes from the
    // envelope (envelopeSha256), never from the signature bytes, so the twin cannot become a "different" punch.
    const genuine = await signEnvelope(ALIAS, ENVELOPE);
    const { r, s } = scalarsOf(genuine.signature);
    const twin = derSignature(r, P256_ORDER - s);
    const resent = await signEnvelope(ALIAS, ENVELOPE, { sign: () => Promise.resolve(twin) });

    expect(twin).not.toBe(genuine.signature);
    expect(s > P256_ORDER / 2n).not.toBe(P256_ORDER - s > P256_ORDER / 2n);
    expect(resent.signature).toBe(twin);
    expect(verifies(resent.jcs, twin)).toBe(true);
    expect(verifies(genuine.jcs, genuine.signature)).toBe(true);
    expect(resent.jcs).toBe(genuine.jcs);
    expect(resent.envelopeSha256).toBe(genuine.envelopeSha256);
  });

  it('two valid signatures of the same envelope (ECDSA is randomized) share one envelopeSha256', async () => {
    const first = await signEnvelope(ALIAS, ENVELOPE);
    const second = await signEnvelope(ALIAS, ENVELOPE);

    expect(second.signature).not.toBe(first.signature);
    expect(verifies(second.jcs, second.signature)).toBe(true);
    expect(first.envelopeSha256).toBe(ENVELOPE_SHA256);
    expect(second.envelopeSha256).toBe(ENVELOPE_SHA256);
  });

  it('refuses a non-canonical DER of a genuine signature (redundant leading zero in r), even though r and s are right', async () => {
    const genuine = await signEnvelope(ALIAS, ENVELOPE);
    const { r, s } = scalarsOf(genuine.signature);
    const nonMinimal = derSignature(r, s, true);

    expect(nonMinimal).not.toBe(genuine.signature);
    await expect(
      signEnvelope(ALIAS, ENVELOPE, { sign: () => Promise.resolve(nonMinimal) }),
    ).rejects.toMatchObject({ code: 'E_INVALID_NATIVE_RESPONSE' });
  });

  it('uses an injected signer and an injected SHA-256, and still refuses a P1363 signature', async () => {
    const der = encodeBase64Url(Uint8Array.from([0x30, 0x06, 0x02, 0x01, 0x01, 0x02, 0x01, 0x01]));
    const injectedSign = vi
      .fn<(alias: string, message: string) => Promise<string>>()
      .mockResolvedValue(der);
    const injectedSha = vi
      .fn<(bytes: Uint8Array) => Uint8Array>()
      .mockReturnValue(new Uint8Array(32).fill(0xab));
    const signed = await signEnvelope(ALIAS, { v: 1 }, { sign: injectedSign, sha256: injectedSha });
    expect(signed.signature).toBe(der);
    expect(signed.envelopeSha256).toBe('ab'.repeat(32));
    expect(injectedSign).toHaveBeenCalledWith(
      ALIAS,
      encodeBase64Url(new TextEncoder().encode('{"v":1}')),
    );
    expect(injectedSha).toHaveBeenCalledWith(new TextEncoder().encode('{"v":1}'));
    expect(fake.calls).toHaveLength(0);

    const p1363 = encodeBase64Url(new Uint8Array(64).fill(0x30));
    await expect(
      signEnvelope(ALIAS, { v: 1 }, { sign: () => Promise.resolve(p1363) }),
    ).rejects.toBeInstanceOf(DeviceKeysError);
  });

  it('refuses a SHA-256 implementation that does not return 32 bytes', async () => {
    await expect(
      signEnvelope(ALIAS, { v: 1 }, { sha256: () => new Uint8Array(31) }),
    ).rejects.toMatchObject({
      code: 'E_INVALID_NATIVE_RESPONSE',
    });
  });
});
