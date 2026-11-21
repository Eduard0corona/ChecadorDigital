// One function per operation of the module contract: validates the arguments, calls the store, the clock or App
// Attest, and shapes the result. No Expo types here: failures are `DeviceKeysFailure`, and the bridge in
// `JornadaDeviceKeysModule.swift` turns them into Expo exceptions. Binary values are base64url without padding.
//
// Which code a Keychain failure gets depends on the operation: `hasKey`, `deleteKey`, `getPublicKeyJwk` and
// `getKeyStorageLevel` answer `E_KEYSTORE_FAILURE`; `sign` and `signDigest` keep `E_SIGN_FAILED`; `generateKey` keeps
// `E_KEY_GENERATION_FAILED`.

import Foundation

enum DeviceKeysOperations {
  // MARK: - Keys

  static func generateKey(alias: String, options: [String: Any]) throws -> [String: Any] {
    try Validation.requireAlias(alias)
    let parsed = try Validation.parseGenerateKeyOptions(options)
    let generated = try DeviceKeyStore.generateKey(alias: alias, requireHardware: parsed.requireHardware)
    return [
      "publicKeyJwk": try PublicKeyEncoding.jwk(
        fromX963: generated.key.publicKeyX963, failureCode: .keyGenerationFailed),
      "keyStorageLevel": generated.key.storageLevel.rawValue,
      "created": generated.created,
    ]
  }

  static func hasKey(alias: String) throws -> Bool {
    try Validation.requireAlias(alias)
    return try DeviceKeyStore.hasKey(alias: alias)
  }

  static func deleteKey(alias: String) throws {
    try Validation.requireAlias(alias)
    try DeviceKeyStore.deleteKey(alias: alias)
  }

  static func getPublicKeyJwk(alias: String) throws -> [String: String] {
    try Validation.requireAlias(alias)
    let key = try DeviceKeyStore.loadKey(alias: alias, failureCode: .keystoreFailure)
    return try PublicKeyEncoding.jwk(fromX963: key.publicKeyX963, failureCode: .keystoreFailure)
  }

  static func getKeyStorageLevel(alias: String) throws -> String {
    try Validation.requireAlias(alias)
    return try DeviceKeyStore.storageLevel(alias: alias).rawValue
  }

  /// ES256 over the bytes of `messageBase64Url` (the UTF-8 of the JCS of the envelope). CryptoKit hashes with SHA-256.
  /// Returns the DER signature in base64url, never P1363.
  static func sign(alias: String, messageBase64Url: String) throws -> String {
    try Validation.requireAlias(alias)
    let message = try Validation.decodeBase64Url(
      messageBase64Url, name: "messageBase64Url", min: 1, max: Validation.maxSignMessageBytes)
    return Base64Url.encode(try DeviceKeyStore.sign(alias: alias, message: message))
  }

  /// EXPERIMENTAL: signs a 32-byte SHA-256 digest computed outside the module. `E_UNSUPPORTED` if the key refuses it.
  static func signDigest(alias: String, digestBase64Url: String) throws -> String {
    try Validation.requireAlias(alias)
    let bytes = try Validation.decodeBase64Url(
      digestBase64Url, name: "digestBase64Url", exact: Validation.sha256ByteCount)
    guard let digest = PrehashedSha256Digest(bytes) else {
      throw Validation.invalidArgument("digestBase64Url must decode to exactly \(Validation.sha256ByteCount) bytes")
    }
    return Base64Url.encode(try DeviceKeyStore.signDigest(alias: alias, digest: digest))
  }

  // MARK: - Android only

  /// Key Attestation and Play Integrity do not exist on iOS.
  static func unsupportedPlatform(_ operation: String) -> DeviceKeysFailure {
    return DeviceKeysFailure(.unsupportedPlatform, "\(operation) is only available on Android")
  }

  // MARK: - Clock

  static func getMonotonicNs() throws -> String {
    return String(try MonotonicClock.monotonicNs())
  }

  static func getBootId() throws -> String {
    return try MonotonicClock.bootId()
  }

  static func getClockSnapshot() throws -> [String: Any] {
    let snapshot = try MonotonicClock.snapshot()
    return [
      "monotonicNs": String(snapshot.monotonicNs),
      "bootId": snapshot.bootId,
      "wallClockEpochMs": snapshot.wallClockEpochMs,
    ]
  }

  // MARK: - App Attest (iOS only)

  static func appAttestIsSupported() -> Bool {
    return AppAttest.isSupported
  }

  static func appAttestGenerateKey() async throws -> [String: String] {
    let keyId = try await AppAttest.generateKey()
    return ["keyId": keyId]
  }

  static func appAttestAttestKey(keyId: String, clientDataHashBase64Url: String) async throws -> [String: String] {
    try Validation.requireKeyId(keyId)
    let hash = try Validation.decodeBase64Url(
      clientDataHashBase64Url, name: "clientDataHashBase64Url", exact: Validation.sha256ByteCount)
    let attestation = try await AppAttest.attestKey(keyId: keyId, clientDataHash: hash)
    return ["attestationObject": Base64Url.encode(attestation)]
  }

  static func appAttestGenerateAssertion(keyId: String, clientDataHashBase64Url: String) async throws -> [String: String] {
    try Validation.requireKeyId(keyId)
    let hash = try Validation.decodeBase64Url(
      clientDataHashBase64Url, name: "clientDataHashBase64Url", exact: Validation.sha256ByteCount)
    let assertion = try await AppAttest.generateAssertion(keyId: keyId, clientDataHash: hash)
    return ["assertion": Base64Url.encode(assertion)]
  }
}
