import { Buffer } from 'node:buffer';

import { describe, expect, it } from 'vitest';

import { Base64UrlError, decodeBase64Url, encodeBase64Url, isBase64Url, toHex } from '../base64url';

/** Small deterministic PRNG so the property tests are reproducible. */
function mulberry32(seed: number): () => number {
  let a = seed;
  return () => {
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

describe('encodeBase64Url', () => {
  it.each([
    [[], ''],
    [[0x61, 0x62, 0x63], 'YWJj'],
    [[0, 1, 2, 3, 4, 5, 6, 7, 8, 9], 'AAECAwQFBgcICQ'],
    [[0xfb, 0xff, 0xfe], '-__-'],
    [[0xfb, 0xff], '-_8'],
    [[0xfb], '-w'],
  ])('encodes %j as %s (URL-safe alphabet, no padding)', (bytes, expected) => {
    expect(encodeBase64Url(Uint8Array.from(bytes))).toBe(expected);
  });

  it('agrees with Node for every length from 0 to 130 bytes of pseudo-random data', () => {
    const random = mulberry32(7);
    for (let length = 0; length <= 130; length += 1) {
      const bytes = Uint8Array.from({ length }, () => Math.floor(random() * 256));
      expect(encodeBase64Url(bytes)).toBe(Buffer.from(bytes).toString('base64url'));
    }
  });
});

describe('decodeBase64Url', () => {
  it('round-trips pseudo-random data of every length from 0 to 130 bytes', () => {
    const random = mulberry32(11);
    for (let length = 0; length <= 130; length += 1) {
      const bytes = Uint8Array.from({ length }, () => Math.floor(random() * 256));
      expect(decodeBase64Url(encodeBase64Url(bytes))).toEqual(bytes);
    }
  });

  it.each([
    ['padding', 'YQ=='],
    ['the standard alphabet "+"', 'a+bc'],
    ['the standard alphabet "/"', 'a/bc'],
    ['whitespace', 'YW Jj'],
    ['a trailing newline', 'YWJj\n'],
    ['a length that cannot come from whole bytes (1 mod 4)', 'YWJjZ'],
    ['non-ASCII characters', 'YWJé'],
    ['a NUL character', 'YWJ\0'],
    ['non-canonical trailing bits after 1 byte', 'YR'],
    ['non-canonical trailing bits after 2 bytes', 'YWJ'],
  ])('rejects %s', (_name, text) => {
    expect(() => decodeBase64Url(text)).toThrow(Base64UrlError);
    expect(isBase64Url(text)).toBe(false);
  });

  it('accepts the canonical short forms', () => {
    expect(decodeBase64Url('YQ')).toEqual(Uint8Array.from([0x61]));
    expect(decodeBase64Url('YWI')).toEqual(Uint8Array.from([0x61, 0x62]));
    expect(isBase64Url('')).toBe(true);
  });
});

describe('isBase64Url', () => {
  it('is false for anything that is not a string', () => {
    expect(isBase64Url(undefined)).toBe(false);
    expect(isBase64Url(null)).toBe(false);
    expect(isBase64Url(12)).toBe(false);
    expect(isBase64Url(Uint8Array.from([1]))).toBe(false);
  });
});

describe('toHex', () => {
  it('writes lowercase hex with two digits per byte', () => {
    expect(toHex(Uint8Array.from([0, 1, 15, 16, 171, 255]))).toBe('00010f10abff');
    expect(toHex(new Uint8Array(0))).toBe('');
  });
});
