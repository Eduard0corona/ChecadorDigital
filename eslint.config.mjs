// Root ESLint flat config (ESLint 10; BLK-F0-001, ADR-017, 05 §15.1). One config for the whole workspace: every
// package runs `eslint .` from its own directory and ESLint finds this file by walking up. Formatting is Prettier's
// job, so no stylistic-formatting rules live here.
import js from '@eslint/js';
import { defineConfig, globalIgnores } from 'eslint/config';
import tseslint from 'typescript-eslint';

export default defineConfig(
  // Build output, generated code and tool caches are never linted. Add generated folders here when they appear
  // (for example the Orval output of packages/api-client, BLK-F0-0xx).
  globalIgnores([
    '**/node_modules/**',
    '**/dist/**',
    '**/build/**',
    '**/coverage/**',
    '**/.expo/**',
    '**/.turbo/**',
    // Native projects, by EXACT path (an `ios/` or `android/` folder elsewhere may hold TypeScript that must be
    // linted): hand-written Kotlin/Swift of packages/device-keys and the folders that `expo prebuild` generates in the
    // example app. Add the exact paths of apps/mobile and apps/kiosk when they appear (BLK-F0-010 onwards).
    'packages/device-keys/android/**',
    'packages/device-keys/ios/**',
    'packages/device-keys/example/android/**',
    'packages/device-keys/example/ios/**',
    // 'packages/api-client/src/generated/**',
  ]),

  js.configs.recommended,

  // TypeScript: strict + stylistic rule sets WITH type information. A brand-new codebase pays nothing for the strict
  // preset now (rules such as no-floating-promises and no-misused-promises matter for the offline queue and sync code
  // that comes later), while turning it on later would mean fixing a large codebase.
  {
    files: ['**/*.{ts,tsx,mts,cts}'],
    extends: [tseslint.configs.strictTypeChecked, tseslint.configs.stylisticTypeChecked],
    languageOptions: {
      parserOptions: {
        // The project service picks the nearest tsconfig.json of each file, so every package keeps its own. A .ts file
        // that no tsconfig includes (for example a vitest.config.ts) fails to lint: add it to that package's "include".
        projectService: true,
        tsconfigRootDir: import.meta.dirname,
      },
    },
    rules: {
      // Unused values are errors, but a leading underscore marks "intentionally unused" (callbacks, destructuring).
      '@typescript-eslint/no-unused-vars': [
        'error',
        {
          argsIgnorePattern: '^_',
          varsIgnorePattern: '^_',
          caughtErrorsIgnorePattern: '^_',
          destructuredArrayIgnorePattern: '^_',
        },
      ],
      // Type-only imports are written as a top-level `import type { A }`, which is erased completely. This matches
      // verbatimModuleSyntax in tsconfig.base.json; `import { type A }` would leave an empty `import {} from` behind.
      '@typescript-eslint/consistent-type-imports': 'error',
      '@typescript-eslint/no-import-type-side-effects': 'error',
    },
  },

  // Runtime code of packages/device-keys runs on Hermes (React Native), which has no Node globals: `Buffer`, `process`
  // and `node:*` modules must not slip into src/. It also must not read the clock behind the caller's back: the wall
  // clock travels inside the ClockSnapshot that the native module returns (05 §6.1, invariant 8 of AI-01 §4).
  {
    files: ['packages/device-keys/src/**/*.ts'],
    ignores: ['packages/device-keys/src/**/__tests__/**', 'packages/device-keys/src/**/*.test.ts'],
    rules: {
      'no-restricted-globals': [
        'error',
        { name: 'Buffer', message: 'Not available in Hermes: use Uint8Array and base64url.ts.' },
        { name: 'process', message: 'Not available in Hermes.' },
        { name: 'require', message: 'Use ES imports.' },
        { name: '__dirname', message: 'Not available in Hermes.' },
        { name: '__filename', message: 'Not available in Hermes.' },
      ],
      'no-restricted-imports': [
        'error',
        { patterns: [{ group: ['node:*'], message: 'Node built-ins do not exist in Hermes.' }] },
      ],
      'no-restricted-syntax': [
        'error',
        {
          selector: "CallExpression[callee.object.name='Date'][callee.property.name='now']",
          message: 'No hidden clock reads: use the wallClockEpochMs of a ClockSnapshot.',
        },
        {
          selector: "NewExpression[callee.name='Date'][arguments.length=0]",
          message: 'No hidden clock reads: use the wallClockEpochMs of a ClockSnapshot.',
        },
      ],
    },
  },

  // Plain JavaScript files (config files such as eslint.config.mjs) are not part of any tsconfig, so no type info.
  {
    files: ['**/*.{js,mjs,cjs}'],
    extends: [tseslint.configs.disableTypeChecked],
  },

  // Small Node scripts of the BLK-F0-002 harness (summarize-results.mjs): they use the Node globals `process`,
  // `console` and `Buffer`.
  {
    files: ['packages/device-keys/example/scripts/*.mjs'],
    languageOptions: { globals: { process: 'readonly', console: 'readonly', Buffer: 'readonly' } },
  },

  // CommonJS configuration files that the Expo tooling requires by name (metro.config.js of the BLK-F0-002 harness):
  // `module`, `require` and `__dirname` are Node globals that ESLint does not know without a globals package.
  {
    files: ['packages/device-keys/example/*.js'],
    languageOptions: {
      sourceType: 'commonjs',
      globals: { module: 'writable', require: 'readonly', __dirname: 'readonly' },
    },
  },

  // EXTENSION POINT (BLK-F0-010, RNF-015): the lint rule that forbids user-visible string literals without i18n goes
  // here, scoped to the UI code only, e.g.:
  //   { files: ['apps/web/src/**/*.{ts,tsx}', 'apps/mobile/**/*.{ts,tsx}', 'apps/kiosk/**/*.{ts,tsx}'], rules: { ... } }
  // It must not apply to packages/shared or to test files. The rule is NOT implemented in BLK-F0-001.
);
