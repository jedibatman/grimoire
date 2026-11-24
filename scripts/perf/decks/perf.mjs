#!/usr/bin/env node
// Deck performance client (design Decision 16): per workload, 5 warm-ups, then 3 repetitions of
// 20 requests at concurrency 1 over keep-alive HTTP/1.1 on one browser session. Percentiles are
// per repetition, never pooled; raw samples are not kept.
//
//   node scripts/perf/decks/perf.mjs --out .tmp/perf/decks/perf.json
//     [--only id,id] [--allow-unlimited] [--keep-fixture] [--project grimoire-validate]
//     [--base-url <grimoire-validate web origin>]
//
// Before anything reaches Docker or the network it refuses any Compose project but
// grimoire-validate (from --project, COMPOSE_PROJECT_NAME, or GRIMOIRE_PROJECT) and any origin
// but grimoire-validate's. It then finds the `web` and `db` containers by their Compose labels
// in grimoire-validate (the shared guard refuses the protected project, container, and volume),
// and refuses unless each is limited to 2 CPUs and 2 GiB (--allow-unlimited records the run
// anyway, marked unlimited). It reads card names from the catalog with a read-only
// `docker exec … psql` (fixture.sql), signs in one fresh user, and hands the rest to
// lib/run.mjs: create the fixture decks through /app-api/decks, check them and both lists'
// previews, run the workloads, and delete the decks unless --keep-fixture, also on SIGINT
// (exit 130) or SIGTERM (exit 143). Each delete's result is in the report's `cleanup`. A miss,
// a failed run, or a failed delete exits 1; a miss is recorded, never tuned away.
import { spawnSync } from 'node:child_process'
import { mkdirSync, writeFileSync } from 'node:fs'
import { dirname } from 'node:path'

import { limitProblems } from '../collection/lib/perf.mjs'
import { DATABASE_NAME, findServiceContainer, psql } from '../lib/docker.mjs'
import { buildLists, fixtureQuery, parseNames } from './lib/fixture.mjs'
import { parseOptions, USAGE } from './lib/plan.mjs'
import { cleanupAfterSignal, cleanupFailed, createState, runDeckPerf } from './lib/run.mjs'
import { send, signIn } from './lib/session.mjs'
import { overallPass, summaryLine } from './lib/workloads.mjs'

let options
try {
  options = parseOptions(process.argv.slice(2), process.env)
} catch (error) {
  console.error(error.message === USAGE ? USAGE : `${error.message}\n${USAGE}`)
  process.exit(64)
}
const { plan, workloads, baseUrl, project, out } = options

// Found by Compose labels in the grimoire-validate project and guarded before anything runs.
const webContainer = findServiceContainer('web')
const dbContainer = findServiceContainer('db')

function containerLimits(entries) {
  return entries.map(([name, id]) => {
    const result = spawnSync('docker', ['inspect', id, '--format', '{{json .HostConfig}}'], { encoding: 'utf8' })
    if (result.status !== 0) {
      return { name, error: result.stderr.trim() }
    }
    const host = JSON.parse(result.stdout)
    return { name, nanoCpus: host.NanoCpus, cpus: host.NanoCpus / 1e9, memoryBytes: host.Memory, memorySwapBytes: host.MemorySwap, pidsLimit: host.PidsLimit }
  })
}

const containers = containerLimits([
  ['web', webContainer],
  ['db', dbContainer],
])
const problems = limitProblems(containers)
if (problems.length > 0 && !options.allowUnlimited) {
  console.error(`Refusing: web and db must each be limited to 2 CPUs and 2 GiB:\n  - ${problems.join('\n  - ')}`)
  process.exit(1)
}

// Card names, read-only.
const names = parseNames(psql({ container: dbContainer, database: DATABASE_NAME, readOnly: true, script: fixtureQuery(plan.fixture) }), plan.fixture)
const lists = buildLists(names, plan.fixture)

const session = await signIn({ baseUrl, label: 'decks-perf' })
const sendRequest = (request) => send(session, request)
const state = createState()

const report = {
  measuredAt: new Date().toISOString(),
  utcDate: new Date().toISOString().slice(0, 10),
  baseUrl,
  project,
  client: {
    tool: `node ${process.version} fetch (undici)`,
    transport: 'HTTP/1.1 keep-alive over loopback, one browser session',
    percentileRule: 'nearest rank per repetition; every concurrency-1 repetition must pass',
  },
  shape: { warmups: plan.warmups, repetitions: plan.repetitions, requestsPerRepetition: plan.requestsPerRepetition, concurrency: plan.concurrency },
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

function reportFailedDeletes() {
  for (const result of state.cleanup.filter((candidate) => !candidate.deleted)) {
    console.error(`Deleting the ${result.role} deck answered ${String(result.status ?? result.error)}; delete it by hand.`)
  }
}

// Ctrl-C or a stop deletes the recorded fixture decks, then exits 130 (SIGINT) or 143 (SIGTERM).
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
    console.error(`${signal}: deleting the fixture decks before exiting.`)
    const cleanup = options.keepFixture ? Promise.resolve() : cleanupAfterSignal(sendRequest, state)
    cleanup
      .catch((error) => console.error(`Cleanup failed: ${error.message}`))
      .finally(() => {
        report.interrupted = signal
        report.pass = false
        writeReport()
        reportFailedDeletes()
        process.exit(code)
      })
  })
}

try {
  await runDeckPerf({
    plan,
    workloads,
    lists,
    send: sendRequest,
    label: `Perf ${new Date().toISOString().slice(0, 10)}`,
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
reportFailedDeletes()
console.log(`wrote ${out}; overall ${report.pass ? 'pass' : 'MISS'}${cleanupFailed(state) ? '; a fixture deck was not deleted' : ''}`)
if (!report.pass || cleanupFailed(state)) {
  process.exitCode = 1
}
