/**
 * base64url (RFC 4648 §5) WITHOUT padding, strict.
 *
 * Every binary value that crosses the native bridge or the API (signatures, digests, challenges, JWK coordinates) uses
 * this form (05 §5.3, 07 §4.3). The decoder is strict on purpose: it rejects padding, whitespace, the standard
 * alphabet ("+", "/"), a length that cannot come from whole bytes, and non-canonical trailing bits, so two different
 * strings never decode to the same bytes.
 */

const ALPHABET = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_';

/** Maps a char code (0..127) to its 6-bit value, or -1 when it is not in the alphabet. */
const DECODE_TABLE: Int8Array = (() => {
  const table = new Int8Array(128).fill(-1);
  for (let value = 0; value < ALPHABET.length; value += 1) {
    table[ALPHABET.charCodeAt(value)] = value;
  }
  return table;
})();

export class Base64UrlError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'Base64UrlError';
  }
}

export function encodeBase64Url(bytes: Uint8Array): string {
  const chunks: string[] = [];
  const full = bytes.length - (bytes.length % 3);
  for (let i = 0; i < full; i += 3) {
    const n = ((bytes[i] ?? 0) << 16) | ((bytes[i + 1] ?? 0) << 8) | (bytes[i + 2] ?? 0);
    chunks.push(
      ALPHABET.charAt((n >> 18) & 63) +
        ALPHABET.charAt((n >> 12) & 63) +
        ALPHABET.charAt((n >> 6) & 63) +
        ALPHABET.charAt(n & 63),
    );
  }
  const rest = bytes.length - full;
  if (rest === 1) {
    const n = (bytes[full] ?? 0) << 16;
    chunks.push(ALPHABET.charAt((n >> 18) & 63) + ALPHABET.charAt((n >> 12) & 63));
  } else if (rest === 2) {
    const n = ((bytes[full] ?? 0) << 16) | ((bytes[full + 1] ?? 0) << 8);
    chunks.push(
      ALPHABET.charAt((n >> 18) & 63) +
        ALPHABET.charAt((n >> 12) & 63) +
        ALPHABET.charAt((n >> 6) & 63),
    );
  }
  return chunks.join('');
}

function sextet(text: string, index: number): number {
  const code = text.charCodeAt(index);
  const value = code < 128 ? (DECODE_TABLE[code] ?? -1) : -1;
  if (value < 0) {
    throw new Base64UrlError(`Invalid base64url character at position ${String(index)}`);
  }
  return value;
}

/** Decodes strict unpadded base64url. Throws {@link Base64UrlError} on any deviation from the canonical form. */
export function decodeBase64Url(text: string): Uint8Array {
  const rest = text.length % 4;
  if (rest === 1) {
    throw new Base64UrlError('Invalid base64url length');
  }
  const full = text.length - rest;
  const bytes = new Uint8Array((full / 4) * 3 + (rest === 0 ? 0 : rest - 1));
  let offset = 0;
  for (let i = 0; i < full; i += 4) {
    const n =
      (sextet(text, i) << 18) |
      (sextet(text, i + 1) << 12) |
      (sextet(text, i + 2) << 6) |
      sextet(text, i + 3);
    bytes[offset++] = (n >> 16) & 0xff;
    bytes[offset++] = (n >> 8) & 0xff;
    bytes[offset++] = n & 0xff;
  }
  if (rest === 2) {
    const a = sextet(text, full);
    const b = sextet(text, full + 1);
    if ((b & 0x0f) !== 0) {
      throw new Base64UrlError('Non-canonical base64url (unused trailing bits are not zero)');
    }
    bytes[offset] = (a << 2) | (b >> 4);
  } else if (rest === 3) {
    const a = sextet(text, full);
    const b = sextet(text, full + 1);
    const c = sextet(text, full + 2);
    if ((c & 0x03) !== 0) {
      throw new Base64UrlError('Non-canonical base64url (unused trailing bits are not zero)');
    }
    bytes[offset++] = (a << 2) | (b >> 4);
    bytes[offset] = ((b & 0x0f) << 4) | (c >> 2);
  }
  return bytes;
}

export function isBase64Url(text: unknown): text is string {
  if (typeof text !== 'string') {
    return false;
  }
  try {
    decodeBase64Url(text);
    return true;
  } catch {
    return false;
  }
}

/** Lowercase hexadecimal of `bytes` (the form of every SHA-256 in the vector files). */
export function toHex(bytes: Uint8Array): string {
  const digits: string[] = [];
  for (const byte of bytes) {
    digits.push((byte < 16 ? '0' : '') + byte.toString(16));
  }
  return digits.join('');
}
