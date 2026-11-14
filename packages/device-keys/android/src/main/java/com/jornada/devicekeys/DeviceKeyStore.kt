package com.jornada.devicekeys

import android.os.Build
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyInfo
import android.security.keystore.KeyPermanentlyInvalidatedException
import android.security.keystore.KeyProperties
import android.security.keystore.StrongBoxUnavailableException
import android.util.Log
import androidx.annotation.RequiresApi
import java.security.GeneralSecurityException
import java.security.InvalidKeyException
import java.security.KeyFactory
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.PrivateKey
import java.security.ProviderException
import java.security.Signature
import java.security.cert.X509Certificate
import java.security.interfaces.ECPublicKey
import java.security.spec.ECGenParameterSpec

/** Where the private key lives, as reported by Android (`KeyInfo`). [wire] is the string of the contract. */
internal enum class KeyStorageLevel(val wire: String) {
  STRONG_BOX("StrongBox"),
  TEE("TEE"),
  SOFTWARE("Software"),
}

internal class GeneratedKey(
  val publicKeyJwk: Map<String, String>,
  val level: KeyStorageLevel,
  /** False when the alias already existed and the existing key was returned. */
  val created: Boolean,
)

/**
 * The device key (EC P-256, not exportable) in the Android Keystore: generation with StrongBox, then TEE, key
 * attestation, and ES256 signatures in DER (05 section 6.1, ADR-005).
 *
 * Properties that BLK-F0-002 must prove on real devices and that cannot be proven here:
 * - which tier really holds the key (read back with `KeyInfo`, not assumed);
 * - whether each tier accepts `DIGEST_NONE` (signDigest, EXPERIMENTAL);
 * - that the attestation chain reaches a Google root and carries the challenge.
 *
 * Nothing in this class returns key material, and nothing it logs or throws contains key material, signatures,
 * challenges or aliases: only tier flags, exception class names and numeric error codes.
 */
internal class DeviceKeyStore {
  /** Serializes create and delete: "exists, else create" must not interleave for the same alias. */
  private val lock = Any()

  // --- Generation ---------------------------------------------------------------------------------------------------

  /**
   * Creates the key under [alias], or returns the existing one with `created = false` (idempotent).
   *
   * Order: StrongBox (only when [preferStrongBox] and API 28+), then the default tier (the TEE on a device that has
   * one, otherwise the software Keystore). With [requireHardware] a software result is deleted and rejected with
   * `E_NO_SECURE_HARDWARE`, so nothing is left behind.
   *
   * @param attestationChallenge the server challenge for Key Attestation, or null for a key without attestation.
   */
  fun generateKey(
    alias: String,
    attestationChallenge: ByteArray?,
    preferStrongBox: Boolean,
    requireHardware: Boolean,
  ): GeneratedKey = synchronized(lock) {
    val storeAlias = Arguments.storeAlias(alias)
    val keyStore = loadKeyStore(ErrorCodes.KEY_GENERATION_FAILED)

    if (containsAlias(keyStore, storeAlias, ErrorCodes.KEY_GENERATION_FAILED)) {
      // Idempotent. SUPUESTO: a caller that demands hardware does not get a software key back just because it
      // exists, and the existing key is left alone. A different attestationChallenge needs deleteKey + generateKey.
      val existing = privateKey(keyStore, storeAlias, ErrorCodes.KEY_GENERATION_FAILED)
      val level = levelOf(keyInfo(existing, ErrorCodes.KEY_GENERATION_FAILED), createdInStrongBox = false)
      if (requireHardware && level == KeyStorageLevel.SOFTWARE) {
        throw failure(ErrorCodes.NO_SECURE_HARDWARE, "The existing key is stored in software and secure hardware is required")
      }
      return@synchronized GeneratedKey(publicKeyJwk(keyStore, storeAlias, ErrorCodes.KEY_GENERATION_FAILED), level, created = false)
    }

    val createdInStrongBox = generatePair(storeAlias, attestationChallenge, preferStrongBox)
    try {
      val generated = privateKey(keyStore, storeAlias, ErrorCodes.KEY_GENERATION_FAILED)
      val level = levelOf(keyInfo(generated, ErrorCodes.KEY_GENERATION_FAILED), createdInStrongBox)
      if (requireHardware && level == KeyStorageLevel.SOFTWARE) {
        throw failure(ErrorCodes.NO_SECURE_HARDWARE, "Secure hardware is required and this device only has software key storage")
      }
      GeneratedKey(publicKeyJwk(keyStore, storeAlias, ErrorCodes.KEY_GENERATION_FAILED), level, created = true)
    } catch (error: Exception) {
      deleteQuietly(storeAlias) // never leave a key the caller was told does not exist
      throw error
    }
  }

  /** Returns true when the key was created in StrongBox. Throws `E_KEY_GENERATION_FAILED` when no attempt works. */
  private fun generatePair(storeAlias: String, challenge: ByteArray?, preferStrongBox: Boolean): Boolean {
    val tiers = if (preferStrongBox && Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) listOf(true, false) else listOf(false)
    val prehashAttempts = if (ENABLE_PREHASH_SIGNING) listOf(true, false) else listOf(false)
    var lastError: Exception? = null
    for (strongBox in tiers) {
      for (prehash in prehashAttempts) {
        try {
          createPair(storeAlias, challenge, strongBox, prehash)
          Log.i(TAG, "Key created: strongBox=$strongBox, prehash=$prehash")
          return strongBox
        } catch (error: Exception) {
          if (error !is GeneralSecurityException && error !is ProviderException) throw error
          lastError = error
          deleteQuietly(storeAlias)
          // Only class names and numeric codes are logged, never the alias or the challenge.
          Log.i(TAG, "Key generation attempt failed: strongBox=$strongBox, prehash=$prehash, ${describeFailure(error)}")
          if (strongBox && isStrongBoxUnavailable(error)) break // no point in retrying digests on this tier
        }
      }
    }
    throw failure(ErrorCodes.KEY_GENERATION_FAILED, "Key generation failed: ${describeFailure(lastError)}")
  }

  private fun createPair(storeAlias: String, challenge: ByteArray?, strongBox: Boolean, prehash: Boolean) {
    val builder = KeyGenParameterSpec.Builder(storeAlias, KeyProperties.PURPOSE_SIGN)
      .setAlgorithmParameterSpec(ECGenParameterSpec(CURVE))
    // The constants are written out (not spread from an array) so that Android Lint can check them (WrongConstant).
    if (prehash) {
      builder.setDigests(KeyProperties.DIGEST_SHA256, KeyProperties.DIGEST_NONE)
    } else {
      builder.setDigests(KeyProperties.DIGEST_SHA256)
    }
    // Punching must never fail because of a sensor or a lock screen (05 section 6.1): no user authentication.
    builder.setUserAuthenticationRequired(false)
    if (challenge != null) builder.setAttestationChallenge(challenge)
    // generatePair only asks for StrongBox on API 28+; the explicit check is what Android Lint (NewApi) can verify.
    if (strongBox && Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) StrongBoxCompat.enable(builder)
    val generator = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, ANDROID_KEYSTORE)
    generator.initialize(builder.build())
    generator.generateKeyPair()
  }

  // --- Queries ------------------------------------------------------------------------------------------------------
  // hasKey, deleteKey, getPublicKeyJwk and getKeyStorageLevel report a Keystore failure as `E_KEYSTORE_FAILURE`. A
  // missing key is `E_KEY_NOT_FOUND`, never a failure. sign and generateKey keep their own codes.

  fun hasKey(alias: String): Boolean {
    val storeAlias = Arguments.storeAlias(alias)
    return containsAlias(loadKeyStore(ErrorCodes.KEYSTORE_FAILURE), storeAlias, ErrorCodes.KEYSTORE_FAILURE)
  }

  /** Idempotent: deleting an alias that does not exist succeeds. */
  fun deleteKey(alias: String) {
    val storeAlias = Arguments.storeAlias(alias)
    synchronized(lock) {
      val keyStore = loadKeyStore(ErrorCodes.KEYSTORE_FAILURE)
      if (containsAlias(keyStore, storeAlias, ErrorCodes.KEYSTORE_FAILURE)) {
        keystoreCall(ErrorCodes.KEYSTORE_FAILURE, "Could not delete the key") { keyStore.deleteEntry(storeAlias) }
      }
    }
  }

  fun getPublicKeyJwk(alias: String): Map<String, String> {
    val storeAlias = Arguments.storeAlias(alias)
    return publicKeyJwk(loadKeyStore(ErrorCodes.KEYSTORE_FAILURE), storeAlias, ErrorCodes.KEYSTORE_FAILURE)
  }

  fun getKeyStorageLevel(alias: String): KeyStorageLevel {
    val storeAlias = Arguments.storeAlias(alias)
    val keyStore = loadKeyStore(ErrorCodes.KEYSTORE_FAILURE)
    // KNOWN LIMITATION (API 28 to 30): KeyInfo cannot tell StrongBox from the TEE there, so a key that generateKey
    // created in StrongBox is reported as "TEE" here (understatement), while generateKey itself reports the exact
    // tier. No state is persisted to remember it (it could drift from the Keystore). The source of truth for the
    // tier is `attestationSecurityLevel` of the Key Attestation, which the server validates. API 31+ is exact.
    val key = privateKey(keyStore, storeAlias, ErrorCodes.KEYSTORE_FAILURE)
    return levelOf(keyInfo(key, ErrorCodes.KEYSTORE_FAILURE), createdInStrongBox = false)
  }

  // --- Signing ------------------------------------------------------------------------------------------------------

  /**
   * ECDSA-P256-SHA256 (ES256) over [message]: Android hashes with SHA-256 and the Keystore signs. The result is the
   * DER of `SEQUENCE { r, s }` (X9.62 / RFC 3279), which is what `Signature.sign()` returns natively; it is checked
   * before returning so that P1363 can never leave this module.
   */
  fun sign(alias: String, message: ByteArray): ByteArray {
    val storeAlias = Arguments.storeAlias(alias)
    val key = privateKey(loadKeyStore(ErrorCodes.SIGN_FAILED), storeAlias, ErrorCodes.SIGN_FAILED)
    val der = keystoreCall(ErrorCodes.SIGN_FAILED, "Signing failed") {
      val signature = Signature.getInstance(SIGN_ALGORITHM)
      signature.initSign(key)
      signature.update(message)
      signature.sign()
    }
    return checkedDer(der)
  }

  /**
   * EXPERIMENTAL. Signs a SHA-256 digest that was already computed (`NONEwithECDSA`): the result is the same as `sign`
   * over the original message. Rejects with `E_UNSUPPORTED` when the key does not allow `DIGEST_NONE` (the hardware
   * refused it at generation time) or when the Keystore refuses to start the operation. The production path is `sign`.
   */
  fun signDigest(alias: String, digest: ByteArray): ByteArray {
    val storeAlias = Arguments.storeAlias(alias)
    val key = privateKey(loadKeyStore(ErrorCodes.SIGN_FAILED), storeAlias, ErrorCodes.SIGN_FAILED)
    val granted = keystoreCall(ErrorCodes.SIGN_FAILED, "Could not read the key properties") { keyInfo(key, ErrorCodes.SIGN_FAILED).digests.toList() }
    if (KeyProperties.DIGEST_NONE !in granted) {
      throw failure(ErrorCodes.UNSUPPORTED, "This key does not allow signing a precomputed digest (DIGEST_NONE was not granted)")
    }
    val signature = try {
      Signature.getInstance(PREHASH_SIGN_ALGORITHM).also { it.initSign(key) }
    } catch (error: InvalidKeyException) {
      if (error is KeyPermanentlyInvalidatedException) {
        throw failure(ErrorCodes.SIGN_FAILED, "Signing failed: ${describeFailure(error)}")
      }
      throw failure(ErrorCodes.UNSUPPORTED, "The Keystore refused to sign a precomputed digest: ${describeFailure(error)}")
    } catch (error: Exception) {
      throw failure(ErrorCodes.SIGN_FAILED, "Signing failed: ${describeFailure(error)}")
    }
    val der = keystoreCall(ErrorCodes.SIGN_FAILED, "Signing failed") {
      signature.update(digest)
      signature.sign()
    }
    return checkedDer(der)
  }

  private fun checkedDer(der: ByteArray): ByteArray {
    if (!DerEcdsa.isCanonicalP256Signature(der)) {
      throw failure(ErrorCodes.SIGN_FAILED, "The provider returned a signature that is not DER")
    }
    return der
  }

  // --- Key Attestation ----------------------------------------------------------------------------------------------

  /**
   * The certificate chain that Android Keystore produced when the key was created with an attestation challenge:
   * X.509 DER in standard base64, leaf first. A key created without a challenge has a self-signed certificate and no
   * attestation extension: `E_ATTESTATION_FAILED`.
   */
  fun getKeyAttestation(alias: String): List<String> {
    val storeAlias = Arguments.storeAlias(alias)
    val keyStore = loadKeyStore(ErrorCodes.ATTESTATION_FAILED)
    val chain = keystoreCall(ErrorCodes.ATTESTATION_FAILED, "Could not read the certificate chain") {
      keyStore.getCertificateChain(storeAlias)
    } ?: throw failure(ErrorCodes.KEY_NOT_FOUND, "No key with that alias")
    val leaf = chain.firstOrNull() as? X509Certificate
    if (leaf == null || leaf.getExtensionValue(KEY_ATTESTATION_OID) == null) {
      throw failure(ErrorCodes.ATTESTATION_FAILED, "The key was created without an attestation challenge")
    }
    return keystoreCall(ErrorCodes.ATTESTATION_FAILED, "Could not encode the certificate chain") {
      chain.map { Base64Codec.encodeStandard(it.encoded) }
    }
  }

  // --- Helpers ------------------------------------------------------------------------------------------------------

  private fun loadKeyStore(failureCode: String): KeyStore =
    keystoreCall(failureCode, "Android Keystore is not available") {
      KeyStore.getInstance(ANDROID_KEYSTORE).apply { load(null) }
    }

  private fun containsAlias(keyStore: KeyStore, storeAlias: String, failureCode: String): Boolean =
    keystoreCall(failureCode, "Could not query the Keystore") { keyStore.containsAlias(storeAlias) }

  /** The private key handle (not the key material: Keystore keys cannot be exported) or `E_KEY_NOT_FOUND`. */
  private fun privateKey(keyStore: KeyStore, storeAlias: String, failureCode: String): PrivateKey {
    val key = keystoreCall(failureCode, "Could not read the key") { keyStore.getKey(storeAlias, null) }
    return key as? PrivateKey ?: throw failure(ErrorCodes.KEY_NOT_FOUND, "No key with that alias")
  }

  private fun keyInfo(key: PrivateKey, failureCode: String): KeyInfo =
    keystoreCall(failureCode, "Could not read the key properties") {
      KeyFactory.getInstance(key.algorithm, ANDROID_KEYSTORE).getKeySpec(key, KeyInfo::class.java)
    }

  private fun publicKeyJwk(keyStore: KeyStore, storeAlias: String, failureCode: String): Map<String, String> {
    val certificate = keystoreCall(failureCode, "Could not read the public key") { keyStore.getCertificate(storeAlias) }
      ?: throw failure(ErrorCodes.KEY_NOT_FOUND, "No key with that alias")
    val publicKey = certificate.publicKey as? ECPublicKey ?: throw failure(failureCode, "The key is not an EC key")
    return try {
      EcJwk.fromPublicKey(publicKey)
    } catch (ignored: IllegalArgumentException) {
      throw failure(failureCode, "The public key is not a valid P-256 key")
    }
  }

  private fun deleteQuietly(storeAlias: String) {
    try {
      val keyStore = KeyStore.getInstance(ANDROID_KEYSTORE).apply { load(null) }
      if (keyStore.containsAlias(storeAlias)) keyStore.deleteEntry(storeAlias)
    } catch (ignored: Exception) {
      // Best effort: the caller is already reporting a failure.
    }
  }

  private fun isStrongBoxUnavailable(error: Throwable): Boolean =
    Build.VERSION.SDK_INT >= Build.VERSION_CODES.P && StrongBoxCompat.isUnavailable(error)

  companion object {
    const val ANDROID_KEYSTORE = "AndroidKeyStore"
    private const val TAG = "JornadaDeviceKeys"
    private const val CURVE = "secp256r1"
    private const val SIGN_ALGORITHM = "SHA256withECDSA"
    private const val PREHASH_SIGN_ALGORITHM = "NONEwithECDSA"

    /** OID of the Key Attestation extension (`KeyDescription`), present in the leaf of an attested key. */
    private const val KEY_ATTESTATION_OID = "1.3.6.1.4.1.11129.2.1.17"

    /**
     * Whether keys are created with `DIGEST_NONE` besides `DIGEST_SHA256`, which is what `signDigest` needs.
     *
     * SUPUESTO: true ONLY during the spike, to measure per tier whether prehashed signing works.
     *
     * BEFORE BLK-F1 this MUST be set to false unless ADR-021 adopts `signDigest` (production signs with `sign`, which
     * only needs `DIGEST_SHA256`): `DIGEST_NONE` widens the authorization list of every new key, and therefore of
     * its Key Attestation, beyond what production uses (least privilege; the server would see digest NONE in the
     * attestation). With false, new keys only carry `DIGEST_SHA256` and `signDigest` answers `E_UNSUPPORTED`. The same
     * warning is in `docs/android-notes.md` (section 6) and in the reuse table of the package README.
     */
    const val ENABLE_PREHASH_SIGNING = true

    /**
     * Maps what `KeyInfo` says to the three Android levels of the contract. API 31+ reads `securityLevel`; before that,
     * `isInsideSecureHardware` only distinguishes hardware from software, so [createdInStrongBox] (known only inside
     * `generateKey`) is what tells StrongBox apart from the TEE.
     */
    fun levelOf(info: KeyInfo, createdInStrongBox: Boolean): KeyStorageLevel {
      @Suppress("DEPRECATION")
      val insideSecureHardware = info.isInsideSecureHardware
      if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
        return when (info.securityLevel) {
          KeyProperties.SECURITY_LEVEL_STRONGBOX -> KeyStorageLevel.STRONG_BOX
          // SECURITY_LEVEL_UNKNOWN_SECURE: in secure hardware, tier unknown; "TEE" understates rather than overstates.
          KeyProperties.SECURITY_LEVEL_TRUSTED_ENVIRONMENT, KeyProperties.SECURITY_LEVEL_UNKNOWN_SECURE -> KeyStorageLevel.TEE
          KeyProperties.SECURITY_LEVEL_SOFTWARE -> KeyStorageLevel.SOFTWARE
          else -> if (insideSecureHardware) KeyStorageLevel.TEE else KeyStorageLevel.SOFTWARE // SECURITY_LEVEL_UNKNOWN
        }
      }
      return when {
        !insideSecureHardware -> KeyStorageLevel.SOFTWARE
        createdInStrongBox -> KeyStorageLevel.STRONG_BOX
        else -> KeyStorageLevel.TEE
      }
    }
  }
}

/**
 * Runs a Keystore call and turns whatever it throws into a [DeviceKeysFailure] with [code] and a message that has the
 * exception class names and numeric codes only (the framework's own messages are not copied).
 */
internal inline fun <T> keystoreCall(code: String, what: String, block: () -> T): T =
  try {
    block()
  } catch (error: DeviceKeysFailure) {
    throw error
  } catch (error: Exception) {
    throw failure(code, "$what: ${describeFailure(error)}")
  }

/**
 * Describes an exception for a message or a log line without copying its text: the class names of the cause chain
 * and, on API 33+, the numeric code and the transient flag of Android's `KeyStoreException`.
 */
internal fun describeFailure(error: Throwable?): String {
  if (error == null) return "unknown error"
  val parts = ArrayList<String>(3)
  var current: Throwable? = error
  while (current != null && parts.size < 3) {
    val name = current.javaClass.simpleName.ifEmpty { "Throwable" }
    parts.add(if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) name + KeyStoreErrorCompat.suffix(current) else name)
    current = current.cause
  }
  return parts.joinToString(" <- ")
}

/** `StrongBoxUnavailableException` and `setIsStrongBoxBacked` exist from API 28: kept out of the main class on purpose. */
@RequiresApi(Build.VERSION_CODES.P)
private object StrongBoxCompat {
  fun enable(builder: KeyGenParameterSpec.Builder): KeyGenParameterSpec.Builder = builder.setIsStrongBoxBacked(true)

  fun isUnavailable(error: Throwable): Boolean = error is StrongBoxUnavailableException
}

/** `android.security.KeyStoreException` exists from API 33. */
@RequiresApi(Build.VERSION_CODES.TIRAMISU)
private object KeyStoreErrorCompat {
  fun suffix(error: Throwable): String =
    if (error is android.security.KeyStoreException) {
      "(code=${error.numericErrorCode}${if (error.isTransientFailure) ", transient" else ""})"
    } else {
      ""
    }
}
