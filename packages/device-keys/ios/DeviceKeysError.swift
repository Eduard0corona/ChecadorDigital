// Error model of the native module (BLK-F0-002).
//
// The contract (shared with the Kotlin side and with `src/errors.ts`) is a closed list of 10 exact error codes. Pure Swift
// on purpose: no ExpoModulesCore here, so this file is compiled by the SwiftPM target in `Package.swift` as well. The
// bridge to Expo's `Exception` lives in `JornadaDeviceKeysModule.swift`.
//
// Messages NEVER carry key material, tokens, hashes, keyIds or personal data. Only constants, argument NAMES, status
// numbers and enum case names go into a message.

import Foundation

/// Codes that the module may reject with. The raw values are the exact strings of the contract.
enum DeviceKeysErrorCode: String, CaseIterable {
  case invalidArgument = "E_INVALID_ARGUMENT"
  case keyNotFound = "E_KEY_NOT_FOUND"
  case noSecureHardware = "E_NO_SECURE_HARDWARE"
  case unsupported = "E_UNSUPPORTED"
  case unsupportedPlatform = "E_UNSUPPORTED_PLATFORM"
  case attestationFailed = "E_ATTESTATION_FAILED"
  case integrityFailed = "E_INTEGRITY_FAILED"
  case signFailed = "E_SIGN_FAILED"
  case keyGenerationFailed = "E_KEY_GENERATION_FAILED"
  /// The platform key store (the Keychain here, the Android Keystore on Android) failed to query, read or delete a
  /// key: `hasKey`, `deleteKey`, `getPublicKeyJwk` and `getKeyStorageLevel`. It is NOT used by `sign` and
  /// `signDigest` (`signFailed`) nor by `generateKey` (`keyGenerationFailed`), which keep their own codes even when the
  /// Keychain is the cause. A Keychain that is locked until the first unlock after boot
  /// (`errSecInteractionNotAllowed`, OSStatus -25308) is a `keystoreFailure` in the four queries, never `signFailed`.
  case keystoreFailure = "E_KEYSTORE_FAILURE"
}

/// A failure with a contract code and a message that is safe to show and to log.
struct DeviceKeysFailure: Error, Equatable {
  let code: DeviceKeysErrorCode
  let message: String

  init(_ code: DeviceKeysErrorCode, _ message: String) {
    self.code = code
    self.message = message
  }
}

enum ErrorDiagnostics {
  /// A short, non-sensitive summary of a system error: the error domain and its numeric code. It deliberately omits the
  /// localized description and the user info, which are free text produced by the OS.
  static func describe(_ error: Error) -> String {
    let nsError = error as NSError
    return "\(nsError.domain)#\(nsError.code)"
  }

  /// A Security framework status as text for a message ("OSStatus -25300").
  static func describe(status: Int32) -> String {
    return "OSStatus \(status)"
  }

  /// `errSecInteractionNotAllowed`: the Keychain item is not available yet, which with `AfterFirstUnlock` accessibility
  /// means the device has not been unlocked since it booted. Written as a number so this file stays platform independent.
  static let keychainLockedStatus: Int32 = -25308

  /// The failure of a Keychain call: `what` is a fixed text ("Keychain read failed"), `code` the code of the operation
  /// that was running. The message only has the status number (and a fixed hint for the locked Keychain), never an
  /// alias, a key or the system's own text.
  static func keychainFailure(_ what: String, status: Int32, code: DeviceKeysErrorCode) -> DeviceKeysFailure {
    let hint = status == keychainLockedStatus ? ": the Keychain is locked until the first unlock after boot" : ""
    return DeviceKeysFailure(code, "\(what) (\(describe(status: status))\(hint))")
  }
}
