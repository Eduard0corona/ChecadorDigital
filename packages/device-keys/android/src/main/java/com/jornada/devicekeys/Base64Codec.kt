package com.jornada.devicekeys

/**
 * Base64 for the wire format of the module, in pure Kotlin on purpose:
 * - `android.util.Base64` is lenient when decoding (it accepts padding, line breaks and non-canonical tails) and does
 *   not exist in JVM unit tests;
 * - `java.util.Base64` needs API 26 and the module supports API 24.
 *
 * Every binary value of the contract travels as base64url WITHOUT padding (RFC 4648 section 5), except the Key
 * Attestation certificates, which are standard base64 WITH padding (the form `Certificate.getEncoded()` is shipped in).
 */
internal object Base64Codec {
  private const val URL_ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"
  private const val STANDARD_ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"

  fun encodeUrl(bytes: ByteArray): String = encode(bytes, URL_ALPHABET, padded = false)

  fun encodeStandard(bytes: ByteArray): String = encode(bytes, STANDARD_ALPHABET, padded = true)

  /**
   * Strict decoder of base64url without padding, the same rules as `decodeBase64Url` in `src/base64url.ts`: only
   * `A-Z a-z 0-9 - _`, no padding, no whitespace, a length that is not 1 modulo 4, and zero bits in the unused tail
   * (so every byte string has exactly one valid encoding).
   *
   * @throws IllegalArgumentException when [text] is not canonical base64url.
   */
  fun decodeUrl(text: String): ByteArray {
    val remainder = text.length % 4
    require(remainder != 1) { "Invalid base64url length" }
    val size = text.length / 4 * 3 + when (remainder) {
      0 -> 0
      2 -> 1
      else -> 2
    }
    val out = ByteArray(size)
    var written = 0
    var accumulator = 0
    var bits = 0
    for (character in text) {
      val value = urlValue(character)
      require(value >= 0) { "Invalid base64url character" }
      accumulator = (accumulator shl 6) or value
      bits += 6
      if (bits >= 8) {
        bits -= 8
        out[written++] = ((accumulator shr bits) and 0xFF).toByte()
        accumulator = accumulator and ((1 shl bits) - 1)
      }
    }
    require(accumulator == 0) { "Non-canonical base64url" }
    check(written == size)
    return out
  }

  private fun urlValue(character: Char): Int = when (character) {
    in 'A'..'Z' -> character - 'A'
    in 'a'..'z' -> character - 'a' + 26
    in '0'..'9' -> character - '0' + 52
    '-' -> 62
    '_' -> 63
    else -> -1
  }

  private fun encode(bytes: ByteArray, alphabet: String, padded: Boolean): String {
    val out = StringBuilder((bytes.size + 2) / 3 * 4)
    var index = 0
    while (index + 2 < bytes.size) {
      val block = (unsigned(bytes[index]) shl 16) or (unsigned(bytes[index + 1]) shl 8) or unsigned(bytes[index + 2])
      out.append(alphabet[(block shr 18) and 63])
      out.append(alphabet[(block shr 12) and 63])
      out.append(alphabet[(block shr 6) and 63])
      out.append(alphabet[block and 63])
      index += 3
    }
    when (bytes.size - index) {
      1 -> {
        val block = unsigned(bytes[index]) shl 16
        out.append(alphabet[(block shr 18) and 63])
        out.append(alphabet[(block shr 12) and 63])
        if (padded) out.append("==")
      }
      2 -> {
        val block = (unsigned(bytes[index]) shl 16) or (unsigned(bytes[index + 1]) shl 8)
        out.append(alphabet[(block shr 18) and 63])
        out.append(alphabet[(block shr 12) and 63])
        out.append(alphabet[(block shr 6) and 63])
        if (padded) out.append('=')
      }
    }
    return out.toString()
  }

  private fun unsigned(value: Byte): Int = value.toInt() and 0xFF
}
