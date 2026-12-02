// Jest with the preset of Expo (jest-expo, 05 §15.3): React Native and the Expo modules mocked for Node. `pnpm --filter @jornada/mobile test`.
// The workspace packages are TypeScript source (no build), so Babel transforms them too.
/** @type {import('jest').Config} */
module.exports = {
  preset: 'jest-expo',
  setupFilesAfterEnv: ['<rootDir>/jest.setup.ts'],
  transformIgnorePatterns: [
    'node_modules/(?!(?:\\.pnpm/[^/]+/node_modules/)?((jest-)?react-native|@react-native(-community)?|expo(nent)?|@expo(nent)?/.*|@expo-google-fonts/.*|react-navigation|@react-navigation/.*|react-native-paper|react-native-svg|@jornada/.*))',
  ],
};
