import Constants from 'expo-constants';
import { Platform } from 'react-native';

import type { PhoneDescription } from '../core/results';

/**
 * Describes the phone from what React Native exposes. SUPUESTO: no `expo-device` (its dependency `ua-parser-js@0.7.41`
 * fails the `trustPolicy: no-downgrade` of pnpm-workspace.yaml, and the exception is not ours to grant), so:
 * - Android: brand, manufacturer, model, release and SDK level come from `Platform.constants`. The serial number is
 *   NOT read (it is a device identifier and the harness does not need it).
 * - iOS: React Native does not expose the model, so the owner types it (for example "iPhone 15 Pro").
 */
export function describePhone(): PhoneDescription {
  const appVersion = Constants.expoConfig?.version ?? 'unknown';
  if (Platform.OS === 'android') {
    const c = Platform.constants;
    return {
      platform: 'android',
      model: `${c.Manufacturer} ${c.Model}`.trim(),
      osVersion: `Android ${c.Release} (API ${String(c.Version)})`,
      appVersion,
      extra: {
        brand: c.Brand,
        manufacturer: c.Manufacturer,
        model: c.Model,
        release: c.Release,
        apiLevel: c.Version,
        buildFingerprint: c.Fingerprint,
      },
    };
  }
  if (Platform.OS === 'ios') {
    const c = Platform.constants;
    return {
      platform: 'ios',
      model: '',
      osVersion: `iOS ${c.osVersion}`,
      appVersion,
      extra: { systemName: c.systemName, interfaceIdiom: c.interfaceIdiom },
    };
  }
  throw new Error('The harness only runs on Android and iOS development builds');
}
