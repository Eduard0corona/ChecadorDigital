import Foundation
import XCTest

@testable import JornadaDeviceKeysCore

/// The native validation mirrors `src/validation.ts`: same alias pattern, same options, same limits.
final class ValidationTests: XCTestCase {
  private func assertInvalidArgument(
    _ expression: @autoclosure () throws -> Any, file: StaticString = #filePath, line: UInt = #line
  ) {
    XCTAssertThrowsError(try expression(), file: file, line: line) { error in
      XCTAssertEqual((error as? DeviceKeysFailure)?.code, .invalidArgument, file: file, line: line)
    }
  }

  func testAcceptsValidAliases() {
    let valid = [
      "primary", "a", "0", "Key.1", "device_key-2", "A" + String(repeating: "b", count: 63),
    ]
    for alias in valid {
      XCTAssertNoThrow(try Validation.requireAlias(alias), alias)
    }
  }

  func testRejectsInvalidAliases() {
    let invalid = [
      "", ".leading-dot", "-leading-dash", "_leading-underscore", "has space", "has/slash", "has:colon",
      "caf\u{00E9}", "tab\there", "new\nline", String(repeating: "a", count: 65),
    ]
    for alias in invalid {
      assertInvalidArgument(try Validation.requireAlias(alias))
    }
  }

  func testGenerateKeyOptionsDefaults() throws {
    let parsed = try Validation.parseGenerateKeyOptions([:])
    XCTAssertEqual(parsed, GenerateKeyOptions(requireHardware: false, preferStrongBox: true))
  }

  func testGenerateKeyOptionsReadsBooleans() throws {
    let parsed = try Validation.parseGenerateKeyOptions(["requireHardware": true, "preferStrongBox": false])
    XCTAssertEqual(parsed, GenerateKeyOptions(requireHardware: true, preferStrongBox: false))
  }

  func testGenerateKeyOptionsTreatsNullAsAbsent() throws {
    let parsed = try Validation.parseGenerateKeyOptions([
      "requireHardware": NSNull(), "attestationChallenge": NSNull(),
    ])
    XCTAssertEqual(parsed, GenerateKeyOptions(requireHardware: false, preferStrongBox: true))
  }

  func testGenerateKeyOptionsRejectsUnknownOptions() {
    assertInvalidArgument(try Validation.parseGenerateKeyOptions(["strongBox": true]))
  }

  func testGenerateKeyOptionsRejectsWrongTypes() {
    assertInvalidArgument(try Validation.parseGenerateKeyOptions(["requireHardware": "yes"]))
    assertInvalidArgument(try Validation.parseGenerateKeyOptions(["requireHardware": 1]))
    assertInvalidArgument(try Validation.parseGenerateKeyOptions(["preferStrongBox": "no"]))
    assertInvalidArgument(try Validation.parseGenerateKeyOptions(["attestationChallenge": 42]))
  }

  func testAttestationChallengeBounds() throws {
    let challenge32 = Base64Url.encode(Data(repeating: 0xAB, count: 32))
    XCTAssertNoThrow(try Validation.parseGenerateKeyOptions(["attestationChallenge": challenge32]))
    let max = Base64Url.encode(Data(repeating: 0x01, count: Validation.maxAttestationChallengeBytes))
    XCTAssertNoThrow(try Validation.parseGenerateKeyOptions(["attestationChallenge": max]))
    let tooLong = Base64Url.encode(Data(repeating: 0x01, count: Validation.maxAttestationChallengeBytes + 1))
    assertInvalidArgument(try Validation.parseGenerateKeyOptions(["attestationChallenge": tooLong]))
    assertInvalidArgument(try Validation.parseGenerateKeyOptions(["attestationChallenge": ""]))
    assertInvalidArgument(try Validation.parseGenerateKeyOptions(["attestationChallenge": "not base64url!"]))
  }

  func testDecodeBase64UrlBounds() throws {
    let three = Base64Url.encode(Data([1, 2, 3]))
    XCTAssertEqual(try Validation.decodeBase64Url(three, name: "x", exact: 3), Data([1, 2, 3]))
    assertInvalidArgument(try Validation.decodeBase64Url(three, name: "x", exact: 4))
    assertInvalidArgument(try Validation.decodeBase64Url(three, name: "x", min: 4))
    assertInvalidArgument(try Validation.decodeBase64Url(three, name: "x", max: 2))
    assertInvalidArgument(try Validation.decodeBase64Url("Zg==", name: "x"))
  }

  func testErrorMessagesNameTheArgumentButNeverTheValue() {
    let secret = "SECRET-VALUE-0123456789"
    do {
      _ = try Validation.decodeBase64Url(secret, name: "messageBase64Url")
      XCTFail("expected a failure")
    } catch let failure as DeviceKeysFailure {
      XCTAssertTrue(failure.message.contains("messageBase64Url"))
      XCTAssertFalse(failure.message.contains(secret))
    } catch {
      XCTFail("unexpected error")
    }
    do {
      try Validation.requireAlias("bad alias SECRET-VALUE-0123456789")
      XCTFail("expected a failure")
    } catch let failure as DeviceKeysFailure {
      XCTAssertFalse(failure.message.contains("SECRET-VALUE"))
    } catch {
      XCTFail("unexpected error")
    }
  }

  func testKeyIdBounds() {
    XCTAssertNoThrow(try Validation.requireKeyId("a"))
    XCTAssertNoThrow(try Validation.requireKeyId(String(repeating: "k", count: Validation.maxKeyIdLength)))
    assertInvalidArgument(try Validation.requireKeyId(""))
    assertInvalidArgument(try Validation.requireKeyId(String(repeating: "k", count: Validation.maxKeyIdLength + 1)))
  }

  /// The raw values are the exact strings of the contract (`src/errors.ts`, `NATIVE_ERROR_CODES`). A typo here would make
  /// the TypeScript layer report `E_UNKNOWN_NATIVE_ERROR`.
  func testErrorCodesAreTheExactContractStrings() {
    let expected: [DeviceKeysErrorCode: String] = [
      .invalidArgument: "E_INVALID_ARGUMENT",
      .keyNotFound: "E_KEY_NOT_FOUND",
      .noSecureHardware: "E_NO_SECURE_HARDWARE",
      .unsupported: "E_UNSUPPORTED",
      .unsupportedPlatform: "E_UNSUPPORTED_PLATFORM",
      .attestationFailed: "E_ATTESTATION_FAILED",
      .integrityFailed: "E_INTEGRITY_FAILED",
      .signFailed: "E_SIGN_FAILED",
      .keyGenerationFailed: "E_KEY_GENERATION_FAILED",
      .keystoreFailure: "E_KEYSTORE_FAILURE",
    ]
    XCTAssertEqual(expected.count, 10)
    for (code, text) in expected {
      XCTAssertEqual(code.rawValue, text)
    }
    // The enum itself must hold exactly these codes: an eleventh case (or a renamed one) is a change of the contract.
    XCTAssertEqual(DeviceKeysErrorCode.allCases.count, 10)
    XCTAssertEqual(Set(DeviceKeysErrorCode.allCases.map(\.rawValue)), Set(expected.values))
  }
}
