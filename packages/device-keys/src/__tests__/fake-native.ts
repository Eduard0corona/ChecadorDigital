/**
 * A fake `JornadaDeviceKeysNativeModule` backed by real P-256 keys from Node's crypto, so tests can verify the
 * signatures that the wrappers produce. It is NOT the device: it only proves the TypeScript layer sends the right
 * bytes in the right encoding and handles the answers and errors of the contract.
 */
import { generateKeyPairSync, createSign, type KeyObject } from 'node:crypto';

import { decodeBase64Url, encodeBase64Url } from '../base64url';
import type { EcP256PublicJwk, JornadaDeviceKeysNativeModule, KeyStorageLevel } from '../types';

export interface RecordedCall {
  readonly method: string;
  readonly args: readonly unknown[];
}

export interface FakeNative {
  readonly module: JornadaDeviceKeysNativeModule;
  readonly calls: RecordedCall[];
  publicKeyObject(alias: string): KeyObject;
}

/** What Expo gives JavaScript when a native `CodedException` rejects a call. */
export function codedError(code: string, message = `native failure ${code}`): Error {
  return Object.assign(new Error(message), { code });
}

interface StoredKey {
  readonly privateKey: KeyObject;
  readonly publicKey: KeyObject;
  readonly level: KeyStorageLevel;
}

/** Runs `action` and returns its result as a promise, turning a throw into a rejection (what Expo does). */
function settle<T>(action: () => T): Promise<T> {
  try {
    return Promise.resolve(action());
  } catch (error) {
    return Promise.reject(error instanceof Error ? error : new Error(String(error)));
  }
}

function toJwk(publicKey: KeyObject): EcP256PublicJwk {
  const jwk = publicKey.export({ format: 'jwk' });
  if (jwk.kty !== 'EC' || jwk.crv !== 'P-256' || jwk.x === undefined || jwk.y === undefined) {
    throw new Error('unexpected JWK from node:crypto');
  }
  return { kty: 'EC', crv: 'P-256', x: jwk.x, y: jwk.y };
}

export function createFakeNative(
  overrides: Partial<JornadaDeviceKeysNativeModule> = {},
  options: { level?: KeyStorageLevel } = {},
): FakeNative {
  const keys = new Map<string, StoredKey>();
  const calls: RecordedCall[] = [];
  const level = options.level ?? 'TEE';

  const need = (alias: string): StoredKey => {
    const stored = keys.get(alias);
    if (stored === undefined) {
      throw codedError('E_KEY_NOT_FOUND');
    }
    return stored;
  };

  const base: JornadaDeviceKeysNativeModule = {
    generateKey(alias, generateOptions) {
      calls.push({ method: 'generateKey', args: [alias, generateOptions] });
      const existing = keys.get(alias);
      if (existing !== undefined) {
        return Promise.resolve({
          publicKeyJwk: toJwk(existing.publicKey),
          keyStorageLevel: existing.level,
          created: false,
        });
      }
      if (generateOptions.requireHardware && level === 'Software') {
        return Promise.reject(codedError('E_NO_SECURE_HARDWARE'));
      }
      const pair = generateKeyPairSync('ec', { namedCurve: 'P-256' });
      keys.set(alias, { privateKey: pair.privateKey, publicKey: pair.publicKey, level });
      return Promise.resolve({
        publicKeyJwk: toJwk(pair.publicKey),
        keyStorageLevel: level,
        created: true,
      });
    },
    hasKey(alias) {
      calls.push({ method: 'hasKey', args: [alias] });
      return Promise.resolve(keys.has(alias));
    },
    deleteKey(alias) {
      calls.push({ method: 'deleteKey', args: [alias] });
      keys.delete(alias);
      return Promise.resolve();
    },
    getPublicKeyJwk(alias) {
      calls.push({ method: 'getPublicKeyJwk', args: [alias] });
      return settle(() => toJwk(need(alias).publicKey));
    },
    getKeyStorageLevel(alias) {
      calls.push({ method: 'getKeyStorageLevel', args: [alias] });
      return settle(() => need(alias).level);
    },
    sign(alias, messageBase64Url) {
      calls.push({ method: 'sign', args: [alias, messageBase64Url] });
      return settle(() => {
        const signer = createSign('SHA256');
        signer.update(decodeBase64Url(messageBase64Url));
        // `dsaEncoding: 'der'` is also Node's default for EC keys: the format Android Keystore and CryptoKit emit.
        const der = signer.sign({ key: need(alias).privateKey, dsaEncoding: 'der' });
        return encodeBase64Url(der);
      });
    },
    signDigest(alias, digestBase64Url) {
      calls.push({ method: 'signDigest', args: [alias, digestBase64Url] });
      return Promise.reject(codedError('E_UNSUPPORTED'));
    },
    getKeyAttestation(alias) {
      calls.push({ method: 'getKeyAttestation', args: [alias] });
      return Promise.reject(codedError('E_UNSUPPORTED_PLATFORM'));
    },
    requestIntegrityToken(integrityOptions) {
      calls.push({ method: 'requestIntegrityToken', args: [integrityOptions] });
      return Promise.reject(codedError('E_UNSUPPORTED_PLATFORM'));
    },
    appAttestIsSupported() {
      calls.push({ method: 'appAttestIsSupported', args: [] });
      return Promise.reject(codedError('E_UNSUPPORTED_PLATFORM'));
    },
    appAttestGenerateKey() {
      calls.push({ method: 'appAttestGenerateKey', args: [] });
      return Promise.reject(codedError('E_UNSUPPORTED_PLATFORM'));
    },
    appAttestAttestKey(keyId, hash) {
      calls.push({ method: 'appAttestAttestKey', args: [keyId, hash] });
      return Promise.reject(codedError('E_UNSUPPORTED_PLATFORM'));
    },
    appAttestGenerateAssertion(keyId, hash) {
      calls.push({ method: 'appAttestGenerateAssertion', args: [keyId, hash] });
      return Promise.reject(codedError('E_UNSUPPORTED_PLATFORM'));
    },
    getMonotonicNs() {
      calls.push({ method: 'getMonotonicNs', args: [] });
      return Promise.resolve('812345678901234');
    },
    getBootId() {
      calls.push({ method: 'getBootId', args: [] });
      return Promise.resolve('57');
    },
    getClockSnapshot() {
      calls.push({ method: 'getClockSnapshot', args: [] });
      return Promise.resolve({
        monotonicNs: '812345678901234',
        bootId: '57',
        wallClockEpochMs: 1_800_000_000_000,
      });
    },
  };

  // An override replaces the behavior but is still recorded, so tests can assert what the wrapper sent.
  const module: JornadaDeviceKeysNativeModule = { ...base };
  for (const name of Object.keys(overrides) as (keyof JornadaDeviceKeysNativeModule)[]) {
    const replacement = overrides[name] as ((...args: unknown[]) => Promise<unknown>) | undefined;
    if (replacement !== undefined) {
      (module as unknown as Record<string, unknown>)[name] = (
        ...args: unknown[]
      ): Promise<unknown> => {
        calls.push({ method: name, args });
        return replacement(...args);
      };
    }
  }

  return {
    module,
    calls,
    publicKeyObject: (alias) => need(alias).publicKey,
  };
}
