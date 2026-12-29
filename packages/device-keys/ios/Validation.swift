// Validation of what comes into the module from JavaScript.
//
// `src/validation.ts` already checks the same things before calling native code, so a wrong value normally never gets
// here. It is repeated natively on purpose: the native module is the last line before Keychain and the Secure Enclave,
// it must reject in the same way when it is called by something other than the TypeScript wrappers (the example
// harness, a test), and the limits are part of the contract. Keep both sides in sync.
//
// Messages name the argument and never include its value.

import Foundation

/// Options of `generateKey` after validation.
struct GenerateKeyOptions: Equatable {
  /// Reject with `E_NO_SECURE_HARDWARE` instead of creating a software key.
  let requireHardware: Bool
  /// Android only (StrongBox before TEE). Accepted so both platforms take the same options; ignored on iOS.
  let preferStrongBox: Bool
}

enum Validation {
  /// Sanity cap for one message to sign (the punch envelope is about 1 KB). Same value as `MAX_SIGN_MESSAGE_BYTES`.
  static let maxSignMessageBytes = 1_048_576
  /// SUPUESTO: 128 bytes, the limit of the Android attestation challenge, copied from `src/validation.ts` so that both
  /// platforms accept the same options. It has no effect on iOS (Key Attestation is Android only).
  static let maxAttestationChallengeBytes = 128
  /// Size of a SHA-256 digest and of an App Attest `clientDataHash`.
  static let sha256ByteCount = 32
  /// App Attest key identifiers are opaque text; `src/validation.ts` accepts 1 to 256 characters.
  static let maxKeyIdLength = 256

  static func invalidArgument(_ message: String) -> DeviceKeysFailure {
    return DeviceKeysFailure(.invalidArgument, message)
  }

  /// Aliases are 1 to 64 characters of `[A-Za-z0-9._-]` that start with a letter or a digit (the same pattern as
  /// `src/validation.ts`): safe inside a Keychain account name and an Android Keystore alias.
  static func requireAlias(_ alias: String) throws {
    let bytes = Array(alias.utf8)
    let message =
      "alias must be 1 to 64 characters of letters, digits, \".\", \"_\" or \"-\", starting with a letter or digit"
    guard (1...64).contains(bytes.count), isAsciiAlphanumeric(bytes[0]) else {
      throw invalidArgument(message)
    }
    for byte in bytes where !(isAsciiAlphanumeric(byte) || byte == 0x2E || byte == 0x5F || byte == 0x2D) {
      throw invalidArgument(message)
    }
  }

  /// Strict base64url whose decoded size is within the given bounds.
  static func decodeBase64Url(
    _ value: String, name: String, exact: Int? = nil, min: Int? = nil, max: Int? = nil
  ) throws -> Data {
    guard let data = Base64Url.decode(value) else {
      throw invalidArgument("\(name) must be strict base64url without padding")
    }
    if let exact = exact, data.count != exact {
      throw invalidArgument("\(name) must decode to exactly \(exact) bytes")
    }
    if let min = min, data.count < min {
      throw invalidArgument("\(name) must decode to at least \(min) bytes")
    }
    if let max = max, data.count > max {
      throw invalidArgument("\(name) must decode to at most \(max) bytes")
    }
    return data
  }

  static func requireKeyId(_ keyId: String) throws {
    guard !keyId.isEmpty, keyId.count <= maxKeyIdLength else {
      throw invalidArgument("keyId must be a non-empty string of at most \(maxKeyIdLength) characters")
    }
  }

  /// Parses the `options` object of `generateKey`. Unknown options are rejected, like `src/validation.ts` does.
  static func parseGenerateKeyOptions(_ options: [String: Any]) throws -> GenerateKeyOptions {
    let known: Set<String> = ["attestationChallenge", "preferStrongBox", "requireHardware"]
    for name in options.keys where !known.contains(name) {
      throw invalidArgument("options contains an option that is not known")
    }
    let preferStrongBox = try optionalBool(options, "preferStrongBox", defaultValue: true)
    let requireHardware = try optionalBool(options, "requireHardware", defaultValue: false)
    if let raw = options["attestationChallenge"], !(raw is NSNull) {
      guard let text = raw as? String else {
        throw invalidArgument("options.attestationChallenge must be a base64url string")
      }
      // Validated for parity with Android; the value is not used on iOS.
      _ = try decodeBase64Url(
        text, name: "options.attestationChallenge", min: 1, max: maxAttestationChallengeBytes)
    }
    return GenerateKeyOptions(requireHardware: requireHardware, preferStrongBox: preferStrongBox)
  }

  private static func optionalBool(_ options: [String: Any], _ name: String, defaultValue: Bool) throws -> Bool {
    guard let raw = options[name], !(raw is NSNull) else {
      return defaultValue
    }
    guard let value = raw as? Bool else {
      throw invalidArgument("options.\(name) must be a boolean")
    }
    return value
  }

  private static func isAsciiAlphanumeric(_ byte: UInt8) -> Bool {
    switch byte {
    case 0x41...0x5A, 0x61...0x7A, 0x30...0x39:
      return true
    default:
      return false
    }
  }
}
