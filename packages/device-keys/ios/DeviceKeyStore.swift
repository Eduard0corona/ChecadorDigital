// Device keys on iOS: Secure Enclave when the device has one, a software key otherwise, both stored in the Keychain.
//
// How it works (see docs/ios-notes.md for the reasons and the limits):
// - `SecureEnclave.P256.Signing.PrivateKey` is created inside the Secure Enclave. CryptoKit does NOT persist it: it
//   returns an opaque `dataRepresentation` that only this device's Secure Enclave can use, and this file keeps that blob
//   in the Keychain. The private key itself never exists outside the Secure Enclave.
// - Without a Secure Enclave (simulator, very old devices) the key is a software `P256.Signing.PrivateKey` whose 32 raw
//   bytes are stored in the Keychain. That is the `WeakKeyStorage` path (05 section 6.1, 08 RR-12); the level reported
//   to JavaScript is "Software".
// - Neither kind needs biometrics, a passcode or any user authentication to sign: a punch must not fail because of a
//   sensor (05 section 6.1).
// - Keychain tag (contract): "mx.jornada.devicekey." + alias. It is stored as `kSecAttrAccount` of a generic password
//   item whose `kSecAttrService` is "mx.jornada.devicekey". The kind of key is in `kSecAttrGeneric`.
// - Accessibility: `kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly` for the item and for the Secure Enclave access
//   control: usable after the first unlock since boot (so a background sync can still sign), never migrated to another
//   device or to a backup restored elsewhere.
//
// Error codes of a failing Keychain: the queries (`hasKey`, `getPublicKeyJwk`, `getKeyStorageLevel`) and `deleteKey`
// answer `E_KEYSTORE_FAILURE`, `sign` and `signDigest` `E_SIGN_FAILED`, `generateKey` `E_KEY_GENERATION_FAILED`. That is
// why `readRecord` and `loadKey` take the code of the operation that is running.
//
// No logging, ever: nothing in this file prints or logs. Error messages carry status numbers only.

import CryptoKit
import Foundation
import Security

/// A Secure Enclave P-256 key restored from, or created into, its `dataRepresentation`.
struct SecureEnclaveSigningKey: DeviceSigningKey {
  private let privateKey: SecureEnclave.P256.Signing.PrivateKey

  /// Creates a new key inside the Secure Enclave. `accessControl` must include `.privateKeyUsage`.
  init(accessControl: SecAccessControl) throws {
    // The explicit full form avoids an ambiguity with the older overload that has no `authenticationContext`.
    self.privateKey = try SecureEnclave.P256.Signing.PrivateKey(
      compactRepresentable: true, accessControl: accessControl, authenticationContext: nil)
  }

  /// Restores a key from the blob that `dataRepresentation` returned. Throws if this device's Secure Enclave cannot use it.
  init(dataRepresentation: Data) throws {
    self.privateKey = try SecureEnclave.P256.Signing.PrivateKey(
      dataRepresentation: dataRepresentation, authenticationContext: nil)
  }

  /// The opaque blob to persist. It is useless outside this device's Secure Enclave; still never return it to JavaScript.
  var dataRepresentation: Data {
    return privateKey.dataRepresentation
  }

  var storageLevel: KeyStorageLevel {
    return .secureEnclave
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

enum DeviceKeyStore {
  /// Contract: the Keychain tag of an alias is this prefix followed by the alias.
  static let tagPrefix = "mx.jornada.devicekey."
  private static let service = "mx.jornada.devicekey"

  /// Serializes create and delete so that two concurrent `generateKey` calls cannot both create a key. The module also
  /// runs every key operation on one serial queue; this lock keeps the guarantee even if that changes.
  private static let lock = NSLock()

  struct Generated {
    let key: DeviceSigningKey
    /// `false` when the alias already existed and the stored key was returned.
    let created: Bool
  }

  private enum StoredKind: String {
    case secureEnclave = "SecureEnclave"
    case software = "Software"
  }

  private struct StoredRecord {
    /// `nil` when the record has no kind or one that this version does not know.
    let kind: StoredKind?
    let material: Data
  }

  // MARK: - Operations

  /// `true` if a record exists for the alias. It does not check that the key can be used. A Keychain that fails to answer
  /// (for example locked until the first unlock after boot) is `E_KEYSTORE_FAILURE`.
  static func hasKey(alias: String) throws -> Bool {
    return try readRecord(alias: alias, failureCode: .keystoreFailure) != nil
  }

  /// Creates a key, or returns the existing one (idempotent).
  ///
  /// - `requireHardware`: without a Secure Enclave it throws `E_NO_SECURE_HARDWARE` and creates nothing. If the alias
  ///   already holds a software key it throws the same error and changes nothing: it never hands a software key to a
  ///   caller that demanded hardware.
  /// - If the Secure Enclave is available but creating the key fails, it throws `E_KEY_GENERATION_FAILED`. It does NOT
  ///   silently fall back to a software key: a hardware fault must be visible.
  /// - If a record exists but cannot be used (for example it was written by another build), it throws
  ///   `E_KEY_GENERATION_FAILED` and leaves it alone: replacing it is the explicit job of `deleteKey`.
  static func generateKey(alias: String, requireHardware: Bool) throws -> Generated {
    lock.lock()
    defer { lock.unlock() }

    if let stored = try readRecord(alias: alias, failureCode: .keyGenerationFailed) {
      if requireHardware && stored.kind != .secureEnclave {
        throw DeviceKeysFailure(
          .noSecureHardware,
          "The existing key is not held in the Secure Enclave and requireHardware is true; nothing was changed")
      }
      do {
        return Generated(key: try instantiate(stored), created: false)
      } catch {
        throw DeviceKeysFailure(
          .keyGenerationFailed,
          "A key record exists for the alias but cannot be used on this device; call deleteKey to replace it")
      }
    }

    let secureEnclaveAvailable = SecureEnclave.isAvailable
    if requireHardware && !secureEnclaveAvailable {
      throw DeviceKeysFailure(
        .noSecureHardware, "This device has no Secure Enclave and requireHardware is true; no key was created")
    }

    if secureEnclaveAvailable {
      let key: SecureEnclaveSigningKey
      do {
        key = try SecureEnclaveSigningKey(accessControl: try makeAccessControl())
      } catch let failure as DeviceKeysFailure {
        throw failure
      } catch {
        throw DeviceKeysFailure(
          .keyGenerationFailed, "Secure Enclave key generation failed (\(ErrorDiagnostics.describe(error)))")
      }
      try addRecord(alias: alias, kind: .secureEnclave, material: key.dataRepresentation)
      return Generated(key: key, created: true)
    }

    let key = SoftwareSigningKey()
    try addRecord(alias: alias, kind: .software, material: key.rawRepresentation)
    return Generated(key: key, created: true)
  }

  /// The key of the alias. `E_KEY_NOT_FOUND` if there is no record or the record cannot be used on this device.
  /// `failureCode` is the code for a Keychain that fails to answer: `E_SIGN_FAILED` for `sign` and `signDigest`,
  /// `E_KEYSTORE_FAILURE` for `getPublicKeyJwk`.
  static func loadKey(alias: String, failureCode: DeviceKeysErrorCode) throws -> DeviceSigningKey {
    guard let stored = try readRecord(alias: alias, failureCode: failureCode) else {
      throw DeviceKeysFailure(.keyNotFound, "No key exists for the alias")
    }
    do {
      return try instantiate(stored)
    } catch {
      throw DeviceKeysFailure(
        .keyNotFound,
        "A key record exists for the alias but cannot be used on this device; call deleteKey and bind the device again")
    }
  }

  /// Level of the stored key, read from the record without touching the Secure Enclave.
  static func storageLevel(alias: String) throws -> KeyStorageLevel {
    guard let stored = try readRecord(alias: alias, failureCode: .keystoreFailure) else {
      throw DeviceKeysFailure(.keyNotFound, "No key exists for the alias")
    }
    switch stored.kind {
    case .secureEnclave?:
      return .secureEnclave
    case .software?:
      return .software
    case nil:
      throw DeviceKeysFailure(.keyNotFound, "The key record has an unknown kind; call deleteKey and bind the device again")
    }
  }

  /// Idempotent: deleting an alias that does not exist succeeds.
  static func deleteKey(alias: String) throws {
    lock.lock()
    defer { lock.unlock() }
    let status = SecItemDelete(baseQuery(alias: alias) as CFDictionary)
    guard status == errSecSuccess || status == errSecItemNotFound else {
      throw ErrorDiagnostics.keychainFailure("Keychain delete failed", status: status, code: .keystoreFailure)
    }
  }

  /// ES256 over `message`. Returns canonical DER.
  static func sign(alias: String, message: Data) throws -> Data {
    let key = try loadKey(alias: alias, failureCode: .signFailed)
    let der: Data
    do {
      der = try key.signature(message: message)
    } catch {
      throw DeviceKeysFailure(.signFailed, "Signing failed (\(ErrorDiagnostics.describe(error)))")
    }
    return try requireDer(der)
  }

  /// EXPERIMENTAL: ECDSA over a SHA-256 digest that was computed outside. Returns canonical DER.
  ///
  /// If the signature fails it signs a one-byte probe message with the same key: if that works too, the key and the
  /// device are fine and only the prehashed path is refused, so the error is `E_UNSUPPORTED` (the spike reports it per
  /// storage level); if the probe also fails, the problem is not the digest and the error is `E_SIGN_FAILED`.
  static func signDigest(alias: String, digest: PrehashedSha256Digest) throws -> Data {
    let key = try loadKey(alias: alias, failureCode: .signFailed)
    let der: Data
    do {
      der = try key.signature(prehashed: digest)
    } catch {
      let summary = ErrorDiagnostics.describe(error)
      if (try? key.signature(message: Data([0x00]))) != nil {
        throw DeviceKeysFailure(
          .unsupported, "This key does not support signing a prehashed digest (\(summary)); use sign instead")
      }
      throw DeviceKeysFailure(.signFailed, "Signing failed (\(summary))")
    }
    return try requireDer(der)
  }

  // MARK: - Keychain

  private static func baseQuery(alias: String) -> [String: Any] {
    return [
      kSecClass as String: kSecClassGenericPassword,
      kSecAttrService as String: service,
      kSecAttrAccount as String: tagPrefix + alias,
    ]
  }

  /// `failureCode` is the code of the operation that is reading (see the header): a Keychain status other than success
  /// or "not found" is reported with it.
  private static func readRecord(alias: String, failureCode: DeviceKeysErrorCode) throws -> StoredRecord? {
    var query = baseQuery(alias: alias)
    query[kSecReturnAttributes as String] = true
    query[kSecReturnData as String] = true
    query[kSecMatchLimit as String] = kSecMatchLimitOne
    var result: CFTypeRef?
    let status = SecItemCopyMatching(query as CFDictionary, &result)
    if status == errSecItemNotFound {
      return nil
    }
    guard status == errSecSuccess, let item = result as? [String: Any],
      let material = item[kSecValueData as String] as? Data
    else {
      throw ErrorDiagnostics.keychainFailure("Keychain read failed", status: status, code: failureCode)
    }
    var kind: StoredKind?
    if let generic = item[kSecAttrGeneric as String] as? Data, let text = String(data: generic, encoding: .utf8) {
      kind = StoredKind(rawValue: text)
    }
    return StoredRecord(kind: kind, material: material)
  }

  private static func addRecord(alias: String, kind: StoredKind, material: Data) throws {
    var attributes = baseQuery(alias: alias)
    attributes[kSecValueData as String] = material
    attributes[kSecAttrGeneric as String] = Data(kind.rawValue.utf8)
    attributes[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
    let status = SecItemAdd(attributes as CFDictionary, nil)
    guard status == errSecSuccess else {
      throw ErrorDiagnostics.keychainFailure("Keychain add failed", status: status, code: .keyGenerationFailed)
    }
  }

  // MARK: - Helpers

  private static func instantiate(_ stored: StoredRecord) throws -> DeviceSigningKey {
    switch stored.kind {
    case .secureEnclave?:
      return try SecureEnclaveSigningKey(dataRepresentation: stored.material)
    case .software?:
      return try SoftwareSigningKey(rawRepresentation: stored.material)
    case nil:
      throw DeviceKeysFailure(.keyNotFound, "The key record has an unknown kind")
    }
  }

  /// Access control of the Secure Enclave key: `.privateKeyUsage` only. No `.biometryAny`, `.userPresence` or
  /// `.devicePasscode`: signing must not ask for the user (05 section 6.1).
  private static func makeAccessControl() throws -> SecAccessControl {
    var error: Unmanaged<CFError>?
    guard
      let access = SecAccessControlCreateWithFlags(
        nil, kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly, .privateKeyUsage, &error)
    else {
      let summary = error.map { describe(cfError: $0.takeRetainedValue()) } ?? "unknown"
      throw DeviceKeysFailure(
        .keyGenerationFailed, "Could not create the Secure Enclave access control (\(summary))")
    }
    return access
  }

  /// Domain and code of a Core Foundation error. Never its description or user info.
  private static func describe(cfError: CFError) -> String {
    let domain: String = (CFErrorGetDomain(cfError) as String?) ?? "unknown"
    return "\(domain)#\(CFErrorGetCode(cfError))"
  }

  /// Never return anything that is not canonical DER: a raw P1363 signature would be unverifiable on the server.
  private static func requireDer(_ der: Data) throws -> Data {
    guard DerSignature.isCanonicalP256(der) else {
      throw DeviceKeysFailure(.signFailed, "The signature is not canonical DER")
    }
    return der
  }
}
