#if canImport(CryptoKit)
  import CryptoKit
#else
  import Crypto
#endif
import Foundation
import XCTest

@testable import JornadaDeviceKeysCore

/// ECDSA P-256 primitives of the module: DER signatures (never P1363), the JWK, and the prehashed digest. They use the
/// software key; the Secure Enclave key goes through the same protocol but needs a device (see docs/ios-notes.md).
final class EcdsaSigningTests: XCTestCase {
  private func publicKey(of key: SoftwareSigningKey) throws -> P256.Signing.PublicKey {
    return try P256.Signing.PublicKey(x963Representation: key.publicKeyX963)
  }

  func testSignatureIsCanonicalDerAndVerifiesOverTheUtf8MessageWithSha256() throws {
    let key = SoftwareSigningKey()
    let verifier = try publicKey(of: key)
    let message = Data(#"{"clientPunchId":"0193f2a9-0000-7000-8000-000000000001","deviceSeq":311,"v":1}"#.utf8)
    let der = try key.signature(message: message)
    XCTAssertTrue(DerSignature.isCanonicalP256(der))
    XCTAssertNotEqual(der.count, 64, "a 64-byte result would be P1363")
    let signature = try P256.Signing.ECDSASignature(derRepresentation: der)
    XCTAssertTrue(verifier.isValidSignature(signature, for: message))
    // ES256 means the message is hashed with SHA-256: verifying the digest of the same bytes must also succeed.
    XCTAssertTrue(verifier.isValidSignature(signature, for: SHA256.hash(data: message)))
  }

  func testAlteredMessageDoesNotVerify() throws {
    let key = SoftwareSigningKey()
    let verifier = try publicKey(of: key)
    let message = Data("original".utf8)
    let signature = try P256.Signing.ECDSASignature(derRepresentation: try key.signature(message: message))
    XCTAssertFalse(verifier.isValidSignature(signature, for: Data("0riginal".utf8)))
  }

  func testAnotherKeyDoesNotVerify() throws {
    let signer = SoftwareSigningKey()
    let other = try publicKey(of: SoftwareSigningKey())
    let message = Data("original".utf8)
    let signature = try P256.Signing.ECDSASignature(derRepresentation: try signer.signature(message: message))
    XCTAssertFalse(other.isValidSignature(signature, for: message))
  }

  /// r and s have a variable length (a high bit adds a leading 0x00; small values are shorter): sign many times so that
  /// the guard sees all the shapes, and each one must still verify.
  func testManySignaturesAreCanonicalDerAndVerify() throws {
    let key = SoftwareSigningKey()
    let verifier = try publicKey(of: key)
    var lengths = Set<Int>()
    for index in 0..<400 {
      let message = Data("message \(index)".utf8)
      let der = try key.signature(message: message)
      lengths.insert(der.count)
      XCTAssertTrue(DerSignature.isCanonicalP256(der), "signature \(index)")
      XCTAssertTrue(
        verifier.isValidSignature(try P256.Signing.ECDSASignature(derRepresentation: der), for: message))
    }
    XCTAssertGreaterThan(lengths.count, 1, "the signatures should not all have the same length")
  }

  func testPrehashedDigestSignatureVerifiesAgainstTheSha256OfTheMessage() throws {
    let key = SoftwareSigningKey()
    let verifier = try publicKey(of: key)
    let message = Data("a message that was hashed in JavaScript".utf8)
    let digestBytes = Data(SHA256.hash(data: message))
    let digest = try XCTUnwrap(PrehashedSha256Digest(digestBytes))
    let der = try key.signature(prehashed: digest)
    XCTAssertTrue(DerSignature.isCanonicalP256(der))
    let signature = try P256.Signing.ECDSASignature(derRepresentation: der)
    // The prehashed path and the message path are the same ES256 signature scheme.
    XCTAssertTrue(verifier.isValidSignature(signature, for: message))
    XCTAssertTrue(verifier.isValidSignature(signature, for: SHA256.hash(data: message)))
  }

  func testPrehashedDigestRequiresExactly32Bytes() {
    XCTAssertNil(PrehashedSha256Digest(Data(repeating: 0, count: 31)))
    XCTAssertNil(PrehashedSha256Digest(Data(repeating: 0, count: 33)))
    XCTAssertNil(PrehashedSha256Digest(Data()))
    XCTAssertNotNil(PrehashedSha256Digest(Data(repeating: 0, count: 32)))
  }

  func testPrehashedDigestDoesNotPrintItsBytes() throws {
    let digest = try XCTUnwrap(PrehashedSha256Digest(Data(repeating: 0xAB, count: 32)))
    XCTAssertFalse(digest.description.lowercased().contains("ab"))
    XCTAssertFalse("\(digest)".lowercased().contains("abab"))
  }

  func testSoftwareKeyRoundTripsThroughItsRawRepresentation() throws {
    let key = SoftwareSigningKey()
    let restored = try SoftwareSigningKey(rawRepresentation: key.rawRepresentation)
    XCTAssertEqual(restored.publicKeyX963, key.publicKeyX963)
    XCTAssertEqual(restored.storageLevel, .software)
    XCTAssertEqual(key.rawRepresentation.count, 32)
  }

  func testSoftwareKeyRejectsInvalidRawRepresentation() {
    XCTAssertThrowsError(try SoftwareSigningKey(rawRepresentation: Data(repeating: 0, count: 32)))
    XCTAssertThrowsError(try SoftwareSigningKey(rawRepresentation: Data(repeating: 1, count: 31)))
  }

  // MARK: - JWK

  func testJwkHasExactlyFourMembersAndRebuildsTheX963Point() throws {
    let key = SoftwareSigningKey()
    let jwk = try PublicKeyEncoding.jwk(fromX963: key.publicKeyX963, failureCode: .keystoreFailure)
    XCTAssertEqual(Set(jwk.keys), ["kty", "crv", "x", "y"])
    XCTAssertEqual(jwk["kty"], "EC")
    XCTAssertEqual(jwk["crv"], "P-256")
    let x = try XCTUnwrap(Base64Url.decode(try XCTUnwrap(jwk["x"])))
    let y = try XCTUnwrap(Base64Url.decode(try XCTUnwrap(jwk["y"])))
    XCTAssertEqual(x.count, 32)
    XCTAssertEqual(y.count, 32)
    XCTAssertEqual(Data([0x04]) + x + y, key.publicKeyX963)
  }

  func testJwkCoordinatesKeepLeadingZeros() throws {
    // x and y must be 32 bytes even when the value has leading zero bytes.
    var point = Data([0x04])
    point += Data(repeating: 0x00, count: 31) + Data([0x01])
    point += Data(repeating: 0x00, count: 30) + Data([0x02, 0x03])
    let jwk = try PublicKeyEncoding.jwk(fromX963: point, failureCode: .keystoreFailure)
    XCTAssertEqual(Base64Url.decode(try XCTUnwrap(jwk["x"]))?.count, 32)
    XCTAssertEqual(Base64Url.decode(try XCTUnwrap(jwk["y"]))?.count, 32)
  }

  func testJwkRejectsAnythingThatIsNotAnUncompressedPoint() {
    let invalid: [Data] = [
      Data(repeating: 0x04, count: 64),
      Data([0x03]) + Data(repeating: 1, count: 64),
      Data([0x02]) + Data(repeating: 1, count: 32),
      Data(),
    ]
    for point in invalid {
      XCTAssertThrowsError(try PublicKeyEncoding.jwk(fromX963: point, failureCode: .keystoreFailure)) { error in
        XCTAssertEqual((error as? DeviceKeysFailure)?.code, .keystoreFailure)
      }
    }
  }

  /// `getPublicKeyJwk` reports an unusable stored key as `E_KEYSTORE_FAILURE`; `generateKey` as `E_KEY_GENERATION_FAILED`;
  /// neither as `E_SIGN_FAILED`: the code is the one of the operation that asks.
  func testJwkFailureCarriesTheCodeOfTheOperation() {
    for code in [DeviceKeysErrorCode.keystoreFailure, .keyGenerationFailed] {
      XCTAssertThrowsError(try PublicKeyEncoding.jwk(fromX963: Data(), failureCode: code)) { error in
        XCTAssertEqual((error as? DeviceKeysFailure)?.code, code)
      }
    }
  }

  // MARK: - DER guard

  func testDerGuardAcceptsTheSmallestAndTheLargestShapes() {
    // r = 1, s = 1.
    XCTAssertTrue(DerSignature.isCanonicalP256(Data([0x30, 0x06, 0x02, 0x01, 0x01, 0x02, 0x01, 0x01])))
    // r and s with the high bit set: a leading 0x00 makes them positive (33 bytes each).
    let big = Data([0x02, 0x21, 0x00]) + Data(repeating: 0xFF, count: 32)
    XCTAssertTrue(DerSignature.isCanonicalP256(Data([0x30, 0x46]) + big + big))
  }

  func testDerGuardRejectsRawP1363() {
    // A raw r || s signature is 64 bytes with no ASN.1 structure.
    XCTAssertFalse(DerSignature.isCanonicalP256(Data(repeating: 0x11, count: 64)))
    XCTAssertFalse(DerSignature.isCanonicalP256(Data(repeating: 0xFF, count: 64)))
  }

  func testDerGuardRejectsMalformedSignatures() throws {
    let valid = try SoftwareSigningKey().signature(message: Data("x".utf8))
    XCTAssertTrue(DerSignature.isCanonicalP256(valid))
    XCTAssertFalse(DerSignature.isCanonicalP256(valid.dropLast()), "truncated")
    XCTAssertFalse(DerSignature.isCanonicalP256(valid + Data([0x00])), "trailing byte")
    XCTAssertFalse(DerSignature.isCanonicalP256(Data()), "empty")
    XCTAssertFalse(DerSignature.isCanonicalP256(Data([0x30, 0x00])), "empty sequence")
    // Long-form length (0x81 0x46) is not canonical for a P-256 signature.
    let big = Data([0x02, 0x21, 0x00]) + Data(repeating: 0xFF, count: 32)
    XCTAssertFalse(DerSignature.isCanonicalP256(Data([0x30, 0x81, 0x46]) + big + big))
    // Not a SEQUENCE.
    XCTAssertFalse(DerSignature.isCanonicalP256(Data([0x31, 0x06, 0x02, 0x01, 0x01, 0x02, 0x01, 0x01])))
    // r is not an INTEGER.
    XCTAssertFalse(DerSignature.isCanonicalP256(Data([0x30, 0x06, 0x04, 0x01, 0x01, 0x02, 0x01, 0x01])))
    // Negative r (high bit set without a leading 0x00).
    XCTAssertFalse(DerSignature.isCanonicalP256(Data([0x30, 0x06, 0x02, 0x01, 0x80, 0x02, 0x01, 0x01])))
    // Zero.
    XCTAssertFalse(DerSignature.isCanonicalP256(Data([0x30, 0x06, 0x02, 0x01, 0x00, 0x02, 0x01, 0x01])))
    // Not minimal: a leading 0x00 that is not needed.
    XCTAssertFalse(DerSignature.isCanonicalP256(Data([0x30, 0x08, 0x02, 0x02, 0x00, 0x01, 0x02, 0x02, 0x00, 0x01])))
    // INTEGER longer than 33 bytes.
    let tooBig = Data([0x02, 0x22, 0x01]) + Data(repeating: 0x01, count: 33)
    XCTAssertFalse(DerSignature.isCanonicalP256(Data([0x30, 0x48]) + tooBig + Data([0x02, 0x01, 0x01])))
    // Declared INTEGER length runs past the end.
    XCTAssertFalse(DerSignature.isCanonicalP256(Data([0x30, 0x06, 0x02, 0x05, 0x01, 0x02, 0x01, 0x01])))
  }
}
