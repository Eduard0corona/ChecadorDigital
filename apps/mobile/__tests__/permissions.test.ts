import { describe, expect, it } from '@jest/globals';
import {
  permissionViolations,
  releaseTransportViolations,
  type IntrospectedConfig,
} from '../scripts/permissions';

/** An introspected config like the one of Expo, with the permissions and Info.plist keys given. */
function config(
  permissions: { name: string; remove?: boolean }[],
  infoPlist: Record<string, unknown> = {},
  application: Record<string, string> = {},
): IntrospectedConfig {
  return {
    _internal: {
      modResults: {
        android: {
          manifest: {
            manifest: {
              'uses-permission': permissions.map(({ name, remove }) => ({
                $: { 'android:name': name, ...(remove ? { 'tools:node': 'remove' } : {}) },
              })),
              application: [
                {
                  $: {
                    'android:allowBackup': 'false',
                    'android:usesCleartextTraffic': 'false',
                    ...application,
                  },
                },
              ],
            },
          },
        },
        ios: {
          infoPlist: { NSAppTransportSecurity: { NSAllowsArbitraryLoads: false }, ...infoPlist },
        },
      },
    },
  };
}

describe('TST-077: the permissions of the app (PRV-014)', () => {
  it('passes with the allowed permissions and the removals of the blocked ones', () => {
    const resolved = config([
      { name: 'android.permission.INTERNET' },
      { name: 'android.permission.VIBRATE' },
      { name: 'android.permission.CAMERA' },
      { name: 'android.permission.ACCESS_BACKGROUND_LOCATION', remove: true },
      { name: 'android.permission.RECORD_AUDIO', remove: true },
    ]);

    expect(permissionViolations(resolved)).toEqual([]);
    expect(releaseTransportViolations(resolved)).toEqual([]);
  });

  it.each([
    'android.permission.ACCESS_BACKGROUND_LOCATION',
    'android.permission.FOREGROUND_SERVICE_LOCATION',
    'android.permission.RECORD_AUDIO',
  ])('fails when Android declares %s', (permission) => {
    expect(permissionViolations(config([{ name: permission }]))).toEqual([
      `Android declares ${permission}, which PRV-014 forbids`,
    ]);
  });

  it.each(['android.permission.ACCESS_BACKGROUND_LOCATION', 'android.permission.RECORD_AUDIO'])(
    'fails when Android declares %s with <uses-permission-sdk-23> (MINOR of #95)',
    (permission) => {
      const resolved = config([{ name: 'android.permission.INTERNET' }]);
      const manifest = resolved._internal?.modResults?.android?.manifest?.manifest;
      if (manifest === undefined) {
        throw new Error('the fixture has no manifest');
      }

      manifest['uses-permission-sdk-23'] = [{ $: { 'android:name': permission } }];

      expect(permissionViolations(resolved)).toEqual([
        `Android declares ${permission}, which PRV-014 forbids`,
      ]);
    },
  );

  it('fails on a permission that nobody declared and justified', () => {
    expect(permissionViolations(config([{ name: 'android.permission.READ_CONTACTS' }]))[0]).toMatch(
      /not in ALLOWED_ANDROID_PERMISSIONS/,
    );
  });

  it.each([
    'NSLocationAlwaysAndWhenInUseUsageDescription',
    'NSLocationAlwaysUsageDescription',
    'NSMicrophoneUsageDescription',
  ])('fails when Info.plist declares %s', (key) => {
    expect(permissionViolations(config([], { [key]: 'text' }))).toEqual([
      `Info.plist declares ${key}, which PRV-014 forbids`,
    ]);
  });

  it('fails on location or audio in the background on iOS', () => {
    expect(
      permissionViolations(
        config([], { UIBackgroundModes: ['remote-notification', 'location', 'audio'] }),
      ),
    ).toEqual([
      'Info.plist declares UIBackgroundModes=location, which PRV-014 forbids',
      'Info.plist declares UIBackgroundModes=audio, which PRV-014 forbids',
    ]);
  });

  it('fails when Android allows the backup (SEC-041)', () => {
    expect(permissionViolations(config([], {}, { 'android:allowBackup': 'true' }))).toEqual([
      'Android allows the backup of the app (SEC-041: android:allowBackup must be false)',
    ]);
  });

  it('fails when the release variant may load over cleartext', () => {
    expect(
      releaseTransportViolations(
        config(
          [],
          { NSAppTransportSecurity: { NSAllowsArbitraryLoads: true } },
          { 'android:usesCleartextTraffic': 'true' },
        ),
      ),
    ).toHaveLength(2);
  });

  it('fails closed on a config without the native files', () => {
    expect(permissionViolations({})).toHaveLength(1);
  });
});
