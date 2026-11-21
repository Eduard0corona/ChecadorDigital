package com.jornada.devicekeys

import java.lang.reflect.Modifier
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

/** The error codes are a closed list shared with `src/errors.ts` (`NATIVE_ERROR_CODES`) and with the Swift module. */
class ErrorCodesTest {
  /** The strings of the contract, exactly as `NATIVE_ERROR_CODES` lists them (10 codes). */
  private val contract = setOf(
    "E_INVALID_ARGUMENT",
    "E_KEY_NOT_FOUND",
    "E_NO_SECURE_HARDWARE",
    "E_UNSUPPORTED",
    "E_UNSUPPORTED_PLATFORM",
    "E_ATTESTATION_FAILED",
    "E_INTEGRITY_FAILED",
    "E_SIGN_FAILED",
    "E_KEY_GENERATION_FAILED",
    "E_KEYSTORE_FAILURE",
  )

  private fun declaredCodes(): List<String> =
    ErrorCodes::class.java.declaredFields
      .filter { Modifier.isStatic(it.modifiers) && it.type == String::class.java }
      .map { field ->
        field.isAccessible = true
        field.get(null) as String
      }

  @Test
  fun theModuleDeclaresExactlyTheTenCodesOfTheContract() {
    val declared = declaredCodes()
    assertEquals("a code was added or removed without updating the contract", 10, declared.size)
    assertEquals(contract, declared.toSet())
  }

  @Test
  fun theKeystoreFailureCodeIsTheCommonCodeOfBothPlatforms() {
    assertEquals("E_KEYSTORE_FAILURE", ErrorCodes.KEYSTORE_FAILURE)
    // The code of the previous revision is gone: nothing may reject with a code outside the contract.
    assertFalse(declaredCodes().any { it.startsWith("ERR_") })
  }

  @Test
  fun aFailureOfTheModuleKeepsItsOwnCode() {
    val original = failure(ErrorCodes.KEY_NOT_FOUND, "No key with that alias")
    // Whatever the fallback is, a failure that already has a code is passed through untouched.
    for (fallback in contract) {
      assertSame(original, unexpectedFailure(original, fallback))
    }
  }

  @Test
  fun anUnexpectedExceptionBecomesTheCodeOfTheOperationThatWasRunning() {
    // The fallback decides the code: key operations answer E_KEYSTORE_FAILURE, sign E_SIGN_FAILED, and so on.
    for (fallback in listOf(
      ErrorCodes.KEYSTORE_FAILURE,
      ErrorCodes.SIGN_FAILED,
      ErrorCodes.KEY_GENERATION_FAILED,
      ErrorCodes.ATTESTATION_FAILED,
      ErrorCodes.INTEGRITY_FAILED,
      ErrorCodes.UNSUPPORTED,
    )) {
      val failure = unexpectedFailure(IllegalStateException("boom"), fallback)
      assertEquals(fallback, failure.code)
      assertTrue(failure.code in contract)
    }
  }

  @Test
  fun theMessageOfAnUnexpectedExceptionNeverCopiesItsText() {
    val failure = unexpectedFailure(IllegalStateException("SECRET-TEXT-FROM-A-FRAMEWORK"), ErrorCodes.KEYSTORE_FAILURE)
    assertFalse(failure.message!!.contains("SECRET-TEXT"))
    assertTrue(failure.message!!.contains("IllegalStateException"))
  }
}
