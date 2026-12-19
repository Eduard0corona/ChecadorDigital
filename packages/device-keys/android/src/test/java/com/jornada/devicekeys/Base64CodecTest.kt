package com.jornada.devicekeys

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Test

class Base64CodecTest {
  private fun ascii(text: String): ByteArray = text.toByteArray(Charsets.US_ASCII)

  @Test
  fun encodesTheRfc4648Vectors() {
    val cases = mapOf(
      "" to "",
      "f" to "Zg",
      "fo" to "Zm8",
      "foo" to "Zm9v",
      "foob" to "Zm9vYg",
      "fooba" to "Zm9vYmE",
      "foobar" to "Zm9vYmFy",
    )
    for ((plain, expected) in cases) {
      assertEquals(expected, Base64Codec.encodeUrl(ascii(plain)))
      assertArrayEquals(ascii(plain), Base64Codec.decodeUrl(expected))
    }
  }

  @Test
  fun usesTheUrlAlphabetWithoutPaddingForUrlAndTheStandardOneWithPaddingForStandard() {
    val bytes = byteArrayOf(0xfb.toByte(), 0xff.toByte())
    assertEquals("-_8", Base64Codec.encodeUrl(bytes))
    assertEquals("+/8=", Base64Codec.encodeStandard(bytes))
    assertEquals("Zg==", Base64Codec.encodeStandard(ascii("f")))
    assertEquals("Zm8=", Base64Codec.encodeStandard(ascii("fo")))
    assertEquals("Zm9v", Base64Codec.encodeStandard(ascii("foo")))
  }

  @Test
  fun roundTripsEveryLengthAndEveryByteValue() {
    for (size in 0..300) {
      val bytes = ByteArray(size) { index -> (index * 31 + size).toByte() }
      assertArrayEquals(bytes, Base64Codec.decodeUrl(Base64Codec.encodeUrl(bytes)))
    }
    val all = ByteArray(256) { it.toByte() }
    assertArrayEquals(all, Base64Codec.decodeUrl(Base64Codec.encodeUrl(all)))
  }

  @Test
  fun rejectsEverythingThatIsNotCanonicalBase64UrlWithoutPadding() {
    val invalid = listOf(
      "Zg==", // padding
      "Zm8=", // padding
      "Z", // length 1 modulo 4
      "Zm9vY", // length 1 modulo 4
      "Zh", // non-zero bits in the unused tail
      "Zm9", // 'Zm9' tail bits are not zero: 9 = 001001 -> last 2 bits "01"
      "+/8", // standard alphabet
      "Zm 9v", // whitespace
      "Zm9v\n", // line break
      "Zm9v!", // outside the alphabet
      "é", // non-ASCII
    )
    for (text in invalid) {
      assertThrows("'$text' must be rejected", IllegalArgumentException::class.java) { Base64Codec.decodeUrl(text) }
    }
  }
}
