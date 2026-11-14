import { verify } from 'node:crypto';

import { afterEach, beforeEach, describe, expect, it } from 'vitest';

import {
  appAttestAttestKey,
  appAttestGenerateAssertion,
  appAttestGenerateKey,
  appAttestIsSupported,
  deleteKey,
  generateKey,
  getBootId,
  getClockSnapshot,
  getKeyAttestation,
  getKeyStorageLevel,
  getMonotonicNs,
  getPublicKeyJwk,
  hasKey,
  requestIntegrityToken,
  sign,
  signDigest,
} from '../api';
import { decodeBase64Url, encodeBase64Url } from '../base64url';
import { DeviceKeysError, type DeviceKeysErrorCode } from '../errors';
import { setNativeModuleForTesting } from '../native';
import type { JornadaDeviceKeysNativeModule } from '../types';
import { codedError, createFakeNative, type FakeNative } from './fake-native';

const ALIAS = 'primary';
const B64_32 = encodeBase64Url(new Uint8Array(32).fill(7));
const VALID_JWK = {
  kty: 'EC',
  crv: 'P-256',
  x: B64_32,
  y: encodeBase64Url(new Uint8Array(32).fill(9)),
};
/** A well-formed DER signature (r = 1, s = 1) for tests that only care about the shape. */
const DER_SIGNATURE = encodeBase64Url(
  Uint8Array.from([0x30, 0x06, 0x02, 0x01, 0x01, 0x02, 0x01, 0x01]),
);

function install(overrides: Partial<JornadaDeviceKeysNativeModule> = {}): FakeNative {
  const fake = createFakeNative(overrides);
  setNativeModuleForTesting(fake.module);
  return fake;
}

async function failureOf(promise: Promise<unknown>): Promise<DeviceKeysError> {
  try {
    await promise;
  } catch (error) {
    if (error instanceof DeviceKeysError) {
      return error;
    }
    throw error;
  }
  throw new Error('expected the call to reject with a DeviceKeysError');
}

async function expectRejection(
  promise: Promise<unknown>,
  code: DeviceKeysErrorCode,
): Promise<DeviceKeysError> {
  const failure = await failureOf(promise);
  expect(failure.code).toBe(code);
  return failure;
}

beforeEach(() => {
  install();
});

afterEach(() => {
  setNativeModuleForTesting(undefined);
});

describe('without the native module', () => {
  it('rejects (never throws synchronously) with E_NATIVE_MODULE_UNAVAILABLE', async () => {
    setNativeModuleForTesting(undefined);
    await expectRejection(generateKey(ALIAS), 'E_NATIVE_MODULE_UNAVAILABLE');
    await expectRejection(getMonotonicNs(), 'E_NATIVE_MODULE_UNAVAILABLE');
  });
});

describe('alias validation (every function that takes an alias)', () => {
  const bad = ['', ' ', '.hidden', '-x', 'a/b', 'a b', 'a'.repeat(65), 'ñ', 'a\u0000b', 'a:b'];
  const functions: readonly (readonly [string, (alias: string) => Promise<unknown>])[] = [
    ['generateKey', (alias) => generateKey(alias)],
    ['hasKey', hasKey],
    ['deleteKey', deleteKey],
    ['getPublicKeyJwk', getPublicKeyJwk],
    ['getKeyStorageLevel', getKeyStorageLevel],
    ['sign', (alias) => sign(alias, 'YWJj')],
    ['signDigest', (alias) => signDigest(alias, B64_32)],
    ['getKeyAttestation', getKeyAttestation],
  ];

  it.each(functions)(
    '%s rejects unsafe aliases with E_INVALID_ARGUMENT before calling native code',
    async (_name, call) => {
      const fake = install();
      for (const alias of bad) {
        await expectRejection(call(alias), 'E_INVALID_ARGUMENT');
      }
      expect(fake.calls).toHaveLength(0);
    },
  );

  it('accepts typical aliases', async () => {
    for (const alias of [
      'primary',
      'a',
      'device-key.1',
      'A_b-c.9',
      '0193f2a9-7c1e-7b3a-8f55-3d2b1c0a9e11',
      'a'.repeat(64),
    ]) {
      await expect(hasKey(alias)).resolves.toBe(false);
    }
  });

  it('rejects an alias that is not a string', async () => {
    await expectRejection(hasKey(undefined as unknown as string), 'E_INVALID_ARGUMENT');
    await expectRejection(hasKey(42 as unknown as string), 'E_INVALID_ARGUMENT');
  });
});

describe('generateKey', () => {
  it('sends explicit defaults (preferStrongBox true, requireHardware false) and returns the key', async () => {
    const fake = install();
    const result = await generateKey(ALIAS);
    expect(fake.calls[0]).toEqual({
      method: 'generateKey',
      args: [ALIAS, { preferStrongBox: true, requireHardware: false }],
    });
    expect(result.created).toBe(true);
    expect(result.keyStorageLevel).toBe('TEE');
    expect(result.publicKeyJwk.kty).toBe('EC');
    expect(result.publicKeyJwk.crv).toBe('P-256');
    expect(decodeBase64Url(result.publicKeyJwk.x)).toHaveLength(32);
    expect(decodeBase64Url(result.publicKeyJwk.y)).toHaveLength(32);
  });

  it('is idempotent: the second call returns the same key with created = false', async () => {
    install();
    const first = await generateKey(ALIAS);
    const second = await generateKey(ALIAS);
    expect(second.created).toBe(false);
    expect(second.publicKeyJwk).toEqual(first.publicKeyJwk);
  });

  it('passes the options through, including the attestation challenge', async () => {
    const fake = install();
    const challenge = encodeBase64Url(new Uint8Array(32).fill(1));
    await generateKey(ALIAS, {
      attestationChallenge: challenge,
      preferStrongBox: false,
      requireHardware: true,
    });
    expect(fake.calls[0]?.args[1]).toEqual({
      attestationChallenge: challenge,
      preferStrongBox: false,
      requireHardware: true,
    });
  });

  it('accepts a challenge of 1 and of 128 bytes', async () => {
    install();
    await expect(
      generateKey('k1', { attestationChallenge: encodeBase64Url(new Uint8Array(1)) }),
    ).resolves.toBeDefined();
    await expect(
      generateKey('k2', { attestationChallenge: encodeBase64Url(new Uint8Array(128)) }),
    ).resolves.toBeDefined();
  });

  it.each([
    ['options that are not an object', 'yes'],
    ['an options array', []],
    ['an unknown option (typo guard)', { requireHardWare: true }],
    ['a non-boolean preferStrongBox', { preferStrongBox: 'true' }],
    ['a non-boolean requireHardware', { requireHardware: 1 }],
    ['a challenge that is not base64url', { attestationChallenge: 'not base64url!' }],
    ['a padded challenge', { attestationChallenge: 'YQ==' }],
    ['an empty challenge', { attestationChallenge: '' }],
    ['a challenge of 129 bytes', { attestationChallenge: encodeBase64Url(new Uint8Array(129)) }],
    ['a non-string challenge', { attestationChallenge: 12 }],
  ])('rejects %s', async (_name, options) => {
    const fake = install();
    await expectRejection(generateKey(ALIAS, options as never), 'E_INVALID_ARGUMENT');
    expect(fake.calls).toHaveLength(0);
  });

  it('with requireHardware and only software available rejects with E_NO_SECURE_HARDWARE and creates no key', async () => {
    const fake = createFakeNative({}, { level: 'Software' });
    setNativeModuleForTesting(fake.module);
    await expectRejection(generateKey(ALIAS, { requireHardware: true }), 'E_NO_SECURE_HARDWARE');
    await expect(hasKey(ALIAS)).resolves.toBe(false);
  });

  it('without requireHardware a software-only device gets a Software key (the WeakKeyStorage path)', async () => {
    const fake = createFakeNative({}, { level: 'Software' });
    setNativeModuleForTesting(fake.module);
    const result = await generateKey(ALIAS);
    expect(result.keyStorageLevel).toBe('Software');
    await expect(getKeyStorageLevel(ALIAS)).resolves.toBe('Software');
  });

  it('maps E_KEY_GENERATION_FAILED and keeps the native message', async () => {
    install({
      generateKey: () => Promise.reject(codedError('E_KEY_GENERATION_FAILED', 'keystore busy')),
    });
    const failure = await expectRejection(generateKey(ALIAS), 'E_KEY_GENERATION_FAILED');
    expect(failure.message).toBe('keystore busy');
  });

  it('drops extra JWK members (alg, use, kid) that the native side might add', async () => {
    install({
      generateKey: () =>
        Promise.resolve({
          publicKeyJwk: { ...VALID_JWK, alg: 'ES256', use: 'sig', kid: 'k' } as never,
          keyStorageLevel: 'StrongBox',
          created: true,
        }),
    });
    const result = await generateKey(ALIAS);
    expect(result.publicKeyJwk).toEqual(VALID_JWK);
  });

  it.each([
    ['a JWK of another curve', { ...VALID_JWK, crv: 'P-384' }],
    ['a JWK of another key type', { ...VALID_JWK, kty: 'RSA' }],
    ['a coordinate with the wrong size', { ...VALID_JWK, x: encodeBase64Url(new Uint8Array(31)) }],
    ['a coordinate with padding', { ...VALID_JWK, y: `${B64_32}=` }],
    ['a missing coordinate', { kty: 'EC', crv: 'P-256', x: B64_32 }],
    ['a null JWK', null],
  ])('rejects a native result with %s as E_INVALID_NATIVE_RESPONSE', async (_name, jwk) => {
    install({
      generateKey: () =>
        Promise.resolve({ publicKeyJwk: jwk as never, keyStorageLevel: 'TEE', created: true }),
    });
    await expectRejection(generateKey(ALIAS), 'E_INVALID_NATIVE_RESPONSE');
  });

  it('rejects an unknown key storage level and a non-boolean "created"', async () => {
    install({
      generateKey: () =>
        Promise.resolve({
          publicKeyJwk: VALID_JWK as never,
          keyStorageLevel: 'Cloud' as never,
          created: true,
        }),
    });
    await expectRejection(generateKey(ALIAS), 'E_INVALID_NATIVE_RESPONSE');
    install({
      generateKey: () =>
        Promise.resolve({
          publicKeyJwk: VALID_JWK as never,
          keyStorageLevel: 'TEE',
          created: 'yes' as never,
        }),
    });
    await expectRejection(generateKey(ALIAS), 'E_INVALID_NATIVE_RESPONSE');
  });
});

describe('hasKey, deleteKey, getPublicKeyJwk, getKeyStorageLevel', () => {
  it('tracks the key lifecycle, and deleteKey is idempotent', async () => {
    await expect(hasKey(ALIAS)).resolves.toBe(false);
    await generateKey(ALIAS);
    await expect(hasKey(ALIAS)).resolves.toBe(true);
    await expect(deleteKey(ALIAS)).resolves.toBeUndefined();
    await expect(hasKey(ALIAS)).resolves.toBe(false);
    await expect(deleteKey(ALIAS)).resolves.toBeUndefined();
  });

  it('getPublicKeyJwk returns the key of generateKey, and E_KEY_NOT_FOUND for an unknown alias', async () => {
    const created = await generateKey(ALIAS);
    await expect(getPublicKeyJwk(ALIAS)).resolves.toEqual(created.publicKeyJwk);
    await expectRejection(getPublicKeyJwk('missing'), 'E_KEY_NOT_FOUND');
  });

  it('getKeyStorageLevel returns the level and rejects a value outside the contract', async () => {
    await generateKey(ALIAS);
    await expect(getKeyStorageLevel(ALIAS)).resolves.toBe('TEE');
    await expectRejection(getKeyStorageLevel('missing'), 'E_KEY_NOT_FOUND');
    install({ getKeyStorageLevel: () => Promise.resolve('tee' as never) });
    await expectRejection(getKeyStorageLevel(ALIAS), 'E_INVALID_NATIVE_RESPONSE');
  });

  it('hasKey rejects a native result that is not a boolean', async () => {
    install({ hasKey: () => Promise.resolve('true' as never) });
    await expectRejection(hasKey(ALIAS), 'E_INVALID_NATIVE_RESPONSE');
  });

  it('surfaces E_KEYSTORE_FAILURE (the platform key store failed) from every key-store query', async () => {
    const failing = (): Promise<never> =>
      Promise.reject(codedError('E_KEYSTORE_FAILURE', 'key store unavailable'));
    install({
      hasKey: failing,
      deleteKey: failing,
      getPublicKeyJwk: failing,
      getKeyStorageLevel: failing,
    });
    await expectRejection(hasKey(ALIAS), 'E_KEYSTORE_FAILURE');
    await expectRejection(deleteKey(ALIAS), 'E_KEYSTORE_FAILURE');
    await expectRejection(getPublicKeyJwk(ALIAS), 'E_KEYSTORE_FAILURE');
    const failure = await expectRejection(getKeyStorageLevel(ALIAS), 'E_KEYSTORE_FAILURE');
    expect(failure.message).toBe('key store unavailable');
  });
});

describe('sign', () => {
  const message = encodeBase64Url(new TextEncoder().encode('{"v":1}'));

  it('passes the base64url message unchanged and returns a DER signature that verifies', async () => {
    const fake = install();
    await generateKey(ALIAS);
    const signature = await sign(ALIAS, message);
    expect(fake.calls.at(-1)).toEqual({ method: 'sign', args: [ALIAS, message] });
    expect(
      verify(
        'sha256',
        decodeBase64Url(message),
        { key: fake.publicKeyObject(ALIAS), dsaEncoding: 'der' },
        decodeBase64Url(signature),
      ),
    ).toBe(true);
  });

  it('maps E_KEY_NOT_FOUND and E_SIGN_FAILED', async () => {
    await expectRejection(sign('missing', message), 'E_KEY_NOT_FOUND');
    install({ sign: () => Promise.reject(codedError('E_SIGN_FAILED')) });
    await expectRejection(sign(ALIAS, message), 'E_SIGN_FAILED');
  });

  it.each([
    ['an empty message', ''],
    ['a padded message', 'YQ=='],
    ['a message in the standard alphabet', 'a+b/'],
    ['a message that is not base64url', 'hello world'],
    ['a message of 1 MiB + 1 byte', encodeBase64Url(new Uint8Array(1_048_577))],
  ])('rejects %s with E_INVALID_ARGUMENT, without echoing it', async (_name, bad) => {
    const fake = install();
    const failure = await expectRejection(sign(ALIAS, bad), 'E_INVALID_ARGUMENT');
    if (bad.length > 0 && bad.length < 50) {
      expect(failure.message).not.toContain(bad);
    }
    expect(fake.calls).toHaveLength(0);
  });

  it('accepts a message of exactly 1 MiB', async () => {
    install({ sign: () => Promise.resolve(DER_SIGNATURE) });
    await expect(sign(ALIAS, encodeBase64Url(new Uint8Array(1_048_576)))).resolves.toBe(
      DER_SIGNATURE,
    );
  });

  it('refuses a native module that answers with a raw 64-byte P1363 signature', async () => {
    install({ sign: () => Promise.resolve(encodeBase64Url(new Uint8Array(64).fill(0x30))) });
    const failure = await expectRejection(sign(ALIAS, message), 'E_INVALID_NATIVE_RESPONSE');
    expect(failure.message).toContain('DER');
  });

  it.each([
    ['padded base64', `${DER_SIGNATURE}=`],
    ['a non-string', 12],
    ['an empty string', ''],
    ['truncated DER', DER_SIGNATURE.slice(0, 6)],
  ])('refuses a native signature that is %s', async (_name, answer) => {
    install({ sign: () => Promise.resolve(answer as never) });
    await expectRejection(sign(ALIAS, message), 'E_INVALID_NATIVE_RESPONSE');
  });
});

describe('signDigest (EXPERIMENTAL)', () => {
  it('requires exactly 32 bytes', async () => {
    const fake = install();
    await expectRejection(
      signDigest(ALIAS, encodeBase64Url(new Uint8Array(31))),
      'E_INVALID_ARGUMENT',
    );
    await expectRejection(
      signDigest(ALIAS, encodeBase64Url(new Uint8Array(33))),
      'E_INVALID_ARGUMENT',
    );
    await expectRejection(signDigest(ALIAS, ''), 'E_INVALID_ARGUMENT');
    expect(fake.calls).toHaveLength(0);
  });

  it('forwards a 32-byte digest and returns the DER signature', async () => {
    const fake = install({ signDigest: () => Promise.resolve(DER_SIGNATURE) });
    await expect(signDigest(ALIAS, B64_32)).resolves.toBe(DER_SIGNATURE);
    expect(fake.calls[0]).toEqual({ method: 'signDigest', args: [ALIAS, B64_32] });
  });

  it('surfaces E_UNSUPPORTED when the hardware cannot sign a prehashed digest', async () => {
    await expectRejection(signDigest(ALIAS, B64_32), 'E_UNSUPPORTED');
  });
});

describe('getKeyAttestation (Android only)', () => {
  const chain = ['MIIB', 'MIIC', 'MIIDAA=='];

  it('returns the chain, leaf first, as standard base64 DER', async () => {
    install({
      getKeyAttestation: () =>
        Promise.resolve({ format: 'android-key-attestation', certificateChain: chain }),
    });
    await expect(getKeyAttestation(ALIAS)).resolves.toEqual({
      format: 'android-key-attestation',
      certificateChain: chain,
    });
  });

  it('maps E_ATTESTATION_FAILED (key created without a challenge) and E_UNSUPPORTED_PLATFORM (iOS)', async () => {
    install({ getKeyAttestation: () => Promise.reject(codedError('E_ATTESTATION_FAILED')) });
    await expectRejection(getKeyAttestation(ALIAS), 'E_ATTESTATION_FAILED');
    install();
    await expectRejection(getKeyAttestation(ALIAS), 'E_UNSUPPORTED_PLATFORM');
  });

  it.each([
    ['another format', { format: 'x509', certificateChain: chain }],
    ['an empty chain', { format: 'android-key-attestation', certificateChain: [] }],
    [
      'a chain with a non-string',
      { format: 'android-key-attestation', certificateChain: ['MIIB', 7] },
    ],
    ['an unpadded certificate', { format: 'android-key-attestation', certificateChain: ['MIIDA'] }],
    ['a base64url certificate', { format: 'android-key-attestation', certificateChain: ['MI-B'] }],
    ['no chain', { format: 'android-key-attestation' }],
  ])('rejects %s as E_INVALID_NATIVE_RESPONSE', async (_name, answer) => {
    install({ getKeyAttestation: () => Promise.resolve(answer as never) });
    await expectRejection(getKeyAttestation(ALIAS), 'E_INVALID_NATIVE_RESPONSE');
  });
});

describe('requestIntegrityToken (Android only)', () => {
  const options = { requestHash: 'bind-this-request', cloudProjectNumber: '123456789012' };

  it('forwards exactly requestHash and cloudProjectNumber and returns the token', async () => {
    const fake = install({
      requestIntegrityToken: () => Promise.resolve({ token: 'opaque.token' }),
    });
    await expect(requestIntegrityToken({ ...options, extra: 'ignored' } as never)).resolves.toEqual(
      {
        token: 'opaque.token',
      },
    );
    expect(fake.calls[0]).toEqual({ method: 'requestIntegrityToken', args: [options] });
  });

  it('accepts a requestHash of exactly 500 bytes and rejects 501 (bytes, not characters)', async () => {
    install({ requestIntegrityToken: () => Promise.resolve({ token: 't' }) });
    await expect(
      requestIntegrityToken({ ...options, requestHash: 'a'.repeat(500) }),
    ).resolves.toBeDefined();
    await expectRejection(
      requestIntegrityToken({ ...options, requestHash: 'a'.repeat(501) }),
      'E_INVALID_ARGUMENT',
    );
    // 250 two-byte characters are 500 bytes; 251 are 502.
    await expect(
      requestIntegrityToken({ ...options, requestHash: 'é'.repeat(250) }),
    ).resolves.toBeDefined();
    await expectRejection(
      requestIntegrityToken({ ...options, requestHash: 'é'.repeat(251) }),
      'E_INVALID_ARGUMENT',
    );
  });

  it.each([
    ['no options', undefined],
    ['an empty requestHash', { requestHash: '', cloudProjectNumber: '1' }],
    ['a requestHash with a lone surrogate', { requestHash: 'x\ud800', cloudProjectNumber: '1' }],
    ['a non-numeric project number', { requestHash: 'h', cloudProjectNumber: 'my-project' }],
    ['an empty project number', { requestHash: 'h', cloudProjectNumber: '' }],
    ['a numeric (not string) project number', { requestHash: 'h', cloudProjectNumber: 123 }],
    [
      'a project number above int64',
      { requestHash: 'h', cloudProjectNumber: '9223372036854775808' },
    ],
    ['a project number of 20 digits', { requestHash: 'h', cloudProjectNumber: '1'.repeat(20) }],
  ])('rejects %s', async (_name, bad) => {
    const fake = install();
    await expectRejection(requestIntegrityToken(bad as never), 'E_INVALID_ARGUMENT');
    expect(fake.calls).toHaveLength(0);
  });

  it('accepts the largest int64 project number', async () => {
    install({ requestIntegrityToken: () => Promise.resolve({ token: 't' }) });
    await expect(
      requestIntegrityToken({ ...options, cloudProjectNumber: '9223372036854775807' }),
    ).resolves.toBeDefined();
  });

  it('maps E_INTEGRITY_FAILED and rejects an empty token', async () => {
    install({ requestIntegrityToken: () => Promise.reject(codedError('E_INTEGRITY_FAILED')) });
    await expectRejection(requestIntegrityToken(options), 'E_INTEGRITY_FAILED');
    install({ requestIntegrityToken: () => Promise.resolve({ token: '' }) });
    await expectRejection(requestIntegrityToken(options), 'E_INVALID_NATIVE_RESPONSE');
  });

  it('rejects with E_UNSUPPORTED_PLATFORM on iOS', async () => {
    await expectRejection(requestIntegrityToken(options), 'E_UNSUPPORTED_PLATFORM');
  });
});

describe('App Attest (iOS only)', () => {
  it('appAttestIsSupported returns a boolean and rejects with E_UNSUPPORTED_PLATFORM on Android', async () => {
    install({ appAttestIsSupported: () => Promise.resolve(true) });
    await expect(appAttestIsSupported()).resolves.toBe(true);
    install();
    await expectRejection(appAttestIsSupported(), 'E_UNSUPPORTED_PLATFORM');
  });

  it('appAttestGenerateKey returns the key id', async () => {
    install({ appAttestGenerateKey: () => Promise.resolve({ keyId: 'abc123==' }) });
    await expect(appAttestGenerateKey()).resolves.toEqual({ keyId: 'abc123==' });
    install({ appAttestGenerateKey: () => Promise.resolve({ keyId: '' }) });
    await expectRejection(appAttestGenerateKey(), 'E_INVALID_NATIVE_RESPONSE');
  });

  it('appAttestAttestKey and appAttestGenerateAssertion take a key id and a 32-byte client data hash', async () => {
    const fake = install({
      appAttestAttestKey: () => Promise.resolve({ attestationObject: 'o2NmbXRv' }),
      appAttestGenerateAssertion: () => Promise.resolve({ assertion: 'omlzaWduYXR1cmU' }),
    });
    await expect(appAttestAttestKey('key-1', B64_32)).resolves.toEqual({
      attestationObject: 'o2NmbXRv',
    });
    await expect(appAttestGenerateAssertion('key-1', B64_32)).resolves.toEqual({
      assertion: 'omlzaWduYXR1cmU',
    });
    expect(fake.calls.map((call) => call.method)).toEqual([
      'appAttestAttestKey',
      'appAttestGenerateAssertion',
    ]);

    for (const call of [appAttestAttestKey, appAttestGenerateAssertion]) {
      await expectRejection(call('', B64_32), 'E_INVALID_ARGUMENT');
      await expectRejection(call('k'.repeat(257), B64_32), 'E_INVALID_ARGUMENT');
      await expectRejection(
        call('key-1', encodeBase64Url(new Uint8Array(31))),
        'E_INVALID_ARGUMENT',
      );
      await expectRejection(call('key-1', 'not base64url'), 'E_INVALID_ARGUMENT');
    }
    expect(fake.calls).toHaveLength(2);
  });

  it('rejects results that are not base64url', async () => {
    install({
      appAttestAttestKey: () => Promise.resolve({ attestationObject: 'not base64url!' }),
      appAttestGenerateAssertion: () => Promise.resolve({ assertion: '' }),
    });
    await expectRejection(appAttestAttestKey('key-1', B64_32), 'E_INVALID_NATIVE_RESPONSE');
    await expectRejection(appAttestGenerateAssertion('key-1', B64_32), 'E_INVALID_NATIVE_RESPONSE');
  });

  it('rejects with E_UNSUPPORTED_PLATFORM on Android', async () => {
    await expectRejection(appAttestGenerateKey(), 'E_UNSUPPORTED_PLATFORM');
    await expectRejection(appAttestAttestKey('key-1', B64_32), 'E_UNSUPPORTED_PLATFORM');
    await expectRejection(appAttestGenerateAssertion('key-1', B64_32), 'E_UNSUPPORTED_PLATFORM');
  });
});

describe('clock functions', () => {
  it('getMonotonicNs and getBootId return strings', async () => {
    await expect(getMonotonicNs()).resolves.toBe('812345678901234');
    await expect(getBootId()).resolves.toBe('57');
  });

  it.each([
    ['a number (precision would be lost above 2^53)', 812345678901234],
    ['a negative value', '-5'],
    ['a value with a leading zero', '007'],
    ['an empty string', ''],
  ])('getMonotonicNs rejects %s', async (_name, answer) => {
    install({ getMonotonicNs: () => Promise.resolve(answer as never) });
    await expectRejection(getMonotonicNs(), 'E_INVALID_NATIVE_RESPONSE');
  });

  it('getBootId rejects an empty or non-string value', async () => {
    install({ getBootId: () => Promise.resolve('' as never) });
    await expectRejection(getBootId(), 'E_INVALID_NATIVE_RESPONSE');
    install({ getBootId: () => Promise.resolve(57 as never) });
    await expectRejection(getBootId(), 'E_INVALID_NATIVE_RESPONSE');
  });

  it('getClockSnapshot returns the three readings and drops extra fields', async () => {
    install({
      getClockSnapshot: () =>
        Promise.resolve({
          monotonicNs: '1',
          bootId: '57',
          wallClockEpochMs: 1_800_000_000_000,
          extra: true,
        } as never),
    });
    await expect(getClockSnapshot()).resolves.toEqual({
      monotonicNs: '1',
      bootId: '57',
      wallClockEpochMs: 1_800_000_000_000,
    });
  });

  it.each([
    ['a numeric monotonic reading', { monotonicNs: 1, bootId: '57', wallClockEpochMs: 1 }],
    ['an empty boot id', { monotonicNs: '1', bootId: '', wallClockEpochMs: 1 }],
    ['a fractional wall clock', { monotonicNs: '1', bootId: '57', wallClockEpochMs: 1.5 }],
    ['a string wall clock', { monotonicNs: '1', bootId: '57', wallClockEpochMs: '1' }],
    ['null', null],
  ])('getClockSnapshot rejects %s', async (_name, answer) => {
    install({ getClockSnapshot: () => Promise.resolve(answer as never) });
    await expectRejection(getClockSnapshot(), 'E_INVALID_NATIVE_RESPONSE');
  });
});

describe('error handling shared by every function', () => {
  it('wraps an unrecognized native failure as E_UNKNOWN_NATIVE_ERROR without leaking its message', async () => {
    install({ hasKey: () => Promise.reject(new Error('stack with key=SECRET')) });
    const failure = await expectRejection(hasKey(ALIAS), 'E_UNKNOWN_NATIVE_ERROR');
    expect(failure.message).not.toContain('SECRET');
  });

  it('wraps a synchronous throw inside the native function too', async () => {
    install({
      hasKey: () => {
        throw codedError('E_KEY_NOT_FOUND');
      },
    });
    await expectRejection(hasKey(ALIAS), 'E_KEY_NOT_FOUND');
  });
});
