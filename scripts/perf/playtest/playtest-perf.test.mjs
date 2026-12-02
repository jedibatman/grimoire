// node:test coverage of the playtest resource client. Nothing here reaches Docker or a stack:
// the run executes against a fake app and a fake psql, and the CLI refusals in a child process
// whose PATH holds a docker stub that fails loudly.
import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { chmodSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { delimiter, dirname, join } from 'node:path'
import { describe, it } from 'node:test'

import { repositoryRoot } from '../../stack/stack.mjs'
import {
  COMMANDER_ID,
  COMMANDER_NAME,
  bannedNameKey,
  deckProblems,
  deckRequests,
  fixtureNeeds,
  importMountProblems,
  ingestArguments,
  ingestOutcome,
  parseState,
  readFixtureFile,
  readinessProblems,
  stateQuery,
} from './lib/fixture.mjs'
import { loadJson, parseOptions, planProblems, PLAYTEST_PERF_DIRECTORY, requestCount, requirePerfProject, sessionSpread, usersNeeded } from './lib/plan.mjs'
import { cleanupFailed, createState, runOrder, runPlaytestPerf, StopRequested } from './lib/run.mjs'
import {
  commandRequest,
  measureWorkload,
  memoryVerdict,
  MIB,
  nextCommand,
  overallPass,
  parseMemoryUsage,
  redactPath,
  sessionProblems,
} from './lib/workloads.mjs'

const PLAN = loadJson(join(PLAYTEST_PERF_DIRECTORY, 'workloads.json'))
const BANLIST = JSON.parse(readFixtureFile('banlist.json'))
const ISLAND = '00000000-0000-4000-8000-00000000a001'
const uuid = (n) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`

function parse(argv, env = {}) {
  return parseOptions(argv, env, { cwd: repositoryRoot })
}

/** A small plan with the checked-in budgets, so a run against the fake app stays quick. */
function smallPlan(overrides = {}) {
  const workloads = PLAN.workloads.map((workload) =>
    workload.kind === 'memory' ? { ...workload, sessions: 4, steps: 12, settleMs: 0, sampleGapMs: 0, maxCommandsPerSession: 20 } : workload,
  )
  return { ...PLAN, warmups: 1, repetitions: 2, requestsPerRepetition: 3, workloads, ...overrides }
}

function sessionModel(sessionId, step, { stopReason = 'human_choice', logLength = 0 } = {}) {
  return {
    sessionId,
    status: 'waiting',
    stateHash: `hash-${String(step)}`,
    stopReason,
    legalActions: stopReason === 'human_choice' ? [{ id: 'pass_priority', type: 'pass_priority', inputs: [] }] : [],
    actionLog: Array.from({ length: logLength }, (_, index) => ({ index })),
  }
}

/**
 * A fake app: deck creation, readiness, sessions with a three-entry action log per command
 * and a budget stop every third command, and the deletes. `sends[user]` speaks for one user.
 */
function fakeApp({ users, ready = true, budgetMs = 0, clock, aiSteps = () => 2 }) {
  const decks = new Map()
  const sessions = new Map()
  const calls = []
  let nextId = 1
  const workspace = (deck) => ({ deck: { id: deck.id }, commanders: deck.commanders, entries: deck.entries })
  const send = (user) => async ({ method, path, body }) => {
    calls.push({ user, method, path })
    clock.advance(budgetMs)
    const json = body === null || body === undefined ? null : JSON.parse(body)
    let match
    if (method === 'GET' && path === '/app-api/decks') {
      return { status: 200, body: { decks: [...decks.values()].filter((deck) => deck.user === user) } }
    }
    if (method === 'POST' && path === '/app-api/decks') {
      const deck = { id: uuid(nextId++), user, commanders: [], entries: [] }
      decks.set(deck.id, deck)
      return { status: 201, body: workspace(deck) }
    }
    if ((match = /^\/app-api\/decks\/([^/]+)\/commanders$/u.exec(path))) {
      const deck = decks.get(match[1])
      deck.commanders = [{ oracleCardId: json.oracleCardId }]
      return { status: 200, body: workspace(deck) }
    }
    if ((match = /^\/app-api\/decks\/([^/]+)\/entries$/u.exec(path))) {
      const deck = decks.get(match[1])
      deck.entries = [{ section: json.section, oracleCardId: json.oracleCardId, quantity: json.quantity }]
      return { status: 200, body: workspace(deck) }
    }
    if (method === 'DELETE' && (match = /^\/app-api\/decks\/([^/]+)$/u.exec(path))) {
      return { status: decks.delete(match[1]) ? 204 : 404, body: null }
    }
    if ((match = /^\/app-api\/playtests\/decks\/([^/]+)\/readiness$/u.exec(path))) {
      assert.equal(json.opponentDeckIds.length, 3)
      return { status: 200, body: { ready, blockers: ready ? [] : [{ code: 'ruleset_missing' }], decks: [], facts: { rulesetStatus: 'completed' } } }
    }
    if ((match = /^\/app-api\/playtests\/decks\/([^/]+)\/sessions$/u.exec(path))) {
      const id = `handle-${String(nextId++)}`
      const live = { user, step: 0, commands: 0, log: 0 }
      sessions.set(id, live)
      return { status: 201, body: sessionModel(id, 0) }
    }
    if ((match = /^\/app-api\/playtests\/sessions\/([^/]+)(\/actions|\/advance)?$/u.exec(path))) {
      const live = sessions.get(match[1])
      if (live === undefined || live.user !== user) {
        return { status: 404, body: { type: 'urn:grimoire:problem:playtest-session-not-found' } }
      }
      if (method === 'DELETE') {
        sessions.delete(match[1])
        return { status: 204, body: null }
      }
      if (method === 'GET') {
        return { status: 200, body: sessionModel(match[1], live.step, { logLength: live.log, stopReason: live.stopReason }) }
      }
      if (json.expectedStateHash !== `hash-${String(live.step)}`) {
        return { status: 409, body: { current: sessionModel(match[1], live.step, { logLength: live.log, stopReason: live.stopReason }) } }
      }
      live.step += 1
      live.commands += 1
      live.log += 3
      live.stopReason = live.commands % 3 === 0 ? 'budget_exhausted' : 'human_choice'
      return { status: 200, body: { session: sessionModel(match[1], live.step, { logLength: live.log, stopReason: live.stopReason }), stopReason: live.stopReason, aiSteps: aiSteps(live.commands), replayed: false } }
    }
    return { status: 599, body: { unexpected: `${method} ${path}` } }
  }
  return { decks, sessions, calls, sends: Array.from({ length: users }, (_, user) => send(user)) }
}

/** A fake psql that answers only the read-only state query: the run writes no SQL. */
function fakeSql(state = {}) {
  const scripts = []
  const sql = ({ script, readOnly }) => {
    scripts.push({ script, readOnly })
    assert.equal(readOnly, true)
    assert.match(script, /completedRulesets/u)
    return `${JSON.stringify({ islands: [ISLAND], commanders: [COMMANDER_ID], bannedNameMatches: 1, completedRulesets: 0, completedBanlists: 0, ...state })}\n`
  }
  return { sql, scripts }
}

function fakeClock() {
  let time = 0
  return { now: () => time, advance: (ms) => (time += ms) }
}

describe('arguments and the project refusal', () => {
  it('accepts only grimoire-validate, from --project and from the environment', () => {
    assert.equal(requirePerfProject('grimoire-validate', {}), 'grimoire-validate')
    assert.throws(() => requirePerfProject('grimoire-app', {}), /Refusing Compose project "grimoire-app" from --project/u)
    assert.throws(() => requirePerfProject('grimoire', {}), /runs only against grimoire-validate/u)
    assert.throws(() => requirePerfProject('grimoire-validate', { COMPOSE_PROJECT_NAME: 'grimoire-app' }), /from COMPOSE_PROJECT_NAME/u)
    assert.throws(() => requirePerfProject('grimoire-validate', { GRIMOIRE_PROJECT: 'grimoire-app' }), /from GRIMOIRE_PROJECT/u)
  })

  it('parses the defaults and the users each selection needs', () => {
    const options = parse(['--out', '.tmp/perf/playtest/perf.json'])
    assert.equal(options.project, 'grimoire-validate')
    assert.equal(options.baseUrl, 'http://localhost:4110')
    assert.equal(options.out, join(repositoryRoot, '.tmp', 'perf', 'playtest', 'perf.json'))
    assert.deepEqual(
      options.workloads.map((workload) => workload.id),
      ['memory', 'readiness', 'start', 'action', 'read'],
    )
    assert.equal(options.users, 6)
    assert.equal(options.allowUnlimited, false)
    assert.equal(options.keepFixture, false)
    assert.equal(parse(['--out', '.tmp/x.json', '--only', 'read,action']).users, 1)
    assert.deepEqual(parse(['--out', '.tmp/x.json', '--only', 'read,action']).workloads.map((workload) => workload.id), ['action', 'read'])
    assert.equal(parse(['--out', '.tmp/x.json', '--only', 'memory', '--keep-fixture']).keepFixture, true)
  })

  it('refuses other projects, origins, outputs, workloads, and options', () => {
    assert.throws(() => parse([]), /usage/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--project', 'grimoire-app']), /Refusing Compose project/u)
    assert.throws(() => parse(['--out', '.tmp/x.json'], { COMPOSE_PROJECT_NAME: 'grimoire-app' }), /Refusing Compose project/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--base-url', 'http://localhost:4100']), /grimoire-validate web origin/u)
    assert.throws(() => parse(['--out', 'perf.json']), /outside .*\.tmp/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--only', 'nope']), /unknown workloads: nope/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--concurrency', '5']), /Unknown option/u)
  })

  it('exits 64 before reaching Docker when the project, origin, or output is refused', () => {
    const script = join(PLAYTEST_PERF_DIRECTORY, 'perf.mjs')
    const stubDirectory = mkdtempSync(join(tmpdir(), 'playtest-perf-docker-'))
    const stub = join(stubDirectory, 'docker')
    writeFileSync(stub, '#!/bin/sh\necho "STUB DOCKER CALLED: $*" >&2\nexit 97\n')
    chmodSync(stub, 0o755)
    const env = { PATH: [stubDirectory, dirname(process.execPath)].join(delimiter) }
    try {
      for (const [args, extra, pattern] of [
        [['--out', '.tmp/x.json', '--project', 'grimoire-app'], {}, /Refusing Compose project "grimoire-app"/u],
        [['--out', '.tmp/x.json'], { GRIMOIRE_PROJECT: 'grimoire' }, /runs only against grimoire-validate/u],
        [['--out', '.tmp/x.json', '--base-url', 'http://localhost:4100'], {}, /grimoire-validate web origin/u],
        [['--out', 'x.json'], {}, /outside .*\.tmp/u],
        [[], {}, /usage: perf\.mjs/u],
      ]) {
        const result = spawnSync(process.execPath, [script, ...args], { cwd: repositoryRoot, env: { ...env, ...extra }, encoding: 'utf8' })
        assert.doesNotMatch(result.stderr, /STUB DOCKER CALLED/u)
        assert.equal(result.status, 64, result.stderr)
        assert.match(result.stderr, pattern)
      }
    } finally {
      rmSync(stubDirectory, { recursive: true, force: true })
    }
  })
})

describe('the checked-in plan', () => {
  it('is the Decision 17 shape, caps, and budgets', () => {
    assert.deepEqual(planProblems(PLAN), [])
    assert.equal(requestCount(PLAN), 65)
    assert.deepEqual(PLAN.concurrency, [1])
    assert.deepEqual(PLAN.caps, { perUser: 3, global: 16 })
    assert.deepEqual(
      PLAN.workloads.filter((workload) => workload.kind !== 'memory').map(({ id, kind, expectStatus, budgetMs }) => [id, kind, expectStatus, budgetMs]),
      [
        ['readiness', 'readiness', 200, 1500],
        ['start', 'start', 201, 2000],
        ['action', 'action', 200, 400],
        ['read', 'read', 200, 50],
      ],
    )
    const memory = PLAN.workloads.find((workload) => workload.kind === 'memory')
    assert.deepEqual([memory.sessions, memory.steps, memory.budgetMiB], [16, 500, 512])
    assert.deepEqual(sessionSpread(memory.sessions, PLAN.caps.perUser), [3, 3, 3, 3, 3, 1])
    assert.equal(usersNeeded(PLAN, PLAN.workloads), 6)
    assert.equal(usersNeeded(PLAN, PLAN.workloads.filter((workload) => workload.kind !== 'memory')), 1)
  })

  it('reports plan problems', () => {
    const problems = planProblems({
      ...PLAN,
      concurrency: [1, 5],
      caps: { perUser: 0, global: 16 },
      fixture: { decksPerUser: 3, mainboardIslands: 0 },
      workloads: [
        { id: 'a', kind: 'nope' },
        { id: 'a', kind: 'read', budgetMs: 0 },
        { id: 'm', kind: 'memory', sessions: 17, steps: 500, budgetMiB: 512, samples: 3, sampleGapMs: -1, settleMs: 0, maxCommandsPerSession: 10 },
      ],
    })
    for (const expected of [
      /^concurrency must be \[1\]/u,
      /^caps\.perUser must be a positive integer$/u,
      /^fixture\.decksPerUser must be 4/u,
      /^fixture\.mainboardIslands must be a positive integer$/u,
      /unknown kind nope/u,
      /is repeated/u,
      /positive integer budgetMs/u,
      /integer expectStatus/u,
      /over the global cap of 16/u,
      /non-negative integer sampleGapMs/u,
      /cannot reach 500 steps in 10 commands/u,
    ]) {
      assert.ok(problems.some((problem) => expected.test(problem)), `${String(expected)} in ${JSON.stringify(problems)}`)
    }
    assert.ok(planProblems({ ...PLAN, workloads: [] }).includes('the plan has no workloads'))
  })
})

describe('the stand-in human and its requests', () => {
  it('continues after a budget stop and otherwise prefers keep, draw, land, then pass', () => {
    const action = (id, type, inputs = []) => ({ id, type, inputs })
    assert.deepEqual(nextCommand({ stopReason: 'budget_exhausted', legalActions: [] }), { kind: 'advance' })
    assert.deepEqual(
      nextCommand({ stopReason: 'human_choice', legalActions: [action('pass_priority', 'pass_priority'), action('play_land:o1', 'play_land')] }),
      { kind: 'action', actionId: 'play_land:o1', type: 'play_land' },
    )
    assert.deepEqual(
      nextCommand({ stopReason: 'human_choice', legalActions: [action('mulligan', 'mulligan'), action('keep_hand', 'keep_hand')] }),
      { kind: 'action', actionId: 'keep_hand', type: 'keep_hand' },
    )
    // An action whose input is required is never sent; an optional one is.
    assert.deepEqual(
      nextCommand({
        stopReason: 'human_choice',
        legalActions: [action('pass_priority', 'pass_priority', [{ key: 'x', required: true }]), action('cast:o2', 'cast_spell', [{ key: 'y', required: false }])],
      }),
      { kind: 'action', actionId: 'cast:o2', type: 'cast_spell' },
    )
    assert.deepEqual(nextCommand({ stopReason: 'game_over', legalActions: [] }), { kind: 'ended', reason: 'game_over' })
    assert.deepEqual(nextCommand({ status: 'finished', stopReason: 'game_over', legalActions: [action('pass_priority', 'pass_priority')] }), { kind: 'ended', reason: 'game_over' })
  })

  it('sends the hash it chose from, with a fresh command id, and no choices', () => {
    const session = sessionModel('h1', 4)
    const advance = commandRequest('h1', session, { kind: 'advance' }, uuid(7))
    assert.deepEqual([advance.method, advance.path, JSON.parse(advance.body)], ['POST', '/app-api/playtests/sessions/h1/advance', { commandId: uuid(7), expectedStateHash: 'hash-4' }])
    const act = commandRequest('h1', session, { kind: 'action', actionId: 'pass_priority' }, uuid(8))
    assert.deepEqual(JSON.parse(act.body), { commandId: uuid(8), expectedStateHash: 'hash-4', actionId: 'pass_priority' })
    assert.notEqual(JSON.parse(commandRequest('h1', session, { kind: 'advance' }).body).commandId, JSON.parse(commandRequest('h1', session, { kind: 'advance' }).body).commandId)
    assert.throws(() => commandRequest('h1', session, { kind: 'ended' }), /No request/u)
  })

  it('keeps session handles and deck identifiers out of error samples', () => {
    assert.equal(redactPath(`/app-api/playtests/sessions/AbC-123_x/actions`), '/app-api/playtests/sessions/<session>/actions')
    assert.equal(redactPath(`/app-api/playtests/decks/${uuid(3)}/sessions`), '/app-api/playtests/decks/<id>/sessions')
  })

  it('checks session read models', () => {
    assert.deepEqual(sessionProblems(sessionModel('h1', 0), 'h1'), [])
    assert.deepEqual(sessionProblems(sessionModel('h2', 0), 'h1'), ['another session answered'])
    assert.deepEqual(sessionProblems({}), ['no sessionId', 'no stateHash', 'no actionLog'])
  })
})

describe('percentiles, budgets, and memory', () => {
  const read = PLAN.workloads.find((workload) => workload.id === 'read')
  const plan = smallPlan()
  const tablesFor = (app) => ({
    measured: async () => ({ user: 0, sessionId: 'handle-1', session: sessionModel('handle-1', 0), apply() {} }),
    end: async () => {},
    register: () => null,
    app,
  })

  it('passes a workload whose every repetition p95 is within budget', async () => {
    const clock = fakeClock()
    const app = fakeApp({ users: 1, budgetMs: 50, clock })
    app.sessions.set('handle-1', { user: 0, step: 0, commands: 0, log: 0 })
    const record = await measureWorkload({ workload: read, dataset: { decks: [] }, tables: tablesFor(app), plan, send: app.sends[0], now: clock.now })
    assert.deepEqual(record.c1P95s, [50, 50])
    assert.equal(record.errors, 0)
    assert.equal(record.pass, true)
    assert.equal(app.calls.length, plan.warmups + plan.repetitions * plan.requestsPerRepetition)
  })

  it('misses a workload one millisecond over budget, or with an error', async () => {
    const clock = fakeClock()
    const app = fakeApp({ users: 1, budgetMs: 51, clock })
    app.sessions.set('handle-1', { user: 0, step: 0, commands: 0, log: 0 })
    const slow = await measureWorkload({ workload: read, dataset: { decks: [] }, tables: tablesFor(app), plan, send: app.sends[0], now: clock.now })
    assert.equal(slow.c1WorstP95, 51)
    assert.equal(slow.pass, false)
    const missing = fakeApp({ users: 1, budgetMs: 1, clock })
    const gone = await measureWorkload({ workload: read, dataset: { decks: [] }, tables: tablesFor(missing), plan, send: missing.sends[0], now: clock.now })
    assert.equal(gone.errors, plan.repetitions * plan.requestsPerRepetition)
    assert.equal(gone.concurrency[1].repetitions[0].errorSamples[0].path, '/app-api/playtests/sessions/<session>')
    assert.equal(gone.pass, false)
  })

  it('reads docker stats memory usage', () => {
    assert.equal(parseMemoryUsage('412.5MiB / 2GiB'), Math.round(412.5 * MIB))
    assert.equal(parseMemoryUsage('1.5GiB / 2GiB'), 1.5 * 1024 * MIB)
    assert.equal(parseMemoryUsage('900KiB / 2GiB'), 900 * 1024)
    assert.equal(parseMemoryUsage('12B / 2GiB'), 12)
    assert.equal(parseMemoryUsage('2.5MB / 2GB'), 2_500_000)
    assert.throws(() => parseMemoryUsage('-- / --'), /Cannot read memory usage/u)
  })

  it('judges memory growth by medians, and only when every session reached its steps', () => {
    const workload = { sessions: 2, steps: 500, budgetMiB: 512, samples: 3 }
    const live = [
      { live: true, steps: 503 },
      { live: true, steps: 510 },
    ]
    const at = (mib) => mib * MIB
    const pass = memoryVerdict(workload, { baselineSamples: [at(300), at(900), at(310)], afterSamples: [at(822), at(800), at(10)], sessions: live })
    assert.deepEqual([pass.baselineBytes, pass.afterBytes, pass.addedMiB, pass.complete, pass.pass], [at(310), at(800), 490, true, true])
    assert.equal(memoryVerdict(workload, { baselineSamples: [at(300), at(300), at(300)], afterSamples: [at(812), at(812), at(812)], sessions: live }).pass, true)
    assert.equal(memoryVerdict(workload, { baselineSamples: [at(300), at(300), at(300)], afterSamples: [at(813), at(813), at(813)], sessions: live }).pass, false)
    const short = memoryVerdict(workload, { baselineSamples: [at(300), at(300), at(300)], afterSamples: [at(310), at(310), at(310)], sessions: [live[0], { live: true, steps: 499 }] })
    assert.deepEqual([short.sessionsReached, short.complete, short.pass], [1, false, false])
    assert.equal(memoryVerdict(workload, { baselineSamples: [at(1)], afterSamples: [at(1), at(1), at(1)], sessions: live }).pass, false)
    assert.equal(memoryVerdict(workload, { baselineSamples: [at(1), at(1), at(1)], afterSamples: [at(1), at(1), at(1)], sessions: [live[0], { live: false, steps: 600 }] }).pass, false)
  })

  it('passes overall only on limited containers with every workload passing', () => {
    assert.equal(overallPass({ limited: true, workloads: [{ pass: true }, { pass: true }] }), true)
    assert.equal(overallPass({ limited: false, workloads: [{ pass: true }] }), false)
    assert.equal(overallPass({ limited: true, workloads: [{ pass: true }, { pass: false }] }), false)
    assert.equal(overallPass({ limited: true, workloads: [] }), false)
  })
})

describe('the fixture', () => {
  it('fills the state query with the seed commander and the banned name', () => {
    const query = stateQuery(readFixtureFile('fixture.sql'), BANLIST)
    assert.doesNotMatch(query, /:commander_id|:commander_name|:banned_name_key/u)
    assert.match(query, new RegExp(`c\\.id = '${COMMANDER_ID}'::uuid AND c\\.name = 'Caelorna, Coral Tyrant'`, 'u'))
    assert.match(query, /lower\(c\.name\) = 'black lotus'/u)
    assert.doesNotMatch(query, /\b(INSERT|UPDATE|DELETE)\b/u)
    assert.equal(COMMANDER_ID, '4bbc5df9-60d7-46c1-8856-91c9c74abf18')
    assert.equal(COMMANDER_NAME, 'Caelorna, Coral Tyrant')
    assert.equal(bannedNameKey(BANLIST), 'black lotus')
    assert.throws(() => bannedNameKey({ entries: [] }), /exactly one entry/u)
  })

  it('uses a commander the committed compiled support manifest covers', () => {
    const rows = readFileSync(join(repositoryRoot, 'src/catalog-seed/mtg/rules_support_manifest.jsonl'), 'utf8')
      .split('\n')
      .filter((line) => line.includes(COMMANDER_ID))
      .map((line) => JSON.parse(line))
      .filter((row) => row.oracleId === COMMANDER_ID)
    assert.ok(rows.length > 0)
    assert.ok(rows.every((row) => row.name === COMMANDER_NAME && row.tier === 'covered'))
  })

  it('decides what to ingest from the database state', () => {
    const base = { islands: [ISLAND], commanders: [COMMANDER_ID], bannedNameMatches: 1, completedRulesets: 0, completedBanlists: 0 }
    assert.deepEqual(fixtureNeeds(base), { islandId: ISLAND, ingestRules: true, ingestBanlist: true })
    assert.deepEqual(fixtureNeeds({ ...base, completedRulesets: 2, completedBanlists: 1, bannedNameMatches: 0 }), {
      islandId: ISLAND,
      ingestRules: false,
      ingestBanlist: false,
    })
    assert.throws(() => fixtureNeeds({ ...base, islands: [] }), /0 Oracle cards named Island/u)
    assert.throws(() => fixtureNeeds({ ...base, bannedNameMatches: 2 }), /unresolved entry/u)
    assert.deepEqual(parseState('{"islands":[]}\n'), { islands: [] })
    assert.throws(() => parseState('a\nb\n'), /printed 2 lines/u)
  })

  it('refuses unless the catalog holds exactly one row of the seed commander', () => {
    const base = { islands: [ISLAND], commanders: [COMMANDER_ID], bannedNameMatches: 1, completedRulesets: 1, completedBanlists: 1 }
    assert.deepEqual(fixtureNeeds(base), { islandId: ISLAND, ingestRules: false, ingestBanlist: false })
    const { commanders, ...missing } = base
    assert.equal(commanders.length, 1)
    for (const state of [missing, { ...base, commanders: [] }, { ...base, commanders: [COMMANDER_ID, uuid(9)] }]) {
      assert.throws(
        () => fixtureNeeds(state),
        (error) =>
          error.message.includes(COMMANDER_ID) && error.message.includes('Caelorna, Coral Tyrant') && /bootstrap the committed seed first/u.test(error.message),
      )
    }
    assert.throws(() => fixtureNeeds({ ...base, commanders: [] }), /holds 0 Oracle cards/u)
    assert.throws(() => fixtureNeeds({ ...base, commanders: [COMMANDER_ID, uuid(9)] }), /holds 2 Oracle cards/u)
  })

  it('runs the real ingest modes on files under the import mount, read-only from this checkout', () => {
    assert.deepEqual(ingestArguments('rules-ingest'), [
      'rules-ingest',
      '--file',
      'playtest-perf/rules.txt',
      '--rules-version',
      'playtest-perf-1',
      '--effective-date',
      '2026-01-01',
    ])
    assert.deepEqual(ingestArguments('banlist-ingest'), ['banlist-ingest', '--file', 'playtest-perf/banlist.json'])
    assert.equal(ingestOutcome('rules-ingest', 0), null)
    assert.match(ingestOutcome('banlist-ingest', 2), /exited 2 \(bad input or a duplicate\)/u)
    const mount = { Destination: '/imports', Source: '/repo/.tmp/catalog-imports', RW: false }
    assert.deepEqual(importMountProblems([mount], '/repo/.tmp/catalog-imports'), [])
    assert.match(importMountProblems([{ ...mount, Source: '/other/.tmp/catalog-imports' }], '/repo/.tmp/catalog-imports')[0], /start grimoire-validate from this checkout/u)
    assert.deepEqual(importMountProblems([{ ...mount, Source: '/link' }], '/repo/.tmp/catalog-imports', { realpath: () => '/repo/.tmp/catalog-imports' }), [])
    assert.match(importMountProblems([{ ...mount, RW: true }], '/repo/.tmp/catalog-imports')[0], /not read-only/u)
    assert.match(importMountProblems([], '/repo')[0], /0 mounts/u)
  })

  it('builds each deck from Oracle identifiers and checks it and its table', () => {
    const [designate, put] = deckRequests(uuid(1), ISLAND, PLAN)
    assert.deepEqual(JSON.parse(designate.body), { oracleCardId: COMMANDER_ID, catalogPrintId: null, role: 'commander' })
    assert.deepEqual(JSON.parse(put.body), { section: 'mainboard', oracleCardId: ISLAND, catalogPrintId: null, quantity: 99 })
    const good = { commanders: [{ oracleCardId: COMMANDER_ID }], entries: [{ section: 'mainboard', oracleCardId: ISLAND, quantity: 99 }] }
    assert.deepEqual(deckProblems(good, ISLAND, PLAN), [])
    assert.equal(deckProblems({ ...good, entries: [{ ...good.entries[0], quantity: 98 }] }, ISLAND, PLAN).length, 1)
    assert.equal(deckProblems({ ...good, commanders: [] }, ISLAND, PLAN).length, 1)
    assert.deepEqual(readinessProblems({ ready: true }), [])
    assert.deepEqual(readinessProblems({ ready: false, blockers: [{ code: 'ruleset_missing' }], decks: [{ blockers: [{ code: 'unsupported_card_capabilities' }] }] }), [
      'the table is not ready: ruleset_missing, unsupported_card_capabilities',
    ])
  })
})

describe('the run lifecycle', () => {
  function deps(app, clock, { sql = fakeSql().sql } = {}) {
    const ingests = []
    let copies = 0
    let removals = 0
    let memoryCalls = 0
    return {
      ingests,
      copies: () => copies,
      removals: () => removals,
      value: {
        sends: app.sends,
        sql,
        copyImportFiles: () => (copies += 1),
        removeImportFiles: () => (removals += 1),
        ingest: (mode) => (ingests.push(mode), 0),
        // Baseline samples at 300 MiB, then 400 MiB once the sessions are live.
        memory: () => (memoryCalls++ < 3 ? 300 : 400) * MIB,
        sleep: async () => {},
        now: clock.now,
      },
    }
  }

  it('ingests, measures every workload, and deletes every deck it made', async () => {
    const clock = fakeClock()
    const plan = smallPlan()
    const users = usersNeeded(plan, plan.workloads)
    assert.equal(users, 2)
    const app = fakeApp({ users, budgetMs: 1, clock })
    const { sql, scripts } = fakeSql()
    const harness = deps(app, clock, { sql })
    const state = createState()
    const report = { limited: true, workloads: [] }
    const fixtures = { stateSql: readFixtureFile('fixture.sql'), banlist: BANLIST }
    await runPlaytestPerf({ plan, workloads: plan.workloads, users, deps: harness.value, fixtures, label: 'Perf', state, report })

    assert.deepEqual(harness.ingests, ['rules-ingest', 'banlist-ingest'])
    assert.equal(harness.copies(), 1)
    assert.equal(harness.removals(), 1)
    assert.deepEqual(report.fixture.ingested, ['rules-ingest', 'banlist-ingest'])
    assert.deepEqual(Object.keys(report.fixture).sort(), ['deck', 'decksPerUser', 'ingested', 'readinessFacts', 'users'])
    assert.deepEqual(
      report.workloads.map((workload) => [workload.id, workload.pass]),
      [
        ['memory', true],
        ['readiness', true],
        ['start', true],
        ['action', true],
        ['read', true],
      ],
    )
    const action = report.workloads.find((workload) => workload.id === 'action')
    assert.equal(action.commands.actions + action.commands.advances, plan.warmups + plan.repetitions * plan.requestsPerRepetition)
    assert.ok(action.concurrency[1].repetitions.every((rep) => rep.withoutAi === 0))
    assert.ok(action.commands.advances > 0)
    const memory = report.workloads.find((workload) => workload.id === 'memory')
    assert.deepEqual([memory.users, memory.sessionsReached, memory.addedMiB], [2, 4, 100])
    assert.ok(memory.perSession.every((session) => session.steps >= 12 && session.live))
    assert.equal(overallPass(report), true)

    // Every session ended and every deck deleted; the only SQL was the read-only state query.
    assert.equal(app.sessions.size, 0)
    assert.equal(app.decks.size, 0)
    assert.equal(state.cleanup.decks.length, users * 4)
    assert.deepEqual(Object.keys(state.cleanup).sort(), ['decks', 'sessions'])
    assert.equal(cleanupFailed(state), false)
    assert.deepEqual(scripts.map((script) => script.readOnly), [true])
  })

  it('stops at a table that is not ready and still deletes what it made', async () => {
    const clock = fakeClock()
    const plan = smallPlan()
    const app = fakeApp({ users: 1, ready: false, clock })
    const harness = deps(app, clock, { sql: fakeSql({ completedRulesets: 1, completedBanlists: 1 }).sql })
    const state = createState()
    const report = { limited: true, workloads: [] }
    const fixtures = { stateSql: readFixtureFile('fixture.sql'), banlist: BANLIST }
    await assert.rejects(
      runPlaytestPerf({ plan, workloads: plan.workloads.filter((workload) => workload.kind !== 'memory'), users: 1, deps: harness.value, fixtures, label: 'Perf', state, report }),
      /the table is not ready: ruleset_missing/u,
    )
    assert.deepEqual(harness.ingests, [])
    assert.equal(app.decks.size, 0)
    assert.equal(state.cleanup.decks.length, 4)
    assert.ok(state.cleanup.decks.every((result) => result.deleted))
  })

  it('keeps the decks with --keep-fixture, but always ends the sessions', async () => {
    const clock = fakeClock()
    const plan = smallPlan()
    const app = fakeApp({ users: 1, clock })
    const harness = deps(app, clock)
    const state = createState()
    const report = { limited: true, workloads: [] }
    const fixtures = { stateSql: readFixtureFile('fixture.sql'), banlist: BANLIST }
    const workloads = plan.workloads.filter((workload) => workload.id === 'action' || workload.id === 'read')
    await runPlaytestPerf({ plan, workloads, users: 1, deps: harness.value, fixtures, label: 'Perf', keepFixture: true, state, report })
    assert.equal(app.sessions.size, 0)
    assert.equal(app.decks.size, 4)
    assert.deepEqual(state.cleanup.decks, [])
    assert.equal(report.fixtureKept, true)
  })
})

describe('review follow-ups', () => {
  const fixtures = () => ({ stateSql: readFixtureFile('fixture.sql'), banlist: BANLIST })
  const quietDeps = (app, clock, sql, memory = () => 300 * MIB) => ({
    sends: app.sends,
    sql,
    copyImportFiles: () => {},
    removeImportFiles: () => {},
    ingest: () => 0,
    memory,
    sleep: async () => {},
    now: clock.now,
  })

  it('times only commands with AI work as action samples', async () => {
    const clock = fakeClock()
    const plan = smallPlan()
    // Every other command answers without AI work.
    const app = fakeApp({ users: 1, budgetMs: 5, clock, aiSteps: (commands) => (commands % 2 === 0 ? 0 : 4) })
    const report = { limited: true, workloads: [] }
    const workloads = plan.workloads.filter((workload) => workload.id === 'action')
    await runPlaytestPerf({ plan, workloads, users: 1, deps: quietDeps(app, clock, fakeSql({ completedRulesets: 1, completedBanlists: 1 }).sql), fixtures: fixtures(), label: 'Perf', state: createState(), report })
    const [action] = report.workloads
    assert.match(action.sampleRule, /aiSteps > 0/u)
    assert.ok(action.concurrency[1].repetitions.every((rep) => rep.count === plan.requestsPerRepetition && rep.withoutAi > 0))
    assert.equal(action.pass, true)
  })

  it('misses the action budget when no command makes the AI work', async () => {
    const clock = fakeClock()
    const plan = smallPlan()
    const app = fakeApp({ users: 1, budgetMs: 5, clock, aiSteps: () => 0 })
    const report = { limited: true, workloads: [] }
    const workloads = plan.workloads.filter((workload) => workload.id === 'action')
    await runPlaytestPerf({ plan, workloads, users: 1, deps: quietDeps(app, clock, fakeSql({ completedRulesets: 1, completedBanlists: 1 }).sql), fixtures: fixtures(), label: 'Perf', state: createState(), report })
    const [action] = report.workloads
    assert.ok(action.concurrency[1].repetitions.every((rep) => rep.count === 0 && rep.withoutAi === plan.requestsPerRepetition * 20))
    assert.equal(action.pass, false)
  })

  it('runs the memory workload before any latency workload', () => {
    assert.deepEqual(
      runOrder([{ id: 'read', kind: 'read' }, { id: 'memory', kind: 'memory' }, { id: 'start', kind: 'start' }]).map((workload) => workload.id),
      ['memory', 'read', 'start'],
    )
  })

  it('stops at the next checkpoint after a signal, starts nothing more, and still cleans up', async () => {
    const clock = fakeClock()
    const plan = smallPlan()
    const app = fakeApp({ users: 2, clock })
    const state = createState()
    // The signal lands while the memory baseline is sampled, before any session exists.
    const memory = () => {
      state.stopping = 'SIGINT'
      return 300 * MIB
    }
    const report = { limited: true, workloads: [] }
    await assert.rejects(
      runPlaytestPerf({ plan, workloads: plan.workloads, users: 2, deps: quietDeps(app, clock, fakeSql().sql, memory), fixtures: fixtures(), label: 'Perf', state, report }),
      StopRequested,
    )
    assert.equal(app.calls.filter((call) => call.method === 'POST' && call.path.endsWith('/sessions')).length, 0)
    assert.equal(app.sessions.size, 0)
    assert.equal(app.decks.size, 0)
    assert.equal(cleanupFailed(state), false)

    // A signal during deck creation stops before the next create.
    const second = createState()
    const app2 = fakeApp({ users: 1, clock })
    const sends = app2.sends.map((send) => async (request) => {
      const response = await send(request)
      if (request.method === 'POST' && request.path === '/app-api/decks') {
        second.stopping = 'SIGTERM'
      }
      return response
    })
    await assert.rejects(
      runPlaytestPerf({ plan, workloads: plan.workloads.slice(1), users: 1, deps: { ...quietDeps(app2, clock, fakeSql().sql), sends }, fixtures: fixtures(), label: 'Perf', state: second, report: { limited: true, workloads: [] } }),
      StopRequested,
    )
    assert.equal(app2.calls.filter((call) => call.method === 'POST' && call.path === '/app-api/decks').length, 1)
    assert.equal(app2.decks.size, 0)
  })

  it('fails cleanup only on a session end or deck delete that did not finish', () => {
    const state = createState()
    assert.equal(cleanupFailed(state), false)
    state.cleanup.decks.push({ user: 0, role: 'human', status: 204, deleted: true })
    assert.equal(cleanupFailed(state), false)
    state.cleanup.sessions.push({ user: 0, status: null, ended: false })
    assert.equal(cleanupFailed(state), true)
    state.cleanup.sessions.length = 0
    state.cleanup.decks.push({ user: 0, role: 'opponent 1', status: 500, deleted: false })
    assert.equal(cleanupFailed(state), true)
  })
})
