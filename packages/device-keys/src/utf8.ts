/**
 * UTF-8 encoding without `TextEncoder` or `Buffer`, so the bytes that get signed do not depend on a platform API.
 *
 * Hermes (React Native) and Node agree on well-formed input, and this module REJECTS lone surrogates instead of
 * replacing them with U+FFFD (what `TextEncoder` does): a signed payload must never be silently altered.
 */

/** Index of the first lone (unpaired) UTF-16 surrogate in `text`, or -1 when the string is well formed. */
export function findLoneSurrogate(text: string): number {
  for (let i = 0; i < text.length; i += 1) {
    const unit = text.charCodeAt(i);
    if (unit >= 0xd800 && unit <= 0xdbff) {
      const next = text.charCodeAt(i + 1);
      if (next >= 0xdc00 && next <= 0xdfff) {
        i += 1;
      } else {
        return i;
      }
    } else if (unit >= 0xdc00 && unit <= 0xdfff) {
      return i;
    }
  }
  return -1;
}

/** Number of bytes of the UTF-8 encoding of `text`. Throws `RangeError` on a lone surrogate. */
export function utf8ByteLength(text: string): number {
  let length = 0;
  for (let i = 0; i < text.length; i += 1) {
    const unit = text.charCodeAt(i);
    if (unit < 0x80) {
      length += 1;
    } else if (unit < 0x800) {
      length += 2;
    } else if (unit >= 0xd800 && unit <= 0xdfff) {
      const next = text.charCodeAt(i + 1);
      if (unit <= 0xdbff && next >= 0xdc00 && next <= 0xdfff) {
        length += 4;
        i += 1;
      } else {
        throw new RangeError('Cannot encode a lone surrogate as UTF-8');
      }
    } else {
      length += 3;
    }
  }
  return length;
}

/** UTF-8 bytes of `text`. Throws `RangeError` on a lone surrogate. */
export function encodeUtf8(text: string): Uint8Array {
  const bytes = new Uint8Array(utf8ByteLength(text));
  let offset = 0;
  for (let i = 0; i < text.length; i += 1) {
    const unit = text.charCodeAt(i);
    if (unit < 0x80) {
      bytes[offset++] = unit;
    } else if (unit < 0x800) {
      bytes[offset++] = 0xc0 | (unit >> 6);
      bytes[offset++] = 0x80 | (unit & 0x3f);
    } else if (unit >= 0xd800 && unit <= 0xdbff) {
      // utf8ByteLength already proved that a low surrogate follows.
      const codePoint = 0x10000 + ((unit - 0xd800) << 10) + (text.charCodeAt(i + 1) - 0xdc00);
      i += 1;
      bytes[offset++] = 0xf0 | (codePoint >> 18);
      bytes[offset++] = 0x80 | ((codePoint >> 12) & 0x3f);
      bytes[offset++] = 0x80 | ((codePoint >> 6) & 0x3f);
      bytes[offset++] = 0x80 | (codePoint & 0x3f);
    } else {
      bytes[offset++] = 0xe0 | (unit >> 12);
      bytes[offset++] = 0x80 | ((unit >> 6) & 0x3f);
      bytes[offset++] = 0x80 | (unit & 0x3f);
    }
  }
  return bytes;
}
