// Metro config of the BLK-F0-002 harness inside the pnpm workspace (ADR-017, 05 section 15.1).
//
// Expo SDK 58 detects the monorepo by itself: `getDefaultConfig` adds the workspace root to `watchFolders` and the
// root `node_modules` to the resolution paths, and it follows the symlinks that pnpm's isolated linker creates
// (node_modules/@jornada/device-keys -> ../../../). So no manual watchFolders / nodeModulesPaths / extraNodeModules are
// needed. Validated with `pnpm --filter @jornada/device-keys-example exec expo export` for android and ios (see
// docs/development/blk-f0-002-guia-de-dispositivos.md, section "Metro y pnpm").
const { getDefaultConfig } = require('expo/metro-config');

module.exports = getDefaultConfig(__dirname);
