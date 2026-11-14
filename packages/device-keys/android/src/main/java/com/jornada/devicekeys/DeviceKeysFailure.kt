package com.jornada.devicekeys

/**
 * Error codes of the native module (contract of BLK-F0-002, `src/errors.ts`, `NATIVE_ERROR_CODES`): a closed list of 10
 * exact strings. The JavaScript layer switches on them, and anything else becomes `E_UNKNOWN_NATIVE_ERROR`. The Swift
 * module (`DeviceKeysErrorCode`) uses the same list.
 */
internal object ErrorCodes {
  const val INVALID_ARGUMENT = "E_INVALID_ARGUMENT"
  const val KEY_NOT_FOUND = "E_KEY_NOT_FOUND"
  const val NO_SECURE_HARDWARE = "E_NO_SECURE_HARDWARE"
  const val UNSUPPORTED = "E_UNSUPPORTED"
  const val UNSUPPORTED_PLATFORM = "E_UNSUPPORTED_PLATFORM"
  const val ATTESTATION_FAILED = "E_ATTESTATION_FAILED"
  const val INTEGRITY_FAILED = "E_INTEGRITY_FAILED"
  const val SIGN_FAILED = "E_SIGN_FAILED"
  const val KEY_GENERATION_FAILED = "E_KEY_GENERATION_FAILED"

  /**
   * The platform key store (the Android Keystore here, the Keychain on iOS) failed to query, read or delete a key:
   * `hasKey`, `deleteKey`, `getPublicKeyJwk` and `getKeyStorageLevel`. It is NOT used by `sign` and `signDigest`
   * (`SIGN_FAILED`) nor by `generateKey` (`KEY_GENERATION_FAILED`), which keep their own codes even when the Keystore
   * is the cause.
   */
  const val KEYSTORE_FAILURE = "E_KEYSTORE_FAILURE"
}

/**
 * A failure of the module with its wire [code]. It is a plain exception, with no Expo dependency, so the helpers stay
 * testable on the JVM; [DeviceKeysModule] turns it into an Expo `CodedException`.
 *
 * The [message] never contains key material, tokens, aliases or personal data: only fixed text, argument NAMES,
 * exception class names and numeric error codes.
 */
internal class DeviceKeysFailure(val code: String, message: String) : RuntimeException(message)

internal fun failure(code: String, message: String): DeviceKeysFailure = DeviceKeysFailure(code, message)

/**
 * The failure the caller sees for an exception that escaped an operation: a [DeviceKeysFailure] is passed through, and
 * anything else becomes a failure with [fallbackCode] and a message that only has the class names of the cause chain
 * (never the exception text, which a framework could fill with anything). [fallbackCode] is always a code of the
 * contract: it is the code of the operation that was running (see [DeviceKeysModule]).
 */
internal fun unexpectedFailure(error: Exception, fallbackCode: String): DeviceKeysFailure =
  error as? DeviceKeysFailure ?: failure(fallbackCode, "Unexpected failure: ${describeFailure(error)}")
