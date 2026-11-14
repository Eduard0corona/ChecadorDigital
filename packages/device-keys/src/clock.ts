/**
 * Monotonic clock arithmetic for offline punches (05 §6.1 and §6.5, ADR-005, BLK-F0-002).
 *
 * The native module returns a snapshot of three readings taken together: the monotonic clock in nanoseconds (it
 * INCLUDES time in deep sleep: Android `SystemClock.elapsedRealtimeNanos()`, iOS
 * `clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW)`), a boot identifier, and the wall clock. Everything here is a pure
 * function of snapshots: there is NO hidden `Date.now()`, the wall clock always travels inside the snapshot. The
 * nanosecond counter is a decimal STRING (it exceeds 2^53 after about 104 days of uptime) and is handled with BigInt.
 *
 * SCOPE: this is the arithmetic that the spike needs to validate on a device ("the monotonic delta matches the wall
 * clock within +/-2 s after 2 h at rest", "a reboot is detected") plus the worked example CP-30. The full decision
 * table of RN-007 (`HasUsableAnchor`: time token, 14-day limit, `receivedAt`, `min(., receivedAt)`, evidence status)
 * belongs to BLK-F1-006 and is NOT implemented here. The CP-30 arithmetic ({@link cp30AnchorArithmetic}) is internal
 * to the unit tests and is deliberately not exported from the package entry point.
 */

export interface ClockSnapshot {
  /** Monotonic nanoseconds, including time in deep sleep, as an unsigned decimal string. */
  readonly monotonicNs: string;
  /** Stable while the device does not reboot; compare for equality only. */
  readonly bootId: string;
  /** Wall clock, milliseconds since the Unix epoch, read together with the monotonic clock. */
  readonly wallClockEpochMs: number;
}

/** Largest value of an unsigned 64-bit integer: the monotonic counter never exceeds it on either platform. */
const MAX_UINT64 = (1n << 64n) - 1n;
const NS_PER_MS = 1_000_000n;
const DECIMAL = /^(0|[1-9][0-9]*)$/;

export class ClockValueError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'ClockValueError';
  }
}

/** Parses a monotonic counter: unsigned decimal, no sign, no leading zeros, at most 2^64-1. */
export function parseMonotonicNs(text: string): bigint {
  if (!DECIMAL.test(text)) {
    throw new ClockValueError(
      'monotonicNs must be an unsigned decimal string without leading zeros',
    );
  }
  const value = BigInt(text);
  if (value > MAX_UINT64) {
    throw new ClockValueError('monotonicNs does not fit in 64 bits');
  }
  return value;
}

/** Throws {@link ClockValueError} unless `snapshot` has the shape the native module promises. */
export function assertClockSnapshot(snapshot: ClockSnapshot): void {
  parseMonotonicNs(snapshot.monotonicNs);
  if (snapshot.bootId.length === 0) {
    throw new ClockValueError('bootId must not be empty');
  }
  if (!Number.isSafeInteger(snapshot.wallClockEpochMs) || snapshot.wallClockEpochMs < 0) {
    throw new ClockValueError('wallClockEpochMs must be a non-negative safe integer');
  }
}

/** `end - start` in nanoseconds. Negative when the counter went backwards (a reboot). */
export function monotonicDeltaNs(start: ClockSnapshot, end: ClockSnapshot): bigint {
  return parseMonotonicNs(end.monotonicNs) - parseMonotonicNs(start.monotonicNs);
}

/** Nanoseconds to milliseconds keeping the fraction; exact for any 64-bit input (no loss above 2^53 ns). */
function nsToMs(ns: bigint): number {
  return Number(ns / NS_PER_MS) + Number(ns % NS_PER_MS) / 1_000_000;
}

/**
 * Whether the device rebooted between two snapshots (05 §6.1). True when the boot identifier changed OR the monotonic
 * counter is LOWER than the previous one: on iOS the boot identifier derives from the wall clock, so the counter
 * regression is the check that cannot be fooled by moving the clock.
 */
export function detectReboot(previous: ClockSnapshot, current: ClockSnapshot): boolean {
  return previous.bootId !== current.bootId || monotonicDeltaNs(previous, current) < 0n;
}

export interface MonotonicWallComparison {
  /** Elapsed time according to the monotonic clock (negative if it went backwards). */
  readonly monotonicDeltaMs: number;
  /** Elapsed time according to the wall clock (can be negative or distorted if the user changed the clock). */
  readonly wallDeltaMs: number;
  /** `wallDeltaMs - monotonicDeltaMs`: positive when the wall clock advanced MORE than the monotonic clock. */
  readonly differenceMs: number;
  /** True only if there was no reboot and `|differenceMs| <= toleranceMs`. */
  readonly withinTolerance: boolean;
  readonly rebootDetected: boolean;
}

/** Default tolerance of the BLK-F0-002 criterion: +/-2 s after 2 h at rest. */
export const DEFAULT_TOLERANCE_MS = 2000;

/**
 * Compares how much time passed on the monotonic clock with how much passed on the wall clock between two snapshots
 * (the "2 hours at rest" criterion of BLK-F0-002). After a reboot the two clocks are not comparable, so
 * `withinTolerance` is reported as false and `rebootDetected` as true.
 */
export function compareMonotonicWithWallClock(
  start: ClockSnapshot,
  end: ClockSnapshot,
  toleranceMs: number = DEFAULT_TOLERANCE_MS,
): MonotonicWallComparison {
  if (!Number.isFinite(toleranceMs) || toleranceMs < 0) {
    throw new ClockValueError('toleranceMs must be a finite, non-negative number');
  }
  const monotonicDeltaMs = nsToMs(monotonicDeltaNs(start, end));
  const wallDeltaMs = end.wallClockEpochMs - start.wallClockEpochMs;
  const differenceMs = wallDeltaMs - monotonicDeltaMs;
  const rebootDetected = detectReboot(start, end);
  return {
    monotonicDeltaMs,
    wallDeltaMs,
    differenceMs,
    withinTolerance: !rebootDetected && Math.abs(differenceMs) <= toleranceMs,
    rebootDetected,
  };
}

/**
 * The server clock reading that a device stored at its last successful sync (05 §6.2 `time.lastSync`).
 *
 * @internal Input of {@link cp30AnchorArithmetic}; it is not exported from the package entry point.
 */
export interface Cp30Anchor {
  /** Server instant of the sync, epoch milliseconds. */
  readonly serverInstantEpochMs: number;
  readonly monotonicNs: string;
  readonly bootId: string;
}

/**
 * @internal Result of {@link cp30AnchorArithmetic}. It is plain arithmetic, NOT a time that anybody may trust: the
 * field is called `anchorPlusDeltaEpochMs` on purpose and there is no "estimated" status.
 */
export type Cp30AnchorArithmetic =
  | {
      readonly status: 'computed';
      /** `serverInstant + (monotonic now - monotonic at sync)`, epoch milliseconds, truncated to whole ms. */
      readonly anchorPlusDeltaEpochMs: number;
      /** `|wall clock - anchorPlusDeltaEpochMs|` in whole seconds (the `ClockSkewSeconds` of 03 RN-007, CP-30). */
      readonly skewSeconds: number;
    }
  | {
      readonly status: 'unverifiable';
      /** The device rebooted since the anchor, so the monotonic delta means nothing. */
      readonly reason: 'RebootDetected';
    };

/**
 * Arithmetic of the worked example CP-30 (03 §RN-007): anchor plus monotonic delta, and the gap with the device wall
 * clock. It exists ONLY so that the unit tests can reproduce the number of the example.
 *
 * NOT TO BE USED TO DECIDE THE TIME OF A PUNCH: RN-007 (`HasUsableAnchor`: time token, 14-day limit, `receivedAt`,
 * `min(., receivedAt)`, evidence status) belongs to BLK-F1-006 and the estimate is made by the SERVER. This function
 * checks none of that, so its output must never be presented as a certified or even a usable time (AI-01 §4.6).
 * It is not exported from the package entry point (`index.ts`).
 *
 * CP-30: last sync 08:00:00 at 1,000,000 ms monotonic; punch at 8,200,000 ms monotonic with the device clock at
 * 10:30. The delta is 7,200,000 ms (2 h), the sum is 10:00:00 and the skew is 1,800 s. With a reboot in between the
 * result is `unverifiable` (the TimeUnverifiable signal).
 *
 * @internal
 */
export function cp30AnchorArithmetic(
  anchor: Cp30Anchor,
  punch: ClockSnapshot,
): Cp30AnchorArithmetic {
  const anchorSnapshot: ClockSnapshot = {
    monotonicNs: anchor.monotonicNs,
    bootId: anchor.bootId,
    wallClockEpochMs: 0,
  };
  if (detectReboot(anchorSnapshot, punch)) {
    return { status: 'unverifiable', reason: 'RebootDetected' };
  }
  const deltaMs = Number(monotonicDeltaNs(anchorSnapshot, punch) / NS_PER_MS);
  const anchorPlusDeltaEpochMs = anchor.serverInstantEpochMs + deltaMs;
  return {
    status: 'computed',
    anchorPlusDeltaEpochMs,
    skewSeconds: Math.trunc(Math.abs(punch.wallClockEpochMs - anchorPlusDeltaEpochMs) / 1000),
  };
}
