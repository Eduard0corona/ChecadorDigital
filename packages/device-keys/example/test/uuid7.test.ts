import { describe, expect, it } from 'vitest';

import { uuidV7 } from '../src/core/uuid7';
import { seededRandom } from './support';

describe('uuidV7', () => {
  const random = seededRandom(1);

  it('has the RFC 9562 layout: version 7, variant 10 and the 48-bit millisecond timestamp', () => {
    const id = uuidV7(0x0193f2a9b3c4, random);
    expect(id).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
    expect(id.replaceAll('-', '').slice(0, 12)).toBe('0193f2a9b3c4');
  });

  it('sorts by time as text', () => {
    const earlier = uuidV7(Date.UTC(2027, 0, 15), random);
    const later = uuidV7(Date.UTC(2027, 0, 16), random);
    expect(earlier < later).toBe(true);
  });

  it('rejects timestamps outside 48 bits and a random source of the wrong size', () => {
    expect(() => uuidV7(-1, random)).toThrow(RangeError);
    expect(() => uuidV7(2 ** 48, random)).toThrow(RangeError);
    expect(() => uuidV7(1.5, random)).toThrow(RangeError);
    expect(() => uuidV7(1, () => new Uint8Array(9))).toThrow(RangeError);
  });
});
