// Percentile and median math for the performance client and the Phoenix baseline.
// Pure; unit-tested in parity.test.mjs.

/** Nearest-rank percentile of `samples` (any order). `p` is in (0, 100]. */
export function percentile(samples, p) {
  if (!(p > 0 && p <= 100)) {
    throw new RangeError(`percentile ${String(p)} is outside (0, 100]`)
  }
  if (samples.length === 0) {
    return null
  }
  const sorted = [...samples].sort((left, right) => left - right)
  const rank = Math.ceil((p / 100) * sorted.length)
  return sorted[Math.max(rank, 1) - 1]
}

/** Median; the mean of the two middle samples when the count is even. */
export function median(samples) {
  if (samples.length === 0) {
    return null
  }
  const sorted = [...samples].sort((left, right) => left - right)
  const middle = Math.floor(sorted.length / 2)
  return sorted.length % 2 === 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2
}

/** Rounds to three decimals so recorded milliseconds stay readable. */
export function round3(value) {
  return value === null ? null : Math.round(value * 1000) / 1000
}

/** p50, p95, p99, min, max, and mean of latency samples in milliseconds. */
export function summarizeLatencies(samples) {
  if (samples.length === 0) {
    return { count: 0, min: null, max: null, mean: null, p50: null, p95: null, p99: null }
  }
  const total = samples.reduce((sum, sample) => sum + sample, 0)
  return {
    count: samples.length,
    min: round3(Math.min(...samples)),
    max: round3(Math.max(...samples)),
    mean: round3(total / samples.length),
    p50: round3(percentile(samples, 50)),
    p95: round3(percentile(samples, 95)),
    p99: round3(percentile(samples, 99)),
  }
}

/** Decision 10 relative budget: factor × summed Phoenix median execution time + plusMs. */
export function relativeBudget(summedMedianMs, { factor, plusMs }) {
  return round3(factor * summedMedianMs + plusMs)
}
