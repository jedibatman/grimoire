// Request sources, the measurement loop, and budget judgement for the analytics performance
// client (../perf.mjs). Pure apart from the injected `send`, clocks, sleep, and capture reader;
// unit-tested in ../analytics-perf.test.mjs with fakes.
import { round3, summarizeLatencies } from '../../lib/stats.mjs'
import { attributeCaptures, newTrace, summarizeCaptures } from './captures.mjs'
import { MUTATION_KINDS } from './plan.mjs'

export const COLLECTION_CARDS = '/app-api/collection/cards'
export const DASHBOARD = '/app-api/analytics/dashboard'
export const EVENTS = '/app-api/analytics/events'
/** The set code of every group create makes, so leftovers can be found and removed. */
export const CREATED_SET_CODE = 'APF'
export const CREATED_NAME_PREFIX = 'Analytics perf create'

/** One valid product event from the vocabulary (design Decision 10); it needs no metadata. */
export const PRODUCT_EVENT = Object.freeze({
  eventName: 'value_surface_engaged',
  surface: 'collection_index',
  deviceClass: 'desktop',
  acquisitionContext: null,
  valueIntent: 'collection_overview',
  metadata: {},
})

const UUID = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/giu

/** A request path with every identifier replaced by `<id>`, for error samples. */
export function redactPath(path) {
  return String(path).replace(UUID, '<id>')
}

/** Problems with a dashboard answer: the present snapshot, the full history, and the capture size. */
export function dashboardProblems(body, fixture) {
  const problems = []
  if (body?.snapshotStatus !== 'present') {
    problems.push(`snapshotStatus ${JSON.stringify(body?.snapshotStatus ?? null)}, expected "present"`)
  }
  if (!Array.isArray(body?.history) || body.history.length !== fixture.snapshots) {
    problems.push(`history holds ${String(Array.isArray(body?.history) ? body.history.length : null)} snapshots, expected ${String(fixture.snapshots)}`)
  }
  if (body?.latestSnapshot?.uniqueCards !== fixture.captureGroups) {
    problems.push(`latestSnapshot.uniqueCards ${String(body?.latestSnapshot?.uniqueCards ?? null)}, expected ${String(fixture.captureGroups)}`)
  }
  return problems
}

/**
 * A request source for one workload: `next()` returns the timed request
 * `{ method, path, body, check?, after? }`. `check(response)` returns a problem or null for a
 * response whose status already matched; `after(response)` sees every response.
 *
 * `dataset` holds `groups.base` and `groups.extension` (representative ids), `created` (ids
 * create made, which delete consumes), and `fixture`. Update and delete sources never reuse a
 * group, so concurrent requests never touch the same one.
 */
export function requestSource(workload, dataset) {
  let index = 0
  switch (workload.kind) {
    case 'update-quantity': {
      const ids = dataset.groups?.[workload.groups] ?? []
      const body = JSON.stringify({ card: { quantity: workload.quantity } })
      return {
        next: () => {
          const id = ids[index]
          if (id === undefined) {
            throw new Error(`${workload.id} ran out of ${String(workload.groups)} groups after ${String(index)} requests.`)
          }
          index += 1
          return { method: 'PATCH', path: `${COLLECTION_CARDS}/${id}`, body }
        },
      }
    }
    case 'create':
      return {
        next: () => {
          index += 1
          const card = {
            game: 'other',
            name: `${CREATED_NAME_PREFIX} ${String(index).padStart(4, '0')}`,
            set_code: CREATED_SET_CODE,
            collector_number: String(index),
            quantity: 1,
            finish: 'nonfoil',
          }
          const after = (response) => {
            if (response.status === 201 && typeof response.body?.data?.id === 'string') {
              dataset.created.push(response.body.data.id)
            }
          }
          return { method: 'POST', path: COLLECTION_CARDS, body: JSON.stringify({ card }), after }
        },
      }
    case 'delete':
      return {
        next: () => {
          const id = dataset.created.shift()
          if (id === undefined) {
            throw new Error(`${workload.id} ran out of created groups after ${String(index)} requests; create must run first.`)
          }
          index += 1
          return { method: 'DELETE', path: `${COLLECTION_CARDS}/${id}`, body: null }
        },
      }
    case 'dashboard': {
      const check = (response) => {
        const problems = dashboardProblems(response.body, dataset.fixture)
        return problems.length === 0 ? null : problems.join('; ')
      }
      return { next: () => ({ method: 'POST', path: DASHBOARD, body: null, check }) }
    }
    case 'event': {
      const body = JSON.stringify(PRODUCT_EVENT)
      return { next: () => ({ method: 'POST', path: EVENTS, body }) }
    }
    default:
      throw new Error(`Unknown workload kind ${String(workload.kind)} in ${String(workload.id)}.`)
  }
}

/**
 * One timed request under a fresh trace. A thrown source, a failed send, a status other than
 * `expectStatus`, or a failed check is an error. Returns `{ ms, status, error, method, path, trace }`.
 */
export async function timedRequest(workload, source, send, { now, trace = newTrace }) {
  let request
  try {
    request = source.next()
  } catch (error) {
    return { ms: null, status: null, error: String(error.message), method: null, path: null, trace: null }
  }
  const context = trace()
  const started = now()
  try {
    const response = await send({ ...request, headers: { traceparent: context.header } })
    const ms = now() - started
    request.after?.(response)
    let error = null
    if (response.status !== workload.expectStatus) {
      error = `HTTP ${String(response.status)}`
    } else if (request.check) {
      error = request.check(response)
    }
    return { ms, status: response.status, error, method: request.method, path: request.path, trace: context.traceId }
  } catch (error) {
    return { ms: now() - started, status: null, error: String(error.cause?.code ?? error.message), method: request.method, path: request.path, trace: context.traceId }
  }
}

/**
 * `count` requests from `concurrency` workers. Returns `{ summary, traces }`: the percentiles
 * of the timed samples with errors and throughput, and the traces the requests carried.
 */
export async function repetition(workload, source, send, count, concurrency, clocks) {
  let issued = 0
  const samples = []
  const errors = []
  const traces = new Set()
  const started = clocks.now()
  async function worker() {
    while (issued < count) {
      issued += 1
      const sample = await timedRequest(workload, source, send, clocks)
      if (sample.ms !== null) {
        samples.push(sample.ms)
      }
      if (sample.trace !== null) {
        traces.add(sample.trace)
      }
      if (sample.error !== null) {
        errors.push({ method: sample.method, path: sample.path === null ? null : redactPath(sample.path), status: sample.status, error: sample.error })
      }
    }
  }
  await Promise.all(Array.from({ length: concurrency }, worker))
  const seconds = (clocks.now() - started) / 1000
  return {
    summary: {
      ...summarizeLatencies(samples),
      errors: errors.length,
      errorSamples: errors.slice(0, 5),
      durationSeconds: round3(seconds),
      requestsPerSecond: seconds > 0 ? round3(samples.length / seconds) : null,
    },
    traces,
  }
}

/** The p95 a workload's budget judges for one repetition: the request's, or its captures'. */
export function measuredP95(workload, rep) {
  return workload.measure === 'capture' ? (rep.capture?.elapsed?.p95 ?? null) : rep.p95
}

/**
 * Judges one workload: it passes when every concurrency-1 repetition is complete with its
 * measured p95 at or below the budget, no request at any concurrency failed, and every
 * repetition's captures match its requests. `correlation` is how captures were matched: a
 * workload that expects captures passes only on `trace`, and time-matched captures are never
 * judged.
 */
export function judge(byConcurrency, workload, plan, correlation = 'trace') {
  const c1 = byConcurrency[1] ?? byConcurrency['1']
  const repetitions = c1?.repetitions ?? []
  const all = Object.values(byConcurrency).flatMap((result) => result.repetitions)
  const errors = all.reduce((sum, rep) => sum + rep.errors, 0)
  const c1P95s = repetitions.map((rep) => measuredP95(workload, rep))
  const captureProblems = []
  if (MUTATION_KINDS.has(workload.kind) && correlation !== 'trace') {
    captureProblems.push(`captures were matched by ${correlation}, not by trace, so they cannot be shown to be this run's`)
  }
  // Time-matched captures are a diagnostic only: they are recorded, never judged.
  if (correlation !== 'time') {
    for (const [level, result] of Object.entries(byConcurrency)) {
      for (const rep of result.repetitions) {
        if (rep.capture && !rep.capture.complete) {
          const unexpected = [...(rep.capture.unexpectedSources ?? []), ...(rep.capture.unexpectedGroupCounts ?? [])]
          captureProblems.push(
            `concurrency ${level} repetition ${String(rep.run)}: ${String(rep.capture.completed)} completed of ${String(rep.capture.expected)} expected, ` +
              `${String(rep.capture.failures)} failed${unexpected.length > 0 ? `, unexpected ${unexpected.map(String).join(', ')}` : ''}`,
          )
        }
      }
    }
  }
  const complete =
    repetitions.length === plan.repetitions &&
    repetitions.every((rep) => rep.count === plan.requestsPerRepetition && (workload.measure !== 'capture' || rep.capture?.elapsed?.count === plan.requestsPerRepetition))
  const withinBudget = c1P95s.length > 0 && c1P95s.every((p95) => p95 !== null && p95 <= workload.budgetMs)
  const known = c1P95s.filter((p95) => p95 !== null)
  return {
    captureCorrelation: correlation,
    c1P95s,
    c1WorstP95: known.length > 0 ? Math.max(...known) : null,
    c1RequestP95s: repetitions.map((rep) => rep.p95),
    c1CaptureP95s: repetitions.map((rep) => rep.capture?.elapsed?.p95 ?? null),
    errors,
    captureProblems,
    pass: complete && withinBudget && errors === 0 && captureProblems.length === 0,
  }
}

/**
 * Runs one workload: warm-ups, then `plan.repetitions` repetitions at each concurrency, with
 * `plan.gapMs` of idle time before each phase and before the capture log is read. Captures are
 * attributed to their phase and summarized per repetition. Returns the report's record.
 *
 * `clocks` is `{ now, wallNow, sleep, trace? }`: a monotonic clock, a wall clock in
 * milliseconds since the epoch, an async sleep, and an optional trace factory.
 * `readCaptures(sinceWallMs)` returns parsed capture events logged since then.
 */
export async function measureWorkload({ workload, dataset, plan, send, clocks, readCaptures }) {
  const source = requestSource(workload, dataset)
  const expectedPerRequest = MUTATION_KINDS.has(workload.kind) ? 1 : 0
  // A read may capture nothing, so it allows no source at all.
  const allowed = MUTATION_KINDS.has(workload.kind) ? { sources: workload.captureSources, groupCounts: workload.captureGroupCounts } : { sources: [] }
  const windows = []
  const begun = clocks.wallNow()

  const warmup = { key: 'warmup', start: clocks.wallNow(), traces: new Set() }
  for (let index = 0; index < plan.warmups; index += 1) {
    const sample = await timedRequest(workload, source, send, clocks)
    if (sample.trace !== null) {
      warmup.traces.add(sample.trace)
    }
  }
  warmup.end = clocks.wallNow()
  windows.push(warmup)

  const byConcurrency = {}
  for (const concurrency of plan.concurrency) {
    const repetitions = []
    for (let run = 1; run <= plan.repetitions; run += 1) {
      await clocks.sleep(plan.gapMs)
      const start = clocks.wallNow()
      const { summary, traces } = await repetition(workload, source, send, plan.requestsPerRepetition, concurrency, clocks)
      windows.push({ key: `${String(concurrency)}:${String(run)}`, start, end: clocks.wallNow(), traces })
      repetitions.push({ run, ...summary })
    }
    byConcurrency[concurrency] = { repetitions }
  }

  await clocks.sleep(plan.gapMs)
  const events = await readCaptures(begun - plan.gapMs)
  const attributed = attributeCaptures(events, windows, { toleranceMs: plan.gapMs / 2 })
  for (const [concurrency, result] of Object.entries(byConcurrency)) {
    for (const rep of result.repetitions) {
      rep.capture = summarizeCaptures(attributed.byWindow.get(`${concurrency}:${String(rep.run)}`), rep.count * expectedPerRequest, allowed)
    }
  }
  const warm = summarizeCaptures(attributed.byWindow.get('warmup'), 0)
  return {
    id: workload.id,
    kind: workload.kind,
    ...(workload.groups === undefined ? {} : { groups: workload.groups }),
    measure: workload.measure,
    expectStatus: workload.expectStatus,
    budgetMs: workload.budgetMs,
    expectedCaptureSources: allowed.sources ?? [],
    expectedCaptureGroupCounts: allowed.groupCounts ?? null,
    ...judge(byConcurrency, workload, plan, attributed.correlation),
    unattributedCaptureEvents: attributed.unattributed,
    warmupCaptures: { completed: warm.completed, failures: warm.failures },
    concurrency: byConcurrency,
  }
}

/** One console line per workload. */
export function summaryLine(record) {
  const reps = (level) => (record.concurrency[level]?.repetitions ?? []).map((rep) => `${String(rep.p50)}/${String(rep.p95)}/${String(rep.p99)}`).join(' | ')
  const captures = record.c1CaptureP95s.some((p95) => p95 !== null) ? `; capture c1 p95 ${record.c1CaptureP95s.map(String).join(' | ')}` : ''
  return (
    `${record.id}: c1 p50/p95/p99 ${reps(1)}; c5 ${reps(5)}${captures}; ` +
    `budget ${String(record.budgetMs)} ms on the ${record.measure}; errors ${String(record.errors)}; ` +
    `capture problems ${String(record.captureProblems.length)}; ${record.pass ? 'pass' : 'MISS'}`
  )
}

/** The overall verdict: limited containers and every workload passing. */
export function overallPass(report) {
  return report.limited === true && report.workloads.length > 0 && report.workloads.every((workload) => workload.pass)
}
