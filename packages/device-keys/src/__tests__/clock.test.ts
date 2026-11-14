import { describe, expect, it } from 'vitest';

import {
  assertClockSnapshot,
  ClockValueError,
  compareMonotonicWithWallClock,
  type ClockSnapshot,
  cp30AnchorArithmetic,
  detectReboot,
  monotonicDeltaNs,
  parseMonotonicNs,
} from '../clock';

const MS = 1_000_000n; // nanoseconds per millisecond

function snapshot(
  monotonicNs: bigint | string,
  bootId: string,
  wallClockEpochMs: number,
): ClockSnapshot {
  return { monotonicNs: String(monotonicNs), bootId, wallClockEpochMs };
}

describe('parseMonotonicNs', () => {
  it('accepts unsigned decimal strings up to 2^64-1', () => {
    expect(parseMonotonicNs('0')).toBe(0n);
    expect(parseMonotonicNs('812345678901234')).toBe(812345678901234n);
    expect(parseMonotonicNs('18446744073709551615')).toBe(18446744073709551615n);
  });

  it.each([
    ['empty', ''],
    ['negative', '-1'],
    ['a leading zero', '01'],
    ['a decimal point', '1.5'],
    ['an exponent', '1e9'],
    ['whitespace', ' 1'],
    ['hexadecimal', '0x10'],
    ['above 2^64-1', '18446744073709551616'],
  ])('rejects %s', (_name, text) => {
    expect(() => parseMonotonicNs(text)).toThrow(ClockValueError);
  });
});

describe('monotonicDeltaNs', () => {
  it('is exact above 2^53 nanoseconds (about 104 days of uptime), where a double would lose precision', () => {
    const start = snapshot('9007199254740993', '1', 0);
    const end = snapshot('9007199254740995', '1', 0);
    expect(monotonicDeltaNs(start, end)).toBe(2n);
  });

  it('is negative when the counter went backwards', () => {
    expect(monotonicDeltaNs(snapshot(10n, '1', 0), snapshot(4n, '1', 0))).toBe(-6n);
  });
});

describe('detectReboot (05 §6.1)', () => {
  const before = snapshot(5_000n * MS, '57', 1_000);

  it('is false while the boot id is the same and the counter does not go back', () => {
    expect(detectReboot(before, snapshot(9_000n * MS, '57', 5_000))).toBe(false);
    expect(detectReboot(before, snapshot(5_000n * MS, '57', 1_000))).toBe(false);
  });

  it('is true when the boot id changes', () => {
    expect(detectReboot(before, snapshot(9_000n * MS, '58', 5_000))).toBe(true);
  });

  it('is true when the monotonic counter is lower than the last saved one, even with the same boot id', () => {
    // iOS derives the boot id from the wall clock, so a regression of the counter is the check that cannot be faked.
    expect(detectReboot(before, snapshot(4_999n * MS, '57', 99_999))).toBe(true);
  });
});

describe('compareMonotonicWithWallClock (BLK-F0-002: 2 h at rest, +/-2 s)', () => {
  const TWO_HOURS_MS = 7_200_000;
  const start = snapshot(100_000n * MS, '57', 1_800_000_000_000);

  function after(monotonicDeltaMs: number, wallDeltaMs: number, bootId = '57'): ClockSnapshot {
    return snapshot(
      100_000n * MS + BigInt(monotonicDeltaMs) * MS,
      bootId,
      1_800_000_000_000 + wallDeltaMs,
    );
  }

  it('matches when both clocks advanced 2 hours', () => {
    const result = compareMonotonicWithWallClock(start, after(TWO_HOURS_MS, TWO_HOURS_MS));
    expect(result).toEqual({
      monotonicDeltaMs: TWO_HOURS_MS,
      wallDeltaMs: TWO_HOURS_MS,
      differenceMs: 0,
      withinTolerance: true,
      rebootDetected: false,
    });
  });

  it('reports the signed difference (wall minus monotonic) and uses +/-2000 ms by default, inclusive', () => {
    expect(
      compareMonotonicWithWallClock(start, after(TWO_HOURS_MS, TWO_HOURS_MS + 2000)),
    ).toMatchObject({
      differenceMs: 2000,
      withinTolerance: true,
    });
    expect(
      compareMonotonicWithWallClock(start, after(TWO_HOURS_MS, TWO_HOURS_MS - 2000)),
    ).toMatchObject({
      differenceMs: -2000,
      withinTolerance: true,
    });
    expect(
      compareMonotonicWithWallClock(start, after(TWO_HOURS_MS, TWO_HOURS_MS + 2001)),
    ).toMatchObject({
      differenceMs: 2001,
      withinTolerance: false,
    });
    expect(
      compareMonotonicWithWallClock(start, after(TWO_HOURS_MS, TWO_HOURS_MS - 2001)),
    ).toMatchObject({
      differenceMs: -2001,
      withinTolerance: false,
    });
  });

  it('detects a user who moved the wall clock forward 1 h while the monotonic clock kept running (SEC-014)', () => {
    const result = compareMonotonicWithWallClock(
      start,
      after(TWO_HOURS_MS, TWO_HOURS_MS + 3_600_000),
    );
    expect(result.withinTolerance).toBe(false);
    expect(result.differenceMs).toBe(3_600_000);
    expect(result.rebootDetected).toBe(false);
  });

  it('honors a custom tolerance', () => {
    const drifted = after(TWO_HOURS_MS, TWO_HOURS_MS + 5000);
    expect(compareMonotonicWithWallClock(start, drifted).withinTolerance).toBe(false);
    expect(compareMonotonicWithWallClock(start, drifted, 5000).withinTolerance).toBe(true);
  });

  it('keeps sub-millisecond precision in the monotonic delta', () => {
    const half = snapshot(100_000n * MS + 1_500_000n, '57', 1_800_000_000_001);
    expect(compareMonotonicWithWallClock(start, half).monotonicDeltaMs).toBe(1.5);
  });

  it('reports a reboot and never "within tolerance", even if the numbers happen to match', () => {
    const rebooted = after(TWO_HOURS_MS, TWO_HOURS_MS, '58');
    expect(compareMonotonicWithWallClock(start, rebooted)).toMatchObject({
      differenceMs: 0,
      withinTolerance: false,
      rebootDetected: true,
    });
  });

  it('reports a reboot when the counter went back (same boot id), with a negative monotonic delta', () => {
    const regressed = snapshot(20_000n * MS, '57', 1_800_000_000_000 + 600_000);
    const result = compareMonotonicWithWallClock(start, regressed);
    expect(result.rebootDetected).toBe(true);
    expect(result.withinTolerance).toBe(false);
    expect(result.monotonicDeltaMs).toBe(-80_000);
  });

  it('rejects an invalid tolerance', () => {
    expect(() => compareMonotonicWithWallClock(start, start, -1)).toThrow(ClockValueError);
    expect(() => compareMonotonicWithWallClock(start, start, Number.NaN)).toThrow(ClockValueError);
  });
});

describe('cp30AnchorArithmetic (arithmetic of CP-30, 03 RN-007; internal, NOT the full RN-007)', () => {
  // CP-30: last sync 08:00:00 (monotonic 1,000,000 ms); offline punch 2 h later by the monotonic clock
  // (8,200,000 ms); device clock showing 10:30.
  const anchor = {
    serverInstantEpochMs: Date.UTC(2027, 0, 15, 8, 0, 0),
    monotonicNs: String(1_000_000n * MS),
    bootId: '57',
  };

  it('estimates 10:00:00 and a skew of 1,800 s', () => {
    const punch = snapshot(8_200_000n * MS, '57', Date.UTC(2027, 0, 15, 10, 30, 0));
    expect(cp30AnchorArithmetic(anchor, punch)).toEqual({
      status: 'computed',
      anchorPlusDeltaEpochMs: Date.UTC(2027, 0, 15, 10, 0, 0),
      skewSeconds: 1800,
    });
  });

  it('has no skew when the device clock agrees', () => {
    const punch = snapshot(8_200_000n * MS, '57', Date.UTC(2027, 0, 15, 10, 0, 0));
    expect(cp30AnchorArithmetic(anchor, punch)).toMatchObject({
      status: 'computed',
      skewSeconds: 0,
    });
  });

  it('is unverifiable with a reboot in between (CP-30, second case)', () => {
    const punch = snapshot(8_200_000n * MS, '58', Date.UTC(2027, 0, 15, 10, 30, 0));
    expect(cp30AnchorArithmetic(anchor, punch)).toEqual({
      status: 'unverifiable',
      reason: 'RebootDetected',
    });
  });

  it('is unverifiable when the counter is lower than at the anchor, even with the same boot id', () => {
    const punch = snapshot(900_000n * MS, '57', Date.UTC(2027, 0, 15, 10, 30, 0));
    expect(cp30AnchorArithmetic(anchor, punch).status).toBe('unverifiable');
  });
});

describe('assertClockSnapshot', () => {
  it('accepts a well-formed snapshot', () => {
    expect(() => {
      assertClockSnapshot(snapshot('812345678901234', '57', 1_800_000_000_000));
    }).not.toThrow();
  });

  it.each([
    ['a bad monotonic counter', snapshot('-1', '57', 1)],
    ['an empty boot id', snapshot('1', '', 1)],
    ['a fractional wall clock', snapshot('1', '57', 1.5)],
    ['a negative wall clock', snapshot('1', '57', -1)],
    ['an unsafe wall clock', snapshot('1', '57', 2 ** 60)],
  ])('rejects %s', (_name, value) => {
    expect(() => {
      assertClockSnapshot(value);
    }).toThrow(ClockValueError);
  });
});
