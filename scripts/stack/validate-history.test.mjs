// Tests for the validate run history. Every test works in a scratch directory: none touches the
// default history, .tmp/validate, .tmp/e2e, or Docker, because test:scripts runs inside a live
// gate's stack lane.
import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { basename, dirname, join, resolve } from 'node:path'
import { describe, test } from 'node:test'
import { fileURLToPath, pathToFileURL } from 'node:url'

import {
  BASELINE_RUNS,
  COLLECTION_REGRESSION_SECONDS,
  HISTORY_FILE_NAME,
  HISTORY_FILE_VARIABLE,
  INTEGRATION_ASSEMBLY,
  MAX_WARNING_LINES,
  MESSAGE_LENGTH,
  MINIMUM_BASELINE_RUNS,
  MINIMUM_COMPARED_STEP_SECONDS,
  NORMAL_LOAD_FACTOR,
  REGRESSION_FACTOR,
  REGRESSION_SECONDS,
  TRIM_ABOVE_LINES,
  TRIM_TO_LINES,
  appendRecord,
  baseline,
  buildRecord,
  buildReport,
  collectionKey,
  collectionWeights,
  firstMessageLine,
  flakyTests,
  historyFilePath,
  isNormalLoad,
  isRegression,
  main,
  parseArguments,
  parseHistory,
  parsePlaywrightReport,
  parseXunitReports,
  prefixSeconds,
  readHistory,
  recordRun,
  regressions,
  renderCollectionWeights,
  renderReport,
  repeatedFailures,
  runOutcome,
  runRecord,
  scrubPaths,
  startRunTracking,
  trimHistory,
  warningLines,
} from './validate-history.mjs'

const scriptDirectory = dirname(fileURLToPath(import.meta.url))
const repositoryRoot = resolve(scriptDirectory, '..', '..')
const historyScript = join(scriptDirectory, 'validate-history.mjs')
const stackScript = join(scriptDirectory, 'stack.mjs')
// A repository root for the fixtures; the scrubbing tests never depend on the real checkout's path.
const ROOT = '/Users/someone/repos/grimoire'

function scratch(t) {
  const directory = mkdtempSync(join(tmpdir(), 'grimoire-validate-history-'))
  t.after(() => rmSync(directory, { recursive: true, force: true }))
  return directory
}

const at = (seconds) => new Date(Date.UTC(2026, 11, 3, 14, 0, 0) + seconds * 1000).toISOString()

const INTEGRATION_REPORT = `<?xml version="1.0" encoding="utf-8"?><assemblies schema-version="3">
<assembly name="${ROOT}/tests/Grimoire.Server.IntegrationTests/bin/Release/net11.0/Grimoire.Server.IntegrationTests.dll"
  start-rtf="2026-12-03T08:00:00.0000000-06:00" total="6" passed="3" failed="2" skipped="0" not-run="1" time="120.5">
  <collection name="accounts-postgresql" total="3" passed="1" failed="2" skipped="0" time="95.25">
    <test name="Grimoire.Server.IntegrationTests.Accounts.A.Signs" result="Pass" time="40" type="Grimoire.Server.IntegrationTests.Accounts.A" method="Signs"
      start-rtf="${at(5)}" finish-rtf="${at(45)}" source-file="${ROOT}/tests/A.cs" />
    <test name="Grimoire.Server.IntegrationTests.Accounts.A.Fails" result="Fail" time="30" type="Grimoire.Server.IntegrationTests.Accounts.A" method="Fails"
      start-rtf="${at(45)}" finish-rtf="${at(75)}"><failure exception-type="Xunit.Sdk.EqualException"><message><![CDATA[Assert.Equal() Failure at ${ROOT}/tests/Grimoire.Server.IntegrationTests/Accounts/A.cs:line 12 and /Users/other/.nuget/x.dll
Expected: 1]]></message><stack-trace><![CDATA[at A.Fails() in ${ROOT}/tests/A.cs:line 12]]></stack-trace></failure></test>
    <test name="Grimoire.Server.IntegrationTests.Accounts.A.Escaped" result="Fail" time="25" type="Grimoire.Server.IntegrationTests.Accounts.A" method="Escaped"
      start-rtf="${at(75)}" finish-rtf="${at(100)}"><failure><message>Expected &quot;a&quot; &amp; got &lt;b&gt; from /home/runner/work/x.cs</message></failure></test>
  </collection>
  <collection name="Test collection for Grimoire.Server.IntegrationTests.Decks.DeckTransportContractTests (id: 0a1b2c3d)" total="2" passed="2" failed="0" skipped="0" time="12">
    <test name="t1" result="Pass" time="6" start-rtf="${at(20)}" finish-rtf="${at(26)}" />
    <test name="t2" result="Pass" time="6" start-rtf="${at(26)}" finish-rtf="${at(32)}" />
  </collection>
  <collection name="quick-postgresql" total="1" passed="0" failed="0" skipped="0" time="2">
    <test name="t3" result="NotRun" time="0" start-rtf="${at(110)}" finish-rtf="${at(110.5)}" />
  </collection>
  <collection name="no-tests" total="0" passed="0" failed="0" skipped="0" time="0" />
</assembly></assemblies>`

function otherAssemblyReport(count = 12) {
  const collections = Array.from(
    { length: count },
    (_, index) => `<collection name="Test collection for Grimoire.Server.Tests.C${index} (id: ff${index})" total="1" passed="1" failed="0" skipped="0" time="${index + 1}">
    <test name="Grimoire.Server.Tests.C${index}.T" result="Pass" time="${index + 1}" start-rtf="${at(index)}" finish-rtf="${at(index + 1)}" /></collection>`,
  )
  return `<assemblies><assembly name="C:\\build\\Grimoire.Server.Tests.dll" start-rtf="${at(0)}" total="${count}" passed="${count}" failed="0" skipped="0" not-run="0" time="13">${collections.join('')}</assembly></assemblies>`
}

const PLAYWRIGHT_REPORT = {
  config: {},
  stats: { startTime: at(0), duration: 90_000, expected: 2, unexpected: 1, flaky: 1, skipped: 1 },
  errors: [],
  suites: [
    {
      title: 'decks.e2e.ts',
      file: 'decks.e2e.ts',
      line: 0,
      column: 0,
      specs: [
        {
          title: 'opens a deck',
          file: 'decks.e2e.ts',
          line: 12,
          tests: [
            { projectName: 'mobile-390', status: 'expected', results: [{ status: 'passed', duration: 4000, retry: 0, errors: [] }] },
            { projectName: 'desktop-1440', status: 'expected', results: [{ status: 'passed', duration: 3000, retry: 0, errors: [] }] },
          ],
        },
      ],
      suites: [
        {
          title: 'editing',
          file: 'decks.e2e.ts',
          specs: [
            {
              title: 'saves',
              file: 'decks.e2e.ts',
              line: 40,
              tests: [
                {
                  projectName: 'desktop-1440',
                  status: 'unexpected',
                  results: [
                    {
                      status: 'failed',
                      duration: 30000,
                      retry: 0,
                      error: { message: `\u001b[31mError: expect(locator).toBeVisible() failed\u001b[39m\n\nat ${ROOT}/src/frontend/e2e/decks.e2e.ts:44` },
                      errors: [],
                    },
                  ],
                },
              ],
            },
          ],
          suites: [
            {
              title: 'later',
              file: 'decks.e2e.ts',
              specs: [
                {
                  title: 'retries',
                  file: 'decks.e2e.ts',
                  line: 60,
                  tests: [
                    {
                      projectName: 'mobile-390',
                      status: 'flaky',
                      results: [
                        { status: 'failed', duration: 5000, retry: 0, errors: [{ message: 'boom' }] },
                        { status: 'passed', duration: 2000, retry: 1, errors: [] },
                      ],
                    },
                  ],
                },
              ],
            },
          ],
        },
      ],
    },
    {
      title: 'catalog.e2e.ts',
      file: 'catalog.e2e.ts',
      specs: [
        {
          title: 'is skipped',
          file: 'catalog.e2e.ts',
          line: 3,
          tests: [{ projectName: 'mobile-390', status: 'skipped', results: [{ status: 'skipped', duration: 0, retry: 0, errors: [] }] }],
        },
      ],
    },
  ],
}

const GIT = { commit: 'abcdef0123456789', branch: 'change/x/a', dirty: false }
const LOAD = { start: [2.99, 8.16, 15.36], end: [30.1, 20, 16], peak: 31.5 }

function fixtureRecord(overrides = {}) {
  return buildRecord({
    startedAt: Date.parse(at(0)),
    finishedAt: Date.parse(at(576)),
    git: GIT,
    worktree: 'track-and-shorten-validation-a',
    cpus: 14,
    load: LOAD,
    results: [
      { lane: 'prefix', label: 'dotnet tool restore', outcome: 'passed', milliseconds: 400 },
      { lane: 'prefix', label: 'pnpm run frontend:check', outcome: 'passed', milliseconds: 18_000 },
      { lane: 'dotnet', label: 'dotnet test', outcome: 'passed', milliseconds: 528_000 },
    ],
    lanes: [
      { lane: 'dotnet', passed: true, milliseconds: 531_000 },
      { lane: 'frontend', passed: true, milliseconds: 274_000 },
      { lane: 'stack', passed: true, milliseconds: 168_000 },
    ],
    passed: true,
    dotnetTests: parseXunitReports([INTEGRATION_REPORT, otherAssemblyReport()], { root: ROOT }),
    playwright: parsePlaywrightReport(PLAYWRIGHT_REPORT, { root: ROOT }),
    ...overrides,
  })
}

/** A small hand-built record for baseline, warning, and report tests. */
function run({ total = 500, dotnet = 400, step = 300, prefix = 30, collection = 100, outcome = 'passed', normalLoad = true, commit = 'c1', dirty = false, branch = 'main', failed = [], startedAt = at(0) } = {}) {
  return {
    schema: 1,
    startedAt,
    finishedAt: startedAt,
    commit,
    branch,
    dirty,
    worktree: 'w',
    cpus: 14,
    load: { start: [normalLoad ? 2 : 11.2, 2, 2], end: [2, 2, 2], peak: 2 },
    normalLoad,
    outcome,
    failedLanes: [],
    totalSeconds: total,
    steps: [
      { lane: 'prefix', label: 'dotnet format', outcome: 'passed', seconds: prefix },
      { lane: 'prefix', label: 'dotnet tool restore', outcome: 'passed', seconds: 1 },
      { lane: 'dotnet', label: 'dotnet test', outcome: 'passed', seconds: step },
    ],
    lanes: [{ lane: 'dotnet', outcome: 'passed', seconds: dotnet }],
    dotnetTests: [
      {
        name: INTEGRATION_ASSEMBLY,
        total: 10,
        passed: 10 - failed.length,
        failed: failed.length,
        skipped: 0,
        notRun: 0,
        seconds: 100,
        collections: [{ name: 'accounts-postgresql', tests: 5, seconds: collection, start: 0, end: collection }],
        failedTests: failed.map((name) => ({ name, message: 'boom' })),
        lastToFinish: [],
      },
    ],
    playwright: null,
  }
}

describe('the record', () => {
  test('round-trips through the history file with the schema-1 fields', (t) => {
    const file = join(scratch(t), HISTORY_FILE_NAME)
    const record = fixtureRecord()
    appendRecord(file, record)
    assert.deepEqual(readHistory(file), { records: [record], malformed: 0 })
    assert.equal(readFileSync(file, 'utf8').split('\n').length, 2, 'one line and its newline')
    assert.deepEqual(Object.keys(record), [
      'schema', 'startedAt', 'finishedAt', 'commit', 'branch', 'dirty', 'worktree', 'cpus', 'load', 'normalLoad',
      'outcome', 'failedLanes', 'totalSeconds', 'steps', 'lanes', 'dotnetTests', 'playwright',
    ])
    assert.equal(record.schema, 1)
    assert.equal(record.startedAt, '2026-12-03T14:00:00.000Z')
    assert.equal(record.totalSeconds, 576)
    assert.equal(record.outcome, 'passed')
    assert.equal(record.normalLoad, true)
    assert.deepEqual(record.failedLanes, [])
    assert.deepEqual(record.steps[1], { lane: 'prefix', label: 'pnpm run frontend:check', outcome: 'passed', seconds: 18 })
    assert.deepEqual(record.lanes[0], { lane: 'dotnet', outcome: 'passed', seconds: 531 })
    assert.doesNotMatch(JSON.stringify(record), /\/Users\/|\/home\/|C:\\\\/, 'no absolute path in the record')
  })

  test('names the failed lanes, and prefix alone when the prefix failed', () => {
    const lanesFailed = fixtureRecord({ passed: false, lanes: [{ lane: 'dotnet', passed: false, milliseconds: 5 }, { lane: 'stack', passed: true, milliseconds: 5 }] })
    assert.equal(lanesFailed.outcome, 'failed')
    assert.deepEqual(lanesFailed.failedLanes, ['dotnet'])
    const prefixFailed = fixtureRecord({ passed: false, lanes: [], results: [{ lane: 'prefix', label: 'dotnet format', outcome: 'failed', milliseconds: 5 }] })
    assert.deepEqual(prefixFailed.failedLanes, ['prefix'])
    assert.deepEqual(prefixFailed.lanes, [])
  })

  test('a step or lane ended by SIGINT or SIGTERM is interrupted; SIGKILL stays failed', () => {
    const step = (signal) => [{ lane: 'prefix', label: 'build', outcome: 'failed', milliseconds: 1, ...(signal ? { signal } : {}) }]
    assert.equal(runOutcome({ passed: false, results: step('SIGINT') }), 'interrupted')
    assert.equal(runOutcome({ passed: false, results: step('SIGTERM') }), 'interrupted')
    assert.equal(runOutcome({ passed: false, results: step('SIGKILL') }), 'failed')
    assert.equal(runOutcome({ passed: false, results: step() }), 'failed')
    assert.equal(runOutcome({ passed: false, lanes: [{ lane: 'dotnet', passed: false, signal: 'SIGINT' }] }), 'interrupted')
    assert.equal(runOutcome({ passed: false, lanes: [{ lane: 'dotnet', passed: false, signal: 'SIGKILL' }] }), 'failed')
    assert.equal(runOutcome({ passed: true }), 'passed')
    assert.equal(runOutcome({ passed: false, interrupted: true }), 'interrupted')
    assert.equal(fixtureRecord({ passed: false, results: step('SIGINT'), lanes: [] }).outcome, 'interrupted')
  })

  test('runRecord reads the end load and the reports, and records an unreadable report as null with one note', (t) => {
    const directory = scratch(t)
    const xunitDirectory = join(directory, 'test-results')
    mkdirSync(join(xunitDirectory, INTEGRATION_ASSEMBLY, 'net11.0_arm64'), { recursive: true })
    writeFileSync(join(xunitDirectory, INTEGRATION_ASSEMBLY, 'net11.0_arm64', 'xunit.xml'), INTEGRATION_REPORT)
    const playwrightFile = join(directory, 'results.json')
    writeFileSync(playwrightFile, '{ not json')
    const loads = [[1.234, 2, 3], [9.876, 5, 4]]
    let clock = Date.parse(at(0))
    const tracked = startRunTracking({ root: join(directory, 'some-worktree'), readLoad: () => loads.shift() ?? [0, 0, 0], cpus: 14, now: () => (clock += 1000) })
    tracked.stop()
    const notes = []
    const record = runRecord(tracked, { results: [], lanes: [], passed: false, reports: { root: ROOT, xunitDirectory, playwrightFile }, print: (line) => notes.push(line) })
    assert.equal(record.worktree, 'some-worktree')
    assert.deepEqual(record.load, { start: [1.23, 2, 3], end: [9.88, 5, 4], peak: 9.88 })
    assert.equal(record.totalSeconds, 1)
    assert.equal(record.dotnetTests[0].name, INTEGRATION_ASSEMBLY)
    assert.equal(record.playwright, null)
    assert.equal(notes.length, 1)
    assert.match(notes[0], /Playwright report could not be read/)
    rmSync(playwrightFile)
    const missing = runRecord(tracked, { results: [], lanes: [], passed: false, reports: { root: ROOT, xunitDirectory: join(directory, 'none'), playwrightFile }, print: (line) => notes.push(line) })
    assert.equal(missing.dotnetTests, null)
    assert.equal(missing.playwright, null)
    assert.equal(notes.length, 1, 'a missing report is not a failure')
  })
})

describe('the normal-load rule', () => {
  test('a run is normal at exactly 0.35 times the CPUs and heavy just above', () => {
    assert.equal(NORMAL_LOAD_FACTOR, 0.35)
    assert.equal(isNormalLoad(4.9, 14), true)
    assert.equal(isNormalLoad(4.91, 14), false)
    assert.equal(isNormalLoad(0, 14), true)
    assert.equal(fixtureRecord({ load: { ...LOAD, start: [4.9, 1, 1] } }).normalLoad, true)
    assert.equal(fixtureRecord({ load: { ...LOAD, start: [4.91, 1, 1] } }).normalLoad, false)
  })
})

describe('the .NET test reports', () => {
  const assemblies = parseXunitReports([INTEGRATION_REPORT, otherAssemblyReport()], { root: ROOT })
  const integration = assemblies.find((assembly) => assembly.name === INTEGRATION_ASSEMBLY)
  const other = assemblies.find((assembly) => assembly.name === 'Grimoire.Server.Tests')

  test('keys collections as summarizeXunitReports does', () => {
    assert.equal(collectionKey('accounts-postgresql'), 'accounts-postgresql')
    assert.equal(collectionKey('Test collection for Grimoire.Server.IntegrationTests.Decks.DeckTransportContractTests (id: 81d55c3a)'), 'Grimoire.Server.IntegrationTests.Decks.DeckTransportContractTests')
    assert.equal(collectionKey('Test collection for Grimoire.X.Y'), 'Grimoire.X.Y')
    assert.equal(collectionKey(undefined), '')
  })

  test('keeps counts and every integration collection of 10 seconds or more, with start and end offsets', () => {
    assert.deepEqual(
      { ...integration, collections: undefined, failedTests: undefined, lastToFinish: undefined },
      { name: INTEGRATION_ASSEMBLY, total: 6, passed: 3, failed: 2, skipped: 0, notRun: 1, seconds: 120.5, collections: undefined, failedTests: undefined, lastToFinish: undefined },
    )
    // The assembly started at 08:00 -06:00, 14:00 UTC, the fixture's zero.
    assert.deepEqual(integration.collections, [
      { name: 'accounts-postgresql', tests: 3, seconds: 95.3, start: 5, end: 100 },
      { name: 'Grimoire.Server.IntegrationTests.Decks.DeckTransportContractTests', tests: 2, seconds: 12, start: 20, end: 32 },
    ])
    assert.deepEqual(integration.lastToFinish, [
      { name: 'quick-postgresql', end: 110.5 },
      { name: 'accounts-postgresql', end: 100 },
      { name: 'Grimoire.Server.IntegrationTests.Decks.DeckTransportContractTests', end: 32 },
    ])
  })

  test('keeps the ten slowest collections of any other assembly', () => {
    assert.equal(other.collections.length, 10)
    assert.equal(other.collections[0].name, 'Grimoire.Server.Tests.C11')
    assert.equal(other.collections.at(-1).name, 'Grimoire.Server.Tests.C2')
    assert.equal(other.lastToFinish, undefined)
  })

  test('without an assembly start-rtf, offsets count from its earliest test', () => {
    const [assembly] = parseXunitReports([INTEGRATION_REPORT.replace('start-rtf="2026-12-03T08:00:00.0000000-06:00"', '')], { root: ROOT })
    assert.equal(assembly.collections[0].start, 0)
    assert.equal(assembly.collections[0].end, 95)
  })

  test('keeps failed tests with the first line of their message and no absolute path', () => {
    assert.deepEqual(integration.failedTests, [
      {
        name: 'Grimoire.Server.IntegrationTests.Accounts.A.Fails',
        message: 'Assert.Equal() Failure at tests/Grimoire.Server.IntegrationTests/Accounts/A.cs:line 12 and <path>',
      },
      { name: 'Grimoire.Server.IntegrationTests.Accounts.A.Escaped', message: 'Expected "a" & got <b> from <path>' },
    ])
  })

  test('keeps at most 20 failed tests per assembly and cuts messages to 200 characters', () => {
    const tests = Array.from({ length: 25 }, (_, index) => `<test name="T${index}" result="Fail"><failure><message>${'x'.repeat(300)}</message></failure></test>`).join('')
    const [assembly] = parseXunitReports([`<assembly name="A.dll" failed="25" total="25"><collection name="c" time="1" total="25">${tests}</collection></assembly>`])
    assert.equal(assembly.failedTests.length, 20)
    assert.equal(assembly.failedTests[0].message.length, MESSAGE_LENGTH)
  })

  test('scrubs paths: repository paths become relative, others are removed, routes and URLs stay', () => {
    assert.equal(scrubPaths(`${ROOT}/src/a.ts and ${ROOT}`, ROOT), 'src/a.ts and .')
    assert.equal(scrubPaths(`(${ROOT}\\src\\a.cs)`, ROOT), '(src\\a.cs)')
    assert.equal(scrubPaths('read /private/var/folders/x/y.txt then /tmp/z', ROOT), 'read <path> then <path>')
    assert.equal(scrubPaths('see /usr/lib/x, /etc/hosts, /srv/a and /workspaces/grimoire/b.ts', ROOT), 'see <path>, <path>, <path> and <path>')
    assert.equal(scrubPaths("'/home/runner/work/x.cs' and file:///Users/me/y.ts", ROOT), "'<path>' and <path>")
    assert.equal(scrubPaths('GET /api/decks from http://localhost:4110/api returned 503', ROOT), 'GET /api/decks from http://localhost:4110/api returned 503')
    assert.equal(scrubPaths('opened http://localhost:5173/home/decks and https://x.test/var/tmp', ROOT), 'opened http://localhost:5173/home/decks and https://x.test/var/tmp', 'a URL path is not a file path')
    assert.equal(scrubPaths('in e2e/tmp/x.ts and src/home/y.ts', ROOT), 'in e2e/tmp/x.ts and src/home/y.ts', 'a relative path is kept')
    assert.equal(scrubPaths(`${ROOT}-old/src/a.ts and ${ROOT}.bak`, ROOT), '<path> and <path>', 'a sibling sharing the root\'s prefix is an outside path')
    assert.equal(scrubPaths('at C:\\Users\\me\\x.cs:line 3', ROOT), 'at <path>:line 3')
    assert.equal(firstMessageLine('\n\n  \u001b[31mfirst\u001b[39m line\nsecond', ROOT), 'first line')
  })
})

describe('the Playwright report', () => {
  const playwright = parsePlaywrightReport(PLAYWRIGHT_REPORT, { root: ROOT })

  test('reads the counts and the retries', () => {
    assert.deepEqual(
      [playwright.expected, playwright.unexpected, playwright.flaky, playwright.skipped, playwright.retries],
      [2, 1, 1, 1, 1],
    )
  })

  test('sums spec files and ranks the slowest tests with their project', () => {
    assert.deepEqual(playwright.slowestFiles, [
      { file: 'decks.e2e.ts', seconds: 44 },
      { file: 'catalog.e2e.ts', seconds: 0 },
    ])
    assert.deepEqual(playwright.slowestTests[0], { title: 'editing › saves', file: 'decks.e2e.ts', project: 'desktop-1440', seconds: 30 })
    assert.deepEqual(playwright.slowestTests[1], { title: 'editing › later › retries', file: 'decks.e2e.ts', project: 'mobile-390', seconds: 7 })
  })

  test('keeps failed tests with file, line, title, project, and the first line of the error', () => {
    assert.deepEqual(playwright.failedTests, [
      { file: 'decks.e2e.ts', line: 40, title: 'editing › saves', project: 'desktop-1440', message: 'Error: expect(locator).toBeVisible() failed' },
    ])
  })

  test('names the flaky and retried tests', () => {
    assert.deepEqual(playwright.flakyTests, ['decks.e2e.ts › editing › later › retries (mobile-390)'])
    assert.deepEqual(playwright.retriedTests, ['decks.e2e.ts › editing › later › retries (mobile-390)'])
  })

  test('the config writes the JSON report into .tmp/e2e beside the other reporters', () => {
    const config = readFileSync(join(repositoryRoot, 'src', 'frontend', 'playwright.config.ts'), 'utf8')
    assert.match(config, /\['json', \{ outputFile: join\(outputRoot, 'results\.json'\) \}\]/)
    assert.match(config, /\['list'\]/)
    assert.match(config, /\['html',/)
  })
})

describe('baselines and regressions', () => {
  test('there is no baseline with fewer than 3 passing normal-load runs', () => {
    assert.equal(MINIMUM_BASELINE_RUNS, 3)
    const records = [run({ total: 100 }), run({ total: 200 }), run({ total: 900, outcome: 'failed' }), run({ total: 900, normalLoad: false })]
    assert.equal(baseline(records, (record) => record.totalSeconds), null)
  })

  test('with exactly 3 the baseline is their median', () => {
    const records = [run({ total: 100 }), run({ total: 300 }), run({ total: 200 })]
    assert.deepEqual(baseline(records, (record) => record.totalSeconds), { seconds: 200, runs: 3 })
  })

  test('with more than 10 it uses the 10 most recent, skipping runs without the value', () => {
    assert.equal(BASELINE_RUNS, 10)
    const records = [
      ...Array.from({ length: 5 }, () => run({ total: 1000 })),
      ...Array.from({ length: 10 }, (_, index) => run({ total: 100 + index })),
      { ...run(), totalSeconds: undefined },
    ]
    assert.deepEqual(baseline(records, (record) => record.totalSeconds), { seconds: 104.5, runs: 10 })
  })

  test('a regression is at least 1.25 times and 20 seconds longer, or 30 for a collection', () => {
    assert.equal(REGRESSION_FACTOR, 1.25)
    assert.equal(REGRESSION_SECONDS, 20)
    assert.equal(COLLECTION_REGRESSION_SECONDS, 30)
    assert.equal(isRegression(100, 80), true, '1.25 times and +20s')
    assert.equal(isRegression(99.9, 80), false, 'below 1.25 times')
    assert.equal(isRegression(50, 40), false, '1.25 times but only +10s')
    assert.equal(isRegression(400, 330), false, '+70s but below 1.25 times')
    assert.equal(isRegression(150, 120, COLLECTION_REGRESSION_SECONDS), true)
    assert.equal(isRegression(145, 116, COLLECTION_REGRESSION_SECONDS), false, '1.25 times but only +29s')
  })

  test('finds regressed totals, lanes, steps, and collections, longest first, and skips short steps', () => {
    assert.equal(MINIMUM_COMPARED_STEP_SECONDS, 10)
    const earlier = [run({ prefix: 4 }), run({ prefix: 4 }), run({ prefix: 4 })]
    const found = regressions(run({ total: 700, dotnet: 520, step: 400, prefix: 40, collection: 140 }), earlier)
    assert.deepEqual(found.map((entry) => [entry.kind, entry.name, entry.seconds, entry.baseline]), [
      ['total', 'total', 700, 500],
      ['lane', 'dotnet', 520, 400],
      ['step', 'dotnet test', 400, 300],
      ['collection', 'accounts-postgresql', 140, 100],
    ])
    assert.ok(!found.some((entry) => entry.name === 'dotnet format'), 'a step with a baseline under 10 seconds is not compared')
    assert.deepEqual(regressions(run({ total: 624, dotnet: 499 }), earlier), [], 'just below 1.25 times')
  })

  test('the warning: nothing without a baseline, one line per regression largest first, at most six', () => {
    const earlier = [run(), run(), run()]
    assert.deepEqual(warningLines(run({ total: 9000 }), earlier.slice(0, 2)), [])
    assert.deepEqual(warningLines(run(), earlier), [])
    assert.deepEqual(warningLines(run({ total: 700, dotnet: 520 }), earlier), [
      'slower than usual: total 11m40s against a baseline of 8m20s over 3 runs (+40%)',
      'slower than usual: lane dotnet 8m40s against a baseline of 6m40s over 3 runs (+30%)',
    ])
    const wide = (overrides = {}) => {
      const record = run(overrides)
      record.lanes = ['a', 'b', 'c', 'd', 'e', 'f', 'g'].map((lane, index) => ({ lane, outcome: 'passed', seconds: overrides.lane ? 200 + index : 100 }))
      return record
    }
    const lines = warningLines(wide({ lane: true, total: 2000 }), [wide(), wide(), wide()])
    assert.equal(MAX_WARNING_LINES, 6)
    assert.equal(lines.length, 6)
    assert.match(lines[0], /^slower than usual: total /)
    assert.match(lines[1], /lane g 3m26s/)
    assert.match(lines[5], /lane c 3m22s/)
  })

  test('one line for the slowest regressed collection, naming how many more', () => {
    const withTwo = (seconds) => {
      const record = run()
      record.dotnetTests[0].collections.push({ name: 'operations-postgresql', tests: 2, seconds: seconds / 2, start: 0, end: 1 })
      record.dotnetTests[0].collections[0].seconds = seconds
      return record
    }
    const lines = warningLines(withTwo(300), [withTwo(100), withTwo(100), withTwo(100)])
    assert.deepEqual(lines, ['slower than usual: collection accounts-postgresql 5m00s against a baseline of 1m40s over 3 runs (+200%); 1 more collections slower than usual'])
  })

  test('a loaded run is not compared, and never enters a baseline', () => {
    const earlier = [run(), run(), run()]
    assert.deepEqual(warningLines(run({ total: 9000, normalLoad: false }), earlier), [
      'load was 11.2 on 14 CPUs at start; this run is not compared with the baseline',
    ])
    const loaded = [...earlier, run({ total: 9000, normalLoad: false }), run({ total: 9000, normalLoad: false })]
    assert.deepEqual(baseline(loaded, (record) => record.totalSeconds), { seconds: 500, runs: 3 })
  })
})

describe('writing the history', () => {
  test('trims to the newest 500 lines once the file passes 1,000, through a file in the same directory', (t) => {
    assert.equal(TRIM_ABOVE_LINES, 1000)
    assert.equal(TRIM_TO_LINES, 500)
    const directory = scratch(t)
    const file = join(directory, HISTORY_FILE_NAME)
    writeFileSync(file, Array.from({ length: 999 }, (_, index) => JSON.stringify({ schema: 1, index })).join('\n') + '\n')
    appendRecord(file, { schema: 1, index: 999 })
    assert.equal(readHistory(file).records.length, 1000, 'exactly 1,000 lines stay')
    appendRecord(file, { schema: 1, index: 1000 })
    const { records } = readHistory(file)
    assert.equal(records.length, 500)
    assert.equal(records[0].index, 501)
    assert.equal(records.at(-1).index, 1000)
    assert.deepEqual(readdirNames(directory), [HISTORY_FILE_NAME], 'no temporary file left behind')
  })

  test('a failed trim after a good append prints one note and keeps the record', (t) => {
    const file = join(scratch(t), HISTORY_FILE_NAME)
    const printed = []
    appendRecord(file, { schema: 1 }, { trim: () => { throw new Error('read-only directory') }, print: (line) => printed.push(line) })
    assert.deepEqual(printed, [`(the validate history ${file} could not be trimmed: read-only directory)`])
    assert.equal(readHistory(file).records.length, 1)
    assert.equal(trimHistory(file), false)
  })

  test('a malformed line is skipped and counted, and the report says so', () => {
    const parsed = parseHistory(`${JSON.stringify(run())}\n{ torn\n[1]\n${JSON.stringify({ schema: 2 })}\n\n${JSON.stringify(run())}\n`)
    assert.equal(parsed.records.length, 2)
    assert.equal(parsed.malformed, 3)
    assert.equal(renderReport(buildReport(parsed.records, { malformed: parsed.malformed })).at(-1), 'Skipped 3 malformed lines in the history.')
  })

  test('a writer that throws prints one note and leaves the exit code alone', (t) => {
    const directory = scratch(t)
    const child = (exitCode) =>
      spawnSync(
        process.execPath,
        [
          '--input-type=module',
          '--eval',
          `import { recordRun } from ${JSON.stringify(pathToFileURL(historyScript).href)}
process.exitCode = ${exitCode}
recordRun({
  historyFile: ${JSON.stringify(join(directory, HISTORY_FILE_NAME))},
  guard: { recorded: false },
  buildRecord: () => ({ schema: 1, normalLoad: true }),
  append: () => { throw new Error('disk full') },
})`,
        ],
        { encoding: 'utf8' },
      )
    for (const exitCode of [0, 1]) {
      const result = child(exitCode)
      assert.equal(result.status, exitCode, result.stderr)
      assert.match(result.stdout, /^\(the validate history could not be written to .*: disk full\)\n$/)
    }
    assert.equal(existsSync(join(directory, HISTORY_FILE_NAME)), false)
  })

  test('the finally path warns against the history before appending, and records once per run', (t) => {
    const file = join(scratch(t), HISTORY_FILE_NAME)
    for (const record of [run(), run(), run()]) {
      appendRecord(file, record)
    }
    const printed = []
    const guard = { recorded: false }
    recordRun({ historyFile: file, guard, buildRecord: () => run({ total: 700 }), print: (line) => printed.push(line) })
    recordRun({ historyFile: file, guard, buildRecord: () => run({ total: 9000 }), print: (line) => printed.push(line) })
    assert.deepEqual(printed, ['slower than usual: total 11m40s against a baseline of 8m20s over 3 runs (+40%)'])
    assert.equal(readHistory(file).records.length, 4)
    assert.equal(guard.recorded, true)
  })

  test('a record that cannot be built prints one note and writes nothing', (t) => {
    const file = join(scratch(t), HISTORY_FILE_NAME)
    const printed = []
    recordRun({ historyFile: file, guard: { recorded: false }, buildRecord: () => { throw new Error('nope') }, print: (line) => printed.push(line) })
    assert.deepEqual(printed, ['(the validate history record could not be built: nope)'])
    assert.equal(existsSync(file), false)
  })

  test('the history lives in the common Git directory unless GRIMOIRE_VALIDATE_HISTORY points elsewhere', () => {
    const common = spawnSync('git', ['rev-parse', '--path-format=absolute', '--git-common-dir'], { cwd: repositoryRoot, encoding: 'utf8' })
    assert.equal(common.status, 0, common.stderr)
    assert.equal(historyFilePath({ root: repositoryRoot, env: {} }), join(common.stdout.trim(), HISTORY_FILE_NAME))
    assert.equal(historyFilePath({ root: repositoryRoot, env: { [HISTORY_FILE_VARIABLE]: '/scratch/history.jsonl' } }), '/scratch/history.jsonl')
  })
})

function readdirNames(directory) {
  return spawnSync('ls', ['-A', directory], { encoding: 'utf8' }).stdout.split('\n').filter(Boolean)
}

describe('an interrupted run', () => {
  for (const signal of ['SIGINT', 'SIGTERM']) {
    test(`${signal} appends one interrupted record, ends the process by the signal, and keeps the lock`, (t) => {
      const directory = scratch(t)
      const lockDir = join(directory, 'grimoire-validate-profile.lock')
      const historyFile = join(directory, HISTORY_FILE_NAME)
      const env = { ...process.env, GRIMOIRE_VALIDATE_LOCK_DIR: lockDir, [HISTORY_FILE_VARIABLE]: historyFile }
      delete env.GRIMOIRE_VALIDATE_LOCK_TOKEN
      const code = `import { writeFileSync } from 'node:fs'
import { acquireValidateLock } from ${JSON.stringify(pathToFileURL(stackScript).href)}
import { historyFilePath, installInterruptRecorder, runRecord, startRunTracking } from ${JSON.stringify(pathToFileURL(historyScript).href)}
// env: {} so a live gate's lock token can never make this re-enter the real lock.
acquireValidateLock({ env: {}, command: 'validate' })
const run = startRunTracking()
installInterruptRecorder({
  beforeExit: () => writeFileSync(${JSON.stringify(join(directory, 'stopped'))}, ''),
  historyFile: historyFilePath(),
  buildRecord: () => runRecord(run, {
    results: [{ lane: 'prefix', label: 'dotnet tool restore', outcome: 'passed', milliseconds: 5 }],
    lanes: [],
    passed: false,
    interrupted: true,
    reports: { xunitDirectory: ${JSON.stringify(join(directory, 'none'))}, playwrightFile: ${JSON.stringify(join(directory, 'none.json'))} },
  }),
})
setInterval(() => {}, 1000)
process.kill(process.pid, ${JSON.stringify(signal)})`
      const result = spawnSync(process.execPath, ['--input-type=module', '--eval', code], { env, encoding: 'utf8', timeout: 30_000 })
      assert.equal(result.error, undefined, 'the child ended by its own signal, not the timeout')
      assert.equal(result.status, null, result.stderr)
      assert.equal(result.signal, signal)
      const { records } = readHistory(historyFile)
      assert.equal(records.length, 1)
      assert.equal(records[0].outcome, 'interrupted')
      assert.deepEqual(records[0].steps, [{ lane: 'prefix', label: 'dotnet tool restore', outcome: 'passed', seconds: 0 }])
      assert.ok(existsSync(join(lockDir, 'holder.json')), 'the lock is not released')
      assert.ok(existsSync(join(directory, 'stopped')), 'the recorder stopped the run\'s children before ending')
    })
  }
})

describe('a signal that arrives during a blocking step', () => {
  // As in validate's prefix: the signal arrives while spawnSync blocks, and the cancelled child
  // exits with a code, so the step fails and the finally path runs before Node delivers the signal.
  const child = (t, yieldFirst) => {
    const historyFile = join(scratch(t), HISTORY_FILE_NAME)
    const code = `import { spawnSync } from 'node:child_process'
import { installInterruptRecorder, recordRun, yieldToSignals } from ${JSON.stringify(pathToFileURL(historyScript).href)}
const historyFile = ${JSON.stringify(historyFile)}
const guard = { recorded: false }
const remove = installInterruptRecorder({ historyFile, guard, buildRecord: () => ({ schema: 1, outcome: 'interrupted', normalLoad: true }) })
const keepAlive = setInterval(() => {}, 1000)
try {
  await yieldToSignals()
  process.kill(process.pid, 'SIGINT')
  const step = spawnSync(process.execPath, ['-e', 'process.exit(130)'])
  if (step.status !== 0) throw new Error('step failed')
} catch {
} finally {
  ${yieldFirst ? 'await yieldToSignals()' : ''}
  recordRun({ historyFile, guard, buildRecord: () => ({ schema: 1, outcome: 'failed', normalLoad: true }) })
  remove()
  clearInterval(keepAlive)
  process.exitCode = 1
}`
    const result = spawnSync(process.execPath, ['--input-type=module', '--eval', code], { encoding: 'utf8', timeout: 30_000 })
    assert.equal(result.error, undefined)
    return { result, records: readHistory(historyFile).records }
  }

  test('with a yield before recording, the run is recorded once as interrupted and ends by the signal', (t) => {
    const { result, records } = child(t, true)
    assert.equal(result.signal, 'SIGINT', result.stderr)
    assert.deepEqual(records.map((record) => record.outcome), ['interrupted'])
  })

  test('without the yield the finally path wins and records a failure, which is why validate yields', (t) => {
    const { result, records } = child(t, false)
    assert.equal(result.status, 1, result.stderr)
    assert.deepEqual(records.map((record) => record.outcome), ['failed'])
  })
})

describe('flaky and repeatedly failing tests', () => {
  const name = `${INTEGRATION_ASSEMBLY}: Jobs.Case19`

  test('a failure then a pass on the same clean commit is flaky', () => {
    const records = [run({ outcome: 'failed', failed: ['Jobs.Case19'] }), run({ commit: 'other' }), run()]
    const [flaky] = flakyTests(records)
    assert.equal(flaky.test, name)
    assert.equal(flaky.failedIn.length, 1)
    assert.equal(flaky.passedIn.length, 1)
  })

  test('a dirty tree, another commit, or a later failure is not flaky', () => {
    assert.deepEqual(flakyTests([run({ outcome: 'failed', failed: ['Jobs.Case19'], dirty: true }), run({ dirty: true })]), [])
    assert.deepEqual(flakyTests([run({ outcome: 'failed', failed: ['Jobs.Case19'] }), run({ commit: 'c2' })]), [])
    assert.deepEqual(flakyTests([run({ outcome: 'failed', failed: ['Jobs.Case19'] }), run({ outcome: 'failed', failed: ['Jobs.Case19'] })]), [])
    const noReport = { ...run(), dotnetTests: null }
    assert.deepEqual(flakyTests([run({ outcome: 'failed', failed: ['Jobs.Case19'] }), noReport]), [])
  })

  test('a test that failed in 2 of the last 20 runs is listed with its runs', () => {
    const records = [run({ outcome: 'failed', failed: ['Jobs.Case19'] }), ...Array.from({ length: 19 }, () => run())]
    assert.deepEqual(repeatedFailures(records), [], 'the first failure fell out of the window after another')
    records.push(run({ outcome: 'failed', failed: ['Jobs.Case19'], startedAt: at(60) }))
    assert.deepEqual(repeatedFailures(records), [])
    records.splice(-2, 1, run({ outcome: 'failed', failed: ['Jobs.Case19'], startedAt: at(30) }))
    const [entry] = repeatedFailures(records)
    assert.equal(entry.test, name)
    assert.deepEqual(entry.runs.map((reference) => reference.startedAt), [at(30), at(60)])
  })
})

describe('the prefix time', () => {
  test('adds serial steps and counts only the longest step of each concurrent group', () => {
    const steps = [
      { lane: 'prefix', label: 'dotnet tool restore', seconds: 1 },
      { lane: 'prefix', label: 'dotnet format', group: 'format + check', seconds: 31 },
      { lane: 'prefix', label: 'pnpm run frontend:check', group: 'format + check', seconds: 26 },
      { lane: 'prefix', label: 'dotnet build', seconds: 2 },
      { lane: 'dotnet', label: 'dotnet test', seconds: 500 },
    ]
    assert.equal(prefixSeconds(steps), 34)
    assert.equal(prefixSeconds(steps.filter((step) => !step.group)), 3)
    assert.equal(prefixSeconds([{ lane: 'dotnet', label: 'dotnet test', seconds: 500 }]), null)
  })

  test('the record keeps a step\'s group', () => {
    const record = fixtureRecord({
      results: [
        { lane: 'prefix', label: 'dotnet format', group: 'format + check', outcome: 'passed', milliseconds: 31_000 },
        { lane: 'prefix', label: 'dotnet tool restore', outcome: 'passed', milliseconds: 400 },
      ],
    })
    assert.deepEqual(record.steps, [
      { lane: 'prefix', label: 'dotnet format', group: 'format + check', outcome: 'passed', seconds: 31 },
      { lane: 'prefix', label: 'dotnet tool restore', outcome: 'passed', seconds: 0.4 },
    ])
  })
})

describe('the report', () => {
  test('lists recent runs, the trend, the latest run against its baseline, regressions, and fallen totals', () => {
    const records = [run({ startedAt: at(0) }), run({ startedAt: at(1) }), run({ startedAt: at(2) }), run({ total: 700, collection: 140, startedAt: at(3) })]
    records[3].dotnetTests[0].total = 9
    const report = buildReport(records, { limit: 2 })
    assert.deepEqual(report.runs.map((summary) => summary.startedAt), [at(3), at(2)])
    assert.equal(report.runs[0].prefixSeconds, 31)
    assert.deepEqual(report.trend.map((row) => `${row.kind} ${row.name}`), ['lane dotnet', 'step dotnet format', 'step dotnet tool restore', 'total total'])
    assert.deepEqual(report.trend.at(-1).values, [500, 500, 500, 700])
    assert.deepEqual(report.latest.collections, [{ kind: 'collection', assembly: INTEGRATION_ASSEMBLY, name: 'accounts-postgresql', seconds: 140, baseline: 100 }])
    assert.deepEqual(report.regressions.found.map((entry) => entry.name), ['total', 'accounts-postgresql'])
    assert.deepEqual(report.countDrops[0].fell, [{ name: INTEGRATION_ASSEMBLY, before: 10, after: 9 }])
    const text = renderReport(report).join('\n')
    assert.match(text, /Recent runs, newest first/)
    assert.match(text, /2026-12-03 14:00Z {2}w {2}c1 {2}passed/)
    assert.match(text, /Regressions in the latest run/)
    assert.match(text, /Grimoire\.Server\.IntegrationTests 10 -> 9/)
  })

  test('an empty history says so', () => {
    assert.deepEqual(renderReport(buildReport([])), ['No validate runs recorded yet.'])
  })

  test('parses its options', () => {
    assert.deepEqual(parseArguments(['--limit', '3', '--json', '--file', 'x', '--collection-weights']), { limit: 3, json: true, file: 'x', collectionWeights: true, error: null })
    assert.match(parseArguments(['--limit', '0']).error, /positive whole number/)
    assert.match(parseArguments(['--file']).error, /needs a value/)
    assert.match(parseArguments(['--nope']).error, /unknown argument/)
  })

  test('the command reads --file and prints the report, its JSON, or the weights', (t) => {
    const directory = scratch(t)
    const file = join(directory, HISTORY_FILE_NAME)
    const command = (...argv) => spawnSync(process.execPath, [historyScript, '--file', file, ...argv], { encoding: 'utf8', env: { ...process.env, [HISTORY_FILE_VARIABLE]: join(directory, 'unused.jsonl') } })
    assert.equal(command().stdout, 'No validate runs recorded yet.\n')
    appendRecord(file, fixtureRecord())
    const text = command()
    assert.equal(text.status, 0, text.stderr)
    assert.match(text.stdout, /track-and-shorten-validation-a {2}abcdef01 {2}passed/)
    assert.match(text.stdout, /\.NET 18 \(2 failed\) {2}Playwright 5 \(1 failed\)/)
    assert.equal(JSON.parse(command('--json').stdout).runs.length, 1)
    assert.match(command('--collection-weights').stdout, /latest passing run/)
    assert.equal(command('--bogus').status, 2)
    const lines = []
    assert.equal(main(['--file', file, '--limit', '1'], { print: (line) => lines.push(line) }), 0)
    assert.match(lines[1], /abcdef01/)
  })
})

describe('--collection-weights', () => {
  const withCollections = (times, overrides = {}) => {
    const record = run(overrides)
    record.dotnetTests[0].collections = Object.entries(times).map(([name, seconds]) => ({ name, tests: 1, seconds, start: 0, end: seconds }))
    return record
  }

  test('with fewer than 3 baseline runs it prints the latest passing run and says so', () => {
    const records = [withCollections({ a: 100 }), withCollections({ 'accounts-postgresql': 462.1, 'Grimoire.X.Y': 12.4, short: 9.9 }, { normalLoad: false }), withCollections({ a: 1 }, { outcome: 'failed' })]
    const table = collectionWeights(records)
    assert.deepEqual(table.weights, [
      { name: 'accounts-postgresql', seconds: 460 },
      { name: 'Grimoire.X.Y', seconds: 10 },
    ])
    const lines = renderCollectionWeights(table)
    assert.match(lines[0], /fewer than 3 normal-load passing runs, so these are the times of the latest passing run/)
    assert.deepEqual(lines.slice(1), ['  460  accounts-postgresql', '   10  Grimoire.X.Y'])
  })

  test('with 3 or more it prints the median over the baseline runs, largest first, then by name', () => {
    const records = [withCollections({ b: 100, a: 12 }), withCollections({ b: 120, a: 11 }), withCollections({ b: 111, c: 102 }), withCollections({ b: 999 }, { normalLoad: false })]
    const table = collectionWeights(records)
    assert.deepEqual(table.source, { kind: 'baseline', runs: 3 })
    assert.deepEqual(table.weights, [
      { name: 'b', seconds: 110 },
      { name: 'c', seconds: 100 },
      { name: 'a', seconds: 10 },
    ])
    assert.match(renderCollectionWeights(table)[0], /the median over the 3 most recent normal-load passing runs/)
  })

  test('with no passing run it says there is nothing yet', () => {
    assert.deepEqual(renderCollectionWeights(collectionWeights([])), ['No passing run with integration collections in the history yet.'])
  })
})
