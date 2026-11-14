// Strict base64url without padding (RFC 4648 section 5), the encoding of every binary value in the module contract.
//
// Strict means the same thing as `src/base64url.ts`: only the URL-safe alphabet, no padding, no whitespace, a length
// that is possible for some byte string, and the canonical form (the unused trailing bits are zero), so that one byte
// string has exactly one text.

import Foundation

enum Base64Url {
  static func encode(_ data: Data) -> String {
    return data.base64EncodedString()
      .replacingOccurrences(of: "+", with: "-")
      .replacingOccurrences(of: "/", with: "_")
      .replacingOccurrences(of: "=", with: "")
  }

  /// Decodes `text`, or returns `nil` when it is not strict, canonical base64url. The empty string decodes to empty data.
  static func decode(_ text: String) -> Data? {
    let bytes = Array(text.utf8)
    // A base64 text has 4n, 4n+2 or 4n+3 characters; 4n+1 cannot come from any byte string.
    if bytes.count % 4 == 1 {
      return nil
    }
    for byte in bytes where !isUrlSafeAlphabet(byte) {
      return nil
    }
    var standard =
      text
      .replacingOccurrences(of: "-", with: "+")
      .replacingOccurrences(of: "_", with: "/")
    standard += String(repeating: "=", count: (4 - bytes.count % 4) % 4)
    guard let data = Data(base64Encoded: standard) else {
      return nil
    }
    // Canonical form: re-encoding must give the same text (rejects non-zero trailing bits).
    guard encode(data) == text else {
      return nil
    }
    return data
  }

  private static func isUrlSafeAlphabet(_ byte: UInt8) -> Bool {
    switch byte {
    case 0x41...0x5A, 0x61...0x7A, 0x30...0x39, 0x2D, 0x5F:  // A-Z a-z 0-9 - _
      return true
    default:
      return false
    }
  }
}
