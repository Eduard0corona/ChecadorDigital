package com.jornada.devicekeys

import android.content.Context
import expo.modules.kotlin.exception.CodedException
import expo.modules.kotlin.functions.Coroutine
import expo.modules.kotlin.modules.Module
import expo.modules.kotlin.modules.ModuleDefinition
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * Expo module `JornadaDeviceKeys` for Android (package `@jornada/device-keys`, BLK-F0-002 SPIKE).
 *
 * The contract is in `src/types.ts` (`JornadaDeviceKeysNativeModule`) and in 05 section 6.1 and 07 section 4.3:
 * every function is asynchronous, every binary value is base64url without padding (the attestation certificates are
 * standard base64), signatures are DER, and every error is a `CodedException` whose `code` is one of
 * [ErrorCodes]. Error messages never contain key material, tokens, aliases or personal data.
 *
 * This class only maps the contract onto Expo: the work is in [DeviceKeyStore] (Keystore and attestation),
 * [PlayIntegrityClient] and [DeviceClock].
 *
 * Every function runs inside [coded] with the code of ITS operation as the fallback for an exception nobody expected,
 * so the module never rejects with a code outside the contract:
 * - `generateKey`: `E_KEY_GENERATION_FAILED`; `sign` and `signDigest`: `E_SIGN_FAILED`;
 * - `hasKey`, `deleteKey`, `getPublicKeyJwk`, `getKeyStorageLevel`: `E_KEYSTORE_FAILURE`;
 * - `getKeyAttestation`: `E_ATTESTATION_FAILED`; `requestIntegrityToken`: `E_INTEGRITY_FAILED`;
 * - the clock functions: `E_UNSUPPORTED` (the app treats any clock failure as "no usable anchor", RN-007; iOS does the
 *   same). That includes a missing Android context, which is only the case while the React instance is being torn down.
 */
class DeviceKeysModule : Module() {
  private val keys = DeviceKeyStore()
  private val integrity = PlayIntegrityClient()

  override fun definition() = ModuleDefinition {
    Name("JornadaDeviceKeys")

    // --- Keys ------------------------------------------------------------------------------------------------------

    // The options are a plain map (not an Expo Record) so that an unknown option is rejected, like Swift does.
    AsyncFunction("generateKey") Coroutine { alias: String, options: Map<String, Any?>? ->
      onIo(ErrorCodes.KEY_GENERATION_FAILED) {
        val parsed = Arguments.generateKeyOptions(options)
        val generated = keys.generateKey(
          alias = alias,
          attestationChallenge = parsed.attestationChallenge,
          preferStrongBox = parsed.preferStrongBox,
          requireHardware = parsed.requireHardware,
        )
        mapOf(
          "publicKeyJwk" to generated.publicKeyJwk,
          "keyStorageLevel" to generated.level.wire,
          "created" to generated.created,
        )
      }
    }

    AsyncFunction("hasKey") Coroutine { alias: String ->
      onIo(ErrorCodes.KEYSTORE_FAILURE) { keys.hasKey(alias) }
    }

    AsyncFunction("deleteKey") Coroutine { alias: String ->
      onIo(ErrorCodes.KEYSTORE_FAILURE) { keys.deleteKey(alias) }
    }

    AsyncFunction("getPublicKeyJwk") Coroutine { alias: String ->
      onIo(ErrorCodes.KEYSTORE_FAILURE) { keys.getPublicKeyJwk(alias) }
    }

    AsyncFunction("getKeyStorageLevel") Coroutine { alias: String ->
      onIo(ErrorCodes.KEYSTORE_FAILURE) { keys.getKeyStorageLevel(alias).wire }
    }

    // --- Signing ---------------------------------------------------------------------------------------------------

    // PRODUCTION PATH. ECDSA-P256-SHA256 over the bytes of the message (UTF-8 of JCS(envelope)): the module hashes with
    // SHA-256 inside. DER signature in base64url. An empty message is rejected.
    AsyncFunction("sign") Coroutine { alias: String, messageBase64Url: String ->
      onIo(ErrorCodes.SIGN_FAILED) {
        val message = Arguments.signMessage(messageBase64Url)
        Base64Codec.encodeUrl(keys.sign(alias, message))
      }
    }

    // EXPERIMENTAL: signs a SHA-256 digest that was already computed. It only measures the prehash variant of the plan;
    // the production path is `sign`.
    AsyncFunction("signDigest") Coroutine { alias: String, digestBase64Url: String ->
      onIo(ErrorCodes.SIGN_FAILED) {
        val digest = Arguments.sha256Digest(digestBase64Url)
        Base64Codec.encodeUrl(keys.signDigest(alias, digest))
      }
    }

    // --- Attestation -----------------------------------------------------------------------------------------------

    AsyncFunction("getKeyAttestation") Coroutine { alias: String ->
      onIo(ErrorCodes.ATTESTATION_FAILED) {
        mapOf(
          "format" to "android-key-attestation",
          "certificateChain" to keys.getKeyAttestation(alias),
        )
      }
    }

    // `requestHash` arrives already encoded by the caller (the TypeScript helper derives it from `envelopeSha256`).
    AsyncFunction("requestIntegrityToken") Coroutine { options: IntegrityTokenOptions ->
      val fallback = ErrorCodes.INTEGRITY_FAILED
      val requestHash = coded(fallback) { Arguments.requestHash(options.requestHash) }
      val project = coded(fallback) { Arguments.cloudProjectNumber(options.cloudProjectNumber) }
      val context = coded(fallback) { requireContext(fallback) }
      val token = coded(fallback) { integrity.requestToken(context, requestHash, project) }
      mapOf("token" to token)
    }

    // --- App Attest is iOS only ------------------------------------------------------------------------------------

    AsyncFunction<Boolean>("appAttestIsSupported") {
      unsupportedPlatform("appAttestIsSupported")
    }

    AsyncFunction<Map<String, Any?>>("appAttestGenerateKey") {
      unsupportedPlatform("appAttestGenerateKey")
    }

    AsyncFunction("appAttestAttestKey") { _: String, _: String ->
      unsupportedPlatform<Map<String, Any?>>("appAttestAttestKey")
    }

    AsyncFunction("appAttestGenerateAssertion") { _: String, _: String ->
      unsupportedPlatform<Map<String, Any?>>("appAttestGenerateAssertion")
    }

    // --- Clock -----------------------------------------------------------------------------------------------------

    AsyncFunction<String>("getMonotonicNs") {
      DeviceClock.monotonicNs()
    }

    AsyncFunction<String>("getBootId") {
      coded(ErrorCodes.UNSUPPORTED) { DeviceClock.bootId(requireContext(ErrorCodes.UNSUPPORTED)) }
    }

    AsyncFunction<Map<String, Any>>("getClockSnapshot") {
      coded(ErrorCodes.UNSUPPORTED) { DeviceClock.snapshot(requireContext(ErrorCodes.UNSUPPORTED)) }
    }
  }

  /**
   * The application context, or a failure with [code] (the code of the operation that needs it) when the React
   * instance is gone: there is no code of its own for it in the closed list of the contract.
   */
  private fun requireContext(code: String): Context =
    appContext.reactContext?.applicationContext
      ?: throw failure(code, "The Android context is not available")

  /**
   * Runs blocking Keystore work off the shared Expo module queue (StrongBox can take seconds). [fallbackCode] is the
   * code of the operation, used for an exception nobody expected (see [coded]).
   */
  private suspend fun <T> onIo(fallbackCode: String, block: () -> T): T =
    withContext(Dispatchers.IO) { coded(fallbackCode, block) }

  /**
   * Turns a [DeviceKeysFailure] into the `CodedException` Expo rejects the promise with, and any unexpected exception
   * into a failure with [fallbackCode], the code of the operation, and class names only (never the exception text,
   * which a framework could fill with anything). See [unexpectedFailure].
   */
  private inline fun <T> coded(fallbackCode: String, block: () -> T): T =
    try {
      block()
    } catch (error: CodedException) {
      throw error
    } catch (error: CancellationException) {
      throw error
    } catch (error: Exception) {
      val wire = unexpectedFailure(error, fallbackCode)
      throw CodedException(wire.code, wire.message, null)
    }

  private fun <T> unsupportedPlatform(operation: String): T {
    throw CodedException(ErrorCodes.UNSUPPORTED_PLATFORM, "$operation is only available on iOS (App Attest)", null)
  }
}
