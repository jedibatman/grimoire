// The playtest resource run's lifecycle: check the database, write the synthetic commander and
// ingest the ruleset and banlist when they are missing, build every fixture user's four decks
// and check their table is ready, measure the memory workload and then the latency workloads,
// then end every session and delete what the run made. Pure apart from the injected
// dependencies; unit-tested in ../playtest-perf.test.mjs.
//
// `deps` is `{ sends, sql, copyImportFiles, removeImportFiles, ingest, memory, sleep, now? }`:
// one `send(request)` per signed-in fixture user (`{ method, path, body }` to `{ status, body }`),
// `sql({ script, readOnly })` returning psql's stdout, `copyImportFiles()` placing rules.txt and
// banlist.json in the host import directory and `removeImportFiles()` taking them away again,
// `ingest(mode)` returning the mode's exit code, `memory()` returning the web container's memory
// use in bytes, and an async `sleep(ms)`.
//
// The memory workload always runs first, so its baseline is taken after the fixture is built
// and before this run starts any session.
//
// `state` is shared with perf.mjs's signal handlers: `decks` lists `{ user, role, id }` the
// moment each create answers 201, `sessions` maps each live session handle to its user the
// moment a start answers 201, and `cleanup` collects one result per delete. A signal only sets
// `state.stopping`: every deck create, session start, and measured request checks it first and
// throws `StopRequested`, so the run unwinds through its own cleanup and no request that could
// create a session or deck is sent after the signal.
import {
  DECKS_PREFIX,
  commanderDelete,
  commanderInsert,
  deckCreateBody,
  deckNames,
  deckProblems,
  deckRequests,
  fixtureNeeds,
  ingestOutcome,
  parseState,
  readinessProblems,
  stateQuery,
} from './fixture.mjs'
import { sessionSpread } from './plan.mjs'
import { PLAYTESTS_PREFIX, commandRequest, createTable, measureWorkload, memoryVerdict, nextCommand, sessionProblems, stepCount, tableBody } from './workloads.mjs'

/** A fresh lifecycle state. */
export function createState() {
  return { decks: [], sessions: new Map(), fixtureChecked: false, stopping: null, cleanup: { sessions: [], decks: [], commander: null } }
}

/** Thrown at the next checkpoint after a signal set `state.stopping`. */
export class StopRequested extends Error {
  constructor(signal) {
    super(`Stopped by ${String(signal)}.`)
    this.name = 'StopRequested'
  }
}

/** A checkpoint: throws `StopRequested` once a signal asked the run to stop. */
export function haltFor(state) {
  return () => {
    if (state.stopping) {
      throw new StopRequested(state.stopping)
    }
  }
}

/** Sends one fixture request and throws unless it answers `expectStatus`. */
async function expect(send, request, expectStatus, what) {
  const response = await send(request)
  if (response.status !== expectStatus) {
    const type = response.body?.type ?? null
    throw new Error(`${what} answered ${String(response.status)} ${JSON.stringify(type)}; expected ${String(expectStatus)}.`)
  }
  return response
}

/** Ends every recorded session; a 404 means it is already gone. */
export async function endSessions(sends, state) {
  for (let entry = state.sessions.entries().next(); !entry.done; entry = state.sessions.entries().next()) {
    const [sessionId, user] = entry.value
    state.sessions.delete(sessionId)
    let result
    try {
      const response = await sends[user]({ method: 'DELETE', path: `${PLAYTESTS_PREFIX}/sessions/${sessionId}`, body: null })
      result = { user, status: response.status, ended: response.status === 204 || response.status === 404 }
    } catch (error) {
      result = { user, status: null, ended: false, error: String(error.cause?.code ?? error.message) }
    }
    state.cleanup.sessions.push(result)
  }
}

/**
 * The result of the commander delete from its `remaining|references` line. A row that stays
 * because decks an earlier `--keep-fixture` run kept still name it is `kept`, not a failure;
 * the next run reuses it.
 */
export function commanderOutcome(output) {
  const [remaining, references] = String(output).trim().split('\n').pop().split('|').map(Number)
  if (remaining === 0) {
    return { deleted: true, remaining }
  }
  if (references > 0) {
    return { deleted: false, kept: true, remaining, references, reason: 'decks kept by an earlier --keep-fixture run name it' }
  }
  return { deleted: false, remaining, references }
}

/**
 * Ends every session, then, unless `keepFixture`, deletes every recorded deck and, when every
 * deck delete answered 204, the synthetic commander. Each result is in `state.cleanup`.
 */
export async function cleanupFixture({ sends, sql, state, keepFixture }) {
  await endSessions(sends, state)
  if (keepFixture) {
    return state.cleanup
  }
  while (state.decks.length > 0) {
    const { user, role, id } = state.decks.shift()
    let result
    try {
      const response = await sends[user]({ method: 'DELETE', path: `${DECKS_PREFIX}/${id}`, body: null })
      result = { user, role, status: response.status, deleted: response.status === 204 }
    } catch (error) {
      result = { user, role, status: null, deleted: false, error: String(error.cause?.code ?? error.message) }
    }
    state.cleanup.decks.push(result)
  }
  if (state.fixtureChecked && state.cleanup.commander === null) {
    if (state.cleanup.decks.some((result) => !result.deleted)) {
      state.cleanup.commander = { deleted: false, error: 'kept: a fixture deck of this run was not deleted and still names it' }
    } else {
      try {
        state.cleanup.commander = commanderOutcome(sql({ script: commanderDelete(), readOnly: false }))
      } catch (error) {
        state.cleanup.commander = { deleted: false, error: String(error.message) }
      }
    }
  }
  return state.cleanup
}

/** True when a session or deck delete failed, or the commander stayed for any reason but kept decks. */
export function cleanupFailed(state) {
  const { sessions, decks, commander } = state.cleanup
  return sessions.some((result) => !result.ended) || decks.some((result) => !result.deleted) || (commander?.deleted === false && commander.kept !== true)
}

/**
 * The session handles of the run: `start(user)` starts one untimed on that user's table,
 * `register` records one a timed start made, `end(table)` deletes one untimed, and
 * `measured()` is the first user's table the action and read workloads share. `start` checks
 * `halt` before it sends, so no start leaves after a signal.
 */
export function createTables({ sends, state, tablesByUser, halt = haltFor(state) }) {
  let measuredTable = null
  const tables = {
    halt,
    register(user, sessionId, session) {
      state.sessions.set(sessionId, user)
      return createTable(user, sessionId, session)
    },
    async start(user) {
      halt()
      const decks = tablesByUser[user]
      const response = await sends[user]({ method: 'POST', path: `${PLAYTESTS_PREFIX}/decks/${decks[0]}/sessions`, body: tableBody(decks) })
      if (response.status === 201 && typeof response.body?.sessionId === 'string') {
        // Recorded before any check, so cleanup ends it whatever happens next.
        state.sessions.set(response.body.sessionId, user)
      }
      if (response.status === 503 && response.body?.type === 'urn:grimoire:problem:playtest-capacity') {
        throw new Error('A start answered playtest-capacity: other sessions hold the global cap. Restart web and run again.')
      }
      if (response.status !== 201 || sessionProblems(response.body).length > 0) {
        throw new Error(`A start for fixture user ${String(user)} answered ${String(response.status)} ${JSON.stringify(response.body?.type ?? null)}.`)
      }
      return tables.register(user, response.body.sessionId, response.body)
    },
    async end(table) {
      if (table === measuredTable) {
        measuredTable = null
      }
      if (!state.sessions.has(table.sessionId)) {
        return
      }
      state.sessions.delete(table.sessionId)
      const response = await sends[table.user]({ method: 'DELETE', path: `${PLAYTESTS_PREFIX}/sessions/${table.sessionId}`, body: null })
      if (response.status !== 204 && response.status !== 404) {
        throw new Error(`Ending a session answered ${String(response.status)}.`)
      }
    },
    async measured() {
      measuredTable ??= await tables.start(0)
      return measuredTable
    },
    async endMeasured() {
      if (measuredTable !== null) {
        await tables.end(measuredTable)
      }
    },
  }
  return tables
}

/** Takes `count` memory samples, `gapMs` apart. */
async function sampleMemory(deps, count, gapMs, halt) {
  const samples = []
  for (let index = 0; index < count; index += 1) {
    if (index > 0) {
      await deps.sleep(gapMs)
    }
    halt()
    samples.push(deps.memory())
  }
  return samples
}

/**
 * The memory workload, run before any other: with no session of this run started yet, wait
 * `settleMs` and sample the baseline; start `sessions` sessions spread over the fixture users
 * at the per-user cap; drive each until its action log holds `steps` entries or
 * `maxCommandsPerSession` commands were sent; read each back; wait again and sample. Returns
 * the report's record.
 */
export async function measureMemory({ workload, plan, deps, state, tables }) {
  const halt = tables.halt
  if (state.sessions.size > 0) {
    throw new Error('The memory baseline must come before any session of this run; run the memory workload first.')
  }
  await deps.sleep(workload.settleMs)
  const baselineSamples = await sampleMemory(deps, workload.samples, workload.sampleGapMs, halt)

  const spread = sessionSpread(workload.sessions, plan.caps.perUser)
  if (spread.length > deps.sends.length) {
    throw new Error(`The memory workload needs ${String(spread.length)} fixture users; ${String(deps.sends.length)} are signed in.`)
  }
  const started = []
  for (const [user, count] of spread.entries()) {
    for (let index = 0; index < count; index += 1) {
      started.push(await tables.start(user))
    }
  }

  const sessions = []
  for (const table of started) {
    let commands = 0
    let ended = null
    let failure = null
    while (stepCount(table.session) < workload.steps && commands < workload.maxCommandsPerSession) {
      halt()
      const command = nextCommand(table.session)
      if (command.kind === 'ended') {
        ended = command.reason
        break
      }
      const response = await deps.sends[table.user](commandRequest(table.sessionId, table.session, command))
      commands += 1
      table.apply(response)
      if (response.status !== 200 && response.status !== 409) {
        failure = `HTTP ${String(response.status)} ${JSON.stringify(response.body?.type ?? null)}`
        break
      }
    }
    const read = await deps.sends[table.user]({ method: 'GET', path: `${PLAYTESTS_PREFIX}/sessions/${table.sessionId}`, body: null })
    const live = read.status === 200 && sessionProblems(read.body, table.sessionId).length === 0
    sessions.push({ user: table.user, steps: live ? stepCount(read.body) : stepCount(table.session), commands, live, ended, failure })
  }

  await deps.sleep(workload.settleMs)
  const afterSamples = await sampleMemory(deps, workload.samples, workload.sampleGapMs, halt)
  const verdict = memoryVerdict(workload, { baselineSamples, afterSamples, sessions })
  await endSessions(deps.sends, state)
  return {
    id: workload.id,
    kind: workload.kind,
    sessions: workload.sessions,
    steps: workload.steps,
    budgetMiB: workload.budgetMiB,
    users: spread.length,
    baseline: 'after the fixture was built, before this run started any session',
    baselineSamples,
    afterSamples,
    ...verdict,
    perSession: sessions,
  }
}

/** The ingests the state asks for, with the files in the import directory only while they run. */
function ingestMissing(deps, needs) {
  const ingested = []
  if (!needs.ingestRules && !needs.ingestBanlist) {
    return ingested
  }
  deps.copyImportFiles()
  try {
    for (const [mode, wanted] of [
      ['rules-ingest', needs.ingestRules],
      ['banlist-ingest', needs.ingestBanlist],
    ]) {
      if (!wanted) {
        continue
      }
      const status = deps.ingest(mode)
      if (status !== 0) {
        throw new Error(ingestOutcome(mode, status))
      }
      ingested.push(mode)
    }
  } finally {
    deps.removeImportFiles()
  }
  return ingested
}

/**
 * Checks the database, writes what is missing, builds the decks of `users` fresh fixture
 * users, and checks each table is ready. Fills `report.fixture` and returns each user's deck
 * identifiers, human deck first.
 */
export async function prepareFixture({ plan, users, deps, fixtures, label, state, report, halt = haltFor(state) }) {
  halt()
  const needs = fixtureNeeds(parseState(deps.sql({ script: stateQuery(fixtures.stateSql, fixtures.banlist), readOnly: true })))
  state.fixtureChecked = true
  if (needs.insertCommander) {
    const found = String(deps.sql({ script: commanderInsert(fixtures.commanderSql), readOnly: false })).trim().split('\n').pop()
    if (found !== '1') {
      throw new Error('The synthetic commander was not written.')
    }
  }
  halt()
  const ingested = ingestMissing(deps, needs)

  const tablesByUser = []
  let facts = null
  for (let user = 0; user < users; user += 1) {
    const send = deps.sends[user]
    const listed = await expect(send, { method: 'GET', path: DECKS_PREFIX, body: null }, 200, `GET ${DECKS_PREFIX}`)
    if (!Array.isArray(listed.body?.decks) || listed.body.decks.length !== 0) {
      throw new Error(`Fixture user ${String(user)} is not fresh: it already owns decks.`)
    }
    const ids = []
    for (const [index, name] of deckNames(label, user, plan.fixture.decksPerUser).entries()) {
      halt()
      const created = await expect(send, { method: 'POST', path: DECKS_PREFIX, body: JSON.stringify(deckCreateBody(name)) }, 201, `Creating deck ${name}`)
      const id = created.body?.deck?.id
      if (typeof id !== 'string') {
        throw new Error(`Creating deck ${name} answered no deck id.`)
      }
      state.decks.push({ user, role: index === 0 ? 'human' : `opponent ${String(index)}`, id })
      let workspace = null
      for (const request of deckRequests(id, needs.islandId, plan)) {
        workspace = (await expect(send, request, request.expectStatus, `${request.method} ${request.path.replace(id, '<deck>')}`)).body
      }
      const problems = deckProblems(workspace, needs.islandId, plan)
      if (problems.length > 0) {
        throw new Error(`Deck ${name} does not match the fixture: ${problems.join('; ')}.`)
      }
      ids.push(id)
    }
    halt()
    const readiness = await expect(send, { method: 'POST', path: `${PLAYTESTS_PREFIX}/decks/${ids[0]}/readiness`, body: tableBody(ids) }, 200, 'The fixture readiness check')
    const problems = readinessProblems(readiness.body)
    if (problems.length > 0) {
      throw new Error(`Fixture user ${String(user)}: ${problems.join('; ')}.`)
    }
    facts ??= readiness.body.facts ?? null
    tablesByUser.push(ids)
  }
  report.fixture = {
    users,
    decksPerUser: plan.fixture.decksPerUser,
    deck: { commander: 1, mainboardIslands: plan.fixture.mainboardIslands },
    commanderWritten: needs.insertCommander,
    ingested,
    readinessFacts: facts,
  }
  return tablesByUser
}

/** The workloads in run order: the memory workload first, then the latency workloads in plan order. */
export function runOrder(workloads) {
  return [...workloads.filter((workload) => workload.kind === 'memory'), ...workloads.filter((workload) => workload.kind !== 'memory')]
}

/**
 * Runs the whole measured part of a run and fills `report.fixture`, `report.workloads`, and
 * `report.cleanup` (the shared `state.cleanup`). `onRecord(record)` sees each workload record
 * as it is made. Whatever fails, a signal included, every session is ended and, unless
 * `keepFixture`, the decks and the synthetic commander are deleted; the failure is then
 * rethrown.
 */
export async function runPlaytestPerf({ plan, workloads, users, deps, fixtures, label, keepFixture = false, state = createState(), report, onRecord = () => {} }) {
  report.fixtureKept = keepFixture
  report.cleanup = state.cleanup
  const halt = haltFor(state)
  try {
    const tablesByUser = await prepareFixture({ plan, users, deps, fixtures, label, state, report, halt })
    const tables = createTables({ sends: deps.sends, state, tablesByUser, halt })
    const dataset = { decks: tablesByUser[0] }
    for (const workload of runOrder(workloads)) {
      let record
      if (workload.kind === 'memory') {
        record = await measureMemory({ workload, plan, deps, state, tables })
      } else {
        record = await measureWorkload({ workload, dataset, tables, plan, send: deps.sends[0], now: deps.now, halt })
      }
      report.workloads.push(record)
      onRecord(record)
    }
    await tables.endMeasured()
    return report
  } finally {
    await cleanupFixture({ sends: deps.sends, sql: deps.sql, state, keepFixture })
  }
}
