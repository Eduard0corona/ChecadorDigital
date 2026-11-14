import { getClockSnapshot } from '@jornada/device-keys';
import type { ClockSnapshot } from '@jornada/device-keys';
import { getRandomBytes } from 'expo-crypto';

import type { RandomBytes } from '../core/random';
import type { PhoneDescription } from '../core/results';
import { formatIsoUtc } from '../core/time-format';

/** What every test needs. Built once by App.tsx. */
export interface HarnessContext {
  phone: PhoneDescription;
  random: RandomBytes;
  /** One atomic reading of the monotonic clock, the boot id and the wall clock (native module). */
  readClock: () => Promise<ClockSnapshot>;
  /** Milliseconds, high resolution, only for measuring durations (never stored as a timestamp). */
  now: () => number;
}

export function createContext(phone: PhoneDescription): HarnessContext {
  return {
    phone,
    random: getRandomBytes,
    readClock: getClockSnapshot,
    now: () => performance.now(),
  };
}

/** `finishedAt` of an entry: the wall clock of the phone as the native module reports it (no hidden Date.now). */
export async function finishedAt(context: HarnessContext): Promise<string> {
  const clock = await context.readClock();
  return formatIsoUtc(clock.wallClockEpochMs);
}
