import { describe, expect, it } from 'vitest';

import { encodeUtf8, findLoneSurrogate, utf8ByteLength } from '../utf8';

describe('encodeUtf8', () => {
  it('matches TextEncoder for ASCII, BMP and astral characters', () => {
    const samples = [
      '',
      'ClockIn',
      'áéíóú ñ Ü',
      '日本語',
      '\u007f\u0080߿ࠀ￿',
      '  ',
      '😀 𝄞 \u{10ffff}',
      '\u0000\u001f',
    ];
    for (const sample of samples) {
      expect(encodeUtf8(sample)).toEqual(new TextEncoder().encode(sample));
      expect(utf8ByteLength(sample)).toBe(new TextEncoder().encode(sample).length);
    }
  });

  it('rejects a lone surrogate instead of replacing it with U+FFFD', () => {
    expect(() => encodeUtf8('a\ud800b')).toThrow(RangeError);
    expect(() => encodeUtf8('\udc00')).toThrow(RangeError);
    expect(() => encodeUtf8('x\ud83d')).toThrow(RangeError);
    expect(() => utf8ByteLength('\udc00\ud800')).toThrow(RangeError);
  });
});

describe('findLoneSurrogate', () => {
  it('returns the index of the first unpaired surrogate, or -1', () => {
    expect(findLoneSurrogate('plain')).toBe(-1);
    expect(findLoneSurrogate('😀')).toBe(-1);
    expect(findLoneSurrogate('a\ud800')).toBe(1);
    expect(findLoneSurrogate('\udc00a')).toBe(0);
    expect(findLoneSurrogate('\ud83d😀')).toBe(0);
  });
});
