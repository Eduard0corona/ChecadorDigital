/**
 * Validation of what goes into the native module (arguments) and of what comes back (results).
 *
 * Arguments are checked here so a bug in a caller fails with `E_INVALID_ARGUMENT` before it reaches Keystore or the
 * Secure Enclave, and in the same way on both platforms. Results are checked because the native layer is hand-written
 * Kotlin and Swift: a module that returns a P1363 signature or a malformed JWK must be caught at the boundary, not by
 * the server. Error messages name the argument or the operation and never include the value.
 */
import type { ClockSnapshot } from './clock';
import { assertClockSnapshot, ClockValueError, parseMonotonicNs } from './clock';
import { decodeBase64Url, isBase64Url } from './base64url';
import { isDerEcdsaSignature } from './der';
import { DeviceKeysError } from './errors';
import type {
  AppAttestAssertionResult,
  AppAttestAttestationResult,
  AppAttestKeyResult,
  EcP256PublicJwk,
  GenerateKeyResult,
  IntegrityTokenOptions,
  IntegrityTokenResult,
  KeyAttestation,
  KeyStorageLevel,
} from './types';
import { KEY_STORAGE_LEVELS } from './types';
import { utf8ByteLength } from './utf8';

export function invalidArgument(message: string): DeviceKeysError {
  return new DeviceKeysError('E_INVALID_ARGUMENT', message);
}

export function invalidResponse(operation: string, what: string): DeviceKeysError {
  return new DeviceKeysError(
    'E_INVALID_NATIVE_RESPONSE',
    `Native "${operation}" returned an invalid ${what}`,
  );
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

// --- Arguments -----------------------------------------------------------------------------------------------------

/** Aliases are 1 to 64 chars of `[A-Za-z0-9._-]`, starting with a letter or digit: safe in a Keystore alias and a Keychain tag. */
const ALIAS_PATTERN = /^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$/;

export function requireAlias(alias: unknown): string {
  if (typeof alias !== 'string' || !ALIAS_PATTERN.test(alias)) {
    throw invalidArgument(
      'alias must be 1 to 64 characters of letters, digits, ".", "_" or "-", starting with a letter or digit',
    );
  }
  return alias;
}

export interface ByteBounds {
  /** Exact decoded size in bytes. */
  readonly exact?: number;
  readonly min?: number;
  readonly max?: number;
}

/** Strict base64url (no padding) whose decoded size is within `bounds`. */
export function requireBase64Url(value: unknown, name: string, bounds: ByteBounds = {}): string {
  if (typeof value !== 'string') {
    throw invalidArgument(`${name} must be a base64url string`);
  }
  let size: number;
  try {
    size = decodeBase64Url(value).length;
  } catch {
    throw invalidArgument(`${name} must be strict base64url without padding`);
  }
  if (bounds.exact !== undefined && size !== bounds.exact) {
    throw invalidArgument(`${name} must decode to exactly ${String(bounds.exact)} bytes`);
  }
  if (bounds.min !== undefined && size < bounds.min) {
    throw invalidArgument(`${name} must decode to at least ${String(bounds.min)} bytes`);
  }
  if (bounds.max !== undefined && size > bounds.max) {
    throw invalidArgument(`${name} must decode to at most ${String(bounds.max)} bytes`);
  }
  return value;
}

/** Sanity cap for one message to sign: the punch envelope is about 1 KB; 1 MiB catches a wrong argument. */
export const MAX_SIGN_MESSAGE_BYTES = 1_048_576;

/**
 * SUPUESTO: 128 bytes, the documented limit of `KeyGenParameterSpec.Builder#setAttestationChallenge` on Android.
 * The server challenge is 32 bytes. Raise it only if the Android documentation or a device proves a larger limit.
 */
export const MAX_ATTESTATION_CHALLENGE_BYTES = 128;

/** Play Integrity Standard API: the `requestHash` is text of at most 500 bytes. */
export const MAX_REQUEST_HASH_BYTES = 500;

export interface NormalizedGenerateKeyOptions {
  readonly attestationChallenge?: string;
  readonly preferStrongBox: boolean;
  readonly requireHardware: boolean;
}

const GENERATE_KEY_OPTION_NAMES: ReadonlySet<string> = new Set([
  'attestationChallenge',
  'preferStrongBox',
  'requireHardware',
]);

export function normalizeGenerateKeyOptions(options: unknown): NormalizedGenerateKeyOptions {
  if (options === undefined) {
    return { preferStrongBox: true, requireHardware: false };
  }
  if (!isRecord(options)) {
    throw invalidArgument('options must be an object');
  }
  for (const name of Object.keys(options)) {
    if (!GENERATE_KEY_OPTION_NAMES.has(name)) {
      throw invalidArgument(`options.${name} is not a known option`);
    }
  }
  const preferStrongBox = options.preferStrongBox ?? true;
  const requireHardware = options.requireHardware ?? false;
  if (typeof preferStrongBox !== 'boolean') {
    throw invalidArgument('options.preferStrongBox must be a boolean');
  }
  if (typeof requireHardware !== 'boolean') {
    throw invalidArgument('options.requireHardware must be a boolean');
  }
  const challenge = options.attestationChallenge;
  if (challenge === undefined) {
    return { preferStrongBox, requireHardware };
  }
  return {
    attestationChallenge: requireBase64Url(challenge, 'options.attestationChallenge', {
      min: 1,
      max: MAX_ATTESTATION_CHALLENGE_BYTES,
    }),
    preferStrongBox,
    requireHardware,
  };
}

const CLOUD_PROJECT_NUMBER = /^[0-9]{1,19}$/;
const MAX_INT64 = (1n << 63n) - 1n;

export function requireIntegrityTokenOptions(options: unknown): IntegrityTokenOptions {
  if (!isRecord(options)) {
    throw invalidArgument('options must be an object');
  }
  const requestHash = options.requestHash;
  const cloudProjectNumber = options.cloudProjectNumber;
  if (typeof requestHash !== 'string' || requestHash.length === 0) {
    throw invalidArgument('options.requestHash must be a non-empty string');
  }
  let bytes: number;
  try {
    bytes = utf8ByteLength(requestHash);
  } catch {
    throw invalidArgument('options.requestHash must be well-formed text');
  }
  if (bytes > MAX_REQUEST_HASH_BYTES) {
    throw invalidArgument(
      `options.requestHash must be at most ${String(MAX_REQUEST_HASH_BYTES)} bytes`,
    );
  }
  if (
    typeof cloudProjectNumber !== 'string' ||
    !CLOUD_PROJECT_NUMBER.test(cloudProjectNumber) ||
    BigInt(cloudProjectNumber) > MAX_INT64
  ) {
    throw invalidArgument(
      'options.cloudProjectNumber must be the decimal Google Cloud project number',
    );
  }
  return { requestHash, cloudProjectNumber };
}

/** Identifiers returned by App Attest (`keyId`): non-empty text that we only pass back to the native module. */
export function requireOpaqueId(value: unknown, name: string): string {
  if (typeof value !== 'string' || value.length === 0 || value.length > 256) {
    throw invalidArgument(`${name} must be a non-empty string of at most 256 characters`);
  }
  return value;
}

// --- Results -------------------------------------------------------------------------------------------------------

export function parseKeyStorageLevel(value: unknown, operation: string): KeyStorageLevel {
  const level = KEY_STORAGE_LEVELS.find((candidate) => candidate === value);
  if (level === undefined) {
    throw invalidResponse(operation, 'key storage level');
  }
  return level;
}

export function parsePublicKeyJwk(value: unknown, operation: string): EcP256PublicJwk {
  if (!isRecord(value) || value.kty !== 'EC' || value.crv !== 'P-256') {
    throw invalidResponse(operation, 'public key (expected an EC P-256 JWK)');
  }
  const x = value.x;
  const y = value.y;
  for (const coordinate of [x, y]) {
    if (
      typeof coordinate !== 'string' ||
      !isBase64Url(coordinate) ||
      decodeBase64Url(coordinate).length !== 32
    ) {
      throw invalidResponse(operation, 'public key coordinate (expected 32 bytes in base64url)');
    }
  }
  // Rebuilt with exactly four members: anything else the native side adds (alg, use, kid) is dropped.
  return { kty: 'EC', crv: 'P-256', x: x as string, y: y as string };
}

export function parseGenerateKeyResult(value: unknown, operation: string): GenerateKeyResult {
  if (!isRecord(value) || typeof value.created !== 'boolean') {
    throw invalidResponse(operation, 'result');
  }
  return {
    publicKeyJwk: parsePublicKeyJwk(value.publicKeyJwk, operation),
    keyStorageLevel: parseKeyStorageLevel(value.keyStorageLevel, operation),
    created: value.created,
  };
}

export function parseBoolean(value: unknown, operation: string): boolean {
  if (typeof value !== 'boolean') {
    throw invalidResponse(operation, 'boolean');
  }
  return value;
}

/** A DER ECDSA signature in base64url. A raw 64-byte P1363 signature is rejected here. */
export function parseSignature(value: unknown, operation: string): string {
  if (
    typeof value !== 'string' ||
    !isBase64Url(value) ||
    !isDerEcdsaSignature(decodeBase64Url(value))
  ) {
    throw invalidResponse(operation, 'signature (expected DER in base64url, never P1363)');
  }
  return value;
}

const STANDARD_BASE64 = /^[A-Za-z0-9+/]+={0,2}$/;

export function parseKeyAttestation(value: unknown, operation: string): KeyAttestation {
  if (!isRecord(value) || value.format !== 'android-key-attestation') {
    throw invalidResponse(operation, 'attestation');
  }
  const chain = value.certificateChain;
  if (
    !Array.isArray(chain) ||
    chain.length === 0 ||
    !chain.every(
      (certificate): certificate is string =>
        typeof certificate === 'string' &&
        certificate.length % 4 === 0 &&
        STANDARD_BASE64.test(certificate),
    )
  ) {
    throw invalidResponse(
      operation,
      'certificate chain (expected standard base64 DER certificates)',
    );
  }
  return { format: 'android-key-attestation', certificateChain: [...chain] };
}

function requireNonEmptyStringField(value: unknown, field: string, operation: string): string {
  const text = isRecord(value) ? value[field] : undefined;
  if (typeof text !== 'string' || text.length === 0) {
    throw invalidResponse(operation, field);
  }
  return text;
}

export function parseIntegrityToken(value: unknown, operation: string): IntegrityTokenResult {
  return { token: requireNonEmptyStringField(value, 'token', operation) };
}

export function parseAppAttestKey(value: unknown, operation: string): AppAttestKeyResult {
  return { keyId: requireNonEmptyStringField(value, 'keyId', operation) };
}

function requireBase64UrlField(value: unknown, field: string, operation: string): string {
  const text = requireNonEmptyStringField(value, field, operation);
  if (!isBase64Url(text)) {
    throw invalidResponse(operation, `${field} (expected base64url)`);
  }
  return text;
}

export function parseAppAttestAttestation(
  value: unknown,
  operation: string,
): AppAttestAttestationResult {
  return { attestationObject: requireBase64UrlField(value, 'attestationObject', operation) };
}

export function parseAppAttestAssertion(
  value: unknown,
  operation: string,
): AppAttestAssertionResult {
  return { assertion: requireBase64UrlField(value, 'assertion', operation) };
}

export function parseMonotonicNsResult(value: unknown, operation: string): string {
  if (typeof value !== 'string') {
    throw invalidResponse(operation, 'monotonic reading (expected a decimal string)');
  }
  try {
    parseMonotonicNs(value);
  } catch {
    throw invalidResponse(operation, 'monotonic reading (expected an unsigned decimal string)');
  }
  return value;
}

export function parseBootIdResult(value: unknown, operation: string): string {
  if (typeof value !== 'string' || value.length === 0) {
    throw invalidResponse(operation, 'boot id');
  }
  return value;
}

export function parseClockSnapshot(value: unknown, operation: string): ClockSnapshot {
  if (!isRecord(value)) {
    throw invalidResponse(operation, 'clock snapshot');
  }
  const snapshot = {
    monotonicNs: value.monotonicNs,
    bootId: value.bootId,
    wallClockEpochMs: value.wallClockEpochMs,
  };
  if (
    typeof snapshot.monotonicNs !== 'string' ||
    typeof snapshot.bootId !== 'string' ||
    typeof snapshot.wallClockEpochMs !== 'number'
  ) {
    throw invalidResponse(operation, 'clock snapshot');
  }
  try {
    assertClockSnapshot({
      monotonicNs: snapshot.monotonicNs,
      bootId: snapshot.bootId,
      wallClockEpochMs: snapshot.wallClockEpochMs,
    });
  } catch (error) {
    if (error instanceof ClockValueError) {
      throw invalidResponse(operation, 'clock snapshot');
    }
    throw error;
  }
  return {
    monotonicNs: snapshot.monotonicNs,
    bootId: snapshot.bootId,
    wallClockEpochMs: snapshot.wallClockEpochMs,
  };
}
