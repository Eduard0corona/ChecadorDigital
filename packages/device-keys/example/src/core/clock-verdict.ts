import { compareMonotonicWithWallClock, DEFAULT_TOLERANCE_MS } from '@jornada/device-keys';
import type { ClockSnapshot, MonotonicWallComparison } from '@jornada/device-keys';

/** The criterion of BLK-F0-002 is about a phone left at rest for 2 hours. */
export const REQUIRED_REST_MS = 2 * 3_600_000;

export type ClockVerdict =
  /** At least 2 h elapsed, no reboot and the two clocks agree within the tolerance: criterion met. */
  | 'pass'
  /** The clocks agree but less than 2 h elapsed: it says nothing about deep sleep. */
  | 'inconclusive-too-short'
  /** The monotonic delta and the wall-clock delta differ by more than the tolerance (and no reboot). */
  | 'fail-difference-exceeds-tolerance'
  /** A reboot happened: the two clocks are not comparable (this is the reboot-detection test, not a failure). */
  | 'reboot-detected';

export interface ClockVerdictResult extends MonotonicWallComparison {
  verdict: ClockVerdict;
  toleranceMs: number;
  /** Elapsed time by the wall clock, in minutes (convenient to read). */
  elapsedWallMinutes: number;
  bootIdChanged: boolean;
  monotonicRegressed: boolean;
}

/**
 * Applies the "after 2 h at rest the monotonic delta matches the wall clock within +/-2 s" criterion to two snapshots.
 * `start` is the one saved by "Iniciar" and `end` is the one read by "Comparar".
 */
export function evaluateClockComparison(
  start: ClockSnapshot,
  end: ClockSnapshot,
  toleranceMs: number = DEFAULT_TOLERANCE_MS,
): ClockVerdictResult {
  const comparison = compareMonotonicWithWallClock(start, end, toleranceMs);
  const bootIdChanged = start.bootId !== end.bootId;
  const monotonicRegressed = BigInt(end.monotonicNs) < BigInt(start.monotonicNs);
  let verdict: ClockVerdict;
  if (comparison.rebootDetected) {
    verdict = 'reboot-detected';
  } else if (!comparison.withinTolerance) {
    verdict = 'fail-difference-exceeds-tolerance';
  } else if (comparison.monotonicDeltaMs < REQUIRED_REST_MS) {
    verdict = 'inconclusive-too-short';
  } else {
    verdict = 'pass';
  }
  return {
    ...comparison,
    verdict,
    toleranceMs,
    elapsedWallMinutes: Math.round((comparison.wallDeltaMs / 60_000) * 10) / 10,
    bootIdChanged,
    monotonicRegressed,
  };
}
