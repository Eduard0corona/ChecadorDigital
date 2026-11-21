// Expo module `JornadaDeviceKeys` for iOS (BLK-F0-002): the bridge between JavaScript and the Swift implementation.
//
// This file only declares the module (name, functions, queues) and converts failures into Expo exceptions whose `code`
// is exactly one of the contract codes. The logic is in `DeviceKeysOperations.swift` and what it calls. The contract
// (names, arguments, results, base64url without padding, error codes) is the one in `src/types.ts`.
//
// Execution:
// - Key operations (Keychain, CryptoKit, Secure Enclave) are synchronous calls that can take tens or hundreds of
//   milliseconds (creating a Secure Enclave key). They run on ONE private serial queue so they are ordered, and never
//   block the JavaScript thread or Expo's shared default queue.
// - App Attest operations use Swift concurrency (`async`): `attestKey` waits for Apple's servers.
//
// The functions that only exist on Android (`getKeyAttestation`, `requestIntegrityToken`) reject with
// `E_UNSUPPORTED_PLATFORM`.

import ExpoModulesCore
import Foundation

// The `fallback` code of `guarded` is the code of the function that is running, so that an error nobody expected still
// leaves with a code of the contract: `generateKey` `E_KEY_GENERATION_FAILED`; `sign` and `signDigest` `E_SIGN_FAILED`;
// `hasKey`, `deleteKey`, `getPublicKeyJwk` and `getKeyStorageLevel` `E_KEYSTORE_FAILURE`; App Attest
// `E_ATTESTATION_FAILED`; the clock `E_UNSUPPORTED`. The module never rejects with a code outside the contract.

/// An Expo exception with an exact contract code. The `reason` is the failure message, which is free of key material,
/// tokens and personal data by construction (see `DeviceKeysError.swift`).
internal final class DeviceKeysException: Exception, @unchecked Sendable {
  init(_ failure: DeviceKeysFailure, file: String = #fileID, line: UInt = #line, function: String = #function) {
    super.init(
      name: "DeviceKeysException", description: failure.message, code: failure.code.rawValue, file: file, line: line,
      function: function)
  }
}

private enum DeviceKeysQueues {
  /// All key operations, in order.
  static let keys = DispatchQueue(label: "mx.jornada.devicekeys.keys", qos: .userInitiated)
}

/// Runs `body` and converts any failure into a `DeviceKeysException`. A failure that is not a `DeviceKeysFailure`
/// becomes `fallback` with a message that only names the error domain and code, never the system's free text.
private func guarded<T>(_ fallback: DeviceKeysErrorCode, _ body: () throws -> T) throws -> T {
  do {
    return try body()
  } catch let failure as DeviceKeysFailure {
    throw DeviceKeysException(failure)
  } catch {
    throw DeviceKeysException(
      DeviceKeysFailure(fallback, "Unexpected failure (\(ErrorDiagnostics.describe(error)))"))
  }
}

private func guardedAsync<T>(_ fallback: DeviceKeysErrorCode, _ body: () async throws -> T) async throws -> T {
  do {
    return try await body()
  } catch let failure as DeviceKeysFailure {
    throw DeviceKeysException(failure)
  } catch {
    throw DeviceKeysException(
      DeviceKeysFailure(fallback, "Unexpected failure (\(ErrorDiagnostics.describe(error)))"))
  }
}

public final class JornadaDeviceKeysModule: Module {
  public func definition() -> ModuleDefinition {
    Name("JornadaDeviceKeys")

    // MARK: Keys

    AsyncFunction("generateKey") { (alias: String, options: [String: Any]) throws -> [String: Any] in
      try guarded(.keyGenerationFailed) {
        try DeviceKeysOperations.generateKey(alias: alias, options: options)
      }
    }.runOnQueue(DeviceKeysQueues.keys)

    AsyncFunction("hasKey") { (alias: String) throws -> Bool in
      try guarded(.keystoreFailure) { try DeviceKeysOperations.hasKey(alias: alias) }
    }.runOnQueue(DeviceKeysQueues.keys)

    AsyncFunction("deleteKey") { (alias: String) throws -> Void in
      try guarded(.keystoreFailure) { try DeviceKeysOperations.deleteKey(alias: alias) }
    }.runOnQueue(DeviceKeysQueues.keys)

    AsyncFunction("getPublicKeyJwk") { (alias: String) throws -> [String: String] in
      try guarded(.keystoreFailure) { try DeviceKeysOperations.getPublicKeyJwk(alias: alias) }
    }.runOnQueue(DeviceKeysQueues.keys)

    AsyncFunction("getKeyStorageLevel") { (alias: String) throws -> String in
      try guarded(.keystoreFailure) { try DeviceKeysOperations.getKeyStorageLevel(alias: alias) }
    }.runOnQueue(DeviceKeysQueues.keys)

    // PRODUCTION PATH: ES256 over the bytes of the message (UTF-8 of JCS(envelope)); CryptoKit hashes with SHA-256.
    AsyncFunction("sign") { (alias: String, messageBase64Url: String) throws -> String in
      try guarded(.signFailed) {
        try DeviceKeysOperations.sign(alias: alias, messageBase64Url: messageBase64Url)
      }
    }.runOnQueue(DeviceKeysQueues.keys)

    // EXPERIMENTAL (see docs/ios-notes.md section 7, point 7): it only measures the prehash variant of the plan; the
    // production path is `sign`.
    AsyncFunction("signDigest") { (alias: String, digestBase64Url: String) throws -> String in
      try guarded(.signFailed) {
        try DeviceKeysOperations.signDigest(alias: alias, digestBase64Url: digestBase64Url)
      }
    }.runOnQueue(DeviceKeysQueues.keys)

    // MARK: Android only

    AsyncFunction("getKeyAttestation") { (alias: String) throws -> [String: Any] in
      throw DeviceKeysException(DeviceKeysOperations.unsupportedPlatform("getKeyAttestation"))
    }

    AsyncFunction("requestIntegrityToken") { (options: [String: Any]) throws -> [String: Any] in
      throw DeviceKeysException(DeviceKeysOperations.unsupportedPlatform("requestIntegrityToken"))
    }

    // MARK: App Attest (iOS only)

    AsyncFunction("appAttestIsSupported") { () throws -> Bool in
      DeviceKeysOperations.appAttestIsSupported()
    }

    AsyncFunction("appAttestGenerateKey") { () async throws -> [String: String] in
      try await guardedAsync(.attestationFailed) {
        try await DeviceKeysOperations.appAttestGenerateKey()
      }
    }

    AsyncFunction("appAttestAttestKey") { (keyId: String, clientDataHashBase64Url: String) async throws -> [String: String] in
      try await guardedAsync(.attestationFailed) {
        try await DeviceKeysOperations.appAttestAttestKey(
          keyId: keyId, clientDataHashBase64Url: clientDataHashBase64Url)
      }
    }

    AsyncFunction("appAttestGenerateAssertion") {
      (keyId: String, clientDataHashBase64Url: String) async throws -> [String: String] in
      try await guardedAsync(.attestationFailed) {
        try await DeviceKeysOperations.appAttestGenerateAssertion(
          keyId: keyId, clientDataHashBase64Url: clientDataHashBase64Url)
      }
    }

    // MARK: Clock
    //
    // A clock that cannot be read is `E_UNSUPPORTED` ("this device cannot give this reading"), like on Android: the app
    // handles any clock failure as "no usable anchor" (RN-007), so there is no separate code for a failed reading.

    AsyncFunction("getMonotonicNs") { () throws -> String in
      try guarded(.unsupported) { try DeviceKeysOperations.getMonotonicNs() }
    }

    AsyncFunction("getBootId") { () throws -> String in
      try guarded(.unsupported) { try DeviceKeysOperations.getBootId() }
    }

    AsyncFunction("getClockSnapshot") { () throws -> [String: Any] in
      try guarded(.unsupported) { try DeviceKeysOperations.getClockSnapshot() }
    }
  }
}
