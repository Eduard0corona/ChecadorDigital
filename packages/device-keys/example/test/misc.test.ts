import { describe, expect, it } from 'vitest';

import { describeError, emptyResults, withTestEntry } from '../src/core/results';
import type { PhoneDescription } from '../src/core/results';
import { containsBytes, pragmaKeyStatement } from '../src/core/sqlcipher-helpers';
import { percentile, summarizeLatency } from '../src/core/stats';
import {
  formatCompactUtcDate,
  formatIsoUtc,
  formatMexicoCityWallClock,
} from '../src/core/time-format';

const phone: PhoneDescription = {
  platform: 'android',
  model: 'Test',
  osVersion: 'Android 15',
  appVersion: '0.0.1',
  extra: {},
};

describe('SQLCipher helpers', () => {
  it('writes a raw 256-bit key as PRAGMA key = "x\'<hex>\'"', () => {
    const key = new Uint8Array(32).fill(0xab);
    expect(pragmaKeyStatement(key)).toBe(`PRAGMA key = "x'${'ab'.repeat(32)}'"`);
    expect(() => pragmaKeyStatement(new Uint8Array(31))).toThrow(RangeError);
  });

  it('finds a byte sequence anywhere in a buffer', () => {
    const haystack = new Uint8Array([1, 2, 3, 4, 5, 6]);
    expect(containsBytes(haystack, new Uint8Array([4, 5]))).toBe(true);
    expect(containsBytes(haystack, new Uint8Array([6, 7]))).toBe(false);
    expect(containsBytes(haystack, new Uint8Array([1, 2, 3, 4, 5, 6]))).toBe(true);
    expect(containsBytes(new Uint8Array(0), new Uint8Array([1]))).toBe(false);
  });
});

describe('stats', () => {
  it('uses the nearest-rank percentile', () => {
    const values = Array.from({ length: 100 }, (_, index) => index + 1);
    expect(percentile(values, 50)).toBe(50);
    expect(percentile(values, 95)).toBe(95);
    expect(percentile(values, 100)).toBe(100);
    expect(percentile(values, 0)).toBe(1);
    expect(summarizeLatency([3, 1, 2])).toEqual({
      count: 3,
      minMs: 1,
      p50Ms: 2,
      p95Ms: 3,
      maxMs: 3,
    });
    expect(() => percentile([], 50)).toThrow(RangeError);
  });
});

describe('time formats', () => {
  it('writes UTC with milliseconds, Mexico City with -06:00 and the compact date', () => {
    const epoch = Date.UTC(2027, 0, 15, 14, 11, 23, 72);
    expect(formatIsoUtc(epoch)).toBe('2027-01-15T14:11:23.072Z');
    expect(formatMexicoCityWallClock(epoch)).toBe('2027-01-15T08:11:23.072-06:00');
    expect(formatCompactUtcDate(epoch)).toBe('20270115');
  });

  it('rolls the local date back across midnight', () => {
    expect(formatMexicoCityWallClock(Date.UTC(2027, 0, 1, 3, 0, 0, 0))).toBe(
      '2026-12-31T21:00:00.000-06:00',
    );
  });
});

describe('results', () => {
  it('replaces a test entry and merges artifacts without mutating the previous object', () => {
    const base = emptyResults(phone);
    const next = withTestEntry(
      base,
      't1',
      { status: 'pass', finishedAt: 'x', summary: 's', data: {} },
      { a: 1 },
    );
    expect(base.tests.t1).toBeUndefined();
    expect(next.tests.t1?.status).toBe('pass');
    const again = withTestEntry(
      next,
      't1',
      { status: 'fail', finishedAt: 'y', summary: 't', data: {} },
      { b: 2 },
    );
    expect(again.tests.t1?.status).toBe('fail');
    expect(again.artifacts).toEqual({ a: 1, b: 2 });
  });

  it('describes errors with their code and survives non-errors', () => {
    const coded = Object.assign(new Error('boom'), { code: 'E_SIGN_FAILED' });
    expect(describeError(coded)).toEqual({ name: 'Error', code: 'E_SIGN_FAILED', message: 'boom' });
    expect(describeError('text')).toEqual({ name: 'NonError', message: 'text' });
  });
});
