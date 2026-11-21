package com.jornada.devicekeys

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test

class ArgumentsTest {
  private fun assertInvalid(block: () -> Unit) {
    val error = assertThrows(DeviceKeysFailure::class.java) { block() }
    assertEquals(ErrorCodes.INVALID_ARGUMENT, error.code)
  }

  @Test
  fun aliasesGetTheKeystorePrefixOfTheContract() {
    assertEquals("jornada.devicekey.device-signing", Arguments.storeAlias("device-signing"))
    assertEquals("jornada.devicekey.Z9._-b", Arguments.storeAlias("Z9._-b"))
    assertEquals("jornada.devicekey." + "a".repeat(64), Arguments.storeAlias("a".repeat(64)))
  }

  @Test
  fun rejectsAliasesOutsideTheSharedPattern() {
    for (alias in listOf("", "a".repeat(65), "-a", ".a", "_a", "a b", "a/b", "a\n", "ñ", "jornada.devicekey.x\u0000")) {
      assertInvalid { Arguments.storeAlias(alias) }
    }
  }

  @Test
  fun theErrorMessageNeverContainsTheAlias() {
    val secretAlias = "bad alias with spaces"
    val error = assertThrows(DeviceKeysFailure::class.java) { Arguments.storeAlias(secretAlias) }
    assertEquals(false, error.message!!.contains(secretAlias))
  }

  @Test
  fun decodesBase64UrlArgumentsAndChecksTheirSize() {
    assertArrayEquals(byteArrayOf(1, 2, 3), Arguments.bytes("AQID", "x", exact = 3))
    assertInvalid { Arguments.bytes("AQID", "x", exact = 4) }
    assertInvalid { Arguments.bytes("AQID", "x", min = 4) }
    assertInvalid { Arguments.bytes("AQID", "x", max = 2) }
    assertInvalid { Arguments.bytes("AQI=", "x") } // padding
    assertInvalid { Arguments.bytes("A", "x") }
    assertInvalid { Arguments.bytes("", "x", min = 1) }
    assertArrayEquals(ByteArray(0), Arguments.bytes("", "x"))
  }

  @Test
  fun anOversizedArgumentIsRejectedBeforeItIsDecoded() {
    val huge = "A".repeat(Arguments.MAX_SIGN_MESSAGE_BYTES * 2)
    assertInvalid { Arguments.bytes(huge, "m", max = Arguments.MAX_SIGN_MESSAGE_BYTES) }
    val limit = ByteArray(Arguments.MAX_SIGN_MESSAGE_BYTES)
    val atLimit = Base64Codec.encodeUrl(limit)
    assertEquals(limit.size, Arguments.bytes(atLimit, "m", max = Arguments.MAX_SIGN_MESSAGE_BYTES).size)
  }

  @Test
  fun signRejectsAnEmptyMessageAndAcceptsTheLimits() {
    // Parity with src/validation.ts (min: 1) and with the Swift module.
    assertInvalid { Arguments.signMessage("") }
    assertArrayEquals(byteArrayOf(7), Arguments.signMessage(Base64Codec.encodeUrl(byteArrayOf(7))))
    val atLimit = ByteArray(Arguments.MAX_SIGN_MESSAGE_BYTES)
    assertEquals(atLimit.size, Arguments.signMessage(Base64Codec.encodeUrl(atLimit)).size)
    assertInvalid { Arguments.signMessage(Base64Codec.encodeUrl(ByteArray(Arguments.MAX_SIGN_MESSAGE_BYTES + 1))) }
    assertInvalid { Arguments.signMessage("AQI=") } // padding
  }

  @Test
  fun signDigestNeedsExactly32Bytes() {
    assertEquals(32, Arguments.sha256Digest(Base64Codec.encodeUrl(ByteArray(32))).size)
    assertInvalid { Arguments.sha256Digest("") }
    assertInvalid { Arguments.sha256Digest(Base64Codec.encodeUrl(ByteArray(31))) }
    assertInvalid { Arguments.sha256Digest(Base64Codec.encodeUrl(ByteArray(33))) }
  }

  @Test
  fun generateKeyOptionsDefaultsWhenThereAreNone() {
    for (options in listOf<Map<String, Any?>?>(null, emptyMap())) {
      val parsed = Arguments.generateKeyOptions(options)
      assertEquals(true, parsed.preferStrongBox)
      assertEquals(false, parsed.requireHardware)
      assertEquals(null, parsed.attestationChallenge)
    }
  }

  @Test
  fun generateKeyOptionsReadsBooleansAndTreatsNullAsAbsent() {
    val parsed = Arguments.generateKeyOptions(mapOf("preferStrongBox" to false, "requireHardware" to true))
    assertEquals(false, parsed.preferStrongBox)
    assertEquals(true, parsed.requireHardware)
    val nulls = Arguments.generateKeyOptions(
      mapOf("preferStrongBox" to null, "requireHardware" to null, "attestationChallenge" to null),
    )
    assertEquals(true, nulls.preferStrongBox)
    assertEquals(false, nulls.requireHardware)
    assertEquals(null, nulls.attestationChallenge)
  }

  @Test
  fun generateKeyOptionsRejectsUnknownOptions() {
    // Parity with src/validation.ts and Swift: an option that is not known is E_INVALID_ARGUMENT, not ignored.
    assertInvalid { Arguments.generateKeyOptions(mapOf("strongBox" to true)) }
    assertInvalid { Arguments.generateKeyOptions(mapOf("requireHardware" to true, "extra" to 1.0)) }
  }

  @Test
  fun theErrorOfAnUnknownOptionNeverContainsItsName() {
    val error = assertThrows(DeviceKeysFailure::class.java) {
      Arguments.generateKeyOptions(mapOf("SECRET-OPTION-NAME" to true))
    }
    assertEquals(false, error.message!!.contains("SECRET-OPTION-NAME"))
  }

  @Test
  fun generateKeyOptionsRejectsWrongTypes() {
    assertInvalid { Arguments.generateKeyOptions(mapOf("requireHardware" to "yes")) }
    assertInvalid { Arguments.generateKeyOptions(mapOf("requireHardware" to 1.0)) }
    assertInvalid { Arguments.generateKeyOptions(mapOf("preferStrongBox" to "no")) }
    assertInvalid { Arguments.generateKeyOptions(mapOf("attestationChallenge" to 42.0)) }
    assertInvalid { Arguments.generateKeyOptions(mapOf("attestationChallenge" to true)) }
  }

  @Test
  fun theAttestationChallengeIsDecodedAndBounded() {
    val challenge32 = ByteArray(32) { it.toByte() }
    val parsed = Arguments.generateKeyOptions(mapOf("attestationChallenge" to Base64Codec.encodeUrl(challenge32)))
    assertArrayEquals(challenge32, parsed.attestationChallenge)
    val atLimit = Base64Codec.encodeUrl(ByteArray(Arguments.MAX_ATTESTATION_CHALLENGE_BYTES) { 1 })
    assertEquals(
      Arguments.MAX_ATTESTATION_CHALLENGE_BYTES,
      Arguments.generateKeyOptions(mapOf("attestationChallenge" to atLimit)).attestationChallenge!!.size,
    )
    val tooLong = Base64Codec.encodeUrl(ByteArray(Arguments.MAX_ATTESTATION_CHALLENGE_BYTES + 1) { 1 })
    assertInvalid { Arguments.generateKeyOptions(mapOf("attestationChallenge" to tooLong)) }
    assertInvalid { Arguments.generateKeyOptions(mapOf("attestationChallenge" to "")) }
    assertInvalid { Arguments.generateKeyOptions(mapOf("attestationChallenge" to "not base64url!")) }
  }

  @Test
  fun cloudProjectNumberIsAPositiveDecimalLong() {
    assertEquals(123456789012L, Arguments.cloudProjectNumber("123456789012"))
    assertEquals(Long.MAX_VALUE, Arguments.cloudProjectNumber("9223372036854775807"))
    for (text in listOf("", "0", "-1", "12a", " 1", "9223372036854775808", "99999999999999999999", "１２３")) {
      assertInvalid { Arguments.cloudProjectNumber(text) }
    }
  }

  @Test
  fun requestHashIsNonEmptyTextOfAtMost500BytesInUtf8() {
    assertEquals("abc", Arguments.requestHash("abc"))
    assertEquals(500, Arguments.requestHash("a".repeat(500)).length)
    assertInvalid { Arguments.requestHash("") }
    assertInvalid { Arguments.requestHash("a".repeat(501)) }
    // 250 two-byte characters = 500 bytes: accepted; one more is 502 bytes.
    assertEquals(250, Arguments.requestHash("é".repeat(250)).length)
    assertInvalid { Arguments.requestHash("é".repeat(251)) }
  }
}
