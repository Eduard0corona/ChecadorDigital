/**
 * Error model of `@jornada/device-keys`.
 *
 * The native module rejects with an Expo `CodedException` whose `code` is one of {@link NATIVE_ERROR_CODES}. On the
 * JavaScript side Expo surfaces it as an `Error` with a string `code` property. {@link mapNativeError} turns it into a
 * {@link DeviceKeysError}, so callers handle a single class and never depend on Expo's error types.
 *
 * Messages never carry key material, tokens or personal data (contract of the native module). To keep that true even if
 * a native implementation slips, the message of an UNRECOGNIZED native error is replaced by a generic one and the
 * original error is kept only in `cause`: do not log `cause` in production.
 */

/**
 * Codes that the native module (Kotlin and Swift) is allowed to reject with. Exact strings; the contract has 10.
 *
 * `E_KEYSTORE_FAILURE`: the platform key store (Android Keystore / iOS Keychain) failed to look up, read or delete a
 * key. It is NOT used by `sign` (that stays `E_SIGN_FAILED`) nor by `generateKey` (`E_KEY_GENERATION_FAILED`): those two
 * keep their own codes so a caller can tell "the signature could not be produced" from "the store is unavailable".
 */
export const NATIVE_ERROR_CODES = [
  'E_INVALID_ARGUMENT',
  'E_KEY_NOT_FOUND',
  'E_NO_SECURE_HARDWARE',
  'E_UNSUPPORTED',
  'E_UNSUPPORTED_PLATFORM',
  'E_ATTESTATION_FAILED',
  'E_INTEGRITY_FAILED',
  'E_SIGN_FAILED',
  'E_KEY_GENERATION_FAILED',
  'E_KEYSTORE_FAILURE',
] as const;

export type NativeErrorCode = (typeof NATIVE_ERROR_CODES)[number];

/**
 * Codes produced only by the JavaScript layer (they are not part of the native contract):
 * - `E_NATIVE_MODULE_UNAVAILABLE`: the `JornadaDeviceKeys` module is not linked (Expo Go, web, or a build without it).
 * - `E_INVALID_NATIVE_RESPONSE`: the native module resolved with a value that breaks its contract (for example a
 *   signature that is not DER).
 * - `E_UNKNOWN_NATIVE_ERROR`: the native call failed with something that is not in {@link NATIVE_ERROR_CODES}.
 */
export const JS_ERROR_CODES = [
  'E_NATIVE_MODULE_UNAVAILABLE',
  'E_INVALID_NATIVE_RESPONSE',
  'E_UNKNOWN_NATIVE_ERROR',
] as const;

export type JsErrorCode = (typeof JS_ERROR_CODES)[number];

export type DeviceKeysErrorCode = NativeErrorCode | JsErrorCode;

export interface DeviceKeysErrorOptions {
  /** The original error, for debugging only. It may contain native text: never log it. */
  readonly cause?: unknown;
  /** The `code` the native side reported when it is not part of the contract (only with E_UNKNOWN_NATIVE_ERROR). */
  readonly nativeCode?: string;
}

export class DeviceKeysError extends Error {
  readonly code: DeviceKeysErrorCode;
  readonly nativeCode: string | undefined;

  constructor(code: DeviceKeysErrorCode, message: string, options: DeviceKeysErrorOptions = {}) {
    super(message, options.cause === undefined ? undefined : { cause: options.cause });
    this.name = 'DeviceKeysError';
    this.code = code;
    this.nativeCode = options.nativeCode;
  }
}

export function isDeviceKeysError(value: unknown): value is DeviceKeysError {
  return value instanceof DeviceKeysError;
}

const NATIVE_CODE_SET: ReadonlySet<string> = new Set<string>(NATIVE_ERROR_CODES);

function isNativeErrorCode(code: unknown): code is NativeErrorCode {
  return typeof code === 'string' && NATIVE_CODE_SET.has(code);
}

/** Reads the `code` and `message` that Expo puts on a rejected native call, without importing Expo's `CodedError`. */
function readCoded(error: unknown): { code: unknown; message: unknown } | undefined {
  if (typeof error !== 'object' || error === null) {
    return undefined;
  }
  const record = error as Record<string, unknown>;
  return { code: record.code, message: record.message };
}

/**
 * Converts whatever a native call threw into a {@link DeviceKeysError}.
 *
 * @param error the thrown value.
 * @param operation the public function that was running (for the generic message of unrecognized errors).
 */
export function mapNativeError(error: unknown, operation: string): DeviceKeysError {
  if (error instanceof DeviceKeysError) {
    return error;
  }
  const coded = readCoded(error);
  if (coded !== undefined && isNativeErrorCode(coded.code)) {
    const message =
      typeof coded.message === 'string' && coded.message.length > 0
        ? coded.message
        : `Native call "${operation}" failed with ${coded.code}`;
    return new DeviceKeysError(coded.code, message, { cause: error });
  }
  return new DeviceKeysError('E_UNKNOWN_NATIVE_ERROR', `Native call "${operation}" failed`, {
    cause: error,
    ...(coded !== undefined && typeof coded.code === 'string' ? { nativeCode: coded.code } : {}),
  });
}
