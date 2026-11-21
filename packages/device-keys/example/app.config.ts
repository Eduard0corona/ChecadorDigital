import type { ExpoConfig } from 'expo/config';

/**
 * Expo config of the BLK-F0-002 device harness (a development build, never Expo Go: it needs native code).
 *
 * SUPUESTO: the harness uses an identifier that is DIFFERENT from the product ones on purpose, so that a build of the
 * spike can never be confused with a product build. `mx.jornada.devicekeys.spike` is used for the bundle id (iOS) and
 * the package (Android). The definitive identifiers are already fixed in 05-arquitectura.md section 15.1:
 * `mx.jornada.app` (worker app) and `mx.jornada.kiosk` (kiosk); they are not in question here.
 *
 * PREGUNTA ABIERTA: should App Attest and Play Integrity of the spike be tested with the DEFINITIVE identifier and the
 * owner's accounts? The Apple App ID (with the App Attest capability) and the Play Console link of the Google Cloud
 * project depend on the identifier, so what is learned about them with the spike identifier does not transfer to the
 * product identifier.
 *
 * iOS: this identifier must exist as an App ID in the owner's Apple Developer account with the App Attest capability.
 * Android: Play Integrity tests need this package to be linked to the owner's Google Cloud project in Play Console.
 *
 * PERMISSIONS: the app requests none at run time. The generated manifest starts from the Expo defaults (INTERNET, VIBRATE,
 * READ/WRITE_EXTERNAL_STORAGE up to API 32, SYSTEM_ALERT_WINDOW); the harness needs neither storage (it writes to the
 * app-private document directory) nor drawing over other apps, so those three are blocked below. INTERNET stays (Play
 * Integrity and the Metro connection of development builds) and so does VIBRATE (a normal permission with no effect on
 * the tests). Checked with `expo prebuild`: each blocked permission becomes `tools:node="remove"` in the manifest.
 */
const IDENTIFIER = 'mx.jornada.devicekeys.spike';

const config: ExpoConfig = {
  name: 'Jornada Device Keys Spike',
  slug: 'jornada-device-keys-spike',
  version: '0.0.1',
  orientation: 'portrait',
  ios: {
    bundleIdentifier: IDENTIFIER,
    supportsTablet: false,
    entitlements: {
      // App Attest (packages/device-keys/docs/ios-notes.md section 5). "development" uses Apple's sandbox servers:
      // a key or attestation made here does NOT validate against production (and the other way round). A build
      // distributed through TestFlight or the App Store ignores this value and uses production.
      'com.apple.developer.devicecheck.appattest-environment': 'development',
    },
  },
  android: {
    package: IDENTIFIER,
    // The harness keeps an encrypted queue file and the exported results on the phone: they must not travel in a cloud
    // or device-to-device backup.
    allowBackup: false,
    blockedPermissions: [
      'android.permission.READ_EXTERNAL_STORAGE',
      'android.permission.WRITE_EXTERNAL_STORAGE',
      'android.permission.SYSTEM_ALERT_WINDOW',
    ],
  },
  // PREGUNTA ABIERTA: `eas init` creates the EAS project and prints its id (it is NOT a secret). Add it here, as
  // `extra: { eas: { projectId: '<id>' } }`, before the first `eas build` (with a dynamic config EAS cannot write it).
  plugins: [
    // SQLCipher for the offline queue (05 §6.3). The option is `useSQLCipher` (verified in expo-sqlite 58.0.x:
    // plugin/build/withSQLite.js); it writes `expo.sqlite.useSQLCipher=true` to android/gradle.properties and
    // `expo.sqlite.useSQLCipher` to ios/Podfile.properties.json. Without it, PRAGMA key does not fail and the
    // database stays PLAIN: T4 checks `PRAGMA cipher_version` and the file on disk.
    ['expo-sqlite', { useSQLCipher: true }],
    'expo-dev-client',
  ],
};

export default config;
