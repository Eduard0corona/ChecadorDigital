package com.jornada.devicekeys

/**
 * Structural check of an ECDSA P-256 signature in DER (ASN.1 `SEQUENCE { INTEGER r, INTEGER s }`, X9.62 / RFC 3279).
 *
 * The signature format of the project is DER, never IEEE P1363 (07 section 4.3, BLK-F0-002). Android Keystore returns
 * DER from `Signature.sign()` natively; this check is the last line of defence so that a device or provider that
 * misbehaves can never hand a 64-byte P1363 value to the server. It mirrors `parseDerEcdsaSignature` in `src/der.ts`
 * (the TypeScript layer repeats the check on the result): only the canonical DER of a P-256 signature passes (short-form
 * lengths, minimal positive INTEGERs, r and s of 1 to 32 bytes once the sign byte is removed, no trailing bytes).
 *
 * It does NOT verify the signature mathematically.
 */
internal object DerEcdsa {
  private const val SEQUENCE_TAG = 0x30
  private const val INTEGER_TAG = 0x02
  private const val SCALAR_BYTES = 32

  fun isCanonicalP256Signature(der: ByteArray): Boolean {
    if (der.size < 8 || unsigned(der[0]) != SEQUENCE_TAG) return false
    val contentLength = unsigned(der[1])
    if (contentLength >= 0x80 || 2 + contentLength != der.size) return false
    val rEnd = integerEnd(der, 2) ?: return false
    val sEnd = integerEnd(der, rEnd) ?: return false
    return sEnd == der.size
  }

  /** Returns the offset just after the INTEGER that starts at [offset], or null when it is not a valid P-256 scalar. */
  private fun integerEnd(der: ByteArray, offset: Int): Int? {
    if (offset + 2 > der.size || unsigned(der[offset]) != INTEGER_TAG) return null
    val length = unsigned(der[offset + 1])
    if (length == 0 || length > SCALAR_BYTES + 1) return null
    val start = offset + 2
    val end = start + length
    if (end > der.size) return null
    val first = unsigned(der[start])
    if (first and 0x80 != 0) return null // negative
    if (length > 1 && first == 0 && unsigned(der[start + 1]) and 0x80 == 0) return null // not minimal
    val valueLength = if (first == 0) length - 1 else length
    if (valueLength == 0 || valueLength > SCALAR_BYTES) return null // zero, or does not fit in 256 bits
    return end
  }

  private fun unsigned(value: Byte): Int = value.toInt() and 0xFF
}
