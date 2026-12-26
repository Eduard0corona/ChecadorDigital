package com.jornada.devicekeys

import java.math.BigInteger
import java.security.KeyFactory
import java.security.KeyPairGenerator
import java.security.Signature
import java.security.interfaces.ECPublicKey
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECPoint
import java.security.spec.ECPublicKeySpec
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Checks the DER check and the JWK conversion against the JVM's own EC implementation (the JDK produces DER from
 * `SHA256withECDSA` and P1363 from `SHA256withECDSAinP1363Format`, like Android Keystore and .NET respectively).
 */
class DerEcdsaAndJwkTest {
  private val message = "jornada-envelope".toByteArray(Charsets.UTF_8)

  private fun newKeyPair() = KeyPairGenerator.getInstance("EC").apply { initialize(ECGenParameterSpec("secp256r1")) }.generateKeyPair()

  private fun sign(algorithm: String, privateKey: java.security.PrivateKey): ByteArray =
    Signature.getInstance(algorithm).run {
      initSign(privateKey)
      update(message)
      sign()
    }

  @Test
  fun acceptsTheDerOfARealSignatureAndRejectsItsP1363Form() {
    val pair = newKeyPair()
    repeat(200) {
      assertTrue(DerEcdsa.isCanonicalP256Signature(sign("SHA256withECDSA", pair.private)))
      val p1363 = sign("SHA256withECDSAinP1363Format", pair.private)
      assertEquals(64, p1363.size)
      assertFalse(DerEcdsa.isCanonicalP256Signature(p1363))
    }
  }

  @Test
  fun rejectsMalformedDer() {
    val good = sign("SHA256withECDSA", newKeyPair().private)
    assertTrue(DerEcdsa.isCanonicalP256Signature(good))
    assertFalse("empty", DerEcdsa.isCanonicalP256Signature(ByteArray(0)))
    assertFalse("truncated", DerEcdsa.isCanonicalP256Signature(good.copyOf(good.size - 1)))
    assertFalse("trailing byte", DerEcdsa.isCanonicalP256Signature(good + byteArrayOf(0)))
    assertFalse("wrong outer tag", DerEcdsa.isCanonicalP256Signature(good.copyOf().also { it[0] = 0x31 }))
    assertFalse("wrong INTEGER tag", DerEcdsa.isCanonicalP256Signature(good.copyOf().also { it[2] = 0x04 }))
    // Each vector below breaks exactly one rule; s = 1 is valid in all of them.
    // r = 0x80 0x01 without a sign byte: a negative INTEGER
    assertFalse(DerEcdsa.isCanonicalP256Signature(byteArrayOf(0x30, 0x07, 0x02, 0x02, 0x80.toByte(), 0x01, 0x02, 0x01, 0x01)))
    // r = 00 01: not minimally encoded
    assertFalse(DerEcdsa.isCanonicalP256Signature(byteArrayOf(0x30, 0x07, 0x02, 0x02, 0x00, 0x01, 0x02, 0x01, 0x01)))
    // r = 0: zero is not a valid scalar
    assertFalse(DerEcdsa.isCanonicalP256Signature(byteArrayOf(0x30, 0x06, 0x02, 0x01, 0x00, 0x02, 0x01, 0x01)))
    // r of 34 bytes: does not fit in 256 bits
    assertFalse(DerEcdsa.isCanonicalP256Signature(byteArrayOf(0x30, 0x27, 0x02, 0x22) + ByteArray(34) { 0x01 } + byteArrayOf(0x02, 0x01, 0x01)))
    // minimal r = 1, s = 1: a well-formed (if cryptographically absurd) signature is accepted
    assertTrue(DerEcdsa.isCanonicalP256Signature(byteArrayOf(0x30, 0x06, 0x02, 0x01, 0x01, 0x02, 0x01, 0x01)))
    // long-form SEQUENCE length is never valid for P-256
    assertFalse(DerEcdsa.isCanonicalP256Signature(byteArrayOf(0x30, 0x81.toByte(), 0x06, 0x02, 0x01, 0x01, 0x02, 0x01, 0x01)))
  }

  @Test
  fun jwkCoordinatesAre32BytesAndRebuildAKeyThatVerifiesTheSignature() {
    repeat(50) {
      val pair = newKeyPair()
      val jwk = EcJwk.fromPublicKey(pair.public as ECPublicKey)
      assertEquals(setOf("kty", "crv", "x", "y"), jwk.keys)
      assertEquals("EC", jwk["kty"])
      assertEquals("P-256", jwk["crv"])
      val x = Base64Codec.decodeUrl(jwk.getValue("x"))
      val y = Base64Codec.decodeUrl(jwk.getValue("y"))
      assertEquals(32, x.size)
      assertEquals(32, y.size)

      val params = (pair.public as ECPublicKey).params
      val rebuilt = KeyFactory.getInstance("EC").generatePublic(ECPublicKeySpec(ECPoint(BigInteger(1, x), BigInteger(1, y)), params))
      val der = sign("SHA256withECDSA", pair.private)
      val verifier = Signature.getInstance("SHA256withECDSA").apply {
        initVerify(rebuilt)
        update(message)
      }
      assertTrue(verifier.verify(der))
    }
  }

  @Test
  fun toFixedLengthPadsOnTheLeftAndStripsTheSignByte() {
    assertArrayEquals(ByteArray(32).also { it[31] = 1 }, EcJwk.toFixedLength(BigInteger.ONE, 32))
    assertArrayEquals(ByteArray(32), EcJwk.toFixedLength(BigInteger.ZERO, 32))
    // 32 bytes whose top bit is set: BigInteger.toByteArray() returns 33 bytes with a leading 0x00.
    val highBit = ByteArray(32) { 0xff.toByte() }
    assertEquals(33, BigInteger(1, highBit).toByteArray().size)
    assertArrayEquals(highBit, EcJwk.toFixedLength(BigInteger(1, highBit), 32))
    // 31 significant bytes
    val short = ByteArray(31) { 0x7f }
    assertArrayEquals(byteArrayOf(0) + short, EcJwk.toFixedLength(BigInteger(1, short), 32))
    assertThrows(IllegalArgumentException::class.java) { EcJwk.toFixedLength(BigInteger.ONE.shiftLeft(256), 32) }
    assertThrows(IllegalArgumentException::class.java) { EcJwk.toFixedLength(BigInteger.valueOf(-1), 32) }
  }
}
