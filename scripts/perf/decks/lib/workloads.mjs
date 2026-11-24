// Request sources, the measurement loop, and budget judgement for the deck performance client
// (../perf.mjs). Pure apart from the injected `send` and clock; unit-tested in
// ../decks-perf.test.mjs with a fake `send`.
import { round3, summarizeLatencies } from '../../lib/stats.mjs'
import { previewProblems } from './fixture.mjs'

export const DECKS_PREFIX = '/app-api/decks'
export const IMPORT_MODE = 'replace_all'
/** The list each preview workload's `list` names: `short` is the apply deck's starting list. */
export const PREVIEW_LISTS = Object.freeze({ short: 'shortA', long: 'long' })

const UUID = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/giu

/** A request path with every identifier replaced by `<id>`, for error samples. */
export function redactPath(path) {
  return String(path).replace(UUID, '<id>')
}

/**
 * A request source for one workload. `await next()` returns the timed request
 * `{ method, path, body, check?, after? }`; `check(response)` returns a problem or null for a
 * response whose status already matched, and `after(response)` sees every response the timed
 * request got. A source may send untimed requests through `send` first.
 *
 * `dataset` holds what the fixture made: `decks.workspace`, `decks.entries`, and `decks.apply`
 * identifiers, `entryIds` of the entry-change deck, and `lists` from buildLists.
 */
export function requestSource(workload, dataset, send) {
  let index = 0
  switch (workload.kind) {
    case 'workspace-read':
      return { next: async () => ({ method: 'GET', path: `${DECKS_PREFIX}/${dataset.decks.workspace}`, body: null }) }
    case 'preview': {
      const list = dataset.lists[PREVIEW_LISTS[workload.list]]
      if (list === undefined) {
        throw new Error(`${workload.id} names list ${String(workload.list)}, which the fixture did not build.`)
      }
      const body = JSON.stringify({ mode: IMPORT_MODE, text: list.text })
      const check = (response) => {
        const problems = previewProblems(response.body, list)
        return problems.length === 0 ? null : problems.join('; ')
      }
      return { next: async () => ({ method: 'POST', path: `${DECKS_PREFIX}/${dataset.decks.workspace}/import/preview`, body, check }) }
    }
    case 'apply': {
      // The apply deck starts on shortA. Each apply targets the list the deck does not hold,
      // so it replaces every entry and the commander; the held list changes only after a 200,
      // so a failed apply is retried with the same target rather than becoming a no-op. Each
      // is preceded by an untimed preview of the list it applies against the deck as it is, whose
      // fingerprints the apply then presents.
      let held = dataset.lists.shortA
      const path = `${DECKS_PREFIX}/${dataset.decks.apply}/import`
      return {
        next: async () => {
          const list = held === dataset.lists.shortA ? dataset.lists.shortB : dataset.lists.shortA
          const preview = await send({ method: 'POST', path: `${path}/preview`, body: JSON.stringify({ mode: IMPORT_MODE, text: list.text }) })
          const problems = preview.status === 200 ? previewProblems(preview.body, list) : [`HTTP ${String(preview.status)}`]
          if (problems.length > 0) {
            throw new Error(`the untimed preview before apply failed: ${problems.join('; ')}`)
          }
          const body = JSON.stringify({
            mode: IMPORT_MODE,
            text: list.text,
            deckFingerprint: preview.body.deckFingerprint,
            previewFingerprint: preview.body.previewFingerprint,
          })
          const after = (response) => {
            if (response.status === 200) {
              held = list
            }
          }
          return { method: 'POST', path: `${path}/apply`, body, after }
        },
      }
    }
    case 'entry-quantity': {
      // Each request changes one entry of the entry-change deck: every entry goes to 2 on the
      // first pass, back to 1 on the next, so no request repeats the entry's current quantity.
      const ids = dataset.entryIds
      if (!Array.isArray(ids) || ids.length === 0) {
        throw new Error(`${workload.id} needs the entry-change deck's entry ids.`)
      }
      return {
        next: async () => {
          const id = ids[index % ids.length]
          const quantity = Math.floor(index / ids.length) % 2 === 0 ? 2 : 1
          index += 1
          return { method: 'PATCH', path: `${DECKS_PREFIX}/${dataset.decks.entries}/entries/${id}`, body: JSON.stringify({ quantity }) }
        },
      }
    }
    default:
      throw new Error(`Unknown workload kind ${String(workload.kind)} in ${String(workload.id)}.`)
  }
}

/**
 * One timed request. Untimed work inside `source.next()` is outside the clock. A thrown
 * source, a failed send, a status other than `expectStatus`, or a failed check is an error.
 */
export async function timedRequest(workload, source, send, now) {
  let request
  try {
    request = await source.next()
  } catch (error) {
    return { ms: null, status: null, error: String(error.message), path: null, method: null }
  }
  const started = now()
  try {
    const response = await send(request)
    const ms = now() - started
    request.after?.(response)
    let error = null
    if (response.status !== workload.expectStatus) {
      error = `HTTP ${String(response.status)}`
    } else if (request.check) {
      error = request.check(response)
    }
    return { ms, status: response.status, error, path: request.path, method: request.method }
  } catch (error) {
    return { ms: now() - started, status: null, error: String(error.cause?.code ?? error.message), path: request.path, method: request.method }
  }
}

/**
 * One repetition of `count` sequential requests: percentiles of the timed samples, errors, and
 * throughput. `durationSeconds` is the timed requests' total, so untimed work such as the
 * preview before an apply stays out of `durationSeconds` and `requestsPerSecond`.
 */
export async function repetition(workload, source, send, count, now) {
  const samples = []
  const errors = []
  for (let issued = 0; issued < count; issued += 1) {
    const sample = await timedRequest(workload, source, send, now)
    if (sample.ms !== null) {
      samples.push(sample.ms)
    }
    if (sample.error !== null) {
      errors.push({ method: sample.method, path: sample.path === null ? null : redactPath(sample.path), status: sample.status, error: sample.error })
    }
  }
  const seconds = samples.reduce((sum, ms) => sum + ms, 0) / 1000
  return {
    ...summarizeLatencies(samples),
    errors: errors.length,
    errorSamples: errors.slice(0, 5),
    durationSeconds: round3(seconds),
    requestsPerSecond: seconds > 0 ? round3(samples.length / seconds) : null,
  }
}

/**
 * Judges one workload: it passes when every concurrency-1 repetition has the full request
 * count, a p95 at or below the budget, and no errors.
 */
export function judge(byConcurrency, workload, plan) {
  const c1 = byConcurrency[1] ?? byConcurrency['1']
  const repetitions = c1?.repetitions ?? []
  const errors = Object.values(byConcurrency).reduce((sum, result) => sum + result.repetitions.reduce((total, rep) => total + rep.errors, 0), 0)
  const c1P95s = repetitions.map((rep) => rep.p95)
  const complete = repetitions.length === plan.repetitions && repetitions.every((rep) => rep.count === plan.requestsPerRepetition)
  const withinBudget = c1P95s.length > 0 && c1P95s.every((p95) => p95 !== null && p95 <= workload.budgetMs)
  return {
    c1P95s,
    c1WorstP95: c1P95s.some((p95) => p95 !== null) ? Math.max(...c1P95s.filter((p95) => p95 !== null)) : null,
    errors,
    pass: complete && withinBudget && errors === 0,
  }
}

/**
 * Runs one workload: `plan.warmups` untimed-for-the-verdict requests, then `plan.repetitions`
 * repetitions of `plan.requestsPerRepetition` requests at each concurrency (only 1). Returns
 * the report's workload record.
 */
export async function measureWorkload({ workload, dataset, plan, send, now = () => performance.now() }) {
  const source = requestSource(workload, dataset, send)
  for (let index = 0; index < plan.warmups; index += 1) {
    await timedRequest(workload, source, send, now)
  }
  const byConcurrency = {}
  for (const concurrency of plan.concurrency) {
    const repetitions = []
    for (let run = 1; run <= plan.repetitions; run += 1) {
      repetitions.push({ run, ...(await repetition(workload, source, send, plan.requestsPerRepetition, now)) })
    }
    byConcurrency[concurrency] = { repetitions }
  }
  return workloadRecord(workload, byConcurrency, plan)
}

/** The report's record for one measured workload. */
export function workloadRecord(workload, byConcurrency, plan) {
  return {
    id: workload.id,
    kind: workload.kind,
    ...(workload.list === undefined ? {} : { list: workload.list }),
    expectStatus: workload.expectStatus,
    budgetMs: workload.budgetMs,
    ...judge(byConcurrency, workload, plan),
    concurrency: byConcurrency,
  }
}

/** One console line per workload. */
export function summaryLine(record) {
  const reps = (record.concurrency[1]?.repetitions ?? []).map((rep) => `${String(rep.p50)}/${String(rep.p95)}/${String(rep.p99)}`).join(' | ')
  return `${record.id}: c1 p50/p95/p99 ${reps}; budget ${String(record.budgetMs)} ms; errors ${String(record.errors)}; ${record.pass ? 'pass' : 'MISS'}`
}

/** The overall verdict: limited containers and every workload passing. */
export function overallPass(report) {
  return report.limited === true && report.workloads.length > 0 && report.workloads.every((workload) => workload.pass)
}
