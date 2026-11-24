// Pure-logic tests for the operations evidence harness. Every process call goes through a
// mocked exec or a fake context: nothing here starts Docker, Compose, pnpm, psql, or dotnet.
import assert from 'node:assert/strict'
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { afterEach, describe, test } from 'node:test'
import { gunzipSync } from 'node:zlib'

import {
  checkAppContainer,
  containerFacts,
  createContainers,
  parseMemoryEvents,
  parseSize,
  parseStatsLine,
  serviceListArgs,
  updateArgs,
} from './lib/containers.mjs'
import {
  CATALOG_LOCK,
  createDb,
  parsePsqlJson,
  psqlArgs,
  queries,
  sqlInstant,
  sqlInteger,
  sqlToken,
} from './lib/db.mjs'
import { assertion, checkName, createEvidence, defaultRunId, tail } from './lib/evidence.mjs'
import { elapsedEvents, eventsForJob, parseLogEvents } from './lib/logs.mjs'
import { PollTimeoutError, poll, waitFor } from './lib/poll.mjs'
import {
  READINESS_CACHE_MS,
  catalogState,
  catalogSyncArgs,
  checkPreconditions,
  containerImportPath,
  createContext,
  fetchReadiness,
  newJobAfter,
  parseOptions,
  prepareInputs,
  replaceInputFile,
  writeInputFile,
} from './lib/app.mjs'
import * as faults from './fault-injection.mjs'
import * as live from './live-import.mjs'
import * as recovery from './recovery-rehearsal.mjs'

const temporaryRoots = []
const temporaryRoot = () => {
  const root = mkdtempSync(join(tmpdir(), 'operations-evidence-'))
  temporaryRoots.push(root)
  return root
}
afterEach(() => {
  while (temporaryRoots.length) rmSync(temporaryRoots.pop(), { recursive: true, force: true })
  process.exitCode = undefined
})

const silent = () => {}
const ok = (stdout = '') => ({ status: 0, signal: null, stdout, stderr: '', durationMs: 1 })
const failed = (status = 1, stderr = 'boom') => ({ status, signal: null, stdout: '', stderr, durationMs: 1 })
const passedAll = (items) => items.every((item) => item.pass)
const failedNames = (items) => items.filter((item) => !item.pass).map((item) => item.name)
/** A `GET /health/ready` answer from a ready web process reporting catalog `state`. */
const readyWith = (state) => ({ status: 200, body: { status: 'ready', catalog: { state } } })

function containerInspect({ name = 'grimoire-validate-worker-1', project = 'grimoire-validate', service = 'worker', oneoff = 'False', id = 'abc123', running = true } = {}) {
  return {
    Id: id,
    Name: `/${name}`,
    Config: { Labels: { 'com.docker.compose.project': project, 'com.docker.compose.service': service, 'com.docker.compose.oneoff': oneoff } },
    State: { Status: running ? 'running' : 'exited', Running: running, ExitCode: running ? 0 : 137, OOMKilled: false },
    HostConfig: { NanoCpus: 0, Memory: 0, MemorySwap: 0 },
    NetworkSettings: { Networks: { 'grimoire-validate_default': { IPAddress: '172.20.0.5' } } },
  }
}

/** A mocked exec for docker: `ps` lists `rows`, `inspect` answers from `inspects`, all calls recorded. */
function dockerExec({ rows, inspects, onOther = () => ok() }) {
  const calls = []
  const exec = async (command, args, options) => {
    calls.push({ command, args, options })
    if (args[0] === 'ps') return ok(rows.map((row) => JSON.stringify(row)).join('\n'))
    if (args[0] === 'inspect') {
      const found = inspects[args[1]]
      return found ? ok(JSON.stringify([found])) : failed(1, `No such object: ${args[1]}`)
    }
    return onOther(command, args, options)
  }
  return { exec, calls }
}

// ---------------------------------------------------------------------------
// lib/containers.mjs
// ---------------------------------------------------------------------------

describe('container guard', () => {
  test('accepts the grimoire-validate worker', () => {
    assert.deepEqual(checkAppContainer(containerInspect(), { service: 'worker' }), [])
  })

  test('refuses the protected database container and project', () => {
    const problems = checkAppContainer(containerInspect({ name: 'grimoire-db-1', project: 'grimoire', service: 'db' }))
    assert.ok(problems.some((problem) => problem.includes('grimoire-db-1 is denied')))
    assert.ok(problems.some((problem) => problem.includes('denied project grimoire')))
  })

  test('refuses every container of the day-to-day grimoire-app project, which holds real data', () => {
    for (const service of ['db', 'migrate', 'web', 'worker']) {
      const problems = checkAppContainer(containerInspect({ name: `grimoire-app-${service}-1`, project: 'grimoire-app', service }), { service })
      assert.ok(problems.some((problem) => problem.includes('denied project grimoire-app')), service)
      assert.ok(problems.some((problem) => problem.includes('expected grimoire-validate')), service)
    }
  })

  test('refuses another project, a one-off run, a wrong service, and a missing prefix', () => {
    assert.notDeepEqual(checkAppContainer(containerInspect({ project: 'other' })), [])
    assert.notDeepEqual(checkAppContainer(containerInspect({ oneoff: 'True' })), [])
    assert.notDeepEqual(checkAppContainer(containerInspect(), { service: 'db' }), [])
    assert.notDeepEqual(checkAppContainer(containerInspect({ name: 'worker' })), [])
    assert.deepEqual(checkAppContainer(null), ['container inspect is empty'])
  })

  test('lists only grimoire-validate containers of a known service, by Compose label', () => {
    for (const service of ['db', 'migrate', 'web', 'worker']) {
      const args = serviceListArgs(service)
      assert.ok(args.includes('label=com.docker.compose.project=grimoire-validate'), service)
      assert.ok(args.includes(`label=com.docker.compose.service=${service}`), service)
      assert.equal(args.some((arg) => arg.includes('grimoire-app')), false, service)
    }
    assert.throws(() => serviceListArgs('postgres'), /unknown stack service/)
  })

  test('update sets CPUs, memory, and swap equal to memory', () => {
    assert.deepEqual(updateArgs('id1', { cpus: 2, memoryBytes: 2147483648 }), [
      'update', '--cpus', '2', '--memory', '2147483648', '--memory-swap', '2147483648', 'id1',
    ])
    assert.throws(() => updateArgs('id1', { cpus: 0, memoryBytes: 1 }))
    assert.throws(() => updateArgs('id1', { cpus: 2, memoryBytes: 1.5 }))
  })

  test('parses docker sizes, stats, and memory.events', () => {
    assert.equal(parseSize('1.5GiB'), 1610612736)
    assert.equal(parseSize('512MiB'), 536870912)
    assert.equal(parseSize('12.3kB'), 12300)
    assert.equal(parseSize('nonsense'), null)
    const sample = parseStatsLine(JSON.stringify({ CPUPerc: '187.50%', MemUsage: '1.25GiB / 2GiB', MemPerc: '62.50%', PIDs: '31' }), 'now')
    assert.deepEqual(sample, { at: 'now', cpuPercent: 187.5, memoryBytes: 1342177280, memoryLimitBytes: 2147483648, memoryPercent: 62.5, pids: 31 })
    assert.deepEqual(parseMemoryEvents('low 0\nhigh 0\nmax 4\noom 0\noom_kill 0\n'), { low: 0, high: 0, max: 4, oom: 0, oom_kill: 0 })
  })

  test('container facts carry limits, OOM state, and addresses', () => {
    const facts = containerFacts(containerInspect())
    assert.equal(facts.container, 'grimoire-validate-worker-1')
    assert.equal(facts.oomKilled, false)
    assert.deepEqual(facts.ipAddresses, ['172.20.0.5'])
  })
})

describe('container wrappers', () => {
  const workerRow = { ID: 'abc123', Labels: 'com.docker.compose.project=grimoire-validate,com.docker.compose.service=worker,com.docker.compose.oneoff=False' }

  test('kill sends SIGKILL to the guarded container ID', async () => {
    const { exec, calls } = dockerExec({ rows: [workerRow], inspects: { abc123: containerInspect() } })
    const result = await createContainers({ exec }).kill('worker')
    assert.equal(result.container, 'grimoire-validate-worker-1')
    assert.deepEqual(calls.at(-1).args, ['kill', '--signal', 'KILL', 'abc123'])
  })

  test('refuses to kill a container that inspects as another project', async () => {
    const { exec, calls } = dockerExec({ rows: [workerRow], inspects: { abc123: containerInspect({ project: 'grimoire', name: 'grimoire-db-1' }) } })
    await assert.rejects(createContainers({ exec }).kill('worker'), /refusing container/)
    assert.equal(calls.some((call) => call.args[0] === 'kill'), false)
  })

  test('ignores one-off run containers and needs exactly one service container', async () => {
    const oneoff = { ID: 'run1', Labels: 'com.docker.compose.project=grimoire-validate,com.docker.compose.service=worker,com.docker.compose.oneoff=True' }
    const { exec } = dockerExec({ rows: [oneoff], inspects: {} })
    await assert.rejects(createContainers({ exec }).start('worker'), /expected one worker container/)
  })

  test('update, restart, and stop pass their arguments by ID', async () => {
    const { exec, calls } = dockerExec({ rows: [workerRow], inspects: { abc123: containerInspect() } })
    const containers = createContainers({ exec })
    await containers.update('worker', { cpus: 2, memoryBytes: 2147483648 })
    await containers.restart('worker', { timeSeconds: 30 })
    await containers.stop('worker')
    const actions = calls.filter((call) => !['ps', 'inspect'].includes(call.args[0])).map((call) => call.args)
    assert.deepEqual(actions[1], ['restart', '--time', '30', 'abc123'])
    assert.deepEqual(actions[2], ['stop', '--time', '30', 'abc123'])
    assert.equal(actions[0].at(-1), 'abc123')
  })

  test('reads only cgroup files', async () => {
    const { exec, calls } = dockerExec({ rows: [workerRow], inspects: { abc123: containerInspect() }, onOther: () => ok('123\n') })
    const containers = createContainers({ exec })
    assert.equal(await containers.readFile('worker', '/sys/fs/cgroup/memory.peak'), '123\n')
    assert.deepEqual(calls.at(-1).args, ['exec', 'abc123', 'cat', '/sys/fs/cgroup/memory.peak'])
    await assert.rejects(containers.readFile('worker', '/etc/passwd'), /only cgroup files/)
  })
})

// ---------------------------------------------------------------------------
// lib/db.mjs
// ---------------------------------------------------------------------------

describe('database queries', () => {
  test('literal guards reject anything but plain values', () => {
    assert.equal(sqlInteger(42), '42')
    assert.equal(sqlInteger('7'), '7')
    assert.throws(() => sqlInteger('1; DROP TABLE x'))
    assert.throws(() => sqlInteger(-1))
    assert.equal(sqlToken('catalog.refresh'), "'catalog.refresh'")
    assert.throws(() => sqlToken("x' OR '1"))
    assert.equal(sqlInstant('2026-11-21T10:00:00.123+00:00'), "timestamptz '2026-11-21T10:00:00.123+00:00'")
    assert.throws(() => sqlInstant("2026-11-21'; --"))
  })

  test('attempt triggers match only the job\'s own names', () => {
    const sql = queries.attemptTriggers(1)
    assert.match(sql, /trigger_name LIKE 'job-1-%'/)
    assert.match(sql, /trigger_group = 'jobs'/)
    assert.match(sql, /sched_name = 'grimoire'/)
    assert.match(sql, /^\/\* oe:attempt-triggers \*\//)
  })

  test('the catalog lock query names CatalogWriteLock.Key', () => {
    const key = 0x47726d4361745772n
    assert.equal(BigInt(CATALOG_LOCK.classid), key >> 32n)
    assert.equal(BigInt(CATALOG_LOCK.objid), key & 0xffffffffn)
    assert.match(queries.catalogLockHolders(), /classid = 1198681411 AND l\.objid = 1635014514 AND l\.objsubid = 1/)
  })

  test('no query builder writes, and Quartz times are read as text', () => {
    const built = [
      queries.now(), queries.maxJobId(), queries.job(1), queries.jobsAfter(1, { queue: 'catalog_refresh', kind: 'catalog.refresh' }),
      queries.jobsInsertedSince('2026-11-21T00:00:00Z', { kind: 'catalog.signal' }), queries.incompleteJobs({ queue: 'catalog_refresh' }),
      queries.latestJob({ kind: 'catalog.refresh', states: ['completed'] }), queries.jobsOtherThanKinds(['catalog.refresh']),
      queries.jobCounts(), queries.attemptTriggers(1), queries.recoveryTriggers('catalog_refresh'), queries.firedEntries(1, 'catalog_refresh'),
      queries.schedulerInstances(), queries.signalTrigger(), queries.auditsForJob(1), queries.importAudits(),
      queries.signalEvaluationsSince('2026-11-21T00:00:00Z'), queries.catalogFingerprint(), queries.catalogCounts(),
      queries.webCopyProgress(), queries.catalogLockHolders(), queries.backend(1),
    ]
    for (const sql of built) {
      assert.doesNotMatch(sql, /\b(INSERT|UPDATE|DELETE|TRUNCATE|ALTER|DROP|CREATE|GRANT)\b/i, sql)
      assert.match(sql, /^\/\* oe:[a-z-]+ \*\//)
    }
    assert.match(queries.signalTrigger(), /next_fire_time::text AS next_fire_ticks/)
    assert.match(queries.signalTrigger(), /trigger_name = 'schedule-daily-signal'/)
  })

  test('psql runs read-only from stdin', () => {
    const args = psqlArgs('db1')
    assert.deepEqual(args.slice(0, 5), ['exec', '-i', '-e', 'PGOPTIONS=-c default_transaction_read_only=on', 'db1'])
    assert.deepEqual(args.slice(-2), ['-f', '-'])
    assert.ok(args.includes('grimoire'))
  })

  test('parses the last psql line as JSON', () => {
    assert.deepEqual(parsePsqlJson('\n[{"id":1}]\n'), [{ id: 1 }])
    assert.throws(() => parsePsqlJson(''), /printed nothing/)
  })

  test('finds the database container by its service label and looks it up again after a failure', async () => {
    let inspected = 0
    const runs = []
    const containers = {
      inspect: async (service) => {
        assert.equal(service, 'db')
        inspected++
        return { Id: `db${inspected}`, State: { Running: true } }
      },
    }
    const exec = async (command, args, { input }) => {
      runs.push({ id: args[4], input })
      return runs.length === 1 ? failed(1, 'No such container') : ok('[{"id":"41"}]')
    }
    const db = createDb({ exec, containers })
    assert.equal(await db.maxJobId(), 41)
    assert.deepEqual(runs.map((run) => run.id), ['db1', 'db2'])
    assert.match(runs[0].input, /oe:max-job-id/)
  })

  test('refuses a stopped database container', async () => {
    const containers = { inspect: async () => ({ Id: 'db1', State: { Running: false } }) }
    await assert.rejects(createDb({ exec: async () => ok('[]'), containers }).job(1), /is not running/)
  })
})

// ---------------------------------------------------------------------------
// lib/poll.mjs
// ---------------------------------------------------------------------------

describe('bounded polling', () => {
  const fakeClock = () => {
    let time = 0
    return { now: () => time, sleep: async (ms) => { time += ms } }
  }

  test('returns the first done value', async () => {
    let calls = 0
    const clock = fakeClock()
    const result = await poll(async () => ({ done: ++calls === 3, value: calls }), { timeoutMs: 10_000, intervalMs: 1000, ...clock })
    assert.deepEqual(result, { value: 3, attempts: 3, elapsedMs: 2000 })
  })

  test('times out with the last observed value', async () => {
    const clock = fakeClock()
    await assert.rejects(
      waitFor(async () => 'executing', (state) => state === 'completed', { timeoutMs: 3000, intervalMs: 1000, description: 'job 1', ...clock }),
      (error) => error instanceof PollTimeoutError && error.last === 'executing' && error.attempts === 4,
    )
  })

  test('rejects unbounded or invalid waits', async () => {
    await assert.rejects(poll(async () => ({ done: true }), { timeoutMs: Infinity }), /timeout/)
    await assert.rejects(poll(async () => ({ done: true }), { timeoutMs: 1000, intervalMs: 0 }), /interval/)
  })

  test('probe errors end the poll unless retried', async () => {
    const clock = fakeClock()
    await assert.rejects(poll(async () => { throw new Error('db down') }, { timeoutMs: 1000, ...clock }), /db down/)
    let calls = 0
    const result = await poll(
      async () => {
        if (++calls < 2) throw new Error('db down')
        return { done: true, value: 'up' }
      },
      { timeoutMs: 5000, retryErrors: true, ...clock },
    )
    assert.equal(result.value, 'up')
  })
})

// ---------------------------------------------------------------------------
// lib/evidence.mjs and lib/logs.mjs
// ---------------------------------------------------------------------------

describe('evidence writer', () => {
  test('names are confined to one directory level', () => {
    assert.equal(checkName('20261121T101500Z-fault-injection'), '20261121T101500Z-fault-injection')
    assert.throws(() => checkName('../escape'))
    assert.throws(() => checkName('a/b'))
    assert.equal(defaultRunId('live-import', new Date('2026-11-21T10:15:00.250Z')), '20261121T101500Z-live-import')
    assert.equal(tail('abcdef', 3), '…def')
  })

  test('writes scenario records, commands, and the summary under .tmp/operations-evidence/<run>', () => {
    const root = temporaryRoot()
    const evidence = createEvidence({ run: 'test-run', root, log: silent })
    assert.equal(evidence.display, join('.tmp', 'operations-evidence', 'test-run'))
    const scenario = evidence.scenario('F1', 'demo')
    scenario.check(assertion('state', 'completed', 'completed'))
    scenario.observe('jobId', 7)
    assert.equal(scenario.finish(), true)
    const empty = evidence.scenario('F2', 'no assertions')
    assert.equal(empty.finish(), false)
    evidence.command('F1', 'pnpm', ['jobs', 'list'], ok('listed'))
    const summary = evidence.finish()
    assert.equal(summary.passed, false)
    const record = JSON.parse(readFileSync(join(evidence.directory, 'F1.json'), 'utf8'))
    assert.equal(record.observations.jobId, 7)
    const command = JSON.parse(readFileSync(join(evidence.directory, 'commands.jsonl'), 'utf8'))
    assert.equal(command.command, 'pnpm jobs list')
    assert.equal(command.status, 0)
  })

  test('a failed scenario records the error and the last poll value', () => {
    const evidence = createEvidence({ run: 'test-run', root: temporaryRoot(), log: silent })
    const scenario = evidence.scenario('F3', 'demo')
    scenario.check(assertion('ok', 1, 1))
    scenario.fail(new PollTimeoutError('lock', 1000, { locks: [] }, 3))
    assert.equal(scenario.finish(), false)
    assert.deepEqual(scenario.record.error.last, { locks: [] })
  })
})

describe('log events', () => {
  const lines = [
    'not json',
    JSON.stringify({ Timestamp: 't1', EventId: 1553, LogLevel: 'Information', State: { Message: 'm', elapsedMs: 1234.5, prints: 100, '{OriginalFormat}': 'f' } }),
    JSON.stringify({ Timestamp: 't2', EventId: 1560, State: { jobId: 9, elapsedMs: '2000' } }),
    JSON.stringify({ Timestamp: 't3', EventId: 1607, State: { jobId: 9, route: 'recovery' } }),
    JSON.stringify({ Timestamp: 't4', EventId: 1607, State: { jobId: 10 } }),
  ].join('\n')

  test('keeps the wanted ids without message text', () => {
    const events = parseLogEvents(lines, { eventIds: [1553, 1560] })
    assert.deepEqual(events.map((event) => event.eventId), [1553, 1560])
    assert.deepEqual(events[0].state, { elapsedMs: 1234.5, prints: 100 })
  })

  test('elapsed events and job filtering', () => {
    const events = parseLogEvents(lines)
    assert.deepEqual(elapsedEvents(events, 1560, ['jobId']), [{ eventId: 1560, timestamp: 't2', elapsedMs: 2000, jobId: 9 }])
    assert.deepEqual(eventsForJob(events, 9).map((event) => event.timestamp), ['t2', 't3'])
  })
})

// ---------------------------------------------------------------------------
// lib/app.mjs
// ---------------------------------------------------------------------------

describe('harness arguments and inputs', () => {
  const spec = { scenarios: ['F1', 'F2', 'F3'], flags: { run: 'string', force: 'boolean', 'timeout-minutes': 'number', mode: ['a', 'b'] } }

  test('parses scenarios in their own order, defaulting to all', () => {
    assert.deepEqual(parseOptions([], spec), { scenarios: ['F1', 'F2', 'F3'], options: {} })
    assert.deepEqual(parseOptions(['f3', 'F1', '--force', '--run=x', '--timeout-minutes', '5'], spec), {
      scenarios: ['F1', 'F3'],
      options: { force: true, run: 'x', 'timeout-minutes': 5 },
    })
    assert.deepEqual(parseOptions(['all'], spec).scenarios, ['F1', 'F2', 'F3'])
  })

  test('rejects unknown scenarios, options, and bad values', () => {
    assert.match(parseOptions(['F9'], spec).error, /unknown scenario/)
    assert.match(parseOptions(['--signal-trigger', 'nudge'], spec).error, /unknown option/)
    assert.match(parseOptions(['--run'], spec).error, /needs a value/)
    assert.match(parseOptions(['--timeout-minutes', '-1'], spec).error, /positive/)
    assert.match(parseOptions(['--mode', 'c'], spec).error, /one of a, b/)
    assert.match(parseOptions(['--force=yes'], spec).error, /takes no value/)
  })

  test('maps host import files to the /imports mount and refuses anything outside', () => {
    assert.equal(containerImportPath('.tmp/catalog-imports/operations-evidence/cards.json.gz', { root: '/repo' }), '/imports/operations-evidence/cards.json.gz')
    assert.throws(() => containerImportPath('.tmp/catalog-imports', { root: '/repo' }))
    assert.throws(() => containerImportPath('.tmp/catalog-imports/../secret', { root: '/repo' }))
    assert.throws(() => containerImportPath('/etc/passwd', { root: '/repo' }))
  })

  test('catalog-sync arguments follow the documented order', () => {
    assert.deepEqual(catalogSyncArgs(), [])
    assert.deepEqual(catalogSyncArgs({ force: true, fromFile: '/imports/a.json', setsFromFile: '/imports/s.json' }), [
      '--force', '--from-file', '/imports/a.json', '--sets-from-file', '/imports/s.json',
    ])
  })

  test('copies the committed seed into the harness input directory once', () => {
    const root = temporaryRoot()
    const seed = join(root, 'src', 'catalog-seed', 'mtg')
    mkdirSync(seed, { recursive: true })
    writeFileSync(join(seed, 'default_cards_seed.json.gz'), 'cards')
    writeFileSync(join(seed, 'sets_seed.json'), '[]')
    const ensure = (base) => mkdirSync(join(base, '.tmp', 'catalog-imports'), { recursive: true })
    const inputs = prepareInputs({ root, ensure })
    assert.deepEqual(inputs, {
      cardsHost: join('.tmp', 'catalog-imports', 'operations-evidence', 'cards.json.gz'),
      setsHost: join('.tmp', 'catalog-imports', 'operations-evidence', 'sets.json'),
      cards: '/imports/operations-evidence/cards.json.gz',
      sets: '/imports/operations-evidence/sets.json',
    })
    assert.equal(readFileSync(join(root, inputs.cardsHost), 'utf8'), 'cards')
    assert.throws(() => prepareInputs({ root, ensure, cardsFile: '.tmp/catalog-imports/missing.json' }), /existing regular file/)

    const broken = writeInputFile('r2-cards.json.gz', 'broken', { root })
    assert.equal(broken.container, '/imports/operations-evidence/r2-cards.json.gz')
    replaceInputFile('r2-cards.json.gz', inputs.cardsHost, { root })
    assert.equal(readFileSync(join(root, broken.host), 'utf8'), 'cards')
    assert.equal(existsSync(join(root, `${broken.host}.part`)), false)
    assert.throws(() => writeInputFile('../x', 'y', { root }))
  })

  test('the new job comes from the database, exactly one', async () => {
    const db = (rows) => ({ jobsAfter: async (id, filter) => (assert.deepEqual([id, filter], [5, { queue: 'catalog_refresh' }]), rows) })
    assert.deepEqual(await newJobAfter(db([{ id: 6 }]), 5), { id: 6 })
    await assert.rejects(newJobAfter(db([]), 5), /found 0/)
    await assert.rejects(newJobAfter(db([{ id: 6 }, { id: 7 }]), 5), /found 2/)
  })

  test('preconditions', () => {
    assert.ok(passedAll(checkPreconditions({ workerRunning: true, prints: 10, incompleteCatalogJobs: [] })))
    assert.deepEqual(failedNames(checkPreconditions({ workerRunning: false, prints: 0, incompleteCatalogJobs: [3] })), [
      'precondition: worker running',
      'precondition: catalog imported',
      'precondition: no incomplete catalog_refresh job',
    ])
  })

  test('only documented stack commands run, each on the validate profile, and each invalidates the database guard', async () => {
    const calls = []
    const exec = async (command, args) => {
      calls.push([command, ...args])
      return ok()
    }
    const ctx = createContext({ script: 'test', run: 'ctx-run', root: temporaryRoot(), exec, log: silent })
    let invalidated = 0
    ctx.db.invalidate = () => invalidated++
    await ctx.stack('R5', 'jobs', ['list'])
    assert.deepEqual(calls, [['pnpm', 'jobs', '--profile', 'validate', 'list']])
    assert.equal(invalidated, 1)
    await ctx.stack('R1', 'reset', ['--no-build'])
    assert.deepEqual(calls.at(-1), ['pnpm', 'reset', '--profile', 'validate', '--no-build'])
    for (const name of ['validate', 'verify', 'status']) {
      await assert.rejects(ctx.stack('R5', name), /not a documented stack command/)
    }
    assert.equal(calls.length, 2)
  })
})

// ---------------------------------------------------------------------------
// fault-injection.mjs
// ---------------------------------------------------------------------------

const trigger = (name, state = 'WAITING') => ({ trigger_name: name, trigger_state: state })
const clean = { attemptTriggers: [], recoveryTriggers: [], firedEntries: [] }

describe('fault injection checks', () => {
  test('F1 queued: available, one WAITING first-attempt trigger, nothing fired or audited', () => {
    const queued = { job: { id: 12, state: 'available', attempt: 0 }, attemptTriggers: [trigger('job-12-1')], firedEntries: [], audits: [] }
    assert.ok(passedAll(faults.checkF1Queued(queued)))
    const ran = { ...queued, attemptTriggers: [trigger('job-12-1', 'ACQUIRED')], firedEntries: [{}], audits: [{ status: 'started' }] }
    assert.deepEqual(failedNames(faults.checkF1Queued(ran)), ['trigger job-{id}-1 is WAITING', 'no fired entry', 'no audit'])
  })

  test('F1 completed: one attempt, one completed audit, no leftovers', () => {
    const done = { job: { state: 'completed', attempt: 1, errors: [] }, audits: [{ status: 'completed' }], ...clean }
    assert.ok(passedAll(faults.checkF1Completed(done)))
    assert.deepEqual(failedNames(faults.checkF1Completed({ ...done, attemptTriggers: [trigger('job-12-2')] })), ['no leftover attempt trigger'])
  })

  test('F2/F3 stopped: unchanged catalog, executing attempt 1, started audit', () => {
    const fingerprint = { prints: 10, prints_digest: 'a' }
    const stopped = { before: fingerprint, after: { ...fingerprint }, job: { state: 'executing', attempt: 1 }, audits: [{ status: 'started' }] }
    assert.ok(passedAll(faults.checkStopped(stopped)))
    assert.deepEqual(failedNames(faults.checkStopped({ ...stopped, after: { prints: 10, prints_digest: 'b' } })), ['catalog fingerprint unchanged'])
  })

  test('F2/F3 recovered: exactly one stopped attempt, attempt 2 completes', () => {
    const error = { attempt: 1, at: 't', error: 'worker stopped during attempt 1' }
    const recovered = {
      job: { state: 'completed', attempt: 2, errors: [error] },
      audits: [{ status: 'started' }, { status: 'completed' }],
      ...clean,
    }
    assert.ok(passedAll(faults.checkRecovered(recovered)))
    const twice = { ...recovered, job: { ...recovered.job, errors: [error, error] } }
    assert.deepEqual(failedNames(faults.checkRecovered(twice)), ['exactly one "worker stopped during attempt 1" error', 'no other job error'])
    const firstFinished = { ...recovered, audits: [{ status: 'failed' }, { status: 'completed' }], firedEntries: [{}] }
    assert.deepEqual(failedNames(faults.checkRecovered(firstFinished)), ['the first audit stays started', 'no leftover fired entry'])
  })

  test('kill points need a started audit and the web role at work', () => {
    const started = [{ status: 'started' }]
    const copy = { pid: 77, type: 'PIPE', command: 'COPY FROM' }
    assert.equal(faults.killPoint('copy', { audits: [], copies: [copy], locks: [] }), null)
    assert.deepEqual(faults.killPoint('copy', { audits: started, copies: [copy], locks: [] }), { pid: 77, copy })
    assert.equal(faults.killPoint('lock', { audits: started, copies: [], locks: [{ pid: 5, granted: false, usename: 'grimoire_web' }] }), null)
    assert.equal(faults.killPoint('lock', { audits: started, copies: [], locks: [{ pid: 5, granted: true, usename: 'postgres' }] }), null)
    assert.equal(faults.killPoint('lock', { audits: started, copies: [], locks: [{ pid: 5, granted: true, usename: 'grimoire_web' }] }).pid, 5)
  })

  test('recovery path comes from the 1607 and 1613 events', () => {
    const events = [
      { eventId: 1602, timestamp: 't0', state: {} },
      { eventId: 1607, timestamp: 't1', state: { route: 'recovery', outcome: 'stopped' } },
    ]
    assert.deepEqual(faults.recoveryPath(events), [{ eventId: 1607, timestamp: 't1', route: 'recovery', outcome: 'stopped' }])
  })

  test('F1 end to end against a fake stack', async () => {
    const world = { running: true, job: null, calls: [] }
    const containers = {
      inspect: async () => ({ ...containerInspect({ running: world.running }) }),
      kill: async (service) => (world.calls.push(['kill', service]), (world.running = false), { container: service }),
      start: async (service) => {
        world.calls.push(['start', service])
        world.running = true
        world.job = { ...world.job, state: 'completed', attempt: 1 }
        world.audits = [{ status: 'completed' }]
        world.triggers = []
        return { container: service }
      },
      logs: async () => JSON.stringify({ EventId: 1603, State: { jobId: 42 } }),
    }
    const db = {
      catalogCounts: async () => ({ prints: 100 }),
      incompleteJobs: async () => [],
      maxJobId: async () => 41,
      jobsAfter: async () => (world.job ? [world.job] : []),
      job: async () => world.job,
      attemptTriggers: async () => world.triggers ?? [],
      recoveryTriggers: async () => [],
      firedEntries: async () => [],
      auditsForJob: async () => world.audits ?? [],
    }
    const evidence = createEvidence({ run: 'f1-fake', root: temporaryRoot(), log: silent })
    const slept = []
    const ctx = {
      containers,
      db,
      evidence,
      log: silent,
      sleep: async (ms) => slept.push(ms),
      readiness: async () => (world.calls.push(['readiness', world.running ? 'worker up' : 'worker down']), readyWith('available')),
      stack: async (scenario, name, args) => {
        world.calls.push([name, ...args])
        assert.equal(world.running, false, 'the worker is down when the job is enqueued')
        world.job = { id: 42, state: 'available', attempt: 0, errors: [] }
        world.triggers = [trigger('job-42-1')]
        return ok()
      },
    }
    const inputs = { cards: '/imports/operations-evidence/cards.json.gz', sets: '/imports/operations-evidence/sets.json' }
    assert.equal(await faults.runF1(ctx, { inputs, force: false, timeoutMs: 10_000 }), true)
    assert.deepEqual(world.calls, [
      ['readiness', 'worker up'],
      ['kill', 'worker'],
      ['catalog:sync', '--from-file', inputs.cards, '--sets-from-file', inputs.sets],
      ['readiness', 'worker down'],
      ['start', 'worker'],
    ])
    assert.equal(slept.length, 1)
    assert.ok(slept[0] > READINESS_CACHE_MS, 'the worker-down read waits out the readiness cache')
  })

  test('F1 web readiness: 200 with the same catalog state while the worker is down', () => {
    const before = readyWith('available')
    assert.ok(passedAll(faults.checkF1WebReady({ before, down: readyWith('available'), workerDown: true })))
    assert.deepEqual(failedNames(faults.checkF1WebReady({ before, down: { status: 503, body: { status: 'unready' } }, workerDown: true })), [
      'readiness answers 200 with the worker down',
      'the catalog state is unchanged with the worker down',
    ])
    assert.deepEqual(failedNames(faults.checkF1WebReady({ before, down: readyWith('not_ready'), workerDown: true })), [
      'the catalog state is unchanged with the worker down',
    ])
    assert.deepEqual(failedNames(faults.checkF1WebReady({ before, down: readyWith('available'), workerDown: false })), [
      'the worker is down at the second readiness read',
    ])
    assert.deepEqual(failedNames(faults.checkF1WebReady({ before: { status: 200, body: {} }, down: { status: 200, body: {} }, workerDown: true })), [
      'readiness reports a catalog state with the worker running',
    ])
    assert.deepEqual(failedNames(faults.checkF1WebReady({ before: undefined, down: undefined, workerDown: true })), [
      'readiness answers 200 with the worker running',
      'readiness reports a catalog state with the worker running',
      'readiness answers 200 with the worker down',
    ])
  })

  test('F1 records a failed readiness check when web goes unready with the worker down', async () => {
    const world = { running: true, job: null }
    const containers = {
      inspect: async () => containerInspect({ running: world.running }),
      kill: async () => ((world.running = false), {}),
      start: async () => {
        world.running = true
        world.job = { ...world.job, state: 'completed', attempt: 1, errors: [] }
        world.audits = [{ status: 'completed' }]
        world.triggers = []
        return {}
      },
      logs: async () => '',
    }
    const db = {
      catalogCounts: async () => ({ prints: 100 }),
      incompleteJobs: async () => [],
      maxJobId: async () => 41,
      jobsAfter: async () => (world.job ? [world.job] : []),
      job: async () => world.job,
      attemptTriggers: async () => world.triggers ?? [],
      recoveryTriggers: async () => [],
      firedEntries: async () => [],
      auditsForJob: async () => world.audits ?? [],
    }
    const root = temporaryRoot()
    const ctx = {
      containers,
      db,
      evidence: createEvidence({ run: 'f1-unready', root, log: silent }),
      log: silent,
      sleep: async () => {},
      readiness: async () => (world.running ? readyWith('available') : { status: 503, body: { status: 'unready' } }),
      stack: async () => {
        world.job = { id: 42, state: 'available', attempt: 0, errors: [] }
        world.triggers = [trigger('job-42-1')]
        return ok()
      },
    }
    const inputs = { cards: '/imports/operations-evidence/cards.json.gz', sets: '/imports/operations-evidence/sets.json' }
    assert.equal(await faults.runF1(ctx, { inputs, force: false, timeoutMs: 10_000 }), false)
  })
})

// ---------------------------------------------------------------------------
// live-import.mjs
// ---------------------------------------------------------------------------

describe('live import checks', () => {
  const GiB = 1024 ** 3
  const limits = { nanoCpus: 2e9, memoryBytes: 2 * GiB, memorySwapBytes: 2 * GiB }
  const job = {
    state: 'completed',
    attempt: 1,
    args: { source_kind: 'snapshot', force: false },
    inserted_at: '2026-11-21T10:00:00Z',
    attempted_at: '2026-11-21T10:00:05Z',
    completed_at: '2026-11-21T10:04:05Z',
  }
  const events = [
    { eventId: 1550, timestamp: 'a', state: { elapsedMs: 30000, fileName: 'default-cards.json', bytes: 500 } },
    { eventId: 1553, timestamp: 'b', state: { elapsedMs: 120000, prints: 114000 } },
    { eventId: 1560, timestamp: 'c', state: { elapsedMs: 200000, jobId: 9 } },
  ]

  test('peak memory prefers memory.peak', () => {
    const samples = [{ memoryBytes: 100 }, { memoryBytes: 300 }, { error: 'gone' }]
    assert.deepEqual(live.peakMemory('1234\n', samples), { source: 'memory.peak', bytes: 1234, maxSampledBytes: 300 })
    assert.deepEqual(live.peakMemory(null, samples), { source: 'docker stats', bytes: 300, maxSampledBytes: 300 })
  })

  test('measurements come from the job row and events 1550, 1553, and 1560', () => {
    const measured = live.importMeasurements({ job, events })
    assert.equal(measured.queuedToCompletedMs, 245000)
    assert.equal(measured.attemptToCompletedMs, 240000)
    assert.equal(measured.downloaded[0].elapsedMs, 30000)
    assert.equal(measured.streamed[0].elapsedMs, 120000)
    assert.equal(measured.completed[0].jobId, 9)
  })

  test('L1 passes within the limits and fails on an OOM kill or a peak at the limit', () => {
    const facts = {
      limits,
      job,
      audits: [{ status: 'completed' }],
      container: { oomKilled: false, running: true },
      memoryEvents: { oom: 0, oom_kill: 0 },
      peak: { bytes: 1.4 * GiB },
      measurements: live.importMeasurements({ job, events }),
    }
    assert.ok(passedAll(live.checkL1(facts)))
    const oom = { ...facts, container: { oomKilled: true, running: false }, memoryEvents: { oom_kill: 1 }, peak: { bytes: 2 * GiB } }
    assert.deepEqual(failedNames(live.checkL1(oom)), [
      'worker not OOM-killed',
      'worker still running',
      'cgroup recorded no OOM kill',
      'peak memory below the 2 GiB limit',
    ])
    assert.deepEqual(failedNames(live.checkL1({ ...facts, job: { ...job, args: { source_kind: 'snapshot', from_file: '/imports/x' } } })), [
      'live import job is a live snapshot',
    ])
  })

  test('S1 needs one skip evaluation, no new snapshot, and an untouched next fire time', () => {
    const trigger = { trigger_name: 'schedule-daily-signal', next_fire_ticks: '639000000000000000' }
    const facts = {
      reference: job,
      evaluations: [{ decision: 'skip', snapshot_job_id: null }],
      signalJob: { state: 'completed' },
      newCatalogJobs: [],
      triggerBefore: trigger,
      triggerAfter: { ...trigger },
    }
    assert.ok(passedAll(live.checkS1(facts)))
    const queued = {
      ...facts,
      evaluations: [{ decision: 'queue', snapshot_job_id: 50 }],
      newCatalogJobs: [{ id: 50 }],
      triggerAfter: { ...trigger, next_fire_ticks: '639000000000000001' },
    }
    assert.deepEqual(failedNames(live.checkS1(queued)), [
      'evaluation decides skip',
      'evaluation links no snapshot job',
      'no new catalog.refresh job queued',
      'schedule-daily-signal next_fire_time unchanged',
    ])
  })

  test('S1 end to end: run-schedule daily-signal, reads only', async () => {
    const trigger = { trigger_name: 'schedule-daily-signal', next_fire_ticks: '639000000000000000' }
    const world = { calls: [], signalJob: null }
    const reads = new Set()
    const read = (name, value) => async (...args) => (reads.add(name), typeof value === 'function' ? value(...args) : value)
    const db = {
      latestJob: read('latestJob', job),
      job: read('job', (id) => (id === 60 ? { ...world.signalJob, state: 'completed' } : job)),
      catalogCounts: read('catalogCounts', { prints: 100 }),
      incompleteJobs: read('incompleteJobs', []),
      signalTrigger: read('signalTrigger', { ...trigger }),
      now: read('now', '2026-11-21T10:10:00.000000+00:00'),
      maxJobId: read('maxJobId', 59),
      jobsAfter: read('jobsAfter', (id, { queue }) => (queue === 'catalog_signal' && world.signalJob ? [world.signalJob] : [])),
      signalEvaluationsSince: read('signalEvaluationsSince', [{ decision: 'skip', snapshot_job_id: null }]),
    }
    const ctx = {
      db,
      containers: { inspect: async () => containerInspect(), logs: async () => '' },
      evidence: createEvidence({ run: 's1-fake', root: temporaryRoot(), log: silent }),
      log: silent,
      stack: async (scenario, name, args) => {
        world.calls.push([name, ...args])
        world.signalJob = { id: 60, kind: 'catalog.signal', state: 'available' }
        return ok()
      },
    }
    assert.equal(await live.runS1(ctx, { afterJob: null, timeoutMs: 10_000 }), true)
    assert.deepEqual(world.calls, [['jobs', 'run-schedule', 'daily-signal']])
    assert.equal(parseOptions(['--signal-trigger', 'nudge'], { scenarios: live.SCENARIOS, flags: {} }).error, 'unknown option --signal-trigger')
  })

  test('the stats sampler records until stopped', async () => {
    const appended = []
    let calls = 0
    const ctx = {
      containers: { stats: async () => (++calls === 2 ? Promise.reject(new Error('gone')) : { at: 'now', memoryBytes: calls }) },
      evidence: { append: (name, record) => appended.push([name, record]) },
    }
    const sampler = live.startSampler(ctx, { intervalMs: 5 })
    await new Promise((resolvePromise) => setTimeout(resolvePromise, 40))
    const samples = await sampler.stop()
    assert.ok(samples.length >= 2)
    assert.equal(samples[1].error, 'gone')
    assert.ok(appended.every(([name]) => name === 'stats.jsonl'))
  })
})

// ---------------------------------------------------------------------------
// recovery-rehearsal.mjs
// ---------------------------------------------------------------------------

describe('recovery rehearsal checks', () => {
  test('the broken card file is valid gzip holding truncated JSON', () => {
    const text = gunzipSync(recovery.BROKEN_CARDS_CONTENT).toString('utf8')
    assert.throws(() => JSON.parse(text))
    assert.ok(text.startsWith('[{'))
  })

  test('R1 reset, bootstrap, and no-op', () => {
    assert.ok(passedAll(recovery.checkR1Reset({ counts: { imports: 0, prints: 0, jobs: 0 } })))
    const audits = [{ source_kind: 'seed', status: 'completed', job_id: null }]
    assert.ok(passedAll(recovery.checkR1Bootstrapped({ audits, catalogJobs: [], counts: { prints: 100 } })))
    assert.deepEqual(failedNames(recovery.checkR1Bootstrapped({ audits: [{ ...audits[0], job_id: 3 }], catalogJobs: [{ id: 3 }], counts: { prints: 100 } })), [
      'bootstrap linked no job',
      'bootstrap wrote no catalog.refresh job',
    ])
    assert.ok(passedAll(recovery.checkR1NoOp({ before: { imports: 1 }, after: { imports: 1 } })))
    assert.equal(passedAll(recovery.checkR1NoOp({ before: { imports: 1 }, after: { imports: 2 } })), false)
  })

  test('R2 discarded after five failed attempts, then completed by retry', () => {
    const failedAudits = Array.from({ length: 5 }, () => ({ status: 'failed' }))
    const discarded = { job: { state: 'discarded', attempt: 5, errors: Array(5).fill({}) }, audits: failedAudits, before: { d: 1 }, after: { d: 1 } }
    assert.ok(passedAll(recovery.checkR2Discarded(discarded)))
    const retried = { job: { state: 'completed', attempt: 6, max_attempts: 6 }, audits: [...failedAudits, { status: 'completed' }], ...clean }
    assert.ok(passedAll(recovery.checkR2Retried(retried)))
    assert.deepEqual(failedNames(recovery.checkR2Retried({ ...retried, job: { ...retried.job, max_attempts: 5 } })), ['max_attempts raised to attempt + 1'])
  })

  test('R3 cancelled and R4 drained', () => {
    assert.ok(passedAll(recovery.checkR3Cancelled({ job: { state: 'cancelled', cancelled_at: 't', attempt: 0 }, attemptTriggers: [], audits: [] })))
    const snapshot = { job: { id: 8, state: 'completed', attempt: 1 }, audits: [{ status: 'completed' }], ...clean }
    assert.ok(passedAll(recovery.checkR4Drained({ backlog: [{ id: 8 }], finals: [{ id: 8, state: 'completed' }], snapshot })))
    assert.deepEqual(failedNames(recovery.checkR4Drained({ backlog: [{ id: 8 }, { id: 9 }], finals: [{ id: 8, state: 'completed' }, { id: 9, state: 'executing' }], snapshot })), [
      'every backlog job finished',
    ])
  })

  test('R5 covers every documented exit-2 case it can find', () => {
    const { cases, skipped } = recovery.exitTwoCases({ missingId: 1041, completed: { id: 4 }, cancelled: null, other: { id: 7 } })
    assert.deepEqual(cases.map((item) => item.args), [
      ['retry', '1041'],
      ['cancel', '1041'],
      ['run-schedule', 'no-such-schedule'],
      ['retry', '4'],
      ['cancel', '4'],
      ['retry', '7'],
      ['cancel', '7'],
    ])
    assert.deepEqual(skipped, ['cancelled catalog.refresh job'])
    assert.ok(recovery.LIST_CASES.every((item) => item.args[0] === 'list'))
  })

  test('R1 refuses to run without --allow-reset', async () => {
    let created = false
    const errors = []
    const original = console.error
    console.error = (message) => errors.push(message)
    try {
      await recovery.main(['R1'], { contextFactory: () => { created = true } })
    } finally {
      console.error = original
    }
    assert.equal(process.exitCode, 2)
    assert.equal(created, false)
    assert.match(errors[0], /--allow-reset/)
  })

  test('R1 readiness: not_ready after the reset, available after the bootstrap', () => {
    assert.ok(passedAll(recovery.checkR1ReadyAfterReset(readyWith('not_ready'))))
    assert.deepEqual(failedNames(recovery.checkR1ReadyAfterReset(readyWith('absent'))), ['readiness after the reset reports catalog not_ready'])
    assert.deepEqual(failedNames(recovery.checkR1ReadyAfterReset({ error: 'ECONNREFUSED' })), [
      'readiness after the reset answers 200',
      'readiness after the reset reports catalog not_ready',
    ])
    assert.ok(passedAll(recovery.checkR1ReadyAfterBootstrap({ ready: readyWith('available') })))
    assert.deepEqual(failedNames(recovery.checkR1ReadyAfterBootstrap({ ready: readyWith('not_ready'), timedOut: true })), [
      'readiness after the bootstrap reports catalog available',
      'readiness reached available within the bounded wait',
    ])
    assert.equal(recovery.isCatalogAvailable(readyWith('available')), true)
    assert.equal(recovery.isCatalogAvailable({ status: 503, body: { catalog: { state: 'available' } } }), false)
    assert.equal(recovery.isCatalogAvailable(readyWith('not_ready')), false)
    assert.equal(recovery.answered({ status: 503, body: null }), true)
    assert.equal(recovery.answered({ error: 'ECONNREFUSED' }), false)
    assert.ok(recovery.READY_AFTER_BOOTSTRAP_TIMEOUT_MS > READINESS_CACHE_MS, 'the wait outlasts the readiness cache')
  })

  test('readiness polling waits out a cached not_ready and gives up after a bounded wait', async () => {
    let clock = 0
    const timing = { now: () => clock, sleep: async (ms) => (clock += ms) }
    // available once the 5 s cache entry written before the bootstrap expires
    const caching = { ...timing, readiness: async () => readyWith(clock >= READINESS_CACHE_MS ? 'available' : 'not_ready') }
    const reached = await recovery.pollReadiness(caching, recovery.isCatalogAvailable, { timeoutMs: recovery.READY_AFTER_BOOTSTRAP_TIMEOUT_MS, description: 'available' })
    assert.equal(catalogState(reached.ready), 'available')
    assert.equal(reached.timedOut, undefined)
    assert.equal(reached.attempts, READINESS_CACHE_MS / recovery.READINESS_INTERVAL_MS + 1)

    clock = 0
    const stuck = { ...timing, readiness: async () => readyWith('not_ready') }
    const gaveUp = await recovery.pollReadiness(stuck, recovery.isCatalogAvailable, { timeoutMs: recovery.READY_AFTER_BOOTSTRAP_TIMEOUT_MS, description: 'available' })
    assert.equal(gaveUp.timedOut, true)
    assert.equal(catalogState(gaveUp.ready), 'not_ready')
    assert.equal(clock, recovery.READY_AFTER_BOOTSTRAP_TIMEOUT_MS)

    clock = 0
    let calls = 0
    const flaky = { ...timing, readiness: async () => { if (++calls === 1) throw new Error('ECONNRESET'); return readyWith('not_ready') } }
    const first = await recovery.pollReadiness(flaky, recovery.answered, { timeoutMs: recovery.READINESS_RESPONSE_TIMEOUT_MS, description: 'an answer' })
    assert.deepEqual([first.attempts, catalogState(first.ready)], [2, 'not_ready'])
  })

  test('fetchReadiness reads the status and JSON body of GET /health/ready', async () => {
    const urls = []
    const answer = (status, text) => async (url) => (urls.push(url), { status, text: async () => text })
    assert.deepEqual(await fetchReadiness({ baseUrl: 'http://web', fetchImpl: answer(200, JSON.stringify(readyWith('not_ready').body)) }), readyWith('not_ready'))
    assert.deepEqual(await fetchReadiness({ baseUrl: 'http://web', fetchImpl: answer(503, 'not json') }), { status: 503, body: null })
    assert.deepEqual(urls, ['http://web/health/ready', 'http://web/health/ready'])
    assert.equal(typeof createContext({ script: 'x', run: 'readiness-ctx', root: temporaryRoot(), exec: async () => ok(), log: silent }).readiness, 'function')
  })

  test('R1 end to end against a fake stack: not_ready after the reset, available once the cache expires', async () => {
    const world = { calls: [], bootstrapped: false, imports: 0, readsSinceBootstrap: 0, resetReads: 0 }
    const db = {
      schedulerInstances: async () => [{ current: true }],
      catalogCounts: async () => ({ imports: world.imports, prints: world.bootstrapped ? 100 : 0, jobs: 0 }),
      importAudits: async () => (world.bootstrapped ? [{ source_kind: 'seed', status: 'completed', job_id: null }] : []),
      jobsAfter: async () => [],
    }
    const ctx = {
      db,
      evidence: createEvidence({ run: 'r1-fake', root: temporaryRoot(), log: silent }),
      log: silent,
      sleep: async () => {},
      readiness: async () => {
        world.calls.push('readiness')
        if (!world.bootstrapped) {
          // the published port drops the first connection right after the start
          if (++world.resetReads === 1) throw new Error('ECONNRESET')
          return readyWith('not_ready')
        }
        // the cached not_ready survives two reads after the bootstrap commits
        return readyWith(++world.readsSinceBootstrap > 2 ? 'available' : 'not_ready')
      },
      stack: async (scenario, name) => {
        world.calls.push(name)
        if (name === 'catalog:bootstrap' && !world.bootstrapped) {
          world.bootstrapped = true
          world.imports = 1
        }
        return ok()
      },
    }
    assert.equal(await recovery.runR1(ctx, { allowReset: true, noBuild: true }), true)
    assert.deepEqual(world.calls, [
      'reset',
      'readiness',
      'readiness',
      'catalog:bootstrap',
      'readiness',
      'readiness',
      'readiness',
      'catalog:bootstrap',
    ])
  })

  test('R1 fails when readiness never reports available after the bootstrap', async () => {
    let clock = 0
    let bootstrapped = false
    const ctx = {
      db: {
        schedulerInstances: async () => [{ current: true }],
        catalogCounts: async () => ({ imports: bootstrapped ? 1 : 0, prints: bootstrapped ? 100 : 0, jobs: 0 }),
        importAudits: async () => (bootstrapped ? [{ source_kind: 'seed', status: 'completed', job_id: null }] : []),
        jobsAfter: async () => [],
      },
      evidence: createEvidence({ run: 'r1-stuck', root: temporaryRoot(), log: silent }),
      log: silent,
      now: () => clock,
      sleep: async (ms) => (clock += ms),
      readiness: async () => readyWith('not_ready'),
      stack: async (scenario, name) => ((bootstrapped ||= name === 'catalog:bootstrap'), ok()),
    }
    assert.equal(await recovery.runR1(ctx, { allowReset: true, noBuild: true }), false)
    assert.equal(clock, recovery.READY_AFTER_BOOTSTRAP_TIMEOUT_MS)
  })
})
