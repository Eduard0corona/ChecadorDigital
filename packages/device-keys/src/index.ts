/**
 * `@jornada/device-keys`: device keys, signing, attestation and monotonic clock for the offline punch (05 §6.1,
 * ADR-005). SPIKE of BLK-F0-002: see README.md for what is reusable and what is not verified on real hardware.
 *
 * Typical use:
 *
 *   const { publicKeyJwk, keyStorageLevel } = await generateKey('primary', { attestationChallenge });
 *   const signed = await signEnvelope('primary', envelope);   // { envelope, signature, jcs, envelopeSha256 }
 */
export {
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
} from './api';
export type { AttestationBinding } from './attestation-binding';
export { ENVELOPE_SHA256_HEX_LENGTH, deriveAttestationBinding } from './attestation-binding';
export { Base64UrlError, decodeBase64Url, encodeBase64Url, isBase64Url, toHex } from './base64url';
export type { ClockSnapshot, MonotonicWallComparison } from './clock';
export {
  ClockValueError,
  DEFAULT_TOLERANCE_MS,
  assertClockSnapshot,
  compareMonotonicWithWallClock,
  detectReboot,
  monotonicDeltaNs,
  parseMonotonicNs,
} from './clock';
export type { DerEcdsaSignature } from './der';
export { DerSignatureError, isDerEcdsaSignature, parseDerEcdsaSignature } from './der';
export type { SignEnvelopeDeps, SignedEnvelope } from './envelope';
export { signEnvelope } from './envelope';
export type {
  DeviceKeysErrorCode,
  DeviceKeysErrorOptions,
  JsErrorCode,
  NativeErrorCode,
} from './errors';
export {
  DeviceKeysError,
  JS_ERROR_CODES,
  NATIVE_ERROR_CODES,
  isDeviceKeysError,
  mapNativeError,
} from './errors';
export type { JcsErrorCode } from './jcs';
export { JCS_MAX_DEPTH, JcsError, canonicalizeJcs, canonicalizeJcsToUtf8 } from './jcs';
export { NATIVE_MODULE_NAME, setNativeModuleForTesting } from './native';
export type { SqlCipherProbeTarget, SqlCipherUnavailableReason } from './sqlcipher';
export {
  SqlCipherUnavailableError,
  assertSqlCipherAvailable,
  isPlainSqliteHeader,
} from './sqlcipher';
export type {
  AppAttestAssertionResult,
  AppAttestAttestationResult,
  AppAttestKeyResult,
  Base64Url,
  EcP256PublicJwk,
  GenerateKeyOptions,
  GenerateKeyResult,
  IntegrityTokenOptions,
  IntegrityTokenResult,
  JornadaDeviceKeysNativeModule,
  KeyAttestation,
  KeyStorageLevel,
} from './types';
export { KEY_STORAGE_LEVELS } from './types';
export { encodeUtf8, findLoneSurrogate, utf8ByteLength } from './utf8';
