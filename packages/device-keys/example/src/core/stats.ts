/** Nearest-rank percentile of a list of durations (milliseconds). `p` is between 0 and 100. */
export function percentile(values: readonly number[], p: number): number {
  if (values.length === 0) {
    throw new RangeError('percentile needs at least one value');
  }
  if (p < 0 || p > 100) {
    throw new RangeError('p must be between 0 and 100');
  }
  const sorted = [...values].sort((a, b) => a - b);
  const rank = Math.max(1, Math.ceil((p / 100) * sorted.length));
  return sorted[rank - 1] ?? 0;
}

export interface LatencySummary {
  count: number;
  minMs: number;
  p50Ms: number;
  p95Ms: number;
  maxMs: number;
}

/** min, p50, p95 and max rounded to 0.1 ms (the sign latency of each key level goes to the ADR-021 table). */
export function summarizeLatency(durationsMs: readonly number[]): LatencySummary {
  const round = (value: number): number => Math.round(value * 10) / 10;
  return {
    count: durationsMs.length,
    minMs: round(percentile(durationsMs, 0)),
    p50Ms: round(percentile(durationsMs, 50)),
    p95Ms: round(percentile(durationsMs, 95)),
    maxMs: round(percentile(durationsMs, 100)),
  };
}
