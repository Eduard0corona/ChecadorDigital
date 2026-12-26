import { describe, expect, it } from 'vitest';

import { canonicalizeJcs, canonicalizeJcsToUtf8, JCS_MAX_DEPTH, JcsError } from '../jcs';

/**
 * Expected values in this file were produced with Python:
 *   json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False)
 * which, on the restricted domain of 05 §5.3, is what JCS (RFC 8785) must equal.
 */

/** The envelope example of 05 §6.2 with fictitious data (no personal data). */
const ENVELOPE = {
  v: 1,
  clientPunchId: '0193f2a9-7c1e-7b3a-8f55-3d2b1c0a9e11',
  employeeId: '00000000-0000-4000-8000-000000000001',
  deviceId: '00000000-0000-4000-8000-0000000000d1',
  deviceSeq: 311,
  type: 'ClockIn',
  time: {
    deviceWallClock: '2027-01-15T09:02:30.000-06:00',
    monotonicNs: '812345678901234',
    bootId: '57',
    lastSync: {
      serverInstant: '2027-01-15T13:00:04.210Z',
      monotonicNs: '805145600000000',
      bootId: '57',
      timeToken: 'q0Zr',
    },
  },
  captureTz: 'America/Mexico_City',
  evidence: {
    location: {
      lat: '19.432608',
      lon: '-99.133209',
      accuracyM: 12,
      fixAt: '2027-01-15T15:02:25.000Z',
      mocked: false,
      approximate: false,
    },
    qr: 'JQR1.K7Q3.56912340.AB3D',
    selfieSha256: '0f'.repeat(32),
  },
  comment: null,
  appVersion: '1.6.0',
};

const ENVELOPE_JCS =
  '{"appVersion":"1.6.0","captureTz":"America/Mexico_City","clientPunchId":"0193f2a9-7c1e-7b3a-8f55-3d2b1c0a9e11","comment":null,"deviceId":"00000000-0000-4000-8000-0000000000d1","deviceSeq":311,"employeeId":"00000000-0000-4000-8000-000000000001","evidence":{"location":{"accuracyM":12,"approximate":false,"fixAt":"2027-01-15T15:02:25.000Z","lat":"19.432608","lon":"-99.133209","mocked":false},"qr":"JQR1.K7Q3.56912340.AB3D","selfieSha256":"0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f"},"time":{"bootId":"57","deviceWallClock":"2027-01-15T09:02:30.000-06:00","lastSync":{"bootId":"57","monotonicNs":"805145600000000","serverInstant":"2027-01-15T13:00:04.210Z","timeToken":"q0Zr"},"monotonicNs":"812345678901234"},"type":"ClockIn","v":1}';

function codeOf(action: () => unknown): string {
  try {
    action();
  } catch (error) {
    if (error instanceof JcsError) {
      return error.code;
    }
    throw error;
  }
  return 'NO_ERROR';
}

describe('canonicalizeJcs: conformance (golden values from Python json.dumps)', () => {
  it('sorts object keys and writes no whitespace', () => {
    expect(canonicalizeJcs({ b: 1, a: 2, c: { z: null, y: [3, 2, 1] } })).toBe(
      '{"a":2,"b":1,"c":{"y":[3,2,1],"z":null}}',
    );
  });

  it('sorts keys by UTF-16 code unit (ASCII order: digits, uppercase, "_", lowercase, "~")', () => {
    const keys = {
      a: 1,
      B: 2,
      _: 3,
      '0': 4,
      'a.b': 5,
      'a-b': 6,
      '~': 7,
      '': 8,
      Z: 9,
      aa: 10,
      'a b': 11,
    };
    expect(canonicalizeJcs(keys)).toBe(
      '{"":8,"0":4,"B":2,"Z":9,"_":3,"a":1,"a b":11,"a-b":6,"a.b":5,"aa":10,"~":7}',
    );
  });

  it('writes booleans, null, empty containers and safe integers', () => {
    expect(canonicalizeJcs({ t: true, f: false, n: null, e: [], o: {} })).toBe(
      '{"e":[],"f":false,"n":null,"o":{},"t":true}',
    );
    expect(canonicalizeJcs([0, -1, 9007199254740991, -9007199254740991, 1, 10, 100])).toBe(
      '[0,-1,9007199254740991,-9007199254740991,1,10,100]',
    );
  });

  it('escapes only quote, backslash and C0 controls (short forms, \\u00xx in lowercase hex)', () => {
    expect(canonicalizeJcs('\u0000\u0001\u0007\u0008\u0009\u000a\u000b\u000c\u000d\u001f ')).toBe(
      '"\\u0000\\u0001\\u0007\\b\\t\\n\\u000b\\f\\r\\u001f "',
    );
    expect(canonicalizeJcs('say "hi" \\ back')).toBe('"say \\"hi\\" \\\\ back"');
  });

  it('writes everything else literally: < > & U+007F U+2028 U+2029 and non-ASCII', () => {
    expect(canonicalizeJcs('</>& \u007f    ')).toBe('"</>& \u007f    "');
    expect(canonicalizeJcs('áéíóú ñ Ü 日本語 😀 𝄞')).toBe('"áéíóú ñ Ü 日本語 😀 𝄞"');
  });

  it('canonicalizes the punch envelope of 05 §6.2', () => {
    expect(canonicalizeJcs(ENVELOPE)).toBe(ENVELOPE_JCS);
  });

  it('does not depend on the order in which keys were inserted', () => {
    const reversed = Object.fromEntries(Object.entries(ENVELOPE).reverse());
    expect(canonicalizeJcs(reversed)).toBe(ENVELOPE_JCS);
  });

  it('is idempotent: parsing the output and canonicalizing again gives the same text', () => {
    expect(canonicalizeJcs(JSON.parse(ENVELOPE_JCS))).toBe(ENVELOPE_JCS);
  });

  it('accepts objects without a prototype and the safe-integer extremes', () => {
    const bare = Object.create(null) as Record<string, unknown>;
    bare.k = Number.MAX_SAFE_INTEGER;
    bare.j = Number.MIN_SAFE_INTEGER;
    expect(canonicalizeJcs(bare)).toBe('{"j":-9007199254740991,"k":9007199254740991}');
  });

  it('produces the UTF-8 of the canonical text (non-ASCII literal, 4 bytes for an emoji)', () => {
    const bytes = canonicalizeJcsToUtf8({ comment: 'ñ😀' });
    expect(bytes).toEqual(new TextEncoder().encode('{"comment":"ñ😀"}'));
    expect(bytes.length).toBe('{"comment":"'.length + 2 + 4 + '"}'.length);
  });
});

describe('canonicalizeJcs: agrees with an independent oracle on pseudo-random documents', () => {
  // JSON.stringify writes strings and primitives exactly as RFC 8785 requires (minimal escapes, lowercase \u00xx), so
  // this oracle only adds the structure on its own: members sorted by code unit and written in that order. It does not
  // rely on object enumeration order (JavaScript lists integer-like keys such as "9" before "10").
  function oracle(value: unknown): string {
    if (Array.isArray(value)) {
      return `[${value.map(oracle).join(',')}]`;
    }
    if (typeof value === 'object' && value !== null) {
      const record = value as Record<string, unknown>;
      const members = Object.keys(record)
        .sort()
        .map((key) => `${JSON.stringify(key)}:${oracle(record[key])}`);
      return `{${members.join(',')}}`;
    }
    return JSON.stringify(value);
  }

  function mulberry32(seed: number): () => number {
    let a = seed;
    return () => {
      a = (a + 0x6d2b79f5) | 0;
      let t = Math.imul(a ^ (a >>> 15), 1 | a);
      t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }

  const STRING_ALPHABET = [
    ...Array.from('abcXYZ019 _-./:'),
    '"',
    '\\',
    '\u0000',
    '\u0008',
    '\n',
    '\u001f',
    '\u007f',
    '<',
    '&',
    ' ',
    'ñ',
    '日',
    '😀',
  ];
  const KEY_ALPHABET = [...Array.from('abzAZ09_-. '), '"', '\\', '\n', '\u0001'];

  it('matches on 500 generated documents', () => {
    const random = mulberry32(2027);
    const pick = <T>(items: readonly T[]): T => items[Math.floor(random() * items.length)] as T;
    const text = (alphabet: readonly string[], max: number): string =>
      Array.from({ length: Math.floor(random() * max) }, () => pick(alphabet)).join('');
    const make = (depth: number): unknown => {
      const kind = Math.floor(random() * (depth >= 4 ? 5 : 7));
      switch (kind) {
        case 0:
          return null;
        case 1:
          return random() < 0.5;
        case 2:
          return Math.floor((random() - 0.5) * 2 * Number.MAX_SAFE_INTEGER);
        case 3:
          return Math.floor(random() * 1000) - 500;
        case 4:
          return text(STRING_ALPHABET, 12);
        case 5:
          return Array.from({ length: Math.floor(random() * 4) }, () => make(depth + 1));
        default:
          return Object.fromEntries(
            Array.from({ length: Math.floor(random() * 5) }, () => [
              text(KEY_ALPHABET, 5),
              make(depth + 1),
            ]),
          );
      }
    };
    for (let i = 0; i < 500; i += 1) {
      const document = make(0);
      expect(canonicalizeJcs(document)).toBe(oracle(document));
    }
  });
});

describe('canonicalizeJcs: rejections', () => {
  it.each([
    ['a float', 1.5, 'JCS_NOT_SAFE_INTEGER'],
    ['a float that looks like coordinates', 19.432608, 'JCS_NOT_SAFE_INTEGER'],
    ['an integer above 2^53-1', 9007199254740992, 'JCS_NOT_SAFE_INTEGER'],
    ['an integer below -(2^53-1)', -9007199254740992, 'JCS_NOT_SAFE_INTEGER'],
    ['NaN', Number.NaN, 'JCS_NOT_SAFE_INTEGER'],
    ['Infinity', Number.POSITIVE_INFINITY, 'JCS_NOT_SAFE_INTEGER'],
    ['negative zero', -0, 'JCS_NEGATIVE_ZERO'],
    ['undefined', undefined, 'JCS_UNSUPPORTED_VALUE'],
    ['a bigint', 10n, 'JCS_UNSUPPORTED_VALUE'],
    ['a function', () => 1, 'JCS_UNSUPPORTED_VALUE'],
    ['a symbol', Symbol('s'), 'JCS_UNSUPPORTED_VALUE'],
    ['a Date', new Date(0), 'JCS_NOT_PLAIN_OBJECT'],
    ['a Map', new Map(), 'JCS_NOT_PLAIN_OBJECT'],
    ['a Set', new Set(), 'JCS_NOT_PLAIN_OBJECT'],
    ['a typed array', new Uint8Array(2), 'JCS_NOT_PLAIN_OBJECT'],
    [
      'a class instance',
      new (class Point {
        x = 1;
      })(),
      'JCS_NOT_PLAIN_OBJECT',
    ],
    ['a lone high surrogate', '\ud800', 'JCS_LONE_SURROGATE'],
    ['a lone low surrogate', 'x\udc00', 'JCS_LONE_SURROGATE'],
  ])('rejects %s', (_name, value, code) => {
    expect(codeOf(() => canonicalizeJcs(value))).toBe(code);
  });

  it('rejects non-ASCII object keys', () => {
    expect(codeOf(() => canonicalizeJcs({ ñ: 1 }))).toBe('JCS_NON_ASCII_KEY');
    expect(codeOf(() => canonicalizeJcs({ '😀': 1 }))).toBe('JCS_NON_ASCII_KEY');
  });

  it('rejects undefined, bigint and floats nested inside containers', () => {
    expect(codeOf(() => canonicalizeJcs({ a: undefined }))).toBe('JCS_UNSUPPORTED_VALUE');
    expect(codeOf(() => canonicalizeJcs([1, undefined]))).toBe('JCS_UNSUPPORTED_VALUE');
    expect(codeOf(() => canonicalizeJcs({ evidence: { accuracyM: 12.5 } }))).toBe(
      'JCS_NOT_SAFE_INTEGER',
    );
  });

  it('rejects sparse arrays and arrays with extra properties', () => {
    const sparse = new Array<number>(3);
    sparse[0] = 1;
    sparse[2] = 3;
    expect(codeOf(() => canonicalizeJcs(sparse))).toBe('JCS_INVALID_ARRAY');
    expect(codeOf(() => canonicalizeJcs(Object.assign([1], { extra: true })))).toBe(
      'JCS_INVALID_ARRAY',
    );
  });

  it('rejects symbol keys and accessor properties', () => {
    expect(codeOf(() => canonicalizeJcs({ [Symbol('k')]: 1 }))).toBe('JCS_NOT_PLAIN_OBJECT');
    const withGetter = {
      get secret(): number {
        return 1;
      },
    };
    expect(codeOf(() => canonicalizeJcs(withGetter))).toBe('JCS_NOT_PLAIN_OBJECT');
  });

  it('fails cleanly on a cyclic structure and on nesting deeper than the limit', () => {
    const cyclic: Record<string, unknown> = {};
    cyclic.self = cyclic;
    expect(codeOf(() => canonicalizeJcs(cyclic))).toBe('JCS_MAX_DEPTH');

    let deep: unknown = 1;
    for (let i = 0; i < JCS_MAX_DEPTH + 1; i += 1) {
      deep = [deep];
    }
    expect(codeOf(() => canonicalizeJcs(deep))).toBe('JCS_MAX_DEPTH');

    let allowed: unknown = 1;
    for (let i = 0; i < JCS_MAX_DEPTH; i += 1) {
      allowed = [allowed];
    }
    expect(() => canonicalizeJcs(allowed)).not.toThrow();
  });

  it('reports the path of the problem and never the value (envelopes carry personal data)', () => {
    const secret = 'PERSONAL-DATA-4242';
    try {
      canonicalizeJcs({ evidence: { location: { accuracyM: 12.5, note: secret } } });
      expect.unreachable('should have thrown');
    } catch (error) {
      expect(error).toBeInstanceOf(JcsError);
      const jcsError = error as JcsError;
      expect(jcsError.path).toBe('$.evidence.location.accuracyM');
      expect(jcsError.message).not.toContain(secret);
      expect(jcsError.message).not.toContain('12.5');
    }
    try {
      canonicalizeJcs({ list: ['ok', `${secret}\ud800`] });
      expect.unreachable('should have thrown');
    } catch (error) {
      const jcsError = error as JcsError;
      expect(jcsError.path).toBe('$.list[1]');
      expect(jcsError.message).not.toContain(secret);
    }
  });
});
