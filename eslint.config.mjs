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
