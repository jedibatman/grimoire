// Bounded polling. Every wait in the harness has a finite timeout and interval; a timeout
// throws PollTimeoutError carrying the last observed value for the evidence file.
import { sleep as realSleep } from './exec.mjs'

/** The longest any single wait may be configured for: two days covers a `--signal-trigger wait`. */
export const MAX_TIMEOUT_MS = 48 * 60 * 60 * 1000

export class PollTimeoutError extends Error {
  constructor(description, timeoutMs, last, attempts) {
    super(`timed out after ${Math.round(timeoutMs / 1000)}s waiting for ${description}`)
    this.name = 'PollTimeoutError'
    this.description = description
    this.timeoutMs = timeoutMs
    this.last = last
    this.attempts = attempts
  }
}

/**
 * Calls `probe` until it returns `{ done: true, value }`, sleeping `intervalMs` between
 * calls, for at most `timeoutMs`. Returns `{ value, attempts, elapsedMs }`. A probe that
 * throws ends the poll with that error unless `retryErrors` is set, in which case the error
 * counts as a not-done observation.
 */
export async function poll(
  probe,
  { timeoutMs, intervalMs = 1000, description = 'condition', now = Date.now, sleep = realSleep, retryErrors = false } = {},
) {
  if (!(Number.isFinite(timeoutMs) && timeoutMs > 0 && timeoutMs <= MAX_TIMEOUT_MS)) {
    throw new Error(`poll timeout must be between 1 ms and ${MAX_TIMEOUT_MS} ms, got ${timeoutMs}`)
  }
  if (!(Number.isFinite(intervalMs) && intervalMs > 0)) {
    throw new Error(`poll interval must be positive, got ${intervalMs}`)
  }
  const started = now()
  const deadline = started + timeoutMs
  let attempts = 0
  let last
  for (;;) {
    attempts++
    try {
      const result = await probe()
      if (result?.done) {
        return { value: result.value, attempts, elapsedMs: now() - started }
      }
      last = result?.value
    } catch (error) {
      if (!retryErrors) throw error
      last = { error: error instanceof Error ? error.message : String(error) }
    }
    const remaining = deadline - now()
    if (remaining <= 0) {
      throw new PollTimeoutError(description, timeoutMs, last, attempts)
    }
    await sleep(Math.min(intervalMs, remaining))
  }
}

/** `poll` over a reader and a predicate: done when `predicate(await read())` is true. */
export function waitFor(read, predicate, options) {
  return poll(async () => {
    const value = await read()
    return { done: Boolean(predicate(value)), value }
  }, options)
}

export const minutes = (value) => Math.round(Number(value) * 60_000)
