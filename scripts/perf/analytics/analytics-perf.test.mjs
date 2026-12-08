// node:test coverage of the analytics performance client. Nothing here reaches Docker or a
// stack: requests run against a fake app, SQL against a fake psql, the capture log against fake
// events, and the CLI refusals in a child process whose PATH holds a docker that fails loudly.
import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { chmodSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { delimiter, dirname, join } from 'node:path'
import { describe, it } from 'node:test'

import { repositoryRoot } from '../../stack/stack.mjs'
import { attributeCaptures, newTrace, parseCaptureEvents, summarizeCaptures, traceOf } from './lib/captures.mjs'
import {
  ANALYTICS_PERF_DIRECTORY,
  BASE_FIXTURE,
  loadJson,
  orderProblems,
  parseOptions,
  planProblems,
  requestCount,
  requirePerfProject,
} from './lib/plan.mjs'
import { cleanupFailed, cleanupOwner, cleanupScript, createState, fillScript, ownerCountsScript, ownerLiteral, parseOwnerCounts, runAnalyticsPerf } from './lib/run.mjs'
import { send, SESSION_LABEL, signIn } from './lib/session.mjs'
import {
  COLLECTION_CARDS,
  DASHBOARD,
  dashboardProblems,
  EVENTS,
  judge,
  measureWorkload,
  overallPass,
  PRODUCT_EVENT,
  repetition,
  requestSource,
  summaryLine,
  timedRequest,
} from './lib/workloads.mjs'

const PLAN = loadJson(join(ANALYTICS_PERF_DIRECTORY, 'workloads.json'))
const OWNER = '00000000-0000-4000-8000-000000000007'
const uuid = (n) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`
const parse = (argv, env = {}) => parseOptions(argv, env, { cwd: repositoryRoot })

/** A small plan with the committed workloads, so a whole run finishes in milliseconds. */
const SMALL = {
  ...PLAN,
  warmups: 1,
  repetitions: 2,
  requestsPerRepetition: 3,
  concurrency: [1, 2],
  gapMs: 10,
  fixture: { baseGroups: 20, baseCopies: 100, captureGroups: 60, snapshots: 4 },
  workloads: PLAN.workloads.map((workload) =>
    workload.captureGroupCounts === undefined ? workload : { ...workload, captureGroupCounts: workload.groups === 'base' ? [20] : [60] },
  ),
}
const EMAIL = 'analytics-perf-abc-1234@example.test'

function fakeClocks() {
  let tick = 0
  let wall = 1_800_000_000_000
  return {
    now: () => (tick += 5),
    wallNow: () => (wall += 5),
    sleep: async (ms) => {
      wall += ms
    },
  }
}

/** One JSON console line as the web host writes it. */
function logLine({ eventId = 2011, trace = 'a'.repeat(32), source = 'collection_update', groupCount = 5000, elapsedMs = 400.5, at = '2026-11-25T10:00:00.123Z' } = {}) {
  return JSON.stringify({
    Timestamp: at,
    EventId: eventId,
    LogLevel: 'Information',
    Category: 'Grimoire.Server.Features.Analytics.Internal.Capture.AnalyticsSnapshotCapture',
    Message: 'Analytics snapshot refreshed',
    State: { Message: 'Analytics snapshot refreshed', traceId: `00-${trace}-${'b'.repeat(16)}-01`, route: 'analytics_capture', outcome: 'deduplicated', source, snapshotDate: '2026-11-25', groupCount, elapsedMs, '{OriginalFormat}': '…' },
  })
}

describe('the checked-in plan', () => {
  it('is the Decision 18 shape, budgets, and fixture', () => {
    assert.deepEqual(planProblems(PLAN), [])
    assert.equal(PLAN.warmups, 10)
    assert.equal(PLAN.repetitions, 3)
    assert.equal(PLAN.requestsPerRepetition, 50)
    assert.deepEqual(PLAN.concurrency, [1, 5])
    assert.deepEqual(PLAN.fixture, { baseGroups: 1000, baseCopies: 5000, captureGroups: 5000, snapshots: 30 })
    const budgets = Object.fromEntries(PLAN.workloads.map((workload) => [workload.id, [workload.kind, workload.measure, workload.budgetMs, workload.expectStatus]]))
    assert.deepEqual(budgets, {
      'update-quantity': ['update-quantity', 'request', 600, 200],
      'create-one': ['create', 'request', 600, 201],
      delete: ['delete', 'request', 600, 204],
      'capture-5000': ['update-quantity', 'capture', 1500, 200],
      'dashboard-load': ['dashboard', 'request', 750, 200],
      'event-post': ['event', 'request', 50, 204],
    })
    assert.equal(PLAN.workloads.find((workload) => workload.id === 'capture-5000').groups, 'extension')
    assert.equal(requestCount(PLAN), 310)
    const captures = Object.fromEntries(PLAN.workloads.map((workload) => [workload.id, [workload.captureSources, workload.captureGroupCounts]]))
    assert.deepEqual(captures, {
      'update-quantity': [['collection_update'], [PLAN.fixture.baseGroups]],
      'create-one': [['collection_create'], undefined],
      delete: [['collection_delete'], undefined],
      'capture-5000': [['collection_update'], [PLAN.fixture.captureGroups]],
      'dashboard-load': [undefined, undefined],
      'event-post': [undefined, undefined],
    })
  })

  it('requires capture sources on mutations and forbids them on reads', () => {
    const workloads = [
      { id: 'u', kind: 'update-quantity', groups: 'base', quantity: 2, measure: 'request', expectStatus: 200, budgetMs: 1 },
      { id: 'c', kind: 'create', captureSources: ['analytics_page'], captureGroupCounts: [-1], measure: 'request', expectStatus: 201, budgetMs: 1 },
      { id: 'd', kind: 'dashboard', captureSources: ['collection_update'], measure: 'request', expectStatus: 200, budgetMs: 1 },
    ]
    const found = planProblems({ ...PLAN, workloads }).join('\n')
    assert.match(found, /workload u needs captureSources/u)
    assert.match(found, /workload c needs captureSources/u)
    assert.match(found, /workload c has captureGroupCounts/u)
    assert.match(found, /workload d does not change the collection/u)
  })

  it('reports plan problems', () => {
    const broken = {
      ...PLAN,
      concurrency: [5],
      fixture: { ...PLAN.fixture, captureGroups: 1000 },
      workloads: [
        { id: 'a', kind: 'dashboard', measure: 'capture', expectStatus: 200, budgetMs: 1 },
        { id: 'a', kind: 'nope', measure: 'request', expectStatus: 200, budgetMs: 0 },
        { id: 'b', kind: 'update-quantity', groups: 'other', measure: 'request', expectStatus: 200, budgetMs: 1 },
        { id: 'c', kind: 'delete', measure: 'request', expectStatus: 204, budgetMs: 1 },
      ],
    }
    const found = planProblems(broken).join('\n')
    for (const pattern of [/concurrency must/u, /captureGroups must exceed/u, /measures a capture/u, /repeated/u, /unknown kind nope/u, /positive integer budgetMs/u, /unknown group set other/u, /positive integer quantity/u, /create must run before it/u]) {
      assert.match(found, pattern)
    }
    const tooFew = { ...PLAN, fixture: { ...PLAN.fixture, baseGroups: 100 } }
    assert.match(planProblems(tooFew).join('\n'), /needs 310 distinct groups; the base set has 100/u)
    assert.deepEqual(orderProblems([{ kind: 'create' }, { kind: 'delete' }]), [])
    assert.equal(orderProblems([{ kind: 'delete' }, { kind: 'create' }]).length, 1)
  })

  it('reuses the collection client fixture as its base', () => {
    assert.equal(BASE_FIXTURE, join(repositoryRoot, 'scripts', 'perf', 'collection', 'fixture.sql'))
    assert.match(readFileSync(BASE_FIXTURE, 'utf8'), /1,000 groups of five/u)
  })
})

describe('arguments and the project refusal', () => {
  it('accepts only grimoire-validate, from --project and from the environment', () => {
    assert.equal(requirePerfProject('grimoire-validate', {}), 'grimoire-validate')
    assert.equal(requirePerfProject('grimoire-validate', { COMPOSE_PROJECT_NAME: 'grimoire-validate', GRIMOIRE_PROJECT: '' }), 'grimoire-validate')
    assert.throws(() => requirePerfProject('grimoire-app', {}), /Refusing Compose project "grimoire-app" from --project: the analytics performance client runs only against grimoire-validate/u)
    assert.throws(() => requirePerfProject('grimoire', {}), /runs only against grimoire-validate/u)
    assert.throws(() => requirePerfProject('grimoire-validate', { COMPOSE_PROJECT_NAME: 'grimoire-app' }), /from COMPOSE_PROJECT_NAME/u)
    assert.throws(() => requirePerfProject('grimoire-validate', { GRIMOIRE_PROJECT: 'grimoire-app' }), /from GRIMOIRE_PROJECT/u)
  })

  it('parses the defaults and refuses other origins, outputs, and workload selections', () => {
    const options = parse(['--out', '.tmp/perf/analytics/perf.json'])
    assert.equal(options.project, 'grimoire-validate')
    assert.equal(options.baseUrl, 'http://localhost:4110')
    assert.equal(options.out, join(repositoryRoot, '.tmp', 'perf', 'analytics', 'perf.json'))
    assert.deepEqual(options.workloads.map((workload) => workload.id), PLAN.workloads.map((workload) => workload.id))
    assert.deepEqual(parse(['--out', '.tmp/x.json', '--only', 'create-one,delete']).workloads.map((workload) => workload.id), ['create-one', 'delete'])
    assert.throws(() => parse(['--out', '.tmp/x.json', '--only', 'delete']), /create must run before it/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--only', 'nope']), /unknown workloads: nope/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--base-url', 'http://localhost:4100']), /grimoire-validate web origin/u)
    assert.throws(() => parse(['--out', 'perf.json']), /outside .*\.tmp/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--concurrency', '5']), /Unknown option/u)
    assert.throws(() => parse([]), /usage: perf\.mjs/u)
  })

  it('exits 64 before reaching Docker when the project, origin, or output is refused', () => {
    const script = join(ANALYTICS_PERF_DIRECTORY, 'perf.mjs')
    const stubDirectory = mkdtempSync(join(tmpdir(), 'analytics-perf-docker-'))
    const stub = join(stubDirectory, 'docker')
    writeFileSync(stub, '#!/bin/sh\necho "STUB DOCKER CALLED: $*" >&2\nexit 97\n')
    chmodSync(stub, 0o755)
    const env = { PATH: [stubDirectory, dirname(process.execPath)].join(delimiter) }
    try {
      for (const [args, extra, pattern] of [
        [['--out', '.tmp/x.json', '--project', 'grimoire-app'], {}, /Refusing Compose project "grimoire-app"/u],
        [['--out', '.tmp/x.json'], { GRIMOIRE_PROJECT: 'grimoire-app' }, /from GRIMOIRE_PROJECT/u],
        [['--out', '.tmp/x.json'], { COMPOSE_PROJECT_NAME: 'grimoire' }, /runs only against grimoire-validate/u],
        [['--out', '.tmp/x.json', '--base-url', 'http://localhost:4100'], {}, /grimoire-validate web origin/u],
        [['--out', 'x.json'], {}, /outside .*\.tmp/u],
        [[], {}, /usage: perf\.mjs/u],
      ]) {
        const result = spawnSync(process.execPath, [script, ...args], { cwd: repositoryRoot, env: { ...env, ...extra }, encoding: 'utf8' })
        assert.doesNotMatch(result.stderr, /STUB DOCKER CALLED/u)
        assert.equal(result.status, 64, result.stderr)
        assert.match(result.stderr, pattern)
      }
      const reached = spawnSync('docker', ['ps'], { env, encoding: 'utf8' })
      assert.equal(reached.status, 97)
    } finally {
      rmSync(stubDirectory, { recursive: true, force: true })
    }
  })
})

describe('request sources', () => {
  const dataset = () => ({ groups: { base: [uuid(1), uuid(2)], extension: [uuid(3)] }, created: [], fixture: SMALL.fixture })

  it('updates each group once and runs out loudly', () => {
    const data = dataset()
    const source = requestSource({ id: 'u', kind: 'update-quantity', groups: 'base', quantity: 6 }, data)
    assert.deepEqual(source.next(), { method: 'PATCH', path: `${COLLECTION_CARDS}/${uuid(1)}`, body: '{"card":{"quantity":6}}' })
    assert.equal(source.next().path, `${COLLECTION_CARDS}/${uuid(2)}`)
    assert.throws(() => source.next(), /ran out of base groups after 2/u)
    assert.equal(requestSource({ id: 'c', kind: 'update-quantity', groups: 'extension', quantity: 2 }, data).next().path, `${COLLECTION_CARDS}/${uuid(3)}`)
  })

  it('creates distinct groups whose ids delete then consumes', () => {
    const data = dataset()
    const creates = requestSource({ id: 'c', kind: 'create' }, data)
    const first = creates.next()
    const second = creates.next()
    assert.equal(first.method, 'POST')
    assert.equal(first.path, COLLECTION_CARDS)
    assert.notEqual(first.body, second.body)
    assert.equal(JSON.parse(first.body).card.set_code, 'APF')
    first.after({ status: 201, body: { data: { id: uuid(9) }, added_copy_ids: [uuid(9)], print_copy_count: null } })
    second.after({ status: 400, body: { type: 'validation' } })
    assert.deepEqual(data.created, [uuid(9)])
    const deletes = requestSource({ id: 'd', kind: 'delete' }, data)
    assert.deepEqual(deletes.next(), { method: 'DELETE', path: `${COLLECTION_CARDS}/${uuid(9)}`, body: null })
    assert.throws(() => deletes.next(), /ran out of created groups/u)
  })

  it('checks every dashboard answer and posts one valid product event', () => {
    const dashboard = requestSource({ id: 'd', kind: 'dashboard' }, dataset()).next()
    assert.equal(dashboard.path, DASHBOARD)
    assert.equal(dashboard.body, null)
    const good = { snapshotStatus: 'present', history: Array.from({ length: 4 }, () => ({})), latestSnapshot: { uniqueCards: 60 } }
    assert.equal(dashboard.check({ status: 200, body: good }), null)
    assert.match(dashboard.check({ status: 200, body: { ...good, snapshotStatus: 'captured' } }), /expected "present"/u)
    assert.equal(dashboardProblems({ ...good, history: [] }, SMALL.fixture).length, 1)
    assert.match(dashboardProblems({ ...good, latestSnapshot: { uniqueCards: 1 } }, SMALL.fixture)[0], /uniqueCards 1, expected 60/u)
    const event = requestSource({ id: 'e', kind: 'event' }, dataset()).next()
    assert.equal(event.path, EVENTS)
    assert.deepEqual(JSON.parse(event.body), PRODUCT_EVENT)
    assert.equal(PRODUCT_EVENT.eventName, 'value_surface_engaged')
    assert.equal(PRODUCT_EVENT.valueIntent, 'collection_overview')
  })
})

describe('capture evidence', () => {
  it('makes and reads W3C trace contexts', () => {
    const trace = newTrace()
    assert.match(trace.header, /^00-[0-9a-f]{32}-[0-9a-f]{16}-01$/u)
    assert.equal(traceOf(trace.header), trace.traceId)
    assert.equal(traceOf('analytics'), null)
    assert.equal(traceOf(null), null)
  })

  it('reads capture events from the JSON console log and skips everything else', () => {
    const text = [
      'not json',
      JSON.stringify({ Timestamp: '2026-11-25T10:00:00.000Z', EventId: 1000, State: {} }),
      logLine({ eventId: 2010, groupCount: '5000', elapsedMs: '812.25' }),
      `2026-11-25T10:00:00.5Z ${logLine({ eventId: 2012, elapsedMs: 3 })}`,
      '{ broken',
    ].join('\n')
    const events = parseCaptureEvents(text)
    assert.equal(events.length, 2)
    assert.deepEqual(events[0], { at: Date.parse('2026-11-25T10:00:00.123Z'), eventId: 2010, outcome: 'captured', trace: 'a'.repeat(32), source: 'collection_update', groupCount: 5000, elapsedMs: 812.25 })
    assert.equal(events[1].outcome, 'failed')
  })

  it('matches by trace, ignoring other users\' captures, and falls back to phase windows', () => {
    const t1 = '1'.repeat(32)
    const t2 = '2'.repeat(32)
    const windows = [
      { key: 'warmup', start: 0, end: 100, traces: new Set([t1]) },
      { key: '1:1', start: 200, end: 300, traces: new Set([t2]) },
    ]
    const traced = attributeCaptures(
      [
        { at: 50, trace: t1, outcome: 'captured' },
        { at: 250, trace: t2, outcome: 'deduplicated' },
        { at: 260, trace: 'f'.repeat(32), outcome: 'deduplicated' },
      ],
      windows,
    )
    assert.equal(traced.correlation, 'trace')
    assert.equal(traced.byWindow.get('warmup').length, 1)
    assert.equal(traced.byWindow.get('1:1').length, 1)
    assert.equal(traced.unattributed, 1)

    const timed = attributeCaptures(
      [
        { at: 105, trace: null, outcome: 'captured' },
        { at: 195, trace: null, outcome: 'captured' },
        { at: 150, trace: null, outcome: 'captured' },
      ],
      windows,
      { toleranceMs: 10 },
    )
    assert.equal(timed.correlation, 'time')
    assert.equal(timed.byWindow.get('warmup').length, 1)
    assert.equal(timed.byWindow.get('1:1').length, 1)
    assert.equal(timed.unattributed, 1)
    assert.equal(attributeCaptures([], windows).correlation, 'none')
  })

  it('is complete only with one completed capture per expected request and no failures', () => {
    const ok = summarizeCaptures(
      [
        { outcome: 'captured', source: 'collection_update', groupCount: 5000, elapsedMs: 10 },
        { outcome: 'deduplicated', source: 'collection_update', groupCount: 5000, elapsedMs: 30 },
      ],
      2,
    )
    assert.equal(ok.complete, true)
    assert.deepEqual(ok.outcomes, { captured: 1, deduplicated: 1 })
    assert.deepEqual(ok.groupCounts, [5000])
    assert.equal(ok.elapsed.p95, 30)
    assert.equal(summarizeCaptures([{ outcome: 'captured', elapsedMs: 1 }], 2).complete, false)
    const failed = summarizeCaptures([{ outcome: 'captured', elapsedMs: 1 }, { outcome: 'failed', elapsedMs: 1 }, { outcome: 'retry-enqueued', elapsedMs: 1 }], 1)
    assert.equal(failed.complete, false)
    assert.equal(failed.failures, 2)
    assert.equal(summarizeCaptures([], 0).complete, true)
    assert.equal(summarizeCaptures([{ outcome: 'captured', elapsedMs: 1 }], 0).complete, false)
  })

  it('is complete only when every capture carries an allowed source and group count', () => {
    const events = [
      { outcome: 'deduplicated', source: 'collection_update', groupCount: 5000, elapsedMs: 1 },
      { outcome: 'deduplicated', source: 'collection_update', groupCount: 5000, elapsedMs: 1 },
    ]
    const allowed = { sources: ['collection_update'], groupCounts: [5000] }
    assert.equal(summarizeCaptures(events, 2, allowed).complete, true)
    const wrongSize = summarizeCaptures([...events.slice(1), { ...events[0], groupCount: 1000 }], 2, allowed)
    assert.equal(wrongSize.complete, false)
    assert.deepEqual(wrongSize.unexpectedGroupCounts, [1000])
    const wrongSource = summarizeCaptures([...events.slice(1), { ...events[0], source: 'analytics_page' }], 2, allowed)
    assert.equal(wrongSource.complete, false)
    assert.deepEqual(wrongSource.unexpectedSources, ['analytics_page'])
    assert.equal(summarizeCaptures(events, 2, { sources: ['collection_update'] }).complete, true)
  })
})

describe('the measurement loop', () => {
  /**
   * A fake app answering every timed route and logging one capture per mutation, of
   * `groupCount` groups. With `clocks`, events carry its wall time; with `traced` false, they
   * carry no trace, as if the host had ignored the request's `traceparent`.
   */
  function fakeServer({ captureFor = () => ({ eventId: 2011 }), status = {}, groupCount = 60, clocks = null, traced = true } = {}) {
    const events = []
    const requests = []
    let inFlight = 0
    let peak = 0
    let next = 100
    let wall = 0
    const sendRequest = async (request) => {
      requests.push(request)
      inFlight += 1
      peak = Math.max(peak, inFlight)
      await new Promise((resolve) => setImmediate(resolve))
      inFlight -= 1
      const trace = traceOf(request.headers?.traceparent)
      const mutation = request.path.startsWith(COLLECTION_CARDS) && request.method !== 'GET'
      if (mutation) {
        const capture = captureFor(request)
        if (capture !== null) {
          events.push({
            at: clocks === null ? (wall += 1) : clocks.wallNow(),
            trace: traced ? trace : null,
            outcome: capture.eventId === 2012 ? 'failed' : 'deduplicated',
            source: capture.source ?? 'collection_update',
            groupCount: capture.groupCount ?? groupCount,
            elapsedMs: capture.elapsedMs ?? 20,
          })
        }
      }
      if (request.method === 'POST' && request.path === COLLECTION_CARDS) {
        const id = uuid((next += 1))
        return { status: status.create ?? 201, body: { data: { id }, added_copy_ids: [id], print_copy_count: null } }
      }
      if (request.method === 'DELETE') {
        return { status: 204, body: null }
      }
      if (request.path === DASHBOARD) {
        return { status: 200, body: { snapshotStatus: 'present', history: Array.from({ length: 4 }, () => ({})), latestSnapshot: { uniqueCards: 60 } } }
      }
      if (request.path === EVENTS) {
        return { status: 204, body: null }
      }
      return { status: 200, body: {} }
    }
    return { events, requests, send: sendRequest, peak: () => peak, readCaptures: async () => events }
  }

  const dataset = () => ({ groups: { base: Array.from({ length: 20 }, (_, index) => uuid(index + 1)), extension: Array.from({ length: 40 }, (_, index) => uuid(index + 1000)) }, created: [], fixture: SMALL.fixture })

  it('sends a fresh traceparent per timed request and records errors', async () => {
    const server = fakeServer()
    const workload = { id: 'u', kind: 'update-quantity', groups: 'base', quantity: 6, expectStatus: 200 }
    const source = requestSource(workload, dataset())
    const one = await timedRequest(workload, source, server.send, { now: fakeClocks().now })
    const two = await timedRequest(workload, source, server.send, { now: fakeClocks().now })
    assert.equal(one.error, null)
    assert.notEqual(one.trace, two.trace)
    assert.equal(traceOf(server.requests[0].headers.traceparent), one.trace)
    const refused = await timedRequest({ ...workload, expectStatus: 204 }, source, server.send, { now: fakeClocks().now })
    assert.equal(refused.error, 'HTTP 200')
    const thrown = await timedRequest(workload, { next: () => { throw new Error('empty') } }, server.send, { now: fakeClocks().now })
    assert.deepEqual([thrown.ms, thrown.error], [null, 'empty'])
  })

  it('runs a repetition on as many workers as its concurrency', async () => {
    const server = fakeServer()
    const workload = { id: 'e', kind: 'event', expectStatus: 204 }
    const { summary, traces } = await repetition(workload, requestSource(workload, dataset()), server.send, 10, 5, fakeClocks())
    assert.equal(summary.count, 10)
    assert.equal(summary.errors, 0)
    assert.equal(traces.size, 10)
    assert.equal(server.peak(), 5)
  })

  it('records each repetition\'s captures and judges a capture workload on their elapsed time', async () => {
    const server = fakeServer({ captureFor: () => ({ eventId: 2011, elapsedMs: 1200 }) })
    const workload = SMALL.workloads.find((candidate) => candidate.id === 'capture-5000')
    const record = await measureWorkload({ workload, dataset: dataset(), plan: SMALL, send: server.send, clocks: fakeClocks(), readCaptures: server.readCaptures })
    assert.equal(record.pass, true, JSON.stringify(record.captureProblems))
    assert.equal(record.captureCorrelation, 'trace')
    assert.deepEqual(record.c1P95s, [1200, 1200])
    assert.deepEqual(record.c1CaptureP95s, [1200, 1200])
    assert.equal(record.warmupCaptures.completed, 1)
    assert.equal(record.concurrency[2].repetitions[0].capture.completed, 3)
    assert.match(summaryLine(record), /capture c1 p95 1200 \| 1200; budget 1500 ms on the capture; errors 0; capture problems 0; pass/u)

    const slow = fakeServer({ captureFor: () => ({ eventId: 2011, elapsedMs: 1501 }) })
    const missed = await measureWorkload({ workload, dataset: dataset(), plan: SMALL, send: slow.send, clocks: fakeClocks(), readCaptures: slow.readCaptures })
    assert.equal(missed.pass, false)
    assert.equal(missed.errors, 0)
  })

  it('fails a mutation workload whose capture failed or never ran', async () => {
    let count = 0
    const server = fakeServer({ groupCount: 20, captureFor: () => ((count += 1) === 4 ? null : count === 6 ? { eventId: 2012 } : { eventId: 2011 }) })
    const workload = SMALL.workloads.find((candidate) => candidate.id === 'update-quantity')
    const record = await measureWorkload({ workload, dataset: dataset(), plan: SMALL, send: server.send, clocks: fakeClocks(), readCaptures: server.readCaptures })
    assert.equal(record.errors, 0)
    assert.equal(record.pass, false)
    assert.equal(record.captureProblems.length, 2)
  })

  it('fails a mutation workload whose captures name another source or size', async () => {
    const workload = SMALL.workloads.find((candidate) => candidate.id === 'capture-5000')
    const run = async (server) => measureWorkload({ workload, dataset: dataset(), plan: SMALL, send: server.send, clocks: fakeClocks(), readCaptures: server.readCaptures })
    const sized = await run(fakeServer({ groupCount: 20 }))
    assert.equal(sized.pass, false)
    assert.deepEqual(sized.expectedCaptureGroupCounts, [60])
    assert.match(sized.captureProblems[0], /unexpected 20/u)
    assert.deepEqual(sized.concurrency[1].repetitions[0].capture.unexpectedGroupCounts, [20])
    const sourced = await run(fakeServer({ captureFor: () => ({ eventId: 2011, source: 'analytics_page' }) }))
    assert.equal(sourced.pass, false)
    assert.match(sourced.captureProblems[0], /unexpected analytics_page/u)
  })

  it('passes a mutation workload only on trace-matched captures; time matches stay a diagnostic', async () => {
    const workload = SMALL.workloads.find((candidate) => candidate.id === 'capture-5000')
    const clocks = fakeClocks()
    const untraced = fakeServer({ traced: false, clocks })
    const record = await measureWorkload({ workload, dataset: dataset(), plan: SMALL, send: untraced.send, clocks, readCaptures: untraced.readCaptures })
    assert.equal(record.captureCorrelation, 'time')
    // Every capture fell in its window, and the elapsed times are recorded, but nothing passes.
    assert.equal(record.concurrency[1].repetitions[0].capture.completed, 3)
    assert.deepEqual(record.c1CaptureP95s, [20, 20])
    assert.equal(record.pass, false)
    assert.match(record.captureProblems.join('\n'), /matched by time, not by trace/u)

    const silent = fakeServer({ captureFor: () => null })
    const none = await measureWorkload({ workload, dataset: dataset(), plan: SMALL, send: silent.send, clocks: fakeClocks(), readCaptures: silent.readCaptures })
    assert.equal(none.captureCorrelation, 'none')
    assert.equal(none.pass, false)
    assert.match(none.captureProblems.join('\n'), /matched by none, not by trace/u)

    // A read with time-matched captures (another user's, say) is not judged on them.
    const readClocks = fakeClocks()
    const read = SMALL.workloads.find((candidate) => candidate.id === 'event-post')
    const busy = fakeServer({ clocks: readClocks })
    const readRecord = await measureWorkload({
      workload: read,
      dataset: dataset(),
      plan: SMALL,
      send: busy.send,
      clocks: readClocks,
      readCaptures: async () => [{ at: readClocks.wallNow() - 30, trace: null, outcome: 'deduplicated', source: 'collection_update', groupCount: 7, elapsedMs: 3 }],
    })
    assert.equal(readRecord.captureCorrelation, 'time')
    assert.deepEqual(readRecord.captureProblems, [])
    assert.equal(readRecord.pass, true)
  })

  it('fails a read whose request captured', async () => {
    const server = fakeServer()
    const workload = SMALL.workloads.find((candidate) => candidate.id === 'dashboard-load')
    const record = await measureWorkload({
      workload,
      dataset: dataset(),
      plan: SMALL,
      send: server.send,
      clocks: fakeClocks(),
      readCaptures: async () => [{ at: 0, trace: traceOf(server.requests.at(-1).headers.traceparent), outcome: 'captured', elapsedMs: 5 }],
    })
    assert.equal(record.pass, false)
    assert.equal(record.captureProblems.length, 1)
  })

  it('passes only complete, error-free repetitions within budget', () => {
    const plan = { repetitions: 2, requestsPerRepetition: 3 }
    const rep = (run, p95, extra = {}) => ({ run, count: 3, p95, errors: 0, capture: { complete: true, completed: 3, expected: 3, failures: 0, elapsed: { count: 3, p95: p95 / 2 } }, ...extra })
    const request = { measure: 'request', budgetMs: 100 }
    assert.equal(judge({ 1: { repetitions: [rep(1, 90), rep(2, 100)] }, 5: { repetitions: [rep(1, 900)] } }, request, plan).pass, true)
    assert.equal(judge({ 1: { repetitions: [rep(1, 90), rep(2, 101)] } }, request, plan).pass, false)
    assert.equal(judge({ 1: { repetitions: [rep(1, 90)] } }, request, plan).pass, false)
    assert.equal(judge({ 1: { repetitions: [rep(1, 90), rep(2, 90, { count: 2 })] } }, request, plan).pass, false)
    assert.equal(judge({ 1: { repetitions: [rep(1, 90), rep(2, 90)] }, 5: { repetitions: [rep(1, 90, { errors: 1 })] } }, request, plan).pass, false)
    const capture = { measure: 'capture', budgetMs: 100 }
    assert.deepEqual(judge({ 1: { repetitions: [rep(1, 190), rep(2, 200)] } }, capture, plan).c1P95s, [95, 100])
    assert.equal(judge({ 1: { repetitions: [rep(1, 190), rep(2, 200)] } }, capture, plan).pass, true)
    assert.equal(overallPass({ limited: true, workloads: [{ pass: true }] }), true)
    assert.equal(overallPass({ limited: false, workloads: [{ pass: true }] }), false)
    assert.equal(overallPass({ limited: true, workloads: [] }), false)
  })
})

describe('the run lifecycle', () => {
  const CLEANED = { cards: 160, collection_value_snapshots: 4, product_events: 9, retry_jobs: 1 }
  const NOTHING_LEFT = { cards: 0, snapshots: 0, positions: 0, productEvents: 0, retryJobs: 0 }

  /**
   * A fake app and database that keep one owner's groups, snapshots, and events. `leftAfter`
   * is what the count query finds once the cleanup ran.
   */
  function fakeStack({ email = EMAIL, grantCode = 0, failOn = null, startCounts = [0, 0, 0, 0, 0], leftAfter = [0, 0, 0, 0, 0] } = {}) {
    const db = { counts: [...startCounts], scripts: [], grants: [] }
    const groups = []
    let nextId = 1
    const addGroups = (count, copies) => {
      for (let index = 0; index < count; index += 1) {
        groups.push({ id: uuid((nextId += 1)), copy_count: copies })
      }
    }
    const events = []
    const sql = ({ script, readOnly }) => {
      db.scripts.push({ script, readOnly })
      if (script.startsWith('SELECT (SELECT count(*) FROM cards')) {
        return `${db.counts.join(' ')}\n`
      }
      if (script.startsWith('SELECT email')) {
        return `${email}\n`
      }
      if (script.includes('Synthetic performance owner')) {
        addGroups(SMALL.fixture.baseGroups, 5)
        db.counts[0] = SMALL.fixture.baseCopies
        return `${String(SMALL.fixture.baseCopies)}\n`
      }
      if (script.includes("notes = 'analytics perf'")) {
        const extra = SMALL.fixture.captureGroups - SMALL.fixture.baseGroups
        assert.match(script, new RegExp(`LIMIT ${String(extra)} / 2`, 'u'))
        db.counts[1] = 0
        addGroups(extra, 1)
        return `${String(extra)}\n`
      }
      if (script.includes('history')) {
        assert.match(script, new RegExp(`generate_series\\(1, ${String(SMALL.fixture.snapshots - 1)}\\)`, 'u'))
        db.counts[1] = SMALL.fixture.snapshots
        db.counts[2] = SMALL.fixture.snapshots * SMALL.fixture.captureGroups
        return ''
      }
      if (script.startsWith('WITH removed')) {
        db.counts = [...leftAfter]
        return 'cards 160\ncollection_value_snapshots 4\nproduct_events 9\nretry_jobs 1\n'
      }
      throw new Error(`unexpected script: ${script.slice(0, 80)}`)
    }
    const send = async (request) => {
      if (failOn !== null && request.path.startsWith(failOn)) {
        throw new Error('boom')
      }
      const trace = traceOf(request.headers?.traceparent)
      if (request.method === 'GET') {
        return { status: 200, body: { data: groups } }
      }
      if (request.path === DASHBOARD) {
        db.counts[1] = Math.max(db.counts[1], 1)
        return { status: 200, body: { snapshotStatus: db.counts[1] > 1 ? 'present' : 'captured', history: Array.from({ length: db.counts[1] }, () => ({})), latestSnapshot: { uniqueCards: groups.length } } }
      }
      if (request.path === EVENTS) {
        return { status: 204, body: null }
      }
      // The subscriber captures after the mutation commits, so the group count includes it.
      const capture = (source) => {
        if (trace !== null) {
          events.push({ at: 0, trace, outcome: 'deduplicated', source, groupCount: groups.length, elapsedMs: 10 })
        }
      }
      if (request.method === 'POST') {
        const id = uuid((nextId += 1))
        groups.push({ id, copy_count: 1 })
        capture('collection_create')
        return { status: 201, body: { data: { id }, added_copy_ids: [id], print_copy_count: null } }
      }
      if (request.method === 'DELETE') {
        groups.splice(groups.findIndex((group) => request.path.endsWith(group.id)), 1)
        capture('collection_delete')
        return { status: 204, body: null }
      }
      // A quantity update can move the group's representative copy, so its listed id changes.
      const updated = groups.find((group) => request.path.endsWith(group.id))
      if (updated !== undefined) {
        updated.id = uuid((nextId += 1))
      }
      capture('collection_update')
      return { status: 200, body: {} }
    }
    const grantPremium = (address) => {
      db.grants.push(address)
      return grantCode
    }
    const fixtures = {
      base: readFileSync(BASE_FIXTURE, 'utf8'),
      extension: readFileSync(join(ANALYTICS_PERF_DIRECTORY, 'extension.sql'), 'utf8'),
      history: readFileSync(join(ANALYTICS_PERF_DIRECTORY, 'history.sql'), 'utf8'),
    }
    return { db, fixtures, deps: { send, sql, grantPremium, readCaptures: async () => events, clocks: fakeClocks() } }
  }

  it('seeds, measures every workload in order, and deletes the owner\'s rows', async () => {
    const stack = fakeStack()
    const report = { workloads: [] }
    const seen = []
    const state = createState()
    await runAnalyticsPerf({ plan: SMALL, workloads: SMALL.workloads, ownerId: OWNER, ownerEmail: EMAIL, fixtures: stack.fixtures, deps: stack.deps, state, report, onRecord: (record) => seen.push(record.id) })
    assert.deepEqual(seen, SMALL.workloads.map((workload) => workload.id))
    assert.ok(report.workloads.every((workload) => workload.pass), JSON.stringify(report.workloads.map((workload) => [workload.id, workload.captureProblems, workload.errors])))
    assert.ok(report.workloads.slice(0, 4).every((workload) => workload.captureCorrelation === 'trace'))
    assert.deepEqual(report.fixture, { baseGroups: 20, baseCopies: 100, captureGroups: 60, snapshots: 4, positions: 240, premium: true })
    assert.deepEqual(stack.db.grants, [EMAIL])
    assert.deepEqual(report.cleanup, { removed: CLEANED, remaining: NOTHING_LEFT })
    assert.equal(cleanupFailed(state), false)
    // The cleanup is followed by a read-only recount.
    const last = stack.db.scripts.at(-1)
    assert.ok(last.script.startsWith('SELECT (SELECT count(*) FROM cards'))
    assert.equal(last.readOnly, true)
    // Every script is scoped to the owner, and the counts and email reads are read-only.
    for (const { script, readOnly } of stack.db.scripts) {
      assert.match(script, /'00000000-0000-4000-8000-000000000007'/u)
      assert.doesNotMatch(script, /:'owner'|:extension_groups|:history_days/u)
      if (script.startsWith('SELECT')) {
        assert.equal(readOnly, true)
      }
    }
    // The extension removes create's leftovers and the stale snapshots before it inserts.
    const extension = stack.db.scripts.find(({ script }) => script.includes("notes = 'analytics perf'")).script
    assert.ok(extension.indexOf("set_code = 'APF'") < extension.indexOf('INSERT INTO cards'))
    assert.ok(extension.indexOf('DELETE FROM collection_value_snapshots') < extension.indexOf('INSERT INTO cards'))
  })

  it('grants premium only when a dashboard workload runs, and only to the exact address sign-in created', async () => {
    const mutations = fakeStack()
    await runAnalyticsPerf({ plan: SMALL, workloads: SMALL.workloads.slice(0, 3), ownerId: OWNER, ownerEmail: EMAIL, fixtures: mutations.fixtures, deps: mutations.deps, report: { workloads: [] } })
    assert.deepEqual(mutations.db.grants, [])

    // A different analytics-perf address is still not this run's user.
    for (const [email, ownerEmail] of [
      ['analytics-perf-other-1@example.test', EMAIL],
      [EMAIL, undefined],
      [EMAIL.toUpperCase(), EMAIL],
    ]) {
      const stranger = fakeStack({ email })
      const report = { workloads: [] }
      await assert.rejects(
        runAnalyticsPerf({ plan: SMALL, workloads: SMALL.workloads, ownerId: OWNER, ownerEmail, fixtures: stranger.fixtures, deps: stranger.deps, report }),
        /not the user this run signed in/u,
      )
      assert.deepEqual(stranger.db.grants, [])
      assert.equal(report.cleanup.removed.cards, 160)
    }

    const refused = fakeStack({ grantCode: 2 })
    await assert.rejects(runAnalyticsPerf({ plan: SMALL, workloads: SMALL.workloads, ownerId: OWNER, ownerEmail: EMAIL, fixtures: refused.fixtures, deps: refused.deps, report: { workloads: [] } }), /grant-analytics exited 2/u)
  })

  it('refuses an owner id that is not a UUID before building any SQL', async () => {
    for (const ownerId of ["x' OR true --", '', null, `${OWNER}'`]) {
      const stack = fakeStack()
      const report = { workloads: [] }
      await assert.rejects(runAnalyticsPerf({ plan: SMALL, workloads: SMALL.workloads, ownerId, ownerEmail: EMAIL, fixtures: stack.fixtures, deps: stack.deps, report }), /is not a UUID/u)
      assert.deepEqual(stack.db.scripts, [])
    }
    assert.equal(ownerLiteral(OWNER.toUpperCase()), `'${OWNER.toUpperCase()}'`)
  })

  it('refuses an owner that already holds rows, and still deletes after a failed workload', async () => {
    const used = fakeStack({ startCounts: [0, 0, 0, 0, 1] })
    await assert.rejects(runAnalyticsPerf({ plan: SMALL, workloads: SMALL.workloads, ownerId: OWNER, ownerEmail: EMAIL, fixtures: used.fixtures, deps: used.deps, report: { workloads: [] } }), /already holds rows/u)

    const failing = fakeStack({ failOn: DASHBOARD })
    const report = { workloads: [] }
    await assert.rejects(runAnalyticsPerf({ plan: SMALL, workloads: SMALL.workloads, ownerId: OWNER, ownerEmail: EMAIL, fixtures: failing.fixtures, deps: failing.deps, report }), /boom/u)
    assert.deepEqual(report.workloads.map((workload) => workload.id), ['update-quantity', 'create-one', 'delete', 'capture-5000'])
    assert.equal(report.cleanup.removed.cards, 160)
  })

  it('reports rows the cleanup left behind as a failed cleanup', async () => {
    const stack = fakeStack({ leftAfter: [0, 0, 0, 0, 1] })
    const state = createState()
    const report = { workloads: [] }
    await runAnalyticsPerf({ plan: SMALL, workloads: SMALL.workloads.slice(5), ownerId: OWNER, ownerEmail: EMAIL, fixtures: stack.fixtures, deps: stack.deps, state, report })
    assert.deepEqual(report.cleanup.remaining, { ...NOTHING_LEFT, retryJobs: 1 })
    assert.equal(cleanupFailed(state), true)
  })

  it('keeps the fixture when asked, and cleans up once', async () => {
    const stack = fakeStack()
    const report = { workloads: [] }
    const state = createState()
    await runAnalyticsPerf({ plan: SMALL, workloads: SMALL.workloads.slice(4), ownerId: OWNER, ownerEmail: EMAIL, fixtures: stack.fixtures, deps: stack.deps, keepFixture: true, state, report })
    assert.equal(report.fixtureKept, true)
    assert.equal(report.cleanup, null)
    assert.equal(stack.db.scripts.some(({ script }) => script.startsWith('WITH removed')), false)
    cleanupOwner(stack.deps.sql, state)
    cleanupOwner(stack.deps.sql, state)
    assert.equal(stack.db.scripts.filter(({ script }) => script.startsWith('WITH removed')).length, 1)
    const broken = { ...createState(), owner: OWNER }
    cleanupOwner(() => {
      throw new Error('psql failed')
    }, broken)
    assert.equal(cleanupFailed(broken), true)
  })
})

describe('the SQL', () => {
  it('fills only the named placeholders', () => {
    const filled = fillScript("SELECT :'owner'::uuid, :history_days, x::integer, :extension_groups / 2", "'o'", { history_days: 29, extension_groups: 4000 })
    assert.equal(filled, "SELECT 'o'::uuid, 29, x::integer, 4000 / 2")
    assert.throws(() => fillScript(':history_days', "'o'", { history_days: -1 }), /non-negative integer/u)
  })

  it('reads and deletes only the owner\'s rows and retry jobs', () => {
    const owner = `'${OWNER}'`
    assert.deepEqual(parseOwnerCounts('1 2 3 4 5\n'), { cards: 1, snapshots: 2, positions: 3, productEvents: 4, retryJobs: 5 })
    assert.throws(() => parseOwnerCounts('1 2 3 4'), /Unexpected owner counts/u)
    const counts = ownerCountsScript(OWNER)
    assert.doesNotMatch(counts, /\b(INSERT|UPDATE|DELETE)\b/u)
    assert.match(counts, new RegExp(`FROM grimoire_operations\\.jobs WHERE kind = 'analytics\\.snapshot_capture' AND unique_key LIKE '${OWNER}:%'`, 'u'))
    const cleanup = cleanupScript(OWNER)
    assert.equal(cleanup.match(/DELETE FROM/gu).length, 4)
    assert.equal(cleanup.match(new RegExp(`WHERE user_id = ${owner}`, 'gu')).length, 3)
    assert.match(cleanup, new RegExp(`DELETE FROM grimoire_operations\\.jobs WHERE kind = 'analytics\\.snapshot_capture' AND unique_key LIKE '${OWNER}:%' AND state <> 'executing'`, 'u'))
    // The partition is written lowercase, so an uppercase id still finds it.
    assert.match(cleanupScript(OWNER.toUpperCase()), new RegExp(`LIKE '${OWNER}:%'`, 'u'))
    assert.throws(() => cleanupScript("x'; DROP TABLE cards; --"), /is not a UUID/u)
    assert.throws(() => ownerCountsScript('nope'), /is not a UUID/u)
  })

  it('writes only the owner\'s rows and never changes the schema', () => {
    for (const name of ['extension.sql', 'history.sql']) {
      const sql = readFileSync(join(ANALYTICS_PERF_DIRECTORY, name), 'utf8').replace(/--.*$/gmu, '')
      assert.doesNotMatch(sql, /\b(DROP|TRUNCATE|ALTER|GRANT|CREATE|DELETE)\b/iu, name)
      assert.match(sql, /:'owner'::uuid/u, name)
      if (name === 'history.sql') {
        assert.match(sql, /^BEGIN;$[\s\S]*^COMMIT;$/mu)
        assert.match(sql, /abs\(hashtext\([^)]*\)::bigint\)/u)
      }
      for (const statement of sql.split(';').filter((text) => /\b(INSERT|UPDATE)\b/iu.test(text))) {
        assert.match(statement, /:'owner'::uuid/u, `${name}: ${statement.slice(0, 60)}`)
      }
    }
  })
})

describe('the session', () => {
  /** A fake sign-in flow that answers `userId` from the magic-link consume. */
  function fakeAuth(userId) {
    const calls = []
    let email = null
    let signedIn = false
    const json = (status, body, cookie) => new Response(JSON.stringify(body), { status, headers: cookie ? { 'Set-Cookie': cookie } : {} })
    const fetchImpl = async (url, init = {}) => {
      const { pathname } = new URL(url)
      calls.push(`${init.method ?? 'GET'} ${pathname}`)
      if (pathname === '/app-api/account/antiforgery') {
        return json(200, { headerName: 'X-XSRF-TOKEN', token: signedIn ? 'user-token' : 'anonymous-token' }, 'grimoire_antiforgery=a; path=/')
      }
      if (pathname === '/app-api/account/access-requests') {
        email = JSON.parse(init.body).email
        return new Response(null, { status: 202 })
      }
      if (pathname === '/dev/mailbox') {
        return json(200, { messages: [{ to: email, text: `open /users/log-in/${'a'.repeat(43)}` }] })
      }
      if (pathname === '/app-api/account/magic-links/consume') {
        signedIn = true
        return json(200, { userId }, 'grimoire_session=s; path=/')
      }
      return json(404, null)
    }
    return { calls, fetchImpl, email: () => email }
  }

  it('returns the exact address it signed in with and a UUID user id', async () => {
    const auth = fakeAuth(OWNER)
    const session = await signIn({ baseUrl: 'http://localhost:4110', fetchImpl: auth.fetchImpl, pollMs: 1 })
    assert.equal(session.email, auth.email())
    assert.match(session.email, /^analytics-perf-[0-9a-z]+-[0-9a-f]{8}@example\.test$/u)
    assert.equal(session.userId, OWNER)
    assert.deepEqual(session.antiforgery, { headerName: 'X-XSRF-TOKEN', token: 'user-token' })
    for (const bad of ["x' OR true --", 42, null]) {
      await assert.rejects(signIn({ baseUrl: 'http://localhost:4110', fetchImpl: fakeAuth(bad).fetchImpl, pollMs: 1 }), /the user id is not a UUID/u)
    }
    await assert.rejects(signIn({ baseUrl: 'http://localhost:4100', fetchImpl: auth.fetchImpl }), /grimoire-validate web origin/u)
  })

  it('signs in as analytics-perf and sends the trace with the protection headers', async () => {
    assert.equal(SESSION_LABEL, 'analytics-perf')
    const calls = []
    const session = {
      origin: 'http://localhost:4110',
      userId: OWNER,
      antiforgery: { headerName: 'X-XSRF-TOKEN', token: 'user-token' },
      jar: { header: () => 'grimoire_session=s', store: () => {} },
      fetchImpl: async (url, init) => {
        calls.push({ url: String(url), ...init })
        return init.method === 'POST' ? new Response(null, { status: 204 }) : new Response('{"data":[]}', { status: 200 })
      },
    }
    assert.deepEqual(await send(session, { method: 'POST', path: EVENTS, body: '{}', headers: { traceparent: 't' } }), { status: 204, body: null })
    assert.equal(calls[0].headers.traceparent, 't')
    assert.equal(calls[0].headers['X-Grimoire-Expected-User'], OWNER)
    assert.equal(calls[0].headers['X-XSRF-TOKEN'], 'user-token')
    assert.equal(calls[0].headers['Content-Type'], 'application/json')
    assert.equal(calls[0].redirect, 'manual')
    assert.deepEqual(await send(session, { method: 'GET', path: COLLECTION_CARDS }), { status: 200, body: { data: [] } })
    assert.equal(calls[1].headers['X-XSRF-TOKEN'], undefined)
  })
})
