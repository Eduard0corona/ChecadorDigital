import Foundation
import XCTest

@testable import JornadaDeviceKeysCore

/// Strict base64url (RFC 4648 section 5, no padding): the encoding of every binary value of the module contract.
final class Base64UrlTests: XCTestCase {
  // RFC 4648 section 10 test vectors, without padding.
  func testRfc4648Vectors() {
    let vectors: [(String, String)] = [
      ("", ""),
      ("f", "Zg"),
      ("fo", "Zm8"),
      ("foo", "Zm9v"),
      ("foob", "Zm9vYg"),
      ("fooba", "Zm9vYmE"),
      ("foobar", "Zm9vYmFy"),
    ]
    for (plain, encoded) in vectors {
      XCTAssertEqual(Base64Url.encode(Data(plain.utf8)), encoded, "encode \(plain)")
      XCTAssertEqual(Base64Url.decode(encoded), Data(plain.utf8), "decode \(encoded)")
    }
  }

  func testUsesTheUrlSafeAlphabet() {
    // 0xFB 0xFF encodes to "+/8" in standard base64.
    let bytes = Data([0xFB, 0xFF])
    XCTAssertEqual(Base64Url.encode(bytes), "-_8")
    XCTAssertEqual(Base64Url.decode("-_8"), bytes)
    XCTAssertNil(Base64Url.decode("+/8"))
  }

  func testRoundTripsEveryLengthFromZeroTo300() {
    var data = Data()
    for length in 0...300 {
      XCTAssertEqual(Base64Url.decode(Base64Url.encode(data)), data, "length \(length)")
      data.append(UInt8(truncatingIfNeeded: length &* 37 &+ 11))
    }
  }

  func testRejectsPadding() {
    XCTAssertNil(Base64Url.decode("Zg=="))
    XCTAssertNil(Base64Url.decode("Zm8="))
  }

  func testRejectsCharactersOutsideTheAlphabet() {
    for text in ["Zm9v ", " Zm9v", "Zm9v\n", "Zm 9v", "Zm9v!", "Zm9\u{00E9}", "Zm9v\u{0000}"] {
      XCTAssertNil(Base64Url.decode(text), "text \(text.debugDescription)")
    }
  }

  func testRejectsImpossibleLengths() {
    // 4n+1 characters cannot come from any byte string.
    XCTAssertNil(Base64Url.decode("Z"))
    XCTAssertNil(Base64Url.decode("Zm9vY"))
  }

  func testRejectsNonCanonicalTrailingBits() {
    // "Zg" is the canonical text of "f"; "Zh" has the same decoded byte but non-zero unused bits.
    XCTAssertEqual(Base64Url.decode("Zg"), Data("f".utf8))
    XCTAssertNil(Base64Url.decode("Zh"))
    // Same for a 3-character group: "Zm9" would carry two unused bits, they must be zero.
    XCTAssertNil(Base64Url.decode("Zm9"))
    XCTAssertEqual(Base64Url.decode("Zm8"), Data("fo".utf8))
  }
}
