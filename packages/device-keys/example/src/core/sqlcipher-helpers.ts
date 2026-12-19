import { toHex } from '@jornada/device-keys';

/**
 * `PRAGMA key` with a RAW 256-bit key. The `x'<64 hex>'` form tells SQLCipher to use the 32 bytes directly (no
 * passphrase derivation), which is what the offline queue does with the random key held in SecureStore (05 §6.3).
 */
export function pragmaKeyStatement(key: Uint8Array): string {
  if (key.length !== 32) {
    throw new RangeError('The SQLCipher key must be exactly 32 bytes (256 bits)');
  }
  return `PRAGMA key = "x'${toHex(key)}'"`;
}

/** True when `needle` appears anywhere inside `haystack` (byte search; the files here are a few KiB). */
export function containsBytes(haystack: Uint8Array, needle: Uint8Array): boolean {
  if (needle.length === 0) return true;
  const last = haystack.length - needle.length;
  outer: for (let start = 0; start <= last; start += 1) {
    for (let offset = 0; offset < needle.length; offset += 1) {
      if (haystack[start + offset] !== needle[offset]) continue outer;
    }
    return true;
  }
  return false;
}
