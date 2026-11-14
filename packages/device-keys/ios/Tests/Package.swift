// swift-tools-version:5.9
//
// SwiftPM package that compiles and tests the PLATFORM-INDEPENDENT part of the iOS module: encoding, validation, error
// codes and the ECDSA primitives (DER, JWK, prehashed digest). It exists so this logic can be tested WITHOUT an iPhone, on
// macOS or on Linux: from this directory run `swift test`. It is not how the module is built for an app (the app builds it
// through ../JornadaDeviceKeys.podspec, CocoaPods and autolinking).
//
// It lives in `ios/Tests/` on purpose, and `Core/` holds SYMLINKS to the real sources one level up, so that:
// - there is a single copy of the code (no drift between what is tested and what ships);
// - nothing at the top of `ios/` is a SwiftPM manifest: the podspec compiles `ios/*.swift` only, and Expo's SwiftPM preview
//   (expo/scripts/spm) ignores directories named `Tests`.
//
// What it does NOT cover (needs an Apple device, see ../../docs/ios-notes.md): DeviceKeyStore.swift (Keychain, Secure
// Enclave), MonotonicClock.swift, AppAttest.swift, DeviceKeysOperations.swift and JornadaDeviceKeysModule.swift.
//
// On Apple platforms the tests use the system CryptoKit. On Linux CryptoKit does not exist: swift-crypto (Apache-2.0, the
// open-source implementation of the same API) stands in for it. It is a TEST-ONLY dependency: it is never linked into the
// app, which gets CryptoKit from the OS.
import PackageDescription

let package = Package(
  name: "JornadaDeviceKeysCore",
  platforms: [.iOS("16.4"), .macOS(.v13)],
  products: [
    .library(name: "JornadaDeviceKeysCore", targets: ["JornadaDeviceKeysCore"])
  ],
  dependencies: [
    .package(url: "https://github.com/apple/swift-crypto.git", exact: "5.1.1")
  ],
  targets: [
    .target(
      name: "JornadaDeviceKeysCore",
      dependencies: [
        .product(name: "Crypto", package: "swift-crypto", condition: .when(platforms: [.linux]))
      ],
      path: "Core"
    ),
    .testTarget(
      name: "JornadaDeviceKeysCoreTests",
      dependencies: ["JornadaDeviceKeysCore"],
      path: "JornadaDeviceKeysCoreTests"
    ),
  ]
)
