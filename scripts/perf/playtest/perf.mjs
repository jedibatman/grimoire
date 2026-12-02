#!/usr/bin/env node
// Playtest resource client (design Decision 17 of the migrate-commander-playtesting change):
// per latency workload, 5 warm-ups, then 3 repetitions of 20 requests at concurrency 1 over
// keep-alive HTTP/1.1 on one browser session; then 16 sessions advanced 500 steps each, judged
// by the web container's memory growth. Percentiles are per repetition, never pooled; raw
// samples are not kept.
//
//   node scripts/perf/playtest/perf.mjs --out .tmp/perf/playtest/perf.json
//     [--workloads <workloads.json>] [--only id,id] [--allow-unlimited] [--keep-fixture]
//     [--project grimoire-validate] [--base-url <grimoire-validate web origin>]
//
// Before anything reaches Docker or the network it refuses any Compose project but
// grimoire-validate (from --project, COMPOSE_PROJECT_NAME, or GRIMOIRE_PROJECT), any origin
// but grimoire-validate's, and any --out outside the repository's ignored .tmp/ directory. It
// then finds the `web` and `db` containers by their Compose labels in grimoire-validate (the
// shared guard refuses a container of any other project), and refuses unless each
// is limited to 2 CPUs and 2 GiB (--allow-unlimited records the run anyway, marked unlimited).
//
// It signs in enough fresh users for the memory workload under the per-user cap of 3 (16
// sessions need 6; the latency workloads use the first), and hands the rest to lib/run.mjs:
//   1. reads fixture.sql read-only through `docker exec … psql` and refuses unless the
//      catalog holds exactly one Island and one row of the seed commander, Caelorna, Coral
//      Tyrant, which compiled support covers; the run writes no catalog row;
//   2. when no completed ruleset or Commander banlist snapshot exists, copies rules.txt and
//      banlist.json into .tmp/catalog-imports/playtest-perf/ (after checking the web
//      container's read-only /imports mount comes from this checkout), runs the real
//      `rules-ingest` and `banlist-ingest` modes in the guarded web container, and removes
//      the copies again;
//   3. builds four ready Commander decks per user through /app-api/decks and checks each
//      user's table through the real readiness route;
//   4. measures the memory workload first, so its baseline is taken before this run starts
//      any session, then readiness, start, action (commands with AI work), and read;
//   5. ends every session and deletes the decks unless --keep-fixture. SIGINT or SIGTERM only
//      asks the run to stop: no deck create or session start is sent after it, the run
//      unwinds through the same cleanup, and the client then exits 130 or 143. A second
//      signal exits at once.
// The memory figure is `docker stats` MemUsage of the web container (its cgroup use less page
// cache), not the .NET process working set, and includes garbage not yet collected.
// The ruleset and banlist rows stay: the tables are insert-only, and later runs reuse them.
// The users stay, as in the other clients. A miss, a failed run, or a failed cleanup exits 1;
// a miss is recorded, never tuned away, and stops for the owner's decision.
import { spawnSync } from 'node:child_process'
import { mkdirSync, readdirSync, realpathSync, rmdirSync, rmSync, writeFileSync } from 'node:fs'
import { dirname, join, relative } from 'node:path'

import { IMPORT_DIRECTORY, repositoryRoot } from '../../stack/stack.mjs'
import { send, signIn } from '../decks/lib/session.mjs'
import { DATABASE_NAME, findServiceContainer, psql } from '../lib/docker.mjs'
import { containerLimits, limitProblems } from '../lib/limits.mjs'
import { BANLIST_FILE, hostImportDirectory, importMountProblems, ingestArguments, readFixtureFile, RULES_FILE } from './lib/fixture.mjs'
import { parseOptions, USAGE } from './lib/plan.mjs'
import { cleanupFailed, createState, runPlaytestPerf, StopRequested } from './lib/run.mjs'
import { memorySummaryLine, overallPass, parseMemoryUsage, summaryLine } from './lib/workloads.mjs'

let options
try {
  options = parseOptions(process.argv.slice(2), process.env)
} catch (error) {
  console.error(error.message === USAGE ? USAGE : `${error.message}\n${USAGE}`)
  process.exit(64)
}
const { plan, workloads, users, baseUrl, project, out, workloadsPath } = options

// Found by Compose labels in the grimoire-validate project and guarded before anything runs.
const webContainer = findServiceContainer('web')
const dbContainer = findServiceContainer('db')

const containers = containerLimits([
  ['web', webContainer],
  ['db', dbContainer],
])
const problems = limitProblems(containers)
if (problems.length > 0 && !options.allowUnlimited) {
  console.error(`Refusing: web and db must each be limited to 2 CPUs and 2 GiB:\n  - ${problems.join('\n  - ')}`)
  process.exit(1)
}

const sql = ({ script, readOnly }) => psql({ container: dbContainer, database: DATABASE_NAME, readOnly, script })

/** Copies rules.txt and banlist.json where the web container's read-only /imports mount reads them. */
function copyImportFiles() {
  const hostRoot = join(repositoryRoot, IMPORT_DIRECTORY)
  mkdirSync(hostRoot, { recursive: true })
  const inspected = spawnSync('docker', ['inspect', '--format', '{{json .Mounts}}', webContainer], { encoding: 'utf8' })
  if (inspected.status !== 0) {
    throw new Error(`docker inspect ${webContainer} failed: ${(inspected.stderr || inspected.error?.message || '').trim()}`)
  }
  const realpath = (path) => {
    try {
      return realpathSync(path)
    } catch {
      return path
    }
  }
  const found = importMountProblems(JSON.parse(inspected.stdout), realpathSync(hostRoot), { realpath })
  if (found.length > 0) {
    throw new Error(`Refusing to ingest the ruleset and banlist: ${found.join('; ')}.`)
  }
  const directory = join(repositoryRoot, hostImportDirectory())
  mkdirSync(directory, { recursive: true })
  for (const name of [RULES_FILE, BANLIST_FILE]) {
    writeFileSync(join(directory, name), readFixtureFile(name))
  }
}

/** Removes the copied ingest files, and their directory once it is empty. */
function removeImportFiles() {
  const directory = join(repositoryRoot, hostImportDirectory())
  for (const name of [RULES_FILE, BANLIST_FILE]) {
    rmSync(join(directory, name), { force: true })
  }
  try {
    if (readdirSync(directory).length === 0) {
      rmdirSync(directory)
    }
  } catch (error) {
    if (error.code !== 'ENOENT') {
      throw error
    }
  }
}

/** One ingest mode in the guarded grimoire-validate web container; returns its exit code. */
function ingest(mode) {
  const result = spawnSync('docker', ['exec', webContainer, 'dotnet', 'Grimoire.Server.dll', ...ingestArguments(mode)], { encoding: 'utf8' })
  if (result.status !== 0) {
    console.error(`${mode}: ${(result.stderr || result.error?.message || '').trim()}`)
  }
  return result.status
}

/** The web container's memory use in bytes, as `docker stats` reports it. */
function memory() {
  const result = spawnSync('docker', ['stats', '--no-stream', '--format', '{{json .}}', webContainer], { encoding: 'utf8' })
  if (result.status !== 0) {
    throw new Error(`docker stats ${webContainer} failed: ${(result.stderr || result.error?.message || '').trim()}`)
  }
  const row = JSON.parse(result.stdout.trim().split('\n')[0])
  return parseMemoryUsage(row.MemUsage)
}

const state = createState()
const SIGNAL_CODES = { SIGINT: 130, SIGTERM: 143 }

// A signal asks the run to stop: lib/run.mjs checks `state.stopping` before every deck create,
// session start, and measured request, and unwinds through its own cleanup, which ends every
// session. A second signal exits at once.
for (const signal of Object.keys(SIGNAL_CODES)) {
  process.on(signal, () => {
    if (state.stopping) {
      console.error(`${signal} again: exiting now. Sessions may stay live until web restarts or they expire.`)
      process.exit(SIGNAL_CODES[signal])
    }
    state.stopping = signal
    console.error(`${signal}: stopping after the request in flight, then ending the sessions and deleting the fixture.`)
  })
}

const sessions = []
for (let user = 0; user < users && !state.stopping; user += 1) {
  sessions.push(await signIn({ baseUrl, label: 'playtest-perf' }))
}
if (state.stopping) {
  console.error(`${state.stopping} during sign-in: nothing was created.`)
  process.exit(SIGNAL_CODES[state.stopping])
}
const deps = {
  sends: sessions.map((session) => (request) => send(session, request)),
  sql,
  copyImportFiles,
  removeImportFiles,
  ingest,
  memory,
  sleep: (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
  now: () => performance.now(),
}
const fixtures = {
  stateSql: readFixtureFile('fixture.sql'),
  banlist: JSON.parse(readFixtureFile(BANLIST_FILE)),
}
const report = {
  measuredAt: new Date().toISOString(),
  utcDate: new Date().toISOString().slice(0, 10),
  baseUrl,
  project,
  workloadsPath: relative(repositoryRoot, workloadsPath),
  client: {
    tool: `node ${process.version} fetch (undici)`,
    transport: 'HTTP/1.1 keep-alive over loopback, one browser session per fixture user',
    percentileRule: 'nearest rank per repetition; every concurrency-1 repetition must pass',
    memoryRule:
      'median of docker stats MemUsage samples of web with every session live, less the median taken before this run started any session; ' +
      'MemUsage is the container cgroup use less page cache, not the .NET process working set, and includes uncollected garbage',
    actionRule: 'action samples are commands whose answer reported aiSteps > 0; the rest are sent and counted in withoutAi',
  },
  shape: { warmups: plan.warmups, repetitions: plan.repetitions, requestsPerRepetition: plan.requestsPerRepetition, concurrency: plan.concurrency, caps: plan.caps },
  containers,
  limited: problems.length === 0,
  limitProblems: problems,
  fixture: null,
  fixtureKept: options.keepFixture,
  workloads: [],
  cleanup: state.cleanup,
}
mkdirSync(dirname(out), { recursive: true })
const writeReport = () => writeFileSync(out, `${JSON.stringify(report, null, 2)}\n`)

function reportFailedCleanup() {
  if (cleanupFailed(state)) {
    console.error(`Cleanup did not finish: ${JSON.stringify(state.cleanup)}. Delete what is left by hand, or restart web to end the sessions.`)
  }
}

try {
  await runPlaytestPerf({
    plan,
    workloads,
    users,
    deps,
    fixtures,
    label: `Playtest perf ${new Date().toISOString().slice(0, 10)}`,
    keepFixture: options.keepFixture,
    state,
    report,
    onRecord: (record) => {
      console.log(record.kind === 'memory' ? memorySummaryLine(record) : summaryLine(record))
      writeReport()
    },
  })
} catch (error) {
  if (!(error instanceof StopRequested)) {
    report.error = error.message
    console.error(error.message)
  }
}
if (state.stopping) {
  report.interrupted = state.stopping
}

report.pass = report.error === undefined && report.interrupted === undefined && overallPass(report)
writeReport()
reportFailedCleanup()
console.log(`wrote ${out}; overall ${report.pass ? 'pass' : 'MISS'}`)
if (report.interrupted) {
  process.exitCode = SIGNAL_CODES[report.interrupted]
} else if (!report.pass) {
  console.error('A Decision 17 condition was not met. The miss is recorded, never tuned away, and stops for the owner\'s decision.')
}
if (!report.interrupted && (!report.pass || cleanupFailed(state))) {
  process.exitCode = 1
}
