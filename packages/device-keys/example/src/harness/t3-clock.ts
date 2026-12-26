import type { ClockSnapshot } from '@jornada/device-keys';
import { assertClockSnapshot } from '@jornada/device-keys';
import * as SecureStore from 'expo-secure-store';

import { evaluateClockComparison } from '../core/clock-verdict';
import type { ClockVerdictResult } from '../core/clock-verdict';
import { describeError } from '../core/results';
import type { Json, TestEntry } from '../core/results';
import { formatIsoUtc } from '../core/time-format';
import { finishedAt } from './context';
import type { HarnessContext } from './context';

/** SecureStore keys allow letters, digits, ".", "-" and "_". */
const START_KEY = 'spike.t3.clockstart';

/** The snapshot that "Iniciar" saves. It survives the app being killed and a phone reboot (that is the point). */
export interface StoredClockStart {
  monotonicNs: string;
  bootId: string;
  wallClockEpochMs: number;
}

function isStoredStart(value: unknown): value is StoredClockStart {
  if (typeof value !== 'object' || value === null) return false;
  const record = value as Record<string, unknown>;
  return (
    typeof record.monotonicNs === 'string' &&
    typeof record.bootId === 'string' &&
    typeof record.wallClockEpochMs === 'number'
  );
}

export async function loadClockStart(): Promise<StoredClockStart | null> {
  const raw = await SecureStore.getItemAsync(START_KEY);
  if (raw === null) return null;
  const parsed: unknown = JSON.parse(raw);
  if (!isStoredStart(parsed)) {
    throw new Error('The stored clock snapshot has an unexpected shape');
  }
  assertClockSnapshot(parsed);
  return parsed;
}

/** T3 "Iniciar": saves a ClockSnapshot in SecureStore. Run it, lock the phone and leave it at rest for 2 hours. */
export async function startClockTest(
  context: HarnessContext,
): Promise<{ entry: TestEntry; start: ClockSnapshot }> {
  const start = await context.readClock();
  assertClockSnapshot(start);
  await SecureStore.setItemAsync(
    START_KEY,
    JSON.stringify({
      monotonicNs: start.monotonicNs,
      bootId: start.bootId,
      wallClockEpochMs: start.wallClockEpochMs,
    }),
    { keychainAccessible: SecureStore.WHEN_UNLOCKED_THIS_DEVICE_ONLY },
  );
  const startedAt = formatIsoUtc(start.wallClockEpochMs);
  return {
    start,
    entry: {
      status: 'inconclusive',
      finishedAt: startedAt,
      summary: `Started at ${startedAt} (boot ${start.bootId}). Leave the phone locked and at rest for 2 h, then press Comparar.`,
      data: {
        start: {
          monotonicNs: start.monotonicNs,
          bootId: start.bootId,
          wallClockEpochMs: start.wallClockEpochMs,
        },
        comparisons: [],
      },
    },
  };
}

function comparisonRecord(result: ClockVerdictResult, end: ClockSnapshot): Record<string, Json> {
  return {
    comparedAt: formatIsoUtc(end.wallClockEpochMs),
    end: {
      monotonicNs: end.monotonicNs,
      bootId: end.bootId,
      wallClockEpochMs: end.wallClockEpochMs,
    },
    verdict: result.verdict,
    elapsedWallMinutes: result.elapsedWallMinutes,
    monotonicDeltaMs: result.monotonicDeltaMs,
    wallDeltaMs: result.wallDeltaMs,
    differenceMs: Math.round(result.differenceMs * 10) / 10,
    toleranceMs: result.toleranceMs,
    withinTolerance: result.withinTolerance,
    rebootDetected: result.rebootDetected,
    bootIdChanged: result.bootIdChanged,
    monotonicRegressed: result.monotonicRegressed,
  };
}

function summarize(result: ClockVerdictResult): string {
  const head = `${String(result.elapsedWallMinutes)} min elapsed, difference ${String(Math.round(result.differenceMs))} ms (limit +/-${String(result.toleranceMs)})`;
  switch (result.verdict) {
    case 'pass':
      return `PASS: ${head}`;
    case 'inconclusive-too-short':
      return `Inconclusive, less than 2 h at rest: ${head}`;
    case 'fail-difference-exceeds-tolerance':
      return `FAIL: ${head}. If the wall clock was moved on purpose this is the expected SEC-014 result.`;
    case 'reboot-detected':
      return `Reboot detected (boot id changed: ${String(result.bootIdChanged)}, counter regressed: ${String(result.monotonicRegressed)})`;
  }
}

/**
 * T3 "Comparar": reads a new snapshot and applies compareMonotonicWithWallClock against the saved one. Every
 * comparison is appended to `data.comparisons`, so a 30 min, a 1 h and a 2 h reading can live in the same result.
 * `data.rebootDetectedEver` stays true once any comparison saw a reboot (the "a reboot is detected" criterion).
 */
export async function compareClockTest(
  context: HarnessContext,
  previous: TestEntry | undefined,
): Promise<{ entry: TestEntry } | { error: string }> {
  let start: StoredClockStart | null;
  try {
    start = await loadClockStart();
  } catch (error) {
    return { error: `Could not read the saved snapshot: ${describeError(error).message}` };
  }
  if (start === null) {
    return { error: 'There is no saved snapshot: press Iniciar first' };
  }
  const end = await context.readClock();
  assertClockSnapshot(end);
  const result = evaluateClockComparison(start, end);
  const earlier = previous?.data.comparisons;
  const comparisons: Json[] = Array.isArray(earlier) ? [...earlier] : [];
  comparisons.push(comparisonRecord(result, end));
  const rebootDetectedEver = previous?.data.rebootDetectedEver === true || result.rebootDetected;
  const twoHoursPassed = comparisons.some(
    (item) =>
      typeof item === 'object' && item !== null && !Array.isArray(item) && item.verdict === 'pass',
  );
  const status =
    result.verdict === 'pass' || twoHoursPassed
      ? 'pass'
      : result.verdict === 'fail-difference-exceeds-tolerance'
        ? 'fail'
        : 'inconclusive';
  return {
    entry: {
      status,
      finishedAt: await finishedAt(context),
      summary: summarize(result),
      data: {
        start: {
          monotonicNs: start.monotonicNs,
          bootId: start.bootId,
          wallClockEpochMs: start.wallClockEpochMs,
        },
        comparisons,
        rebootDetectedEver,
        twoHourCriterionMet: twoHoursPassed,
      },
    },
  };
}
