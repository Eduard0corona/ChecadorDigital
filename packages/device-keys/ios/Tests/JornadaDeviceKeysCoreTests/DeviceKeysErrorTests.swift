import Foundation
import XCTest

@testable import JornadaDeviceKeysCore

/// The error model: the closed list of codes and the mapping of a failing Keychain to the code of the operation.
final class DeviceKeysErrorTests: XCTestCase {
  func testKeystoreFailureIsTheCommonCodeOfBothPlatforms() {
    XCTAssertEqual(DeviceKeysErrorCode.keystoreFailure.rawValue, "E_KEYSTORE_FAILURE")
    XCTAssertEqual(DeviceKeysErrorCode(rawValue: "E_KEYSTORE_FAILURE"), .keystoreFailure)
    // The names proposed before the decision are not codes of the contract.
    XCTAssertNil(DeviceKeysErrorCode(rawValue: "E_KEYSTORE_FAILED"))
    XCTAssertNil(DeviceKeysErrorCode(rawValue: "ERR_DEVICE_KEYS_INTERNAL"))
  }

  /// A Keychain that is locked until the first unlock after boot (`errSecInteractionNotAllowed`, -25308) must not look
  /// like a failed signature when a query (`hasKey`, `deleteKey`, `getPublicKeyJwk`, `getKeyStorageLevel`) hits it.
  func testLockedKeychainInAQueryIsAKeystoreFailureNotASignFailure() {
    let failure = ErrorDiagnostics.keychainFailure(
      "Keychain read failed", status: ErrorDiagnostics.keychainLockedStatus, code: .keystoreFailure)
    XCTAssertEqual(failure.code, .keystoreFailure)
    XCTAssertNotEqual(failure.code, .signFailed)
    XCTAssertEqual(ErrorDiagnostics.keychainLockedStatus, -25308)
    XCTAssertTrue(failure.message.contains("OSStatus -25308"))
    XCTAssertTrue(failure.message.contains("first unlock"))
  }

  /// The code is the one of the operation that was running (`sign` keeps `E_SIGN_FAILED`, `generateKey` keeps
  /// `E_KEY_GENERATION_FAILED`); only the hint about the locked Keychain depends on the status.
  func testKeychainFailureKeepsTheCodeOfTheOperation() {
    for code in [DeviceKeysErrorCode.keystoreFailure, .signFailed, .keyGenerationFailed] {
      let failure = ErrorDiagnostics.keychainFailure("Keychain read failed", status: -34018, code: code)
      XCTAssertEqual(failure.code, code)
      XCTAssertEqual(failure.message, "Keychain read failed (OSStatus -34018)")
    }
  }

  func testKeychainFailureMessageHasTheFixedTextAndTheStatusOnly() {
    let failure = ErrorDiagnostics.keychainFailure("Keychain delete failed", status: -25299, code: .keystoreFailure)
    XCTAssertEqual(failure.message, "Keychain delete failed (OSStatus -25299)")
    XCTAssertFalse(failure.message.contains("mx.jornada.devicekey"))
  }

  func testSystemErrorsAreSummarizedAsDomainAndCodeNeverTheirText() {
    let error = NSError(
      domain: "Test.Domain", code: 7,
      userInfo: [NSLocalizedDescriptionKey: "SECRET-DESCRIPTION", "extra": "SECRET-USER-INFO"])
    let text = ErrorDiagnostics.describe(error)
    XCTAssertEqual(text, "Test.Domain#7")
    XCTAssertFalse(text.contains("SECRET-DESCRIPTION"))
    XCTAssertFalse(text.contains("SECRET-USER-INFO"))
  }
}
