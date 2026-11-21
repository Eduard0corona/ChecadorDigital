/**
 * Access point to the native module, with an injection point for tests.
 *
 * `requireNativeModule` is resolved lazily on the first call (not at import time), so importing this package in Expo
 * Go, on the web or in plain Node does not crash: only calling a function without the module linked does, with a
 * clear `E_NATIVE_MODULE_UNAVAILABLE`.
 */
import { requireNativeModule } from 'expo-modules-core';

import { DeviceKeysError } from './errors';
import type { JornadaDeviceKeysNativeModule } from './types';

/** Name under which the Kotlin (`Name("JornadaDeviceKeys")`) and Swift modules register themselves. */
export const NATIVE_MODULE_NAME = 'JornadaDeviceKeys';

let injected: JornadaDeviceKeysNativeModule | undefined;
let resolved: JornadaDeviceKeysNativeModule | undefined;

/**
 * Replaces the native module (pass `undefined` to go back to the real one). For tests of this package and of the
 * packages that build on it (offline-queue); never call it from application code.
 */
export function setNativeModuleForTesting(module: JornadaDeviceKeysNativeModule | undefined): void {
  injected = module;
}

export function getNativeModule(): JornadaDeviceKeysNativeModule {
  if (injected !== undefined) {
    return injected;
  }
  if (resolved === undefined) {
    try {
      resolved = requireNativeModule<JornadaDeviceKeysNativeModule>(NATIVE_MODULE_NAME);
    } catch (cause) {
      throw new DeviceKeysError(
        'E_NATIVE_MODULE_UNAVAILABLE',
        `The native module "${NATIVE_MODULE_NAME}" is not available. It needs a development build (it does not run in Expo Go or on the web).`,
        { cause },
      );
    }
  }
  return resolved;
}
