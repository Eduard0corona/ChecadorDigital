import type { ConfigContext, ExpoConfig } from 'expo/config';

/**
 * Android permissions the app never declares, whatever a module asks for (PRV-014, TST-077: the location is read once per punch, in the foreground;
 * no microphone). The config plugin of Expo removes them from the merged AndroidManifest.xml (`android.blockedPermissions`), and
 * scripts/check-permissions.ts fails CI if any of them, or their iOS counterparts, reaches the resolved config.
 */
export const BLOCKED_ANDROID_PERMISSIONS = [
  'android.permission.ACCESS_BACKGROUND_LOCATION',
  'android.permission.FOREGROUND_SERVICE_LOCATION',
  'android.permission.RECORD_AUDIO',
  'android.permission.SYSTEM_ALERT_WINDOW',
  // The template of Expo declares the shared storage; the app keeps its data in its own sandbox (05 §15.3: the encrypted queue and selfies).
  'android.permission.READ_EXTERNAL_STORAGE',
  'android.permission.WRITE_EXTERNAL_STORAGE',
] as const;

/** A variable of the build environment: expo-modules-core widens `process.env` to `any`, so it is read as `unknown` and narrowed. */
function env(name: string): string | undefined {
  const value: unknown = process.env[name];
  return typeof value === 'string' && value !== '' ? value : undefined;
}

/**
 * EAS Update (05 §15.3), prepared but off until the project of the owner exists: with `JORNADA_UPDATES_URL` (the URL of the EAS project) and
 * the public certificate in `certs/certificate.pem`, every update must be signed with the private key of the owner (`codeSigningCertificate`),
 * so only our bundles run. The private key never enters the repository. `runtimeVersion: fingerprint` keeps an update away from a binary with
 * other native code.
 */
function updates(): ExpoConfig['updates'] {
  const url = env('JORNADA_UPDATES_URL');
  if (url === undefined) {
    return { enabled: false };
  }

  return {
    enabled: true,
    url,
    checkAutomatically: 'ON_LOAD',
    fallbackToCacheTimeout: 0,
    codeSigningCertificate: './certs/certificate.pem',
    codeSigningMetadata: { keyid: 'main', alg: 'rsa-v1_5-sha256' },
  };
}

/** The release variant (EAS profiles preview and production set `APP_VARIANT=production`): what CI checks and what reaches the stores. */
const production = env('APP_VARIANT') === 'production';

/**
 * The host of the App Links / Universal Links of the sign-in (05 §8.2): the identity host returns the authorization code to
 * `https://<host>/auth/callback`, which only this app opens once the host publishes `assetlinks.json` and `apple-app-site-association` for it.
 * Without it, a development build uses the custom scheme (`jornada://auth/callback`) and the release variant has no redirect, so it does not sign
 * in (src/config.ts).
 */
const appLinkHost = env('JORNADA_APP_LINK_HOST');

function redirectUri(): string | undefined {
  if (appLinkHost !== undefined) {
    return `https://${appLinkHost}/auth/callback`;
  }

  return production ? undefined : 'jornada://auth/callback';
}

/**
 * The app of the workers (D6, 05 §15.3). Development builds only (EAS Build): SQLCipher and @jornada/device-keys are native, so Expo Go is not an
 * option. SUPUESTO: `mx.jornada.app` as the bundle identifier and the Android package, until the owner registers the apps in the stores.
 */
export default ({ config }: ConfigContext): ExpoConfig => ({
  ...config,
  name: 'Jornada',
  slug: 'jornada',
  scheme: 'jornada',
  version: '0.1.0',
  orientation: 'portrait',
  userInterfaceStyle: 'automatic',
  runtimeVersion: { policy: 'fingerprint' },
  updates: updates(),
  ios: {
    bundleIdentifier: 'mx.jornada.app',
    ...(appLinkHost !== undefined ? { associatedDomains: [`applinks:${appLinkHost}`] } : {}),
    supportsTablet: false,
    // RNF-016: iOS 16 and later; 16.4 is also the minimum of expo-modules-core in SDK 58.
    deploymentTarget: '16.4',
    infoPlist: {
      ITSAppUsesNonExemptEncryption: false,
      // Only HTTPS in the release variant (App Transport Security). The development build keeps the default of Expo, which lets it load the
      // bundle from Metro over HTTP on the local network.
      ...(production ? { NSAppTransportSecurity: { NSAllowsArbitraryLoads: false } } : {}),
    },
  },
  android: {
    package: 'mx.jornada.app',
    // SEC-041: no backup of the data of the app to the cloud or by adb.
    allowBackup: false,
    // No permission beyond what the modules declare themselves: each block adds the one it needs, and scripts/check-permissions.ts only lets
    // through the ones it lists, so a new permission is always declared and justified in its PR.
    permissions: [],
    blockedPermissions: [...BLOCKED_ANDROID_PERMISSIONS],
    // The App Link of the sign-in, verified by Android against assetlinks.json of the host (autoVerify).
    ...(appLinkHost !== undefined
      ? {
          intentFilters: [
            {
              action: 'VIEW',
              autoVerify: true,
              data: [{ scheme: 'https', host: appLinkHost, pathPrefix: '/auth/callback' }],
              category: ['BROWSABLE', 'DEFAULT'],
            },
          ],
        }
      : {}),
  },
  plugins: [
    'expo-router',
    // UX-001 "Escanear código impreso" (BLK-F1-009 part 9j-2): the camera, asked for on that screen and only there. Never the microphone
    // (PRV-014, TST-077): no NSMicrophoneUsageDescription and no RECORD_AUDIO, which expo-camera would otherwise add for its videos.
    [
      'expo-camera',
      {
        cameraPermission:
          'Jornada usa la cámara para leer el código QR de tu hoja de activación. No guarda fotos.',
        microphonePermission: false,
        recordAudioAndroid: false,
      },
    ],
    [
      'expo-build-properties',
      {
        android: {
          // RNF-016: Android 9 (API 28) and later.
          minSdkVersion: 28,
          // SEC-041: R8 shrinks and obfuscates the native code of the release build; Hermes is the only engine of React Native 0.88.
          enableMinifyInReleaseBuilds: true,
          enableShrinkResourcesInReleaseBuilds: true,
          // Only HTTPS from the release build (the debug build of Expo allows cleartext to reach Metro).
          usesCleartextTraffic: false,
        },
      },
    ],
  ],
  experiments: { typedRoutes: true },
  // Read by src/config.ts (public values: origins, never a secret). JORNADA_API_URL and JORNADA_ISSUER come from the EAS profile of each
  // environment.
  extra: {
    ...config.extra,
    jornada: {
      apiBaseUrl: env('JORNADA_API_URL'),
      issuer: env('JORNADA_ISSUER'),
      redirectUri: redirectUri(),
      variant: production ? 'production' : 'development',
    },
  },
});
