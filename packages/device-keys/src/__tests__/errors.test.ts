import { describe, expect, it } from 'vitest';

import {
  DeviceKeysError,
  isDeviceKeysError,
  JS_ERROR_CODES,
  mapNativeError,
  NATIVE_ERROR_CODES,
} from '../errors';
import { codedError } from './fake-native';

describe('error codes', () => {
  it('lists exactly the codes of the native contract', () => {
    expect([...NATIVE_ERROR_CODES]).toEqual([
      'E_INVALID_ARGUMENT',
      'E_KEY_NOT_FOUND',
      'E_NO_SECURE_HARDWARE',
      'E_UNSUPPORTED',
      'E_UNSUPPORTED_PLATFORM',
      'E_ATTESTATION_FAILED',
      'E_INTEGRITY_FAILED',
      'E_SIGN_FAILED',
      'E_KEY_GENERATION_FAILED',
      'E_KEYSTORE_FAILURE',
    ]);
  });

  it('has exactly 10 native codes, all distinct and all in the E_ namespace', () => {
    expect(NATIVE_ERROR_CODES).toHaveLength(10);
    expect(new Set(NATIVE_ERROR_CODES).size).toBe(10);
    for (const code of NATIVE_ERROR_CODES) {
      expect(code).toMatch(/^E_[A-Z_]+$/);
    }
  });

  it('keeps the codes that only the JavaScript layer produces apart from the native ones', () => {
    expect([...JS_ERROR_CODES]).toEqual([
      'E_NATIVE_MODULE_UNAVAILABLE',
      'E_INVALID_NATIVE_RESPONSE',
      'E_UNKNOWN_NATIVE_ERROR',
    ]);
    for (const code of JS_ERROR_CODES) {
      expect(NATIVE_ERROR_CODES as readonly string[]).not.toContain(code);
    }
  });
});

describe('mapNativeError', () => {
  it.each(NATIVE_ERROR_CODES)(
    'maps a native %s to a DeviceKeysError with the same code and message',
    (code) => {
      const native = codedError(code, `message of ${code}`);
      const mapped = mapNativeError(native, 'sign');
      expect(mapped).toBeInstanceOf(DeviceKeysError);
      expect(mapped.code).toBe(code);
      expect(mapped.message).toBe(`message of ${code}`);
      expect(mapped.cause).toBe(native);
      expect(mapped.name).toBe('DeviceKeysError');
      expect(isDeviceKeysError(mapped)).toBe(true);
    },
  );

  it('writes a generic message when a contract code arrives without a message', () => {
    const mapped = mapNativeError(Object.assign(new Error(''), { code: 'E_SIGN_FAILED' }), 'sign');
    expect(mapped.code).toBe('E_SIGN_FAILED');
    expect(mapped.message).toBe('Native call "sign" failed with E_SIGN_FAILED');
  });

  it('returns a DeviceKeysError untouched', () => {
    const original = new DeviceKeysError('E_INVALID_ARGUMENT', 'bad alias');
    expect(mapNativeError(original, 'sign')).toBe(original);
  });

  it('replaces the message of an UNRECOGNIZED native error and keeps the original only as cause', () => {
    const native = codedError('ERR_SOMETHING_ELSE', 'leaks token=abc123 and key material');
    const mapped = mapNativeError(native, 'generateKey');
    expect(mapped.code).toBe('E_UNKNOWN_NATIVE_ERROR');
    expect(mapped.nativeCode).toBe('ERR_SOMETHING_ELSE');
    expect(mapped.message).toBe('Native call "generateKey" failed');
    expect(mapped.message).not.toContain('abc123');
    expect(mapped.cause).toBe(native);
  });

  it.each([
    ['a plain Error', new Error('boom')],
    ['a string', 'boom'],
    ['undefined', undefined],
    ['null', null],
    ['a number', 42],
    ['an object with a numeric code', { code: 7, message: 'x' }],
  ])('maps %s to E_UNKNOWN_NATIVE_ERROR', (_name, thrown) => {
    const mapped = mapNativeError(thrown, 'hasKey');
    expect(mapped.code).toBe('E_UNKNOWN_NATIVE_ERROR');
    expect(mapped.nativeCode).toBeUndefined();
    expect(mapped.message).toBe('Native call "hasKey" failed');
  });
});
