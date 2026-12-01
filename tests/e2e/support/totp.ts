import { createHmac } from 'node:crypto';

/**
 * The codes of an authenticator app (RFC 6238: HMAC-SHA1, 30-second steps, 6 digits), what the person's phone would
 * show for the key that EnrollAuthenticator displays (base32, in groups of four, lowercase).
 */
const ALPHABET = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';

/** The 30-second step of a time (milliseconds since the epoch). */
export const stepOf = (time: number): number => Math.floor(time / 30_000);

/** The code of the key in that step. */
export function totp(key: string, step: number): string {
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(step));
  const hmac = createHmac('sha1', base32(key)).update(counter).digest();
  const offset = (hmac.at(-1) ?? 0) & 0x0f;
  return ((hmac.readUInt32BE(offset) & 0x7fffffff) % 1_000_000).toString().padStart(6, '0');
}

function base32(key: string): Buffer {
  const bytes: number[] = [];
  let value = 0;
  let bits = 0;
  for (const char of key.replace(/[\s=]/g, '').toUpperCase()) {
    const index = ALPHABET.indexOf(char);
    if (index < 0) {
      throw new Error('The key is not base32.');
    }

    // At most 12 bits are pending (7 left over plus 5 new), so the mask never drops one that is still needed.
    value = ((value << 5) | index) & 0xfff;
    bits += 5;
    if (bits >= 8) {
      bytes.push((value >>> (bits - 8)) & 0xff);
      bits -= 8;
    }
  }

  return Buffer.from(bytes);
}
