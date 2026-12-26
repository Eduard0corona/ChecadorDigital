import { describe, expect, it } from 'vitest';

import { REQUIRED_REST_MS, evaluateClockComparison } from '../src/core/clock-verdict';
import type { ClockSnapshot } from '@jornada/device-keys';

const start: ClockSnapshot = {
  monotonicNs: '813045750901234',
  bootId: '57',
  wallClockEpochMs: Date.UTC(2026, 11, 1, 10, 0, 0),
};

function later(elapsedMs: number, wallErrorMs = 0, bootId = '57'): ClockSnapshot {
  return {
    monotonicNs: (BigInt(start.monotonicNs) + BigInt(elapsedMs) * 1_000_000n).toString(),
    bootId,
    wallClockEpochMs: start.wallClockEpochMs + elapsedMs + wallErrorMs,
  };
}

describe('evaluateClockComparison', () => {
  it('passes after 2 h with the clocks inside +/-2 s', () => {
    const result = evaluateClockComparison(start, later(REQUIRED_REST_MS, 1_800));
    expect(result.verdict).toBe('pass');
    expect(result.elapsedWallMinutes).toBe(120);
    expect(result.rebootDetected).toBe(false);
  });

  it('is inconclusive when the clocks agree but less than 2 h elapsed', () => {
    expect(evaluateClockComparison(start, later(30 * 60_000, 100)).verdict).toBe(
      'inconclusive-too-short',
    );
  });

  it('fails when the difference exceeds the tolerance (including a wall clock moved back one hour)', () => {
    expect(evaluateClockComparison(start, later(REQUIRED_REST_MS, 2_001)).verdict).toBe(
      'fail-difference-exceeds-tolerance',
    );
    const moved = evaluateClockComparison(start, later(10 * 60_000, -3_600_000));
    expect(moved.verdict).toBe('fail-difference-exceeds-tolerance');
    expect(Math.round(moved.differenceMs)).toBe(-3_600_000);
  });

  it('detects a reboot by boot id and by a counter that went backwards', () => {
    const byBootId = evaluateClockComparison(start, later(REQUIRED_REST_MS, 0, '58'));
    expect(byBootId).toMatchObject({
      verdict: 'reboot-detected',
      bootIdChanged: true,
      rebootDetected: true,
    });
    const regressed = evaluateClockComparison(start, {
      monotonicNs: '60000000000',
      bootId: '57',
      wallClockEpochMs: start.wallClockEpochMs + 600_000,
    });
    expect(regressed).toMatchObject({
      verdict: 'reboot-detected',
      bootIdChanged: false,
      monotonicRegressed: true,
    });
  });

  it('keeps full precision above 2^53 nanoseconds', () => {
    const big: ClockSnapshot = {
      monotonicNs: '9007199254740993',
      bootId: '1',
      wallClockEpochMs: 1_000,
    };
    const end: ClockSnapshot = {
      monotonicNs: '9007199254740993000',
      bootId: '1',
      wallClockEpochMs: 1_000 + 9_007_199_245_733_794,
    };
    expect(evaluateClockComparison(big, end).rebootDetected).toBe(false);
  });
});
