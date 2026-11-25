// Request sources, the stand-in human, the measurement loop, and the verdicts of the playtest
// resource client (../perf.mjs). Pure apart from the injected `send` and clock; unit-tested in
// ../playtest-perf.test.mjs with a fake `send`.
//
// The timing, the budget judgement, and the console line are the deck client's
// (../../decks/lib/workloads.mjs): one timed request per `source.next()`, with untimed work
// inside `next()` kept off the clock, and a workload that passes only when every
// concurrency-1 repetition is complete, within budget, and free of errors.
//
// `repetition` and `measureWorkload` stay here rather than in ../../lib: they differ from the
// deck client's by redacting session handles, by the stop checkpoint, and by the action
// workload's AI gate, and sharing them would mean editing the deck suite to pass its own
// `redactPath` in. A later change that owns both suites can move them with that parameter.
//
// The action budget is "action with AI": an action sample is a command whose answer reported
// `aiSteps > 0`. Commands answered without AI work (a land played while p1 keeps priority, for
// example) are still sent and timed, but leave the percentile; each repetition counts them in
// `withoutAi` and keeps sending until it holds `requestsPerRepetition` AI samples, or gives up
// after `MAX_ATTEMPTS_PER_SAMPLE` times that many requests and is then incomplete (a miss).
// Errors always count as samples.
import { randomUUID } from 'node:crypto'

import { judge, summaryLine, timedRequest, workloadRecord } from '../../decks/lib/workloads.mjs'
import { median, round3, summarizeLatencies } from '../../lib/stats.mjs'
import { readinessProblems } from './fixture.mjs'

export { judge, summaryLine, workloadRecord }

export const PLAYTESTS_PREFIX = '/app-api/playtests'
export const MIB = 1024 * 1024
/** Requests a gated repetition may send per sample it must hold before it gives up. */
export const MAX_ATTEMPTS_PER_SAMPLE = 20

/** Action types the stand-in human prefers, in order: keep, draw, play a land, pass. */
export const ACTION_PREFERENCE = Object.freeze(['keep_hand', 'draw', 'play_land', 'pass_priority'])

const UUID = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/giu

/** A request path with deck identifiers and session handles replaced, for error samples. */
export function redactPath(path) {
  return String(path)
    .replace(/\/sessions\/[^/]+/u, '/sessions/<session>')
    .replace(UUID, '<id>')
}

/** The table request body: the three opponent decks, in seat order. */
export function tableBody(decks) {
  return JSON.stringify({ opponentDeckIds: decks.slice(1) })
}

/**
 * p1's next command from a session read model, as a person who never chooses would play:
 * `{ kind: 'advance' }` after `budget_exhausted`, else `{ kind: 'action', actionId, type }` for
 * the first preferred action type whose inputs are all optional, else any such action, else
 * `{ kind: 'ended', reason }` when nothing can be sent (game over, no legal action, an AI
 * failure, or only actions that need a choice).
 */
export function nextCommand(session) {
  if (session?.status === 'finished') {
    return { kind: 'ended', reason: session.stopReason ?? 'finished' }
  }
  if (session?.stopReason === 'budget_exhausted') {
    return { kind: 'advance' }
  }
  const free = (session?.legalActions ?? []).filter((action) => (action.inputs ?? []).every((input) => input.required !== true))
  for (const type of ACTION_PREFERENCE) {
    const action = free.find((candidate) => candidate.type === type)
    if (action) {
      return { kind: 'action', actionId: action.id, type }
    }
  }
  if (free.length > 0) {
    return { kind: 'action', actionId: free[0].id, type: free[0].type }
  }
  return { kind: 'ended', reason: session?.stopReason ?? 'no_legal_actions' }
}

/** The request for one command on a session: an action or a continue, with a fresh command id. */
export function commandRequest(sessionId, session, command, commandId = randomUUID()) {
  const path = `${PLAYTESTS_PREFIX}/sessions/${sessionId}`
  if (command.kind === 'advance') {
    return { method: 'POST', path: `${path}/advance`, body: JSON.stringify({ commandId, expectedStateHash: session.stateHash }) }
  }
  if (command.kind === 'action') {
    return { method: 'POST', path: `${path}/actions`, body: JSON.stringify({ commandId, expectedStateHash: session.stateHash, actionId: command.actionId }) }
  }
  throw new Error(`No request for a ${String(command.kind)} command.`)
}

/** Problems with a session read model. */
export function sessionProblems(session, sessionId = undefined) {
  const problems = []
  if (typeof session?.sessionId !== 'string' || session.sessionId === '') {
    problems.push('no sessionId')
  } else if (sessionId !== undefined && session.sessionId !== sessionId) {
    problems.push('another session answered')
  }
  if (typeof session?.stateHash !== 'string' || session.stateHash === '') {
    problems.push('no stateHash')
  }
  if (!Array.isArray(session?.actionLog)) {
    problems.push('no actionLog')
  }
  return problems
}

/** The entries in a session's action log: the steps the game has advanced. */
export function stepCount(session) {
  return Array.isArray(session?.actionLog) ? session.actionLog.length : 0
}

/**
 * One live table the client drives: `{ user, sessionId, session }`, where `session` is the
 * latest read model. `apply(response)` keeps it current from a command answer, or from the
 * `current` member of a state conflict.
 */
export function createTable(user, sessionId, session) {
  return {
    user,
    sessionId,
    session,
    apply(response) {
      if (response.status === 200 && response.body?.session) {
        this.session = response.body.session
      } else if (response.status === 409 && response.body?.current) {
        this.session = response.body.current
      }
    },
  }
}

/**
 * A request source for one latency workload. `await next()` returns the timed request
 * `{ method, path, body, check?, after? }` (see the deck client's `timedRequest`).
 *
 * `dataset` holds the first fixture user's `decks` (human first). `tables` gives the sessions:
 * `start(user)` starts one untimed and returns its table, `end(table)` deletes it untimed,
 * `register(user, sessionId)` records a session a timed start made, and `measured()` returns
 * the table the action and read workloads share, starting it untimed when there is none or
 * when its game can take no more commands. `counters` collects what the action workload sent.
 */
export function requestSource(workload, dataset, tables, counters = { actions: 0, advances: 0, aiSteps: 0, restarts: 0 }) {
  const human = dataset.decks[0]
  switch (workload.kind) {
    case 'readiness': {
      const check = (response) => {
        const problems = readinessProblems(response.body)
        return problems.length === 0 ? null : problems.join('; ')
      }
      return { counters, next: async () => ({ method: 'POST', path: `${PLAYTESTS_PREFIX}/decks/${human}/readiness`, body: tableBody(dataset.decks), check }) }
    }
    case 'start': {
      // Each start ends the one before it, untimed, so the user stays under its cap and no
      // timed start pays for an eviction.
      let previous = null
      const check = (response) => {
        const problems = sessionProblems(response.body)
        return problems.length === 0 ? null : problems.join('; ')
      }
      return {
        counters,
        next: async () => {
          if (previous !== null) {
            const ending = previous
            previous = null
            await tables.end(ending)
          }
          const after = (response) => {
            if (response.status === 201 && typeof response.body?.sessionId === 'string') {
              previous = tables.register(0, response.body.sessionId, response.body)
            }
          }
          return { method: 'POST', path: `${PLAYTESTS_PREFIX}/decks/${human}/sessions`, body: tableBody(dataset.decks), check, after }
        },
        finish: async () => {
          if (previous !== null) {
            await tables.end(previous)
            previous = null
          }
        },
      }
    }
    case 'action': {
      // The AI steps of the last answer: null until a 200 arrives for the request in flight.
      let lastAiSteps = null
      return {
        counters,
        // A sample counts for the action budget only when its command made the AI work.
        counts: () => lastAiSteps === null || lastAiSteps > 0,
        next: async () => {
          lastAiSteps = null
          let table = await tables.measured()
          let command = nextCommand(table.session)
          if (command.kind === 'ended') {
            counters.restarts += 1
            await tables.end(table)
            table = await tables.measured()
            command = nextCommand(table.session)
            if (command.kind === 'ended') {
              throw new Error(`a fresh session takes no command (${command.reason})`)
            }
          }
          const request = commandRequest(table.sessionId, table.session, command)
          const check = (response) => {
            const problems = sessionProblems(response.body?.session, table.sessionId)
            if (response.body?.replayed !== false) {
              problems.push('the command was replayed')
            }
            return problems.length === 0 ? null : problems.join('; ')
          }
          const after = (response) => {
            table.apply(response)
            if (response.status === 200) {
              lastAiSteps = Number(response.body?.aiSteps ?? 0)
              counters[command.kind === 'advance' ? 'advances' : 'actions'] += 1
              counters.aiSteps += lastAiSteps
            }
          }
          return { ...request, check, after }
        },
      }
    }
    case 'read': {
      return {
        counters,
        next: async () => {
          const table = await tables.measured()
          const check = (response) => {
            const problems = sessionProblems(response.body, table.sessionId)
            return problems.length === 0 ? null : problems.join('; ')
          }
          const after = (response) => {
            if (response.status === 200) {
              table.session = response.body
            }
          }
          return { method: 'GET', path: `${PLAYTESTS_PREFIX}/sessions/${table.sessionId}`, body: null, check, after }
        },
      }
    }
    default:
      throw new Error(`Unknown latency workload kind ${String(workload.kind)} in ${String(workload.id)}.`)
  }
}

/**
 * One repetition of `count` counted samples, as the deck client's, with session handles kept
 * out of the error samples. A source with `counts()` gates its samples: an error-free request
 * it does not count is added to `withoutAi` and replaced, up to `MAX_ATTEMPTS_PER_SAMPLE`
 * requests per sample. `halt()` runs before each request.
 */
export async function repetition(workload, source, send, count, now, halt = () => {}) {
  const samples = []
  const errors = []
  let counted = 0
  let withoutAi = 0
  for (let attempts = 0; counted < count && attempts < count * MAX_ATTEMPTS_PER_SAMPLE; attempts += 1) {
    halt()
    const sample = await timedRequest(workload, source, send, now)
    if (sample.error === null && source.counts !== undefined && !source.counts()) {
      withoutAi += 1
      continue
    }
    counted += 1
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
    ...(source.counts === undefined ? {} : { withoutAi }),
  }
}

/**
 * Runs one latency workload: `plan.warmups` requests, then `plan.repetitions` repetitions of
 * `plan.requestsPerRepetition` counted samples at concurrency 1. Returns the report's record,
 * with the action workload's command counts under `commands` and its sample rule under
 * `sampleRule`. `halt()` runs before each request.
 */
export async function measureWorkload({ workload, dataset, tables, plan, send, now = () => performance.now(), halt = () => {} }) {
  const source = requestSource(workload, dataset, tables)
  try {
    for (let index = 0; index < plan.warmups; index += 1) {
      halt()
      await timedRequest(workload, source, send, now)
    }
    const byConcurrency = {}
    for (const concurrency of plan.concurrency) {
      const repetitions = []
      for (let run = 1; run <= plan.repetitions; run += 1) {
        repetitions.push({ run, ...(await repetition(workload, source, send, plan.requestsPerRepetition, now, halt)) })
      }
      byConcurrency[concurrency] = { repetitions }
    }
    const record = workloadRecord(workload, byConcurrency, plan)
    if (workload.kind !== 'action') {
      return record
    }
    return {
      ...record,
      sampleRule: 'commands whose answer reported aiSteps > 0; commands without AI work are sent and counted in withoutAi, not in the percentile',
      commands: { ...source.counters },
    }
  } finally {
    await source.finish?.()
  }
}

/** Bytes in one `docker stats` MemUsage value, such as `412.5MiB / 2GiB`: the part before the slash. */
export function parseMemoryUsage(text) {
  const match = /^\s*([0-9]+(?:\.[0-9]+)?)\s*([KMGT]?i?B|[kKMGT]B)\s*(?:\/|$)/u.exec(String(text))
  if (!match) {
    throw new Error(`Cannot read memory usage ${JSON.stringify(String(text))}.`)
  }
  const units = { B: 1, KiB: 1024, MiB: MIB, GiB: 1024 * MIB, TiB: 1024 * 1024 * MIB, kB: 1e3, KB: 1e3, MB: 1e6, GB: 1e9, TB: 1e12 }
  const factor = units[match[2]]
  if (factor === undefined) {
    throw new Error(`Unknown memory unit ${match[2]}.`)
  }
  return Math.round(Number(match[1]) * factor)
}

/**
 * The memory verdict: the median of the samples with every session live, less the median of
 * the baseline samples taken with none, judged against `budgetMiB`. It passes only when every
 * one of `workload.sessions` sessions reached `workload.steps` steps and was still live when
 * the samples were taken.
 */
export function memoryVerdict(workload, { baselineSamples, afterSamples, sessions }) {
  const baselineBytes = median(baselineSamples)
  const afterBytes = median(afterSamples)
  const addedBytes = baselineBytes === null || afterBytes === null ? null : afterBytes - baselineBytes
  const reached = sessions.filter((session) => session.live === true && session.steps >= workload.steps).length
  const complete = sessions.length === workload.sessions && reached === workload.sessions
  const withinBudget = addedBytes !== null && addedBytes <= workload.budgetMiB * MIB
  return {
    baselineBytes,
    afterBytes,
    addedBytes,
    addedMiB: addedBytes === null ? null : round3(addedBytes / MIB),
    sessionsReached: reached,
    complete,
    pass: complete && withinBudget && baselineSamples.length === workload.samples && afterSamples.length === workload.samples,
  }
}

/** One console line for the memory record. */
export function memorySummaryLine(record) {
  return (
    `${record.id}: ${String(record.sessionsReached)}/${String(record.sessions)} sessions at ${String(record.steps)} steps; ` +
    `added ${String(record.addedMiB)} MiB; budget ${String(record.budgetMiB)} MiB; ${record.pass ? 'pass' : 'MISS'}`
  )
}

/** The overall verdict: limited containers and every selected workload passing. */
export function overallPass(report) {
  return report.limited === true && report.workloads.length > 0 && report.workloads.every((workload) => workload.pass === true)
}
