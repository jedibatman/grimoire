#!/usr/bin/env node
// Analytics performance client (design Decision 18): per workload, 10 warm-ups, then 3
// repetitions of 50 requests at concurrency 1 and 5 over keep-alive HTTP/1.1 on one browser
// session. Percentiles are per repetition, never pooled; raw samples are not kept.
//
//   node scripts/perf/analytics/perf.mjs --out .tmp/perf/analytics/perf.json
//     [--only id,id] [--allow-unlimited] [--keep-fixture] [--project grimoire-validate]
//     [--base-url <grimoire-validate web origin>]
//
// Before anything reaches Docker or the network it refuses any Compose project but
// grimoire-validate (from --project, COMPOSE_PROJECT_NAME, or GRIMOIRE_PROJECT), any origin
// but grimoire-validate's, and any --out outside the repository's ignored .tmp/ directory. It
// then finds the `web` and `db` containers by their Compose labels in grimoire-validate (the
// shared guard refuses the protected project, container, and volume), and refuses unless each is
// limited to 2 CPUs and 2 GiB (--allow-unlimited records the run anyway, marked unlimited).
//
// It signs in one fresh user and hands the rest to lib/run.mjs: seed the collection client's
// fixture (1,000 groups of five copies) through `docker exec … psql`; time the collection
// create, quantity update, and delete with the capture subscriber attached; add one-copy groups
// up to 5,000 and time a quantity update whose inline capture covers all of them; grant the
// user premium with `grant-analytics` in the web container; copy the current day's snapshot
// into 29 earlier days and time the dashboard load; time a product-event post. Each timed
// request carries its own `traceparent`, and the capture events in the web container's log
// (`docker logs`) are matched to their requests, so each repetition records the captures' own
// elapsed time and any capture that failed or did not run; a workload that expects captures
// passes only when they were matched by trace. Afterwards it deletes the user's cards,
// snapshots, product events, and snapshot retry jobs unless --keep-fixture, also on SIGINT
// (exit 130) or SIGTERM (exit 143), then counts what is left; both are in the report's
// `cleanup`. A miss, a failed run, or a failed or incomplete cleanup exits 1; a miss is
// recorded, never tuned away.
import { spawnSync } from 'node:child_process'
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname, join, relative } from 'node:path'

import { repositoryRoot } from '../../stack/stack.mjs'
import { DATABASE_NAME, findServiceContainer, psql } from '../lib/docker.mjs'
import { containerLimits, limitProblems } from '../lib/limits.mjs'
import { parseCaptureEvents } from './lib/captures.mjs'
import { ANALYTICS_PERF_DIRECTORY, BASE_FIXTURE, parseOptions, USAGE } from './lib/plan.mjs'
import { cleanupFailed, cleanupOwner, createState, runAnalyticsPerf } from './lib/run.mjs'
import { send, signIn } from './lib/session.mjs'
import { overallPass, summaryLine } from './lib/workloads.mjs'

let options
try {
  options = parseOptions(process.argv.slice(2), process.env)
} catch (error) {
  console.error(error.message === USAGE ? USAGE : `${error.message}\n${USAGE}`)
  process.exit(64)
}
const { plan, workloads, baseUrl, project, out, workloadsPath } = options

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

const fixtures = {
  base: readFileSync(BASE_FIXTURE, 'utf8'),
  extension: readFileSync(join(ANALYTICS_PERF_DIRECTORY, 'extension.sql'), 'utf8'),
  history: readFileSync(join(ANALYTICS_PERF_DIRECTORY, 'history.sql'), 'utf8'),
}

const sql = ({ script, readOnly }) => psql({ container: dbContainer, database: DATABASE_NAME, readOnly, script })

/** `grant-analytics` in the guarded grimoire-validate web container; returns its exit code. */
function grantPremium(email) {
  const result = spawnSync('docker', ['exec', webContainer, 'dotnet', 'Grimoire.Server.dll', 'grant-analytics', '--email', email], { encoding: 'utf8' })
  return result.status
}

/** Capture events the web container logged since `sinceWallMs`. */
function readCaptures(sinceWallMs) {
  const since = String(Math.max(0, Math.floor(sinceWallMs / 1000) - 1))
  const result = spawnSync('docker', ['logs', '--since', since, webContainer], { encoding: 'utf8', maxBuffer: 1024 * 1024 * 1024 })
  if (result.status !== 0) {
    throw new Error(`docker logs ${webContainer} failed: ${(result.stderr || result.error?.message || '').trim()}`)
  }
  return parseCaptureEvents(`${result.stdout}\n${result.stderr}`)
}

const clocks = {
  now: () => performance.now(),
  wallNow: () => Date.now(),
  sleep: (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
}

const session = await signIn({ baseUrl })
const state = createState()
const report = {
  measuredAt: new Date().toISOString(),
  utcDate: new Date().toISOString().slice(0, 10),
  baseUrl,
  project,
  workloadsPath: relative(repositoryRoot, workloadsPath),
  client: {
    tool: `node ${process.version} fetch (undici)`,
    transport: 'HTTP/1.1 keep-alive over loopback, one browser session',
    percentileRule: 'nearest rank per repetition; every concurrency-1 repetition must pass',
    captureEvidence: 'web container log events 2010-2015, matched to requests by traceparent, else by phase window',
  },
  shape: { warmups: plan.warmups, repetitions: plan.repetitions, requestsPerRepetition: plan.requestsPerRepetition, concurrency: plan.concurrency, gapMs: plan.gapMs },
  containers,
  limited: problems.length === 0,
  limitProblems: problems,
  fixture: null,
  fixtureKept: options.keepFixture,
  workloads: [],
  cleanup: null,
}
mkdirSync(dirname(out), { recursive: true })
const writeReport = () => writeFileSync(out, `${JSON.stringify(report, null, 2)}\n`)

// Ctrl-C or a stop deletes the owner's rows, then exits 130 (SIGINT) or 143 (SIGTERM).
let interrupted = false
for (const [signal, code] of [
  ['SIGINT', 130],
  ['SIGTERM', 143],
]) {
  process.on(signal, () => {
    if (interrupted) {
      return
    }
    interrupted = true
    console.error(`${signal}: deleting the fixture before exiting.`)
    if (!options.keepFixture) {
      cleanupOwner(sql, state)
    }
    report.cleanup = state.cleanup
    if (cleanupFailed(state)) {
      console.error(`Deleting the fixture failed or left rows: ${JSON.stringify(state.cleanup)}.`)
    }
    report.interrupted = signal
    report.pass = false
    writeReport()
    process.exit(code)
  })
}

try {
  await runAnalyticsPerf({
    plan,
    workloads,
    ownerId: session.userId,
    ownerEmail: session.email,
    fixtures,
    deps: { send: (request) => send(session, request), sql, grantPremium, readCaptures, clocks },
    keepFixture: options.keepFixture,
    state,
    report,
    onRecord: (record) => {
      console.log(summaryLine(record))
      writeReport()
    },
  })
} catch (error) {
  report.error = error.message
  console.error(error.message)
}

report.pass = report.error === undefined && overallPass(report)
writeReport()
if (cleanupFailed(state)) {
  const detail = state.cleanup.error ?? `left ${JSON.stringify(state.cleanup.remaining)}`
  console.error(`Deleting the fixture failed (${detail}); delete the user's cards, snapshots, product events, and snapshot retry jobs by hand.`)
}
console.log(`wrote ${out}; overall ${report.pass ? 'pass' : 'MISS'}`)
if (!report.pass || cleanupFailed(state)) {
  process.exitCode = 1
}
