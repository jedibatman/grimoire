#!/usr/bin/env node
// The validate run history. Node only, no dependencies.
//
// Every `pnpm validate` that starts its first step appends one JSON line (schema 1) to
// grimoire-validate-history.jsonl in the clone's common Git directory, shared by every worktree
// and outside every working tree; GRIMOIRE_VALIDATE_HISTORY points it elsewhere. stack.mjs's
// validate() calls into this module; run directly, it is `pnpm validate:history`:
//
//   validate-history.mjs [--limit <n>] [--json] [--file <path>] [--collection-weights]
//
// Every reader and writer takes the history path as an argument, so tests use scratch files.
// The design is openspec/changes/track-and-shorten-validation/design.md, Decisions 1 to 5.
import { spawnSync } from 'node:child_process'
import { appendFileSync, existsSync, readdirSync, readFileSync, renameSync, writeFileSync } from 'node:fs'
import { availableParallelism, loadavg } from 'node:os'
import { basename, dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const repositoryRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..')

export const HISTORY_FILE_NAME = 'grimoire-validate-history.jsonl'
/** Points the history at another file; tests and experiments use it. */
export const HISTORY_FILE_VARIABLE = 'GRIMOIRE_VALIDATE_HISTORY'
export const SCHEMA_VERSION = 1

/** A run started under normal load when its 1-minute load at start is at most this times the CPUs. */
export const NORMAL_LOAD_FACTOR = 0.35
/** The 1-minute load is sampled this often during a run, for `load.peak`. */
export const LOAD_SAMPLE_MS = 15_000
/** A baseline is the median over at most this many earlier passing normal-load runs ... */
export const BASELINE_RUNS = 10
/** ... and there is none with fewer than this many. */
export const MINIMUM_BASELINE_RUNS = 3
/** A value regressed when it is at least this times its baseline ... */
export const REGRESSION_FACTOR = 1.25
/** ... and at least this many seconds longer ... */
export const REGRESSION_SECONDS = 20
/** ... or this many for a collection. */
export const COLLECTION_REGRESSION_SECONDS = 30
/** Steps whose baseline is shorter than this are not compared. */
export const MINIMUM_COMPARED_STEP_SECONDS = 10
/** The summary prints at most this many warning lines. */
export const MAX_WARNING_LINES = 6
/** The writer trims the file when it passes this many lines ... */
export const TRIM_ABOVE_LINES = 1000
/** ... to the newest this many. */
export const TRIM_TO_LINES = 500

/** The assembly whose collections the record keeps when they took at least the time below. */
export const INTEGRATION_ASSEMBLY = 'Grimoire.Server.IntegrationTests'
export const INTEGRATION_COLLECTION_SECONDS = 10
/** Collections kept for every other assembly, slowest first. */
export const OTHER_ASSEMBLY_COLLECTIONS = 10
/** The integration assembly's last collections to finish. */
export const LAST_TO_FINISH = 3
/** Failed tests kept per assembly and for Playwright. */
export const MAX_FAILED_TESTS = 20
/** A failure message keeps its first line, cut to this many characters. */
export const MESSAGE_LENGTH = 200
/** Playwright's slowest spec files and tests kept in a record. */
export const SLOWEST_PLAYWRIGHT_ENTRIES = 10

/** The report: recent runs listed, trend values shown, and the repeated-failure window. */
export const REPORT_RUNS = 15
export const TREND_RUNS = 8
export const REPORT_COLLECTIONS = 10
export const REPORT_SPEC_FILES = 5
export const REPEATED_FAILURE_RUNS = 20
export const REPEATED_FAILURE_COUNT = 2
/** Collection weights are rounded to this many seconds. */
export const WEIGHT_ROUNDING_SECONDS = 5

/** Signals that make a run `interrupted`; any other signal, such as SIGKILL, leaves it `failed`. */
export const INTERRUPT_SIGNALS = ['SIGINT', 'SIGTERM']

// ---------------------------------------------------------------------------
// Small helpers
// ---------------------------------------------------------------------------

/** `42s` or `3m07s`. */
export function formatDuration(milliseconds) {
  const total = Math.round(milliseconds / 1000)
  const minutes = Math.floor(total / 60)
  const seconds = total % 60
  return minutes > 0 ? `${minutes}m${String(seconds).padStart(2, '0')}s` : `${seconds}s`
}

const formatSeconds = (seconds) => formatDuration(seconds * 1000)
const round1 = (value) => Math.round(value * 10) / 10
const round2 = (value) => Math.round(value * 100) / 100
const toSeconds = (milliseconds) => round1(milliseconds / 1000)
const errorMessage = (error) => (error instanceof Error ? error.message : String(error))

export function median(values) {
  const sorted = [...values].sort((left, right) => left - right)
  const middle = Math.floor(sorted.length / 2)
  return sorted.length % 2 === 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2
}

const XML_ENTITIES = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'" }

export function decodeXml(text) {
  return text.replace(/&(amp|lt|gt|quot|apos);/g, (_, entity) => XML_ENTITIES[entity])
}

export function xmlAttributes(text) {
  const attributes = {}
  for (const [, name, value] of text.matchAll(/([\w:-]+)="([^"]*)"/g)) {
    attributes[name] = decodeXml(value)
  }
  return attributes
}

/**
 * A collection's key: its display name, with xUnit's per-class form
 * `Test collection for <fully qualified class name> (id: <hash>)` cut to the class name.
 * summarizeXunitReports in stack.mjs and the history share it.
 */
export function collectionKey(displayName) {
  return (displayName ?? '').replace(/^Test collection for (\S+?)(?: \(id: [0-9a-f]+\))?$/, '$1')
}

// Absolute paths outside the repository: file URLs, and paths under macOS, Linux, CI, container,
// and temporary roots or a Windows drive. A path must start a token, so the path of a URL
// (`http://localhost:5173/home/decks`) and a relative path (`e2e/tmp/x.ts`) are left alone.
const PATH_TAIL = "[^\\s'\"`()<>,;:]*"
const ABSOLUTE_PATH = new RegExp(
  `file:\\/\\/\\/${PATH_TAIL}|(?<![\\w.:/\\\\])(?:[A-Za-z]:\\\\|\\/(?:Users|home|private|var|tmp|opt|root|mnt|Volumes|runner|__w|usr|etc|srv|workspaces)\\/)${PATH_TAIL}`,
  'g',
)

const escapeRegExp = (text) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')

/**
 * Makes repository paths relative and replaces any other absolute path with `<path>`. The
 * repository root is replaced only as a whole path segment, so a sibling directory that shares
 * its prefix (`grimoire-old`) is treated as any other outside path.
 */
export function scrubPaths(text, root = repositoryRoot) {
  const rootPattern = `(?<![\\w.-])${escapeRegExp(root)}`
  return String(text ?? '')
    .replace(new RegExp(`${rootPattern}[\\\\/]`, 'g'), '')
    .replace(new RegExp(`${rootPattern}(?![\\w.\\\\/-])`, 'g'), '.')
    .replace(ABSOLUTE_PATH, '<path>')
}

/** The first non-empty line of a message, without colour codes or absolute paths, cut to MESSAGE_LENGTH. */
export function firstMessageLine(message, root = repositoryRoot) {
  const plain = String(message ?? '').replace(/\u001b\[[0-9;]*m/g, '')
  const line = plain.split(/\r?\n/).map((part) => part.trim()).find((part) => part !== '') ?? ''
  return scrubPaths(line, root).slice(0, MESSAGE_LENGTH)
}

// ---------------------------------------------------------------------------
// The history file
// ---------------------------------------------------------------------------

/** The history file: GRIMOIRE_VALIDATE_HISTORY, or grimoire-validate-history.jsonl in the common Git directory. */
export function historyFilePath({ root = repositoryRoot, env = process.env } = {}) {
  if (env[HISTORY_FILE_VARIABLE]) {
    return resolve(env[HISTORY_FILE_VARIABLE])
  }
  const result = spawnSync('git', ['rev-parse', '--path-format=absolute', '--git-common-dir'], { cwd: root, encoding: 'utf8' })
  const common = result.status === 0 ? result.stdout.trim() : ''
  return join(common || join(root, '.tmp'), HISTORY_FILE_NAME)
}

/** One record per non-empty line; a line that is not a schema-1 JSON object is skipped and counted. */
export function parseHistory(text) {
  const records = []
  let malformed = 0
  for (const line of text.split('\n')) {
    if (line.trim() === '') {
      continue
    }
    try {
      const record = JSON.parse(line)
      if (record && typeof record === 'object' && !Array.isArray(record) && record.schema === SCHEMA_VERSION) {
        records.push(record)
      } else {
        malformed += 1
      }
    } catch {
      malformed += 1
    }
  }
  return { records, malformed }
}

/** The history's records, oldest first. A missing file is an empty history. */
export function readHistory(file) {
  if (!existsSync(file)) {
    return { records: [], malformed: 0 }
  }
  return parseHistory(readFileSync(file, 'utf8'))
}

/**
 * Keeps the newest `keep` lines once the file passes `above`, by writing them to a temporary file
 * in the same directory and renaming it over the history, so a crash mid-trim never loses it.
 */
export function trimHistory(file, { above = TRIM_ABOVE_LINES, keep = TRIM_TO_LINES } = {}) {
  const lines = readFileSync(file, 'utf8').split('\n').filter((line) => line !== '')
  if (lines.length <= above) {
    return false
  }
  const temporary = join(dirname(file), `.${basename(file)}.${process.pid}.tmp`)
  writeFileSync(temporary, `${lines.slice(-keep).join('\n')}\n`)
  renameSync(temporary, file)
  return true
}

/**
 * Appends one record as one line, then trims the file when it has grown too long. A failed append
 * throws; a failed trim after a good append only prints a note, since the record is written.
 */
export function appendRecord(file, record, { append = appendFileSync, trim = trimHistory, print = console.log } = {}) {
  append(file, `${JSON.stringify(record)}\n`)
  try {
    trim(file)
  } catch (error) {
    print(`(the validate history ${file} could not be trimmed: ${errorMessage(error)})`)
  }
}

/**
 * Lets the event loop turn once. With a SIGINT or SIGTERM listener installed, Node delivers a
 * signal only when the loop turns, and validate's prefix runs blocking spawnSync steps, so
 * validate yields before each step, before the lanes, and before recording, and a pending signal
 * reaches the interrupt recorder there.
 */
export const yieldToSignals = () => new Promise((resolveYield) => setImmediate(resolveYield))

// ---------------------------------------------------------------------------
// Run facts
// ---------------------------------------------------------------------------

/** Decision 2: normal load when the 1-minute load at start is at most NORMAL_LOAD_FACTOR × CPUs. */
export function isNormalLoad(oneMinuteLoad, cpus) {
  // Loads are kept to two decimals; rounding the line too keeps 0.35 × 14 at 4.9, not 4.8999….
  return oneMinuteLoad <= round2(NORMAL_LOAD_FACTOR * cpus)
}

/** Git facts at the start of a run. Any that cannot be read are null. */
export function readGitFacts(root = repositoryRoot) {
  const git = (args) => {
    const result = spawnSync('git', args, { cwd: root, encoding: 'utf8' })
    return result.status === 0 ? result.stdout : null
  }
  const status = git(['status', '--porcelain'])
  return {
    commit: git(['rev-parse', 'HEAD'])?.trim() || null,
    branch: git(['symbolic-ref', '--short', '-q', 'HEAD'])?.trim() || null,
    dirty: status === null ? null : status.trim() !== '',
  }
}

/**
 * Starts tracking a run: its start time, Git facts, worktree name, CPUs, and load at start, and
 * samples the 1-minute load every LOAD_SAMPLE_MS on an unref'd timer. `stop()` ends the sampling.
 */
export function startRunTracking({ root = repositoryRoot, readLoad = loadavg, cpus = availableParallelism(), now = Date.now } = {}) {
  const start = readLoad().map(round2)
  const run = {
    startedAt: now(),
    git: readGitFacts(root),
    worktree: basename(root),
    cpus,
    loadStart: start,
    peak: start[0],
    readLoad,
    now,
  }
  const timer = setInterval(() => {
    run.peak = Math.max(run.peak, round2(readLoad()[0]))
  }, LOAD_SAMPLE_MS)
  timer.unref()
  run.stop = () => clearInterval(timer)
  return run
}

// ---------------------------------------------------------------------------
// Reports: xUnit and Playwright
// ---------------------------------------------------------------------------

function messageText(body) {
  const message = /<message>([\s\S]*?)<\/message>/.exec(body)?.[1]
  if (message === undefined) {
    return ''
  }
  const cdata = /^\s*<!\[CDATA\[([\s\S]*?)\]\]>\s*$/.exec(message)
  return cdata ? cdata[1] : decodeXml(message)
}

/**
 * The record's `dotnetTests` from xUnit v3 XML report texts: per assembly its counts and time;
 * its collections (every one of INTEGRATION_ASSEMBLY that took INTEGRATION_COLLECTION_SECONDS or
 * more, and the OTHER_ASSEMBLY_COLLECTIONS slowest of any other assembly), each with its start and
 * end in seconds from the assembly's start (its tests' earliest start-rtf and latest finish-rtf);
 * the integration assembly's last collections to finish; and up to MAX_FAILED_TESTS failed tests.
 */
export function parseXunitReports(texts, { root = repositoryRoot } = {}) {
  const assemblies = []
  for (const text of texts) {
    for (const [, assemblyText, assemblyBody] of text.matchAll(/<assembly\b([^>]*)>([\s\S]*?)<\/assembly>/g)) {
      const attributes = xmlAttributes(assemblyText)
      const name = (attributes.name ?? '').split(/[\\/]/).pop().replace(/\.dll$/, '')
      const collections = []
      const failedTests = []
      for (const [, collectionText, collectionBody = ''] of assemblyBody.matchAll(/<collection\b([^>]*?)(?:\/>|>([\s\S]*?)<\/collection>)/g)) {
        const collection = xmlAttributes(collectionText)
        let first = Infinity
        let last = -Infinity
        for (const [, testText, testBody = ''] of collectionBody.matchAll(/<test\b([^>]*?)(?:\/>|>([\s\S]*?)<\/test>)/g)) {
          const test = xmlAttributes(testText)
          const started = Date.parse(test['start-rtf'] ?? '')
          const finished = Date.parse(test['finish-rtf'] ?? '')
          if (Number.isFinite(started)) {
            first = Math.min(first, started)
          }
          if (Number.isFinite(finished)) {
            last = Math.max(last, finished)
          }
          if (test.result === 'Fail' && failedTests.length < MAX_FAILED_TESTS) {
            failedTests.push({ name: scrubPaths(test.name, root), message: firstMessageLine(messageText(testBody), root) })
          }
        }
        collections.push({
          name: collectionKey(collection.name),
          tests: Number(collection.total ?? 0),
          seconds: round1(Number(collection.time ?? 0)),
          first: Number.isFinite(first) ? first : null,
          last: Number.isFinite(last) ? last : null,
        })
      }
      const declaredStart = Date.parse(attributes['start-rtf'] ?? '')
      const starts = collections.map((collection) => collection.first).filter((value) => value !== null)
      const origin = Number.isFinite(declaredStart) ? declaredStart : starts.length > 0 ? Math.min(...starts) : null
      const offset = (time) => (time === null || origin === null ? null : toSeconds(time - origin))
      const timed = collections.map(({ first, last, ...collection }) => ({ ...collection, start: offset(first), end: offset(last) }))
      const slowest = [...timed].sort((left, right) => right.seconds - left.seconds)
      const integration = name === INTEGRATION_ASSEMBLY
      const assembly = {
        name,
        total: Number(attributes.total ?? 0),
        passed: Number(attributes.passed ?? 0),
        failed: Number(attributes.failed ?? 0),
        skipped: Number(attributes.skipped ?? 0),
        notRun: Number(attributes['not-run'] ?? 0),
        seconds: round1(Number(attributes.time ?? 0)),
        collections: integration
          ? slowest.filter((collection) => collection.seconds >= INTEGRATION_COLLECTION_SECONDS)
          : slowest.slice(0, OTHER_ASSEMBLY_COLLECTIONS),
        failedTests,
      }
      if (integration) {
        assembly.lastToFinish = timed
          .filter((collection) => collection.end !== null)
          .sort((left, right) => right.end - left.end)
          .slice(0, LAST_TO_FINISH)
          .map((collection) => ({ name: collection.name, end: collection.end }))
      }
      assemblies.push(assembly)
    }
  }
  return assemblies
}

/** Reads every `reportName` under `directory`; null when the directory or the reports are missing. */
export function readDotnetTests(directory, { root = repositoryRoot, reportName = 'xunit.xml' } = {}) {
  if (!existsSync(directory)) {
    return null
  }
  const files = readdirSync(directory, { recursive: true })
    .map(String)
    .filter((path) => basename(path) === reportName)
    .sort()
  if (files.length === 0) {
    return null
  }
  return parseXunitReports(
    files.map((path) => readFileSync(join(directory, path), 'utf8')),
    { root },
  )
}

function playwrightTests(report) {
  const tests = []
  const walk = (suite, titles) => {
    for (const spec of suite.specs ?? []) {
      for (const test of spec.tests ?? []) {
        tests.push({
          file: spec.file ?? suite.file ?? '',
          line: spec.line ?? null,
          title: [...titles, spec.title].join(' › '),
          project: test.projectName ?? '',
          status: test.status,
          results: test.results ?? [],
        })
      }
    }
    for (const child of suite.suites ?? []) {
      walk(child, [...titles, child.title])
    }
  }
  // A top-level suite is a file; its title is the file name, which every entry carries already.
  for (const suite of report.suites ?? []) {
    walk(suite, [])
  }
  return tests
}

/** How the history names a Playwright test: file, describe titles and test title, and project. */
export const playwrightTestName = (test) => `${test.file} › ${test.title} (${test.project})`

/**
 * The record's `playwright` from a Playwright JSON report (design Decision 5): counts, total
 * retries, the slowest spec files and tests, up to MAX_FAILED_TESTS failed tests with the first
 * line of their error, and the flaky and retried tests.
 */
export function parsePlaywrightReport(report, { root = repositoryRoot } = {}) {
  const tests = playwrightTests(report).map((test) => ({ ...test, file: scrubPaths(test.file, root), title: scrubPaths(test.title, root) }))
  const duration = (test) => test.results.reduce((sum, result) => sum + (result.duration ?? 0), 0)
  const files = new Map()
  for (const test of tests) {
    files.set(test.file, (files.get(test.file) ?? 0) + duration(test))
  }
  const stats = report.stats ?? {}
  return {
    expected: stats.expected ?? 0,
    unexpected: stats.unexpected ?? 0,
    flaky: stats.flaky ?? 0,
    skipped: stats.skipped ?? 0,
    retries: tests.reduce((sum, test) => sum + Math.max(0, test.results.length - 1), 0),
    slowestFiles: [...files]
      .sort((left, right) => right[1] - left[1])
      .slice(0, SLOWEST_PLAYWRIGHT_ENTRIES)
      .map(([file, milliseconds]) => ({ file, seconds: toSeconds(milliseconds) })),
    slowestTests: [...tests]
      .sort((left, right) => duration(right) - duration(left))
      .slice(0, SLOWEST_PLAYWRIGHT_ENTRIES)
      .map((test) => ({ title: test.title, file: test.file, project: test.project, seconds: toSeconds(duration(test)) })),
    failedTests: tests
      .filter((test) => test.status === 'unexpected')
      .slice(0, MAX_FAILED_TESTS)
      .map((test) => {
        const failed = [...test.results].reverse().find((result) => result.error || result.errors?.length) ?? {}
        return {
          file: test.file,
          line: test.line,
          title: test.title,
          project: test.project,
          message: firstMessageLine(failed.error?.message ?? failed.errors?.[0]?.message, root),
        }
      }),
    flakyTests: tests.filter((test) => test.status === 'flaky').map(playwrightTestName),
    retriedTests: tests.filter((test) => test.results.length > 1).map(playwrightTestName),
  }
}

/** Reads the Playwright JSON report; null when it is missing. Throws when it cannot be parsed. */
export function readPlaywrightReport(file, { root = repositoryRoot } = {}) {
  if (!existsSync(file)) {
    return null
  }
  return parsePlaywrightReport(JSON.parse(readFileSync(file, 'utf8')), { root })
}

// ---------------------------------------------------------------------------
// The record
// ---------------------------------------------------------------------------

/**
 * `interrupted` when the run was stopped by a signal, or a step or lane ended by SIGINT or
 * SIGTERM; otherwise `passed` when the gate's try block finished, else `failed`.
 */
export function runOutcome({ passed, interrupted = false, results = [], lanes = [] }) {
  if (interrupted) {
    return 'interrupted'
  }
  if (passed) {
    return 'passed'
  }
  return [...results, ...lanes].some((entry) => INTERRUPT_SIGNALS.includes(entry.signal)) ? 'interrupted' : 'failed'
}

/**
 * One schema-1 record (design Decision 1). `results` are the gate's step results
 * ({ lane, label, outcome, milliseconds, signal? }) and `lanes` its lane results
 * ({ lane, passed, milliseconds, signal? }).
 */
export function buildRecord({
  startedAt,
  finishedAt,
  git,
  worktree,
  cpus,
  load,
  results = [],
  lanes = [],
  passed = false,
  interrupted = false,
  dotnetTests = null,
  playwright = null,
}) {
  const prefixFailed = results.some((result) => result.lane === 'prefix' && result.outcome === 'failed')
  return {
    schema: SCHEMA_VERSION,
    startedAt: new Date(startedAt).toISOString(),
    finishedAt: new Date(finishedAt).toISOString(),
    commit: git.commit,
    branch: git.branch,
    dirty: git.dirty,
    worktree,
    cpus,
    load: { start: load.start, end: load.end, peak: load.peak },
    normalLoad: isNormalLoad(load.start[0], cpus),
    outcome: runOutcome({ passed, interrupted, results, lanes }),
    failedLanes: [...(prefixFailed ? ['prefix'] : []), ...lanes.filter((lane) => !lane.passed).map((lane) => lane.lane)],
    totalSeconds: toSeconds(finishedAt - startedAt),
    steps: results.map((result) => ({
      lane: result.lane,
      label: result.label,
      ...(result.group ? { group: result.group } : {}),
      outcome: result.outcome,
      seconds: toSeconds(result.milliseconds),
    })),
    lanes: lanes.map((lane) => ({ lane: lane.lane, outcome: lane.passed ? 'passed' : 'failed', seconds: toSeconds(lane.milliseconds) })),
    dotnetTests,
    playwright,
  }
}

/**
 * The record for a run that startRunTracking tracks: reads the load at the end and the reports.
 * A report that cannot be read prints one note and is recorded as null.
 */
export function runRecord(run, { results, lanes, passed, interrupted = false, reports, print = console.log }) {
  const read = (what, reader) => {
    try {
      return reader()
    } catch (error) {
      print(`(the ${what} report could not be read for the validate history: ${errorMessage(error)})`)
      return null
    }
  }
  const end = run.readLoad().map(round2)
  return buildRecord({
    startedAt: run.startedAt,
    finishedAt: run.now(),
    git: run.git,
    worktree: run.worktree,
    cpus: run.cpus,
    load: { start: run.loadStart, end, peak: Math.max(run.peak, end[0]) },
    results,
    lanes,
    passed,
    interrupted,
    dotnetTests: read('.NET test', () => readDotnetTests(reports.xunitDirectory, { root: reports.root, reportName: reports.xunitReportName })),
    playwright: read('Playwright', () => readPlaywrightReport(reports.playwrightFile, { root: reports.root })),
  })
}

/**
 * The finally path of validate(): prints the warning lines against the history as it stood
 * (read before appending), then appends the record. Writes at most once per `guard`; any failure
 * prints one note and never throws, so the gate's exit code stays its own.
 */
export function recordRun({ historyFile, buildRecord: build, guard, print = console.log, read = readHistory, append = appendRecord }) {
  if (guard.recorded) {
    return
  }
  guard.recorded = true
  let record
  try {
    record = build()
  } catch (error) {
    print(`(the validate history record could not be built: ${errorMessage(error)})`)
    return
  }
  try {
    for (const line of warningLines(record, read(historyFile).records)) {
      print(line)
    }
  } catch (error) {
    print(`(the validate history could not be read: ${errorMessage(error)})`)
  }
  try {
    append(historyFile, record, { print })
  } catch (error) {
    print(`(the validate history could not be written to ${historyFile}: ${errorMessage(error)})`)
  }
}

/**
 * While a gate runs: on SIGINT or SIGTERM, synchronously append an `interrupted` record (unless
 * `guard` says this run is recorded), remove these handlers, and re-raise the signal, so the
 * process ends by it as it would have. It never releases the validate lock or calls process.exit.
 * Returns the function that removes the handlers.
 */
export function installInterruptRecorder({
  historyFile,
  buildRecord: build,
  guard = { recorded: false },
  print = console.error,
  append = appendRecord,
  beforeExit = () => {},
}) {
  const remove = () => {
    for (const signal of INTERRUPT_SIGNALS) {
      process.off(signal, handler)
    }
  }
  function handler(signal) {
    if (!guard.recorded) {
      guard.recorded = true
      try {
        append(historyFile, build(), { print })
      } catch (error) {
        print(`(the interrupted run could not be written to the validate history ${historyFile}: ${errorMessage(error)})`)
      }
    }
    remove()
    // Stops what the run started in the background, which a death by signal would leave running.
    try {
      beforeExit()
    } catch (error) {
      print(`(the interrupted run could not stop its child processes: ${errorMessage(error)})`)
    }
    process.kill(process.pid, signal)
  }
  for (const signal of INTERRUPT_SIGNALS) {
    process.on(signal, handler)
  }
  return remove
}

// ---------------------------------------------------------------------------
// Baselines, regressions, and the warning
// ---------------------------------------------------------------------------

/** A record's comparable times: the total, each lane, and each step, keyed. */
export function recordValues(record) {
  const values = new Map()
  values.set('total', { kind: 'total', name: 'total', seconds: record.totalSeconds })
  for (const lane of record.lanes ?? []) {
    values.set(`lane ${lane.lane}`, { kind: 'lane', name: lane.lane, lane: lane.lane, seconds: lane.seconds })
  }
  for (const step of record.steps ?? []) {
    values.set(`step ${step.lane} ${step.label}`, { kind: 'step', name: step.label, lane: step.lane, seconds: step.seconds })
  }
  return values
}

/** A record's kept .NET collections, keyed by assembly and collection. */
export function recordCollections(record) {
  const values = new Map()
  for (const assembly of record.dotnetTests ?? []) {
    for (const collection of assembly.collections ?? []) {
      values.set(`${assembly.name} ${collection.name}`, { kind: 'collection', assembly: assembly.name, name: collection.name, seconds: collection.seconds })
    }
  }
  return values
}

/** A record's kept Playwright spec files, keyed by file. */
export function recordSpecFiles(record) {
  return new Map((record.playwright?.slowestFiles ?? []).map((file) => [file.file, { kind: 'spec', name: file.file, seconds: file.seconds }]))
}

const comparable = (record) => record.outcome === 'passed' && record.normalLoad === true

/**
 * Decision 2: the median of `value` over the BASELINE_RUNS most recent passing normal-load records
 * in `earlier` (oldest first) that have it; null with fewer than MINIMUM_BASELINE_RUNS.
 * `value(record, index)` answers a record's seconds, or undefined when it lacks the value.
 */
export function baseline(earlier, value) {
  const values = []
  for (let index = earlier.length - 1; index >= 0 && values.length < BASELINE_RUNS; index -= 1) {
    if (!comparable(earlier[index])) {
      continue
    }
    const seconds = value(earlier[index], index)
    if (typeof seconds === 'number' && Number.isFinite(seconds)) {
      values.push(seconds)
    }
  }
  return values.length < MINIMUM_BASELINE_RUNS ? null : { seconds: median(values), runs: values.length }
}

/** Decision 2: at least REGRESSION_FACTOR times the baseline and at least `minimumIncrease` seconds longer. */
export function isRegression(seconds, baselineSeconds, minimumIncrease = REGRESSION_SECONDS) {
  return seconds >= baselineSeconds * REGRESSION_FACTOR && seconds - baselineSeconds >= minimumIncrease
}

/** Every regressed total, lane, step, and collection of `record` against `earlier`, longest first. */
export function regressions(record, earlier) {
  const found = []
  const check = (entries, valuesOf, minimumIncrease, skip) => {
    const earlierValues = earlier.map(valuesOf)
    for (const [key, entry] of entries) {
      const base = baseline(earlier, (_, index) => earlierValues[index].get(key)?.seconds)
      if (base === null || skip(entry, base) || !isRegression(entry.seconds, base.seconds, minimumIncrease)) {
        continue
      }
      found.push({ ...entry, baseline: base.seconds, runs: base.runs })
    }
  }
  check(recordValues(record), recordValues, REGRESSION_SECONDS, (entry, base) => entry.kind === 'step' && base.seconds < MINIMUM_COMPARED_STEP_SECONDS)
  check(recordCollections(record), recordCollections, COLLECTION_REGRESSION_SECONDS, () => false)
  return found.sort((left, right) => right.seconds - left.seconds)
}

function describeValue(entry) {
  return entry.kind === 'total' ? 'total' : `${entry.kind} ${entry.name}`
}

export function regressionLine(entry) {
  const percent = Math.round((entry.seconds / entry.baseline - 1) * 100)
  return (
    `slower than usual: ${describeValue(entry)} ${formatSeconds(entry.seconds)} against a baseline of ` +
    `${formatSeconds(entry.baseline)} over ${entry.runs} runs (+${percent}%)`
  )
}

/**
 * Decision 3: under heavy load, one line saying the run is not compared; under normal load, one
 * line per regressed lane, step, or total and one for the slowest regressed collection, largest
 * first, at most MAX_WARNING_LINES; nothing without a baseline. `earlier` is the history before
 * this record.
 */
export function warningLines(record, earlier) {
  if (!record.normalLoad) {
    return [`load was ${record.load.start[0]} on ${record.cpus} CPUs at start; this run is not compared with the baseline`]
  }
  const found = regressions(record, earlier)
  const collections = found.filter((entry) => entry.kind === 'collection')
  const lines = found.filter((entry) => entry.kind !== 'collection').map((entry) => ({ seconds: entry.seconds, text: regressionLine(entry) }))
  if (collections.length > 0) {
    const more = collections.length > 1 ? `; ${collections.length - 1} more collections slower than usual` : ''
    lines.push({ seconds: collections[0].seconds, text: `${regressionLine(collections[0])}${more}` })
  }
  return lines
    .sort((left, right) => right.seconds - left.seconds)
    .slice(0, MAX_WARNING_LINES)
    .map((line) => line.text)
}

// ---------------------------------------------------------------------------
// Flaky and repeatedly failing tests
// ---------------------------------------------------------------------------

/** A record's failed tests by name, and per source whether its list of failures is complete. */
function recordFailures(record) {
  const failures = new Map()
  const complete = new Map()
  for (const assembly of record.dotnetTests ?? []) {
    for (const test of assembly.failedTests ?? []) {
      failures.set(`${assembly.name}: ${test.name}`, assembly.name)
    }
    complete.set(assembly.name, (assembly.failedTests ?? []).length >= assembly.failed)
  }
  if (record.playwright) {
    for (const test of record.playwright.failedTests ?? []) {
      failures.set(playwrightTestName(test), 'playwright')
    }
    complete.set('playwright', (record.playwright.failedTests ?? []).length >= record.playwright.unexpected)
  }
  return { failures, complete }
}

function runReference(record) {
  return { startedAt: record.startedAt, commit: (record.commit ?? '').slice(0, 8), worktree: record.worktree, outcome: record.outcome }
}

/**
 * Decision 1: a test is flaky when it failed in one record and passed in a later record of the same
 * commit, both with a clean tree. It passed when the later record has its report, that report's
 * list of failures is complete, and the test is not on it.
 */
export function flakyTests(records) {
  const clean = records.filter((record) => record.dirty === false && record.commit)
  const failuresOf = clean.map(recordFailures)
  const found = new Map()
  clean.forEach((record, index) => {
    for (const [name, source] of failuresOf[index].failures) {
      for (let later = index + 1; later < clean.length; later += 1) {
        const next = failuresOf[later]
        if (clean[later].commit !== record.commit || next.complete.get(source) !== true || next.failures.has(name)) {
          continue
        }
        const entry = found.get(name) ?? { test: name, failedIn: [], passedIn: [] }
        entry.failedIn.push(runReference(record))
        entry.passedIn.push(runReference(clean[later]))
        found.set(name, entry)
        break
      }
    }
  })
  return [...found.values()]
}

/** Tests that failed in at least REPEATED_FAILURE_COUNT of the last REPEATED_FAILURE_RUNS records. */
export function repeatedFailures(records) {
  const counts = new Map()
  for (const record of records.slice(-REPEATED_FAILURE_RUNS)) {
    for (const name of recordFailures(record).failures.keys()) {
      const entry = counts.get(name) ?? { test: name, runs: [] }
      entry.runs.push(runReference(record))
      counts.set(name, entry)
    }
  }
  return [...counts.values()].filter((entry) => entry.runs.length >= REPEATED_FAILURE_COUNT).sort((left, right) => right.runs.length - left.runs.length)
}

// ---------------------------------------------------------------------------
// The report
// ---------------------------------------------------------------------------

function testTotals(record) {
  const dotnet = record.dotnetTests
    ? record.dotnetTests.reduce((sum, assembly) => ({ total: sum.total + assembly.total, failed: sum.failed + assembly.failed }), { total: 0, failed: 0 })
    : null
  const playwright = record.playwright
    ? {
        total: record.playwright.expected + record.playwright.unexpected + record.playwright.flaky + record.playwright.skipped,
        failed: record.playwright.unexpected,
      }
    : null
  return { dotnet, playwright }
}

/**
 * The prefix's time: its steps' times added up, except that steps run together (one `group`)
 * count only their longest.
 */
export function prefixSeconds(steps) {
  const prefix = steps.filter((step) => step.lane === 'prefix')
  if (prefix.length === 0) {
    return null
  }
  const groups = new Map()
  let serial = 0
  for (const step of prefix) {
    if (step.group) {
      groups.set(step.group, Math.max(groups.get(step.group) ?? 0, step.seconds))
    } else {
      serial += step.seconds
    }
  }
  return round1(serial + [...groups.values()].reduce((sum, seconds) => sum + seconds, 0))
}

function runSummary(record) {
  return {
    ...runReference(record),
    branch: record.branch,
    load: record.load?.start?.[0] ?? null,
    cpus: record.cpus,
    normalLoad: record.normalLoad,
    totalSeconds: record.totalSeconds,
    prefixSeconds: prefixSeconds(record.steps ?? []),
    lanes: Object.fromEntries((record.lanes ?? []).map((lane) => [lane.lane, { outcome: lane.outcome, seconds: lane.seconds }])),
    tests: testTotals(record),
  }
}

/** Passing runs whose .NET or Playwright totals fell against the previous passing run on the same branch. */
export function countDrops(records) {
  const drops = []
  const previousOnBranch = new Map()
  for (const record of records) {
    if (record.outcome !== 'passed' || !record.branch) {
      continue
    }
    const previous = previousOnBranch.get(record.branch)
    previousOnBranch.set(record.branch, record)
    if (!previous) {
      continue
    }
    const fell = []
    for (const assembly of record.dotnetTests ?? []) {
      const before = (previous.dotnetTests ?? []).find((candidate) => candidate.name === assembly.name)
      if (before && assembly.total < before.total) {
        fell.push({ name: assembly.name, before: before.total, after: assembly.total })
      }
    }
    const now = testTotals(record).playwright
    const before = testTotals(previous).playwright
    if (now && before && now.total < before.total) {
      fell.push({ name: 'Playwright', before: before.total, after: now.total })
    }
    if (fell.length > 0) {
      drops.push({ run: runReference(record), previous: runReference(previous), branch: record.branch, fell })
    }
  }
  return drops
}

/** Each lane, prefix step, and the total, with its baseline and its last TREND_RUNS normal-load passing values. */
function trend(records) {
  const keys = new Map()
  const passing = records.filter(comparable)
  const values = passing.map(recordValues)
  for (const recordEntries of values) {
    for (const [key, entry] of recordEntries) {
      if (entry.kind === 'lane' || (entry.kind === 'step' && entry.lane === 'prefix')) {
        keys.set(key, entry)
      }
    }
  }
  if (passing.length === 0) {
    return []
  }
  const ordered = [
    ...[...keys].filter(([, entry]) => entry.kind === 'lane'),
    ...[...keys].filter(([, entry]) => entry.kind === 'step'),
    ['total', { kind: 'total', name: 'total' }],
  ]
  return ordered.map(([key, entry]) => ({
    kind: entry.kind,
    name: entry.name,
    baseline: baseline(records, (record) => recordValues(record).get(key)?.seconds),
    values: values
      .map((recordEntries) => recordEntries.get(key)?.seconds)
      .filter((seconds) => typeof seconds === 'number')
      .slice(-TREND_RUNS),
  }))
}

function latestAgainstBaseline(records) {
  let index = records.length - 1
  while (index >= 0 && records[index].normalLoad !== true) {
    index -= 1
  }
  if (index < 0) {
    return null
  }
  const record = records[index]
  const earlier = records.slice(0, index)
  const against = (entries, valuesOf) => {
    const earlierValues = earlier.map(valuesOf)
    return [...entries]
      .sort((left, right) => right[1].seconds - left[1].seconds)
      .map(([key, entry]) => ({ ...entry, baseline: baseline(earlier, (_, index) => earlierValues[index].get(key)?.seconds)?.seconds ?? null }))
  }
  return {
    run: runReference(record),
    collections: against(recordCollections(record), recordCollections).slice(0, REPORT_COLLECTIONS),
    specFiles: against(recordSpecFiles(record), recordSpecFiles).slice(0, REPORT_SPEC_FILES),
  }
}

/** Decision 4's report as data; renderReport prints it and `--json` prints it as is. */
export function buildReport(records, { limit = REPORT_RUNS, malformed = 0 } = {}) {
  const latest = records.at(-1)
  return {
    runs: records.slice(-limit).reverse().map(runSummary),
    trend: trend(records),
    latest: latestAgainstBaseline(records),
    regressions: latest
      ? {
          run: runReference(latest),
          compared: latest.normalLoad === true,
          load: latest.load?.start?.[0] ?? null,
          cpus: latest.cpus,
          found: latest.normalLoad === true ? regressions(latest, records.slice(0, -1)) : [],
        }
      : null,
    countDrops: countDrops(records),
    flaky: flakyTests(records),
    repeatedFailures: repeatedFailures(records),
    malformed,
  }
}

const formatTime = (iso) => `${String(iso ?? '').slice(0, 16).replace('T', ' ')}Z`
const describeRun = (run) => `${formatTime(run.startedAt)} ${run.worktree} ${run.commit} ${run.outcome}`
const maybeSeconds = (seconds) => (typeof seconds === 'number' ? formatSeconds(seconds) : '-')

function describeTests(label, totals) {
  if (!totals) {
    return `${label} -`
  }
  return `${label} ${totals.total}${totals.failed > 0 ? ` (${totals.failed} failed)` : ''}`
}

/** The report as text lines. */
export function renderReport(report) {
  const lines = []
  if (report.runs.length === 0) {
    lines.push('No validate runs recorded yet.')
  } else {
    lines.push('Recent runs, newest first (load is the 1-minute load at start; heavy runs are never compared):')
    for (const run of report.runs) {
      const lanes = ['dotnet', 'frontend', 'stack'].map((lane) => `${lane} ${maybeSeconds(run.lanes[lane]?.seconds)}`).join('  ')
      lines.push(
        `  ${formatTime(run.startedAt)}  ${run.worktree}  ${run.commit}  ${run.outcome.padEnd(11)}  ` +
          `load ${run.load}${run.normalLoad ? '' : ' heavy'}  total ${maybeSeconds(run.totalSeconds)}  prefix ${maybeSeconds(run.prefixSeconds)}  ` +
          `${lanes}  ${describeTests('.NET', run.tests.dotnet)}  ${describeTests('Playwright', run.tests.playwright)}`,
      )
    }
  }

  if (report.trend.length > 0) {
    lines.push('', `Baseline (median of up to ${BASELINE_RUNS} normal-load passing runs) and trend (last ${TREND_RUNS}, oldest first):`)
    const width = Math.max(...report.trend.map((row) => describeValue(row).length))
    for (const row of report.trend) {
      const base = row.baseline ? `${formatSeconds(row.baseline.seconds).padStart(6)} over ${String(row.baseline.runs).padStart(2)}` : 'no baseline   '
      lines.push(`  ${describeValue(row).padEnd(width)}  ${base}   ${row.values.map(formatSeconds).join(' ')}`)
    }
  }

  if (report.latest) {
    lines.push('', `Latest normal-load run (${describeRun(report.latest.run)}), slowest collections against their baseline:`)
    for (const entry of report.latest.collections) {
      lines.push(`  ${formatSeconds(entry.seconds).padStart(6)}  baseline ${maybeSeconds(entry.baseline).padStart(6)}  ${entry.name}`)
    }
    if (report.latest.specFiles.length > 0) {
      lines.push('Slowest spec files against their baseline:')
      for (const entry of report.latest.specFiles) {
        lines.push(`  ${formatSeconds(entry.seconds).padStart(6)}  baseline ${maybeSeconds(entry.baseline).padStart(6)}  ${entry.name}`)
      }
    }
  }

  if (report.regressions) {
    const { run, compared, found } = report.regressions
    if (!compared) {
      lines.push('', `Latest run (${describeRun(run)}): load was ${report.regressions.load} on ${report.regressions.cpus} CPUs at start; not compared with the baseline.`)
    } else if (found.length === 0) {
      lines.push('', `Latest run (${describeRun(run)}): no regressions against the baseline.`)
    } else {
      lines.push('', `Regressions in the latest run (${describeRun(run)}):`, ...found.map((entry) => `  ${regressionLine(entry)}`))
    }
  }

  if (report.countDrops.length > 0) {
    lines.push('', 'Passing runs whose test totals fell against the previous passing run on the same branch:')
    for (const drop of report.countDrops) {
      const fell = drop.fell.map((entry) => `${entry.name} ${entry.before} -> ${entry.after}`).join(', ')
      lines.push(`  ${describeRun(drop.run)} (after ${describeRun(drop.previous)}): ${fell}`)
    }
  }

  if (report.flaky.length > 0) {
    lines.push('', 'Flaky tests (failed, then passed on the same clean commit):')
    for (const entry of report.flaky) {
      lines.push(`  ${entry.test}`, `    failed ${entry.failedIn.map(describeRun).join('; ')}; passed ${entry.passedIn.map(describeRun).join('; ')}`)
    }
  }

  if (report.repeatedFailures.length > 0) {
    lines.push('', `Tests that failed in ${REPEATED_FAILURE_COUNT} or more of the last ${REPEATED_FAILURE_RUNS} runs:`)
    for (const entry of report.repeatedFailures) {
      lines.push(`  ${entry.test}`, `    ${entry.runs.map(describeRun).join('; ')}`)
    }
  }

  if (report.malformed > 0) {
    lines.push('', `Skipped ${report.malformed} malformed line${report.malformed === 1 ? '' : 's'} in the history.`)
  }
  return lines
}

/**
 * Decision 6's weight table: integration collections of INTEGRATION_COLLECTION_SECONDS or more,
 * in seconds rounded to WEIGHT_ROUNDING_SECONDS, as the median over the baseline runs, or the
 * latest passing record's times with fewer than MINIMUM_BASELINE_RUNS of them. Null without any.
 */
export function collectionWeights(records) {
  const integration = (record) => (record.dotnetTests ?? []).find((assembly) => assembly.name === INTEGRATION_ASSEMBLY)
  const baselineRuns = records.filter((record) => comparable(record) && integration(record)).slice(-BASELINE_RUNS)
  let source
  let times
  if (baselineRuns.length >= MINIMUM_BASELINE_RUNS) {
    const values = new Map()
    for (const record of baselineRuns) {
      for (const collection of integration(record).collections ?? []) {
        values.set(collection.name, [...(values.get(collection.name) ?? []), collection.seconds])
      }
    }
    source = { kind: 'baseline', runs: baselineRuns.length }
    times = [...values].map(([name, seconds]) => [name, median(seconds)])
  } else {
    const latest = records.filter((record) => record.outcome === 'passed' && integration(record)).at(-1)
    if (!latest) {
      return null
    }
    source = { kind: 'latest', run: runReference(latest) }
    times = (integration(latest).collections ?? []).map((collection) => [collection.name, collection.seconds])
  }
  const weights = times
    .filter(([, seconds]) => seconds >= INTEGRATION_COLLECTION_SECONDS)
    .map(([name, seconds]) => ({ name, seconds: Math.round(seconds / WEIGHT_ROUNDING_SECONDS) * WEIGHT_ROUNDING_SECONDS }))
    .sort((left, right) => right.seconds - left.seconds || (left.name < right.name ? -1 : left.name > right.name ? 1 : 0))
  return { source, weights }
}

export function renderCollectionWeights(table) {
  if (table === null) {
    return ['No passing run with integration collections in the history yet.']
  }
  const header =
    table.source.kind === 'baseline'
      ? `Integration collection weights in seconds, rounded to ${WEIGHT_ROUNDING_SECONDS}: the median over the ${table.source.runs} most recent normal-load passing runs.`
      : `Integration collection weights in seconds, rounded to ${WEIGHT_ROUNDING_SECONDS}: fewer than ${MINIMUM_BASELINE_RUNS} normal-load passing runs, ` +
        `so these are the times of the latest passing run (${describeRun(table.source.run)}).`
  return [header, ...table.weights.map((weight) => `${String(weight.seconds).padStart(5)}  ${weight.name}`)]
}

// ---------------------------------------------------------------------------
// Command line
// ---------------------------------------------------------------------------

export const usage = 'Usage: validate-history.mjs [--limit <n>] [--json] [--file <path>] [--collection-weights]'

export function parseArguments(argv) {
  const options = { limit: REPORT_RUNS, json: false, file: null, collectionWeights: false, error: null }
  for (let index = 0; index < argv.length; index += 1) {
    const argument = argv[index]
    if (argument === '--json') {
      options.json = true
    } else if (argument === '--collection-weights') {
      options.collectionWeights = true
    } else if (argument === '--limit' || argument === '--file') {
      const value = argv[index + 1]
      index += 1
      if (value === undefined) {
        options.error = `${argument} needs a value`
      } else if (argument === '--file') {
        options.file = value
      } else if (/^[1-9]\d*$/.test(value)) {
        options.limit = Number(value)
      } else {
        options.error = `--limit takes a positive whole number, not ${JSON.stringify(value)}`
      }
    } else {
      options.error = `unknown argument ${JSON.stringify(argument)}`
    }
  }
  return options
}

/** Prints the report or the weight table; answers the exit code. */
export function main(argv, { print = console.log, env = process.env } = {}) {
  const options = parseArguments(argv)
  if (options.error) {
    console.error(`${options.error}\n${usage}`)
    return 2
  }
  const file = options.file ? resolve(options.file) : historyFilePath({ env })
  const { records, malformed } = readHistory(file)
  if (options.collectionWeights) {
    const table = collectionWeights(records)
    for (const line of options.json ? [JSON.stringify(table, null, 2)] : renderCollectionWeights(table)) {
      print(line)
    }
    return 0
  }
  const report = buildReport(records, { limit: options.limit, malformed })
  for (const line of options.json ? [JSON.stringify(report, null, 2)] : renderReport(report)) {
    print(line)
  }
  return 0
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  process.exitCode = main(process.argv.slice(2))
}
