/**
 * Public functions of `@jornada/device-keys`: thin, validated wrappers over the `JornadaDeviceKeys` native module.
 *
 * Each function (1) validates its arguments and fails with `E_INVALID_ARGUMENT` before touching native code,
 * (2) calls the native module, (3) maps any native failure to a {@link DeviceKeysError} and (4) checks that the result
 * keeps the contract. They are all `async`: they never throw synchronously.
 *
 * Contract highlights (BLK-F0-002):
 * - The key is an EC P-256 pair that cannot be exported and needs no biometrics or user authentication to sign.
 * - `sign` takes the message bytes (the UTF-8 of the JCS of the envelope), hashes with SHA-256 inside the native layer
 *   and returns the signature as DER (ASN.1 SEQUENCE { r, s }) in base64url. It never returns P1363.
 * - `signDigest` is EXPERIMENTAL; the production path is `sign`.
 */
import type { ClockSnapshot } from './clock';
import { mapNativeError } from './errors';
import { getNativeModule } from './native';
import type {
  AppAttestAssertionResult,
  AppAttestAttestationResult,
  AppAttestKeyResult,
  EcP256PublicJwk,
  GenerateKeyOptions,
  GenerateKeyResult,
  IntegrityTokenOptions,
  IntegrityTokenResult,
  JornadaDeviceKeysNativeModule,
  KeyAttestation,
  KeyStorageLevel,
} from './types';
import {
  MAX_SIGN_MESSAGE_BYTES,
  normalizeGenerateKeyOptions,
  parseAppAttestAssertion,
  parseAppAttestAttestation,
  parseAppAttestKey,
  parseBootIdResult,
  parseBoolean,
  parseClockSnapshot,
  parseGenerateKeyResult,
  parseIntegrityToken,
  parseKeyAttestation,
  parseKeyStorageLevel,
  parseMonotonicNsResult,
  parsePublicKeyJwk,
  parseSignature,
  requireAlias,
  requireBase64Url,
  requireIntegrityTokenOptions,
  requireOpaqueId,
} from './validation';

/** Runs one native call, mapping every failure (including a missing module) to a DeviceKeysError. */
async function invoke<T>(
  operation: string,
  call: (native: JornadaDeviceKeysNativeModule) => Promise<unknown>,
  parse: (raw: unknown, operation: string) => T,
): Promise<T> {
  let raw: unknown;
  try {
    raw = await call(getNativeModule());
  } catch (error) {
    throw mapNativeError(error, operation);
  }
  return parse(raw, operation);
}

function parseVoid(): void {
  // deleteKey resolves with no value; whatever else comes back is ignored.
}

/**
 * Creates a non-exportable P-256 key under `alias`, or returns the existing one (`created: false`). Android: StrongBox
 * first (unless `preferStrongBox` is false), then the TEE; iOS: Secure Enclave. With `requireHardware: true` and only
 * software available it rejects with `E_NO_SECURE_HARDWARE` and creates nothing.
 */
export async function generateKey(
  alias: string,
  options?: GenerateKeyOptions,
): Promise<GenerateKeyResult> {
  const validAlias = requireAlias(alias);
  const normalized = normalizeGenerateKeyOptions(options);
  return invoke(
    'generateKey',
    (native) => native.generateKey(validAlias, normalized),
    parseGenerateKeyResult,
  );
}

export async function hasKey(alias: string): Promise<boolean> {
  const validAlias = requireAlias(alias);
  return invoke('hasKey', (native) => native.hasKey(validAlias), parseBoolean);
}

/** Deletes the key. Idempotent: deleting an alias that does not exist succeeds. */
export async function deleteKey(alias: string): Promise<void> {
  const validAlias = requireAlias(alias);
  return invoke('deleteKey', (native) => native.deleteKey(validAlias), parseVoid);
}

/** Public key of `alias` as a JWK. Rejects with `E_KEY_NOT_FOUND` when there is no such key. */
export async function getPublicKeyJwk(alias: string): Promise<EcP256PublicJwk> {
  const validAlias = requireAlias(alias);
  return invoke(
    'getPublicKeyJwk',
    (native) => native.getPublicKeyJwk(validAlias),
    parsePublicKeyJwk,
  );
}

export async function getKeyStorageLevel(alias: string): Promise<KeyStorageLevel> {
  const validAlias = requireAlias(alias);
  return invoke(
    'getKeyStorageLevel',
    (native) => native.getKeyStorageLevel(validAlias),
    parseKeyStorageLevel,
  );
}

/**
 * ES256 signature (ECDSA P-256 with SHA-256) over `messageBase64Url`, which is the base64url of the exact bytes to
 * sign (for a punch: the UTF-8 of the JCS of the envelope). Returns DER in base64url without padding.
 */
export async function sign(alias: string, messageBase64Url: string): Promise<string> {
  const validAlias = requireAlias(alias);
  const message = requireBase64Url(messageBase64Url, 'messageBase64Url', {
    min: 1,
    max: MAX_SIGN_MESSAGE_BYTES,
  });
  return invoke('sign', (native) => native.sign(validAlias, message), parseSignature);
}

/**
 * EXPERIMENTAL. Signs a SHA-256 digest of exactly 32 bytes that was computed outside the native module. Hardware may
 * refuse prehashed signing: then it rejects with `E_UNSUPPORTED`. Do not use it in production code; use {@link sign}.
 */
export async function signDigest(alias: string, digestBase64Url: string): Promise<string> {
  const validAlias = requireAlias(alias);
  const digest = requireBase64Url(digestBase64Url, 'digestBase64Url', { exact: 32 });
  return invoke('signDigest', (native) => native.signDigest(validAlias, digest), parseSignature);
}

/**
 * Android only. The certificate chain Android Keystore produced when the key was created with an
 * `attestationChallenge`. Rejects with `E_ATTESTATION_FAILED` if the key was created without one, and with
 * `E_UNSUPPORTED_PLATFORM` on iOS.
 */
export async function getKeyAttestation(alias: string): Promise<KeyAttestation> {
  const validAlias = requireAlias(alias);
  return invoke(
    'getKeyAttestation',
    (native) => native.getKeyAttestation(validAlias),
    parseKeyAttestation,
  );
}

/**
 * Android only: Play Integrity Standard request bound to `requestHash`. Rejects with `E_UNSUPPORTED_PLATFORM` on iOS.
 * For a punch, `requestHash` is `deriveAttestationBinding(envelopeSha256).requestHash` (attestation-binding.ts).
 */
export async function requestIntegrityToken(
  options: IntegrityTokenOptions,
): Promise<IntegrityTokenResult> {
  const valid = requireIntegrityTokenOptions(options);
  return invoke(
    'requestIntegrityToken',
    (native) => native.requestIntegrityToken(valid),
    parseIntegrityToken,
  );
}

/** iOS only: whether App Attest is available on this device. Rejects with `E_UNSUPPORTED_PLATFORM` on Android. */
export async function appAttestIsSupported(): Promise<boolean> {
  return invoke('appAttestIsSupported', (native) => native.appAttestIsSupported(), parseBoolean);
}

export async function appAttestGenerateKey(): Promise<AppAttestKeyResult> {
  return invoke(
    'appAttestGenerateKey',
    (native) => native.appAttestGenerateKey(),
    parseAppAttestKey,
  );
}

/**
 * `clientDataHashBase64Url` is the SHA-256 (32 bytes) of the client data. For the INITIAL attestation that is the
 * server challenge (`SHA-256(challenge)`); it is not bound to an envelope.
 */
export async function appAttestAttestKey(
  keyId: string,
  clientDataHashBase64Url: string,
): Promise<AppAttestAttestationResult> {
  const validKeyId = requireOpaqueId(keyId, 'keyId');
  const hash = requireBase64Url(clientDataHashBase64Url, 'clientDataHashBase64Url', { exact: 32 });
  return invoke(
    'appAttestAttestKey',
    (native) => native.appAttestAttestKey(validKeyId, hash),
    parseAppAttestAttestation,
  );
}

/**
 * One assertion per punch. `clientDataHashBase64Url` is `deriveAttestationBinding(envelopeSha256).clientDataHash`
 * (attestation-binding.ts): the 32 bytes of the envelope digest, so the assertion is bound to THAT envelope.
 */
export async function appAttestGenerateAssertion(
  keyId: string,
  clientDataHashBase64Url: string,
): Promise<AppAttestAssertionResult> {
  const validKeyId = requireOpaqueId(keyId, 'keyId');
  const hash = requireBase64Url(clientDataHashBase64Url, 'clientDataHashBase64Url', { exact: 32 });
  return invoke(
    'appAttestGenerateAssertion',
    (native) => native.appAttestGenerateAssertion(validKeyId, hash),
    parseAppAttestAssertion,
  );
}

/** Monotonic nanoseconds as a decimal string. It includes deep sleep; a reboot resets it. */
export async function getMonotonicNs(): Promise<string> {
  return invoke('getMonotonicNs', (native) => native.getMonotonicNs(), parseMonotonicNsResult);
}

/** Stable identifier of the current boot: it changes after a reboot. */
export async function getBootId(): Promise<string> {
  return invoke('getBootId', (native) => native.getBootId(), parseBootIdResult);
}

/** Monotonic clock, boot id and wall clock read as close together as the platform allows. */
export async function getClockSnapshot(): Promise<ClockSnapshot> {
  return invoke('getClockSnapshot', (native) => native.getClockSnapshot(), parseClockSnapshot);
}
