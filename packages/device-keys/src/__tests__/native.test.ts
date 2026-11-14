import { afterEach, describe, expect, it } from 'vitest';

import { DeviceKeysError } from '../errors';
import { getNativeModule, NATIVE_MODULE_NAME, setNativeModuleForTesting } from '../native';
import { createFakeNative } from './fake-native';

afterEach(() => {
  setNativeModuleForTesting(undefined);
});

describe('getNativeModule', () => {
  it('asks Expo for the module registered as "JornadaDeviceKeys"', () => {
    expect(NATIVE_MODULE_NAME).toBe('JornadaDeviceKeys');
  });

  it('fails with E_NATIVE_MODULE_UNAVAILABLE when the module is not linked (Expo Go, web, Node)', () => {
    let failure: unknown;
    try {
      getNativeModule();
    } catch (error) {
      failure = error;
    }
    expect(failure).toBeInstanceOf(DeviceKeysError);
    expect((failure as DeviceKeysError).code).toBe('E_NATIVE_MODULE_UNAVAILABLE');
    expect((failure as DeviceKeysError).message).toContain('development build');
    expect((failure as DeviceKeysError).cause).toBeInstanceOf(Error);
  });

  it('returns the injected module, and goes back to the real lookup when the injection is cleared', () => {
    const fake = createFakeNative();
    setNativeModuleForTesting(fake.module);
    expect(getNativeModule()).toBe(fake.module);
    setNativeModuleForTesting(undefined);
    expect(() => getNativeModule()).toThrow(DeviceKeysError);
  });
});
