import * as SecureStore from 'expo-secure-store';

/** Where the refresh token of the session lives between launches; the access token (15 min) stays in memory only. */
export interface TokenStore {
  read: () => Promise<string | null>;
  write: (refreshToken: string) => Promise<void>;
  clear: () => Promise<void>;
}

const KEY = 'jornada.refresh-token';

/**
 * SEC-039 and 05 §15.3: the Keychain on iOS and the Keystore on Android (`expo-secure-store`), never AsyncStorage. `WHEN_UNLOCKED_THIS_DEVICE_ONLY`:
 * readable only while the device is unlocked, and never copied to a backup or to another device (with `allowBackup=false` on Android).
 * SUPUESTO: the background sync of the offline queue (BLK-F1-014) may need `AFTER_FIRST_UNLOCK_THIS_DEVICE_ONLY`; that block decides it.
 */
const OPTIONS: SecureStore.SecureStoreOptions = {
  keychainAccessible: SecureStore.WHEN_UNLOCKED_THIS_DEVICE_ONLY,
};

export const secureTokenStore: TokenStore = {
  read: () => SecureStore.getItemAsync(KEY, OPTIONS),
  write: (refreshToken) => SecureStore.setItemAsync(KEY, refreshToken, OPTIONS),
  clear: () => SecureStore.deleteItemAsync(KEY, OPTIONS),
};
