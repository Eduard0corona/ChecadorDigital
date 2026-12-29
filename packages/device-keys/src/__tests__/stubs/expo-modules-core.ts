/**
 * Node-side stand-in for `expo-modules-core` (see vitest.config.ts). It only needs the one export that `native.ts`
 * imports, and it behaves like Expo does when the native module is not linked (Expo Go, web, plain Node).
 */
export function requireNativeModule(moduleName: string): never {
  throw new Error(`Cannot find native module '${moduleName}'`);
}
