// Metro of Expo (05 §15.3): the default config already understands the pnpm workspace (Expo SDK 52+ detects the monorepo), so the
// shared packages (@jornada/tokens, @jornada/i18n) are bundled from source.
const { getDefaultConfig } = require('expo/metro-config');

module.exports = getDefaultConfig(__dirname);
