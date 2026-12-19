package com.jornada.devicekeys

import java.math.BigInteger
import java.security.interfaces.ECPublicKey
import java.security.spec.ECPoint

/**
 * Public key as a JWK (RFC 7517 and 7518 section 6.2.1): exactly `kty`, `crv`, `x` and `y`, where `x` and `y` are the
 * 32-byte big-endian coordinates, left-padded with zeros, in base64url without padding. A JWK with a shorter
 * coordinate (the usual bug when going through `BigInteger.toByteArray()`) would verify nowhere.
 */
internal object EcJwk {
  const val COORDINATE_BYTES = 32

  fun fromPublicKey(key: ECPublicKey): Map<String, String> {
    require(key.params.curve.field.fieldSize == 256) { "Not a P-256 public key" }
    val point = key.w
    require(point != ECPoint.POINT_INFINITY) { "Public key is the point at infinity" }
    return mapOf(
      "kty" to "EC",
      "crv" to "P-256",
      "x" to Base64Codec.encodeUrl(toFixedLength(point.affineX, COORDINATE_BYTES)),
      "y" to Base64Codec.encodeUrl(toFixedLength(point.affineY, COORDINATE_BYTES)),
    )
  }

  /**
   * Big-endian magnitude of [value] in exactly [size] bytes, left-padded with zeros. [BigInteger.toByteArray] returns
   * the two's complement form: it can start with a sign byte (0x00) and it has no padding to a fixed size.
   *
   * @throws IllegalArgumentException when [value] is negative or does not fit.
   */
  fun toFixedLength(value: BigInteger, size: Int): ByteArray {
    require(value.signum() >= 0) { "Coordinate is negative" }
    val raw = value.toByteArray()
    var start = 0
    while (start < raw.size - 1 && raw[start] == 0.toByte()) start++
    val length = raw.size - start
    require(length <= size) { "Coordinate does not fit in $size bytes" }
    val out = ByteArray(size)
    System.arraycopy(raw, start, out, size - length, length)
    return out
  }
}
