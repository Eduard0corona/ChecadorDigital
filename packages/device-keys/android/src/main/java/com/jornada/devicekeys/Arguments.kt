package com.jornada.devicekeys

/**
 * The options of `generateKey` after validation ([Arguments.generateKeyOptions]). `attestationChallenge` is the decoded
 * server challenge, or null for a key without Key Attestation.
 */
internal class GenerateKeyArguments(
  val attestationChallenge: ByteArray?,
  val preferStrongBox: Boolean,
  val requireHardware: Boolean,
)

/**
 * Validation of the arguments that reach the native module. `src/validation.ts` already checks them in JavaScript; they
 * are checked again here (defense in depth, and the module can be called by anything that can reach
 * `requireNativeModule`). The messages name the argument, never its value.
 */
internal object Arguments {
  /** Prefix of every alias in the Android Keystore (contract of BLK-F0-002). */
  const val STORE_ALIAS_PREFIX = "jornada.devicekey."

  /** Same rule as `ALIAS_PATTERN` in `src/validation.ts`: valid in a Keystore alias and in an iOS Keychain tag. */
  private val ALIAS_PATTERN = Regex("[A-Za-z0-9][A-Za-z0-9._-]{0,63}")

  /** Largest message accepted by `sign` (same sanity cap as `MAX_SIGN_MESSAGE_BYTES` in `src/validation.ts`). */
  const val MAX_SIGN_MESSAGE_BYTES = 1_048_576

  /** Longest attestation challenge (same SUPUESTO as `MAX_ATTESTATION_CHALLENGE_BYTES` in `src/validation.ts`). */
  const val MAX_ATTESTATION_CHALLENGE_BYTES = 128

  /** Play Integrity standard API: the `requestHash` is text of at most 500 bytes. */
  const val MAX_REQUEST_HASH_BYTES = 500

  const val SHA256_DIGEST_BYTES = 32

  /** Names of the options of `generateKey` (same set as `GENERATE_KEY_OPTION_NAMES` in `src/validation.ts`). */
  private val GENERATE_KEY_OPTION_NAMES = setOf("attestationChallenge", "preferStrongBox", "requireHardware")

  fun invalid(message: String): DeviceKeysFailure = failure(ErrorCodes.INVALID_ARGUMENT, message)

  /** The alias inside the Keystore for a caller alias, or `E_INVALID_ARGUMENT`. */
  fun storeAlias(alias: String): String {
    if (!ALIAS_PATTERN.matches(alias)) {
      throw invalid(
        "alias must be 1 to 64 characters of letters, digits, \".\", \"_\" or \"-\", starting with a letter or digit",
      )
    }
    return STORE_ALIAS_PREFIX + alias
  }

  /**
   * Decodes a base64url argument (strict, no padding) and checks its decoded size.
   *
   * @param exact required size in bytes, or null.
   */
  fun bytes(
    text: String,
    name: String,
    min: Int = 0,
    max: Int = Int.MAX_VALUE,
    exact: Int? = null,
  ): ByteArray {
    // Cheap bound before decoding: n bytes need at most ceil(n * 4 / 3) characters.
    val largest = minOf(max, exact ?: Int.MAX_VALUE)
    val maxCharacters = if (largest >= Int.MAX_VALUE / 4) Int.MAX_VALUE else (largest.toLong() * 4 / 3 + 4).toInt()
    if (text.length > maxCharacters) throw invalid("$name is too long")
    val decoded = try {
      Base64Codec.decodeUrl(text)
    } catch (ignored: IllegalArgumentException) {
      throw invalid("$name must be strict base64url without padding")
    }
    if (exact != null && decoded.size != exact) throw invalid("$name must decode to exactly $exact bytes")
    if (decoded.size < min) throw invalid("$name must decode to at least $min bytes")
    if (decoded.size > max) throw invalid("$name must decode to at most $max bytes")
    return decoded
  }

  /**
   * The message of `sign`: 1 byte to [MAX_SIGN_MESSAGE_BYTES] (an empty message is rejected, like `src/validation.ts`
   * and the Swift module do).
   */
  fun signMessage(text: String): ByteArray = bytes(text, "messageBase64Url", min = 1, max = MAX_SIGN_MESSAGE_BYTES)

  /** The digest of `signDigest` (EXPERIMENTAL): exactly [SHA256_DIGEST_BYTES] bytes. */
  fun sha256Digest(text: String): ByteArray = bytes(text, "digestBase64Url", exact = SHA256_DIGEST_BYTES)

  /**
   * The options of `generateKey` after validation, with the same rules as `normalizeGenerateKeyOptions` in
   * `src/validation.ts` and as `Validation.parseGenerateKeyOptions` in Swift: `null` (no options) and a missing or
   * `null` option mean the default, an option that is not known is rejected, and a value of the wrong type is rejected.
   *
   * It takes a plain map and not an Expo `Record` on purpose: a `Record` only reads the properties it declares and
   * silently ignores the others, so an unknown option would never reach this check.
   */
  fun generateKeyOptions(options: Map<String, Any?>?): GenerateKeyArguments {
    if (options == null) {
      return GenerateKeyArguments(attestationChallenge = null, preferStrongBox = true, requireHardware = false)
    }
    for (name in options.keys) {
      if (name !in GENERATE_KEY_OPTION_NAMES) throw invalid("options contains an option that is not known")
    }
    val preferStrongBox = optionalBoolean(options, "preferStrongBox", defaultValue = true)
    val requireHardware = optionalBoolean(options, "requireHardware", defaultValue = false)
    val challenge = when (val raw = options["attestationChallenge"]) {
      null -> null
      is String -> bytes(raw, "options.attestationChallenge", min = 1, max = MAX_ATTESTATION_CHALLENGE_BYTES)
      else -> throw invalid("options.attestationChallenge must be a base64url string")
    }
    return GenerateKeyArguments(challenge, preferStrongBox, requireHardware)
  }

  private fun optionalBoolean(options: Map<String, Any?>, name: String, defaultValue: Boolean): Boolean =
    when (val raw = options[name]) {
      null -> defaultValue
      is Boolean -> raw
      else -> throw invalid("options.$name must be a boolean")
    }

  /** The Google Cloud project number as a positive 64-bit integer, or `E_INVALID_ARGUMENT`. */
  fun cloudProjectNumber(text: String): Long {
    val value = if (text.isNotEmpty() && text.length <= 19 && text.all { it in '0'..'9' }) text.toLongOrNull() else null
    if (value == null || value <= 0L) {
      throw invalid("cloudProjectNumber must be the decimal Google Cloud project number")
    }
    return value
  }

  /**
   * The Play Integrity `requestHash`: non-empty text of at most [MAX_REQUEST_HASH_BYTES] bytes in UTF-8. This module
   * does NOT compute it: the caller passes it already encoded. The TypeScript helper of the package is the one that
   * derives it from `envelopeSha256` (base64url without padding of its 32 bytes, 43 ASCII characters), so the server
   * can bind the verdict to the signed envelope.
   */
  fun requestHash(text: String): String {
    if (text.isEmpty()) throw invalid("requestHash must be a non-empty string")
    if (text.toByteArray(Charsets.UTF_8).size > MAX_REQUEST_HASH_BYTES) {
      throw invalid("requestHash must be at most $MAX_REQUEST_HASH_BYTES bytes")
    }
    return text
  }
}
