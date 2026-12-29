/** Source of random bytes. The app injects `expo-crypto` (native CSPRNG); the unit tests inject a seeded generator. */
export type RandomBytes = (count: number) => Uint8Array;
