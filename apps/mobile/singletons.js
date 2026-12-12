// One copy of the packages with module state (React and the cache of TanStack Query) in the bundle and in Jest: the app's. pnpm gives every workspace
// package its own node_modules, so @jornada/api-client, bundled from source, would otherwise import the React of the web (another version) and its
// hooks would run against a second React. metro.config.js and jest.config.js resolve these names, from any importer, from this directory.
const path = require('node:path');

const SINGLETONS = ['react', '@tanstack/react-query'];

/** The directory of the app's copy of a package. */
const singletonDir = (name) =>
  path.dirname(require.resolve(`${name}/package.json`, { paths: [__dirname] }));

/** The singleton a module name belongs to (`react/jsx-runtime` → `react`), or undefined. */
const singletonOf = (moduleName) =>
  SINGLETONS.find((name) => moduleName === name || moduleName.startsWith(`${name}/`));

module.exports = { SINGLETONS, singletonDir, singletonOf };
