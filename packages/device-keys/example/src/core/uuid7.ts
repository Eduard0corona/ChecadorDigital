import { toHex } from '@jornada/device-keys';

import type { RandomBytes } from './random';

/** Largest value of the 48-bit millisecond timestamp of a UUIDv7. */
const MAX_UNIX_MS = 2 ** 48 - 1;

/**
 * UUID version 7 (RFC 9562): 48-bit Unix milliseconds, version nibble 7, 74 random bits, variant 10.
 * The harness uses it for the FICTITIOUS `clientPunchId`, `employeeId` and `deviceId` of the exported vectors.
 */
export function uuidV7(unixMs: number, random: RandomBytes): string {
  if (!Number.isSafeInteger(unixMs) || unixMs < 0 || unixMs > MAX_UNIX_MS) {
    throw new RangeError('unixMs must be an integer between 0 and 2^48-1');
  }
  const entropy = random(10);
  if (entropy.length !== 10) {
    throw new RangeError('random(10) must return exactly 10 bytes');
  }
  const bytes = new Uint8Array(16);
  // Big-endian 48-bit timestamp. Division instead of shifts: JavaScript bit operators are 32-bit.
  let rest = unixMs;
  for (let index = 5; index >= 0; index -= 1) {
    bytes[index] = rest % 256;
    rest = Math.floor(rest / 256);
  }
  bytes.set(entropy, 6);
  bytes[6] = 0x70 | ((bytes[6] ?? 0) & 0x0f);
  bytes[8] = 0x80 | ((bytes[8] ?? 0) & 0x3f);
  const hex = toHex(bytes);
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}
