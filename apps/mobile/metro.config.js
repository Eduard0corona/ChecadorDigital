// Metro of Expo (05 §15.3): the default config already understands the pnpm workspace (Expo SDK 52+ detects the monorepo), so the
// shared packages (@jornada/tokens, @jornada/i18n, @jornada/api-client) are bundled from source.
const path = require('node:path');
const { getDefaultConfig } = require('expo/metro-config');
const { singletonOf } = require('./singletons');

const config = getDefaultConfig(__dirname);

// React and TanStack Query resolve from the app whoever imports them (singletons.js).
const fromApp = path.join(__dirname, 'package.json');
const resolveRequest = config.resolver.resolveRequest;
config.resolver.resolveRequest = (context, moduleName, platform) => {
  const resolve = resolveRequest ?? context.resolveRequest;
  return singletonOf(moduleName) === undefined
    ? resolve(context, moduleName, platform)
    : resolve({ ...context, originModulePath: fromApp }, moduleName, platform);
};

module.exports = config;
