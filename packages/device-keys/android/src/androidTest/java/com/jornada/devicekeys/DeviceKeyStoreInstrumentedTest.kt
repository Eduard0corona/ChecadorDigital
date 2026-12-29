package com.jornada.devicekeys

import android.security.keystore.KeyInfo
import android.security.keystore.KeyProperties
import android.util.Base64
import android.util.Log
import java.io.ByteArrayInputStream
import java.security.AlgorithmParameters
import java.security.KeyFactory
import java.security.KeyStore
import java.security.PrivateKey
import java.security.SecureRandom
import java.security.Signature
import java.security.cert.CertificateFactory
import java.security.cert.X509Certificate
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECParameterSpec
import java.security.spec.ECPoint
import java.security.spec.ECPublicKeySpec
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

/**
 * Optional on-device checks of [DeviceKeyStore] (BLK-F0-002 SPIKE). They talk to the real Android Keystore, so they
 * run on a phone or an emulator, NOT on the JVM: `./gradlew :jornada-device-keys:connectedDebugAndroidTest` from the
 * `android/` folder of an app that has the module linked (the project name is the npm name without the scope).
 *
 * The primary evidence of the spike comes from the harness (the JavaScript layer on a real phone); these tests only
 * give the same answers faster and without JavaScript. What the spike must learn is printed to logcat with the tag
 * `JornadaDeviceKeysTest`: `adb logcat -s JornadaDeviceKeysTest`. Nothing sensitive is logged (levels, booleans and
 * counts; never keys, signatures or certificates).
 *
 * On an emulator without secure hardware the level is `Software`: the tests still pass, and the log says so. That is
 * NOT evidence of StrongBox, TEE or attestation against a Google root.
 */
class DeviceKeyStoreInstrumentedTest {
  private val store = DeviceKeyStore()
  private val created = mutableListOf<String>()
  private val message = "jornada-envelope-test".toByteArray(Charsets.UTF_8)

  @After
  fun deleteTestKeys() {
    created.forEach { store.deleteKey(it) }
  }

  private fun newAlias(): String = "spike-test-${System.nanoTime()}".also { created += it }

  private fun verifies(jwk: Map<String, String>, data: ByteArray, derSignature: ByteArray): Boolean {
    val params = AlgorithmParameters.getInstance("EC").apply { init(ECGenParameterSpec("secp256r1")) }
      .getParameterSpec(ECParameterSpec::class.java)
    val point = ECPoint(
      java.math.BigInteger(1, Base64Codec.decodeUrl(jwk.getValue("x"))),
      java.math.BigInteger(1, Base64Codec.decodeUrl(jwk.getValue("y"))),
    )
    val publicKey = KeyFactory.getInstance("EC").generatePublic(ECPublicKeySpec(point, params))
    return Signature.getInstance("SHA256withECDSA").run {
      initVerify(publicKey)
      update(data)
      verify(derSignature)
    }
  }

  private fun log(text: String) = Log.i(TAG, text)

  @Test
  fun generateReturnsAValidKeyAndIsIdempotent() {
    val alias = newAlias()
    val first = store.generateKey(alias, attestationChallenge = null, preferStrongBox = true, requireHardware = false)
    log("generateKey: level=${first.level.wire}, sdk=${android.os.Build.VERSION.SDK_INT}")
    assertTrue(first.created)
    assertEquals(setOf("kty", "crv", "x", "y"), first.publicKeyJwk.keys)
    assertEquals(32, Base64Codec.decodeUrl(first.publicKeyJwk.getValue("x")).size)
    assertEquals(32, Base64Codec.decodeUrl(first.publicKeyJwk.getValue("y")).size)

    val second = store.generateKey(alias, attestationChallenge = null, preferStrongBox = true, requireHardware = false)
    assertFalse(second.created)
    assertEquals(first.publicKeyJwk, second.publicKeyJwk)
    assertTrue(store.hasKey(alias))
    assertEquals(first.publicKeyJwk, store.getPublicKeyJwk(alias))
    // Before API 31, KeyInfo cannot tell StrongBox from the TEE, so only compare when it can.
    if (android.os.Build.VERSION.SDK_INT >= 31 || first.level != KeyStorageLevel.STRONG_BOX) {
      assertEquals(first.level, second.level)
      assertEquals(first.level, store.getKeyStorageLevel(alias))
    }
  }

  @Test
  fun theSignatureIsDerAndVerifiesWithTheExportedPublicKeyOnly() {
    val alias = newAlias()
    val generated = store.generateKey(alias, null, preferStrongBox = true, requireHardware = false)
    val der = store.sign(alias, message)
    assertTrue(DerEcdsa.isCanonicalP256Signature(der))
    assertTrue(verifies(generated.publicKeyJwk, message, der))
    assertFalse(verifies(generated.publicKeyJwk, message + byteArrayOf(0), der))
  }

  @Test
  fun theKeyAuthorizesSha256OnlySoNoPrecomputedDigestCanBeSigned() {
    // ADR-021 §2 (least privilege): sign(message) is the only signing path and the Keystore hashes once, so the key must
    // not carry DIGEST_NONE in its authorizations (nor, therefore, in its Key Attestation).
    val alias = newAlias()
    val generated = store.generateKey(alias, null, preferStrongBox = true, requireHardware = false)
    val keyStore = KeyStore.getInstance(DeviceKeyStore.ANDROID_KEYSTORE).apply { load(null) }
    val key = keyStore.getKey(Arguments.storeAlias(alias), null) as PrivateKey
    val info = KeyFactory.getInstance(key.algorithm, DeviceKeyStore.ANDROID_KEYSTORE).getKeySpec(key, KeyInfo::class.java)
    assertArrayEquals(arrayOf(KeyProperties.DIGEST_SHA256), info.digests)
    log("digests: level=${generated.level.wire}, digests=${info.digests.joinToString()}")
  }

  @Test
  fun requireHardwareNeverLeavesASoftwareKeyBehind() {
    val probe = newAlias()
    val level = store.generateKey(probe, null, preferStrongBox = true, requireHardware = false).level
    store.deleteKey(probe)
    val strict = newAlias()
    if (level == KeyStorageLevel.SOFTWARE) {
      try {
        store.generateKey(strict, null, preferStrongBox = true, requireHardware = true)
        fail("requireHardware must reject on a device with only software key storage")
      } catch (failure: DeviceKeysFailure) {
        assertEquals(ErrorCodes.NO_SECURE_HARDWARE, failure.code)
      }
      assertFalse("the rejected key must not exist", store.hasKey(strict))
    } else {
      assertTrue(store.generateKey(strict, null, preferStrongBox = true, requireHardware = true).created)
    }
    log("requireHardware: deviceLevel=${level.wire}")
  }

  @Test
  fun theAttestationChainCarriesTheChallengeAndAKeyWithoutChallengeIsRejected() {
    val challenge = ByteArray(32).also { SecureRandom().nextBytes(it) }
    val attested = newAlias()
    store.generateKey(attested, challenge, preferStrongBox = true, requireHardware = false)
    val chain = store.getKeyAttestation(attested)
    assertTrue(chain.isNotEmpty())
    val factory = CertificateFactory.getInstance("X.509")
    val leaf = factory.generateCertificate(ByteArrayInputStream(Base64.decode(chain.first(), Base64.DEFAULT))) as X509Certificate
    val extension = leaf.getExtensionValue("1.3.6.1.4.1.11129.2.1.17")
    assertNotNull("the leaf must carry the Key Attestation extension", extension)
    assertTrue("the challenge must be inside the extension", indexOf(extension!!, challenge) >= 0)
    log("attestation: chainLength=${chain.size} (a Google root is checked by the server, not here)")

    val plain = newAlias()
    store.generateKey(plain, null, preferStrongBox = true, requireHardware = false)
    try {
      store.getKeyAttestation(plain)
      fail("a key created without a challenge has no attestation")
    } catch (failure: DeviceKeysFailure) {
      assertEquals(ErrorCodes.ATTESTATION_FAILED, failure.code)
    }
  }

  @Test
  fun deleteIsIdempotentAndMissingKeysAreReported() {
    val alias = newAlias()
    store.generateKey(alias, null, preferStrongBox = false, requireHardware = false)
    store.deleteKey(alias)
    store.deleteKey(alias)
    assertFalse(store.hasKey(alias))
    for (call in listOf<() -> Any?>({ store.getPublicKeyJwk(alias) }, { store.sign(alias, message) }, { store.getKeyStorageLevel(alias) })) {
      try {
        call()
        fail("a missing key must be reported")
      } catch (failure: DeviceKeysFailure) {
        assertEquals(ErrorCodes.KEY_NOT_FOUND, failure.code)
      }
    }
  }

  @Test
  fun aBase64UrlRoundTripOfTheJwkCoordinatesIsStable() {
    val alias = newAlias()
    val jwk = store.generateKey(alias, null, preferStrongBox = false, requireHardware = false).publicKeyJwk
    for (coordinate in listOf("x", "y")) {
      val bytes = Base64Codec.decodeUrl(jwk.getValue(coordinate))
      assertArrayEquals(bytes, Base64Codec.decodeUrl(Base64Codec.encodeUrl(bytes)))
    }
  }

  private fun indexOf(haystack: ByteArray, needle: ByteArray): Int {
    outer@ for (start in 0..haystack.size - needle.size) {
      for (offset in needle.indices) {
        if (haystack[start + offset] != needle[offset]) continue@outer
      }
      return start
    }
    return -1
  }

  private companion object {
    const val TAG = "JornadaDeviceKeysTest"
  }
}
