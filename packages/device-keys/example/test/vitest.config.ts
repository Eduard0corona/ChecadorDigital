import { resolve } from 'node:path';

import { defineConfig } from 'vitest/config';

export default defineConfig({
  resolve: {
    alias: {
      // @jornada/device-keys imports expo-modules-core, which needs react-native (Flow syntax) and cannot load in Node.
      // The tests never reach native code (the pure core takes its signer and random source as parameters), so the same
      // stub that the package's own tests use makes the import harmless.
      'expo-modules-core': resolve(
        import.meta.dirname,
        '../../src/__tests__/stubs/expo-modules-core.ts',
      ),
    },
  },
  test: {
    environment: 'node',
    include: ['test/**/*.test.ts'],
  },
});
