// node:test coverage of the deck performance client. Nothing here reaches Docker or a stack:
// the sign-in and request paths run against a fake fetch, the workloads against a fake send,
// and the CLI refusals in a child process whose PATH holds no docker.
import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, realpathSync, rmSync, symlinkSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { delimiter, dirname, join } from 'node:path'
import { describe, it } from 'node:test'

import { repositoryRoot } from '../../stack/stack.mjs'
import { requireTmpOut } from '../lib/cli.mjs'
import { TWO_CPUS, TWO_GIB, limitProblems } from '../lib/limits.mjs'
import {
  buildLists,
  deckListText,
  fixtureDecks,
  fixtureQuery,
  isSafeName,
  lineCount,
  namesNeeded,
  parseNames,
  previewProblems,
  workspaceProblems,
} from './lib/fixture.mjs'
import { DECKS_PERF_DIRECTORY, loadJson, parseOptions, planProblems, requestCount, requirePerfProject, WORKLOAD_KINDS } from './lib/plan.mjs'
import { cleanupAfterSignal, cleanupDecks, cleanupFailed, createState, runDeckPerf } from './lib/run.mjs'
import { EXPECTED_USER_HEADER, requestHeaders, send, signIn } from './lib/session.mjs'
import { judge, measureWorkload, overallPass, redactPath, requestSource, summaryLine, workloadRecord } from './lib/workloads.mjs'

const PLAN = loadJson(join(DECKS_PERF_DIRECTORY, 'workloads.json'))
const ORIGIN = 'http://localhost:4110'
const uuid = (n) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`

/** Names like the fixture query returns: three commanders and enough cards, all distinct. */
function fakeNames(cards = namesNeeded(PLAN.fixture).cards) {
  return {
    commanders: ['Alpha Commander', 'Beta Commander', 'Gamma Commander'],
    cards: Array.from({ length: cards }, (_, index) => `Card ${String(index).padStart(4, '0')}`),
  }
}

function resolvedPreview(list, overrides = {}) {
  const rows = [list.commander, ...list.cards].map((name, index) => ({ lineNumber: index + 1, name, status: 'resolved' }))
  return { complete: true, rows, issues: [], deckFingerprint: 'deck-fp', previewFingerprint: 'preview-fp', ...overrides }
}

function workspaceFor(list, overrides = {}) {
  return {
    deck: { id: uuid(1) },
    deckFingerprint: 'deck-fp',
    catalogState: 'available',
    entries: list.cards.map((name, index) => ({ id: uuid(100 + index), section: 'mainboard', quantity: 1, card: { name } })),
    commanders: [{ id: uuid(99), card: { name: list.commander } }],
    ...overrides,
  }
}


/** `parseOptions` resolving relative `--out` paths from the repository root, wherever the tests run. */
function parse(argv, env) {
  return parseOptions(argv, env, { cwd: repositoryRoot })
}

describe('arguments and the project refusal', () => {
  it('accepts only grimoire-validate, from --project and from the environment', () => {
    assert.equal(requirePerfProject('grimoire-validate', {}), 'grimoire-validate')
    assert.equal(requirePerfProject('grimoire-validate', { COMPOSE_PROJECT_NAME: 'grimoire-validate', GRIMOIRE_PROJECT: '' }), 'grimoire-validate')
    assert.throws(() => requirePerfProject('grimoire-app', {}), /Refusing Compose project "grimoire-app" from --project/u)
    assert.throws(() => requirePerfProject('grimoire', {}), /runs only against grimoire-validate/u)
    assert.throws(() => requirePerfProject('other', {}), /runs only against grimoire-validate/u)
    assert.throws(() => requirePerfProject('grimoire-validate', { COMPOSE_PROJECT_NAME: 'grimoire-app' }), /from COMPOSE_PROJECT_NAME/u)
    assert.throws(() => requirePerfProject('grimoire-validate', { GRIMOIRE_PROJECT: 'grimoire-app' }), /from GRIMOIRE_PROJECT/u)
  })

  it('parses the defaults and refuses other projects, origins, and workloads', () => {
    const options = parse(['--out', '.tmp/perf/decks/perf.json'], {})
    assert.equal(options.project, 'grimoire-validate')
    assert.equal(options.baseUrl, ORIGIN)
    assert.deepEqual(
      options.workloads.map((workload) => workload.id),
      PLAN.workloads.map((workload) => workload.id),
    )
    assert.equal(options.allowUnlimited, false)
    assert.equal(options.keepFixture, false)
    assert.deepEqual(
      parse(['--out', '.tmp/x.json', '--only', 'entry-change,workspace-read', '--keep-fixture'], {}).workloads.map((workload) => workload.id),
      ['workspace-read', 'entry-change'],
    )
    assert.throws(() => parse([], {}), /usage/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--project', 'grimoire-app'], {}), /Refusing Compose project/u)
    assert.throws(() => parse(['--out', '.tmp/x.json'], { COMPOSE_PROJECT_NAME: 'grimoire-app' }), /Refusing Compose project/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--base-url', 'http://localhost:4100'], {}), /grimoire-validate web origin/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--only', 'nope'], {}), /unknown workloads: nope/u)
    assert.throws(() => parse(['--out', '.tmp/x.json', '--concurrency', '5'], {}), /Unknown option/u)
  })

  it('writes its report only inside the repository\'s ignored .tmp/ directory', () => {
    assert.equal(parse(['--out', '.tmp/perf/decks/perf.json'], {}).out, join(repositoryRoot, '.tmp', 'perf', 'decks', 'perf.json'))
    for (const out of ['perf.json', '.tmp', '.tmp/../perf.json', 'scripts/perf/decks/perf.json', join(tmpdir(), 'perf.json'), '../.tmp/perf.json']) {
      assert.throws(() => parse(['--out', out], {}), /outside .*\.tmp; reports go under the ignored \.tmp\/ directory/u, out)
    }
  })

  it('follows symbolic links when it checks --out', () => {
    const root = realpathSync(mkdtempSync(join(tmpdir(), 'decks-perf-out-')))
    const elsewhere = mkdtempSync(join(tmpdir(), 'decks-perf-elsewhere-'))
    try {
      mkdirSync(join(root, '.tmp', 'perf'), { recursive: true })
      symlinkSync(elsewhere, join(root, '.tmp', 'escape'))
      assert.equal(requireTmpOut('.tmp/perf/new/perf.json', { root, cwd: root }), join(root, '.tmp', 'perf', 'new', 'perf.json'))
      assert.equal(requireTmpOut(join(root, '.tmp', 'missing', 'perf.json'), { root }), join(root, '.tmp', 'missing', 'perf.json'))
      assert.throws(() => requireTmpOut('.tmp/escape/perf.json', { root, cwd: root }), /resolves to .*, outside/u)
      // A .tmp that is itself a link is followed on both sides.
      const linked = realpathSync(mkdtempSync(join(tmpdir(), 'decks-perf-linked-')))
      symlinkSync(join(root, '.tmp'), join(linked, '.tmp'))
      assert.equal(requireTmpOut('.tmp/perf/perf.json', { root: linked, cwd: linked }), join(linked, '.tmp', 'perf', 'perf.json'))
      rmSync(linked, { recursive: true, force: true })
    } finally {
      rmSync(root, { recursive: true, force: true })
      rmSync(elsewhere, { recursive: true, force: true })
    }
  })

  it('exits 64 before reaching Docker when the project or origin is refused', () => {
    const script = join(DECKS_PERF_DIRECTORY, 'perf.mjs')
    // A stub docker first on PATH fails loudly, so a regressed guard fails here, never at a stack.
    const stubDirectory = mkdtempSync(join(tmpdir(), 'decks-perf-docker-'))
    const stub = join(stubDirectory, 'docker')
    writeFileSync(stub, '#!/bin/sh\necho "STUB DOCKER CALLED: $*" >&2\nexit 97\n')
    chmodSync(stub, 0o755)
    const env = { PATH: [stubDirectory, dirname(process.execPath)].join(delimiter) }
    try {
      for (const [args, extra, pattern] of [
        [['--out', '.tmp/x.json', '--project', 'grimoire-app'], {}, /Refusing Compose project "grimoire-app"/u],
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
      // The stub is reachable: without the refusal, the container lookup would hit it.
      const reached = spawnSync('docker', ['ps'], { env, encoding: 'utf8' })
      assert.equal(reached.status, 97)
      assert.match(reached.stderr, /STUB DOCKER CALLED: ps/u)
    } finally {
      rmSync(stubDirectory, { recursive: true, force: true })
    }
  })
})

describe('the checked-in plan', () => {
  it('is the Decision 16 shape and budgets', () => {
    assert.deepEqual(planProblems(PLAN), [])
    assert.equal(PLAN.warmups, 5)
    assert.equal(PLAN.repetitions, 3)
    assert.equal(PLAN.requestsPerRepetition, 20)
    assert.deepEqual(PLAN.concurrency, [1])
    assert.equal(requestCount(PLAN), 65)
    assert.deepEqual(PLAN.fixture, { workspaceEntries: 100, shortListLines: 100, longListLines: 1000 })
    assert.deepEqual(
      PLAN.workloads.map(({ id, kind, list, expectStatus, budgetMs }) => [id, kind, list ?? null, expectStatus, budgetMs]),
      [
        ['workspace-read', 'workspace-read', null, 200, 300],
        ['preview-100', 'preview', 'short', 200, 500],
        ['preview-1000', 'preview', 'long', 200, 2000],
        ['apply-replace-all-100', 'apply', null, 200, 750],
        ['entry-change', 'entry-quantity', null, 200, 200],
      ],
    )
    for (const workload of PLAN.workloads) {
      assert.ok(WORKLOAD_KINDS.has(workload.kind), workload.id)
    }
  })

  it('reports plan problems', () => {
    const problems = planProblems({ ...PLAN, concurrency: [1, 5], workloads: [{ id: 'a', kind: 'nope', budgetMs: 0 }, { id: 'a', kind: 'preview', list: 'mid', budgetMs: 1, expectStatus: 200 }] })
    assert.ok(problems.some((problem) => problem.startsWith('concurrency must be [1]')))
    assert.ok(problems.some((problem) => problem.includes('unknown kind nope')))
    assert.ok(problems.some((problem) => problem.includes('positive integer budgetMs')))
    assert.ok(problems.some((problem) => problem.includes('expectStatus')))
    assert.ok(problems.some((problem) => problem.includes('repeated')))
    assert.ok(problems.some((problem) => problem.includes('unknown list mid')))
    assert.ok(planProblems({ ...PLAN, workloads: [] }).includes('the plan has no workloads'))
    const fixture = planProblems({ ...PLAN, fixture: { workspaceEntries: 0, shortListLines: 2.5, longListLines: '1000' } })
    assert.deepEqual(
      fixture.filter((problem) => problem.startsWith('fixture.')),
      ['fixture.workspaceEntries must be a positive integer', 'fixture.shortListLines must be a positive integer', 'fixture.longListLines must be a positive integer'],
    )
    assert.ok(planProblems({ ...PLAN, fixture: undefined }).includes('fixture.longListLines must be a positive integer'))
  })
})

describe('fixture generation', () => {
  it('fills the read-only query limits from the plan', () => {
    assert.deepEqual(namesNeeded(PLAN.fixture), { commanders: 3, cards: 997 })
    const query = fixtureQuery(PLAN.fixture)
    assert.match(query, /LIMIT 3\)/u)
    assert.match(query, /LIMIT 997\)/u)
    assert.doesNotMatch(query, /:commander_limit|:card_limit/u)
    assert.doesNotMatch(query, /\b(INSERT|UPDATE|DELETE|ALTER|CREATE|DROP|TRUNCATE)\b/u)
    assert.throws(() => namesNeeded({ ...PLAN.fixture, longListLines: 1001 }), /parser limit/u)
    assert.throws(() => namesNeeded({ ...PLAN.fixture, shortListLines: 3 }), /header lines/u)
  })

  it('builds Commander-shaped lists of exactly the planned line counts', () => {
    const lists = buildLists(fakeNames(), PLAN.fixture)
    assert.equal(lineCount(lists.shortA.text), 100)
    assert.equal(lineCount(lists.shortB.text), 100)
    assert.equal(lineCount(lists.long.text), 1000)
    assert.equal(lists.workspace.cards.length, 100)
    assert.equal(lineCount(lists.workspace.text), 103)
    assert.ok(!lists.long.text.endsWith('\n'))
    assert.deepEqual(lists.shortA.text.split('\n').slice(0, 4), ['Commander', '1 Beta Commander', 'Deck', '1 Card 0100'])
    assert.equal(lists.long.commander, 'Alpha Commander')
    assert.equal(lists.workspace.commander, 'Alpha Commander')
    // The two apply lists share nothing, so each apply replaces the whole deck.
    const a = new Set([lists.shortA.commander, ...lists.shortA.cards])
    assert.ok([lists.shortB.commander, ...lists.shortB.cards].every((name) => !a.has(name)))
    assert.ok(lists.workspace.cards.every((name) => !a.has(name)))
    assert.throws(() => buildLists(fakeNames(996), PLAN.fixture), /Not enough names/u)
  })

  it('checks the query output and refuses names the parser would not read back', () => {
    const names = fakeNames()
    assert.deepEqual(parseNames(`${JSON.stringify(names)}\n`, PLAN.fixture), names)
    assert.throws(() => parseNames('', PLAN.fixture), /printed 0 lines/u)
    assert.throws(() => parseNames(JSON.stringify({ ...names, commanders: ['One'] }), PLAN.fixture), /offers 1 commanders/u)
    assert.throws(() => parseNames(JSON.stringify({ ...names, cards: names.cards.slice(1) }), PLAN.fixture), /offers 996 cards/u)
    assert.throws(() => parseNames(JSON.stringify({ ...names, cards: ['Fire // Ice', ...names.cards] }), PLAN.fixture), /would not read back/u)
    assert.throws(() => parseNames(JSON.stringify({ ...names, cards: ['card 0000', ...names.cards] }), PLAN.fixture), /twice/u)
    for (const name of ['Sol Ring', "Akroma's Will", 'Atraxa, Praetors Voice', 'Wear-Tear']) {
      assert.ok(isSafeName(name), name)
    }
    for (const name of ['Fire // Ice', 'Card (SET) 1', 'Thing [Ramp]', 'X Marks the Spot', ' Lead', 'Trail ', 'Two  Spaces', '#Hash', '1 Quantity', 'Café']) {
      assert.ok(!isSafeName(name), name)
    }
    assert.throws(() => deckListText('Fire // Ice', []), /not a fixture-safe/u)
  })

  it('makes three Commander decks and checks their workspaces and previews', () => {
    const lists = buildLists(fakeNames(), PLAN.fixture)
    const decks = fixtureDecks(lists, 'Perf test')
    assert.deepEqual(
      decks.map(({ role, body }) => [role, body.name, body.format, body.importText === (role === 'apply' ? lists.shortA.text : lists.workspace.text)]),
      [
        ['workspace', 'Perf test workspace', 'commander', true],
        ['entries', 'Perf test entries', 'commander', true],
        ['apply', 'Perf test apply', 'commander', true],
      ],
    )
    assert.deepEqual(workspaceProblems(workspaceFor(lists.workspace), lists.workspace), [])
    assert.equal(workspaceProblems(workspaceFor(lists.workspace, { catalogState: 'absent', entries: [], commanders: [] }), lists.workspace).length, 3)
    assert.deepEqual(previewProblems(resolvedPreview(lists.long), lists.long), [])
    const broken = resolvedPreview(lists.shortA, { complete: false, issues: [{ severity: 'error', code: 'too_many_lines' }], previewFingerprint: '' })
    broken.rows[2].status = 'ambiguous'
    const problems = previewProblems(broken, lists.shortA)
    assert.equal(problems.length, 4)
    assert.ok(problems.some((problem) => problem.includes('Card 0101: ambiguous')))
  })
})

describe('workload construction', () => {
  const lists = buildLists(fakeNames(), PLAN.fixture)
  const dataset = { decks: { workspace: uuid(1), entries: uuid(2), apply: uuid(3) }, entryIds: [uuid(10), uuid(11), uuid(12)], lists }
  const workload = (id) => PLAN.workloads.find((candidate) => candidate.id === id)
  const noSend = async () => assert.fail('no untimed request expected')

  it('reads the workspace deck and previews both lists against it', async () => {
    assert.deepEqual(await requestSource(workload('workspace-read'), dataset, noSend).next(), { method: 'GET', path: `/app-api/decks/${uuid(1)}`, body: null })
    const short = await requestSource(workload('preview-100'), dataset, noSend).next()
    assert.equal(short.path, `/app-api/decks/${uuid(1)}/import/preview`)
    assert.deepEqual(JSON.parse(short.body), { mode: 'replace_all', text: lists.shortA.text })
    assert.equal(short.check({ status: 200, body: resolvedPreview(lists.shortA) }), null)
    assert.match(short.check({ status: 200, body: resolvedPreview(lists.shortA, { complete: false }) }), /incomplete/u)
    const long = await requestSource(workload('preview-1000'), dataset, noSend).next()
    assert.equal(JSON.parse(long.body).text, lists.long.text)
  })

  it('previews untimed before each apply and alternates the two short lists', async () => {
    const untimed = []
    const fakeSend = async (request) => {
      untimed.push(request)
      const text = JSON.parse(request.body).text
      const list = text === lists.shortB.text ? lists.shortB : lists.shortA
      return { status: 200, body: resolvedPreview(list, { deckFingerprint: `deck-${String(untimed.length)}`, previewFingerprint: `preview-${String(untimed.length)}` }) }
    }
    const source = requestSource(workload('apply-replace-all-100'), dataset, fakeSend)
    const first = await source.next()
    first.after({ status: 200, body: {} })
    const second = await source.next()
    assert.deepEqual(
      untimed.map((request) => [request.method, request.path, JSON.parse(request.body).text === lists.shortB.text ? 'B' : 'A']),
      [
        ['POST', `/app-api/decks/${uuid(3)}/import/preview`, 'B'],
        ['POST', `/app-api/decks/${uuid(3)}/import/preview`, 'A'],
      ],
    )
    assert.equal(first.path, `/app-api/decks/${uuid(3)}/import/apply`)
    assert.deepEqual(JSON.parse(first.body), { mode: 'replace_all', text: lists.shortB.text, deckFingerprint: 'deck-1', previewFingerprint: 'preview-1' })
    assert.equal(JSON.parse(second.body).text, lists.shortA.text)
    const failing = requestSource(workload('apply-replace-all-100'), dataset, async () => ({ status: 409, body: null }))
    await assert.rejects(failing.next(), /untimed preview before apply failed: HTTP 409/u)
  })

  it('moves to the other list only after a 200 apply, so a failed apply is retried', async () => {
    const applyStatuses = [409, 200, 500, 200, 200]
    const applied = []
    const fakeSend = async (request) => {
      const text = JSON.parse(request.body).text
      const list = text === lists.shortB.text ? lists.shortB : lists.shortA
      if (request.path.endsWith('/preview')) {
        return { status: 200, body: resolvedPreview(list) }
      }
      applied.push(list === lists.shortB ? 'B' : 'A')
      return { status: applyStatuses[applied.length - 1], body: {} }
    }
    const record = await measureWorkload({
      workload: workload('apply-replace-all-100'),
      dataset,
      plan: { ...PLAN, warmups: 0, repetitions: 1, requestsPerRepetition: 5 },
      send: fakeSend,
      now: () => 0,
    })
    assert.deepEqual(applied, ['B', 'B', 'A', 'A', 'B'])
    assert.equal(record.errors, 2)
  })

  it('changes one entry per request, 2 on the first pass and 1 on the next', async () => {
    const source = requestSource(workload('entry-change'), dataset, noSend)
    const requests = []
    for (let index = 0; index < 4; index += 1) {
      requests.push(await source.next())
    }
    assert.deepEqual(
      requests.map((request) => [request.method, request.path, JSON.parse(request.body).quantity]),
      [
        ['PATCH', `/app-api/decks/${uuid(2)}/entries/${uuid(10)}`, 2],
        ['PATCH', `/app-api/decks/${uuid(2)}/entries/${uuid(11)}`, 2],
        ['PATCH', `/app-api/decks/${uuid(2)}/entries/${uuid(12)}`, 2],
        ['PATCH', `/app-api/decks/${uuid(2)}/entries/${uuid(10)}`, 1],
      ],
    )
    assert.throws(() => requestSource(workload('entry-change'), { ...dataset, entryIds: [] }, noSend), /entry ids/u)
    assert.throws(() => requestSource({ id: 'z', kind: 'nope' }, dataset, noSend), /Unknown workload kind/u)
  })
})

describe('measurement and result shaping', () => {
  const lists = buildLists(fakeNames(), PLAN.fixture)
  const dataset = { decks: { workspace: uuid(1), entries: uuid(2), apply: uuid(3) }, entryIds: [uuid(10)], lists }

  /** A clock that advances `step` ms per read, so every timed request takes `step`. */
  function fakeClock(step) {
    let now = 0
    return () => {
      now += step
      return now
    }
  }

  it('times warm-ups apart from the repetitions and judges every repetition', async () => {
    let calls = 0
    const fakeSend = async () => {
      calls += 1
      return { status: 200, body: {} }
    }
    const workload = PLAN.workloads[0]
    const record = await measureWorkload({ workload, dataset, plan: PLAN, send: fakeSend, now: fakeClock(10) })
    assert.equal(calls, requestCount(PLAN))
    assert.equal(record.id, 'workspace-read')
    assert.equal(record.budgetMs, 300)
    assert.deepEqual(Object.keys(record.concurrency), ['1'])
    const reps = record.concurrency[1].repetitions
    assert.deepEqual(reps.map((rep) => [rep.run, rep.count, rep.p95, rep.errors]), [
      [1, 20, 10, 0],
      [2, 20, 10, 0],
      [3, 20, 10, 0],
    ])
    assert.deepEqual(record.c1P95s, [10, 10, 10])
    assert.equal(record.pass, true)
    assert.match(summaryLine(record), /^workspace-read: c1 p50\/p95\/p99 10\/10\/10 \| 10\/10\/10 \| 10\/10\/10; budget 300 ms; errors 0; pass$/u)
  })

  it('counts wrong statuses, failed checks, thrown sends, and failed untimed steps as errors', async () => {
    const statuses = [200, 409, 200]
    let index = 0
    const record = await measureWorkload({
      workload: { id: 'w', kind: 'workspace-read', expectStatus: 200, budgetMs: 300 },
      dataset,
      plan: { ...PLAN, warmups: 0, repetitions: 1, requestsPerRepetition: 3 },
      send: async () => ({ status: statuses[index++], body: {} }),
      now: fakeClock(1),
    })
    assert.equal(record.errors, 1)
    assert.equal(record.pass, false)
    assert.deepEqual(record.concurrency[1].repetitions[0].errorSamples, [{ method: 'GET', path: '/app-api/decks/<id>', status: 409, error: 'HTTP 409' }])

    const preview = await measureWorkload({
      workload: PLAN.workloads[1],
      dataset,
      plan: { ...PLAN, warmups: 0, repetitions: 1, requestsPerRepetition: 2 },
      send: async () => ({ status: 200, body: resolvedPreview(lists.shortA, { complete: false }) }),
      now: fakeClock(1),
    })
    assert.equal(preview.errors, 2)

    const thrown = await measureWorkload({
      workload: PLAN.workloads[0],
      dataset,
      plan: { ...PLAN, warmups: 0, repetitions: 1, requestsPerRepetition: 1 },
      send: async () => {
        throw new Error('fetch failed', { cause: { code: 'ECONNREFUSED' } })
      },
      now: fakeClock(1),
    })
    assert.equal(thrown.concurrency[1].repetitions[0].errorSamples[0].error, 'ECONNREFUSED')

    const apply = await measureWorkload({
      workload: PLAN.workloads[3],
      dataset,
      plan: { ...PLAN, warmups: 0, repetitions: 1, requestsPerRepetition: 2 },
      send: async () => ({ status: 503, body: null }),
      now: fakeClock(1),
    })
    const rep = apply.concurrency[1].repetitions[0]
    assert.equal(rep.count, 0)
    assert.equal(rep.errors, 2)
    assert.equal(rep.errorSamples[0].path, null)
    assert.equal(apply.pass, false)
  })

  it('keeps the untimed preview out of apply samples and throughput', async () => {
    let clock = 0
    const fakeSend = async (request) => {
      if (request.path.endsWith('/preview')) {
        // Only the untimed preview takes time.
        clock += 1000
        const text = JSON.parse(request.body).text
        return { status: 200, body: resolvedPreview(text === lists.shortB.text ? lists.shortB : lists.shortA) }
      }
      return { status: 200, body: {} }
    }
    const record = await measureWorkload({
      workload: PLAN.workloads[3],
      dataset,
      plan: { ...PLAN, warmups: 1, repetitions: 1, requestsPerRepetition: 20 },
      send: fakeSend,
      now: () => clock,
    })
    const rep = record.concurrency[1].repetitions[0]
    assert.equal(clock, 21_000)
    assert.deepEqual([rep.count, rep.max, rep.p95, rep.errors], [20, 0, 0, 0])
    assert.equal(rep.durationSeconds, 0)
    assert.equal(rep.requestsPerSecond, null)

    let timedClock = 0
    const timedSend = async (request) => {
      if (request.path.endsWith('/preview')) {
        timedClock += 1000
        const text = JSON.parse(request.body).text
        return { status: 200, body: resolvedPreview(text === lists.shortB.text ? lists.shortB : lists.shortA) }
      }
      timedClock += 25
      return { status: 200, body: {} }
    }
    const timed = await measureWorkload({
      workload: PLAN.workloads[3],
      dataset,
      plan: { ...PLAN, warmups: 0, repetitions: 1, requestsPerRepetition: 20 },
      send: timedSend,
      now: () => timedClock,
    })
    const timedRep = timed.concurrency[1].repetitions[0]
    assert.deepEqual([timedRep.p50, timedRep.p95, timedRep.max], [25, 25, 25])
    assert.equal(timedRep.durationSeconds, 0.5)
    assert.equal(timedRep.requestsPerSecond, 40)
  })

  it('passes only when every repetition is complete, within budget, and error-free', () => {
    const rep = (p95, errors = 0, count = 20) => ({ p95, errors, count })
    const workload = { id: 'w', kind: 'preview', list: 'short', expectStatus: 200, budgetMs: 500 }
    assert.equal(judge({ 1: { repetitions: [rep(100), rep(500), rep(499)] } }, workload, PLAN).pass, true)
    assert.equal(judge({ 1: { repetitions: [rep(100), rep(501), rep(499)] } }, workload, PLAN).pass, false)
    assert.equal(judge({ 1: { repetitions: [rep(100), rep(100)] } }, workload, PLAN).pass, false)
    assert.equal(judge({ 1: { repetitions: [rep(100), rep(100), rep(100, 0, 19)] } }, workload, PLAN).pass, false)
    assert.equal(judge({ 1: { repetitions: [rep(100), rep(100), rep(100, 1)] } }, workload, PLAN).pass, false)
    assert.equal(judge({ 1: { repetitions: [rep(null, 1, 0), rep(100), rep(100)] } }, workload, PLAN).c1WorstP95, 100)
    const record = workloadRecord(workload, { 1: { repetitions: [rep(100), rep(200), rep(300)] } }, PLAN)
    assert.deepEqual(
      { ...record, concurrency: undefined },
      { id: 'w', kind: 'preview', list: 'short', expectStatus: 200, budgetMs: 500, c1P95s: [100, 200, 300], c1WorstP95: 300, errors: 0, pass: true, concurrency: undefined },
    )
    assert.equal(overallPass({ limited: true, workloads: [record] }), true)
    assert.equal(overallPass({ limited: false, workloads: [record] }), false)
    assert.equal(overallPass({ limited: true, workloads: [] }), false)
    assert.equal(redactPath(`/app-api/decks/${uuid(5)}/entries/${uuid(6)}`), '/app-api/decks/<id>/entries/<id>')
  })

  it('requires the container limits the collection client requires', () => {
    assert.deepEqual(limitProblems([{ name: 'web', nanoCpus: TWO_CPUS, memoryBytes: TWO_GIB, memorySwapBytes: TWO_GIB }]), [])
    assert.equal(limitProblems([{ name: 'db', nanoCpus: 0, memoryBytes: 0, memorySwapBytes: 0 }]).length, 3)
  })
})

describe('the run lifecycle', () => {
  const lists = buildLists(fakeNames(), PLAN.fixture)
  const smallPlan = { ...PLAN, warmups: 1, repetitions: 1, requestsPerRepetition: 2 }

  /** Reads a fixture list back into `{ commander, cards }`, as the app's import would. */
  function parseList(text) {
    const lines = text.split('\n')
    return { commander: lines[1].slice(2), cards: lines.slice(3).map((line) => line.slice(2)) }
  }

  /**
   * A fake deck app. `fail(request, call)` may return a response to answer instead, where
   * `call` counts requests of the same method and path shape.
   */
  function fakeDeckApp(fail = () => null) {
    const calls = []
    const counts = new Map()
    let next = 1
    const send = async (request) => {
      calls.push(request)
      const shape = `${request.method} ${redactPath(request.path)}`
      counts.set(shape, (counts.get(shape) ?? 0) + 1)
      const failure = fail(request, counts.get(shape))
      if (failure) {
        if (failure instanceof Error) {
          throw failure
        }
        return failure
      }
      if (shape === 'GET /app-api/decks') {
        return { status: 200, body: { decks: [] } }
      }
      if (shape === 'POST /app-api/decks') {
        const list = parseList(JSON.parse(request.body).importText)
        const id = uuid(next++)
        return { status: 201, body: workspaceFor(list, { deck: { id } }) }
      }
      if (shape.endsWith('/import/preview')) {
        return { status: 200, body: resolvedPreview(parseList(JSON.parse(request.body).text)) }
      }
      if (request.method === 'DELETE') {
        return { status: 204, body: null }
      }
      return { status: 200, body: {} }
    }
    return { calls, send, deleted: () => calls.filter((call) => call.method === 'DELETE').map((call) => call.path) }
  }

  it('creates and checks the fixture, runs every workload, and deletes every deck', async () => {
    const app = fakeDeckApp()
    const state = createState()
    const report = { limited: true, workloads: [] }
    const seen = []
    await runDeckPerf({ plan: smallPlan, workloads: PLAN.workloads, lists, send: app.send, now: () => 0, label: 'Perf test', state, report, onRecord: (record) => seen.push(record.id) })
    assert.deepEqual(seen, PLAN.workloads.map((workload) => workload.id))
    assert.deepEqual(report.fixture, {
      workspaceDeck: { commanders: 1, entries: 100 },
      lists: { workspace: { lines: 103, cards: 101 }, shortA: { lines: 100, cards: 98 }, shortB: { lines: 100, cards: 98 }, long: { lines: 1000, cards: 998 } },
    })
    assert.equal(overallPass(report), true)
    assert.deepEqual(app.deleted(), [uuid(1), uuid(2), uuid(3)].map((id) => `/app-api/decks/${id}`))
    assert.deepEqual(report.cleanup, [
      { role: 'workspace', status: 204, deleted: true },
      { role: 'entries', status: 204, deleted: true },
      { role: 'apply', status: 204, deleted: true },
    ])
    assert.equal(report.fixtureKept, false)
    assert.equal(cleanupFailed(state), false)
    assert.deepEqual(state.decks, {})
  })

  it('still deletes every recorded deck when the second create fails', async () => {
    const app = fakeDeckApp((request, call) => (request.method === 'POST' && request.path === '/app-api/decks' && call === 2 ? { status: 500, body: { type: 'urn:test:boom' } } : null))
    const state = createState()
    await assert.rejects(
      runDeckPerf({ plan: smallPlan, workloads: PLAN.workloads, lists, send: app.send, now: () => 0, label: 'Perf test', state, report: { workloads: [] } }),
      /Creating the entries deck answered 500 "urn:test:boom"/u,
    )
    assert.deepEqual(app.deleted(), [`/app-api/decks/${uuid(1)}`])
    assert.deepEqual(state.cleanup, [{ role: 'workspace', status: 204, deleted: true }])
  })

  it('still deletes every recorded deck when a workload fails', async () => {
    const app = fakeDeckApp()
    const state = createState()
    let reads = 0
    const now = () => {
      reads += 1
      if (reads > 3) {
        throw new Error('clock failed mid-workload')
      }
      return 0
    }
    const report = { workloads: [] }
    await assert.rejects(runDeckPerf({ plan: smallPlan, workloads: PLAN.workloads, lists, send: app.send, now, label: 'Perf test', state, report }), /clock failed mid-workload/u)
    assert.deepEqual(app.deleted(), [uuid(1), uuid(2), uuid(3)].map((id) => `/app-api/decks/${id}`))
    assert.equal(report.cleanup.length, 3)
  })

  it('records failed deletes and keeps the fixture when asked', async () => {
    const app = fakeDeckApp((request) => {
      if (request.method !== 'DELETE') {
        return null
      }
      return request.path.endsWith(uuid(2)) ? { status: 500, body: null } : request.path.endsWith(uuid(3)) ? new Error('socket hang up') : null
    })
    const state = createState()
    const report = { workloads: [] }
    await runDeckPerf({ plan: smallPlan, workloads: [], lists, send: app.send, now: () => 0, label: 'Perf test', state, report })
    assert.deepEqual(report.cleanup, [
      { role: 'workspace', status: 204, deleted: true },
      { role: 'entries', status: 500, deleted: false },
      { role: 'apply', status: null, deleted: false, error: 'socket hang up' },
    ])
    assert.equal(cleanupFailed(state), true)

    const kept = fakeDeckApp()
    const keptState = createState()
    const keptReport = { workloads: [] }
    await runDeckPerf({ plan: smallPlan, workloads: [], lists, send: kept.send, now: () => 0, label: 'Perf test', keepFixture: true, state: keptState, report: keptReport })
    assert.deepEqual(kept.deleted(), [])
    assert.equal(keptReport.fixtureKept, true)
    assert.deepEqual(Object.keys(keptState.decks), ['workspace', 'entries', 'apply'])
  })

  it('lets a signal handler delete what is left without deleting a deck twice', async () => {
    let release
    const held = new Promise((resolve) => {
      release = resolve
    })
    const deletes = []
    const send = async (request) => {
      deletes.push(request.path)
      if (request.path.endsWith(uuid(1))) {
        await held
      }
      return { status: 204, body: null }
    }
    const state = createState()
    state.decks = { workspace: uuid(1), entries: uuid(2), apply: uuid(3) }
    const runCleanup = cleanupDecks(send, state)
    await new Promise((resolve) => setImmediate(resolve))
    // The run's own cleanup is waiting on the first delete when the signal arrives.
    const signalCleanup = cleanupAfterSignal(send, state)
    await new Promise((resolve) => setImmediate(resolve))
    release()
    await Promise.all([runCleanup, signalCleanup])
    assert.deepEqual([...deletes].sort(), [uuid(1), uuid(2), uuid(3)].map((id) => `/app-api/decks/${id}`).sort())
    assert.equal(state.cleanup.length, 3)
    assert.ok(state.cleanup.every((result) => result.deleted))
    assert.equal(state.inFlight.size, 0)
  })
})

describe('session and antiforgery handling', () => {
  /** A fake app: two antiforgery tokens (anonymous, then user-bound), a mailbox, and a consume. */
  function fakeApp() {
    const calls = []
    let signedIn = false
    let email = null
    const json = (status, body, cookies = []) => {
      const headers = new Headers({ 'content-type': 'application/json' })
      for (const cookie of cookies) {
        headers.append('set-cookie', cookie)
      }
      return new Response(body === null ? null : JSON.stringify(body), { status, headers })
    }
    const fetchImpl = async (url, init = {}) => {
      const { pathname } = new URL(url)
      const method = init.method ?? 'GET'
      calls.push({ method, pathname, headers: { ...init.headers }, body: init.body === undefined ? undefined : String(init.body), redirect: init.redirect })
      if (pathname === '/app-api/account/antiforgery') {
        return json(200, { headerName: 'X-XSRF-TOKEN', token: signedIn ? 'user-token' : 'anonymous-token' }, signedIn ? [] : ['grimoire_antiforgery=cookie-token; path=/; httponly'])
      }
      if (pathname === '/app-api/account/access-requests') {
        email = JSON.parse(init.body).email
        return json(202, {})
      }
      if (pathname === '/dev/mailbox') {
        return json(200, { messages: [{ to: email, text: `Open ${ORIGIN}/users/log-in/${'a'.repeat(43)} to sign in.` }] })
      }
      if (pathname === '/app-api/account/magic-links/consume') {
        signedIn = true
        return json(200, { userId: uuid(7) }, ['grimoire_session=session-value; path=/; httponly'])
      }
      if (pathname.startsWith('/app-api/decks')) {
        return method === 'DELETE' ? new Response(null, { status: 204 }) : json(200, { decks: [] })
      }
      return json(404, null)
    }
    return { calls, fetchImpl }
  }

  it('signs in, then replaces the anonymous antiforgery token with the user-bound one', async () => {
    const app = fakeApp()
    const session = await signIn({ baseUrl: ORIGIN, fetchImpl: app.fetchImpl, pollMs: 1 })
    assert.equal(session.userId, uuid(7))
    // No sign-in request follows a redirect.
    assert.deepEqual(
      app.calls.filter((call) => call.redirect !== 'manual').map((call) => `${call.method} ${call.pathname}`),
      [],
    )
    assert.deepEqual(session.antiforgery, { headerName: 'X-XSRF-TOKEN', token: 'user-token' })
    assert.deepEqual(
      app.calls.map((call) => `${call.method} ${call.pathname}`),
      ['GET /app-api/account/antiforgery', 'POST /app-api/account/access-requests', 'GET /dev/mailbox', 'POST /app-api/account/magic-links/consume', 'GET /app-api/account/antiforgery'],
    )
    const consume = app.calls[3]
    assert.equal(consume.headers['X-XSRF-TOKEN'], 'anonymous-token')
    assert.deepEqual(JSON.parse(consume.body), { token: 'a'.repeat(43), remember: false })
    assert.match(app.calls[4].headers.Cookie, /grimoire_session=session-value/u)
    assert.match(JSON.parse(app.calls[1].body).email, /^decks-perf-.+@example\.test$/u)
    await assert.rejects(signIn({ baseUrl: 'http://localhost:4100', fetchImpl: app.fetchImpl }), /grimoire-validate web origin/u)
  })

  it('sends cookies always and both protection headers only on unsafe methods', async () => {
    const app = fakeApp()
    const session = await signIn({ baseUrl: ORIGIN, fetchImpl: app.fetchImpl, pollMs: 1 })
    const read = await send(session, { method: 'GET', path: '/app-api/decks' })
    assert.deepEqual(read, { status: 200, body: { decks: [] } })
    const get = app.calls.at(-1)
    assert.equal(get.headers[EXPECTED_USER_HEADER], undefined)
    assert.equal(get.headers['X-XSRF-TOKEN'], undefined)
    assert.match(get.headers.Cookie, /grimoire_antiforgery=cookie-token/u)
    assert.match(get.headers.Cookie, /grimoire_session=session-value/u)

    const removed = await send(session, { method: 'DELETE', path: `/app-api/decks/${uuid(1)}` })
    assert.deepEqual(removed, { status: 204, body: null })
    const unsafe = app.calls.at(-1)
    assert.equal(unsafe.headers[EXPECTED_USER_HEADER], uuid(7))
    assert.equal(unsafe.headers['X-XSRF-TOKEN'], 'user-token')
    assert.equal(unsafe.headers['Content-Type'], undefined)

    await send(session, { method: 'PATCH', path: `/app-api/decks/${uuid(1)}/entries/${uuid(2)}`, body: '{"quantity":2}' })
    assert.equal(app.calls.at(-1).headers['Content-Type'], 'application/json')
    assert.deepEqual(Object.keys(requestHeaders(session, 'post')).sort(), ['Accept', 'Cookie', EXPECTED_USER_HEADER, 'X-XSRF-TOKEN'].sort())
  })
})

describe('the fixture query file', () => {
  it('only reads', () => {
    const sql = readFileSync(join(DECKS_PERF_DIRECTORY, 'fixture.sql'), 'utf8').replace(/--.*$/gmu, '')
    assert.doesNotMatch(sql, /\b(INSERT|UPDATE|DELETE|ALTER|CREATE|DROP|TRUNCATE|GRANT)\b/iu)
    assert.match(sql, /:commander_limit/u)
    assert.match(sql, /:card_limit/u)
  })
})
