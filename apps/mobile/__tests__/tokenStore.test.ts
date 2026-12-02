import { beforeEach, describe, expect, it, jest } from '@jest/globals';
import * as SecureStore from 'expo-secure-store';
import { secureTokenStore } from '../src/auth/tokenStore';

jest.mock('expo-secure-store', () => {
  const items = new Map<string, string>();
  return {
    // The value of the native constant does not matter: the store must pass this one.
    WHEN_UNLOCKED_THIS_DEVICE_ONLY: 5,
    getItemAsync: jest.fn((key: string) => Promise.resolve(items.get(key) ?? null)),
    setItemAsync: jest.fn((key: string, value: string) => {
      items.set(key, value);
      return Promise.resolve();
    }),
    deleteItemAsync: jest.fn((key: string) => {
      items.delete(key);
      return Promise.resolve();
    }),
  };
});

const options = { keychainAccessible: SecureStore.WHEN_UNLOCKED_THIS_DEVICE_ONLY };

beforeEach(async () => {
  await secureTokenStore.clear();
  jest.clearAllMocks();
});

describe('the refresh token in the secure store (SEC-039)', () => {
  it('keeps it in the Keychain or the Keystore, only while unlocked and only on this device', async () => {
    await secureTokenStore.write('refresh-1');

    expect(SecureStore.setItemAsync).toHaveBeenCalledWith(
      'jornada.refresh-token',
      'refresh-1',
      options,
    );
    await expect(secureTokenStore.read()).resolves.toBe('refresh-1');
    expect(SecureStore.getItemAsync).toHaveBeenCalledWith('jornada.refresh-token', options);
  });

  it('removes it', async () => {
    await secureTokenStore.write('refresh-1');
    await secureTokenStore.clear();

    await expect(secureTokenStore.read()).resolves.toBeNull();
    expect(SecureStore.deleteItemAsync).toHaveBeenCalledWith('jornada.refresh-token', options);
  });
});
