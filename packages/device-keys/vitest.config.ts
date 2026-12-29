import { resolve } from 'node:path';

import { defineConfig } from 'vitest/config';

export default defineConfig({
  resolve: {
    alias: {
      // `expo-modules-core` pulls in react-native (Flow syntax), which Node cannot load. Tests never reach real native
      // code: they inject a fake module through setNativeModuleForTesting, and this stub makes the default lookup fail
      // in the same way it does outside a development build.
      'expo-modules-core': resolve(import.meta.dirname, 'src/__tests__/stubs/expo-modules-core.ts'),
    },
  },
  test: {
    environment: 'node',
    // Only the package sources: example/ (the device harness) and the native folders are not run by Vitest.
    include: ['src/**/*.test.ts'],
  },
});
