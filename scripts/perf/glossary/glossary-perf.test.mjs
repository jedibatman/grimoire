// Unit tests for the glossary perf client's pure helpers and its checked-in plan. No Docker.
import assert from 'node:assert/strict'
import { join } from 'node:path'
import { describe, it } from 'node:test'

import { repositoryRoot } from '../../stack/stack.mjs'
import { GLOSSARY_PERF_DIRECTORY, parseMaxLoad, parseOptions, planProblems, requirePerfProject } from './lib/plan.mjs'
import {
  detailPath,
  failedRecord,
  findNoExampleMechanics,
  fixtureFromList,
  listPath,
  measureLatency,
  measureRestarts,
  overallPass,
  requestCount,
  requestSource,
  restartRecord,
  snapshotBuilds,
  waitForLoad,
} from './lib/workloads.mjs'

const tmpOut = join(repositoryRoot, '.tmp', 'perf', 'glossary', 'test.json')
const { plan } = parseOptions(['--out', tmpOut], {})

const meta = (rules = 'available', coverage = 'available') => ({
  rules: { state: rules, rules_version: '2026-11-06', effective_date: '2026-11-06', parser_version: 'structural-v2' },
  coverage: { state: coverage },
})
const listBody = (data, rules = 'available', coverage = 'available') => ({ data, meta: { total_entries: data.length, ...meta(rules, coverage) } })
const fixtureMechanics = ['flying', 'landwalk', 'cycling', 'partner', 'scry', 'devoid'].map((id) => ({ id, catalog_keywords: [id], coverage: { covered: 0, total: id === 'devoid' ? 0 : 10 } }))
const detailBody = (id, { catalog = 'available', coverage = 'available', total = 0 } = {}) => ({ data: { id, examples: { catalog_state: catalog, total, cards: [] } }, meta: meta('available', coverage) })

/** A clock that advances `step` milliseconds on every read. */
function steppingClock(step) {
  let time = 0
  return () => {
    time += step
    return time
  }
}

describe('the checked-in plan', () => {
  it('is valid and has the design budgets', () => {
    assert.deepEqual(planProblems(plan), [])
    const budgets = Object.fromEntries(plan.workloads.map((workload) => [workload.id, workload.budgetMs]))
    assert.deepEqual(budgets, { list: 50, search: 50, 'detail-repeat': 150, 'detail-spread': 150, 'detail-no-examples': 150, 'first-list': 5000, 'first-detail': 5000 })
    assert.equal(plan.workloads.find((workload) => workload.id === 'detail-no-examples').gated, false)
    assert.equal(plan.workloads.find((workload) => workload.id === 'first-detail').mechanic, 'flying')
    assert.equal(requestCount(plan), 65)
  })

  it('names the problems of a broken plan', () => {
    const broken = {
      warmups: -1,
      repetitions: 0,
      requestsPerRepetition: 20,
      concurrency: [1, 5],
      readinessTimeoutMs: 1,
      loadWaitMs: 1,
      workloads: [
        { id: 'a', kind: 'search', expectStatus: 200, budgetMs: 50 },
        { id: 'a', kind: 'first-detail', expectStatus: 201, budgetMs: 0, rounds: 0 },
        { id: 'b', kind: 'nope' },
      ],
    }
    const problems = planProblems(broken)
    for (const expected of [
      'warmups must be a non-negative integer',
      'repetitions must be a positive integer',
      'concurrency must be [1]: one browser session reads at a time',
      'workload a needs a non-empty queries list',
      'workload a is repeated',
      'workload a needs a positive integer budgetMs',
      'workload a needs expectStatus 200',
      'workload a needs a positive integer rounds',
      'workload a needs a fixed mechanic, so no list read warms the snapshot first',
      'workload b has unknown kind nope',
    ]) {
      assert.ok(problems.includes(expected), `missing ${expected} in ${JSON.stringify(problems)}`)
    }
  })
})

describe('options and guards', () => {
  it('accepts the defaults', () => {
    const options = parseOptions(['--out', tmpOut], {})
    assert.equal(options.project, 'grimoire-validate')
    assert.equal(options.maxLoad, 5)
    assert.equal(options.allowUnlimited, false)
    assert.equal(options.workloadsPath, join(GLOSSARY_PERF_DIRECTORY, 'workloads.json'))
    assert.equal(options.workloads.length, plan.workloads.length)
  })

  it('refuses another project, origin, or output path', () => {
    assert.throws(() => requirePerfProject('grimoire-app'), /runs only against grimoire-validate/u)
    assert.throws(() => requirePerfProject('grimoire-validate', { COMPOSE_PROJECT_NAME: 'grimoire-app' }), /COMPOSE_PROJECT_NAME/u)
    assert.throws(() => parseOptions(['--out', tmpOut, '--base-url', 'http://localhost:4100'], {}), /grimoire-validate web origin/u)
    assert.throws(() => parseOptions(['--out', join(repositoryRoot, 'perf.json')], {}), /outside/u)
    assert.throws(() => parseOptions([], {}), /usage/u)
  })

  it('reads --max-load and --only', () => {
    assert.equal(parseMaxLoad('3.5'), 3.5)
    assert.throws(() => parseMaxLoad('0'), /not a positive number/u)
    assert.throws(() => parseMaxLoad('-1'), /not a positive number/u)
    assert.throws(() => parseMaxLoad('five'), /not a positive number/u)
    const options = parseOptions(['--out', tmpOut, '--max-load', '8', '--only', 'list,first-list'], {})
    assert.equal(options.maxLoad, 8)
    assert.deepEqual(options.workloads.map((workload) => workload.id), ['list', 'first-list'])
  })
})

describe('the fixture', () => {
  it('records the rules facts and the mechanics', () => {
    const fixture = fixtureFromList(listBody(fixtureMechanics), plan)
    assert.deepEqual(fixture.rules, { rulesVersion: '2026-11-06', effectiveDate: '2026-11-06', parserVersion: 'structural-v2' })
    assert.equal(fixture.mechanicCount, 6)
    assert.deepEqual(fixture.noCoverageIds, ['devoid'])
    assert.deepEqual(fixture.noExampleIds, [])
    assert.deepEqual(fixture.mechanicIds.slice(0, 2), ['flying', 'landwalk'])
  })

  it('refuses a glossary without rules text, without mechanics, or without a fixed mechanic', () => {
    assert.throws(() => fixtureFromList(listBody([], 'no_text'), plan), /rules state "no_text"/u)
    assert.throws(() => fixtureFromList(listBody(fixtureMechanics, 'available', 'unavailable'), plan), /coverage state "unavailable"/u)
    assert.throws(() => fixtureFromList(listBody([]), plan), /no mechanics/u)
    assert.throws(() => fixtureFromList(listBody(fixtureMechanics.filter((mechanic) => mechanic.id !== 'scry')), plan), /no mechanic scry/u)
  })
})

describe('request sources', () => {
  const fixture = fixtureFromList(listBody(fixtureMechanics), plan)
  const byId = (id) => plan.workloads.find((workload) => workload.id === id)

  it('cycles the search queries and the fixed mechanics', async () => {
    const search = requestSource(byId('search'), fixture)
    const paths = []
    for (let index = 0; index < 5; index += 1) {
      paths.push((await search.next()).path)
    }
    assert.deepEqual(paths, ['walk', 'cycling', '702.9', 'counter', 'walk'].map((query) => listPath(query)))
    const repeat = requestSource(byId('detail-repeat'), fixture)
    assert.equal((await repeat.next()).path, detailPath('flying'))
  })

  it('spreads details over the list, and reads only mechanics without examples for detail-no-examples', async () => {
    const spread = requestSource(byId('detail-spread'), fixture)
    const ids = []
    for (let index = 0; index < 6; index += 1) {
      ids.push((await spread.next()).path)
    }
    assert.deepEqual(ids, fixture.mechanicIds.map((id) => detailPath(id)))
    assert.throws(() => requestSource(byId('detail-no-examples'), fixture), /no mechanics to read/u)
    const none = requestSource(byId('detail-no-examples'), { ...fixture, noExampleIds: ['devoid'] })
    assert.equal((await none.next()).path, detailPath('devoid'))
  })

  it('checks each answer body', async () => {
    const request = await requestSource(byId('detail-repeat'), fixture).next()
    assert.equal(request.check({ body: detailBody('flying') }), null)
    assert.match(request.check({ body: detailBody('scry') }), /not "flying"/u)
    const list = await requestSource(byId('list'), fixture).next()
    assert.match(list.check({ body: listBody([], 'unavailable') }), /rules state/u)
  })

  it('refuses a fast degraded answer: coverage or the example catalog not available', async () => {
    const request = await requestSource(byId('detail-repeat'), fixture).next()
    assert.match(request.check({ body: detailBody('flying', { coverage: 'unavailable' }) }), /coverage state "unavailable"/u)
    assert.match(request.check({ body: detailBody('flying', { catalog: 'not_ready' }) }), /example catalog state "not_ready"/u)
    const list = await requestSource(byId('list'), fixture).next()
    assert.match(list.check({ body: listBody(fixtureMechanics, 'available', 'unavailable') }), /coverage state/u)
  })
})

describe('mechanics without example cards', () => {
  it('probes candidates and keeps fast ones whose examples total is 0, within the probe limit', async () => {
    const totals = { a: 3, b: 0, c: 0, d: 0 }
    const probed = []
    const send = async (request) => {
      const id = request.path.split('/').at(-1)
      probed.push(id)
      return { status: 200, body: detailBody(id, { total: totals[id] }) }
    }
    const found = await findNoExampleMechanics({ candidates: ['a', 'b', 'c', 'd'], send, now: steppingClock(10), limit: 2 })
    assert.deepEqual(found.ids, ['b', 'c'])
    assert.deepEqual(found.probes.map((probe) => [probe.id, probe.total, probe.ms, probe.kept]), [['a', 3, 10, false], ['b', 0, 10, true], ['c', 0, 10, true]])
    assert.deepEqual(probed, ['a', 'b', 'c'])
    probed.length = 0
    assert.deepEqual((await findNoExampleMechanics({ candidates: ['a', 'b', 'c', 'd'], send, now: steppingClock(10), maxProbes: 1 })).ids, [])
    assert.deepEqual(probed, ['a'])
  })

  it('leaves out a slow probe, which ran the full browse, and a degraded or failed one', async () => {
    const slow = await findNoExampleMechanics({ candidates: ['b'], send: async () => ({ status: 200, body: detailBody('b') }), now: steppingClock(2000) })
    assert.deepEqual([slow.ids, slow.probes[0].kept, slow.probes[0].total], [[], false, 0])
    const send = async (request) => {
      const id = request.path.split('/').at(-1)
      return id === 'a' ? { status: 500, body: null } : { status: 200, body: detailBody(id, { coverage: 'unavailable' }) }
    }
    const degraded = await findNoExampleMechanics({ candidates: ['a', 'b'], send, now: steppingClock(1) })
    assert.deepEqual(degraded.ids, [])
    assert.deepEqual(degraded.probes.map((probe) => [probe.status, probe.total]), [[500, null], [200, null]])
  })

  it('records a workload that cannot run as a miss, gated or not', () => {
    const record = failedRecord({ id: 'detail-no-examples', kind: 'detail-no-examples', expectStatus: 200, budgetMs: 150, gated: false }, 'no mechanics')
    assert.deepEqual([record.pass, record.gated, record.error], [false, false, 'no mechanics'])
    assert.equal(overallPass({ limited: true, workloads: [{ pass: true, gated: true }, record] }), true)
    assert.equal(overallPass({ limited: true, workloads: [failedRecord({ id: 'list', kind: 'list', budgetMs: 50 }, 'x')] }), false)
  })
})

describe('latency measurement', () => {
  const fixture = fixtureFromList(listBody(fixtureMechanics), plan)
  const workload = plan.workloads.find((candidate) => candidate.id === 'detail-repeat')

  it('passes when every repetition is within budget', async () => {
    let sent = 0
    const send = async (request) => {
      sent += 1
      return { status: 200, body: detailBody(decodeURIComponent(request.path.split('/').at(-1))) }
    }
    const record = await measureLatency({ workload, fixture, plan, send, now: steppingClock(10) })
    assert.equal(sent, requestCount(plan))
    assert.equal(record.pass, true)
    assert.equal(record.gated, true)
    assert.deepEqual(record.c1P95s, [10, 10, 10])
  })

  it('misses on a slow repetition or an error', async () => {
    const slow = await measureLatency({ workload, fixture, plan, send: async (request) => ({ status: 200, body: detailBody(request.path.split('/').at(-1)) }), now: steppingClock(200) })
    assert.equal(slow.pass, false)
    const failing = await measureLatency({ workload, fixture, plan, send: async () => ({ status: 500, body: null }), now: steppingClock(1) })
    assert.equal(failing.pass, false)
    assert.equal(failing.errors, 60)
  })
})

describe('the load wait', () => {
  it('returns at once under the ceiling', async () => {
    const result = await waitForLoad({ readLoad: () => 2.5, ceiling: 5, timeoutMs: 1000, sleep: async () => {}, now: () => 0 })
    assert.deepEqual(result, { load: 2.5, waitedMs: 0 })
  })

  it('waits for the load to fall, then refuses after the timeout', async () => {
    const loads = [9, 7, 4]
    let time = 0
    const result = await waitForLoad({ readLoad: () => loads.shift(), ceiling: 5, timeoutMs: 60_000, pollMs: 15_000, sleep: async (ms) => { time += ms }, now: () => time })
    assert.deepEqual(result, { load: 4, waitedMs: 30_000 })
    time = 0
    await assert.rejects(
      waitForLoad({ readLoad: () => 9, ceiling: 5, timeoutMs: 30_000, pollMs: 15_000, sleep: async (ms) => { time += ms }, now: () => time }),
      /stayed at or above 5/u,
    )
  })
})

describe('restart measurement', () => {
  const workload = plan.workloads.find((candidate) => candidate.id === 'first-detail')

  it('restarts, waits, signs in, and times one read per round', async () => {
    const calls = []
    const record = await measureRestarts({
      workload,
      deps: {
        waitLoad: async () => {
          calls.push('load')
          return { load: 2, waitedMs: 0 }
        },
        restart: async () => calls.push('restart'),
        waitReady: async () => calls.push('ready'),
        signIn: async () => {
          calls.push('sign-in')
          return 'session'
        },
        send: async (session, request) => {
          calls.push(`send ${request.path}`)
          return { status: 200, body: detailBody('flying') }
        },
        now: steppingClock(100),
      },
    })
    assert.deepEqual(calls.slice(0, 5), ['load', 'restart', 'ready', 'sign-in', `send ${detailPath('flying')}`])
    assert.equal(record.rounds.length, 3)
    assert.equal(record.pass, true)
    assert.equal(record.rounds[0].firstReadMs, 100)
    assert.equal(record.rounds[0].signInMs, 100)
  })

  it('misses a round that answers fast but degraded', async () => {
    const record = await measureRestarts({
      workload,
      deps: {
        waitLoad: async () => ({ load: 2, waitedMs: 0 }),
        restart: async () => {},
        waitReady: async () => {},
        signIn: async () => 'session',
        send: async () => ({ status: 200, body: detailBody('flying', { coverage: 'unavailable' }) }),
        now: steppingClock(1),
      },
    })
    assert.equal(record.pass, false)
    assert.equal(record.errors, 3)
  })

  it('misses a slow round, an error, or a short run', () => {
    const round = (firstReadMs, error = null) => ({ round: 1, firstReadMs, error })
    assert.equal(restartRecord(workload, [round(10), round(20), round(30)]).pass, true)
    assert.equal(restartRecord(workload, [round(10), round(5001), round(30)]).pass, false)
    assert.equal(restartRecord(workload, [round(10), round(20, 'HTTP 500'), round(30)]).pass, false)
    assert.equal(restartRecord(workload, [round(10)]).pass, false)
  })
})

describe('the report', () => {
  it('reads the snapshot builds from the web log', () => {
    const lines = [
      '{"Timestamp":"2026-12-03T14:35:04.731Z","EventId":1510,"State":{"cardCount":33383,"elapsedMs":8230.3644}}',
      'not json "EventId":1510',
      '{"Timestamp":"2026-12-03T14:35:05Z","EventId":1500,"State":{}}',
    ].join('\n')
    assert.deepEqual(snapshotBuilds(lines), [{ at: '2026-12-03T14:35:04.731Z', elapsedMs: 8230.364, cardCount: 33383 }])
  })

  it('passes only a limited run whose gated workloads all passed', () => {
    const workloads = [{ pass: true, gated: true }, { pass: false, gated: false }]
    assert.equal(overallPass({ limited: true, workloads }), true)
    assert.equal(overallPass({ limited: false, workloads }), false)
    assert.equal(overallPass({ limited: true, workloads: [{ pass: false, gated: true }] }), false)
    assert.equal(overallPass({ limited: true, workloads: [{ pass: true, gated: false }] }), false)
  })
})
