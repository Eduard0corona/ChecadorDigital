/**
 * The JSON that every harness test writes and that the owner exports (clipboard or shared file). It is the raw
 * material of the ADR-021 table: one entry per test (T1..T5) plus the phone description. It never holds key material
 * (only public JWKs), personal data or anything the user typed except the model name.
 */

// A recursive type cannot be written with Record<string, Json> (TS2456), so the one index signature of the file stays.
export type Json = string | number | boolean | null | Json[] | { [key: string]: Json };

export const RESULTS_FORMAT = 'jornada-device-spike-results/v1';

export const TEST_IDS = ['t1', 't1b', 't2', 't3', 't4', 't5a', 't5b', 't5c'] as const;
export type TestId = (typeof TEST_IDS)[number];

export const TEST_TITLES: Readonly<Record<TestId, string>> = {
  t1: 'T1 Key (generate, level, JWK, software path)',
  t1b: 'T1b Keys that survived a reinstall',
  t2: 'T2 Sign 100 envelopes and export vectors',
  t3: 'T3 Monotonic clock (2 h at rest, reboot)',
  t4: 'T4 SQLCipher queue',
  t5a: 'T5a Android Key Attestation',
  t5b: 'T5b Play Integrity (standard request)',
  t5c: 'T5c iOS App Attest',
};

/**
 * - `pass`: the criterion of the test was met on this phone.
 * - `fail`: it was not met (this is evidence for the go/no-go, not a bug of the harness).
 * - `inconclusive`: the test ran but cannot decide (for example the clock comparison before 2 h).
 * - `info`: a measurement without a pass/fail criterion.
 * - `unsupported`: the platform does not offer the feature (for example App Attest on Android).
 */
export type TestStatus = 'pass' | 'fail' | 'inconclusive' | 'info' | 'unsupported';

export interface TestEntry {
  status: TestStatus;
  /** Wall clock of the phone when the test finished (ISO UTC, from a ClockSnapshot). */
  finishedAt: string;
  /** One line a person can read. */
  summary: string;
  data: Record<string, Json>;
}

export interface PhoneDescription {
  platform: 'android' | 'ios';
  /** Typed or confirmed by the owner: it goes into the vector file name (for example "Pixel 8"). */
  model: string;
  osVersion: string;
  appVersion: string;
  /** Raw platform constants (brand, SDK level, ...), for the ADR table. */
  extra: Record<string, Json>;
}

export interface HarnessResults {
  format: typeof RESULTS_FORMAT;
  phone: PhoneDescription;
  tests: Partial<Record<TestId, TestEntry>>;
  /** Large raw outputs for the server-side validation of BLK-F1 (attestation chain, tokens). Do not commit them. */
  artifacts: Record<string, Json>;
}

export function emptyResults(phone: PhoneDescription): HarnessResults {
  return { format: RESULTS_FORMAT, phone, tests: {}, artifacts: {} };
}

export function withTestEntry(
  results: HarnessResults,
  id: TestId,
  entry: TestEntry,
  artifacts: Record<string, Json> = {},
): HarnessResults {
  return {
    ...results,
    tests: { ...results.tests, [id]: entry },
    artifacts: { ...results.artifacts, ...artifacts },
  };
}

export interface ErrorSummary {
  name: string;
  /** `code` of the native error (`E_*`), when there is one. */
  code?: string;
  message: string;
}

/** Turns anything that was thrown into a small JSON-safe object. Messages of this module never carry secrets. */
export function describeError(error: unknown): ErrorSummary {
  if (error instanceof Error) {
    const code = (error as { code?: unknown }).code;
    return {
      name: error.name,
      ...(typeof code === 'string' ? { code } : {}),
      message: error.message,
    };
  }
  return { name: 'NonError', message: String(error) };
}

export function resultsToJson(results: HarnessResults): string {
  return JSON.stringify(results, null, 2);
}
