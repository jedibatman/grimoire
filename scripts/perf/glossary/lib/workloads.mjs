// Request sources, the measurement loops, the load wait, and the verdicts of the glossary perf
// client (../perf.mjs). Pure apart from the injected send, clock, load reader, and restart;
// unit-tested in ../glossary-perf.test.mjs.
//
// The latency timing, judgement, and console line are the deck client's
// (../../decks/lib/workloads.mjs): one timed request per `source.next()`, and a workload that
// passes only when every concurrency-1 repetition is complete, within budget, and error-free.
import { repetition, summaryLine, timedRequest, workloadRecord } from '../../decks/lib/workloads.mjs'
import { round3 } from '../../lib/stats.mjs'

export { summaryLine }

export const MECHANICS_PREFIX = '/app-api/rules/mtg/mechanics'

/** The list path, with `q` when given. */
export function listPath(query = null) {
  return query === null ? MECHANICS_PREFIX : `${MECHANICS_PREFIX}?q=${encodeURIComponent(query)}`
}

/** The detail path of one mechanic. */
export function detailPath(id) {
  return `${MECHANICS_PREFIX}/${encodeURIComponent(id)}`
}

/**
 * A problem with the `meta` both answers carry, or null: the rules and the keyword coverage must
 * both be available. A degraded answer, such as coverage `unavailable` after a failed snapshot
 * build, comes back fast with status 200, so it must not count as a timed success.
 */
function metaProblem(meta) {
  if (meta?.rules?.state !== 'available') {
    return `rules state ${JSON.stringify(meta?.rules?.state)}, not available`
  }
  if (meta?.coverage?.state !== 'available') {
    return `coverage state ${JSON.stringify(meta?.coverage?.state)}, not available`
  }
  return null
}

/** A problem with a list body, or null: the data must be an array and the meta available. */
export function listBodyProblem(body) {
  if (!Array.isArray(body?.data)) {
    return 'list body has no data array'
  }
  return metaProblem(body?.meta)
}

/** A problem with a detail body for `id`, or null: the meta and the example cards must be available. */
export function detailBodyProblem(body, id) {
  if (body?.data?.id !== id) {
    return `detail body names ${JSON.stringify(body?.data?.id)}, not ${JSON.stringify(id)}`
  }
  if (body?.data?.examples?.catalog_state !== 'available') {
    return `example catalog state ${JSON.stringify(body?.data?.examples?.catalog_state)}, not available`
  }
  if (!Array.isArray(body?.data?.examples?.cards)) {
    return 'detail body has no example cards array'
  }
  return metaProblem(body?.meta)
}

/**
 * The fixture facts from one list read: refuses unless rules text is loaded, coverage is
 * available, and every fixed mechanic of the plan exists. Returns
 * `{ rules, mechanicCount, coverageState, mechanicIds, noCoverageIds, noExampleIds }`; the
 * client fills `noExampleIds` with `findNoExampleMechanics`.
 */
export function fixtureFromList(body, plan) {
  const problem = listBodyProblem(body)
  if (problem !== null) {
    throw new Error(`The glossary is not ready to measure: ${problem}.`)
  }
  const mechanicIds = body.data.map((summary) => summary.id)
  if (mechanicIds.length === 0) {
    throw new Error('The glossary is not ready to measure: the list has no mechanics.')
  }
  const known = new Set(mechanicIds)
  const fixed = plan.workloads.flatMap((workload) => [...(workload.mechanics ?? []), ...(workload.mechanic === undefined ? [] : [workload.mechanic])])
  const missing = [...new Set(fixed)].filter((id) => !known.has(id))
  if (missing.length > 0) {
    throw new Error(`The glossary is not ready to measure: the edition has no mechanic ${missing.join(', ')}.`)
  }
  const { rules_version: rulesVersion, effective_date: effectiveDate, parser_version: parserVersion } = body.meta.rules
  return {
    rules: { rulesVersion, effectiveDate, parserVersion },
    mechanicCount: body.meta.total_entries,
    coverageState: body.meta.coverage?.state ?? null,
    mechanicIds,
    noCoverageIds: body.data.filter((summary) => summary.coverage?.total === 0).map((summary) => summary.id),
    noExampleIds: [],
  }
}

/**
 * The mechanics whose detail has no example cards and skips the catalog browse, for
 * `detail-no-examples`. Every mechanic names catalog keywords, so the list cannot say which have
 * no cards: this reads, untimed, the details of up to `maxProbes` candidates with no Commander
 * coverage (`fixture.noCoverageIds`) and keeps up to `limit` whose examples total is 0 and whose
 * read took at most `fastMs`. An examples total of 0 also comes back from a full browse that
 * filters every card out, which costs seconds; the time keeps that kind out, so the workload
 * measures a detail without the browse. Returns `{ ids, probes }`, each probe
 * `{ id, status, total, ms, kept }`.
 */
export async function findNoExampleMechanics({ candidates, send, now = () => performance.now(), limit = 5, maxProbes = 10, fastMs = 500 }) {
  const ids = []
  const probes = []
  for (const id of candidates.slice(0, maxProbes)) {
    const started = now()
    const response = await send({ method: 'GET', path: detailPath(id) })
    const ms = round3(now() - started)
    const usable = response.status === 200 && detailBodyProblem(response.body, id) === null
    const total = usable ? response.body.data.examples.total : null
    const kept = total === 0 && ms <= fastMs
    probes.push({ id, status: response.status, total, ms, kept })
    if (kept) {
      ids.push(id)
      if (ids.length === limit) {
        break
      }
    }
  }
  return { ids, probes }
}

/** Cycles `items` forever, starting at the first. */
function cycle(items) {
  let index = 0
  return () => {
    const item = items[index % items.length]
    index += 1
    return item
  }
}

/** The request source of one latency workload over the fixture facts. */
export function requestSource(workload, fixture) {
  const get = (path, check) => ({ method: 'GET', path, check: (response) => check(response.body) })
  switch (workload.kind) {
    case 'list':
      return { next: async () => get(listPath(), listBodyProblem) }
    case 'search': {
      const next = cycle(workload.queries)
      return { next: async () => get(listPath(next()), listBodyProblem) }
    }
    case 'detail-repeat':
    case 'detail-spread':
    case 'detail-no-examples': {
      const ids = { 'detail-repeat': workload.mechanics, 'detail-spread': fixture.mechanicIds, 'detail-no-examples': fixture.noExampleIds }[workload.kind]
      if (ids.length === 0) {
        throw new Error(`workload ${workload.id} has no mechanics to read`)
      }
      const next = cycle(ids)
      return {
        next: async () => {
          const id = next()
          return get(detailPath(id), (body) => detailBodyProblem(body, id))
        },
      }
    }
    default:
      throw new Error(`workload ${String(workload.id)} is not a latency workload`)
  }
}

/** Requests one latency workload sends, warm-ups included. */
export function requestCount(plan) {
  return plan.warmups + plan.repetitions * plan.requestsPerRepetition
}

/**
 * Runs one latency workload: `plan.warmups` requests, then `plan.repetitions` repetitions of
 * `plan.requestsPerRepetition` requests at concurrency 1. Returns the report's record.
 */
export async function measureLatency({ workload, fixture, plan, send, now = () => performance.now() }) {
  const source = requestSource(workload, fixture)
  for (let index = 0; index < plan.warmups; index += 1) {
    await timedRequest(workload, source, send, now)
  }
  const repetitions = []
  for (let run = 1; run <= plan.repetitions; run += 1) {
    repetitions.push({ run, ...(await repetition(workload, source, send, plan.requestsPerRepetition, now)) })
  }
  return { ...workloadRecord(workload, { 1: { repetitions } }, plan), gated: workload.gated !== false }
}

/**
 * Waits until `readLoad()` is under `ceiling`, polling every `pollMs`, for at most `timeoutMs`.
 * Returns `{ load, waitedMs }`; throws when the load never fell.
 */
export async function waitForLoad({ readLoad, ceiling, timeoutMs, pollMs = 15_000, sleep, now }) {
  const started = now()
  for (;;) {
    const load = readLoad()
    if (load < ceiling) {
      return { load: round3(load), waitedMs: Math.round(now() - started) }
    }
    if (now() - started >= timeoutMs) {
      throw new Error(`Refusing to measure: the 1-minute load stayed at or above ${String(ceiling)} for ${String(Math.round(timeoutMs / 1000))} s (last ${load.toFixed(2)}).`)
    }
    await sleep(pollMs)
  }
}

/**
 * Runs one restart workload: for each round, waits for the load ceiling, restarts web, waits
 * for readiness with the catalog available, signs in, and times one read, recording how long
 * each step took. `deps` supplies
 * `waitLoad()`, `restart()`, `waitReady()`, `signIn()`, `send(session, request)`, and `now()`.
 */
export async function measureRestarts({ workload, deps }) {
  const path = workload.kind === 'first-list' ? listPath() : detailPath(workload.mechanic)
  const check = workload.kind === 'first-list' ? listBodyProblem : (body) => detailBodyProblem(body, workload.mechanic)
  const rounds = []
  for (let round = 1; round <= workload.rounds; round += 1) {
    const load = await deps.waitLoad()
    const restartStarted = deps.now()
    await deps.restart()
    const restarted = deps.now()
    await deps.waitReady()
    const ready = deps.now()
    const session = await deps.signIn()
    const started = deps.now()
    const signInMs = Math.round(started - ready)
    let status = null
    let error = null
    try {
      const response = await deps.send(session, { method: 'GET', path })
      status = response.status
      error = response.status === workload.expectStatus ? check(response.body) : `HTTP ${String(response.status)}`
    } catch (caught) {
      error = String(caught.cause?.code ?? caught.message)
    }
    const ms = round3(deps.now() - started)
    rounds.push({
      round,
      load: load.load,
      loadWaitedMs: load.waitedMs,
      restartMs: Math.round(restarted - restartStarted),
      readyAfterRestartMs: Math.round(ready - restarted),
      signInMs,
      firstReadMs: ms,
      status,
      error,
    })
  }
  return restartRecord(workload, rounds)
}

/** The report record of a workload that could not run: a miss when gated. */
export function failedRecord(workload, error) {
  return { id: workload.id, kind: workload.kind, expectStatus: workload.expectStatus, budgetMs: workload.budgetMs, gated: workload.gated !== false, pass: false, error }
}

/** The report record of a restart workload: every round must answer and be within budget. */
export function restartRecord(workload, rounds) {
  const times = rounds.map((round) => round.firstReadMs)
  const errors = rounds.filter((round) => round.error !== null).length
  return {
    id: workload.id,
    kind: workload.kind,
    expectStatus: workload.expectStatus,
    budgetMs: workload.budgetMs,
    gated: workload.gated !== false,
    worstMs: times.length > 0 ? Math.max(...times) : null,
    errors,
    pass: rounds.length === workload.rounds && errors === 0 && times.every((ms) => ms <= workload.budgetMs),
    rounds,
  }
}

/** One console line for a restart record. */
export function restartSummaryLine(record) {
  const rounds = record.rounds.map((round) => `${String(round.firstReadMs)} ms (ready +${String(round.readyAfterRestartMs)} ms, sign-in ${String(round.signInMs)} ms, load ${String(round.load)})`).join(' | ')
  return `${record.id}: first read ${rounds}; budget ${String(record.budgetMs)} ms; errors ${String(record.errors)}; ${record.pass ? 'pass' : 'MISS'}`
}

/** The rules support snapshot builds (event 1510) in `docker logs` text: `{ at, elapsedMs, cardCount }`. */
export function snapshotBuilds(logText) {
  const builds = []
  for (const line of String(logText).split('\n')) {
    if (!line.includes('"EventId":1510')) {
      continue
    }
    try {
      const entry = JSON.parse(line)
      if (entry.EventId === 1510) {
        builds.push({ at: entry.Timestamp, elapsedMs: round3(entry.State?.elapsedMs ?? null), cardCount: entry.State?.cardCount ?? null })
      }
    } catch {
      // A line that is not a whole JSON entry is not an event.
    }
  }
  return builds
}

/** True when the run is limited, measured something, and every gated workload passed. */
export function overallPass(report) {
  const gated = report.workloads.filter((workload) => workload.gated !== false)
  return report.limited === true && gated.length > 0 && gated.every((workload) => workload.pass === true)
}
