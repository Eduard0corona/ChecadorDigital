// ECDSA P-256 signing primitives of the module, independent of where the private key lives.
//
// Everything here uses only the CryptoKit API that is also provided by swift-crypto (`import Crypto`), so the file can
// be compiled and tested on Linux (see `Package.swift`). The Secure Enclave and Keychain parts are in
// `DeviceKeyStore.swift`, which needs Apple platforms.
//
// Signature format: ECDSA P-256 with SHA-256, DER (ASN.1 `SEQUENCE { INTEGER r, INTEGER s }`, X9.62 / RFC 3279), the
// format fixed by BLK-F0-002 and by 07-api.md section 4.3. `derRepresentation` is the only representation used; the
// raw 64-byte P1363 form never leaves this module.

#if canImport(CryptoKit)
  import CryptoKit
#else
  import Crypto
#endif
import Foundation

/// Where the private key lives. iOS only knows two places; `StrongBox` and `TEE` are Android.
enum KeyStorageLevel: String {
  case secureEnclave = "SecureEnclave"
  case software = "Software"
}

/// A SHA-256 digest of 32 bytes that was computed outside of CryptoKit.
///
/// CryptoKit's own `SHA256Digest` has no public initializer, and `signature(for:)` takes any `Digest`. This type exists
/// only for the EXPERIMENTAL `signDigest`, which signs a digest that JavaScript already computed. The description never
/// prints the bytes.
struct PrehashedSha256Digest: Digest {
  static var byteCount: Int { return 32 }

  private let bytes: [UInt8]

  /// `nil` unless `data` is exactly 32 bytes.
  init?(_ data: Data) {
    guard data.count == PrehashedSha256Digest.byteCount else {
      return nil
    }
    self.bytes = [UInt8](data)
  }

  func withUnsafeBytes<R>(_ body: (UnsafeRawBufferPointer) throws -> R) rethrows -> R {
    return try bytes.withUnsafeBytes(body)
  }

  func makeIterator() -> IndexingIterator<[UInt8]> {
    return bytes.makeIterator()
  }

  var description: String {
    return "PrehashedSha256Digest(32 bytes)"
  }
}

/// A non-exportable P-256 signing key. The private part is never exposed by this protocol.
protocol DeviceSigningKey {
  var storageLevel: KeyStorageLevel { get }
  /// ANSI X9.63 uncompressed public key: `0x04 || X (32 bytes) || Y (32 bytes)`.
  var publicKeyX963: Data { get }
  /// ES256 over `message` (CryptoKit hashes it with SHA-256). Returns the signature as DER.
  func signature(message: Data) throws -> Data
  /// ECDSA over a SHA-256 digest that was already computed. Returns the signature as DER. EXPERIMENTAL.
  func signature(prehashed: PrehashedSha256Digest) throws -> Data
}

/// A key held in software: the `WeakKeyStorage` path (05 section 6.1, 08 RR-12), used when the device has no Secure
/// Enclave (simulator, old devices). The 32 raw bytes are stored in the Keychain by `DeviceKeyStore`; they never reach
/// JavaScript.
struct SoftwareSigningKey: DeviceSigningKey {
  private let privateKey: P256.Signing.PrivateKey

  /// A new random key.
  init() {
    self.privateKey = P256.Signing.PrivateKey()
  }

  /// Restores a key from the bytes that `rawRepresentation` returned. Throws if they are not a valid P-256 scalar.
  init(rawRepresentation: Data) throws {
    self.privateKey = try P256.Signing.PrivateKey(rawRepresentation: rawRepresentation)
  }

  /// For persistence by the Keychain wrapper only. Never return this to JavaScript.
  var rawRepresentation: Data {
    return privateKey.rawRepresentation
  }

  var storageLevel: KeyStorageLevel {
    return .software
  }

  var publicKeyX963: Data {
    return privateKey.publicKey.x963Representation
  }

  func signature(message: Data) throws -> Data {
    return try privateKey.signature(for: message).derRepresentation
  }

  func signature(prehashed: PrehashedSha256Digest) throws -> Data {
    return try privateKey.signature(for: prehashed).derRepresentation
  }
}

enum PublicKeyEncoding {
  /// The JWK of an uncompressed P-256 public key: exactly `kty`, `crv`, `x` and `y` (32 bytes each, base64url).
  /// `failureCode` is the code of the operation that asks (`keystoreFailure` for `getPublicKeyJwk`, `keyGenerationFailed`
  /// for `generateKey`) when the stored key does not produce a valid point.
  static func jwk(fromX963 x963: Data, failureCode: DeviceKeysErrorCode) throws -> [String: String] {
    // Rebase the indices: a `Data` slice does not start at zero.
    let bytes = [UInt8](x963)
    guard bytes.count == 65, bytes[0] == 0x04 else {
      throw DeviceKeysFailure(failureCode, "The public key is not an uncompressed P-256 point")
    }
    return [
      "kty": "EC",
      "crv": "P-256",
      "x": Base64Url.encode(Data(bytes[1..<33])),
      "y": Base64Url.encode(Data(bytes[33..<65])),
    ]
  }
}

enum DerSignature {
  /// `true` only for the canonical DER of an ECDSA P-256 signature: a short-form `SEQUENCE` with two minimal positive
  /// `INTEGER`s of at most 32 significant bytes and no trailing bytes. The same rules as `src/der.ts`. It rejects a raw
  /// 64-byte P1363 signature, which is what the module must never return.
  static func isCanonicalP256(_ der: Data) -> Bool {
    let bytes = [UInt8](der)
    guard bytes.count >= 8, bytes[0] == 0x30, bytes[1] < 0x80, 2 + Int(bytes[1]) == bytes.count else {
      return false
    }
    guard let afterR = integerEnd(bytes, from: 2) else {
      return false
    }
    return integerEnd(bytes, from: afterR) == bytes.count
  }

  /// The end offset of the `INTEGER` that starts at `offset`, or `nil` if it is not valid for a P-256 scalar.
  private static func integerEnd(_ bytes: [UInt8], from offset: Int) -> Int? {
    guard offset + 2 <= bytes.count, bytes[offset] == 0x02 else {
      return nil
    }
    let length = Int(bytes[offset + 1])
    guard length >= 1, length <= 33 else {
      return nil
    }
    let start = offset + 2
    let end = start + length
    guard end <= bytes.count else {
      return nil
    }
    let first = bytes[start]
    guard first & 0x80 == 0 else {
      return nil  // negative
    }
    if length > 1, first == 0, bytes[start + 1] & 0x80 == 0 {
      return nil  // not minimal
    }
    let significant = first == 0 ? length - 1 : length
    guard significant >= 1, significant <= 32 else {
      return nil  // zero, or does not fit in 256 bits
    }
    return end
  }
}
