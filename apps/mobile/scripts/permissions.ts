/**
 * TST-077 (PRV-014, NRM-051, RF-VER-001 CA1) and SEC-041 over the configuration that Expo resolves for the native projects: `expo config --type
 * introspect` runs every config plugin without writing android/ or ios/, and leaves the merged AndroidManifest.xml and Info.plist in
 * `_internal.modResults`. A check before any build; the same rules apply to the release binary when EAS builds it (BLK-F0-011, part with devices).
 */

/** The Android permissions the app may declare today; a block that needs another adds it here, with its justification in the PR. */
export const ALLOWED_ANDROID_PERMISSIONS: readonly string[] = [
  // The API (HTTPS).
  'android.permission.INTERNET',
  // A normal permission without personal data, declared by the template of Expo (the feedback of a punch).
  'android.permission.VIBRATE',
  // expo-camera (BLK-F1-009 part 9j-2): the QR of the printed activation sheet (UX-001), asked for on that screen; the photo of evidence
  // (D27, RF-VER-003) will use it too. A runtime permission: Android asks the person, who can say no and type the code.
  'android.permission.CAMERA',
];

/** Never, whatever a module asks for: location in the background and the microphone (PRV-014, TST-077). */
export const FORBIDDEN_ANDROID_PERMISSIONS: readonly string[] = [
  'android.permission.ACCESS_BACKGROUND_LOCATION',
  'android.permission.FOREGROUND_SERVICE_LOCATION',
  'android.permission.RECORD_AUDIO',
];

/** Never in Info.plist: location always (only while in use, per punch) and the microphone. */
export const FORBIDDEN_IOS_KEYS: readonly string[] = [
  'NSLocationAlwaysAndWhenInUseUsageDescription',
  'NSLocationAlwaysUsageDescription',
  'NSMicrophoneUsageDescription',
];

/** Never in `UIBackgroundModes`. */
export const FORBIDDEN_IOS_BACKGROUND_MODES: readonly string[] = ['location', 'audio'];

interface ManifestEntry {
  $?: Record<string, string | undefined>;
}

/** The part of the introspected config that the check reads. */
export interface IntrospectedConfig {
  _internal?: {
    modResults?: {
      android?: {
        manifest?: {
          manifest?: {
            'uses-permission'?: ManifestEntry[];
            'uses-permission-sdk-23'?: ManifestEntry[];
            application?: ManifestEntry[];
          };
        };
      };
      ios?: { infoPlist?: Record<string, unknown> };
    };
  };
}

/** Every violation of the rules, in words; empty when the config passes. */
export function permissionViolations(config: IntrospectedConfig): string[] {
  const violations: string[] = [];
  const modResults = config._internal?.modResults;
  const manifest = modResults?.android?.manifest?.manifest;
  const infoPlist = modResults?.ios?.infoPlist;
  if (manifest === undefined || infoPlist === undefined) {
    return [
      'the introspected config has no AndroidManifest.xml or Info.plist (run `expo config --type introspect --json`)',
    ];
  }

  // Android grants both <uses-permission> and <uses-permission-sdk-23> (API 23 and later, every device of the app), and `blockedPermissions` of
  // Expo only removes the first: both go through the same rules. A <uses-permission tools:node="remove"> is the removal of a blocked permission,
  // not a declaration.
  const declared = [
    ...(manifest['uses-permission'] ?? []),
    ...(manifest['uses-permission-sdk-23'] ?? []),
  ]
    .filter((entry) => entry.$?.['tools:node'] !== 'remove')
    .map((entry) => entry.$?.['android:name'] ?? '');
  for (const permission of declared) {
    if (FORBIDDEN_ANDROID_PERMISSIONS.includes(permission)) {
      violations.push(`Android declares ${permission}, which PRV-014 forbids`);
    } else if (!ALLOWED_ANDROID_PERMISSIONS.includes(permission)) {
      violations.push(
        `Android declares ${permission}, which is not in ALLOWED_ANDROID_PERMISSIONS: add it there with its justification`,
      );
    }
  }

  const application = manifest.application?.[0]?.$;
  if (application?.['android:allowBackup'] !== 'false') {
    violations.push(
      'Android allows the backup of the app (SEC-041: android:allowBackup must be false)',
    );
  }

  for (const key of FORBIDDEN_IOS_KEYS) {
    if (key in infoPlist) {
      violations.push(`Info.plist declares ${key}, which PRV-014 forbids`);
    }
  }

  const modes = Array.isArray(infoPlist.UIBackgroundModes)
    ? (infoPlist.UIBackgroundModes as unknown[])
    : [];
  for (const mode of modes) {
    if (typeof mode === 'string' && FORBIDDEN_IOS_BACKGROUND_MODES.includes(mode)) {
      violations.push(`Info.plist declares UIBackgroundModes=${mode}, which PRV-014 forbids`);
    }
  }

  return violations;
}

/** The release variant only loads over HTTPS: App Transport Security without arbitrary loads, and no cleartext traffic on Android. */
export function releaseTransportViolations(config: IntrospectedConfig): string[] {
  const violations: string[] = [];
  const modResults = config._internal?.modResults;
  const ats = modResults?.ios?.infoPlist?.NSAppTransportSecurity as
    { NSAllowsArbitraryLoads?: unknown } | undefined;
  if (ats?.NSAllowsArbitraryLoads !== false) {
    violations.push(
      'Info.plist of the release variant allows arbitrary loads (NSAppTransportSecurity.NSAllowsArbitraryLoads must be false)',
    );
  }

  const application = modResults?.android?.manifest?.manifest?.application?.[0]?.$;
  if (application?.['android:usesCleartextTraffic'] !== 'false') {
    violations.push(
      'AndroidManifest.xml of the release variant allows cleartext traffic (android:usesCleartextTraffic must be false)',
    );
  }

  return violations;
}
