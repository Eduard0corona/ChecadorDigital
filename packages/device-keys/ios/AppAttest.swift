// App Attest (DeviceCheck) wrapper. iOS 14+; the minimum of this module is iOS 16.4, so no availability checks.
//
// The three operations talk to Apple's servers (`attestKey`) or to the Secure Enclave (`generateKey`,
// `generateAssertion`) and can take seconds, so they are `async` and the module runs them with Swift concurrency
// instead of blocking the module's serial queue.
//
// Scope in this spike: the module exposes the platform calls and nothing else. The app persists the `keyId` (there is
// no way to get it again), sends the attestation to the server, and the server validates it (ADR-005: App Attest is used
// for attestation at binding, not as the signature of punches). A `keyId` belongs to one app installation: it does not
// survive reinstallation, device migration or restoring a backup.
//
// Errors never include the keyId, the hash, the attestation or the assertion; only the DCError case name.

import DeviceCheck
import Foundation

enum AppAttest {
  /// `false` on the simulator, on a Mac (including iOS apps on Apple silicon), in app extensions and on unsupported hardware.
  static var isSupported: Bool {
    return DCAppAttestService.shared.isSupported
  }

  /// Creates an App Attest key in the Secure Enclave and returns its identifier.
  static func generateKey() async throws -> String {
    let service = try availableService()
    do {
      return try await service.generateKey()
    } catch {
      throw map(error, operation: "generateKey")
    }
  }

  /// Asks Apple to certify the key. `clientDataHash` is the SHA-256 (32 bytes) of the server challenge.
  /// On `serverUnavailable` Apple says to retry later with the SAME key; on any other error, to discard the key.
  static func attestKey(keyId: String, clientDataHash: Data) async throws -> Data {
    let service = try availableService()
    do {
      return try await service.attestKey(keyId, clientDataHash: clientDataHash)
    } catch {
      throw map(error, operation: "attestKey")
    }
  }

  /// Signs `clientDataHash` (SHA-256 of the request data plus a server challenge) with the attested key.
  static func generateAssertion(keyId: String, clientDataHash: Data) async throws -> Data {
    let service = try availableService()
    do {
      return try await service.generateAssertion(keyId, clientDataHash: clientDataHash)
    } catch {
      throw map(error, operation: "generateAssertion")
    }
  }

  private static func availableService() throws -> DCAppAttestService {
    let service = DCAppAttestService.shared
    guard service.isSupported else {
      throw DeviceKeysFailure(
        .unsupported,
        "App Attest is not supported on this device (simulator, Mac, app extension or unsupported hardware)")
    }
    return service
  }

  /// Maps a DeviceCheck error to a contract code and a message that carries only the case name.
  static func map(_ error: Error, operation: String) -> DeviceKeysFailure {
    let nsError = error as NSError
    guard nsError.domain == DCError.errorDomain, let code = DCError.Code(rawValue: nsError.code) else {
      return DeviceKeysFailure(
        .attestationFailed, "App Attest \(operation) failed (\(ErrorDiagnostics.describe(error)))")
    }
    switch code {
    case .featureUnsupported:
      return DeviceKeysFailure(.unsupported, "App Attest is not available on this device (featureUnsupported)")
    case .invalidInput:
      return DeviceKeysFailure(.invalidArgument, "App Attest rejected the input of \(operation) (invalidInput)")
    case .invalidKey:
      return DeviceKeysFailure(
        .attestationFailed, "App Attest \(operation) failed (invalidKey): the key cannot be used; create a new one")
    case .serverUnavailable:
      return DeviceKeysFailure(
        .attestationFailed,
        "App Attest \(operation) failed (serverUnavailable): retry later; for attestKey, with the same key")
    case .unknownSystemFailure:
      return DeviceKeysFailure(.attestationFailed, "App Attest \(operation) failed (unknownSystemFailure)")
    @unknown default:
      return DeviceKeysFailure(
        .attestationFailed, "App Attest \(operation) failed (\(ErrorDiagnostics.describe(error)))")
    }
  }
}
