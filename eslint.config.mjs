// Root ESLint flat config (ESLint 10; BLK-F0-001, ADR-017, 05 §15.1). One config for the whole workspace: every
// package runs `eslint .` from its own directory and ESLint finds this file by walking up. Formatting is Prettier's
// job, so no stylistic-formatting rules live here.
import js from '@eslint/js';
import jornada from '@jornada/eslint-plugin';
import { defineConfig, globalIgnores } from 'eslint/config';
import jsxA11y from 'eslint-plugin-jsx-a11y';
import reactHooks from 'eslint-plugin-react-hooks';
import tseslint from 'typescript-eslint';

export default defineConfig(
  // Build output, generated code and tool caches are never linted. The Orval output of packages/api-client is generated
  // from openapi/v1.json (BLK-F0-010): CI regenerates it and fails if it differs, and tsc still type-checks it.
  globalIgnores([
    '**/node_modules/**',
    '**/dist/**',
    '**/build/**',
    '**/coverage/**',
    '**/.expo/**',
    '**/.turbo/**',
    'packages/api-client/src/generated/**',
    // Native projects of packages/device-keys (BLK-F0-002), by EXACT path (an `ios/` or `android/` folder elsewhere may
    // hold TypeScript that must be linted): hand-written Kotlin/Swift and the folders that `expo prebuild` generates in
    // its example app.
    'packages/device-keys/android/**',
    'packages/device-keys/ios/**',
    'packages/device-keys/example/android/**',
    'packages/device-keys/example/ios/**',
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

  // Plain JavaScript files (config files such as eslint.config.mjs) are not part of any tsconfig, so no type info.
  {
    files: ['**/*.{js,mjs,cjs}'],
    extends: [tseslint.configs.disableTypeChecked],
  },

  // Runtime code of packages/device-keys (BLK-F0-002) runs on Hermes (React Native), which has no Node globals: `Buffer`,
  // `process` and `node:*` modules must not slip into src/. It also must not read the clock behind the caller's back: the
  // wall clock travels inside the ClockSnapshot that the native module returns (05 §6.1, invariant 8 of AI-01 §4).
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

  // Small Node scripts of the BLK-F0-002 harness (summarize-results.mjs): they use the Node globals `process`, `console`
  // and `Buffer`.
  {
    files: ['packages/device-keys/example/scripts/*.mjs'],
    languageOptions: { globals: { process: 'readonly', console: 'readonly', Buffer: 'readonly' } },
  },

  // CommonJS configuration files that the Expo tooling requires by name (metro.config.js of the BLK-F0-002 harness).
  {
    files: ['packages/device-keys/example/*.js'],
    languageOptions: {
      sourceType: 'commonjs',
      globals: { module: 'writable', require: 'readonly', __dirname: 'readonly' },
    },
  },

  // React in the web (BLK-F0-010): the rules of hooks, and accessibility (09 §8, RNF-013: WCAG 2.2 AA) in every JSX file.
  {
    files: ['apps/web/**/*.tsx', 'packages/ui-web/**/*.tsx', 'packages/map/**/*.tsx'],
    extends: [reactHooks.configs.flat['recommended-latest'], jsxA11y.flatConfigs.recommended],
  },

  // React Native in the mobile app (BLK-F0-011): the rules of hooks. jsx-a11y is for the DOM; the accessibility rules of React Native
  // (eslint-plugin-react-native-a11y, TST-111) arrive with the first screens of the worker.
  {
    files: ['apps/mobile/**/*.tsx'],
    extends: [reactHooks.configs.flat['recommended-latest']],
  },

  // The CommonJS files at the root of apps/mobile that Metro and Jest load (their configs and singletons.js): Node's module globals.
  {
    files: ['apps/mobile/*.js'],
    languageOptions: {
      sourceType: 'commonjs',
      globals: { module: 'writable', require: 'readonly', __dirname: 'readonly' },
    },
  },

  // RNF-015 (05 §15.1): no visible text without i18n, in the UI code only; tests and packages/shared write what they need.
  // The kiosk app joins this list when it arrives.
  {
    files: [
      'apps/web/src/**/*.tsx',
      'packages/ui-web/src/**/*.tsx',
      'packages/map/src/**/*.tsx',
      'apps/mobile/app/**/*.tsx',
      'apps/mobile/src/**/*.tsx',
    ],
    ignores: ['**/*.test.tsx'],
    plugins: { jornada },
    rules: { 'jornada/no-literal-ui-text': 'error' },
  },
);
